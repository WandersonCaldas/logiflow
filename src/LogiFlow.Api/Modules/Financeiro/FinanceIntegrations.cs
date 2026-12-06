using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Financeiro;

/// <summary>
/// IInvoicedAdjustmentSink (PK-05 → PK-10, D07): ajuste de preço de encomenda já faturada vira encargo de ajuste
/// vinculado à fatura emitida e uma proposta de crédito (delta negativo) ou débito (delta positivo) no livro, decidida
/// por outra pessoa (EP-21-10). Aprovado: o encargo fica faturado e o saldo muda; recusado: o encargo é revertido. A
/// fatura emitida e seu PDF não mudam. A chave de requisição do PK-05 deriva a origem do encargo (replay sem duplicar).
/// </summary>
public sealed class InvoicedAdjustmentSink(FinanceKit kit) : Tarifas.IInvoicedAdjustmentSink
{
    private AppDbContext Db => kit.Db;

    /// <summary>Origem estável do encargo a partir da encomenda e da chave de requisição (UQ tipo+origem).</summary>
    public static Guid SourceFor(Guid shipmentId, Guid requestKey)
    {
        if (requestKey == Guid.Empty) return Guid.CreateVersion7();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"pk10-adjust:{shipmentId:N}:{requestKey:N}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    public async Task<Tarifas.ChargeView> AdjustInvoicedAsync(Tarifas.PricedShipment shipment, Tarifas.PriceSnapshotView snapshot, decimal delta, string reason,
        Guid requestKey, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var freight = await Db.Charges.AsNoTracking().SingleOrDefaultAsync(c => c.TenantId == tenant && c.Kind == ChargeKinds.Freight &&
                                                                                c.SourceId == snapshot.Id && c.Status == ChargeStates.Invoiced, ct)
                      ?? throw Errors.State("Encomenda sem frete faturado: o ajuste segue pela tabela de preços (M07).");
        var invoiceId = freight.InvoiceId!.Value;
        await kit.LockAsync("invoice:" + invoiceId, ct);
        var sourceId = SourceFor(shipment.Id, requestKey);
        var existing = await Db.Charges.AsNoTracking().SingleOrDefaultAsync(c => c.TenantId == tenant && c.Kind == ChargeKinds.Adjustment && c.SourceId == sourceId, ct);
        if (existing is not null) return ToView(existing);
        var inv = await Db.Invoices.SingleAsync(i => i.TenantId == tenant && i.Id == invoiceId, ct);
        if (!InvoiceStates.Open.Contains(inv.Status) && inv.Status != InvoiceStates.Paid)
            throw Errors.State("A fatura da encomenda está cancelada; registre o ajuste numa nova cobrança.");
        var entries = await Db.Ledger.AsNoTracking().Where(e => e.TenantId == tenant && e.InvoiceId == inv.Id && e.Status == LedgerStates.Approved)
            .Select(e => new FinanceRules.Entry(e.Kind, e.Amount)).ToListAsync(ct);
        var kind = delta < 0 ? LedgerKinds.Credit : LedgerKinds.Debit;
        var amount = FinanceRules.Money(Math.Abs(delta));
        if (kind == LedgerKinds.Credit) FinanceRules.Apply(inv.BilledTotal, entries, new FinanceRules.Entry(kind, amount));
        var tz = await kit.TimezoneAsync(inv.BranchId, ct);
        var reference = await Db.Shipments.AsNoTracking().Where(s => s.TenantId == tenant && s.Id == shipment.Id).Select(s => s.Ref).SingleAsync(ct);
        var (me, account) = kit.Actor;
        var charge = new Charge
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = inv.BranchId, ClientId = inv.ClientId, ShipmentId = shipment.Id, SourceId = sourceId,
            Kind = ChargeKinds.Adjustment, Amount = FinanceRules.Money(delta), Competence = FinanceRules.LocalDate(kit.Now, tz), OccurredAt = kit.Now,
            Status = ChargeStates.Pending, PendingReason = "awaiting-approval", PreviousId = freight.Id, InvoiceId = inv.Id,
            Description = $"Ajuste de preço da encomenda {reference} (fatura {inv.Number})", Reason = reason,
        };
        Db.Charges.Add(charge);
        var entry = new LedgerEntry
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = inv.BranchId, ClientId = inv.ClientId, InvoiceId = inv.Id, Kind = kind, Amount = amount,
            OccurredAt = kit.Now, Reason = $"Ajuste de preço da encomenda {reference}: {reason}", Status = LedgerStates.Proposed, ProposerId = me,
            ProposerAccountId = account, ChargeId = charge.Id,
        };
        Db.Ledger.Add(entry);
        kit.Audit.Record("faturamento.propose-adjust", "invoice", inv.Id,
        [
            new FieldChange("kind", null, kind), new FieldChange("amount", null, FinanceRules.Text(amount)), new FieldChange("shipmentId", null, shipment.Id.ToString()),
            new FieldChange("chargeId", null, charge.Id.ToString()),
        ], reason, branchId: inv.BranchId, clientId: inv.ClientId);
        await kit.SaveAsync(ct);
        return ToView(charge);
    }

    public async Task<Tarifas.ChargeView?> FindAsync(Guid chargeId, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var c = await Db.Charges.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == chargeId && x.Kind == ChargeKinds.Adjustment, ct);
        return c is null ? null : ToView(c);
    }

    public static Tarifas.ChargeView ToView(Charge c) => new(c.Id, c.Version, c.CreatedAt, c.UpdatedAt, c.BranchId, c.ClientId, c.ShipmentId, c.PickupId,
        c.SourceId, c.Kind, FinanceRules.Text(c.Amount), c.Competence.ToString("yyyy-MM", CultureInfo.InvariantCulture), c.Status, c.PreviousId, c.Reason ?? "",
        c.CreatedBy);
}

