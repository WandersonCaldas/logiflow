using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Financeiro;
using LogiFlow.Api.Modules.Operacao.Documentos;

namespace LogiFlow.Tests.Unit.Financeiro;

/// <summary>Regras puras do PK-10: saldo e estado da fatura (RN-21-03), comissões (TE-22-01, RN-22-01/02) e PDF (NT-19).</summary>
public sealed partial class FinanceRulesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    // ---------------------------------------------------------------- saldo e estado (TE-21-02 em memória)

    [Fact]
    public void Payment_and_reversal_restore_balance_and_status()
    {
        var entries = new List<FinanceRules.Entry> { new(LedgerKinds.Payment, 40m) };
        Assert.Equal(60m, FinanceRules.Balance(100m, entries));
        Assert.Equal(InvoiceStates.PartiallyPaid, FinanceRules.StatusOf(InvoiceStates.Issued, 60m, 40m));
        entries.Add(new(LedgerKinds.PaymentReversal, 40m));
        Assert.Equal(100m, FinanceRules.Balance(100m, entries));
        Assert.Equal(0m, FinanceRules.NetPayments(entries));
        Assert.Equal(InvoiceStates.Issued, FinanceRules.StatusOf(InvoiceStates.PartiallyPaid, 100m, 0m));
        entries.Add(new(LedgerKinds.Payment, 100m));
        Assert.Equal(InvoiceStates.Paid, FinanceRules.StatusOf(InvoiceStates.Issued, FinanceRules.Balance(100m, entries), 100m));
    }

    [Fact]
    public void Credit_debit_and_negative_balance_rule()
    {
        List<FinanceRules.Entry> entries = [new(LedgerKinds.Payment, 30m), new(LedgerKinds.Debit, 10m)];
        Assert.Equal(110m, FinanceRules.Due(100m, entries));
        Assert.Equal(80m, FinanceRules.Balance(100m, entries));
        Assert.Equal(0m, FinanceRules.Apply(100m, entries, new FinanceRules.Entry(LedgerKinds.Credit, 80m)));
        var ex = Assert.Throws<ProblemException>(() => FinanceRules.Apply(100m, entries, new FinanceRules.Entry(LedgerKinds.Credit, 80.01m)));
        Assert.Equal(422, ex.Status);
    }

    [Fact]
    public void Overdue_only_for_open_invoice_after_due_date()
    {
        var due = new DateOnly(2026, 12, 10);
        Assert.False(FinanceRules.Overdue(InvoiceStates.Issued, 10m, due, due));
        Assert.True(FinanceRules.Overdue(InvoiceStates.Issued, 10m, due, due.AddDays(1)));
        Assert.True(FinanceRules.Overdue(InvoiceStates.PartiallyPaid, 10m, due, due.AddDays(1)));
        Assert.False(FinanceRules.Overdue(InvoiceStates.Paid, 0m, due, due.AddDays(1)));
        Assert.False(FinanceRules.Overdue(InvoiceStates.Draft, 10m, due, due.AddDays(1)));
    }

    [Theory]
    [InlineData("10", 10.00)]
    [InlineData("10.5", 10.50)]
    [InlineData("0.01", 0.01)]
    public void Money_parses_with_dot_and_two_places(string raw, double expected) =>
        Assert.Equal((decimal)expected, FinanceRules.ParseMoney("/amount", raw));

    [Theory]
    [InlineData("10,00")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.234")]
    [InlineData("abc")]
    public void Money_rejects_invalid(string raw) =>
        Assert.Equal(400, Assert.Throws<ProblemException>(() => FinanceRules.ParseMoney("/amount", raw)).Status);

    [Fact]
    public void Local_date_uses_branch_timezone()
    {
        var lateUtc = new DateTimeOffset(2026, 12, 2, 1, 30, 0, TimeSpan.Zero);
        Assert.Equal(new DateOnly(2026, 12, 1), FinanceRules.LocalDate(lateUtc, "America/Sao_Paulo"));
        Assert.Equal(new DateOnly(2026, 12, 2), FinanceRules.LocalDate(lateUtc, "UTC"));
    }

    // ---------------------------------------------------------------- TE-22-01 e RN-22-01/02

    private static PolicyCandidate Policy(string mode, decimal? amount = null, decimal? pct = null, Guid? branch = null, Guid? courier = null,
        DateTimeOffset? from = null, DateTimeOffset? until = null, int revision = 1, string unit = CommissionUnits.Shipment) =>
        new(Guid.NewGuid(), branch, courier, CommissionEvents.Delivery, unit, mode, amount, pct, false, from ?? T0.AddDays(-10), until, revision);

    [Fact]
    public void TE_22_01_fixed_3_per_delivery_and_10_percent_of_50()
    {
        var fixedPolicy = Policy(CommissionModes.Fixed, amount: 3m);
        var pctPolicy = Policy(CommissionModes.Percentage, pct: 10m);
        Assert.Equal(3.00m, CommissionMath.Amount(fixedPolicy, 50m));
        Assert.Equal(5.00m, CommissionMath.Amount(pctPolicy, 50m));
        Assert.Equal(9.00m, CommissionMath.Quote(fixedPolicy, 50m, 3));
        Assert.Equal(5.00m, CommissionMath.Quote(pctPolicy, 50m, 3));
        Assert.Contains("10% × base R$ 50.00", CommissionMath.Formula(pctPolicy, 50m, CommissionEvents.Delivery, 1));
    }

    [Fact]
    public void Percentage_rounds_half_away_from_zero()
    {
        var p = Policy(CommissionModes.Percentage, pct: 2.5m);
        Assert.Equal(0.32m, CommissionMath.Amount(p, 12.70m)); // 0.3175 → 0.32
        Assert.Equal(0.03m, CommissionMath.Amount(p, 1.00m)); // 0.025 → 0.03
    }

    [Fact]
    public void Pick_prefers_exact_courier_then_branch_then_newest()
    {
        var branch = Guid.NewGuid();
        var courier = Guid.NewGuid();
        var general = Policy(CommissionModes.Fixed, 1m);
        var byBranch = Policy(CommissionModes.Fixed, 2m, branch: branch);
        var byCourier = Policy(CommissionModes.Fixed, 3m, courier: courier);
        var exact = Policy(CommissionModes.Fixed, 4m, branch: branch, courier: courier);
        var other = Policy(CommissionModes.Fixed, 9m, courier: Guid.NewGuid());
        Assert.Equal(exact.Id, CommissionMath.Pick([general, byBranch, byCourier, exact, other], branch, courier, CommissionEvents.Delivery, T0)!.Id);
        Assert.Equal(byCourier.Id, CommissionMath.Pick([general, byBranch, byCourier, other], branch, courier, CommissionEvents.Delivery, T0)!.Id);
        Assert.Equal(byBranch.Id, CommissionMath.Pick([general, byBranch, other], branch, courier, CommissionEvents.Delivery, T0)!.Id);
        Assert.Equal(general.Id, CommissionMath.Pick([general, other], branch, courier, CommissionEvents.Delivery, T0)!.Id);
        Assert.Null(CommissionMath.Pick([other], branch, courier, CommissionEvents.Delivery, T0));
        Assert.Null(CommissionMath.Pick([general], branch, courier, CommissionEvents.Attempt, T0));
    }

    [Fact]
    public void Pick_respects_half_open_validity()
    {
        var old = Policy(CommissionModes.Fixed, 1m, from: T0.AddDays(-10), until: T0);
        var next = Policy(CommissionModes.Fixed, 2m, from: T0, revision: 2);
        Assert.Equal(old.Id, CommissionMath.Pick([old, next], Guid.NewGuid(), Guid.NewGuid(), CommissionEvents.Delivery, T0.AddTicks(-1))!.Id);
        Assert.Equal(next.Id, CommissionMath.Pick([old, next], Guid.NewGuid(), Guid.NewGuid(), CommissionEvents.Delivery, T0)!.Id);
        Assert.Null(CommissionMath.Pick([next], Guid.NewGuid(), Guid.NewGuid(), CommissionEvents.Delivery, T0.AddDays(-1)));
    }

    [Fact]
    public void Volume_split_is_proportional_with_largest_remainder_and_ordinal_tie()
    {
        var a = new ShareVolume(Guid.NewGuid(), 1, 1m);
        var b = new ShareVolume(Guid.NewGuid(), 2, 1m);
        var c = new ShareVolume(Guid.NewGuid(), 3, 1m);
        var split = CommissionMath.Split(10m, [a, b, c]);
        Assert.Equal(10m, split.Values.Sum());
        Assert.Equal(3.34m, split[a.Id]); // centavo restante pelo menor ordinal no empate
        Assert.Equal(3.33m, split[b.Id]);
        Assert.Equal(3.33m, split[c.Id]);

        var heavy = new ShareVolume(Guid.NewGuid(), 1, 3m);
        var light = new ShareVolume(Guid.NewGuid(), 2, 1m);
        var weighted = CommissionMath.Split(15m, [heavy, light]);
        Assert.Equal(11.25m, weighted[heavy.Id]);
        Assert.Equal(3.75m, weighted[light.Id]);
    }

    [Fact]
    public void Billable_kg_is_max_of_actual_and_cubed()
    {
        Assert.Equal(3m, CommissionMath.BillableKg(1.5m, 10m, 10m, 100m, 300m));
        Assert.Equal(5m, CommissionMath.BillableKg(5m, 10m, 10m, 100m, 300m));
    }

    // ---------------------------------------------------------------- NT-19 · PDF da fatura

    [GeneratedRegex(@"/MediaBox\s*\[\s*0\s+0\s+([0-9.]+)\s+([0-9.]+)\s*\]")]
    private static partial Regex MediaBox();

    [GeneratedRegex(@"/Type\s*/Page[^s]")]
    private static partial Regex PageObject();

    private static InvoiceSnapshot Snapshot(int items) => new("FAT-CTR-2026-000001", 1, "06/12/2026 10:00", "Transportes Fictícios Ltda", "00.000.000/0001-00",
        "CTR", "Filial Centro", "Rua Fictícia, 100 · Centro · São Paulo/SP · 01001000", "C1", "Loja Exemplo Um", null, null,
        new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 20),
        Enumerable.Range(1, items).Select(i => new InvoiceSnapshotItem($"Frete da encomenda PED-{i:D4}", new DateOnly(2026, 11, 1 + i % 28), ChargeKinds.Freight,
            "15.00", $"PED-{i:D4}")).ToList(), FinanceRules.Text(15m * items), InvoiceRenderer.TemplateVersion);

    [Fact]
    public void NT_19_invoice_pdf_is_a4_paginated_and_number_barcode_round_trips()
    {
        var pdf = InvoiceRenderer.Render(Snapshot(3));
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        var text = Encoding.Latin1.GetString(pdf);
        var m = MediaBox().Match(text);
        Assert.True(m.Success);
        Assert.InRange(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), 595.28 - 0.5, 595.28 + 0.5);
        Assert.InRange(double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), 841.89 - 0.5, 841.89 + 0.5);
        Assert.Equal(1, PageObject().Matches(text).Count);
        var longInvoice = InvoiceRenderer.Render(Snapshot(120));
        Assert.True(PageObject().Matches(Encoding.Latin1.GetString(longInvoice)).Count >= 3);
        Assert.Equal("FAT-CTR-2026-000001", Code128.Decode(Code128.Encode("FAT-CTR-2026-000001")));
        // Determinístico: o mesmo snapshot gera o mesmo documento (número e PDF estáveis).
        Assert.Equal(InvoiceRenderer.Render(Snapshot(3)).Length, pdf.Length);
    }
}
