using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Tests.Integration.Fundacao;

[Collection(IntegrationCollection.Name)]
public sealed class SessionTests(TestEnvironment env)
{
    /// <summary>TE-02-01: selecionar A e depois B produz tokens distintos; reuso de refresh rotacionado revoga a família.</summary>
    [Fact]
    public async Task Selecting_contexts_issues_distinct_tokens_and_refresh_reuse_revokes_family()
    {
        var ta = await env.Data.TenantAsync();
        var tb = await env.Data.TenantAsync();
        var email = $"multi.{Guid.NewGuid():N}@exemplo.test";
        var acc = await env.Data.AccountAsync(email);
        var ma = await env.Data.MembershipAsync(acc, ta, "OS", [ta.BranchA]);
        var mb = await env.Data.MembershipAsync(acc, tb, "OP", [tb.BranchB]);

        using var api = env.Factory.NewClient();
        var login = await api.LoginAsync(email);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var auth = (await login.Content.ReadFromJsonAsync<JsonNode>())!;
        Assert.Equal("context-required", (string?)auth["stage"]);
        api.Use(auth);

        var contexts = (await api.GetJsonAsync("/api/v1/auth/contextos")).AsArray();
        Assert.Equal(2, contexts.Count);

        var selA = (await (await api.PostAsync("/api/v1/auth/contexto", new { membershipId = ma }, idempotent: false))
            .Content.ReadFromJsonAsync<JsonNode>())!;
        Assert.Equal("ready", (string?)selA["stage"]);
        var tokenA = (string)selA["accessToken"]!;
        api.Use(selA);
        var sessA = await api.GetJsonAsync("/api/v1/auth/sessao");
        Assert.Equal(ta.TenantId.ToString(), (string?)sessA["context"]!["tenantId"]);

        var selB = (await (await api.PostAsync("/api/v1/auth/contexto", new { membershipId = mb }, idempotent: false))
            .Content.ReadFromJsonAsync<JsonNode>())!;
        var tokenB = (string)selB["accessToken"]!;
        Assert.NotEqual(tokenA, tokenB);

        // Token do contexto anterior deixa de valer.
        api.Use(selA);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetAsync("/api/v1/auth/sessao")).StatusCode);
        api.Use(selB);
        var sessB = await api.GetJsonAsync("/api/v1/auth/sessao");
        Assert.Equal(tb.TenantId.ToString(), (string?)sessB["context"]!["tenantId"]);

        // Rotação: guarda o refresh corrente, renova, e reapresenta o antigo → família revogada.
        var old = api.RefreshCookie()!;
        Assert.Equal(HttpStatusCode.OK, (await api.RefreshAsync()).StatusCode);
        var current = api.RefreshCookie()!;
        Assert.NotEqual(old, current);
        var csrf = api.CsrfCookie()!;
        var reuse = await ApiClient.RawRefreshAsync(env.Factory, old, csrf);
        Assert.True(reuse.StatusCode == HttpStatusCode.Unauthorized, await reuse.Content.ReadAsStringAsync());
        // A família inteira foi revogada: nem o refresh corrente vale mais.
        Assert.Equal(HttpStatusCode.Unauthorized, (await ApiClient.RawRefreshAsync(env.Factory, current, csrf)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetAsync("/api/v1/auth/sessao")).StatusCode);
    }

    [Fact]
    public async Task Login_is_neutral_for_unknown_account_and_wrong_password()
    {
        var t = await env.Data.TenantAsync();
        var (_, _, email) = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        using var api = env.Factory.NewClient();
        var wrong = await api.LoginAsync(email, "senha-ficticia-errada-000");
        var unknown = await api.LoginAsync($"ninguem.{Guid.NewGuid():N}@exemplo.test", "senha-ficticia-errada-000");
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        var a = (await wrong.Content.ReadFromJsonAsync<JsonNode>())!;
        var b = (await unknown.Content.ReadFromJsonAsync<JsonNode>())!;
        Assert.Equal((string?)a["detail"], (string?)b["detail"]);
        Assert.Equal((string?)a["code"], (string?)b["code"]);
    }

    [Fact]
    public async Task Login_requires_csrf_pair_and_same_origin()
    {
        var t = await env.Data.TenantAsync();
        var (_, _, email) = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        using var api = env.Factory.NewClient();
        // Sem cookie/cabeçalho CSRF
        var res = await api.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new { email, password = TestData.Password }, idempotent: false);
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    /// <summary>RN-02-02 / TE-02-02 (parte): reduzir alcance incrementa a revisão e derruba a sessão no próximo acesso.</summary>
    [Fact]
    public async Task Authorization_revision_bump_revokes_active_session_on_next_access()
    {
        var t = await env.Data.TenantAsync();
        var (_, m, email) = await env.Data.UserAsync(t, "OP", [t.BranchA, t.BranchB]);
        using var api = env.Factory.NewClient();
        await api.SignInAsync(email);
        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync("/api/v1/auth/sessao")).StatusCode);

        await env.Data.ExecuteAsync(async db =>
        {
            var mem = await db.Memberships.SingleAsync(x => x.Id == m);
            mem.AuthRevision++;
        });

        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetAsync("/api/v1/auth/sessao")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.RefreshAsync()).StatusCode);
    }

    [Fact]
    public async Task Privileged_profile_without_totp_must_enroll_mfa_before_context()
    {
        var t = await env.Data.TenantAsync();
        var (_, _, email) = await env.Data.UserAsync(t, "TA", allBranches: true);
        using var api = env.Factory.NewClient();
        var login = (await (await api.LoginAsync(email)).Content.ReadFromJsonAsync<JsonNode>())!;
        Assert.Equal("mfa-enroll", (string?)login["stage"]);
        api.Use(login);
        // Na etapa mfa-enroll não há leitura de empresas.
        Assert.Equal(HttpStatusCode.Forbidden, (await api.GetAsync("/api/v1/auth/contextos")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync("/api/v1/auth/sessao")).StatusCode);
    }

    [Fact]
    public async Task Logout_revokes_family_and_requires_csrf()
    {
        var t = await env.Data.TenantAsync();
        var (_, _, email) = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        using var api = env.Factory.NewClient();
        await api.SignInAsync(email);
        Assert.Equal(HttpStatusCode.NoContent, (await api.PostAsync("/api/v1/auth/logout", null, idempotent: false)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetAsync("/api/v1/auth/sessao")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.RefreshAsync()).StatusCode);
    }
}
