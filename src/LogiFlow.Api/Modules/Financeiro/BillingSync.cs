using System.Text.Json;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Entregas;
using LogiFlow.Api.Modules.Notificacoes.Outbox;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Api.Modules.Tarifas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace LogiFlow.Api.Modules.Financeiro;

/// <summary>Contagem de efeitos de uma sincronização.</summary>
public sealed class SyncCounts
{
    public int Created { get; set; }
    public int Updated { get; set; }
}

/// <summary>
/// Derivação idempotente dos encargos (M21) e comissões (M22) a partir das fontes operacionais: snapshot do aceite e
/// ajustes do PK-05, coleta com cobrança própria (D16) e recolhimento do PK-04, desfechos do PK-09
/// (<see cref="IDeliveryOutcomeFeed"/>). Cada efeito tem chave única (tipo + origem; evento + unidade + tipo), então
/// repetir a sincronização (replay de evento, worker recuperado, sincronização manual) não duplica nada. Não depende
/// de HttpContext nem de RequestContext: roda no escopo RLS da transação do DbContext recebido (requisição ou
/// consumidor de outbox em escopo de sistema).
/// </summary>
public sealed class BillingSync(IEnumerable<IDeliveryOutcomeFeed> feeds, Tarifas.ITariffCalculator calculator, TimeProvider clock)
{
    private IDeliveryOutcomeFeed Feed => feeds.Last();

    public const string AwaitingOutcome = "awaiting-outcome";
    public const string OutcomeNotBillable = "outcome-not-billable";
    public const string AwaitingFreight = "awaiting-freight";

