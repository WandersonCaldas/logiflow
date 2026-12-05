using System.Text.Json;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Notificacoes.Outbox;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LogiFlow.Api.Modules.Notificacoes.Jobs;

/// <summary>
/// Execução de jobs (RN-23-02): lease global com SKIP LOCKED retornando só IDs, grants do solicitante relidos no
/// consumo/retomada, itens transacionais, retentativas 1/5/15/60/180 min e evento de término na outbox.
/// </summary>
public sealed class JobRunner(
    NpgsqlDataSource ds, IServiceScopeFactory scopes, IEnumerable<IJobHandler> handlers, TimeProvider clock,
    ILogger<JobRunner> log)
{
    public const int LeaseSeconds = 300;

    /// <summary>Solicitante com escopo corrente (interseção do snapshot com o alcance atual do vínculo).</summary>
    public sealed record Requester(MemberGrant Grant, ScopeValues Scope)
    {
        public void Fill(RequestContext rc, string? correlationId)
        {
            rc.TenantId = Scope.TenantId;
            rc.MembershipId = Grant.MembershipId;
            rc.AccountId = Grant.AccountId;
            rc.ClientId = Grant.ClientId;
            rc.Portal = Grant.Portal;
            rc.AllBranches = Scope.AllBranches;
            rc.BranchIds = [.. Scope.BranchIds];
            rc.Permissions = Grant.Permissions;
            rc.CorrelationId = correlationId;
            rc.Stage = "ready";
        }
    }

    public async Task<int> RunOnceAsync(int limit = 10, CancellationToken ct = default)
    {
        var leased = await Leasing.LeaseAsync(ds, "sys.fn_lease_jobs", limit, LeaseSeconds, clock.GetUtcNow(), ct);
        foreach (var j in leased) await ProcessAsync(j.Id, j.TenantId, ct);
        return leased.Count;
    }

    /// <summary>Marca jobs com resultado vencido como expirados (TTL por finalidade) e o arquivo como expirado.</summary>
    public async Task<int> ExpireAsync(int limit = 100, CancellationToken ct = default)
    {
        var due = await Leasing.ExpiredJobsAsync(ds, limit, clock.GetUtcNow(), ct);
        foreach (var j in due)
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.InScopeAsync(ScopeValues.System(j.TenantId), async () =>
            {
                var job = await db.Jobs.SingleAsync(x => x.Id == j.Id && x.TenantId == j.TenantId, ct);
                if (job.Status is not ("completed" or "partial" or "failed")) return;
                job.Status = "expired";
                if (job.ResultFileId is { } fid)
                {
                    var f = await db.Files.SingleOrDefaultAsync(x => x.Id == fid && x.TenantId == j.TenantId, ct);
                    if (f is not null && f.State == "clean") f.State = "expired";
                }
                await db.SaveChangesAsync(ct);
            }, ct);
        }
        return due.Count;
    }

    private async Task ProcessAsync(Guid id, Guid tenantId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var system = ScopeValues.System(tenantId);

        // 1) Carregar job e reconferir grants do solicitante.
        Job? job = null;
        Requester? requester = null;
        IJobHandler? handler = null;
        await db.InScopeAsync(system, async () =>
        {
            job = await db.Jobs.SingleOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId, ct);
            if (job is null || job.Status != "running") { job = null; return; }
            handler = handlers.FirstOrDefault(h => h.Kind == job.Kind);
            requester = handler is null ? null : await ResolveRequesterAsync(db, job, handler, ct);
            if (handler is null || requester is null)
            {
                await FinishAsync(db, job, "failed", handler is null ? "TIPO_DESCONHECIDO" : "SEM_PERMISSAO", handler, ct);
                job = null;
            }
        }, ct);
        if (job is null) return;

        using var _ = log.BeginScope(new Dictionary<string, object?> { ["correlationId"] = job.CorrelationId, ["jobId"] = job.Id });
        var context = new JobContext(scopes, requester!, job, clock);
        try
        {
            await handler!.ExecuteAsync(context, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.LogWarning("Job {Kind} falhou na tentativa {Attempt}: {Error}", job.Kind, job.Attempts, ex.GetType().Name);
            await using var s2 = scopes.CreateAsyncScope();
            var db2 = s2.ServiceProvider.GetRequiredService<AppDbContext>();
            await db2.InScopeAsync(system, async () =>
            {
                var j = await db2.Jobs.SingleAsync(x => x.Id == id && x.TenantId == tenantId, ct);
                if (j.Status != "running") return;
                var delay = Backoff.After(j.Attempts);
                if (delay is { } d)
                {
                    j.Status = "queued";
                    j.AvailableAt = clock.GetUtcNow() + d;
                    j.LeaseUntil = null;
                    j.FailureCode = "ERRO_TRANSITORIO";
                    await db2.SaveChangesAsync(ct);
                }
                else
                {
                    await FinishAsync(db2, j, "failed", "ERRO_INTERNO", handler, ct);
                }
            }, ct);
            return;
        }

        await using var s3 = scopes.CreateAsyncScope();
        var db3 = s3.ServiceProvider.GetRequiredService<AppDbContext>();
        await db3.InScopeAsync(system, async () =>
        {
            var j = await db3.Jobs.SingleAsync(x => x.Id == id && x.TenantId == tenantId, ct);
            if (j.Status != "running") return; // cancelado durante a execução: preserva o estado.
            var counts = await db3.JobItems.Where(i => i.TenantId == tenantId && i.JobId == id)
                .GroupBy(i => i.State).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
            var failed = counts.Where(c => c.Key == "failed").Sum(c => c.Count);
            var done = counts.Where(c => c.Key != "failed").Sum(c => c.Count);
            var status = failed == 0 ? "completed" : done == 0 ? "failed" : "partial";
            j.ResultFileId = context.ResultFileId ?? j.ResultFileId;
            j.ResultResourceId = context.ResultResourceId ?? j.ResultResourceId;
            await FinishAsync(db3, j, status, status == "failed" ? "ITENS_FALHARAM" : null, handler, ct);
        }, ct);
    }

    private async Task FinishAsync(AppDbContext db, Job job, string status, string? code, IJobHandler? handler, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        job.Status = status;
        job.FailureCode = code;
        job.LeaseUntil = null;
        job.ExpiresAt = now + (handler?.ResultTtl ?? TimeSpan.FromDays(7));
        if (handler?.Notify ?? true)
        {
            var rc = new RequestContext { TenantId = job.TenantId, CorrelationId = job.CorrelationId };
            new OutboxPublisher(db, rc, clock).Publish(new DomainEvent(JobEvents.Finished, "job", job.Id, job.BranchId, job.ClientId,
                new Dictionary<string, string> { ["ref"] = handler?.Label ?? job.Kind, ["status"] = JobLabels.Status(status) },
                RecipientMemberId: job.RequesterId));
        }
        await db.SaveChangesAsync(ct);
        log.LogInformation("Job {Kind} terminou com {Status}", job.Kind, status);
    }

    /// <summary>Relê vínculo, papel e alcance; null se perdeu a capacidade do tipo ou o vínculo ficou inativo.</summary>
    public static async Task<Requester?> ResolveRequesterAsync(AppDbContext db, Job job, IJobHandler handler, CancellationToken ct)
    {
        var grant = (await Members.ActiveAsync(db, job.TenantId, job.RequesterId, ct)).SingleOrDefault();
        if (grant is null) return null;
        if (!grant.Has(grant.Portal == "client" ? handler.ClientCapability : handler.AdminCapability)) return null;
        if (!grant.Reaches(job.BranchId, job.ClientId) && grant.Portal == "client") return null;

        var snap = JsonSerializer.Deserialize<JobScopeSnapshot>(job.ScopeSnapshotJson, JsonDefaults.Web);
        if (snap is null || snap.Portal != grant.Portal || snap.MembershipId != grant.MembershipId) return null;
        var all = grant.AllBranches && snap.AllBranches && snap.SelectedBranchId is null;
        var branches = all ? [] : snap.BranchIds.Where(b => grant.AllBranches || grant.BranchIds.Contains(b)).ToList();
        if (grant.Portal == "admin" && job.BranchId is { } jb && !all && !branches.Contains(jb)) return null;
        var scope = new ScopeValues
        {
            AccountId = grant.AccountId, MembershipId = grant.MembershipId, TenantId = job.TenantId, ClientId = grant.ClientId,
            Portal = grant.Portal, AllBranches = all, BranchIds = branches,
        };
        return new Requester(grant, scope);
    }
}

public static class JobEvents
{
    public const string Finished = "job.finalizado";
}

/// <summary>Rótulos sem detalhes técnicos para avisos.</summary>
public static class JobLabels
{
    public static string Status(string status) => status switch
    {
        "completed" => "concluído",
        "partial" => "concluído parcialmente",
        "failed" => "falhou",
        "canceled" => "cancelado",
        "expired" => "expirado",
        _ => status,
    };
}