/// <summary>
/// IBillingEffects (PK-10 → PK-09): efeitos financeiros de M16/M19 na transação e no escopo do chamador. O chamador
/// persiste (SaveChanges) junto com a sua própria mudança.
/// </summary>
public sealed class BillingEffects(FinanceKit kit, BillingSync sync) : IBillingEffects
{
    private AppDbContext Db => kit.Db;

    public async Task<Guid?> RecordExtraChargeAsync(ExtraChargeRequest request, CancellationToken ct)
    {
        if (request.Kind is not (ChargeKinds.Redelivery or ChargeKinds.Return)) throw Errors.Field("/kind", "invalido", "Use redelivery ou return.");
        if (request.Amount < 0) throw Errors.Field("/amount", "invalido", "A cobrança não pode ser negativa.");
        if (request.Amount == 0) return null;
        var tenant = kit.Tenant;
        var existing = await Db.Charges.SingleOrDefaultAsync(c => c.TenantId == tenant && c.Kind == request.Kind && c.SourceId == request.SourceId, ct);
        if (existing is not null) return existing.Id;
        var s = await Db.Shipments.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == request.ShipmentId, ct) ?? throw Errors.NotFound();
        var tz = await kit.TimezoneAsync(s.BranchId, ct);
        var charge = new Charge
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = s.BranchId, ClientId = s.ClientId, ShipmentId = s.Id, SourceId = request.SourceId,
            Kind = request.Kind, Amount = FinanceRules.Money(request.Amount), OccurredAt = request.OccurredAt,
            Competence = FinanceRules.LocalDate(request.OccurredAt, tz), Status = ChargeStates.Eligible, Reason = request.Reason,
            Description = $"{InvoiceRenderer.KindLabel(request.Kind)} da encomenda {s.Ref}",
        };
        Db.Charges.Add(charge);
        kit.Audit.Record("faturamento.charge", "charge", charge.Id,
            [new FieldChange("kind", null, request.Kind), new FieldChange("amount", null, FinanceRules.Text(charge.Amount))], request.Reason,
            branchId: s.BranchId, clientId: s.ClientId);
        return charge.Id;
    }

    public async Task<IReadOnlyList<FinancialDependency>> CompensationDependenciesAsync(Guid shipmentId, Guid outcomeSourceId, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var deps = new List<FinancialDependency>();
        var invoiced = await (from c in Db.Charges.AsNoTracking()
                              join i in Db.Invoices.AsNoTracking() on new { c.TenantId, Id = c.InvoiceId!.Value } equals new { i.TenantId, i.Id }
                              where c.TenantId == tenant && c.ShipmentId == shipmentId && c.Status == ChargeStates.Invoiced &&
                                    (c.OutcomeId == outcomeSourceId || c.SourceId == outcomeSourceId) && i.Status != InvoiceStates.Canceled
                              select new { c.Id, c.Amount, i.Number }).ToListAsync(ct);
        deps.AddRange(invoiced.Select(c => new FinancialDependency("invoiced-charge", c.Id, $"Encargo faturado na fatura {c.Number}", FinanceRules.Text(c.Amount))));
        var commissions = await Db.Commissions.AsNoTracking().Where(c => c.TenantId == tenant && c.SourceId == outcomeSourceId &&
                                                                         (c.Status == CommissionStates.Committed || c.Status == CommissionStates.Paid) &&
                                                                         c.EventType != CommissionEvents.Compensation).ToListAsync(ct);
        foreach (var c in commissions)
        {
            var compensated = await Db.Commissions.AsNoTracking().Where(x => x.TenantId == tenant && x.PreviousId == c.Id && x.EventType == CommissionEvents.Compensation &&
                                                                             x.Status != CommissionStates.Reversed).SumAsync(x => x.Amount, ct);
            var open = c.Amount + compensated;
            if (open > 0) deps.Add(new FinancialDependency("commission", c.Id, c.Status == CommissionStates.Paid ? "Comissão paga" : "Comissão em acerto fechado",
                FinanceRules.Text(open)));
        }
        return deps;
    }

    public async Task CompensateOutcomeAsync(Guid shipmentId, Guid outcomeSourceId, string reason, CancellationToken ct)
    {
        var deps = await CompensationDependenciesAsync(shipmentId, outcomeSourceId, ct);
        if (deps.Count > 0) throw Errors.ActiveDependency("O desfecho tem efeitos financeiros conciliados; compense-os em M21/M22 antes.", deps.Cast<object>().ToList());
        var tenant = kit.Tenant;
        var charges = await Db.Charges.Where(c => c.TenantId == tenant && c.ShipmentId == shipmentId &&
                                                  (c.OutcomeId == outcomeSourceId || c.SourceId == outcomeSourceId) &&
                                                  (c.Status == ChargeStates.Pending || c.Status == ChargeStates.Eligible)).ToListAsync(ct);
        foreach (var c in charges)
        {
            if (c.Kind is ChargeKinds.Redelivery or ChargeKinds.Return) await BillingSync.ReverseAsync(Db, c, "Decisão compensada: " + reason, ct);
            else await BillingSync.ToPendingAsync(Db, c, BillingSync.AwaitingOutcome, ct);
        }
        var reversed = await sync.ReverseCommissionsAsync(Db, tenant, outcomeSourceId, "Desfecho compensado (M16): " + reason, ct);
        if (charges.Count > 0 || reversed > 0)
            kit.Audit.Record("faturamento.compensate-outcome", "shipment", shipmentId,
                [new FieldChange("charges", null, charges.Count.ToString(CultureInfo.InvariantCulture)),
                 new FieldChange("commissions", null, reversed.ToString(CultureInfo.InvariantCulture))], reason);
    }
}