    /// <summary>Condição de cobrança efetiva: a do cliente ou a da política da empresa vigente (M04/M25).</summary>
    public async Task<string> TriggerAsync(AppDbContext db, Guid tenant, Guid clientId, CancellationToken ct)
    {
        var own = await db.Clients.AsNoTracking().Where(c => c.TenantId == tenant && c.Id == clientId).Select(c => c.BillingTrigger).SingleOrDefaultAsync(ct);
        if (own is "accept" or "completion") return own;
        var now = clock.GetUtcNow();
        var json = await db.SettingsVersions.AsNoTracking().Where(s => s.TenantId == tenant && s.EffectiveAt <= now)
            .OrderByDescending(s => s.EffectiveAt).Select(s => s.SettingsJson).FirstOrDefaultAsync(ct);
        if (json is null) return "completion";
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("billingTrigger", out var t) && t.GetString() is "accept" ? "accept" : "completion";
        }
        catch (JsonException)
        {
            return "completion";
        }
    }

    private static async Task<string> TimezoneAsync(AppDbContext db, Guid tenant, Guid branchId, CancellationToken ct) =>
        await db.Branches.AsNoTracking().Where(b => b.TenantId == tenant && b.Id == branchId).Select(b => b.Timezone).SingleOrDefaultAsync(ct)
        ?? "America/Sao_Paulo";

    // ================================================================================================ encomenda

    public async Task<SyncCounts> ShipmentAsync(AppDbContext db, Guid tenant, Guid shipmentId, CancellationToken ct, SyncCounts? counts = null)
    {
        counts ??= new SyncCounts();
        var s = await db.Shipments.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == shipmentId, ct);
        if (s?.AcceptedAt is null) return counts;
        var snapshot = await db.QuoteSnapshots.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.ShipmentId == shipmentId, ct);
        if (snapshot is null) return counts;
        var tz = await TimezoneAsync(db, tenant, s.BranchId, ct);
        var trigger = await TriggerAsync(db, tenant, s.ClientId, ct);
        var outcomes = await Feed.ForShipmentAsync(db, tenant, shipmentId, ct);
        var billable = outcomes.Where(o => o.Billable && !o.Compensated).OrderBy(o => o.OccurredAt).FirstOrDefault();

        // ---- frete (origem: snapshot do aceite; sem reescrever o cálculo do PK-05)
        var freight = await db.Charges.SingleOrDefaultAsync(c => c.TenantId == tenant && c.Kind == ChargeKinds.Freight && c.SourceId == snapshot.Id, ct);
        if (freight is null)
        {
            freight = new Charge
            {
                TenantId = tenant, BranchId = s.BranchId, ClientId = s.ClientId, ShipmentId = s.Id, SourceId = snapshot.Id, Kind = ChargeKinds.Freight,
                Amount = snapshot.Total, Description = $"Frete da encomenda {s.Ref}", OccurredAt = snapshot.AcceptedAt,
                Competence = FinanceRules.LocalDate(snapshot.AcceptedAt, tz),
            };
            db.Charges.Add(freight);
            counts.Created++;
        }
        if (freight.Status != ChargeStates.Invoiced)
        {
            var before = (freight.Status, freight.Competence, freight.PendingReason, freight.OutcomeId);
            if (s.CanceledAt is not null)
            {
                await ReverseAsync(db, freight, "Pedido cancelado antes da prestação.", ct);
            }
            else if (trigger == "accept")
            {
                freight.Status = ChargeStates.Eligible;
                freight.PendingReason = null;
                freight.OutcomeId = null;
                freight.OccurredAt = snapshot.AcceptedAt;
                freight.Competence = FinanceRules.LocalDate(snapshot.AcceptedAt, tz);
            }
            else if (billable is not null)
            {
                freight.Status = ChargeStates.Eligible;
                freight.PendingReason = null;
                freight.OutcomeId = billable.SourceId;
                freight.OccurredAt = billable.OccurredAt;
                freight.Competence = FinanceRules.LocalDate(billable.OccurredAt, tz);
            }
            else
            {
                await ToPendingAsync(db, freight, outcomes.Any(o => !o.Compensated) ? OutcomeNotBillable : AwaitingOutcome, ct);
            }
            if (before != (freight.Status, freight.Competence, freight.PendingReason, freight.OutcomeId) && db.Entry(freight).State != EntityState.Added)
                counts.Updated++;
        }

        // ---- ajustes do PK-05 (billing.price_adjustment): lançamentos próprios que seguem a elegibilidade do frete
        var adjustments = await db.PriceAdjustments.Where(a => a.TenantId == tenant && a.ShipmentId == shipmentId).ToListAsync(ct);
        foreach (var a in adjustments)
        {
            var c = await db.Charges.SingleOrDefaultAsync(x => x.TenantId == tenant && x.Kind == ChargeKinds.Adjustment && x.SourceId == a.Id, ct);
            if (c is null)
            {
                c = new Charge
                {
                    TenantId = tenant, BranchId = a.BranchId, ClientId = a.ClientId, ShipmentId = a.ShipmentId, SourceId = a.Id, Kind = ChargeKinds.Adjustment,
                    Amount = a.Amount, Description = $"Ajuste de preço da encomenda {s.Ref}", Reason = a.Reason, OccurredAt = a.CreatedAt,
                    Competence = FinanceRules.LocalDate(a.CreatedAt, tz), PreviousId = freight.Id,
                };
                db.Charges.Add(c);
                counts.Created++;
            }
            if (c.Status == ChargeStates.Invoiced) continue;
            var before = c.Status;
            if (a.Status == "cancelled" || freight.Status == ChargeStates.Reversed)
            {
                await ReverseAsync(db, c, "Ajuste sem frete faturável.", ct);
                if (a.Status == "pending") a.Status = "cancelled";
            }
            else if (freight.Status is ChargeStates.Eligible or ChargeStates.Invoiced)
            {
                c.Status = ChargeStates.Eligible;
                c.PendingReason = null;
            }
            else
            {
                await ToPendingAsync(db, c, AwaitingFreight, ct);
            }
            if (before != c.Status && db.Entry(c).State != EntityState.Added) counts.Updated++;
        }

        // ---- coletas vinculadas (cobrança própria e comissão de coleta)
        var pickups = await db.PickupShipments.AsNoTracking().Where(x => x.TenantId == tenant && x.ShipmentId == shipmentId)
            .Select(x => x.PickupId).Distinct().ToListAsync(ct);
        foreach (var pid in pickups) await PickupAsync(db, tenant, pid, ct, counts);

        // ---- cobranças extras de M19 (decisão do caso de reversa) e recálculo após correção de endereço (M17)
        await ExtraChargesAsync(db, tenant, s, tz, counts, ct);
        await RepriceAsync(db, tenant, s, snapshot, freight, tz, counts, ct);

        // ---- comissões dos desfechos (PK-09)
        foreach (var o in outcomes)
        {
            var eventType = o.Kind switch
            {
                OutcomeKinds.Delivered => CommissionEvents.Delivery,
                OutcomeKinds.Attempt => CommissionEvents.Attempt,
                OutcomeKinds.Returned => CommissionEvents.Return,
                _ => null,
            };
            if (eventType is null || o.CourierId is not { } courier) continue;
            if (o.Compensated)
            {
                await ReverseCommissionsAsync(db, tenant, o.SourceId, "Desfecho compensado (M16).", ct);
                continue;
            }
            await CommissionsAsync(db, tenant, eventType, o.SourceId, courier, s.BranchId, s.ClientId, o.OccurredAt, tz,
                [(s.Id, o.VolumeIds)], counts, ct);
        }
        return counts;
    }

    // ================================================================================================ M19 e M17 (PK-09)

    private static readonly string[] ChargeableCase = [ReverseStates.Approved, ReverseStates.Scheduled, ReverseStates.Executing, ReverseStates.Partial,
        ReverseStates.Completed];

    /// <summary>
    /// Cobrança de reentrega/devolução decidida no caso de reversa (ReverseCase.ExtraCharge &gt; 0): encargo próprio,
    /// elegível desde a decisão (origem = caso). Caso recusado/cancelado antes de faturar → encargo revertido.
    /// O ID do encargo é gravado em ReverseCase.ChargeId.
    /// </summary>
    private static async Task ExtraChargesAsync(AppDbContext db, Guid tenant, Shipment s, string tz, SyncCounts counts, CancellationToken ct)
    {
        var cases = await db.ReverseCases.Where(c => c.TenantId == tenant && c.ShipmentId == s.Id && c.ExtraCharge != null && c.ExtraCharge > 0 &&
                                                     (c.Kind == ReverseKinds.Redelivery || c.Kind == ReverseKinds.Return)).ToListAsync(ct);
        foreach (var rc in cases)
        {
            var kind = rc.Kind == ReverseKinds.Redelivery ? ChargeKinds.Redelivery : ChargeKinds.Return;
            var c = await db.Charges.SingleOrDefaultAsync(x => x.TenantId == tenant && x.Kind == kind && x.SourceId == rc.Id, ct);
            var chargeable = ChargeableCase.Contains(rc.Status);
            if (c is null)
            {
                if (!chargeable) continue;
                var at = rc.DecidedAt ?? rc.UpdatedAt;
                c = new Charge
                {
                    Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = s.BranchId, ClientId = s.ClientId, ShipmentId = s.Id, SourceId = rc.Id, Kind = kind,
                    Amount = FinanceRules.Money(rc.ExtraCharge!.Value), OccurredAt = at, Competence = FinanceRules.LocalDate(at, tz), Status = ChargeStates.Eligible,
                    Reason = rc.DecisionReason, Description = $"{InvoiceRenderer.KindLabel(kind)} da encomenda {s.Ref}",
                };
                db.Charges.Add(c);
                counts.Created++;
            }
            else if (!chargeable && c.Status is ChargeStates.Pending or ChargeStates.Eligible)
            {
                await ReverseAsync(db, c, "Caso de reversa recusado ou cancelado.", ct);
                counts.Updated++;
            }
            if (rc.ChargeId != c.Id) rc.ChargeId = c.Id;
        }
    }

    private sealed record StoredInput(List<CargoVolume>? Volumes, List<string>? Extras, Guid? AreaId);

    /// <summary>
    /// Ajuste após correção de endereço aprovada com ciência do recálculo (M17, repriceAcknowledged): recalcula o frete
    /// com o cálculo do PK-05 (seleção TariffSelector + ITariffCalculator, na versão vigente no aceite) para a área atual
    /// e lança a diferença como encargo de ajuste (origem = correção). Frete ainda não faturado: o ajuste segue a
    /// elegibilidade do frete. Frete faturado: proposta de crédito/débito na fatura (dupla decisão, D07), proposta em
    /// nome de quem aprovou a correção. Preço explícito (D07) não é recalculado.
    /// </summary>
    private async Task RepriceAsync(AppDbContext db, Guid tenant, Shipment s, Tarifas.QuoteSnapshot snapshot, Charge freight, string tz, SyncCounts counts,
        CancellationToken ct)
    {
        if (snapshot.ExplicitReason is not null) return;
        var corrections = await db.AddressCorrections.AsNoTracking()
            .Where(c => c.TenantId == tenant && c.ShipmentId == s.Id && c.Status == CorrectionStates.Approved && c.RepriceAcknowledged)
            .OrderBy(c => c.DecidedAt).ThenBy(c => c.Id).ToListAsync(ct);
        if (corrections.Count == 0) return;
        var latest = corrections[^1];
        var ids = corrections.Select(c => c.Id).ToList();
        if (await db.Charges.AnyAsync(c => c.TenantId == tenant && c.Kind == ChargeKinds.Adjustment && c.SourceId == latest.Id, ct)) return;
        var input = JsonSerializer.Deserialize<StoredInput>(snapshot.InputJson, Tarifas.TariffText.Store);
        if (input?.Volumes is not { Count: > 0 } volumes) return;
        var code = snapshot.ServiceCode;
        var rows = await db.Tariffs.AsNoTracking().Where(t => t.TenantId == tenant && t.ServiceCode == code && t.Status == Tarifas.TariffStatus.Published)
            .ToListAsync(ct);
        var pick = Tarifas.TariffSelector.Pick(rows.Select(t => new Tarifas.TariffCandidate(t.Id, t.ClientId, t.BranchId, t.AreaId, t.From, t.Until, t.Status,
            t.Revision)), s.ClientId, s.BranchId, s.AreaId, snapshot.AcceptedAt);
        if (pick is null) return;
        var t = rows.Single(x => x.Id == pick.Id);
        var priced = calculator.Calculate(new Tarifas.TariffRates(t.VolumetricFactor, Tarifas.TariffText.Bands(t.BandsJson), Tarifas.TariffText.Extras(t.ExtrasJson)),
            new Tarifas.PriceInput(volumes, input.Extras ?? []));
        var previous = await db.Charges.Where(c => c.TenantId == tenant && c.Kind == ChargeKinds.Adjustment && ids.Contains(c.SourceId) &&
                                                   c.Status != ChargeStates.Reversed).SumAsync(c => c.Amount, ct);
        var delta = FinanceRules.Money(priced.Total - snapshot.Total - previous);
        if (delta == 0) return;
        var at = latest.DecidedAt ?? latest.UpdatedAt;
        var c = new Charge
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = s.BranchId, ClientId = s.ClientId, ShipmentId = s.Id, SourceId = latest.Id,
            Kind = ChargeKinds.Adjustment, Amount = delta, OccurredAt = at, Competence = FinanceRules.LocalDate(at, tz), PreviousId = freight.Id,
            Description = $"Recálculo do frete da encomenda {s.Ref} após correção de endereço", Reason = latest.DecisionReason ?? latest.Reason,
        };
        db.Charges.Add(c);
        counts.Created++;
        if (freight.Status == ChargeStates.Invoiced && freight.InvoiceId is { } invoiceId &&
            await db.Invoices.AnyAsync(i => i.TenantId == tenant && i.Id == invoiceId && i.Status != InvoiceStates.Canceled, ct) &&
            latest.ApproverId is { } approver)
        {
            var account = await db.Memberships.Where(m => m.TenantId == tenant && m.Id == approver).Select(m => m.AccountId).SingleAsync(ct);
            c.Status = ChargeStates.Pending;
            c.PendingReason = "awaiting-approval";
            c.InvoiceId = invoiceId;
            db.Ledger.Add(new LedgerEntry
            {
                Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = s.BranchId, ClientId = s.ClientId, InvoiceId = invoiceId,
                Kind = delta < 0 ? LedgerKinds.Credit : LedgerKinds.Debit, Amount = Math.Abs(delta), OccurredAt = clock.GetUtcNow(),
                Reason = $"Recálculo do frete da encomenda {s.Ref} após correção de endereço aprovada.", Status = LedgerStates.Proposed, ProposerId = approver,
                ProposerAccountId = account, ChargeId = c.Id,
            });
        }
        else if (freight.Status is ChargeStates.Eligible or ChargeStates.Invoiced)
        {
            c.Status = ChargeStates.Eligible;
        }
        else if (freight.Status == ChargeStates.Reversed)
        {
            c.Status = ChargeStates.Reversed;
            c.Reason = "Frete revertido; recálculo sem efeito.";
        }
        else
        {
            c.Status = ChargeStates.Pending;
            c.PendingReason = AwaitingFreight;
        }
    }

    // ================================================================================================ coleta

    public async Task<SyncCounts> PickupAsync(AppDbContext db, Guid tenant, Guid pickupId, CancellationToken ct, SyncCounts? counts = null)
    {
        counts ??= new SyncCounts();
        var p = await db.Pickups.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == pickupId, ct);
        if (p?.AcceptedAt is null) return counts;
        var tz = await TimezoneAsync(db, tenant, p.BranchId, ct);

        // Cobrança própria (D16): preço explícito ou adicional COLETA; "included" não gera encargo.
        if (p.ChargeJson is not null && p.PriceSource is "explicit" or "tariff")
        {
            var amount = TariffText.Parts(p.ChargeJson).Sum(x => x.Amount);
            var trigger = await TriggerAsync(db, tenant, p.ClientId, ct);
            var c = await db.Charges.SingleOrDefaultAsync(x => x.TenantId == tenant && x.Kind == ChargeKinds.Pickup && x.SourceId == p.Id, ct);
            if (c is null)
            {
                c = new Charge
                {
                    TenantId = tenant, BranchId = p.BranchId, ClientId = p.ClientId, PickupId = p.Id, SourceId = p.Id, Kind = ChargeKinds.Pickup,
                    Amount = FinanceRules.Money(amount), Description = $"Coleta {p.Ref}", OccurredAt = p.AcceptedAt.Value,
                    Competence = FinanceRules.LocalDate(p.AcceptedAt.Value, tz),
                };
                db.Charges.Add(c);
                counts.Created++;
            }
            if (c.Status != ChargeStates.Invoiced)
            {
                var before = c.Status;
                if (p.CanceledAt is not null && p.CollectedAt is null)
                {
                    await ReverseAsync(db, c, "Coleta cancelada antes da prestação.", ct);
                }
                else if (trigger == "accept")
                {
                    c.Status = ChargeStates.Eligible;
                    c.PendingReason = null;
                    c.OccurredAt = p.AcceptedAt.Value;
                    c.Competence = FinanceRules.LocalDate(p.AcceptedAt.Value, tz);
                }
                else if (p.CollectedAt is { } collected)
                {
                    c.Status = ChargeStates.Eligible;
                    c.PendingReason = null;
                    c.OutcomeId = p.Id;
                    c.OccurredAt = collected;
                    c.Competence = FinanceRules.LocalDate(collected, tz);
                }
                else
                {
                    await ToPendingAsync(db, c, p.FailedAt is not null ? OutcomeNotBillable : AwaitingOutcome, ct);
                }
                if (before != c.Status && db.Entry(c).State != EntityState.Added) counts.Updated++;
            }
        }

        // Comissão de coleta (RN-22-02): nasce no recolhimento, por encomenda vinculada ou por volume recolhido.
        if (p.CollectedAt is { } at && p.CourierId is { } courier)
        {
            var moved = await db.Movements.AsNoTracking()
                .Where(m => m.TenantId == tenant && m.SourceId == p.Id && m.Action == "pickup-collect" && m.ReversesId == null)
                .Select(m => new { m.ShipmentId, m.VolumeId }).ToListAsync(ct);
            var groups = moved.GroupBy(m => m.ShipmentId).Select(g => (g.Key, (IReadOnlyList<Guid>)g.Select(x => x.VolumeId).Distinct().ToList())).ToList();
            if (groups.Count > 0)
                await CommissionsAsync(db, tenant, CommissionEvents.Pickup, p.Id, courier, p.BranchId, p.ClientId, at, tz, groups, counts, ct);
        }
        return counts;
    }

    // ================================================================================================ comissões

    /// <summary>
    /// Gera as comissões de um evento (RN-22-01/02). Sem política vigente: pendência por encomenda (valor zero, não
    /// pagável), recalculada quando a política passa a existir. Lançamentos existentes (não pendentes) não mudam:
    /// replay não duplica nem recalcula valores já elegíveis.
    /// </summary>
    private async Task CommissionsAsync(AppDbContext db, Guid tenant, string eventType, Guid sourceId, Guid courierId, Guid branchId, Guid clientId,
        DateTimeOffset occurredAt, string tz, IReadOnlyList<(Guid ShipmentId, IReadOnlyList<Guid> VolumeIds)> units, SyncCounts counts, CancellationToken ct)
    {
        var existing = await db.Commissions.Where(c => c.TenantId == tenant && c.SourceId == sourceId && c.EventType == eventType).ToListAsync(ct);
        var policies = await db.CommissionPolicies.AsNoTracking().Where(x => x.TenantId == tenant && x.EventType == eventType)
            .Select(x => new PolicyCandidate(x.Id, x.BranchId, x.CourierId, x.EventType, x.Unit, x.Mode, x.Amount, x.Pct, x.IncludeExtras, x.From, x.Until,
                x.Revision)).ToListAsync(ct);
        var policy = CommissionMath.Pick(policies, branchId, courierId, eventType, occurredAt);
        var competence = FinanceRules.LocalDate(occurredAt, tz);

        // Pendências antigas (sem política) são refeitas quando a política existe; demais lançamentos são preservados.
        if (policy is not null)
        {
            var stale = existing.Where(c => c.Status == CommissionStates.Pending && c.PolicyId == null).ToList();
            foreach (var c in stale)
            {
                if (await db.SettlementItems.AnyAsync(i => i.TenantId == tenant && i.CommissionId == c.Id, ct)) continue;
                db.Commissions.Remove(c);
                existing.Remove(c);
            }
            if (stale.Count > 0) await db.SaveChangesAsync(ct);
        }

        foreach (var (shipmentId, volumeIds) in units)
        {
            var snapshot = await db.QuoteSnapshots.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.ShipmentId == shipmentId, ct);
            var parts = snapshot is null ? [] : TariffText.Parts(snapshot.PartsJson);
            var net = FinanceRules.Money(parts.Where(x => x.Kind != "extra").Sum(x => x.Amount));
            var gross = snapshot?.Total ?? 0m;
            if (policy is null)
            {
                if (existing.Any(c => c.SourceUnitId == shipmentId)) continue;
                var pending = new Commission
                {
                    TenantId = tenant, BranchId = branchId, ClientId = clientId, CourierId = courierId, SourceId = sourceId, EventType = eventType,
                    SourceUnitId = shipmentId, ShipmentId = shipmentId, Unit = CommissionUnits.Shipment, Base = net, Amount = 0,
                    Competence = competence, OccurredAt = occurredAt, Status = CommissionStates.Pending,
                    Reason = "Sem política de comissão vigente para o evento.", Formula = "Pendência de configuração: sem política vigente.",
                };
                db.Commissions.Add(pending);
                existing.Add(pending);
                counts.Created++;
                continue;
            }
            var baseTotal = policy.IncludeExtras ? gross : net;
            if (policy.Unit == CommissionUnits.Shipment)
            {
                if (existing.Any(c => c.SourceUnitId == shipmentId)) continue;
                var row = NewCommission(tenant, policy, eventType, sourceId, shipmentId, shipmentId, courierId, branchId, clientId, baseTotal, competence, occurredAt);
                db.Commissions.Add(row);
                existing.Add(row);
                counts.Created++;
                continue;
            }
            // Modo volume: rateio do frete pelo peso faturável individual entre todos os volumes da encomenda.
            var volumes = await db.Volumes.AsNoTracking().Where(v => v.TenantId == tenant && v.ShipmentId == shipmentId).OrderBy(v => v.Ordinal).ToListAsync(ct);
            var factor = snapshot?.TariffId is { } tid
                ? await db.Tariffs.AsNoTracking().Where(t => t.TenantId == tenant && t.Id == tid).Select(t => t.VolumetricFactor).SingleOrDefaultAsync(ct)
                : 0m;
            var shares = CommissionMath.Split(baseTotal, volumes.Select(v => new ShareVolume(v.Id, v.Ordinal,
                CommissionMath.BillableKg(v.WeightKg, v.LengthCm, v.WidthCm, v.HeightCm, factor))).ToList());
            foreach (var vid in volumeIds)
            {
                if (existing.Any(c => c.SourceUnitId == vid) || !shares.TryGetValue(vid, out var share)) continue;
                var row = NewCommission(tenant, policy, eventType, sourceId, vid, shipmentId, courierId, branchId, clientId, share, competence, occurredAt);
                db.Commissions.Add(row);
                existing.Add(row);
                counts.Created++;
            }
        }
    }

    private static Commission NewCommission(Guid tenant, PolicyCandidate p, string eventType, Guid sourceId, Guid unitId, Guid shipmentId, Guid courierId,
        Guid branchId, Guid clientId, decimal unitBase, DateOnly competence, DateTimeOffset occurredAt) => new()
    {
        TenantId = tenant, BranchId = branchId, ClientId = clientId, CourierId = courierId, PolicyId = p.Id, SourceId = sourceId, EventType = eventType,
        SourceUnitId = unitId, ShipmentId = shipmentId, Unit = p.Unit, Base = FinanceRules.Money(unitBase), Amount = CommissionMath.Amount(p, unitBase),
        Competence = competence, OccurredAt = occurredAt, Status = CommissionStates.Eligible, Formula = CommissionMath.Formula(p, unitBase, eventType, p.Revision),
    };

    /// <summary>Reverte as comissões ainda não comprometidas de uma origem (retira de rascunho de acerto).</summary>
    public async Task<int> ReverseCommissionsAsync(AppDbContext db, Guid tenant, Guid sourceId, string reason, CancellationToken ct)
    {
        var rows = await db.Commissions.Where(c => c.TenantId == tenant && c.SourceId == sourceId &&
                                                   (c.Status == CommissionStates.Pending || c.Status == CommissionStates.Eligible) &&
                                                   c.EventType != CommissionEvents.Compensation).ToListAsync(ct);
        foreach (var c in rows)
        {
            var item = await db.SettlementItems.SingleOrDefaultAsync(i => i.TenantId == tenant && i.CommissionId == c.Id, ct);
            if (item is not null)
            {
                db.SettlementItems.Remove(item);
                var st = await db.Settlements.SingleAsync(x => x.TenantId == tenant && x.Id == item.SettlementId, ct);
                st.Total = FinanceRules.Money(st.Total - item.Amount);
            }
            if (c.Status == CommissionStates.Pending) c.Amount = 0;
            c.Status = CommissionStates.Reversed;
            c.Reason = reason;
        }
        return rows.Count;
    }

    // ================================================================================================ transições de encargo

    /// <summary>Retira o encargo de um rascunho (o item é desfeito e o total do rascunho recalculado).</summary>
    public static async Task DetachFromDraftAsync(AppDbContext db, Charge c, CancellationToken ct)
    {
        if (c.InvoiceId is not { } invoiceId) return;
        var invoice = await db.Invoices.SingleOrDefaultAsync(i => i.TenantId == c.TenantId && i.Id == invoiceId, ct);
        if (invoice is null || invoice.Status != InvoiceStates.Draft) return;
        var item = await db.InvoiceItems.SingleOrDefaultAsync(i => i.TenantId == c.TenantId && i.ChargeId == c.Id, ct);
        if (item is not null)
        {
            db.InvoiceItems.Remove(item);
            invoice.BilledTotal = FinanceRules.Money(invoice.BilledTotal - item.Amount);
            invoice.Balance = invoice.BilledTotal;
        }
        c.InvoiceId = null;
    }

    internal static async Task ReverseAsync(AppDbContext db, Charge c, string reason, CancellationToken ct)
    {
        if (c.Status == ChargeStates.Reversed) return;
        await DetachFromDraftAsync(db, c, ct);
        c.Status = ChargeStates.Reversed;
        c.PendingReason = null;
        c.Reason ??= reason;
    }

    internal static async Task ToPendingAsync(AppDbContext db, Charge c, string pendingReason, CancellationToken ct)
    {
        if (c.Status == ChargeStates.Reversed) return;
        await DetachFromDraftAsync(db, c, ct);
        c.Status = ChargeStates.Pending;
        c.PendingReason = pendingReason;
        c.OutcomeId = null;
    }

    // ================================================================================================ escopo

    /// <summary>Reavalia as encomendas e coletas aceitas de um recorte (sincronização manual e criação de rascunho).</summary>
    public async Task<(int Shipments, int Pickups, SyncCounts Counts)> ScopeAsync(AppDbContext db, Guid tenant, Guid? branchId, Guid? clientId,
        IReadOnlyCollection<Guid>? branches, int limit, CancellationToken ct)
    {
        var counts = new SyncCounts();
        var since = clock.GetUtcNow().AddDays(-400);
        var ships = db.Shipments.AsNoTracking().Where(x => x.TenantId == tenant && x.AcceptedAt != null && x.AcceptedAt >= since);
        var picks = db.Pickups.AsNoTracking().Where(x => x.TenantId == tenant && x.AcceptedAt != null && x.AcceptedAt >= since && x.ChargeJson != null);
        if (branchId is { } b)
        {
            ships = ships.Where(x => x.BranchId == b);
            picks = picks.Where(x => x.BranchId == b);
        }
        else if (branches is not null)
        {
            ships = ships.Where(x => branches.Contains(x.BranchId));
            picks = picks.Where(x => branches.Contains(x.BranchId));
        }
        if (clientId is { } c)
        {
            ships = ships.Where(x => x.ClientId == c);
            picks = picks.Where(x => x.ClientId == c);
        }
        // Somente o que ainda pode mudar: sem encargo de frete ou com encargo não faturado.
        var shipmentIds = await ships.Where(x => !db.Charges.Any(ch => ch.TenantId == tenant && ch.ShipmentId == x.Id && ch.Kind == ChargeKinds.Freight &&
                                                                        (ch.Status == ChargeStates.Invoiced || ch.Status == ChargeStates.Reversed)) ||
                                                 db.PriceAdjustments.Any(a => a.TenantId == tenant && a.ShipmentId == x.Id && a.Status == "pending") ||
                                                 db.ReverseCases.Any(r => r.TenantId == tenant && r.ShipmentId == x.Id && r.ExtraCharge > 0 && r.ChargeId == null) ||
                                                 db.AddressCorrections.Any(a => a.TenantId == tenant && a.ShipmentId == x.Id && a.Status == CorrectionStates.Approved &&
                                                                                a.RepriceAcknowledged && !db.Charges.Any(ch => ch.TenantId == tenant && ch.SourceId == a.Id)))
            .OrderByDescending(x => x.AcceptedAt).Select(x => x.Id).Take(limit).ToListAsync(ct);
        var pickupIds = await picks.Where(x => !db.Charges.Any(ch => ch.TenantId == tenant && ch.PickupId == x.Id && ch.Kind == ChargeKinds.Pickup &&
                                                                      (ch.Status == ChargeStates.Invoiced || ch.Status == ChargeStates.Reversed)))
            .OrderByDescending(x => x.AcceptedAt).Select(x => x.Id).Take(limit).ToListAsync(ct);
        foreach (var id in shipmentIds) await ShipmentAsync(db, tenant, id, ct, counts);
        foreach (var id in pickupIds) await PickupAsync(db, tenant, id, ct, counts);
        await db.SaveChangesAsync(ct);
        return (shipmentIds.Count, pickupIds.Count, counts);
    }
}

