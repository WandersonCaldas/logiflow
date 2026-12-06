using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LogiFlow.Api.Modules.Entregas;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Api.Modules.Operacao.Documentos;

namespace LogiFlow.Tests.Unit.Entregas;

/// <summary>Regras puras do PK-09 (M16–M19) e NT-19 do comprovante (A4, Code 128, revisão e projeção do cliente).</summary>
public sealed partial class EntregasRulesTests
{
    [Theory]
    [InlineData(ShipmentStates.Accepted, true)]
    [InlineData(ShipmentStates.InOperation, true)]
    [InlineData(ShipmentStates.Requested, false)]
    [InlineData(ShipmentStates.Delivered, false)]
    [InlineData(ShipmentStates.ClosedPartially, false)]
    [InlineData(ShipmentStates.Canceled, false)]
    public void Only_active_shipments_receive_results(string state, bool active) => Assert.Equal(active, EntregasRules.ShipmentActive(state));

    [Theory]
    [InlineData(2, 3, 0, false)]
    [InlineData(3, 3, 0, true)]
    [InlineData(3, 3, 1, false)]
    [InlineData(4, 3, 1, true)]
    [InlineData(1, 0, 0, true)]
    public void Attempt_limit_counts_service_max_plus_granted(int effective, int max, int granted, bool reached) =>
        Assert.Equal(reached, EntregasRules.LimitReached(effective, max, granted));

    [Fact]
    public void Stop_outcome_requires_result_for_every_designated_volume()
    {
        Assert.Null(EntregasRules.StopOutcome([]));
        Assert.Null(EntregasRules.StopOutcome([(true, true), (false, false)]));
        Assert.Equal("executed", EntregasRules.StopOutcome([(true, true), (true, true)]));
        Assert.Equal("failed", EntregasRules.StopOutcome([(true, true), (true, false)]));
        Assert.Equal("failed", EntregasRules.StopOutcome([(true, false)]));
    }

    [Fact]
    public void Terminal_outcome_only_counts_full_delivery_for_punctuality()
    {
        Assert.Null(EntregasRules.TerminalOutcome([VolumeStates.Delivered, VolumeStates.WithCourier]));
        Assert.Equal(("delivered", true), EntregasRules.TerminalOutcome([VolumeStates.Delivered, VolumeStates.Delivered]));
        Assert.Equal(("returned", false), EntregasRules.TerminalOutcome([VolumeStates.Returned]));
        Assert.Equal(("lost", false), EntregasRules.TerminalOutcome([VolumeStates.Lost]));
        Assert.Equal(("mixed", false), EntregasRules.TerminalOutcome([VolumeStates.Delivered, VolumeStates.Lost]));
    }

