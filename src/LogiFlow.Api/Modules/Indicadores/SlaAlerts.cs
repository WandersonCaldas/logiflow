using LogiFlow.Api.Infrastructure;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Notificacoes.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace LogiFlow.Api.Modules.Indicadores;

/// <summary>
/// Alertas de SLA (RF-20-01 · M23): relógios ativos que atingem o limiar de risco recebem um único aviso <c>sla.risco</c>
/// (somente administrativo, D10) por prazo efetivo. A varredura obtém só identificadores por rotina SECURITY DEFINER e
/// marca/publica cada relógio no escopo de sistema do tenant, no mesmo commit (outbox transacional).
/// </summary>
public sealed class SlaAlertSweeper(NpgsqlDataSource ds, IServiceScopeFactory scopes, TimeProvider clock, ILogger<SlaAlertSweeper> log)
{
    public const string EventType = "sla.risco";

    public async Task<int> RunOnceAsync(int limit = 200, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        var due = new List<(Guid Id, Guid Tenant)>();
        await using (var cmd = ds.CreateCommand("SELECT id, tenant_id FROM sla.fn_due_alerts($1, $2)"))
        {
            cmd.Parameters.AddWithValue(limit);
            cmd.Parameters.AddWithValue(now);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) due.Add((r.GetGuid(0), r.GetGuid(1)));
        }
        var sent = 0;
        foreach (var (id, tenant) in due)
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var published = await db.InScopeAsync(ScopeValues.System(tenant), async () =>
            {
                await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({tenant + ":sla:" + id}, 0))", ct);
                var c = await db.SlaClocks.SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct);
                if (c is null || c.Status != SlaStatuses.Active || c.AlertedAt is not null || (c.RiskAt ?? c.EffectiveDueAt) > now) return false;
                var (type, aggregate, reference) = c.ShipmentId is { } sid
                    ? ("shipment", sid, await db.Shipments.Where(s => s.TenantId == tenant && s.Id == sid).Select(s => s.TrackingCode).SingleAsync(ct))
                    : ("pickup", c.PickupId!.Value, await db.Pickups.Where(p => p.TenantId == tenant && p.Id == c.PickupId).Select(p => p.Ref).SingleAsync(ct));
                c.AlertedAt = now;
                var rc = new RequestContext { TenantId = tenant, CorrelationId = "sla-alerta-" + id.ToString("N")[..12] };
                new OutboxPublisher(db, rc, clock).Publish(new DomainEvent(EventType, type, aggregate, c.BranchId, c.ClientId,
                    new Dictionary<string, string>
                    {
                        ["ref"] = reference, ["clockId"] = c.Id.ToString(), ["effectiveDueAt"] = SlaCalendars.Iso(c.EffectiveDueAt),
                        ["overdue"] = now > c.EffectiveDueAt ? "true" : "false",
                    }), tenant);
                await db.SaveChangesAsync(ct);
                return true;
            }, ct);
            if (published) sent++;
        }
        if (sent > 0) log.LogInformation("Alertas de SLA publicados: {Count}", sent);
        return sent;
    }
}

/// <summary>Varredura periódica (BackgroundService) ativa só com LogiFlow:WorkersEnabled.</summary>
public sealed class SlaAlertHost(SlaAlertSweeper sweeper, IOptions<LogiFlowOptions> options, ILogger<SlaAlertHost> log) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(60);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.WorkersEnabled) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await sweeper.RunOnceAsync(ct: stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogError(ex, "Falha na varredura de alertas de SLA"); }
            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}