/// <summary>
/// Consumidor de outbox "faturamento.sincronizacao": reavalia encargos e comissões da encomenda/coleta do evento. O
/// recibo do dispatcher garante um efeito por evento; a chave única dos efeitos torna o replay inócuo (NT-06). Falha
/// aqui não derruba os demais consumidores do evento (savepoint + descarte das mudanças do faturamento); a
/// sincronização manual e a criação de rascunho reavaliam o recorte.
/// </summary>
/// Singleton (o despacho do outbox é singleton): resolve o BillingSync em um escopo próprio a cada evento.
public sealed class BillingSyncConsumer(IServiceScopeFactory scopes, ILogger<BillingSyncConsumer> log) : IEventConsumer
{
    public const string ConsumerName = "faturamento.sincronizacao";
    private static readonly HashSet<string> Types =
    [
        "entrega.evento", "coleta.aceita", "custodia.movimentada", "devolucao.evento",
        // PK-09 · Contracts.cs (ExecutionEvents): payload com shipmentId.
        "execucao.tentativa", "execucao.encerramento", "execucao.reversa", "execucao.devolucao", "execucao.perda",
    ];

    public string Name => ConsumerName;
    public bool Handles(string eventType) => Types.Contains(eventType);

    public async Task ConsumeAsync(AppDbContext db, OutboxMessage message, EventPayload payload, CancellationToken ct)
    {
        var tx = db.Database.CurrentTransaction;
        const string savepoint = "faturamento_sync";
        if (tx is not null) await tx.CreateSavepointAsync(savepoint, ct);
        await using var scope = scopes.CreateAsyncScope();
        var sync = scope.ServiceProvider.GetRequiredService<BillingSync>();
        try
        {
            if (message.AggregateType == "shipment") await sync.ShipmentAsync(db, message.TenantId, message.AggregateId, ct);
            else if (payload.Data.TryGetValue("shipmentId", out var raw) && Guid.TryParse(raw, out var shipmentId))
                await sync.ShipmentAsync(db, message.TenantId, shipmentId, ct);
            else if (message.AggregateType == "pickup") await sync.PickupAsync(db, message.TenantId, message.AggregateId, ct);
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && tx is not null)
        {
            await tx.RollbackToSavepointAsync(savepoint, ct);
            foreach (var entry in db.ChangeTracker.Entries().Where(e => e.Entity is Charge or Commission or Invoice or InvoiceItem or SettlementItem or Settlement
                                                                        or PriceAdjustment or LedgerEntry or Entregas.ReverseCase && e.State != EntityState.Unchanged && e.State != EntityState.Detached).ToList())
                entry.State = EntityState.Detached;
            log.LogWarning("Sincronização financeira do evento {EventId} falhou: {Error}", message.Id, ex.GetType().Name);
        }
    }
}
