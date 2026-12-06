using System.Globalization;
using System.Text.Json;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Auditoria.Data;
using LogiFlow.Api.Modules.Notificacoes;
using LogiFlow.Api.Modules.Notificacoes.Files;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LogiFlow.Api.Modules.Auditoria.Retention;

/// <summary>Registro candidato ao expurgo, com o escopo usado na verificação de retenção legal.</summary>
public sealed record RetentionCandidate(Guid Id, Guid? ClientId, Guid? BranchId);

/// <summary>
/// Ponto de extensão do M24 (RNF-16): cada módulo que guarda dados com prazo registra uma política
/// (<c>IRetentionPolicy</c> no DI). O executor calcula o corte, exclui candidatos sob retenção legal e chama
/// <see cref="PurgeAsync"/> registro a registro. O expurgo nunca rompe chaves: remove objeto/conteúdo e marca o
/// registro (ou apaga apenas linhas sem referências, como replay vencido).
/// </summary>
public interface IRetentionPolicy
{
    /// <summary>Categoria estável (ex.: <c>arquivos.resultado-job</c>), usada também no escopo de retenção legal.</summary>
    string Category { get; }
    string Label { get; }
    string Module { get; }
    /// <summary>Prazo padrão (D04); sobreposto por <c>LogiFlow:Retencao:Dias:&lt;categoria&gt;</c>.</summary>
    int DefaultDays { get; }
    /// <summary>Efeito do expurgo, em linguagem do inventário.</summary>
    string Effect { get; }

    Task<IReadOnlyList<RetentionCandidate>> DueAsync(AppDbContext db, Guid tenantId, DateTimeOffset now, DateTimeOffset cutoff, int limit,
        CancellationToken ct);

    Task PurgeAsync(AppDbContext db, Guid tenantId, RetentionCandidate candidate, CancellationToken ct);
}

/// <summary>Prazos por categoria (dias). Ausente: prazo padrão da política; negativo: política desativada.</summary>
public sealed class RetentionOptions
{
    public const string Section = "LogiFlow:Retencao";
    public Dictionary<string, int> Dias { get; set; } = new(StringComparer.Ordinal);
    public int BatchSize { get; set; } = 500;

    public int DaysFor(IRetentionPolicy p) => Dias.TryGetValue(p.Category, out var d) ? d : p.DefaultDays;
}

/// <summary>Resultado por tenant e categoria (também registrado na trilha).</summary>
public sealed record RetentionOutcome(Guid TenantId, string Category, DateTimeOffset Cutoff, int Candidates, int Purged, int Held, bool DryRun);

/// <summary>Verificação de retenção legal: cliente do registro, categoria e holds de empresa (sem cliente e sem caso).</summary>
public static class LegalHoldGuard
{
    public static bool Covers(IEnumerable<LegalHold> active, string category, RetentionCandidate c) => active.Any(h =>
        (h.Category is null || h.Category == category) &&
        ((h.ClientId is null && h.CaseId is null) || (h.ClientId is not null && h.ClientId == c.ClientId)));
}