    [Fact]
    public void Volume_key_is_canonical()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        Assert.Equal(EntregasRules.VolumeKey([a, b]), EntregasRules.VolumeKey([b, a, b]));
        Assert.NotEqual(EntregasRules.VolumeKey([a]), EntregasRules.VolumeKey([a, b]));
    }

    [Theory]
    [InlineData(IncidentStates.Open, IncidentActions.Assign, IncidentStates.InAnalysis)]
    [InlineData(IncidentStates.InAnalysis, IncidentActions.AwaitClient, IncidentStates.AwaitingClient)]
    [InlineData(IncidentStates.AwaitingClient, IncidentActions.Assign, IncidentStates.InAnalysis)]
    [InlineData(IncidentStates.AwaitingClient, IncidentActions.AwaitClient, null)]
    [InlineData(IncidentStates.InAnalysis, IncidentActions.Resolve, IncidentStates.Resolved)]
    [InlineData(IncidentStates.Resolved, IncidentActions.Reopen, IncidentStates.Reopened)]
    [InlineData(IncidentStates.Resolved, IncidentActions.Publish, null)]
    [InlineData(IncidentStates.Open, IncidentActions.Reopen, null)]
    [InlineData(IncidentStates.InAnalysis, IncidentActions.Publish, IncidentStates.InAnalysis)]
    public void Incident_transitions_follow_M17(string status, string action, string? next) => Assert.Equal(next, EntregasRules.IncidentNext(status, action));

    [Fact]
    public void Proof_requirements_follow_service_and_method()
    {
        Assert.True(EntregasRules.ProofDirectlyInvalidable(ProofStates.Draft));
        Assert.True(EntregasRules.ProofDirectlyInvalidable(ProofStates.Validated));
        Assert.False(EntregasRules.ProofDirectlyInvalidable(ProofStates.Linked));
        Assert.False(EntregasRules.ProofDirectlyInvalidable(ProofStates.Published));
        Assert.Null(EntregasRules.ProofProblem(ProofMethods.Signature, ["signature"], ["image/png"]));
        Assert.NotNull(EntregasRules.ProofProblem(ProofMethods.Manual, ["signature"], []));
        Assert.Null(EntregasRules.ProofProblem(ProofMethods.Manual, ["manual"], []));
        Assert.NotNull(EntregasRules.ProofProblem(ProofMethods.Photo, ["photo"], []));
        Assert.NotNull(EntregasRules.ProofProblem(ProofMethods.Document, ["document"], ["image/png"]));
        Assert.True(EntregasRules.MethodAccepts(ProofMethods.Document, "application/pdf"));
        Assert.False(EntregasRules.MethodAccepts(ProofMethods.Photo, "application/pdf"));
    }

    [Fact]
    public void Reverse_case_transitions_follow_M19()
    {
        Assert.True(EntregasRules.CanDecide(ReverseStates.Requested));
        Assert.False(EntregasRules.CanDecide(ReverseStates.Approved));
        Assert.True(EntregasRules.CanSchedule(ReverseKinds.Redelivery, ReverseStates.Approved));
        Assert.False(EntregasRules.CanSchedule(ReverseKinds.Return, ReverseStates.Approved));
        Assert.True(EntregasRules.CanCancel(ReverseStates.Scheduled, false));
        Assert.False(EntregasRules.CanCancel(ReverseStates.Scheduled, true));
        Assert.False(EntregasRules.CanCancel(ReverseStates.Executing, false));
        Assert.True(EntregasRules.CanConfirmReturn(ReverseKinds.Return, ReverseStates.Partial));
        Assert.False(EntregasRules.CanConfirmReturn(ReverseKinds.Redelivery, ReverseStates.Approved));
        Assert.Equal(ReverseStates.Partial, EntregasRules.Progress(ReverseStates.Executing, [ReverseVolumeStates.Returned, ReverseVolumeStates.Pending]));
        Assert.Equal(ReverseStates.Completed, EntregasRules.Progress(ReverseStates.Partial, [ReverseVolumeStates.Returned, ReverseVolumeStates.Lost]));
        Assert.Equal(ReverseStates.Approved, EntregasRules.Progress(ReverseStates.Approved, [ReverseVolumeStates.Pending]));
        var failed = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        Assert.True(EntregasRules.WithinRedeliveryWindow(failed, failed.AddHours(48), 48));
        Assert.False(EntregasRules.WithinRedeliveryWindow(failed, failed.AddHours(48.1), 48));
    }

    // ------------------------------------------------------------------ NT-19 · PDF do comprovante

    [GeneratedRegex(@"/MediaBox\s*\[\s*0\s+0\s+([0-9.]+)\s+([0-9.]+)\s*\]")]
    private static partial Regex MediaBox();

    private static ProofPrint Print(bool @internal) => new(
        ProofKinds.Delivery, 2, "LF7K2M9Q4X", "PED-0001", "publicado", "05/12/2026 14:30", "Recebedora Fictícia", "Portaria", "assinatura",
        "São Paulo/SP", ["Volume 1 · V000000000001"], [new ProofPrintFile("signature", "image/png", new string('a', 64), "05/12/2026 14:31", @internal ? Guid.NewGuid() : null)],
        @internal ? "Observação interna fictícia" : null, "05/12/2026 15:00", "06/12/2026 09:00", @internal, @internal ? Guid.NewGuid() : null);

    [Fact]
    public void Proof_pdf_is_a4_with_readable_tracking_barcode()
    {
        foreach (var pdf in new[] { ProofRenderer.Render(Print(true)), ProofRenderer.Render(Print(false)) })
        {
            Assert.StartsWith("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
            var m = MediaBox().Match(Encoding.Latin1.GetString(pdf));
            Assert.True(m.Success);
            Assert.InRange(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), 595.28 - 0.5, 595.28 + 0.5);
            Assert.InRange(double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), 841.89 - 0.5, 841.89 + 0.5);
        }
        Assert.Equal("LF7K2M9Q4X", Code128.Decode(Code128.Encode("LF7K2M9Q4X")));
        Assert.Equal("COMPROVANTE DE DEVOLUÇÃO", ProofRenderer.Title(ProofKinds.Return));
    }
}
