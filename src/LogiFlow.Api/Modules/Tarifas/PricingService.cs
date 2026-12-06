using System.Globalization;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Organizacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Tarifas;

/// <summary>
/// M07 · seleção (RN-07-01), simulação/cotação (EP-07-05), captura do snapshot no aceite (RN-07-03, contrato do PK-04) e
/// ajuste justificado (EP-07-06). O cálculo é delegado ao núcleo puro <see cref="ITariffCalculator"/>.
/// </summary>
public sealed class PricingService(
    CadastroKit kit, AuditWriter audit, IServiceCatalog services, IClientCatalog clients, ITariffCalculator calculator,
    Idempotency idempotency, IShipmentPricingProbe shipments, IEnumerable<IInvoicedAdjustmentSink> invoicedSinks) : IPricingService
{
    private readonly AppDbContext db = kit.Db;

    /// <summary>Validade da cotação administrativa (RN-07-03).</summary>
    public static readonly TimeSpan QuoteTtl = TimeSpan.FromMinutes(15);

    private static readonly TimeZoneInfo Operation = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    // ================================================================== seleção e cálculo

    public async Task<ResolvedTariff?> ResolveAsync(Guid serviceId, Guid clientId, Guid branchId, Guid? areaId, DateTimeOffset at,
        CancellationToken ct)
    {
        var service = await services.FindVersionAsync(serviceId, ct);
        if (service is null) return null;
        var tenant = kit.Tenant;
        var code = service.Code;
        var rows = await db.Tariffs.AsNoTracking()
            .Where(t => t.TenantId == tenant && t.ServiceCode == code && t.Status == TariffStatus.Published && t.From <= at &&
                        (t.Until == null || t.Until > at) && (t.ClientId == null || t.ClientId == clientId) &&
                        (t.BranchId == null || t.BranchId == branchId) && (t.AreaId == null || t.AreaId == areaId))
            .ToListAsync(ct);
        var pick = TariffSelector.Pick(rows.Select(t => new TariffCandidate(t.Id, t.ClientId, t.BranchId, t.AreaId, t.From, t.Until, t.Status, t.Revision)),
            clientId, branchId, areaId, at);
        if (pick is null) return null;
        var row = rows.Single(t => t.Id == pick.Id);
        return new ResolvedTariff(row.Id, row.Name, row.Revision, row.ServiceId, row.ServiceCode, row.BranchId, row.ClientId, row.AreaId, row.From,
            row.Until, new TariffRates(row.VolumetricFactor, TariffText.Bands(row.BandsJson), TariffText.Extras(row.ExtrasJson)));
    }

    public async Task<PriceQuote> PriceAsync(PricingRequest request, DateTimeOffset at, CancellationToken ct)
    {
        var tariff = await ResolveAsync(request.ServiceId, request.ClientId, request.BranchId, request.AreaId, at, ct)
                     ?? throw new ProblemException(422, "TARIFA_AUSENTE",
                         "Não há tarifa publicada vigente para este serviço, cliente e filial. Publique uma tarifa ou use preço explícito autorizado.");
        return new PriceQuote(tariff, calculator.Calculate(tariff.Rates, request.Input));
    }

    /// <summary>Volumes de VolumeInput (tipos.md): ordinais 1…N únicos, peso dec3 e dimensões dec2 positivos, até 100.</summary>
    public static List<CargoVolume> ParseVolumes(IReadOnlyList<VolumeInput>? volumes)
    {
        var list = volumes ?? [];
        if (list.Count == 0) throw Errors.Field("/volumes", "obrigatorio", "Informe ao menos um volume.");
        if (list.Count > TariffMath.MaxVolumes) throw Errors.Field("/volumes", "limite", $"Use até {TariffMath.MaxVolumes} volumes.");
        var ordinals = new HashSet<int>();
        var result = new List<CargoVolume>();
        for (var i = 0; i < list.Count; i++)
        {
            var v = list[i];
            if (v.Ordinal is not { } ord || ord < 1 || ord > list.Count || !ordinals.Add(ord))
                throw Errors.Field($"/volumes/{i}/ordinal", "invalido", "Ordinais de 1 a N, sem repetição.");
            result.Add(new CargoVolume(
                CadastroValidation.PositiveDecimal($"/volumes/{i}/weightKg", v.WeightKg, 3, 100_000m),
                CadastroValidation.PositiveDecimal($"/volumes/{i}/lengthCm", v.LengthCm, 2, 10_000m),
                CadastroValidation.PositiveDecimal($"/volumes/{i}/widthCm", v.WidthCm, 2, 10_000m),
                CadastroValidation.PositiveDecimal($"/volumes/{i}/heightCm", v.HeightCm, 2, 10_000m)));
        }
        return result;
    }

    private static List<string> ParseExtras(IReadOnlyList<string>? codes)
    {
        var list = codes ?? [];
        if (list.Count > 30) throw Errors.Field("/extraCodes", "limite", "Use até 30 extras.");
        return list.Select((c, i) => OrgValidation.Code($"/extraCodes/{i}", c)).ToList();
    }

    // ================================================================== EP-07-05 · cotação

    public QuoteView ToView(Quote q, ResolvedTariff tariff, PriceBreakdown b) => new(
        q.Id, q.TariffId, TariffText.Parts(q.PartsJson).Select(TariffText.ToView).ToList(), TariffMath.Dec(q.ActualKg), TariffMath.Dec(q.BillableKg),
        TariffMath.Dec(q.CubicM), TariffMath.MoneyText(q.Total), q.ExpiresAt, TariffMath.Dec(b.VolumetricKg), Applied(tariff), Band(b),
        tariff.Rates.Extras.Select(TariffText.ToView).ToList());

    private static AppliedTariffView Applied(ResolvedTariff t) => new(t.Id, t.Name, t.Revision, t.ServiceCode, t.BranchId, t.ClientId, t.AreaId,
        t.From, t.Until, TariffMath.Dec(t.Rates.VolumetricFactor));

    private static AppliedBandView Band(PriceBreakdown b) => new(b.BandIndex, TariffMath.Dec(b.Band.FromKg),
        b.Band.ToKg is { } to ? TariffMath.Dec(to) : null, TariffMath.MoneyText(b.Band.Base), TariffMath.MoneyText(b.Band.Minimum),
        TariffMath.Dec(b.Band.AllowanceKg), TariffMath.MoneyText(b.Band.RatePerKg));

    private async Task<PricingRequest> ValidateRequestAsync(Guid serviceId, Guid clientId, Guid branchId, Guid? areaId,
        IReadOnlyList<VolumeInput>? volumes, IReadOnlyList<string>? extraCodes, CancellationToken ct)
    {
        var cargo = ParseVolumes(volumes);
        var extras = ParseExtras(extraCodes);
        if (!kit.InScope(branchId)) throw Errors.Forbidden("A filial está fora do seu alcance.");
        var tenant = kit.Tenant;
        if (!await db.Branches.AsNoTracking().AnyAsync(b => b.TenantId == tenant && b.Id == branchId, ct))
            throw Errors.Field("/branchId", "inexistente", "Filial inexistente.");
        if (await services.FindVersionAsync(serviceId, ct) is null) throw Errors.Field("/serviceId", "inexistente", "Serviço inexistente.");
        if (await clients.FindAsync(clientId, ct) is null) throw Errors.Field("/clientId", "inexistente", "Cliente inexistente.");
        if (areaId is { } aid)
        {
            var areaBranch = await db.Areas.AsNoTracking().Where(a => a.TenantId == tenant && a.Id == aid).Select(a => (Guid?)a.BranchId)
                .SingleOrDefaultAsync(ct) ?? throw Errors.Field("/areaId", "inexistente", "Área inexistente.");
            if (areaBranch != branchId) throw Errors.Field("/areaId", "outra-filial", "A área não pertence à filial informada.");
        }
        if (!await clients.CanOrderAsync(clientId, branchId, ct))
            throw new ProblemException(422, "REGRA_VIOLADA", "O cliente não pode contratar nesta filial.",
                [new FieldError("/branchId", "sem-vinculo", "Cliente inativo, filial inativa ou cliente sem associação com a filial.")]);
        return new PricingRequest(serviceId, clientId, branchId, areaId, new PriceInput(cargo, extras));
    }

    /// <summary>EP-07-05: calcula com a versão vigente e registra a cotação (15 min). Idempotency-Key obrigatório.</summary>
    public async Task<QuoteView> QuoteAsync(QuoteInput input, CancellationToken ct)
    {
        var request = await ValidateRequestAsync(input.ServiceId!.Value, input.ClientId!.Value, input.BranchId!.Value, input.AreaId,
            input.Volumes, input.ExtraCodes, ct);
        var canonical = new
        {
            request.ServiceId, request.ClientId, request.BranchId, request.AreaId,
            volumes = request.Input.Volumes, extras = request.Input.ExtraCodes,
        };
        var hash = Idempotency.HashOf("tarifas.quote", canonical);
        var (result, _) = await idempotency.RunAsync("tarifas.quote", canonical, async () =>
        {
            var now = kit.Now;
            var priced = await PriceAsync(request, now, ct);
            var q = new Quote
            {
                TenantId = kit.Tenant, BranchId = request.BranchId, ClientId = request.ClientId, AreaId = request.AreaId,
                ServiceId = request.ServiceId, TariffId = priced.Tariff.Id, RequestHash = hash, InputJson = TariffText.Json(canonical),
                PartsJson = TariffText.Json(priced.Breakdown.Parts), ActualKg = priced.Breakdown.ActualKg, BillableKg = priced.Breakdown.BillableKg,
                CubicM = priced.Breakdown.CubicM, Total = priced.Breakdown.Total, ExpiresAt = now + QuoteTtl,
            };
            db.Quotes.Add(q);
            await db.SaveChangesAsync(ct);
            return new Idempotency.Replay(q.Id.ToString(), 201);
        }, ct);
        return await GetQuoteAsync(Guid.Parse(result.ResultRef!), ct);
    }

    private async Task<QuoteView> GetQuoteAsync(Guid id, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var q = await db.Quotes.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct) ?? throw Errors.NotFound();
        var t = await db.Tariffs.AsNoTracking().SingleAsync(x => x.TenantId == tenant && x.Id == q.TariffId, ct);
        var resolved = new ResolvedTariff(t.Id, t.Name, t.Revision, t.ServiceId, t.ServiceCode, t.BranchId, t.ClientId, t.AreaId, t.From, t.Until,
            new TariffRates(t.VolumetricFactor, TariffText.Bands(t.BandsJson), TariffText.Extras(t.ExtrasJson)));
        var input = System.Text.Json.JsonSerializer.Deserialize<StoredQuoteInput>(q.InputJson, TariffText.Store)!;
        // Recompõe faixa e peso cubado da própria versão (determinístico).
        var b = calculator.Calculate(resolved.Rates, new PriceInput(input.Volumes, input.Extras));
        return ToView(q, resolved, b);
    }

    private sealed record StoredQuoteInput(List<CargoVolume> Volumes, List<string> Extras);

    // ================================================================== captura no aceite (contrato PK-04)

    public static PriceSnapshotView ToView(QuoteSnapshot s) => new(s.Id, s.ShipmentId, s.BranchId, s.ClientId, s.ServiceId, s.ServiceCode,
        s.TariffId, s.TariffRevision, s.QuoteId, TariffText.Parts(s.PartsJson).Select(TariffText.ToView).ToList(), TariffMath.Dec(s.ActualKg),
        TariffMath.Dec(s.BillableKg), TariffMath.Dec(s.CubicM), TariffMath.MoneyText(s.Total), s.AcceptedAt, s.ExplicitReason);

    public async Task<PriceSnapshotView?> FindSnapshotAsync(Guid shipmentId, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var s = await db.QuoteSnapshots.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.ShipmentId == shipmentId, ct);
        return s is null ? null : ToView(s);
    }

    public async Task<PriceSnapshotView> CaptureAsync(PriceCaptureRequest request, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        await kit.LockAsync("price-snapshot:" + request.ShipmentId, ct);
        if (await FindSnapshotAsync(request.ShipmentId, ct) is { } existing) return existing;

        var p = request.Pricing;
        var service = await services.FindVersionAsync(p.ServiceId, ct) ?? throw Errors.Field("/serviceId", "inexistente", "Serviço inexistente.");
        var input = new { volumes = p.Input.Volumes, extras = p.Input.ExtraCodes, p.AreaId };
        QuoteSnapshot snapshot;
        if (request.Explicit is { } explicitPrice)
        {
            // D07: preço explícito apenas por supervisor autorizado (aceite + ajuste de preço: TA/OS) e com motivo.
            if (!kit.Rc.Has("encomendas.accept") || !kit.Rc.Has("tarifas.adjust"))
                throw Errors.Forbidden("Preço explícito exige supervisor autorizado.");
            var reason = OrgValidation.Text("/reason", explicitPrice.Reason, 1000);
            if (explicitPrice.Amount < 0 || TariffMath.Money(explicitPrice.Amount) != explicitPrice.Amount)
                throw Errors.Field("/explicitPrice", "invalido", "Informe um valor não negativo em reais, com até 2 casas decimais.");
            var tariff = await ResolveAsync(p.ServiceId, p.ClientId, p.BranchId, p.AreaId, request.AcceptedAt, ct);
            snapshot = new QuoteSnapshot
            {
                TariffId = tariff?.Id, TariffRevision = tariff?.Revision, ExplicitReason = reason, Total = explicitPrice.Amount,
                PartsJson = TariffText.Json(new List<MoneyPart> { new("explicit", "Preço explícito autorizado", explicitPrice.Amount) }),
                ActualKg = TariffMath.Kg(p.Input.Volumes.Sum(v => v.WeightKg)), CubicM = TariffMath.Cubic(p.Input.Volumes.Sum(v => v.CubicM)),
            };
            snapshot.BillableKg = tariff is null ? snapshot.ActualKg : Math.Max(snapshot.ActualKg, TariffMath.Kg(snapshot.CubicM * tariff.Rates.VolumetricFactor));
        }
        else
        {
            var priced = await PriceAsync(p, request.AcceptedAt, ct);
            if (request.QuoteId is { } quoteId)
            {
                // Aceitação recalcula e compara com a cotação (mesmo vencida, revalida contra as regras vigentes).
                var quote = await db.Quotes.AsNoTracking().SingleOrDefaultAsync(q => q.TenantId == tenant && q.Id == quoteId, ct)
                            ?? throw Errors.Field("/quoteId", "inexistente", "Cotação inexistente.");
                if (quote.ClientId != p.ClientId || quote.BranchId != p.BranchId)
                    throw Errors.Field("/quoteId", "outra-operacao", "A cotação pertence a outro cliente ou filial.");
                if (quote.Total != priced.Breakdown.Total || quote.TariffId != priced.Tariff.Id)
                {
                    var current = new Quote
                    {
                        Id = quote.Id, TariffId = priced.Tariff.Id, PartsJson = TariffText.Json(priced.Breakdown.Parts), ActualKg = priced.Breakdown.ActualKg,
                        BillableKg = priced.Breakdown.BillableKg, CubicM = priced.Breakdown.CubicM, Total = priced.Breakdown.Total,
                        ExpiresAt = kit.Now + QuoteTtl,
                    };
                    throw new PriceDivergenceException(ToView(current, priced.Tariff, priced.Breakdown));
                }
            }
            snapshot = new QuoteSnapshot
            {
                TariffId = priced.Tariff.Id, TariffRevision = priced.Tariff.Revision, QuoteId = request.QuoteId,
                PartsJson = TariffText.Json(priced.Breakdown.Parts), ActualKg = priced.Breakdown.ActualKg, BillableKg = priced.Breakdown.BillableKg,
                CubicM = priced.Breakdown.CubicM, Total = priced.Breakdown.Total,
            };
        }
        snapshot.TenantId = tenant;
        snapshot.BranchId = p.BranchId;
        snapshot.ClientId = p.ClientId;
        snapshot.ShipmentId = request.ShipmentId;
        snapshot.ServiceId = service.Id;
        snapshot.ServiceCode = service.Code;
        snapshot.AcceptedAt = request.AcceptedAt;
        snapshot.InputJson = TariffText.Json(input);
        db.QuoteSnapshots.Add(snapshot);
        await kit.SaveAsync(ct, "A encomenda já tem preço capturado.");
        audit.Record("tarifas.snapshot.capture", "quote_snapshot", snapshot.Id,
        [
            new FieldChange("shipmentId", null, request.ShipmentId.ToString()), new FieldChange("tariffId", null, snapshot.TariffId?.ToString()),
            new FieldChange("total", null, TariffMath.MoneyText(snapshot.Total)),
        ], snapshot.ExplicitReason, branchId: snapshot.BranchId, clientId: snapshot.ClientId);
        await db.SaveChangesAsync(ct);
        return ToView(snapshot);
    }

    // ================================================================== EP-07-06 · ajuste justificado

    public static ChargeView ToView(PriceAdjustment a) => new(a.Id, a.Version, a.CreatedAt, a.UpdatedAt, a.BranchId, a.ClientId, a.ShipmentId,
        null, a.SnapshotId, "adjustment", TariffMath.MoneyText(a.Amount), a.Competence, a.Status, null, a.Reason, a.CreatedBy);

    private async Task<PricedShipment> VisibleShipmentAsync(Guid shipmentId, CancellationToken ct)
    {
        var s = await shipments.FindAsync(shipmentId, ct);
        if (s is null || !kit.InScope(s.BranchId)) throw Errors.NotFound();
        return s;
    }

    /// <summary>Leitura de apoio do TL-07-02: snapshot, ajustes e total corrente da encomenda.</summary>
    public async Task<ShipmentPriceView> GetShipmentPriceAsync(Guid shipmentId, CancellationToken ct)
    {
        var shipment = await VisibleShipmentAsync(shipmentId, ct);
        var snapshot = await FindSnapshotAsync(shipmentId, ct) ?? throw Errors.State("A encomenda ainda não tem preço capturado no aceite.");
        var tenant = kit.Tenant;
        var adjustments = await db.PriceAdjustments.AsNoTracking().Where(a => a.TenantId == tenant && a.ShipmentId == shipmentId)
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id).ToListAsync(ct);
        var total = decimal.Parse(snapshot.Total, CultureInfo.InvariantCulture) + adjustments.Where(a => a.Status != "cancelled").Sum(a => a.Amount);
        return new ShipmentPriceView(shipmentId, shipment.Version, shipment.Invoiced, snapshot, adjustments.Select(ToView).ToList(),
            TariffMath.MoneyText(total));
    }

    /// <summary>
    /// EP-07-06 (RN-07-03): ajuste por supervisor autorizado com motivo, como item separado (ator e motivo na trilha).
    /// If-Match da encomenda e Idempotency-Key; a chave também é invariante durável (repetição não duplica encargo).
    /// Encomenda já faturada segue para M21 (PK-10); total resultante negativo é vedado.
    /// </summary>
    public async Task<(ChargeView View, bool Created)> AdjustAsync(Guid shipmentId, AdjustmentInput input, CancellationToken ct)
    {
        var delta = TariffText.Parse("/delta", input.Delta, 2, 1_000_000m, allowNegative: true, allowZero: false);
        var reason = OrgValidation.Text("/reason", input.Reason, 1000);
        if (reason.Length < 5) throw Errors.Field("/reason", "curto", "Descreva o motivo com ao menos 5 caracteres.");
        var requestKey = Guid.TryParse(kit.Request.Headers[Idempotency.Header].ToString(), out var k) ? k : Guid.Empty;
        ChargeView? fresh = null;
        var (result, replayed) = await idempotency.RunAsync("tarifas.adjust", new { shipmentId, delta, reason }, async () =>
        {
            fresh = await AdjustCoreAsync(shipmentId, delta, reason, requestKey, ct);
            return new Idempotency.Replay(fresh.Id.ToString(), 201);
        }, ct);
        if (!replayed) return (fresh!, true);
        var tenant = kit.Tenant;
        var id = Guid.Parse(result.ResultRef!);
        var stored = await db.PriceAdjustments.AsNoTracking().SingleOrDefaultAsync(a => a.TenantId == tenant && a.Id == id, ct);
        if (stored is not null) return (ToView(stored), true);
        // PK-10: ajuste de encomenda faturada encaminhado ao faturamento (encargo + proposta de crédito/débito).
        foreach (var sink in invoicedSinks.Reverse())
            if (await sink.FindAsync(id, ct) is { } charge) return (charge, true);
        throw Errors.State("O ajuste foi encaminhado ao faturamento (M21); consulte os encargos da encomenda.");
    }

    private async Task<ChargeView> AdjustCoreAsync(Guid shipmentId, decimal delta, string reason, Guid requestKey, CancellationToken ct)
    {
        var shipment = await VisibleShipmentAsync(shipmentId, ct);
        kit.RequireMatch(shipment.Version);
        await kit.LockAsync("price-adjust:" + shipmentId, ct);
        var tenant = kit.Tenant;
        var snapshot = await db.QuoteSnapshots.AsNoTracking().SingleOrDefaultAsync(s => s.TenantId == tenant && s.ShipmentId == shipmentId, ct)
                       ?? throw Errors.State("A encomenda ainda não tem preço capturado no aceite.");
        var duplicate = await db.PriceAdjustments.AsNoTracking()
            .SingleOrDefaultAsync(a => a.TenantId == tenant && a.ShipmentId == shipmentId && a.RequestKey == requestKey, ct);
        if (duplicate is not null) return ToView(duplicate);
        if (shipment.Invoiced)
        {
            var sink = invoicedSinks.LastOrDefault()
                       ?? throw Errors.State("Encomenda já faturada: o ajuste segue como ajuste ou estorno no faturamento (M21), ainda indisponível.");
            return await sink.AdjustInvoicedAsync(shipment, ToView(snapshot), delta, reason, requestKey, ct);
        }
        var current = snapshot.Total + await db.PriceAdjustments.AsNoTracking()
            .Where(a => a.TenantId == tenant && a.ShipmentId == shipmentId && a.Status != "cancelled").SumAsync(a => a.Amount, ct);
        if (current + delta < 0) throw Errors.Rule("O ajuste deixaria o preço da encomenda negativo.");
        var local = TimeZoneInfo.ConvertTime(kit.Now, Operation);
        var adjustment = new PriceAdjustment
        {
            TenantId = tenant, BranchId = shipment.BranchId, ClientId = shipment.ClientId, ShipmentId = shipmentId, SnapshotId = snapshot.Id,
            Amount = delta, Reason = reason, Competence = local.ToString("yyyy-MM", CultureInfo.InvariantCulture), RequestKey = requestKey,
        };
        db.PriceAdjustments.Add(adjustment);
        await kit.SaveAsync(ct, "Ajuste já registrado com esta chave.");
        audit.Record("tarifas.adjust", "price_adjustment", adjustment.Id,
        [
            new FieldChange("shipmentId", null, shipmentId.ToString()), new FieldChange("amount", null, TariffMath.MoneyText(delta)),
            new FieldChange("total", TariffMath.MoneyText(current), TariffMath.MoneyText(current + delta)),
        ], reason, branchId: shipment.BranchId, clientId: shipment.ClientId);
        await db.SaveChangesAsync(ct);
        return ToView(adjustment);
    }
}