/// <summary>
/// Executor de retenção e expurgo. Roda pela rotina operacional <c>retention-run</c> (credencial segregada de
/// migração, segredo de bootstrap) com escopo de sistema por tenant; cada tenant/categoria é uma transação com
/// trilha <c>privacidade.retencao.expurgo</c> (ator de serviço <c>retencao</c>), inclusive em simulação.
/// </summary>
public sealed class RetentionRunner(IEnumerable<IRetentionPolicy> policies, IOptions<RetentionOptions> options, TimeProvider clock,
    ILogger<RetentionRunner> log)
{
    public const string ServiceActor = "retencao";
    public const string AuditAction = "privacidade.retencao.expurgo";

    public IReadOnlyList<IRetentionPolicy> Policies { get; } = policies.ToList();

    public async Task<IReadOnlyList<RetentionOutcome>> RunAsync(Func<AppDbContext> dbFactory, Guid? onlyTenant = null, bool dryRun = false,
        CancellationToken ct = default)
    {
        List<Guid> tenants;
        await using (var db = dbFactory())
        {
            tenants = onlyTenant is { } t ? [t] : await db.Tenants.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(ct);
        }
        var outcomes = new List<RetentionOutcome>();
        var now = clock.GetUtcNow();
        foreach (var tenant in tenants)
        {
            foreach (var policy in Policies)
            {
                var days = options.Value.DaysFor(policy);
                if (days < 0) continue;
                var cutoff = now.AddDays(-days);
                await using var db = dbFactory();
                var outcome = await db.InScopeAsync(ScopeValues.System(tenant), async () =>
                {
                    var holds = await db.LegalHolds.AsNoTracking().Where(h => h.TenantId == tenant && h.Active).ToListAsync(ct);
                    var due = await policy.DueAsync(db, tenant, now, cutoff, options.Value.BatchSize, ct);
                    int purged = 0, held = 0;
                    foreach (var c in due)
                    {
                        if (LegalHoldGuard.Covers(holds, policy.Category, c)) { held++; continue; }
                        if (!dryRun) await policy.PurgeAsync(db, tenant, c, ct);
                        purged++;
                    }
                    var o = new RetentionOutcome(tenant, policy.Category, cutoff, due.Count, purged, held, dryRun);
                    if (due.Count > 0) Record(db, o, now);
                    await db.SaveChangesAsync(ct);
                    return o;
                }, ct);
                if (outcome.Candidates > 0)
                    log.LogInformation("Retenção {Category}: {Purged} expurgados, {Held} sob retenção legal (simulação={DryRun})",
                        policy.Category, outcome.Purged, outcome.Held, dryRun);
                outcomes.Add(outcome);
            }
        }
        return outcomes;
    }

    private static void Record(AppDbContext db, RetentionOutcome o, DateTimeOffset now) => db.Audit.Add(new AuditEntry
    {
        Id = Guid.CreateVersion7(), TenantId = o.TenantId, ServiceActor = ServiceActor, ResourceType = "retention_policy",
        Action = AuditAction, Outcome = "success", OccurredAt = now, CorrelationId = "retencao-" + now.ToUnixTimeSeconds(),
        ChangesJson = JsonSerializer.Serialize(new object[]
        {
            new { field = "category", after = o.Category },
            new { field = "cutoff", after = o.Cutoff.ToString("O", CultureInfo.InvariantCulture) },
            new { field = "purged", after = o.Purged.ToString(CultureInfo.InvariantCulture) },
            new { field = "held", after = o.Held.ToString(CultureInfo.InvariantCulture) },
            new { field = "dryRun", after = o.DryRun ? "true" : "false" },
        }, JsonDefaults.Web),
        Reason = o.DryRun ? "Simulação de expurgo por política de retenção" : "Expurgo por política de retenção",
    });
}

// ---------------------------------------------------------------------- políticas próprias (fundação e M23)

/// <summary>
/// M23 · resultados de jobs (exportações, extratos): D04 prevê 7 dias. Candidatos: resultado expirado pelo TTL do job
/// ou limpo além do prazo. Efeito: remove o objeto do bucket de artefatos e marca o arquivo como removido (a linha e a
/// chave do job permanecem).
/// </summary>
public sealed class JobResultRetention(ObjectStorage storage) : IRetentionPolicy
{
    public string Category => "arquivos.resultado-job";
    public string Label => "Resultados de processamentos (exportações e extratos)";
    public string Module => "M23";
    public int DefaultDays => 7;
    public string Effect => "Remove o arquivo gerado e marca o registro como removido, preservando a referência do processamento.";

    public async Task<IReadOnlyList<RetentionCandidate>> DueAsync(AppDbContext db, Guid tenantId, DateTimeOffset now, DateTimeOffset cutoff,
        int limit, CancellationToken ct) =>
        await db.Files.AsNoTracking()
            .Where(f => f.TenantId == tenantId && f.Purpose == FilePurposes.JobResult &&
                        (f.State == "expired" || (f.State == "clean" && f.CreatedAt < cutoff)))
            .OrderBy(f => f.CreatedAt).Take(limit)
            .Select(f => new RetentionCandidate(f.Id, f.ClientId, f.BranchId)).ToListAsync(ct);

