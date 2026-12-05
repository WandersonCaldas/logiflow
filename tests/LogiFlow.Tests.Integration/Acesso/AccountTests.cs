using System.Net;
using LogiFlow.Api.Modules.Acesso;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;

namespace LogiFlow.Tests.Integration.Acesso;

/// <summary>M02 conta: redefinição neutra, troca de senha e MFA (TE-02-03; NT-03/07).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class AccountTests(TestEnvironment env)
{
    private string Decrypt(string protectedPayload) =>
        env.Factory.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector(ChallengeProtection.Purpose).Unprotect(protectedPayload);

    /// <summary>TE-02-03: solicitação não revela existência; código entregue pela fila (hash no banco) vale uma vez.</summary>
    [Fact]
    public async Task Reset_request_is_neutral_and_queued_code_is_single_use()
    {
        var t = await env.Data.TenantAsync();
        var op = await SignedAsync(env, t, "OP", branches: [t.BranchA]);
        using var anon = env.Factory.NewClient();
        anon.EnsurePreSessionCsrf();

        var unknown = await anon.PostJson("/api/v1/auth/senhas/solicitar", new { email = $"ninguem.{Guid.NewGuid():N}@exemplo.test" });
        var known = await anon.PostJson("/api/v1/auth/senhas/solicitar", new { email = op.Email.ToUpperInvariant() });
        Assert.Equal(HttpStatusCode.Accepted, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, known.StatusCode);
        Assert.Equal(await unknown.Content.ReadAsStringAsync(), await known.Content.ReadAsStringAsync());
        Assert.Equal("", await known.Content.ReadAsStringAsync());

        string code;
        await using (var db = env.MigratorDb())
        {
            var ch = await db.Challenges.SingleAsync(c => c.Kind == "reset" && c.AccountId == op.Account);
            Assert.Null(ch.TenantId);
            Assert.NotNull(ch.ProtectedPayload);
            code = Decrypt(ch.ProtectedPayload!); // papel do entregador SMTP (M23)
            Assert.Equal(ChallengeProtection.HashCode(code), ch.TokenHash);
            var outbox = await db.Outbox.SingleAsync(o => o.AggregateId == ch.Id);
            Assert.Equal(t.TenantId, outbox.TenantId);
            Assert.DoesNotContain(code, outbox.PayloadJson);
        }

        const string newPassword = "senha-ficticia-redefinida-789";
        await anon.PostJson("/api/v1/auth/senhas/redefinir", new { code, newPassword }).AssertStatusAsync(HttpStatusCode.NoContent);
        await anon.PostJson("/api/v1/auth/senhas/redefinir", new { code, newPassword }).AssertStatusAsync((HttpStatusCode)422);
        await op.Api.GetAsync("/api/v1/auth/sessao").AssertStatusAsync(HttpStatusCode.Unauthorized);
        using var relog = env.Factory.NewClient();
        await relog.LoginAsync(op.Email, newPassword).AssertStatusAsync(HttpStatusCode.OK);
        await using (var db = env.MigratorDb())
        {
            var ch = await db.Challenges.SingleAsync(c => c.Kind == "reset" && c.AccountId == op.Account);
            Assert.NotNull(ch.ConsumedAt);
            Assert.Null(ch.ProtectedPayload);
        }
    }

    /// <summary>Convite SMTP: enfileirado na outbox com referência, código cifrado no desafio e nunca na resposta.</summary>
    [Fact]
    public async Task Smtp_invite_is_queued_without_exposing_the_code()
    {
        var t = await env.Data.TenantAsync();
        var ta = await SignedAsync(env, t, "TA", allBranches: true);
        var email = $"smtp.{Guid.NewGuid():N}@exemplo.test";
        var view = await (await ta.Api.PostAsync("/api/v1/admin/convites",
            new { email, roleId = t.Roles["OS"], branchIds = new[] { t.BranchA, t.BranchB }, delivery = "smtp" })).JsonAsync(HttpStatusCode.OK);
        Assert.Null(view["manualCode"]);
        var id = Guid.Parse((string)view["id"]!);
        string code;
        await using (var db = env.MigratorDb())
        {
            var ch = await db.Challenges.SingleAsync(c => c.Id == id);
            var outbox = await db.Outbox.SingleAsync(o => o.AggregateId == id);
            Assert.Equal(InvitationService.OutboxEvent, outbox.EventType);
            code = Decrypt(ch.ProtectedPayload!);
            Assert.DoesNotContain(code, outbox.PayloadJson);
        }
        await AcceptNewAsync(env, code.ToLowerInvariant()).AssertStatusAsync(HttpStatusCode.NoContent);
        await using (var db = env.MigratorDb())
            Assert.Null((await db.Challenges.SingleAsync(c => c.Id == id)).ProtectedPayload);
    }

    /// <summary>RN-02-04: troca exige senha atual e revoga as demais famílias, preservando a sessão corrente.</summary>
    [Fact]
    public async Task Change_password_requires_current_and_revokes_other_families()
    {
        var t = await env.Data.TenantAsync();
        var op = await SignedAsync(env, t, "OP", branches: [t.BranchA]);
        using var second = env.Factory.NewClient();
        await second.SignInAsync(op.Email);

        await op.Api.PostJson("/api/v1/auth/senhas/alterar", new { currentPassword = "errada-ficticia-000", newPassword = "outra-senha-ficticia-1" })
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        await op.Api.PostJson("/api/v1/auth/senhas/alterar", new { currentPassword = TestData.Password, newPassword = "outra-senha-ficticia-1" })
            .AssertStatusAsync(HttpStatusCode.NoContent);
        await op.Api.GetAsync("/api/v1/auth/sessao").AssertStatusAsync(HttpStatusCode.OK);
        await second.GetAsync("/api/v1/auth/sessao").AssertStatusAsync(HttpStatusCode.Unauthorized);
        await using var db = env.MigratorDb();
        Assert.True(await db.Audit.AnyAsync(a => a.ResourceId == op.Account && a.Action == "acesso.senha.alterar" && a.TenantId == t.TenantId));
    }

    /// <summary>TE-02-03 / NT-03: ativação de MFA, login com segundo fator e código de recuperação de uso único.</summary>
    [Fact]
    public async Task Mfa_enable_login_with_recovery_code_and_disable()
    {
        var t = await env.Data.TenantAsync();
        var op = await SignedAsync(env, t, "OP", branches: [t.BranchA]);
        using var second = env.Factory.NewClient();
        await second.SignInAsync(op.Email);

        await op.Api.PostJson("/api/v1/auth/mfa/ativar", new { code = "123456" }).AssertStatusAsync(HttpStatusCode.Conflict);
        await op.Api.PostJson("/api/v1/auth/mfa/preparar", new { password = "errada-ficticia-000" }).AssertStatusAsync(HttpStatusCode.BadRequest);
        var setup = await (await op.Api.PostJson("/api/v1/auth/mfa/preparar", new { password = TestData.Password })).JsonAsync(HttpStatusCode.OK);
        var secret = SecretFromUri((string)setup["provisioningUri"]!);
        await op.Api.PostJson("/api/v1/auth/mfa/ativar", new { code = TotpNow(env, secret, 5) }).AssertStatusAsync(HttpStatusCode.BadRequest);
        var enabled = await (await op.Api.PostJson("/api/v1/auth/mfa/ativar", new { code = TotpNow(env, secret) })).JsonAsync(HttpStatusCode.OK);
        var codes = enabled["recoveryCodes"]!.AsArray().Select(c => (string)c!).ToList();
        Assert.Equal(10, codes.Count);
        Assert.True((bool)(await op.Api.GetJsonAsync("/api/v1/auth/sessao"))["mfaEnabled"]!);
        await second.GetAsync("/api/v1/auth/sessao").AssertStatusAsync(HttpStatusCode.Unauthorized);

        // Login passa a exigir o segundo fator; código de recuperação vale uma única vez.
        using var c1 = env.Factory.NewClient();
        Assert.Equal("mfa-required", (string?)(await (await c1.LoginAsync(op.Email)).JsonAsync(HttpStatusCode.OK))["stage"]);
        await c1.LoginAsync(op.Email, mfaCode: codes[0]).AssertStatusAsync(HttpStatusCode.OK);
        using var c2 = env.Factory.NewClient();
        await c2.LoginAsync(op.Email, mfaCode: codes[0]).AssertStatusAsync(HttpStatusCode.Unauthorized);
        // TOTP do passo já usado na ativação é recusado (anti-replay); o próximo passo vale.
        await c2.LoginAsync(op.Email, mfaCode: TotpNow(env, secret)).AssertStatusAsync(HttpStatusCode.Unauthorized);
        await c2.LoginAsync(op.Email, mfaCode: TotpNow(env, secret, 1)).AssertStatusAsync(HttpStatusCode.OK);

        await op.Api.PostJson("/api/v1/auth/mfa/desativar", new { password = TestData.Password, code = codes[0] })
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        await op.Api.PostJson("/api/v1/auth/mfa/desativar", new { password = TestData.Password, code = codes[1] })
            .AssertStatusAsync(HttpStatusCode.NoContent);
        using var c3 = env.Factory.NewClient();
        Assert.Equal("ready", (string?)(await c3.SignInAsync(op.Email))["stage"]);
        await using var db = env.MigratorDb();
        Assert.True(await db.Audit.AnyAsync(a => a.ResourceId == op.Account && a.Action == "acesso.mfa.ativar"));
        Assert.True(await db.Audit.AnyAsync(a => a.ResourceId == op.Account && a.Action == "acesso.mfa.desativar"));
    }

    /// <summary>Etapa mfa-enroll: ativar leva a sessão a context-required (via refresh) e revoga as outras famílias.</summary>
    [Fact]
    public async Task Mfa_enrollment_stage_moves_session_to_context_selection()
    {
        var t = await env.Data.TenantAsync();
        var (_, m, email) = await env.Data.UserAsync(t, "TA", allBranches: true);
        using var other = env.Factory.NewClient();
        var first = await (await other.LoginAsync(email)).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("mfa-enroll", (string?)first["stage"]);
        other.Use(first);

        using var api = env.Factory.NewClient();
        var login = await (await api.LoginAsync(email)).JsonAsync(HttpStatusCode.OK);
        api.Use(login);
        await api.PostJson("/api/v1/auth/senhas/alterar", new { currentPassword = TestData.Password, newPassword = "outra-senha-ficticia-2" })
            .AssertStatusAsync(HttpStatusCode.Forbidden);
        var setup = await (await api.PostJson("/api/v1/auth/mfa/preparar", new { password = TestData.Password })).JsonAsync(HttpStatusCode.OK);
        var secret = SecretFromUri((string)setup["provisioningUri"]!);
        await api.PostJson("/api/v1/auth/mfa/ativar", new { code = TotpNow(env, secret) }).AssertStatusAsync(HttpStatusCode.OK);

        // Token da etapa anterior deixa de valer; refresh emite context-required.
        await api.GetAsync("/api/v1/auth/sessao").AssertStatusAsync(HttpStatusCode.Unauthorized);
        var refreshed = await (await api.RefreshAsync()).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("context-required", (string?)refreshed["stage"]);
        var sel = await (await api.PostAsync("/api/v1/auth/contexto", new { membershipId = m }, idempotent: false)).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("ready", (string?)sel["stage"]);
        api.Use(sel);
        await api.GetAsync("/api/v1/admin/usuarios").AssertStatusAsync(HttpStatusCode.OK);
        await other.GetAsync("/api/v1/auth/sessao").AssertStatusAsync(HttpStatusCode.Unauthorized);
    }

    /// <summary>Compatibilidade com o convite inicial do TA criado pelo provision-tenant (M03): hash do código humano normalizado.</summary>
    [Fact]
    public async Task Bootstrap_invite_from_provision_tenant_is_accepted_by_new_account()
    {
        var t = await env.Data.TenantAsync();
        var email = $"bootstrap.{Guid.NewGuid():N}@exemplo.test";
        var code = LogiFlow.Api.Infrastructure.Security.OpaqueTokens.NewHumanCode();
        await env.Data.ExecuteAsync(async db =>
        {
            db.Challenges.Add(new LogiFlow.Api.Modules.Acesso.Data.Challenge
            {
                Id = Guid.CreateVersion7(), Kind = "invite", TenantId = t.TenantId, RoleId = t.Roles["TA"], AllBranches = true,
                BranchIds = [t.BranchA], EmailNorm = email, CreatedAt = env.Clock.GetUtcNow(), ExpiresAt = env.Clock.GetUtcNow().AddHours(48),
                TokenHash = LogiFlow.Api.Infrastructure.Security.OpaqueTokens.Hash(LogiFlow.Api.Infrastructure.Security.OpaqueTokens.NormalizeHumanCode(code)),
            });
            await Task.CompletedTask;
        });
        await AcceptNewAsync(env, code, "Administradora Inicial").AssertStatusAsync(HttpStatusCode.NoContent);
        await using var db = env.MigratorDb();
        var m = await db.Memberships.SingleAsync(x => x.TenantId == t.TenantId && x.RoleId == t.Roles["TA"]);
        Assert.True(m.AllBranches);
        Assert.Equal(email, (await db.Accounts.SingleAsync(a => a.Id == m.AccountId)).EmailNorm);
        using var api = env.Factory.NewClient();
        Assert.Equal("mfa-enroll", (string?)(await (await api.LoginAsync(email)).JsonAsync(HttpStatusCode.OK))["stage"]);
    }
}
