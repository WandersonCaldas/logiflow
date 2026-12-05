using System.Net;
using System.Text.Json.Nodes;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;

namespace LogiFlow.Tests.Integration.Acesso;

/// <summary>M02 administrativo: convites, membros, perfis e recuperação manual (TE-02-02, TE-02-04; NT-01/02/03/07).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class AdminAccessTests(TestEnvironment env)
{
    private const string Invites = "/api/v1/admin/convites";

    /// <summary>EP-02-10/30/19: convite manual inédito mostra código uma vez; replay não devolve segredo; aceite único.</summary>
    [Fact]
    public async Task Manual_invite_is_accepted_once_and_replay_never_returns_the_code()
    {
        var t = await env.Data.TenantAsync();
        var ta = await SignedAsync(env, t, "TA", allBranches: true);
        var email = $"novo.{Guid.NewGuid():N}@exemplo.test";
        var key = Guid.NewGuid();
        var body = new { email, roleId = t.Roles["OP"], branchIds = new[] { t.BranchA }, delivery = "manual" };

        var created = await (await ta.Api.PostAsync(Invites, body, key: key)).JsonAsync(HttpStatusCode.OK);
        var code = (string)created["manualCode"]!;
        Assert.Equal("pending", (string?)created["status"]);
        var inviteId = (string)created["id"]!;

        // Replay com a mesma chave: mesmo convite, sem código. Conteúdo divergente: 409.
        var replay = await (await ta.Api.PostAsync(Invites, body, key: key)).JsonAsync(HttpStatusCode.OK);
        Assert.Equal(inviteId, (string?)replay["id"]);
        Assert.Null(replay["manualCode"]);
        await ta.Api.PostAsync(Invites, body with { }, key: key).AssertStatusAsync(HttpStatusCode.OK);
        await ta.Api.PostAsync(Invites, new { email, roleId = t.Roles["OS"], branchIds = new[] { t.BranchA }, delivery = "manual" }, key: key)
            .AssertStatusAsync(HttpStatusCode.Conflict, "CHAVE_REUTILIZADA");

        // Código só como hash no banco; trilha sem o código.
        await using (var db = env.MigratorDb())
        {
            var ch = await db.Challenges.SingleAsync(c => c.Id == Guid.Parse(inviteId));
            Assert.NotEqual(code, ch.TokenHash);
            Assert.Null(ch.ProtectedPayload);
            var audit = await db.Audit.Where(a => a.ResourceId == ch.Id).ToListAsync();
            Assert.Contains(audit, a => a.Action == "acesso.convite.emitir" && a.ActorId == ta.Membership);
            Assert.DoesNotContain(audit, a => a.ChangesJson.Contains(code.Replace("-", "")) || a.ChangesJson.Contains(code));
        }

        var pending = await ta.Api.GetJsonAsync($"{Invites}?status=pending");
        Assert.Contains(pending["items"]!.AsArray(), i => (string?)i!["id"] == inviteId);
        Assert.Null(pending["items"]!.AsArray().First(i => (string?)i!["id"] == inviteId)!["manualCode"]);

        await AcceptNewAsync(env, code).AssertStatusAsync(HttpStatusCode.NoContent);
        // Reuso do convite negado.
        await AcceptNewAsync(env, code).AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");

        using var user = env.Factory.NewClient();
        var ready = await user.SignInAsync(email);
        Assert.Equal("ready", (string?)ready["stage"]);
        Assert.Equal(t.TenantId.ToString(), (string?)ready["context"]!["tenantId"]);
        var branches = ready["context"]!["branches"]!.AsArray();
        Assert.Single(branches);
        Assert.Equal(t.BranchA.ToString(), (string?)branches[0]!["id"]);

        var accepted = await ta.Api.GetJsonAsync($"{Invites}?status=accepted");
        Assert.Contains(accepted["items"]!.AsArray(), i => (string?)i!["id"] == inviteId);
        await using (var db = env.MigratorDb())
            Assert.True(await db.Audit.AnyAsync(a => a.Action == "acesso.convite.aceitar" && a.TenantId == t.TenantId));
    }

    /// <summary>RN-02-03: conta existente aceita autenticada e somente a destinatária; contextos permanecem separados.</summary>
    [Fact]
    public async Task Existing_account_must_authenticate_and_be_the_recipient_to_accept()
    {
        var a = await env.Data.TenantAsync();
        var b = await env.Data.TenantAsync();
        var ta = await SignedAsync(env, a, "TA", allBranches: true);
        var (_, _, existingEmail) = await env.Data.UserAsync(b, "OP", [b.BranchA]);
        var (_, _, otherEmail) = await env.Data.UserAsync(b, "OP", [b.BranchA]);

        var inv = await (await ta.Api.PostAsync(Invites,
            new { email = existingEmail, roleId = a.Roles["PL"], branchIds = new[] { a.BranchB }, delivery = "manual" }))
            .JsonAsync(HttpStatusCode.OK);
        var code = (string)inv["manualCode"]!;

        await AcceptNewAsync(env, code).AssertStatusAsync(HttpStatusCode.Unauthorized);

        using var other = env.Factory.NewClient();
        await other.SignInAsync(otherEmail);
        await other.PostJson("/api/v1/auth/convites/aceitar", new { code }).AssertStatusAsync((HttpStatusCode)422);

        using var owner = env.Factory.NewClient();
        await owner.SignInAsync(existingEmail);
        await owner.PostJson("/api/v1/auth/convites/aceitar", new { code }).AssertStatusAsync(HttpStatusCode.NoContent);
        var contexts = (await owner.GetJsonAsync("/api/v1/auth/sessao"))["context"];
        Assert.Equal(b.TenantId.ToString(), (string?)contexts!["tenantId"]);

        using var relog = env.Factory.NewClient();
        var login = await (await relog.LoginAsync(existingEmail)).JsonAsync(HttpStatusCode.OK);
        relog.Use(login);
        var list = (await relog.GetJsonAsync("/api/v1/auth/contextos")).AsArray();
        Assert.Equal(2, list.Count);
        Assert.Contains(list, c => (string?)c!["tenantId"] == a.TenantId.ToString());
    }

    /// <summary>TE-02-02 / NT-02: TA restrito à filial A não concede filial B, alcance global nem capacidade superior.</summary>
    [Fact]
    public async Task Restricted_admin_cannot_grant_other_branch_global_scope_or_superior_role()
    {
        var t = await env.Data.TenantAsync();
        // Garante outro administrador global (RN-02-02) e um TA restrito à filial A.
        await SignedAsync(env, t, "TA", allBranches: true);
        var ta = await SignedAsync(env, t, "TA", branches: [t.BranchA]);
        string Email() => $"alvo.{Guid.NewGuid():N}@exemplo.test";

        await ta.Api.PostAsync(Invites, new { email = Email(), roleId = t.Roles["OP"], branchIds = new[] { t.BranchB }, delivery = "manual" })
            .AssertStatusAsync(HttpStatusCode.BadRequest, "ENTRADA_INVALIDA");
        await ta.Api.PostAsync(Invites, new { email = Email(), roleId = t.Roles["OP"], branchIds = (Guid[]?)null, delivery = "manual" })
            .AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        // Sem branchIds (omitido) é entrada inválida, não grant global.
        await ta.Api.PostAsync(Invites, new { email = Email(), roleId = t.Roles["OP"], delivery = "manual" })
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        // PP tem capacidades de privacidade que o TA não possui.
        await ta.Api.PostAsync(Invites, new { email = Email(), roleId = t.Roles["PP"], branchIds = new[] { t.BranchA }, delivery = "manual" })
            .AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        // Perfil do portal do cliente não compõe vínculo interno.
        await ta.Api.PostAsync(Invites, new { email = Email(), roleId = t.Roles["CA"], branchIds = new[] { t.BranchA }, delivery = "manual" })
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        await ta.Api.PostAsync(Invites, new { email = Email(), roleId = t.Roles["OP"], branchIds = new[] { t.BranchA }, delivery = "manual" })
            .AssertStatusAsync(HttpStatusCode.OK);

        // Membro com filial B fica fora do alcance de leitura e gestão do TA restrito.
        var (_, mB, _) = await env.Data.UserAsync(t, "OP", [t.BranchB]);
        await ta.Api.GetAsync($"/api/v1/admin/usuarios/{mB}").AssertStatusAsync(HttpStatusCode.NotFound);
        var list = await ta.Api.GetJsonAsync("/api/v1/admin/usuarios?pageSize=100");
        Assert.DoesNotContain(list["items"]!.AsArray(), i => (string?)i!["id"] == mB.ToString());
        // Membro de A e B: visível, mas não gerenciável (alcance superior).
        var (_, mAB, _) = await env.Data.UserAsync(t, "OP", [t.BranchA, t.BranchB]);
        var etag = await ta.Api.ETagOf($"/api/v1/admin/usuarios/{mAB}");
        await ta.Api.PatchAsync($"/api/v1/admin/usuarios/{mAB}", new { active = false }, etag)
            .AssertStatusAsync((HttpStatusCode)422);
    }

    /// <summary>RN-02-02 / TE-02-02: reduzir alcance ou inativar incrementa a revisão e derruba a sessão no próximo acesso.</summary>
    [Fact]
    public async Task Patching_member_requires_if_match_and_reductions_revoke_sessions()
    {
        var t = await env.Data.TenantAsync();
        var ta = await SignedAsync(env, t, "TA", allBranches: true);
        var op = await SignedAsync(env, t, "OP", branches: [t.BranchA, t.BranchB]);
        var url = $"/api/v1/admin/usuarios/{op.Membership}";

        var detail = await ta.Api.GetAsync(url);
        var etag = detail.Headers.ETag!.Tag;
        var view = await detail.JsonAsync(HttpStatusCode.OK);
        Assert.Equal(op.Email, (string?)view["email"]);
        Assert.Equal(2, view["branchIds"]!.AsArray().Count);

        await ta.Api.PatchAsync(url, new { branchIds = new[] { t.BranchA } }).AssertStatusAsync((HttpStatusCode)428);
        await ta.Api.PatchAsync(url, new { branchIds = new[] { t.BranchA } }, "\"v999\"").AssertStatusAsync((HttpStatusCode)412);
        await ta.Api.PatchAsync(url, new { roleId = (Guid?)null }, etag).AssertStatusAsync(HttpStatusCode.BadRequest);
        await ta.Api.PatchAsync(url, new { unknown = 1 }, etag).AssertStatusAsync(HttpStatusCode.BadRequest);

        // Ampliação (nova filial) não derruba a sessão; redução sim.
        var reduced = await (await ta.Api.PatchAsync(url, new { branchIds = new[] { t.BranchA } }, etag)).JsonAsync(HttpStatusCode.OK);
        Assert.Single(reduced["branchIds"]!.AsArray());
        await op.Api.GetAsync("/api/v1/auth/sessao").AssertStatusAsync(HttpStatusCode.Unauthorized);
        await using (var db = env.MigratorDb())
        {
            var m = await db.Memberships.SingleAsync(x => x.Id == op.Membership);
            Assert.Equal(2, m.AuthRevision);
            Assert.True(await db.Audit.AnyAsync(a => a.ResourceId == op.Membership && a.Action == "acesso.membro.reduzir"));
        }

        // Nova sessão funciona com o alcance reduzido; inativar derruba novamente.
        using var again = env.Factory.NewClient();
        await again.SignInAsync(op.Email);
        var etag2 = await ta.Api.ETagOf(url);
        var inactive = await (await ta.Api.PatchAsync(url, new { active = false }, etag2)).JsonAsync(HttpStatusCode.OK);
        Assert.False((bool)inactive["active"]!);
        await again.GetAsync("/api/v1/auth/sessao").AssertStatusAsync(HttpStatusCode.Unauthorized);
        var filtered = await ta.Api.GetJsonAsync("/api/v1/admin/usuarios?status=inactive");
        Assert.Contains(filtered["items"]!.AsArray(), i => (string?)i!["id"] == op.Membership.ToString());
        await ta.Api.GetAsync("/api/v1/admin/usuarios?status=bogus").AssertStatusAsync(HttpStatusCode.BadRequest);
        await ta.Api.GetAsync("/api/v1/admin/usuarios?foo=1").AssertStatusAsync(HttpStatusCode.BadRequest);

        // Último administrador ativo não pode ser inativado (RN-02-02).
        var selfUrl = $"/api/v1/admin/usuarios/{ta.Membership}";
        await ta.Api.PatchAsync(selfUrl, new { active = false }, await ta.Api.ETagOf(selfUrl))
            .AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
    }

    /// <summary>NT-01 / TE-02-06 (admin): empresa B não lê, altera nem revoga recursos de acesso da empresa A.</summary>
    [Fact]
    public async Task Tenant_b_cannot_read_or_change_tenant_a_access()
    {
        var a = await env.Data.TenantAsync();
        var b = await env.Data.TenantAsync();
        var taA = await SignedAsync(env, a, "TA", allBranches: true);
        var taB = await SignedAsync(env, b, "TA", allBranches: true);

        var inv = await (await taA.Api.PostAsync(Invites,
            new { email = $"x.{Guid.NewGuid():N}@exemplo.test", roleId = a.Roles["OP"], branchIds = new[] { a.BranchA }, delivery = "manual" }))
            .JsonAsync(HttpStatusCode.OK);
        var inviteId = (string)inv["id"]!;

        await taB.Api.GetAsync($"/api/v1/admin/usuarios/{taA.Membership}").AssertStatusAsync(HttpStatusCode.NotFound);
        await taB.Api.PatchAsync($"/api/v1/admin/usuarios/{taA.Membership}", new { active = false }, "\"v1\"")
            .AssertStatusAsync(HttpStatusCode.NotFound);
        await taB.Api.PostAsync($"{Invites}/{inviteId}/revogar", new { reason = "teste" }).AssertStatusAsync(HttpStatusCode.NotFound);
        await taB.Api.PostAsync($"/api/v1/admin/usuarios/{taA.Membership}/recuperacao", new { reason = "teste" }, idempotent: false)
            .AssertStatusAsync(HttpStatusCode.NotFound);
        await taB.Api.GetAsync($"/api/v1/admin/perfis/{a.Roles["OP"]}").AssertStatusAsync(HttpStatusCode.NotFound);
        var members = await taB.Api.GetJsonAsync("/api/v1/admin/usuarios?pageSize=100");
        Assert.DoesNotContain(members["items"]!.AsArray(), i => (string?)i!["id"] == taA.Membership.ToString());
        var invites = await taB.Api.GetJsonAsync($"{Invites}?pageSize=100");
        Assert.DoesNotContain(invites["items"]!.AsArray(), i => (string?)i!["id"] == inviteId);
        Assert.Equal(0, (long)invites["total"]!);

        // Revogação pela empresa A: aceite passa a falhar; segunda revogação é estado inválido.
        await taA.Api.PostAsync($"{Invites}/{inviteId}/revogar", new { reason = "enviado por engano" }).AssertStatusAsync(HttpStatusCode.NoContent);
        await taA.Api.PostAsync($"{Invites}/{inviteId}/revogar", new { reason = "de novo" }).AssertStatusAsync(HttpStatusCode.Conflict);
        await AcceptNewAsync(env, (string)inv["manualCode"]!).AssertStatusAsync((HttpStatusCode)422);
        await using var db = env.MigratorDb();
        Assert.True(await db.Audit.AnyAsync(x => x.ResourceId == Guid.Parse(inviteId) && x.Action == "acesso.convite.revogar" &&
                                                 x.Reason == "enviado por engano"));
    }

    /// <summary>EP-02-12/13/14: PUT cria com If-None-Match e altera com If-Match; base imutável; matriz admin x cliente.</summary>
    [Fact]
    public async Task Custom_roles_follow_preconditions_matrix_and_delegation()
    {
        var t = await env.Data.TenantAsync();
        var ta = await SignedAsync(env, t, "TA", allBranches: true);
        var id = Guid.NewGuid();
        var url = $"/api/v1/admin/perfis/{id}";
        var body = new { name = "Conferente noturno", permissions = new[] { "acesso.read", "organizacao.read-branches" }, active = true };

        await ta.Api.PutAsync(url, body).AssertStatusAsync((HttpStatusCode)428);
        var create = await ta.Api.PutAsync(url, body, createOnly: true);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        Assert.Equal("\"v1\"", create.Headers.ETag!.Tag);
        Assert.Equal($"/api/v1/admin/perfis/{id}", create.Headers.Location!.ToString());
        var role = await create.JsonAsync(HttpStatusCode.Created);
        Assert.Equal("admin", (string?)role["realm"]);
        Assert.False((bool)role["builtIn"]!);
        await ta.Api.PutAsync(url, body, createOnly: true).AssertStatusAsync((HttpStatusCode)412);
        await ta.Api.PutAsync($"/api/v1/admin/perfis/{Guid.NewGuid()}", body, createOnly: true)
            .AssertStatusAsync(HttpStatusCode.Conflict, "REFERENCIA_DUPLICADA");

        // Matriz: capacidade do portal do cliente e capacidade além do ator.
        await ta.Api.PutAsync(url, body with { permissions = new[] { "acesso.read-team" } }, "\"v1\"")
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        await ta.Api.PutAsync(url, body with { permissions = new[] { "auditoria.act-privacy" } }, "\"v1\"")
            .AssertStatusAsync((HttpStatusCode)422);
        await ta.Api.PutAsync($"/api/v1/admin/perfis/{t.Roles["OP"]}", body, "\"v1\"").AssertStatusAsync((HttpStatusCode)422);

        // Vínculo com o perfil; redução de capacidades derruba a sessão dele.
        var email = $"custom.{Guid.NewGuid():N}@exemplo.test";
        var acc = await env.Data.AccountAsync(email);
        await env.Data.ExecuteAsync(async db =>
        {
            db.Memberships.Add(new LogiFlow.Api.Modules.Acesso.Data.Membership { TenantId = t.TenantId, AccountId = acc, RoleId = id, AllBranches = true });
            await Task.CompletedTask;
        });
        using var member = env.Factory.NewClient();
        await member.SignInAsync(email);
        Assert.Contains("acesso.read", (await member.GetJsonAsync("/api/v1/auth/sessao"))["permissions"]!.AsArray().Select(p => (string?)p));

        var updated = await (await ta.Api.PutAsync(url, body with { permissions = new[] { "organizacao.read-branches" } }, "\"v1\""))
            .JsonAsync(HttpStatusCode.OK);
        Assert.Equal(2, (long)updated["version"]!);
        await member.GetAsync("/api/v1/auth/sessao").AssertStatusAsync(HttpStatusCode.Unauthorized);
        await ta.Api.PutAsync(url, body, "\"v1\"").AssertStatusAsync((HttpStatusCode)412);

        var list = await ta.Api.GetJsonAsync("/api/v1/admin/perfis?pageSize=100&sort=name");
        var items = list["items"]!.AsArray();
        Assert.Contains(items, r => (string?)r!["id"] == id.ToString());
        Assert.Contains(items, r => (string?)r!["id"] == t.Roles["TA"].ToString() && (bool)r["builtIn"]!);
        Assert.DoesNotContain(items, r => (string?)r!["realm"] == "client");

        // AU lê perfis, mas não altera.
        var au = await SignedAsync(env, t, "AU", allBranches: true);
        await au.Api.GetAsync(url).AssertStatusAsync(HttpStatusCode.OK);
        await au.Api.PutAsync(url, body, "\"v2\"").AssertStatusAsync(HttpStatusCode.Forbidden);
        await using var check = env.MigratorDb();
        Assert.True(await check.Audit.AnyAsync(a => a.ResourceId == id && a.Action == "acesso.perfil.reduzir"));
    }

    /// <summary>TE-02-04 / RF-02-04: recuperação manual com motivo e trilha sem código; código de uso único.</summary>
    [Fact]
    public async Task Manual_recovery_is_audited_without_code_and_single_use()
    {
        var t = await env.Data.TenantAsync();
        var ta = await SignedAsync(env, t, "TA", allBranches: true);
        var op = await SignedAsync(env, t, "OP", branches: [t.BranchA]);
        var url = $"/api/v1/admin/usuarios/{op.Membership}/recuperacao";

        await ta.Api.PostAsync(url, new { reason = "" }, idempotent: false).AssertStatusAsync(HttpStatusCode.BadRequest);
        await ta.Api.PostAsync($"/api/v1/admin/usuarios/{ta.Membership}/recuperacao", new { reason = "própria" }, idempotent: false)
            .AssertStatusAsync((HttpStatusCode)422);
        var issued = await (await ta.Api.PostAsync(url, new { reason = "identidade confirmada por telefone" }, idempotent: false))
            .JsonAsync(HttpStatusCode.OK);
        var code = (string)issued["code"]!;

        await using (var db = env.MigratorDb())
        {
            var entry = await db.Audit.SingleAsync(a => a.ResourceId == op.Membership && a.Action == "acesso.recuperacao.emitir");
            Assert.Equal("identidade confirmada por telefone", entry.Reason);
            Assert.DoesNotContain(code, entry.ChangesJson);
            Assert.DoesNotContain(code.Replace("-", ""), entry.ChangesJson);
        }

        using var anon = env.Factory.NewClient();
        anon.EnsurePreSessionCsrf();
        const string newPassword = "nova-senha-ficticia-456";
        await anon.PostJson("/api/v1/auth/senhas/redefinir", new { code, newPassword = "curta" }).AssertStatusAsync(HttpStatusCode.BadRequest);
        await anon.PostJson("/api/v1/auth/senhas/redefinir", new { code, newPassword }).AssertStatusAsync(HttpStatusCode.NoContent);
        await anon.PostJson("/api/v1/auth/senhas/redefinir", new { code, newPassword }).AssertStatusAsync((HttpStatusCode)422);

        // Sessão anterior revogada; nova senha vale e a antiga não.
        await op.Api.GetAsync("/api/v1/auth/sessao").AssertStatusAsync(HttpStatusCode.Unauthorized);
        using var relog = env.Factory.NewClient();
        await relog.LoginAsync(op.Email).AssertStatusAsync(HttpStatusCode.Unauthorized);
        await relog.LoginAsync(op.Email, newPassword).AssertStatusAsync(HttpStatusCode.OK);

        // Conta com vínculo em outra empresa não é recuperável por um administrador (credencial global).
        var other = await env.Data.TenantAsync();
        var (acc2, m2, _) = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        await env.Data.MembershipAsync(acc2, other, "OP", [other.BranchA]);
        await ta.Api.PostAsync($"/api/v1/admin/usuarios/{m2}/recuperacao", new { reason = "teste" }, idempotent: false)
            .AssertStatusAsync((HttpStatusCode)422);
    }
}
