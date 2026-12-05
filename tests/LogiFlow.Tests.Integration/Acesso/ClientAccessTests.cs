using System.Net;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;

namespace LogiFlow.Tests.Integration.Acesso;

/// <summary>M02 cliente: provisionamento do primeiro CA e equipe (TE-02-02, TE-02-04, TE-02-05, TE-02-06; NT-01/02).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class ClientAccessTests(TestEnvironment env)
{
    private static string Access(Guid client) => $"/api/v1/admin/clientes/{client}/convites-de-acesso";

    /// <summary>TE-02-06: TA convida o CA de C1; aceite dá só o portal C1; CA convida a equipe; empresa B não vê nem revoga.</summary>
    [Fact]
    public async Task Provisioned_client_admin_gets_only_client_portal_and_invites_team()
    {
        var t = await env.Data.TenantAsync();
        var other = await env.Data.TenantAsync();
        var ta = await SignedAsync(env, t, "TA", allBranches: true);
        var taB = await SignedAsync(env, other, "TA", allBranches: true);
        var caEmail = $"ca.{Guid.NewGuid():N}@exemplo.test";

        var created = await (await ta.Api.PostAsync(Access(t.Client1), new { email = caEmail, delivery = "manual" }))
            .JsonAsync(HttpStatusCode.Created);
        var inviteId = (string)created["id"]!;
        Assert.Equal(t.Roles["CA"].ToString(), (string?)created["roleId"]);

        // Empresa B: 404 para listar/emitir/revogar no cliente da empresa A.
        await taB.Api.GetAsync(Access(t.Client1)).AssertStatusAsync(HttpStatusCode.NotFound);
        await taB.Api.PostAsync($"{Access(t.Client1)}/{inviteId}/revogar", new { reason = "x" }).AssertStatusAsync(HttpStatusCode.NotFound);
        await taB.Api.PostAsync(Access(t.Client1), new { email = caEmail, delivery = "manual" }).AssertStatusAsync(HttpStatusCode.NotFound);
        // Convite de C1 não aparece em C2 nem na lista de convites internos.
        Assert.Equal(0, (long)(await ta.Api.GetJsonAsync(Access(t.Client2)))["total"]!);
        Assert.DoesNotContain((await ta.Api.GetJsonAsync("/api/v1/admin/convites"))["items"]!.AsArray(),
            i => (string?)i!["id"] == inviteId);
        Assert.Contains((await ta.Api.GetJsonAsync(Access(t.Client1)))["items"]!.AsArray(), i => (string?)i!["id"] == inviteId);

        await AcceptNewAsync(env, (string)created["manualCode"]!).AssertStatusAsync(HttpStatusCode.NoContent);
        using var ca = env.Factory.NewClient();
        var ready = await ca.SignInAsync(caEmail);
        Assert.Equal("client", (string?)ready["context"]!["portal"]);
        Assert.Equal(t.Client1.ToString(), (string?)ready["context"]!["clientId"]);
        Assert.Single((await ca.GetJsonAsync("/api/v1/auth/contextos")).AsArray());
        // Cliente sem acesso ao administrativo.
        await ca.GetAsync("/api/v1/admin/usuarios").AssertStatusAsync(HttpStatusCode.Forbidden);
        await ca.GetAsync(Access(t.Client1)).AssertStatusAsync(HttpStatusCode.Forbidden);

        // Primeiro administrador já existe: provisionamento adicional é da equipe do cliente.
        await ta.Api.PostAsync(Access(t.Client1), new { email = $"ca2.{Guid.NewGuid():N}@exemplo.test", delivery = "manual" })
            .AssertStatusAsync(HttpStatusCode.Conflict);

        // Equipe: perfis permitidos e convite de CO.
        var roles = (await ca.GetJsonAsync("/api/v1/cliente/equipe/perfis")).AsArray();
        Assert.Equal(new[] { "CA", "CO", "CF", "CL" }.Select(c => t.Roles[c].ToString()), roles.Select(r => (string?)r!["id"]));
        await ca.PostAsync("/api/v1/cliente/equipe/convites", new { email = "x@exemplo.test", roleId = t.Roles["TA"], delivery = "manual" })
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        var coEmail = $"co.{Guid.NewGuid():N}@exemplo.test";
        var teamInvite = await (await ca.PostAsync("/api/v1/cliente/equipe/convites",
            new { email = coEmail, roleId = t.Roles["CO"], delivery = "manual" })).JsonAsync(HttpStatusCode.OK);
        await AcceptNewAsync(env, (string)teamInvite["manualCode"]!).AssertStatusAsync(HttpStatusCode.NoContent);

        var team = await ca.GetJsonAsync("/api/v1/cliente/equipe");
        Assert.Equal(2, (long)team["total"]!);
        Assert.All(team["items"]!.AsArray(), m => Assert.Null(m!["branchIds"]));

        // O CO não administra a equipe.
        using var co = env.Factory.NewClient();
        await co.SignInAsync(coEmail);
        await co.GetAsync("/api/v1/cliente/equipe").AssertStatusAsync(HttpStatusCode.Forbidden);
    }

    /// <summary>RN-02-05: cliente inativo ou sem portal habilitado não recebe convite de acesso.</summary>
    [Fact]
    public async Task Client_without_enabled_portal_cannot_be_provisioned()
    {
        var t = await env.Data.TenantAsync();
        var ta = await SignedAsync(env, t, "TA", allBranches: true);
        await env.Data.ExecuteAsync(async db => (await db.Clients.SingleAsync(c => c.Id == t.Client2)).PortalEnabled = false);
        await ta.Api.PostAsync(Access(t.Client2), new { email = $"c.{Guid.NewGuid():N}@exemplo.test", delivery = "manual" })
            .AssertStatusAsync((HttpStatusCode)422);
        await ta.Api.PostAsync(Access(Guid.NewGuid()), new { email = $"c.{Guid.NewGuid():N}@exemplo.test", delivery = "manual" })
            .AssertStatusAsync(HttpStatusCode.NotFound);
    }

    /// <summary>TE-02-05: convite do próprio cliente aparece até expirar ou ser revogado; de outro cliente nunca aparece.</summary>
    [Fact]
    public async Task Team_invites_list_own_client_only_and_reflect_revocation_and_expiry()
    {
        var t = await env.Data.TenantAsync();
        var ca1 = await SignedAsync(env, t, "CA", clientId: t.Client1);
        var ca2 = await SignedAsync(env, t, "CA", clientId: t.Client2);
        const string url = "/api/v1/cliente/equipe/convites";

        var i1 = await (await ca1.Api.PostAsync(url, new { email = $"a.{Guid.NewGuid():N}@exemplo.test", roleId = t.Roles["CL"], delivery = "manual" }))
            .JsonAsync(HttpStatusCode.OK);
        var i2 = await (await ca1.Api.PostAsync(url, new { email = $"b.{Guid.NewGuid():N}@exemplo.test", roleId = t.Roles["CF"], delivery = "manual" }))
            .JsonAsync(HttpStatusCode.OK);
        var other = await (await ca2.Api.PostAsync(url, new { email = $"c.{Guid.NewGuid():N}@exemplo.test", roleId = t.Roles["CO"], delivery = "manual" }))
            .JsonAsync(HttpStatusCode.OK);

        var pending = await ca1.Api.GetJsonAsync($"{url}?status=pending");
        var ids = pending["items"]!.AsArray().Select(i => (string?)i!["id"]).ToList();
        Assert.Contains((string?)i1["id"], ids);
        Assert.Contains((string?)i2["id"], ids);
        Assert.DoesNotContain((string?)other["id"], ids);
        Assert.Equal(2, (long)pending["total"]!);

        // C1 não revoga convite de C2 (404) e revoga o próprio.
        await ca1.Api.PostAsync($"{url}/{other["id"]}/revogar", new { reason = "x" }).AssertStatusAsync(HttpStatusCode.NotFound);
        await ca1.Api.PostAsync($"{url}/{i1["id"]}/revogar", new { reason = "pessoa desistiu" }).AssertStatusAsync(HttpStatusCode.NoContent);

        // Expiração (48 h) simulada no armazenamento.
        await env.Data.ExecuteAsync(async db =>
            (await db.Challenges.SingleAsync(c => c.Id == Guid.Parse((string)i2["id"]!))).ExpiresAt = env.Clock.GetUtcNow().AddMinutes(-1));

        Assert.Equal(0, (long)(await ca1.Api.GetJsonAsync($"{url}?status=pending"))["total"]!);
        var revoked = await ca1.Api.GetJsonAsync($"{url}?status=revoked");
        Assert.Equal((string?)i1["id"], (string?)revoked["items"]![0]!["id"]);
        var expired = await ca1.Api.GetJsonAsync($"{url}?status=expired");
        Assert.Equal((string?)i2["id"], (string?)expired["items"]![0]!["id"]);
        await AcceptNewAsync(env, (string)i2["manualCode"]!).AssertStatusAsync((HttpStatusCode)422);
        await ca1.Api.GetAsync($"{url}?status=foo").AssertStatusAsync(HttpStatusCode.BadRequest);
    }

    /// <summary>TE-02-02 / TE-02-04: CA de C1 não altera nem recupera membro de C2; reduções derrubam sessão; último CA permanece.</summary>
    [Fact]
    public async Task Client_admin_manages_only_own_team_and_keeps_one_admin()
    {
        var t = await env.Data.TenantAsync();
        var ca1 = await SignedAsync(env, t, "CA", clientId: t.Client1);
        var co1 = await SignedAsync(env, t, "CO", clientId: t.Client1);
        var (_, co2, _) = await env.Data.UserAsync(t, "CO", clientId: t.Client2);
        const string team = "/api/v1/cliente/equipe";

        await ca1.Api.GetAsync($"{team}/{co2}").AssertStatusAsync(HttpStatusCode.NotFound);
        await ca1.Api.PatchAsync($"{team}/{co2}", new { active = false }, "\"v1\"").AssertStatusAsync(HttpStatusCode.NotFound);
        await ca1.Api.PostAsync($"{team}/{co2}/recuperacao", new { reason = "x" }, idempotent: false).AssertStatusAsync(HttpStatusCode.NotFound);
        var list = await ca1.Api.GetJsonAsync($"{team}?pageSize=100");
        Assert.DoesNotContain(list["items"]!.AsArray(), i => (string?)i!["id"] == co2.ToString());

        // CO → CL (redução) derruba a sessão do CO; perfil interno é recusado.
        var etag = await ca1.Api.ETagOf($"{team}/{co1.Membership}");
        await ca1.Api.PatchAsync($"{team}/{co1.Membership}", new { roleId = t.Roles["OP"] }, etag).AssertStatusAsync(HttpStatusCode.BadRequest);
        var changed = await (await ca1.Api.PatchAsync($"{team}/{co1.Membership}", new { roleId = t.Roles["CL"] }, etag)).JsonAsync(HttpStatusCode.OK);
        Assert.Equal(t.Roles["CL"].ToString(), (string?)changed["roleId"]);
        await co1.Api.GetAsync("/api/v1/auth/sessao").AssertStatusAsync(HttpStatusCode.Unauthorized);

        // Recuperação manual no próprio cliente; trilha com motivo.
        var rec = await (await ca1.Api.PostAsync($"{team}/{co1.Membership}/recuperacao", new { reason = "pedido verificado" }, idempotent: false))
            .JsonAsync(HttpStatusCode.OK);
        Assert.NotNull((string?)rec["code"]);
        await using (var db = env.MigratorDb())
            Assert.True(await db.Audit.AnyAsync(a => a.ResourceId == co1.Membership && a.Action == "acesso.equipe.recuperacao-emitir" &&
                                                     a.ClientId == t.Client1 && a.Reason == "pedido verificado"));

        // Último CA do cliente não pode ser inativado.
        var self = $"{team}/{ca1.Membership}";
        await ca1.Api.PatchAsync(self, new { active = false }, await ca1.Api.ETagOf(self)).AssertStatusAsync((HttpStatusCode)422);
    }
}