/// <summary>
/// IFinancialReports (PK-10 → PK-11): projeções estáveis dos relatórios "billing" e "commissions"
/// (docs/operacao/relatorios.md). Rodam no escopo (RLS + filiais do vínculo) da requisição.
/// </summary>
public sealed class FinancialReports(FinanceKit kit) : IFinancialReports
{
    public async Task<ReportSlice<BillingReportRow>> BillingAsync(BillingReportFilter filter, int offset, int limit, bool clientPortal, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var q = kit.Db.Invoices.AsNoTracking().Where(i => i.TenantId == tenant && i.PeriodFrom >= filter.From && i.PeriodFrom < filter.To);
        if (clientPortal)
        {
            var clientId = kit.Rc.RequireClient();
            q = q.Where(i => i.ClientId == clientId && i.Status != InvoiceStates.Draft && i.Number != null);
        }
        else
        {
            if (!kit.Ops.Global)
            {
                var branches = kit.Ops.Branches;
                q = q.Where(i => branches.Contains(i.BranchId));
            }
            if (filter.BranchId is { } b) q = q.Where(i => i.BranchId == b);
            if (filter.ClientId is { } c) q = q.Where(i => i.ClientId == c);
        }
        if (filter.Status is { } st) q = q.Where(i => i.Status == st);
        var total = await q.LongCountAsync(ct);
        var rows = await q.OrderBy(i => i.PeriodFrom).ThenBy(i => i.Number).ThenBy(i => i.Id).Skip(offset).Take(limit).ToListAsync(ct);
        return new ReportSlice<BillingReportRow>(rows.Select(i => new BillingReportRow("billing", i.Id, i.Number ?? "", i.PeriodFrom, i.PeriodTo, i.DueDate,
            FinanceRules.Text(i.BilledTotal), FinanceRules.Text(i.Balance), i.Status, clientPortal ? null : i.BranchId, clientPortal ? null : i.ClientId)).ToList(), total);
    }

    public async Task<ReportSlice<CommissionReportRow>> CommissionsAsync(CommissionReportFilter filter, int offset, int limit, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var db = kit.Db;
        var q = db.Commissions.AsNoTracking().Where(c => c.TenantId == tenant && c.Competence >= filter.From && c.Competence < filter.To);
        if (!kit.Ops.Global)
        {
            var branches = kit.Ops.Branches;
            q = q.Where(c => branches.Contains(c.BranchId));
        }
        if (filter.BranchId is { } b) q = q.Where(c => c.BranchId == b);
        if (filter.CourierId is { } cr) q = q.Where(c => c.CourierId == cr);
        if (filter.Status is { } st) q = q.Where(c => c.Status == st);
        var total = await q.LongCountAsync(ct);
        var rows = await q.OrderBy(c => c.Competence).ThenBy(c => c.Id).Skip(offset).Take(limit)
            .Select(c => new
            {
                c.Id, c.Competence, c.CourierId, c.EventType, c.Base, c.Amount, c.Status, c.BranchId,
                SettlementId = db.SettlementItems.Where(i => i.TenantId == c.TenantId && i.CommissionId == c.Id).Select(i => (Guid?)i.SettlementId).FirstOrDefault(),
            }).ToListAsync(ct);
        return new ReportSlice<CommissionReportRow>(rows.Select(c => new CommissionReportRow("commissions", c.Id, c.Competence, c.CourierId, c.EventType,
            FinanceRules.Text(c.Base), FinanceRules.Text(c.Amount), c.Status, c.SettlementId, c.BranchId)).ToList(), total);
    }
}
