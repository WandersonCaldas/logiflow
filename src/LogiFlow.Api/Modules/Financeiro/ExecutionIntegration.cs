using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Entregas;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Financeiro;

/// <summary>
/// Desfechos reais do PK-09 (M16/M19) para o faturamento e as comissões, lidos das tabelas de execução no escopo e na
/// transação do DbContext dado:
///  - tentativa com sucesso → "delivered" (faturável no modo completion); falha → "attempt" (não faturável);
///    compensada quando todos os volumes da tentativa ficaram inativos (estorno de tentativa, M16);
///  - devolução confirmada (caso de reversa "return" com volumes devolvidos ativos) → "returned" (faturável: o frete
///    da ida foi prestado; a cobrança da devolução é encargo próprio decidido em M19);
///  - perda aprovada → "lost" (não faturável, sem comissão).
/// </summary>
public sealed class ExecutionOutcomeFeed : IDeliveryOutcomeFeed
{
    public async Task<IReadOnlyList<DeliveryOutcome>> ForShipmentAsync(AppDbContext db, Guid tenantId, Guid shipmentId, CancellationToken ct)
    {
        var outcomes = new List<DeliveryOutcome>();
        var attempts = await db.DeliveryAttempts.AsNoTracking()
            .Where(a => a.TenantId == tenantId && a.ShipmentId == shipmentId && a.Outcome != AttemptOutcomes.Reversal)
            .OrderBy(a => a.OccurredAt).ThenBy(a => a.Id).ToListAsync(ct);
        var attemptIds = attempts.Select(a => a.Id).ToList();
        var attemptVolumes = (await db.AttemptVolumes.AsNoTracking().Where(v => v.TenantId == tenantId && attemptIds.Contains(v.AttemptId))
            .Select(v => new { v.AttemptId, v.VolumeId, v.Active }).ToListAsync(ct)).ToLookup(v => v.AttemptId);
        foreach (var a in attempts)
        {
            var vols = attemptVolumes[a.Id].ToList();
            if (vols.Count == 0) continue;
            var compensated = vols.All(v => !v.Active);
            outcomes.Add(new DeliveryOutcome(a.Id, a.Outcome == AttemptOutcomes.Success ? OutcomeKinds.Delivered : OutcomeKinds.Attempt, shipmentId,
                a.CourierId, a.OccurredAt, vols.Select(v => v.VolumeId).Distinct().ToList(), a.Outcome == AttemptOutcomes.Success, compensated));
        }

        var cases = await db.ReverseCases.AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.ShipmentId == shipmentId && (c.Kind == ReverseKinds.Return || c.Kind == ReverseKinds.Loss))
            .ToListAsync(ct);
        var caseIds = cases.Select(c => c.Id).ToList();
        var reverseVolumes = (await db.ReverseVolumes.AsNoTracking().Where(v => v.TenantId == tenantId && caseIds.Contains(v.CaseId))
            .Select(v => new { v.CaseId, v.VolumeId, v.Active, v.State, v.ResolvedAt }).ToListAsync(ct)).ToLookup(v => v.CaseId);
        foreach (var c in cases)
        {
            var target = c.Kind == ReverseKinds.Return ? ReverseVolumeStates.Returned : ReverseVolumeStates.Lost;
            var vols = reverseVolumes[c.Id].Where(v => v.State == target || (!v.Active && v.ResolvedAt != null)).ToList();
            if (vols.Count == 0) continue;
            var active = vols.Where(v => v.Active && v.State == target).ToList();
            var at = vols.Max(v => v.ResolvedAt) ?? c.UpdatedAt;
            Guid? courier = c.Kind == ReverseKinds.Return
                ? attempts.Where(a => a.ReverseCaseId == c.Id).OrderByDescending(a => a.OccurredAt).Select(a => (Guid?)a.CourierId).FirstOrDefault()
                : null;
            outcomes.Add(new DeliveryOutcome(c.Id, c.Kind == ReverseKinds.Return ? OutcomeKinds.Returned : OutcomeKinds.Lost, shipmentId, courier, at,
                (active.Count > 0 ? active : vols).Select(v => v.VolumeId).Distinct().ToList(), c.Kind == ReverseKinds.Return, active.Count == 0));
        }
        return outcomes.OrderBy(o => o.OccurredAt).ToList();
    }
}

