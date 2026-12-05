using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LogiFlow.Tests.Integration.Infrastructure;

/// <summary>
/// Cliente de teste que se comporta como o frontend: CSRF de dupla apresentação, Origin, access token em memória,
/// Idempotency-Key em POST mutável e If-Match quando informado.
/// </summary>
public sealed class ApiClient(HttpClient http, CookieContainer cookies) : IDisposable
{
    public CookieContainer Cookies => cookies;
    public string? AccessToken { get; private set; }
    public HttpClient Http => http;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Login completo: login → (contexto único ou indicado) → seleção. Retorna o JSON do AuthResult final.</summary>
    public async Task<JsonNode> SignInAsync(string email, string password = TestData.Password, Guid? membershipId = null,
        Guid? branchId = null, string? mfaCode = null)
    {
        var login = await LoginAsync(email, password, mfaCode);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var auth = (await login.Content.ReadFromJsonAsync<JsonNode>())!;
        Use(auth);
        if ((string?)auth["stage"] != "context-required") return auth;
        if (membershipId is null)
        {
            var ctxs = (await GetJsonAsync("/api/v1/auth/contextos")).AsArray();
            membershipId = Guid.Parse((string)ctxs[0]!["membershipId"]!);
        }
        var sel = await PostAsync("/api/v1/auth/contexto", new { membershipId, branchId }, idempotent: false);
        Assert.Equal(HttpStatusCode.OK, sel.StatusCode);
        var ready = (await sel.Content.ReadFromJsonAsync<JsonNode>())!;
        Use(ready);
        return ready;
    }

    public async Task<HttpResponseMessage> LoginAsync(string email, string password = TestData.Password, string? mfaCode = null)
    {
        EnsurePreSessionCsrf();
        return await SendAsync(HttpMethod.Post, "/api/v1/auth/login", new { email, password, mfaCode }, idempotent: false);
    }

    public async Task<HttpResponseMessage> RefreshAsync()
    {
        var res = await SendAsync(HttpMethod.Post, "/api/v1/auth/refresh", null, idempotent: false);
        if (res.IsSuccessStatusCode) Use((await res.Content.ReadFromJsonAsync<JsonNode>())!);
        return res;
    }

    public void Use(JsonNode auth)
    {
        var token = (string?)auth["accessToken"];
        if (token is not null) AccessToken = token;
    }

    public void ForgetToken() => AccessToken = null;

    public Task<HttpResponseMessage> GetAsync(string url) => SendAsync(HttpMethod.Get, url, null, idempotent: false);

    public async Task<JsonNode> GetJsonAsync(string url)
    {
        var res = await GetAsync(url);
        var body = await res.Content.ReadAsStringAsync();
        Assert.True(res.IsSuccessStatusCode, $"GET {url} → {(int)res.StatusCode}: {body}");
        return JsonNode.Parse(body)!;
    }

    public Task<HttpResponseMessage> PostAsync(string url, object? body, bool idempotent = true, Guid? key = null,
        string? ifMatch = null) =>
        SendAsync(HttpMethod.Post, url, body, idempotent, key, ifMatch);

    public Task<HttpResponseMessage> PutAsync(string url, object body, string? ifMatch = null, bool createOnly = false) =>
        SendAsync(HttpMethod.Put, url, body, idempotent: false, ifMatch: ifMatch, createOnly: createOnly);

    public Task<HttpResponseMessage> PatchAsync(string url, object body, string? ifMatch = null) =>
        SendAsync(HttpMethod.Patch, url, body, idempotent: false, ifMatch: ifMatch);

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body, bool idempotent,
        Guid? key = null, string? ifMatch = null, bool createOnly = false, HttpContent? content = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Add("Origin", ApiFactory.Origin);
        if (CsrfCookie() is { } csrf) req.Headers.Add("X-CSRF-Token", csrf);
        if (AccessToken is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", AccessToken);
        if (idempotent) req.Headers.Add("Idempotency-Key", (key ?? Guid.NewGuid()).ToString());
        if (ifMatch is not null) req.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        if (createOnly) req.Headers.TryAddWithoutValidation("If-None-Match", "*");
        if (content is not null) req.Content = content;
        else if (body is not null) req.Content = JsonContent.Create(body, options: Json);
        return await http.SendAsync(req);
    }

    /// <summary>Par CSRF pré-sessão: o navegador grava o cookie lf_csrf via JS no próprio domínio.</summary>
    private void EnsurePreSessionCsrf()
    {
        var v = Convert.ToHexString(Guid.NewGuid().ToByteArray()).ToLowerInvariant();
        cookies.Add(new Uri(ApiFactory.Origin), new Cookie("lf_csrf", v, "/") { Secure = true });
    }

    /// <summary>Valor atual do cookie lf_csrf (espelhado no cabeçalho X-CSRF-Token).</summary>
    public string? CsrfCookie() =>
        cookies.GetCookies(new Uri(ApiFactory.Origin + "/")).FirstOrDefault(c => c.Name == "lf_csrf" && !c.Expired)?.Value;

    /// <summary>Valor atual do cookie de refresh (visível só ao teste; HttpOnly no navegador).</summary>
    public string? RefreshCookie() =>
        cookies.GetCookies(new Uri(ApiFactory.Origin + "/api/v1/auth/")).FirstOrDefault(c => c.Name == "lf_refresh" && !c.Expired)?.Value;

    /// <summary>Reapresenta um refresh específico (ex.: já rotacionado) fora do cookie jar, como um atacante faria.</summary>
    public static async Task<HttpResponseMessage> RawRefreshAsync(ApiFactory factory, string refresh, string csrf)
    {
        using var raw = factory.CreateDefaultClient(new Uri(ApiFactory.Origin));
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/refresh");
        req.Headers.Add("Origin", ApiFactory.Origin);
        req.Headers.Add("X-CSRF-Token", csrf);
        req.Headers.Add("Cookie", $"lf_refresh={refresh}; lf_csrf={csrf}");
        return await raw.SendAsync(req);
    }

    public void Dispose() => http.Dispose();
}
