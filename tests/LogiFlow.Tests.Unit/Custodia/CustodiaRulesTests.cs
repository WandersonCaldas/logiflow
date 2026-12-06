using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Custodia;

namespace LogiFlow.Tests.Unit.Custodia;

/// <summary>PK-07 · regras puras de conferência, transferência, ocorrido e tratativa (RN-12-02/03, RN-13-02/03).</summary>
public sealed class CustodiaRulesTests
{
    private static readonly ExpectedVolume A = new(Guid.NewGuid(), "VAAAA1111");
    private static readonly ExpectedVolume B = new(Guid.NewGuid(), "VBBBB2222");
    private static readonly ExpectedVolume C = new(Guid.NewGuid(), "VCCCC3333");

    [Fact]
    public void Compare_exact_reading_is_exact()
    {
        var cmp = CustodiaRules.Compare([A, B], [" vaaaa1111 ", "VBBBB2222"]);
        Assert.True(cmp.Exact);
        Assert.All(cmp.Expected, e => Assert.Equal(ScanResults.Ok, e.Result));
    }

    [Fact]
    public void Compare_separates_missing_unexpected_duplicate_damaged_and_invalid()
    {
        var cmp = CustodiaRules.Compare([A, B, C], ["VAAAA1111", "VAAAA1111", "VAAAA1111", "VXXXX9999", "ab", "V-1234", null], ["VBBBB2222"]);
        Assert.False(cmp.Exact);
        Assert.Equal(ScanResults.Ok, cmp.Expected.Single(e => e.Volume == A).Result);
        Assert.Equal(ScanResults.Damaged, cmp.Expected.Single(e => e.Volume == B).Result);
        Assert.Equal(ScanResults.Missing, cmp.Expected.Single(e => e.Volume == C).Result);
        Assert.Equal(["VXXXX9999"], cmp.Unexpected);
        Assert.Equal([("VAAAA1111", 2)], cmp.Duplicates);
        Assert.Equal(3, cmp.Invalid);
    }

    [Fact]
    public void Compare_damaged_counts_as_read_and_is_not_exact()
    {
        var cmp = CustodiaRules.Compare([A], [], ["VAAAA1111"]);
        Assert.Equal(ScanResults.Damaged, cmp.Expected[0].Result);
        Assert.Empty(cmp.Unexpected);
        Assert.False(cmp.Exact);
    }

    [Theory]
    [InlineData(new string[0], "in-transit")]
    [InlineData(new[] { "in-transit", "in-transit" }, "in-transit")]
    [InlineData(new[] { "received", "in-transit" }, "partial")]
    [InlineData(new[] { "resolved", "in-transit" }, "partial")]
    [InlineData(new[] { "received", "received" }, "received")]
    [InlineData(new[] { "received", "resolved" }, "closed-with-discrepancy")]
    public void Transfer_status_aggregates_items(string[] items, string expected) => Assert.Equal(expected, CustodiaRules.TransferStatus(items));

    [Theory]
    [InlineData("open", true)]
    [InlineData("checked", true)]
    [InlineData("released", false)]
    [InlineData("canceled", false)]
    public void Dispatch_check_and_cancel_only_before_release(string state, bool allowed)
    {
        Assert.Equal(allowed, CustodiaRules.CanCheck(state));
        Assert.Equal(allowed, CustodiaRules.CanCancelDispatch(state));
    }

    [Fact]
    public void Occurred_at_accepts_skew_and_limits_backdate()
    {
        var now = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(now.AddMinutes(4), CustodiaRules.OccurredAt(now.AddMinutes(4), now, 24));
        Assert.Equal(now.AddHours(-23), CustodiaRules.OccurredAt(now.AddHours(-23), now, 24));
        Assert.Equal(400, Assert.Throws<ProblemException>(() => CustodiaRules.OccurredAt(now.AddMinutes(6), now, 24)).Status);
        Assert.Equal(400, Assert.Throws<ProblemException>(() => CustodiaRules.OccurredAt(now.AddHours(-25), now, 24)).Status);
        Assert.Equal(400, Assert.Throws<ProblemException>(() => CustodiaRules.OccurredAt(null, now, 24)).Status);
    }

    [Fact]
    public void Sorting_label_is_trimmed_and_bounded()
    {
        Assert.Equal("Rua 3 · Box 12", CustodiaRules.SortingLabel("  Rua 3 · Box 12 "));
        Assert.Throws<ProblemException>(() => CustodiaRules.SortingLabel("   "));
        Assert.Throws<ProblemException>(() => CustodiaRules.SortingLabel(new string('x', 61)));
        Assert.Throws<ProblemException>(() => CustodiaRules.SortingLabel("Box\n1"));
    }

    [Theory]
    [InlineData("ok", "release", true, false)]
    [InlineData("missing", "accept-count", true, false)]
    [InlineData("missing", "release", true, true)]
    [InlineData("missing", "keep-blocked", true, true)]
    [InlineData("unexpected", "accept-count", false, true)]
    [InlineData("unexpected", "keep-blocked", false, false)]
    [InlineData("unexpected", "release", false, false)]
    [InlineData("damaged", "release", true, true)]
    [InlineData("duplicate", "accept-count", true, true)]
    [InlineData("damaged", "resolve-loss", true, true)]
    public void Decision_applies_to_item_result(string result, string decision, bool hasVolume, bool expected) =>
        Assert.Equal(expected, CustodiaRules.DecisionApplies(result, decision, hasVolume));

    [Fact]
    public void Only_local_custody_actions_are_directly_reversible()
    {
        Assert.Contains("depot-receive", CustodiaRules.Reversible);
        Assert.Contains("depot-sort", CustodiaRules.Reversible);
        Assert.DoesNotContain("transfer-ship", CustodiaRules.Reversible);
        Assert.DoesNotContain("dispatch-release", CustodiaRules.Reversible);
        Assert.DoesNotContain("compensation", CustodiaRules.Reversible);
    }
}
