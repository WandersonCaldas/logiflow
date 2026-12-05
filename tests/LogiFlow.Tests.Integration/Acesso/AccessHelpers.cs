using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LogiFlow.Tests.Integration.Acesso;

/// <summary>Usuário autenticado em teste, com códigos de recuperação conhecidos quando o perfil exige MFA.</summary>
public sealed record Signed(ApiClient Api, Guid Account, Guid Membership, string Email, Queue<string> RecoveryCodes, string? TotpSecret);

public static class AccessHelpers
{
    /// <summary>
    /// Conta com vínculo e sessão pronta. Perfis que exigem MFA (TA, AU, FI, PP) recebem TOTP ativo e códigos de
    /// recuperação conhecidos; o login usa um código de recuperação (não depende do relógio).
    /// </summary>
    public static async Task<Signed> SignedAsync(TestEnvironment env, TenantSeed t, string role, Guid[]? branches = null,
        bool allBranches = false, Guid? clientId = null)
    {
        var email = $"{role.ToLowerInvariant()}.{Guid.NewGuid():N}@exemplo.test";
        var mfa = BaseRoleTemplates.RequireMfa.Contains(role);
        string? secret = null;
        var codes = new Queue<string>();
        Guid acc;
        if (mfa)
        {
            var totp = env.Factory.Services.GetRequiredService<TotpService>();
            secret = totp.NewSecret();
            acc = await env.Data.AccountAsync(email, withTotpSecret: true, totpProtected: totp.Protect(secret));
            var (plain, hashes) = TotpService.NewRecoveryCodes();
            foreach (var c in plain) codes.Enqueue(c);
            await env.Data.ExecuteAsync(async db => (await db.Accounts.SingleAsync(a => a.Id == acc)).RecoveryHashes = hashes);
        }
        else
        {
            acc = await env.Data.AccountAsync(email);
        }
        var m = await env.Data.MembershipAsync(acc, t, role, branches, allBranches, clientId);
        var api = env.Factory.NewClient();
        await api.SignInAsync(email, membershipId: m, mfaCode: mfa ? codes.Dequeue() : null);
        return new Signed(api, acc, m, email, codes, secret);
    }

    public static async Task<JsonNode> JsonAsync(this HttpResponseMessage res, HttpStatusCode expected)
    {
        var body = await res.Content.ReadAsStringAsync();
        Assert.True(res.StatusCode == expected, $"{(int)res.StatusCode} (esperado {(int)expected}): {body}");
        return string.IsNullOrEmpty(body) ? new JsonObject() : JsonNode.Parse(body)!;
    }

    public static async Task AssertStatusAsync(this Task<HttpResponseMessage> call, HttpStatusCode expected, string? code = null)
    {
        var res = await call;
        var body = await res.Content.ReadAsStringAsync();
        Assert.True(res.StatusCode == expected, $"{(int)res.StatusCode} (esperado {(int)expected}): {body}");
        if (code is not null) Assert.Equal(code, (string?)JsonNode.Parse(body)!["code"]);
    }

    /// <summary>Aceita convite pelo fluxo público (sem sessão) criando conta nova.</summary>
    public static Task<HttpResponseMessage> AcceptNewAsync(TestEnvironment env, string code, string name = "Pessoa Convidada")
    {
        var anon = env.Factory.NewClient();
        anon.EnsurePreSessionCsrf();
        return anon.PostAsync("/api/v1/auth/convites/aceitar", new { code, name, password = TestData.Password }, idempotent: false);
    }

    public static string TotpNow(TestEnvironment env, string secret, int offsetSteps = 0) =>
        TotpService.Compute(Base32.Decode(secret), env.Clock.GetUtcNow().ToUnixTimeSeconds() / 30 + offsetSteps);

    public static string SecretFromUri(string uri)
    {
        var q = uri[(uri.IndexOf('?') + 1)..].Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => p[1]);
        return q["secret"];
    }

    public static async Task<HttpResponseMessage> PostJson(this ApiClient api, string url, object body) =>
        await api.PostAsync(url, body, idempotent: false);

    public static async Task<string> ETagOf(this ApiClient api, string url)
    {
        var res = await api.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return res.Headers.ETag!.Tag;
    }

    public static Task<JsonNode?> ReadJson(this HttpResponseMessage res) => res.Content.ReadFromJsonAsync<JsonNode>();
}
