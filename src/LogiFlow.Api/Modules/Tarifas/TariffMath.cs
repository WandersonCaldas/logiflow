using System.Globalization;
using LogiFlow.Api.Infrastructure.Http;

namespace LogiFlow.Api.Modules.Tarifas;

// =====================================================================================================================
// PK-05 · M07 — núcleo puro e determinístico do cálculo de frete (RN-07-01, RN-07-02). Sem banco, relógio ou contexto:
// a mesma entrada produz sempre a mesma composição. Consumido pelo simulador (EP-07-05), pelo aceite do PK-04
// (IPricingService.CaptureAsync) e pelos testes unitários de faixas, prioridade e arredondamento.
// =====================================================================================================================

/// <summary>TariffBand (tipos.md): faixa semiaberta [FromKg, ToKg); ToKg nulo somente na última (aberta).</summary>
public sealed record TariffBandDef(decimal FromKg, decimal? ToKg, decimal Base, decimal Minimum, decimal AllowanceKg, decimal RatePerKg)
{
    public bool Contains(decimal kg) => kg >= FromKg && (ToKg is null || kg < ToKg.Value);
}

/// <summary>TariffExtra (tipos.md): valor fixo por encomenda, código único na versão.</summary>
public sealed record TariffExtraDef(string Code, string Label, decimal Amount);

/// <summary>Parâmetros de cálculo de uma versão de tarifa.</summary>
public sealed record TariffRates(decimal VolumetricFactor, IReadOnlyList<TariffBandDef> Bands, IReadOnlyList<TariffExtraDef> Extras);

/// <summary>Volume validado (kg e cm).</summary>
public sealed record CargoVolume(decimal WeightKg, decimal LengthCm, decimal WidthCm, decimal HeightCm)
{
    public decimal CubicM => LengthCm * WidthCm * HeightCm / 1_000_000m;
}

/// <summary>Entrada do cálculo: volumes e extras solicitados (códigos).</summary>
public sealed record PriceInput(IReadOnlyList<CargoVolume> Volumes, IReadOnlyList<string> ExtraCodes);

/// <summary>MoneyPart (tipos.md). Kinds: base, excess, minimum, extra, explicit, adjustment.</summary>
public sealed record MoneyPart(string Kind, string Label, decimal Amount, string? Code = null);

/// <summary>Composição calculada (todas as grandezas já arredondadas).</summary>
public sealed record PriceBreakdown(
    decimal ActualKg, decimal CubicM, decimal VolumetricKg, decimal BillableKg, int BandIndex, TariffBandDef Band,
    IReadOnlyList<MoneyPart> Parts, decimal Total);

/// <summary>Candidata à seleção (RN-07-01). Status draft/published; vigência semiaberta [From, Until).</summary>
public sealed record TariffCandidate(
    Guid Id, Guid? ClientId, Guid? BranchId, Guid? AreaId, DateTimeOffset From, DateTimeOffset? Until, string Status, int Revision);

public static class TariffStatus
{
    public const string Draft = "draft";
    public const string Published = "published";

    // Situação computada por vigência (TariffView.situation).
    public const string Scheduled = "scheduled";
    public const string Current = "current";
    public const string Expired = "expired";

    public static string Situation(string status, DateTimeOffset from, DateTimeOffset? until, DateTimeOffset now) =>
        status != Published ? Draft : from > now ? Scheduled : until is { } u && u <= now ? Expired : Current;
}

public static class TariffMath
{
    public const int MaxVolumes = 100;

