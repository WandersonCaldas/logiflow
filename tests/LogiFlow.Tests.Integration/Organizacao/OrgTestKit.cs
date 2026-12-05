using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LogiFlow.Tests.Integration.Organizacao;

/// <summary>Apoio dos testes de M03: login de perfis com MFA obrigatório (TA) e corpos fictícios.</summary>
public static class OrgTestKit
{
    /// <summary>TA (MFA obrigatório): conta com TOTP cadastrado e login com código do passo corrente.</summary>
    public static async Task<ApiClient> SignInWithTotpAsync(TestEnvironment env, TenantSeed t, string role,
        Guid[]? branches = null, bool allBranches = false, WebApplicationFactory<Program>? factory = null)
    {
        factory ??= env.Factory;
        var totp = factory.Services.GetRequiredService<TotpService>();
        var secret = totp.NewSecret();
        var email = $"{role.ToLowerInvariant()}.{Guid.NewGuid():N}@exemplo.test";
        var acc = await env.Data.AccountAsync(email, withTotpSecret: true, totpProtected: totp.Protect(secret));
        await env.Data.MembershipAsync(acc, t, role, branches, allBranches);
        var code = TotpService.Compute(Base32.Decode(secret), env.Clock.GetUtcNow().ToUnixTimeSeconds() / 30);
        var api = NewClient(factory);
        var auth = await api.SignInAsync(email, mfaCode: code);
        Assert.Equal("ready", (string?)auth["stage"]);
        return api;
    }

    /// <summary>Cliente HTTPS com cookies para qualquer variação da fábrica (ex.: serviços substituídos).</summary>
    public static ApiClient NewClient(WebApplicationFactory<Program> factory)
    {
        var cookies = new System.Net.CookieContainer();
        var http = factory.CreateDefaultClient(new Uri(ApiFactory.Origin),
            new Microsoft.AspNetCore.Mvc.Testing.Handlers.CookieContainerHandler(cookies));
        return new ApiClient(http, cookies);
    }

    public static async Task<ApiClient> SignInAsync(TestEnvironment env, TenantSeed t, string role, Guid[]? branches = null,
        bool allBranches = false, Guid? clientId = null)
    {
        var (_, _, email) = await env.Data.UserAsync(t, role, branches, allBranches, clientId);
        var api = env.Factory.NewClient();
        var auth = await api.SignInAsync(email);
        Assert.Equal("ready", (string?)auth["stage"]);
        return api;
    }

    public static object Address(string street = "Rua Fictícia Nova") => new
    {
        cep = "01001000", uf = "SP", municipality = "São Paulo", street, number = "200", district = "Centro",
    };

    public static object Branch(string code, Guid calendarId, bool active = true, string name = "Filial Fictícia",
        string timezone = "America/Sao_Paulo", string? reason = null) =>
        new { code, name, timezone, address = Address(), calendarId, active, reason };

    public static object Depot(Guid branchId, string code, bool active = true, string name = "Depósito Fictício", string? reason = null) =>
        new { branchId, code, name, address = Address(), sortingLabel = "Triagem B", active, reason };

    public static async Task<JsonNode> JsonAsync(HttpResponseMessage res) => (await res.Content.ReadFromJsonAsync<JsonNode>())!;

    public static async Task<string> BodyAsync(HttpResponseMessage res) => await res.Content.ReadAsStringAsync();

    public static string ETagOf(HttpResponseMessage res) => res.Headers.ETag!.ToString();
}