/// <summary>
/// IExecutionFinancialGuard (PK-09 → PK-10, RN-16-03): antes de compensar entrega/devolução, aponta os efeitos já
/// conciliados — frete faturado em fatura emitida a partir do desfecho, cobrança extra faturada do caso e comissões
/// comprometidas/pagas sem compensação integral. Efeitos ainda não faturados/pagos são revertidos pela sincronização
/// financeira no evento seguinte (o desfecho passa a constar como compensado no feed).
/// </summary>
public sealed class ExecutionFinancialGuard(FinanceKit kit) : IExecutionFinancialGuard
{
    public async Task<IReadOnlyList<FinancialBlocker>> BlockersAsync(Guid shipmentId, IReadOnlyCollection<Guid> volumeIds, CancellationToken ct)
    {
        var db = kit.Db;
        var tenant = kit.Tenant;
        var ids = volumeIds.ToList();
        var attempts = await db.AttemptVolumes.AsNoTracking()
            .Where(v => v.TenantId == tenant && v.ShipmentId == shipmentId && v.Active && ids.Contains(v.VolumeId)).Select(v => v.AttemptId).Distinct().ToListAsync(ct);
        var cases = await db.ReverseVolumes.AsNoTracking()
            .Where(v => v.TenantId == tenant && v.ShipmentId == shipmentId && v.Active && ids.Contains(v.VolumeId)).Select(v => v.CaseId).Distinct().ToListAsync(ct);
        var sources = attempts.Concat(cases).Distinct().ToList();
        var blockers = new List<FinancialBlocker>();
        foreach (var d in await FinancialDependencies.ForSourcesAsync(db, tenant, shipmentId, sources, ct))
            blockers.Add(new FinancialBlocker(d.Type, d.Id, $"{d.Label} (R$ {d.Amount})"));
        return blockers;
    }
}

/// <summary>Dependências financeiras conciliadas de desfechos/decisões (M16/M19 → M21/M22).</summary>
public static class FinancialDependencies
{
    public static async Task<IReadOnlyList<FinancialDependency>> ForSourcesAsync(AppDbContext db, Guid tenant, Guid shipmentId, IReadOnlyCollection<Guid> sources,
        CancellationToken ct)
    {
        var deps = new List<FinancialDependency>();
        if (sources.Count == 0) return deps;
        var src = sources.ToList();
        var invoiced = await (from c in db.Charges.AsNoTracking()
                              join i in db.Invoices.AsNoTracking() on new { c.TenantId, Id = c.InvoiceId!.Value } equals new { i.TenantId, i.Id }
                              where c.TenantId == tenant && c.ShipmentId == shipmentId && c.Status == ChargeStates.Invoiced &&
                                    ((c.OutcomeId != null && src.Contains(c.OutcomeId.Value)) || src.Contains(c.SourceId)) && i.Status != InvoiceStates.Canceled
                              select new { c.Id, c.Amount, i.Number }).ToListAsync(ct);
        deps.AddRange(invoiced.Select(c => new FinancialDependency("invoiced-charge", c.Id, $"Encargo faturado na fatura {c.Number}", FinanceRules.Text(c.Amount))));
        var commissions = await db.Commissions.AsNoTracking().Where(c => c.TenantId == tenant && src.Contains(c.SourceId) &&
                                                                         (c.Status == CommissionStates.Committed || c.Status == CommissionStates.Paid) &&
                                                                         c.EventType != CommissionEvents.Compensation).ToListAsync(ct);
        foreach (var c in commissions)
        {
            var compensated = await db.Commissions.AsNoTracking().Where(x => x.TenantId == tenant && x.PreviousId == c.Id && x.EventType == CommissionEvents.Compensation &&
                                                                             x.Status != CommissionStates.Reversed).SumAsync(x => x.Amount, ct);
            var open = c.Amount + compensated;
            if (open > 0)
                deps.Add(new FinancialDependency("commission", c.Id, c.Status == CommissionStates.Paid ? "Comissão paga" : "Comissão em acerto fechado",
                    FinanceRules.Text(open)));
        }
        return deps;
    }
}
