using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Operacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Entregas;

/// <summary>
/// PK-09 · M16 (entregas e tentativas), M17 (ocorrências e correções), M18 (comprovantes) e M19 (reentregas,
/// devoluções e perdas). Registra os desfechos de parada no PK-08 (IRouteExecution) e publica os contratos de execução
/// para PK-10/PK-11 em <c>Contracts.cs</c>.
/// </summary>
public static class EntregasModule
{
    public static void Add(IServiceCollection services)
    {
        services.AddScoped<EntregasKit>();
        services.AddScoped<CustodyCompensation>();
        services.AddScoped<ProofService>();
        services.AddScoped<IncidentService>();
        services.AddScoped<DeliveryService>();
        services.AddScoped<ReverseService>();
        services.AddScoped<IExecutionReader, ExecutionReader>();
        services.AddScoped<IExecutionFinancialGuard, NoFinancialGuard>();
        services.AddScoped<Custodia.ICustodyIncidentSink, CustodyIncidentSink>(); // ganchos do PK-07
        services.AddScoped<Custodia.ICustodyLossSink, CustodyLossSink>();
        services.AddSingleton<IJobHandler, DeliveryBatchJob>();
        services.AddSingleton<IJobHandler, IncidentBatchJob>();
    }

    /// <summary>M24: recebedor/relação, correções e destinos de devolução; retenção das imagens do comprovante (D04).</summary>
    public static void AddPrivacyExtensions(IServiceCollection services)
    {
        services.AddSingleton<Auditoria.Privacy.IPersonalDataSource, EntregasPrivacy>();
        services.AddSingleton<Auditoria.Retention.IRetentionPolicy, ProofFileRetention>();
    }
}

/// <summary>Projeções congeladas de execução para o PK-11 (Contracts.cs · IExecutionReader).</summary>
public sealed class ExecutionReader(AppDbContext db, OpsKit kit) : IExecutionReader
{
    public async Task<IReadOnlyList<ExecutionAttempt>> AttemptsAsync(DateTimeOffset from, DateTimeOffset to, Guid? branchId, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var q = db.Set<DeliveryAttempt>().AsNoTracking().Where(a => a.TenantId == tenant && a.OccurredAt >= from && a.OccurredAt < to);
        if (branchId is { } b) q = q.Where(a => a.BranchId == b);
        var rows = await q.OrderBy(a => a.OccurredAt).ThenBy(a => a.Id).Take(5000).ToListAsync(ct);
        var ids = rows.Select(a => a.Id).ToList();
        var vols = await db.Set<AttemptVolume>().AsNoTracking().Where(v => v.TenantId == tenant && ids.Contains(v.AttemptId))
            .Select(v => new { v.AttemptId, v.Active }).ToListAsync(ct);
        return rows.Select(a =>
        {
            var mine = vols.Where(v => v.AttemptId == a.Id).ToList();
            return new ExecutionAttempt(a.Id, a.ShipmentId, a.BranchId, a.ClientId, a.AttemptNo, a.Outcome, a.OccurredAt, a.CreatedAt, a.CourierId, a.StopId,
                a.ManifestId, a.ReasonCode, mine.Count, a.Direct, a.ReversesId, a.Outcome != AttemptOutcomes.Reversal && mine.Any(v => !v.Active));
        }).ToList();
    }

    public async Task<IReadOnlyList<ExecutionShipmentOutcome>> OutcomesAsync(IReadOnlyCollection<Guid> shipmentIds, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var ids = shipmentIds.Distinct().Take(5000).ToList();
        var ships = await db.Set<Shipment>().AsNoTracking().Where(s => s.TenantId == tenant && ids.Contains(s.Id)).ToListAsync(ct);
        var vols = (await db.Set<Volume>().AsNoTracking().Where(v => v.TenantId == tenant && ids.Contains(v.ShipmentId))
            .Select(v => new { v.ShipmentId, v.State }).ToListAsync(ct)).ToLookup(v => v.ShipmentId, v => v.State);
        var attempts = (await db.Set<DeliveryAttempt>().AsNoTracking()
            .Where(a => a.TenantId == tenant && ids.Contains(a.ShipmentId) && a.Outcome != AttemptOutcomes.Reversal &&
                        db.Set<AttemptVolume>().Any(v => v.TenantId == tenant && v.AttemptId == a.Id && v.Active))
            .Select(a => new { a.ShipmentId, a.Outcome, a.OccurredAt }).ToListAsync(ct)).ToLookup(a => a.ShipmentId);
        var clocks = await db.Set<SlaClock>().AsNoTracking().Where(c => c.TenantId == tenant && c.ShipmentId != null && ids.Contains(c.ShipmentId.Value))
            .ToDictionaryAsync(c => c.ShipmentId!.Value, ct);
        return ships.Select(s =>
        {
            var states = vols[s.Id].ToList();
            var mine = attempts[s.Id].ToList();
            var terminal = EntregasRules.TerminalOutcome(states);
            var closedAt = terminal is null ? null : clocks.GetValueOrDefault(s.Id)?.CompletedAt;
            bool? onTime = terminal is { OnTimeEligible: true } && closedAt is { } ca && s.DueAt is { } due ? ca <= due : null;
            return new ExecutionShipmentOutcome(s.Id, s.BranchId, s.ClientId, s.TrackingState, states.Count, states.Count(x => x == VolumeStates.Delivered),
                states.Count(x => x == VolumeStates.Returned), states.Count(x => x == VolumeStates.Lost), states.Count(x => !VolumeStates.Terminal(x)),
                mine.Count, mine.Count(a => a.Outcome == AttemptOutcomes.Failure), mine.Count == 0 ? null : mine.Min(a => a.OccurredAt),
                mine.Count == 0 ? null : mine.Max(a => a.OccurredAt), s.DueAt, closedAt, terminal?.Outcome, terminal?.OnTimeEligible ?? false, onTime);
        }).ToList();
    }
}