    public async Task PurgeAsync(AppDbContext db, Guid tenantId, RetentionCandidate candidate, CancellationToken ct)
    {
        var f = await db.Files.SingleAsync(x => x.TenantId == tenantId && x.Id == candidate.Id, ct);
        await storage.DeleteAsync(storage.Artifacts, f.ObjectKey, ct);
        f.State = "removed";
        var job = await db.Jobs.SingleOrDefaultAsync(j => j.TenantId == tenantId && j.ResultFileId == f.Id, ct);
        if (job is not null && job.Status is "completed" or "partial") job.Status = "expired";
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>
/// M23 · anexos nunca vinculados a um dono ou rejeitados na varredura: D04 prevê 90 dias para anexos de teste.
/// Efeito: remove o objeto (bucket conforme o estado) e marca como removido.
/// </summary>
public sealed class OrphanFileRetention(ObjectStorage storage) : IRetentionPolicy
{
    public string Category => "arquivos.anexo-sem-vinculo";
    public string Label => "Anexos sem vínculo ou rejeitados";
    public string Module => "M23";
    public int DefaultDays => 90;
    public string Effect => "Remove o arquivo e marca o registro como removido.";

    public async Task<IReadOnlyList<RetentionCandidate>> DueAsync(AppDbContext db, Guid tenantId, DateTimeOffset now, DateTimeOffset cutoff,
        int limit, CancellationToken ct) =>
        await db.Files.AsNoTracking()
            .Where(f => f.TenantId == tenantId && f.Purpose != FilePurposes.JobResult && f.CreatedAt < cutoff &&
                        ((f.OwnerId == null && (f.State == "clean" || f.State == "quarantined")) || f.State == "rejected"))
            .OrderBy(f => f.CreatedAt).Take(limit)
            .Select(f => new RetentionCandidate(f.Id, f.ClientId, f.BranchId)).ToListAsync(ct);

    public async Task PurgeAsync(AppDbContext db, Guid tenantId, RetentionCandidate candidate, CancellationToken ct)
    {
        var f = await db.Files.SingleAsync(x => x.TenantId == tenantId && x.Id == candidate.Id, ct);
        await storage.DeleteAsync(f.State == "clean" ? storage.Files : storage.Quarantine, f.ObjectKey, ct);
        f.State = "removed";
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Fundação · registros de replay de idempotência vencidos (dados.md: "Expurgo por prazo").</summary>
public sealed class IdempotencyRetention : IRetentionPolicy
{
    public string Category => "sys.idempotencia";
    public string Label => "Registros de repetição de comandos";
    public string Module => "Fundação";
    public int DefaultDays => 0;
    public string Effect => "Apaga registros vencidos (sem referências).";

    public async Task<IReadOnlyList<RetentionCandidate>> DueAsync(AppDbContext db, Guid tenantId, DateTimeOffset now, DateTimeOffset cutoff,
        int limit, CancellationToken ct) =>
        await db.Idempotency.AsNoTracking().Where(i => i.TenantId == tenantId && i.ExpiresAt < cutoff)
            .OrderBy(i => i.ExpiresAt).Take(limit)
            .Select(i => new RetentionCandidate(i.Id, i.ClientId, i.BranchId)).ToListAsync(ct);

    public async Task PurgeAsync(AppDbContext db, Guid tenantId, RetentionCandidate candidate, CancellationToken ct) =>
        await db.Idempotency.Where(i => i.TenantId == tenantId && i.Id == candidate.Id).ExecuteDeleteAsync(ct);
}

/// <summary>
/// M24 · a própria trilha de auditoria (audit.entry). D04 não define prazo para a trilha: ela é mantida sem expurgo
/// (append-only; o runtime nem a migração de rotina apagam entradas). A política fica desativada e visível no inventário
/// (RNF-16) até o controlador definir o prazo; não há candidatos mesmo que um prazo seja configurado por engano.
/// </summary>
public sealed class AuditTrailRetention : IRetentionPolicy
{
    public string Category => "auditoria.trilha";
    public string Label => "Trilha de auditoria";
    public string Module => "M24";
    public int DefaultDays => -1;
    public string Effect => "Sem expurgo: D04 não define prazo para a trilha, que é preservada integralmente (somente acréscimo).";

    public Task<IReadOnlyList<RetentionCandidate>> DueAsync(AppDbContext db, Guid tenantId, DateTimeOffset now, DateTimeOffset cutoff, int limit,
        CancellationToken ct) => Task.FromResult<IReadOnlyList<RetentionCandidate>>([]);

    public Task PurgeAsync(AppDbContext db, Guid tenantId, RetentionCandidate candidate, CancellationToken ct) =>
        Task.FromException(new NotSupportedException("A trilha de auditoria não é expurgada."));
}