    /// <summary>Arredondamento ao centavo, médio afastando de zero (RN-07-02).</summary>
    public static decimal Money(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    public static decimal Kg(decimal v) => Math.Round(v, 3, MidpointRounding.AwayFromZero);

    public static decimal Cubic(decimal v) => Math.Round(v, 6, MidpointRounding.AwayFromZero);

    public static string MoneyText(decimal v) => Money(v).ToString("0.00", CultureInfo.InvariantCulture);

    public static string Dec(decimal v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>
    /// RN-07-02. Peso faturável = maior entre peso real total e m³ × fator. Faixa [início, fim) contendo o peso faturável.
    /// Frete = max(mínimo, base + max(0, faturável − franquia) × taxaKg) + extras. Cada componente é arredondado ao centavo
    /// antes da soma; total negativo é vedado (422).
    /// </summary>
    public static PriceBreakdown Calculate(TariffRates rates, PriceInput input)
    {
        if (input.Volumes.Count == 0) throw Errors.Field("/volumes", "obrigatorio", "Informe ao menos um volume.");
        var actual = Kg(input.Volumes.Sum(v => v.WeightKg));
        var cubic = Cubic(input.Volumes.Sum(v => v.CubicM));
        var volumetric = Kg(cubic * rates.VolumetricFactor);
        var billable = Math.Max(actual, volumetric);

        var index = -1;
        for (var i = 0; i < rates.Bands.Count; i++)
            if (rates.Bands[i].Contains(billable)) { index = i; break; }
        if (index < 0) throw Errors.Rule("Nenhuma faixa da tarifa atende ao peso faturável.");
        var band = rates.Bands[index];

        var parts = new List<MoneyPart>();
        var basePart = Money(band.Base);
        var excessKg = Math.Max(0, billable - band.AllowanceKg);
        var excess = Money(excessKg * band.RatePerKg);
        parts.Add(new MoneyPart("base", "Frete base da faixa", basePart));
        if (excess != 0) parts.Add(new MoneyPart("excess", $"Excedente de {Dec(excessKg)} kg × {MoneyText(band.RatePerKg)}", excess));
        var freight = basePart + excess;
        var minimum = Money(band.Minimum);
        if (minimum > freight) parts.Add(new MoneyPart("minimum", "Complemento ao frete mínimo", minimum - freight));

        var requested = new List<string>();
        for (var i = 0; i < input.ExtraCodes.Count; i++)
        {
            var code = (input.ExtraCodes[i] ?? "").Trim().ToUpperInvariant();
            if (requested.Contains(code)) throw Errors.Field($"/extraCodes/{i}", "duplicado", "Extra repetido.");
            var extra = rates.Extras.FirstOrDefault(e => e.Code == code)
                        ?? throw new ProblemException(422, "REGRA_VIOLADA", "Extra não configurado na tarifa aplicada.",
                            [new FieldError($"/extraCodes/{i}", "extra-inexistente", $"O extra {code} não existe na tarifa vigente.")]);
            requested.Add(code);
            parts.Add(new MoneyPart("extra", extra.Label, Money(extra.Amount), extra.Code));
        }

        var total = parts.Sum(p => p.Amount);
        if (total < 0) throw Errors.Rule("O total calculado não pode ser negativo.");
        return new PriceBreakdown(actual, cubic, volumetric, billable, index, band, parts, total);
    }

    /// <summary>Faixas contíguas a partir de zero, última aberta, valores não negativos (tipos.md, RN-07-01).</summary>
    public static IReadOnlyList<FieldError> ValidateBands(IReadOnlyList<TariffBandDef> bands)
    {
        var errors = new List<FieldError>();
        if (bands.Count == 0)
        {
            errors.Add(new FieldError("/bands", "obrigatorio", "Informe ao menos uma faixa."));
            return errors;
        }
        if (bands.Count > 50) errors.Add(new FieldError("/bands", "limite", "Use até 50 faixas."));
        for (var i = 0; i < bands.Count; i++)
        {
            var b = bands[i];
            var p = $"/bands/{i}";
            if (i == 0 && b.FromKg != 0) errors.Add(new FieldError($"{p}/fromKg", "inicio", "A primeira faixa começa em 0 kg."));
            if (i > 0 && bands[i - 1].ToKg is { } prev && b.FromKg != prev)
                errors.Add(new FieldError($"{p}/fromKg", "contigua", "A faixa deve começar onde a anterior termina."));
            if (b.ToKg is { } to && to <= b.FromKg) errors.Add(new FieldError($"{p}/toKg", "invalido", "O fim deve ser maior que o início."));
            if (b.ToKg is null && i < bands.Count - 1)
                errors.Add(new FieldError($"{p}/toKg", "aberta", "Somente a última faixa fica sem fim."));
            if (b.ToKg is not null && i == bands.Count - 1)
                errors.Add(new FieldError($"{p}/toKg", "ultima-aberta", "A última faixa fica sem fim (aberta)."));
            if (b.Base < 0) errors.Add(new FieldError($"{p}/base", "negativo", "Use valor não negativo."));
            if (b.Minimum < 0) errors.Add(new FieldError($"{p}/minimum", "negativo", "Use valor não negativo."));
            if (b.AllowanceKg < 0) errors.Add(new FieldError($"{p}/allowanceKg", "negativo", "Use valor não negativo."));
            if (b.RatePerKg < 0) errors.Add(new FieldError($"{p}/ratePerKg", "negativo", "Use valor não negativo."));
        }
        return errors;
    }

    /// <summary>Intervalos semiabertos [from, until) se sobrepõem (até aberto = infinito).</summary>
    public static bool Overlaps(DateTimeOffset aFrom, DateTimeOffset? aUntil, DateTimeOffset bFrom, DateTimeOffset? bUntil) =>
        (aUntil is null || bFrom < aUntil.Value) && (bUntil is null || aFrom < bUntil.Value);
}

/// <summary>RN-07-01: seleção da versão publicada vigente na data por prioridade lexicográfica de especificidade.</summary>
public static class TariffSelector
{
    /// <summary>
    /// Entre as publicadas com vigência contendo <paramref name="at"/> e chaves compatíveis (exata ou geral), vence
    /// cliente exato antes de geral, depois filial exata antes de geral, depois área exata antes de geral. Expiradas e
    /// previstas não se aplicam. Sobreposição na mesma chave é vetada na publicação; empate residual usa a maior revisão.
    /// </summary>
    public static TariffCandidate? Pick(IEnumerable<TariffCandidate> candidates, Guid clientId, Guid branchId, Guid? areaId, DateTimeOffset at) =>
        candidates
            .Where(c => c.Status == TariffStatus.Published && c.From <= at && (c.Until is null || at < c.Until.Value))
            .Where(c => (c.ClientId is null || c.ClientId == clientId) && (c.BranchId is null || c.BranchId == branchId) &&
                        (c.AreaId is null || (areaId is not null && c.AreaId == areaId)))
            .OrderByDescending(c => c.ClientId is not null)
            .ThenByDescending(c => c.BranchId is not null)
            .ThenByDescending(c => c.AreaId is not null)
            .ThenByDescending(c => c.From)
            .ThenByDescending(c => c.Revision)
            .FirstOrDefault();
}
