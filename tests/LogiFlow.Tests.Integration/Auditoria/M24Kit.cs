using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Tests.Integration.Acesso;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Tests.Integration.Auditoria;

/// <summary>Apoio dos testes do M24 (dados 100% fictícios).</summary>
public static class M24Kit
{
    public const string Cases = "/api/v1/admin/privacidade/solicitacoes";

    /// <summary>Requisição como o frontend, com X-Correlation-Id explícito.</summary>
    public static Task<HttpResponseMessage> SendCorrelatedAsync(this ApiClient api, HttpMethod method, string url, object? body,
        string correlationId, string? ifMatch = null, bool createOnly = false)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Add("Origin", ApiFactory.Origin);
        req.Headers.Add("X-Correlation-Id", correlationId);
        if (api.CsrfCookie() is { } csrf) req.Headers.Add("X-CSRF-Token", csrf);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", api.AccessToken);
        if (method == HttpMethod.Post) req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        if (ifMatch is not null) req.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        if (createOnly) req.Headers.TryAddWithoutValidation("If-None-Match", "*");
        if (body is not null) req.Content = JsonContent.Create(body, options: ApiClient.Json);
        return api.Http.SendAsync(req);
    }

    public static object NewCase(string type, string subjectRef, Guid? clientId = null, string channel = "e-mail do encarregado",
        string? dueDate = null) => new
    {
        type, clientId, subjectRef, channel, dueDate = dueDate ?? DateTime.UtcNow.AddDays(15).ToString("yyyy-MM-dd"),
        reason = "Solicitação fictícia recebida pelo canal do controlador",
    };

    public static async Task<JsonNode> CreateCaseAsync(this ApiClient api, object body)
    {
        var res = await api.PostAsync(Cases, body);
        return await res.JsonAsync(HttpStatusCode.Created);
    }

    /// <summary>Ação no caso com If-Match da versão informada (ou lida no detalhe).</summary>
    public static async Task<HttpResponseMessage> ActAsync(this ApiClient api, string id, string action, long? version = null,
        string? evidenceRef = null, string? resolution = null, string reason = "Tratativa fictícia", Guid? key = null)
    {
        version ??= (long)(await api.GetJsonAsync($"{Cases}/{id}"))["version"]!;
        return await api.PostAsync($"{Cases}/{id}/acoes", new { action, reason, evidenceRef, resolution }, key: key,
            ifMatch: $"\"v{version}\"");
    }

    public static async Task<JsonNode> ActOkAsync(this ApiClient api, string id, string action, string? evidenceRef = null,
        string? resolution = null) =>
        await (await api.ActAsync(id, action, evidenceRef: evidenceRef, resolution: resolution)).JsonAsync(HttpStatusCode.OK);

    public static async Task<T> DbAsync<T>(this TestEnvironment env, Func<AppDbContext, Task<T>> q)
    {
        await using var db = env.MigratorDb();
        return await q(db);
    }

    public static async Task<string> DownloadTextAsync(this ApiClient api, string url)
    {
        var res = await api.GetAsync(url);
        var body = await res.Content.ReadAsStringAsync();
        Assert.True(res.StatusCode == HttpStatusCode.OK, $"GET {url} → {(int)res.StatusCode}: {body}");
        Assert.True(res.Headers.CacheControl?.NoStore == true);
        return body;
    }

    public static Task<List<AuditEntry>> AuditOfAsync(this TestEnvironment env, Guid tenant, string actionPrefix) =>
        env.DbAsync(db => db.Audit.AsNoTracking().Where(a => a.TenantId == tenant && a.Action.StartsWith(actionPrefix))
            .OrderBy(a => a.OccurredAt).ThenBy(a => a.Id).ToListAsync());
}
