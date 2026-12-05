using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Tarifas;

namespace LogiFlow.Tests.Unit.Tarifas;

/// <summary>Regras puras do PK-05 (M07): TE-07-01, faixas, prioridade (RN-07-01) e arredondamento (RN-07-02).</summary>
public sealed class TariffMathTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Faixa única do TE-07-01: base 12, franquia 2 kg, excedente 2/kg; extra SEGURO = 1.</summary>
    private static TariffRates Te0701(decimal factor = 300m) => new(factor,
        [new TariffBandDef(0m, null, 12m, 0m, 2m, 2m)], [new TariffExtraDef("SEGURO", "Seguro", 1m)]);

    /// <summary>Volume de 0,01 m³ (10 × 10 × 100 cm).</summary>
    private static CargoVolume Box(decimal kg, decimal l = 10m, decimal w = 10m, decimal h = 100m) => new(kg, l, w, h);

    private static PriceInput Input(params CargoVolume[] volumes) => new(volumes, []);

    // ---------------------------------------------------------------- TE-07-01

    [Fact]
    public void TE_07_01_volumetric_weight_band_excess_and_extra_total_15()
    {
        var r = TariffMath.Calculate(Te0701(), new PriceInput([Box(1.5m)], ["SEGURO"]));
        Assert.Equal(1.5m, r.ActualKg);
        Assert.Equal(0.01m, r.CubicM);
        Assert.Equal(3m, r.VolumetricKg);
        Assert.Equal(3m, r.BillableKg);
        Assert.Equal(15.00m, r.Total);
        Assert.Equal(["base", "excess", "extra"], r.Parts.Select(p => p.Kind));
        Assert.Equal([12m, 2m, 1m], r.Parts.Select(p => p.Amount));
        Assert.Equal(r.Total, r.Parts.Sum(p => p.Amount));
    }

    [Fact]
    public void TE_07_01_expired_tariff_is_not_applied()
    {
        var expired = new TariffCandidate(Guid.NewGuid(), null, null, null, T0.AddDays(-10), T0.AddDays(-1), TariffStatus.Published, 1);
        Assert.Null(TariffSelector.Pick([expired], Guid.NewGuid(), Guid.NewGuid(), null, T0));
        // Exatamente no fim (semiaberto) também já não se aplica; no último instante ainda vale.
        var endsNow = expired with { Until = T0 };
        Assert.Null(TariffSelector.Pick([endsNow], Guid.NewGuid(), Guid.NewGuid(), null, T0));
        Assert.NotNull(TariffSelector.Pick([endsNow], Guid.NewGuid(), Guid.NewGuid(), null, T0.AddTicks(-1)));
    }

    [Fact]
    public void Calculation_is_deterministic()
    {
        var input = new PriceInput([Box(1.5m), Box(4.25m, 33.3m, 21.7m, 9.9m)], ["SEGURO"]);
        var a = TariffMath.Calculate(Te0701(), input);
        var b = TariffMath.Calculate(Te0701(), input);
        Assert.Equal(a.Total, b.Total);
        Assert.Equal(a.Parts, b.Parts);
    }

    // ---------------------------------------------------------------- faixas

    private static TariffRates ThreeBands() => new(0m,
    [
        new TariffBandDef(0m, 5m, 10m, 10m, 0m, 0m),
        new TariffBandDef(5m, 20m, 20m, 0m, 5m, 1m),
        new TariffBandDef(20m, null, 40m, 0m, 20m, 0.5m),
    ], []);

    [Theory]
    [InlineData("0.001", 0, "10.00")]
    [InlineData("4.999", 0, "10.00")]
    [InlineData("5", 1, "20.00")] // início fechado
    [InlineData("12", 1, "27.00")]
    [InlineData("19.999", 1, "35.00")] // 14,999 × 1 = 14,999 → 15,00
    [InlineData("20", 2, "40.00")] // fim aberto da faixa anterior
    [InlineData("1000", 2, "530.00")] // última aberta
    public void Band_is_half_open_and_last_is_open(string kg, int band, string total)
    {
        var r = TariffMath.Calculate(ThreeBands(), Input(Box(decimal.Parse(kg, System.Globalization.CultureInfo.InvariantCulture), 1m, 1m, 1m)));
        Assert.Equal(band, r.BandIndex);
        Assert.Equal(decimal.Parse(total, System.Globalization.CultureInfo.InvariantCulture), r.Total);
    }

    [Fact]
    public void Minimum_applies_when_freight_is_lower_and_is_shown_as_complement()
    {
        var rates = new TariffRates(0m, [new TariffBandDef(0m, null, 5m, 18m, 1m, 2m)], []);
        var r = TariffMath.Calculate(rates, Input(Box(2m)));
        Assert.Equal(18m, r.Total);
        Assert.Equal(["base", "excess", "minimum"], r.Parts.Select(p => p.Kind));
        Assert.Equal(11m, r.Parts.Single(p => p.Kind == "minimum").Amount);
    }

    [Fact]
    public void Billable_weight_is_the_greater_of_actual_and_volumetric()
    {
        var r = TariffMath.Calculate(Te0701(factor: 100m), Input(Box(1.5m)));
        Assert.Equal(1.5m, r.BillableKg); // 0,01 × 100 = 1 kg < 1,5 kg
        Assert.Equal(12m, r.Total); // dentro da franquia
    }

    [Fact]
    public void Valid_bands_pass_and_conflicting_bands_are_reported()
    {
        Assert.Empty(TariffMath.ValidateBands(ThreeBands().Bands));
        Assert.Contains(TariffMath.ValidateBands([]), e => e.Code == "obrigatorio");
        Assert.Contains(TariffMath.ValidateBands([new TariffBandDef(1m, null, 0, 0, 0, 0)]), e => e.Field == "/bands/0/fromKg" && e.Code == "inicio");
        var gap = TariffMath.ValidateBands([new TariffBandDef(0m, 5m, 0, 0, 0, 0), new TariffBandDef(6m, null, 0, 0, 0, 0)]);
        Assert.Contains(gap, e => e.Field == "/bands/1/fromKg" && e.Code == "contigua");
        var overlap = TariffMath.ValidateBands([new TariffBandDef(0m, 5m, 0, 0, 0, 0), new TariffBandDef(4m, null, 0, 0, 0, 0)]);
        Assert.Contains(overlap, e => e.Code == "contigua");
        var closedLast = TariffMath.ValidateBands([new TariffBandDef(0m, 5m, 0, 0, 0, 0)]);
        Assert.Contains(closedLast, e => e.Code == "ultima-aberta");
        var openMiddle = TariffMath.ValidateBands([new TariffBandDef(0m, null, 0, 0, 0, 0), new TariffBandDef(5m, null, 0, 0, 0, 0)]);
        Assert.Contains(openMiddle, e => e.Field == "/bands/0/toKg" && e.Code == "aberta");
        var inverted = TariffMath.ValidateBands([new TariffBandDef(0m, 0m, 0, 0, 0, 0), new TariffBandDef(0m, null, 0, 0, 0, 0)]);
        Assert.Contains(inverted, e => e.Field == "/bands/0/toKg" && e.Code == "invalido");
        var negative = TariffMath.ValidateBands([new TariffBandDef(0m, null, -1m, 0, 0, -0.5m)]);
        Assert.Equal(["/bands/0/base", "/bands/0/ratePerKg"], negative.Select(e => e.Field));
    }

    [Fact]
    public void Unknown_or_repeated_extra_and_negative_total_are_rejected()
    {
        var unknown = Assert.Throws<ProblemException>(() => TariffMath.Calculate(Te0701(), new PriceInput([Box(1m)], ["GELO"])));
        Assert.Equal((422, "REGRA_VIOLADA"), (unknown.Status, unknown.Code));
        Assert.Equal("/extraCodes/0", unknown.Errors![0].Field);
        var repeated = Assert.Throws<ProblemException>(() => TariffMath.Calculate(Te0701(), new PriceInput([Box(1m)], ["SEGURO", "seguro"])));
        Assert.Equal(400, repeated.Status);
        var discount = new TariffRates(0m, [new TariffBandDef(0m, null, 5m, 0m, 0m, 0m)], [new TariffExtraDef("DESC", "Desconto", -6m)]);
        var negative = Assert.Throws<ProblemException>(() => TariffMath.Calculate(discount, new PriceInput([Box(1m)], ["DESC"])));
        Assert.Equal(422, negative.Status);
        Assert.Equal(1m, TariffMath.Calculate(discount with { Extras = [new TariffExtraDef("DESC", "Desconto", -4m)] },
            new PriceInput([Box(1m)], ["DESC"])).Total);
        Assert.Throws<ProblemException>(() => TariffMath.Calculate(Te0701(), new PriceInput([], [])));
    }

    // ---------------------------------------------------------------- arredondamento

    [Theory]
    [InlineData("0.005", "0.01")]
    [InlineData("0.015", "0.02")]
    [InlineData("0.025", "0.03")] // banqueiro daria 0,02
    [InlineData("-0.005", "-0.01")] // afastando de zero
    [InlineData("2.344", "2.34")]
    public void Money_rounds_half_away_from_zero(string raw, string expected)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        Assert.Equal(decimal.Parse(expected, inv), TariffMath.Money(decimal.Parse(raw, inv)));
    }

    [Fact]
    public void Each_component_is_rounded_before_the_sum()
    {
        var rates = new TariffRates(0m, [new TariffBandDef(0m, null, 10m, 0m, 1m, 1m)],
            [new TariffExtraDef("A", "A", 0.004m), new TariffExtraDef("B", "B", 0.004m)]);
        var r = TariffMath.Calculate(rates, new PriceInput([Box(1.005m, 1m, 1m, 1m)], ["A", "B"]));
        // Componentes: base 10,00; excedente 0,005 → 0,01; extras 0,004 → 0,00 cada. Soma bruta seria 10,013 → 10,01.
        Assert.Equal(10.01m, r.Total);
        Assert.All(r.Parts, p => Assert.Equal(p.Amount, TariffMath.Money(p.Amount)));
        var rates2 = rates with { Extras = [new TariffExtraDef("A", "A", 0.005m), new TariffExtraDef("B", "B", 0.005m)] };
        // Componente a componente: 10 + 0,01 + 0,01 + 0,01 = 10,03; somando antes: 10,015 → 10,02.
        Assert.Equal(10.03m, TariffMath.Calculate(rates2, new PriceInput([Box(1.005m, 1m, 1m, 1m)], ["A", "B"])).Total);
    }

    [Fact]
    public void Weights_round_to_grams_and_cubic_to_cm3()
    {
        var r = TariffMath.Calculate(Te0701(factor: 333.333m), Input(Box(0.0004m, 10m, 10m, 10m), Box(0.0004m, 10m, 10m, 10m)));
        Assert.Equal(0.001m, r.ActualKg); // 0,0008 → 0,001
        Assert.Equal(0.002m, r.CubicM);
        Assert.Equal(0.667m, r.VolumetricKg); // 0,666666 → 0,667
    }

    // ---------------------------------------------------------------- prioridade (RN-07-01)

    [Fact]
    public void Priority_is_client_then_branch_then_area_and_general_is_fallback()
    {
        var client = Guid.NewGuid();
        var branch = Guid.NewGuid();
        var area = Guid.NewGuid();
        TariffCandidate C(Guid? c, Guid? b, Guid? a) => new(Guid.NewGuid(), c, b, a, T0.AddDays(-1), null, TariffStatus.Published, 1);
        var general = C(null, null, null);
        var byArea = C(null, branch, area);
        var byBranch = C(null, branch, null);
        var byClient = C(client, null, null);
        var byClientBranch = C(client, branch, null);
        var all = new[] { general, byArea, byBranch, byClient, byClientBranch };

        Assert.Equal(byClientBranch.Id, TariffSelector.Pick(all, client, branch, area, T0)!.Id);
        // Cliente exato vence filial + área exatas (lexicográfico).
        Assert.Equal(byClient.Id, TariffSelector.Pick([general, byArea, byBranch, byClient], client, branch, area, T0)!.Id);
        Assert.Equal(byArea.Id, TariffSelector.Pick([general, byArea, byBranch], client, branch, area, T0)!.Id);
        // Sem área informada a tarifa de área não se aplica.
        Assert.Equal(byBranch.Id, TariffSelector.Pick([general, byArea, byBranch], client, branch, null, T0)!.Id);
        // Outro cliente/filial: cai na geral.
        Assert.Equal(general.Id, TariffSelector.Pick(all, Guid.NewGuid(), Guid.NewGuid(), null, T0)!.Id);
        // Rascunho e prevista não se aplicam.
        var draft = C(client, branch, null) with { Status = TariffStatus.Draft };
        var scheduled = C(client, branch, null) with { From = T0.AddMinutes(1) };
        Assert.Equal(general.Id, TariffSelector.Pick([general, draft, scheduled], client, branch, null, T0)!.Id);
    }

    [Fact]
    public void Overlap_uses_half_open_intervals()
    {
        Assert.False(TariffMath.Overlaps(T0, T0.AddDays(1), T0.AddDays(1), null));
        Assert.True(TariffMath.Overlaps(T0, null, T0.AddDays(5), T0.AddDays(6)));
        Assert.True(TariffMath.Overlaps(T0, T0.AddDays(2), T0.AddDays(1), T0.AddDays(3)));
        Assert.False(TariffMath.Overlaps(T0.AddDays(3), null, T0, T0.AddDays(3)));
    }

    [Fact]
    public void Situation_follows_publication_and_dates()
    {
        Assert.Equal(TariffStatus.Draft, TariffStatus.Situation(TariffStatus.Draft, T0.AddDays(-1), null, T0));
        Assert.Equal(TariffStatus.Scheduled, TariffStatus.Situation(TariffStatus.Published, T0.AddDays(1), null, T0));
        Assert.Equal(TariffStatus.Current, TariffStatus.Situation(TariffStatus.Published, T0, T0.AddDays(1), T0));
        Assert.Equal(TariffStatus.Expired, TariffStatus.Situation(TariffStatus.Published, T0.AddDays(-2), T0, T0));
    }
}
