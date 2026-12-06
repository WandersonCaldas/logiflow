using System.Globalization;
using System.Text.Json;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using Npgsql;

namespace LogiFlow.Api.Modules.Auditoria.Retention;

/// <summary>Agendamento diário da retenção (<c>LogiFlow:Retencao:Agendamento</c>): hora local, fuso e simulação.</summary>
public sealed class RetentionScheduleOptions
{
    public const string Section = "LogiFlow:Retencao:Agendamento";
    /// <summary>Hora local (0–23) da execução diária.</summary>
    public int Hora { get; set; } = 3;
    public string FusoHorario { get; set; } = "America/Sao_Paulo";
    /// <summary>Simulação: calcula e registra candidatos sem expurgar.</summary>
    public bool Simulacao { get; set; }

    public TimeZoneInfo Zone() => TimeZoneInfo.FindSystemTimeZoneById(FusoHorario);
}

/// <summary>Resultado de uma empresa numa passada agendada.</summary>
public sealed record ScheduledRetentionResult(Guid TenantId, bool Ran, int Purged, int Held, string? Skipped);

/// <summary>
/// Retenção agendada (RNF-16, prazos provisórios de D04): uma passada por dia, por empresa, com o papel de runtime no
/// escopo de sistema do tenant. Idempotente: a marca <c>privacidade.retencao.execucao</c> na trilha impede segunda
/// execução no mesmo dia local (no mesmo modo), e um advisory lock por empresa impede execuções concorrentes de duas
/// instâncias. Respeita retenção legal (executor), aceita simulação e grava trilha (por categoria e a marca diária).
/// </summary>
public sealed class ScheduledRetention(RetentionRunner runner, TimeProvider clock, ILogger<ScheduledRetention> log)
{
    public const string AuditAction = "privacidade.retencao.execucao";
    public const string Trigger = "agendada";

    /// <summary>Próximo horário da execução diária (hora local no fuso informado), estritamente depois de <paramref name="now"/>.</summary>
    public static DateTimeOffset NextRun(DateTimeOffset now, int hour, TimeZoneInfo zone)
    {
        if (hour is < 0 or > 23) throw new ArgumentOutOfRangeException(nameof(hour), "Hora deve estar entre 0 e 23.");
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var candidate = new DateTime(local.Year, local.Month, local.Day, hour, 0, 0, DateTimeKind.Unspecified);
        for (var i = 0; i < 3; i++)
        {
            var at = new DateTimeOffset(candidate, zone.GetUtcOffset(candidate));
            if (at > now) return at.ToUniversalTime();
            candidate = candidate.AddDays(1);
        }
        return new DateTimeOffset(candidate, zone.GetUtcOffset(candidate)).ToUniversalTime();
    }

    /// <summary>Início do dia local de <paramref name="at"/> (em UTC): janela da idempotência diária.</summary>
    public static DateTimeOffset DayStart(DateTimeOffset at, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(at, zone);
        var midnight = local.Date;
        return new DateTimeOffset(midnight, zone.GetUtcOffset(midnight)).ToUniversalTime();
    }

    /// <summary>
    /// Uma passada: empresas ativas sem execução hoje (no modo pedido) são processadas uma a uma. Falha numa empresa é
    /// registrada em log e não impede as demais (a próxima passada a retoma, pois a marca só é gravada no sucesso).
    /// </summary>
    public async Task<IReadOnlyList<ScheduledRetentionResult>> RunPassAsync(NpgsqlDataSource ds, Func<AppDbContext> dbFactory, bool dryRun,
        TimeZoneInfo zone, Guid? onlyTenant = null, CancellationToken ct = default)
    {
        var since = DayStart(clock.GetUtcNow(), zone);
        var pending = await PendingAsync(ds, since, dryRun, ct);
        if (onlyTenant is { } only) pending = pending.Where(t => t == only).ToList();
        var results = new List<ScheduledRetentionResult>();
        foreach (var tenant in pending)
        {
            ct.ThrowIfCancellationRequested();
            await using var conn = await ds.OpenConnectionAsync(ct);
            var key = "logiflow:retencao:" + tenant.ToString("N");
            if (!await LockAsync(conn, "SELECT pg_try_advisory_lock(hashtextextended($1, 0))", key, ct))
            {
                results.Add(new(tenant, false, 0, 0, "em-execucao"));
                continue;
            }
            try
            {
                // Releitura sob o lock: outra instância pode ter concluído entre a listagem e o lock.
                if (!(await PendingAsync(ds, since, dryRun, ct)).Contains(tenant))
                {
                    results.Add(new(tenant, false, 0, 0, "ja-executada"));
                    continue;
                }
                var outcomes = await runner.RunAsync(dbFactory, tenant, dryRun, ct);
                var purged = outcomes.Sum(o => o.Purged);
                var held = outcomes.Sum(o => o.Held);
                await MarkAsync(dbFactory, tenant, since, dryRun, outcomes, ct);
                results.Add(new(tenant, true, purged, held, null));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError("Retenção agendada falhou para uma empresa: {Error}", ex.GetType().Name);
                results.Add(new(tenant, false, 0, 0, "falha"));
            }
            finally
            {
                await LockAsync(conn, "SELECT pg_advisory_unlock(hashtextextended($1, 0))", key, CancellationToken.None);
            }
        }
        return results;
    }

    private static async Task<List<Guid>> PendingAsync(NpgsqlDataSource ds, DateTimeOffset since, bool dryRun, CancellationToken ct)
    {
        var list = new List<Guid>();
        await using var cmd = ds.CreateCommand("SELECT tenant_id FROM audit.fn_retention_pending($1, $2)");
        cmd.Parameters.AddWithValue(since);
        cmd.Parameters.AddWithValue(dryRun);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(r.GetGuid(0));
        return list;
    }

    private static async Task<bool> LockAsync(NpgsqlConnection conn, string sql, string key, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue(key);
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    /// <summary>Marca diária na trilha (ator de serviço, contagens; sem conteúdo nem identificadores de registros).</summary>
    private async Task MarkAsync(Func<AppDbContext> dbFactory, Guid tenant, DateTimeOffset since, bool dryRun,
        IReadOnlyList<RetentionOutcome> outcomes, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await using var db = dbFactory();
        await db.InScopeAsync(ScopeValues.System(tenant), async () =>
        {
            db.Audit.Add(new AuditEntry
            {
                Id = Guid.CreateVersion7(), TenantId = tenant, ServiceActor = RetentionRunner.ServiceActor, ResourceType = "retention_schedule",
                Action = AuditAction, Outcome = "success", OccurredAt = now, CorrelationId = "retencao-" + now.ToUnixTimeSeconds(),
                ChangesJson = JsonSerializer.Serialize(new object[]
                {
                    new { field = "trigger", after = Trigger },
                    new { field = "day", after = since.ToString("O", CultureInfo.InvariantCulture) },
                    new { field = "dryRun", after = dryRun ? "true" : "false" },
                    new { field = "categories", after = outcomes.Count.ToString(CultureInfo.InvariantCulture) },
                    new { field = "purged", after = outcomes.Sum(o => o.Purged).ToString(CultureInfo.InvariantCulture) },
                    new { field = "held", after = outcomes.Sum(o => o.Held).ToString(CultureInfo.InvariantCulture) },
                }, JsonDefaults.Web),
                Reason = dryRun ? "Simulação agendada de retenção" : "Execução agendada de retenção",
            });
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }
}
