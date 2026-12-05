using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Auditoria;
using LogiFlow.Api.Modules.Auditoria.Data;
using LogiFlow.Api.Modules.Auditoria.Privacy;
using LogiFlow.Api.Modules.Auditoria.Retention;

namespace LogiFlow.Tests.Unit.Auditoria;

/// <summary>M24 · regras puras: mascaramento (RN-24-01/02), máquina de estados (RN-24-03), retenção legal e CSV.</summary>
public sealed class M24RulesTests
{
    [Theory]
    [InlineData("password", "senha-ficticia-123", AuditMasking.Protected)]
    [InlineData("manualCode", "ABCD-1234", AuditMasking.Protected)]
    [InlineData("subjectRef", "titular@exemplo.test", AuditMasking.Protected)]
    [InlineData("email", "fulana@exemplo.test", "f***@exemplo.test")]
    [InlineData("taxId", "12345678901", "***01")]
    [InlineData("phone", "11999990000", "***00")]
    [InlineData("roleId", "0195f1d2-0000-7000-8000-000000000001", "0195f1d2-0000-7000-8000-000000000001")]
    [InlineData("status", "pending", "pending")]
    [InlineData("emailEvents", "job.finalizado", "job.finalizado")]
    public void Values_are_masked_by_field_class(string field, string value, string expected) =>
        Assert.Equal(expected, AuditMasking.MaskValue("iam.membership", field, value));

    [Fact]
    public void Organizational_resources_keep_names_but_never_secrets()
    {
        Assert.Equal("Filial Centro", AuditMasking.MaskValue("branch", "name", "Filial Centro"));
        Assert.Equal("***no", AuditMasking.MaskValue("iam.user_account", "name", "Fulano"));
        Assert.Equal(AuditMasking.Protected, AuditMasking.MaskValue("branch", "token", "tok-ficticio"));
    }

    [Fact]
    public void Free_text_hides_embedded_email_document_and_phone()
    {
        var t = AuditMasking.MaskText("Pedido de joana@exemplo.test, CPF 123.456.789-01, fone (11) 98765-4321.");
        Assert.DoesNotContain("joana@", t);
        Assert.Contains("j***@exemplo.test", t);
        Assert.DoesNotContain("123.456.789-01", t);
        Assert.DoesNotContain("98765-4321", t);
    }

    [Fact]
    public void Masked_changes_keep_field_names_and_nulls()
    {
        var masked = AuditMasking.Mask("iam.membership", [new FieldChange("email", null, "x@exemplo.test"), new FieldChange("active", "true", "false")]);
        Assert.Equal(new FieldChange("email", null, "x***@exemplo.test"), masked[0]);
        Assert.Equal(new FieldChange("active", "true", "false"), masked[1]);
    }

    [Theory]
    [InlineData("verify", "received", "verified")]
    [InlineData("propose", "verified", "in-analysis")]
    [InlineData("approve", "in-analysis", "approved")]
    [InlineData("reject", "verified", "denied")]
    [InlineData("reject", "in-analysis", "denied")]
    [InlineData("execute", "approved", "executed")]
    [InlineData("respond", "executed", "responded")]
    [InlineData("respond", "denied", "responded")]
    [InlineData("respond", "responded", "closed")]
    [InlineData("hold", "approved", "approved")]
    [InlineData("release-hold", "received", "received")]
    public void State_machine_allows_documented_transitions(string action, string from, string to) =>
        Assert.Equal(to, PrivacyRules.Next(action, from));

    [Theory]
    [InlineData("execute", "in-analysis")]
    [InlineData("approve", "received")]
    [InlineData("verify", "verified")]
    [InlineData("respond", "approved")]
    [InlineData("hold", "closed")]
    [InlineData("reject", "approved")]
    public void State_machine_rejects_other_transitions(string action, string from)
    {
        var ex = Assert.Throws<ProblemException>(() => PrivacyRules.Next(action, from));
        Assert.Equal(409, ex.Status);
        Assert.Equal("ESTADO_INVALIDO", ex.Code);
    }

    [Fact]
    public void Only_elimination_is_irreversible()
    {
        Assert.True(PrivacyRules.IsIrreversible("elimination"));
        Assert.All(new[] { "access", "correction", "portability", "block" }, t => Assert.False(PrivacyRules.IsIrreversible(t)));
    }

    [Fact]
    public void Legal_hold_covers_client_category_and_company_scope_but_not_case_only_hold()
    {
        var client = Guid.NewGuid();
        var other = Guid.NewGuid();
        var candidate = new RetentionCandidate(Guid.NewGuid(), client, null);
        var clientHold = new LegalHold { ClientId = client, Active = true };
        var otherClient = new LegalHold { ClientId = other, Active = true };
        var caseOnly = new LegalHold { CaseId = Guid.NewGuid(), Active = true };
        var company = new LegalHold { Active = true };
        var companyOtherCategory = new LegalHold { Category = "sys.idempotencia", Active = true };

        Assert.True(LegalHoldGuard.Covers([clientHold], "arquivos.resultado-job", candidate));
        Assert.False(LegalHoldGuard.Covers([otherClient], "arquivos.resultado-job", candidate));
        Assert.False(LegalHoldGuard.Covers([caseOnly], "arquivos.resultado-job", candidate));
        Assert.True(LegalHoldGuard.Covers([company], "arquivos.resultado-job", new RetentionCandidate(Guid.NewGuid(), null, null)));
        Assert.False(LegalHoldGuard.Covers([companyOtherCategory], "arquivos.resultado-job", candidate));
    }

    [Fact]
    public void Retention_days_come_from_options_or_policy_default()
    {
        var o = new RetentionOptions { Dias = { ["arquivos.resultado-job"] = 3, ["sys.idempotencia"] = -1 } };
        Assert.Equal(3, o.DaysFor(new JobResultRetention(null!)));
        Assert.Equal(-1, o.DaysFor(new IdempotencyRetention()));
        Assert.Equal(90, o.DaysFor(new OrphanFileRetention(null!)));
    }

    [Theory]
    [InlineData("=SOMA(A1)", "'=SOMA(A1)")]
    [InlineData("+1", "'+1")]
    [InlineData("-x", "'-x")]
    [InlineData("@cmd", "'@cmd")]
    [InlineData("a;b", "\"a;b\"")]
    [InlineData("diz \"oi\"\n", "\"diz \"\"oi\"\"\n\"")]
    [InlineData(null, "")]
    public void Csv_cells_neutralize_formulas_and_quote(string? input, string expected) =>
        Assert.Equal(expected, AuditExportJob.Cell(input));

    [Fact]
    public void Protocol_is_stable_and_readable()
    {
        var id = Guid.Parse("01950000-0000-7000-8000-00000000abcd");
        var p = PrivacyService.ProtocolFor(id, new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        Assert.Equal("PRV-20261205-00ABCD", p);
    }

    [Fact]
    public void Date_bounds_use_local_cut_and_inclusive_end()
    {
        var from = AuditTrailService.ParseBound("/from", "2026-12-01", end: false);
        var to = AuditTrailService.ParseBound("/to", "2026-12-01", end: true);
        Assert.Equal(TimeSpan.FromDays(1), to - from);
        Assert.Equal(AuditTrailService.ParseBound("/from", "2026-12-01T03:00:00Z", end: false), from);
        Assert.Throws<ProblemException>(() => AuditTrailService.ParseBound("/from", "01/12/2026", end: false));
    }

    [Fact]
    public void Subject_never_prints_reference()
    {
        var s = new PrivacySubject(Guid.NewGuid(), null, Guid.NewGuid(), "Titular@Exemplo.Test");
        Assert.DoesNotContain("exemplo", s.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("titular@exemplo.test", s.Normalized);
    }
}
