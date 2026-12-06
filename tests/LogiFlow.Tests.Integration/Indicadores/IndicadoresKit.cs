using System.Net;
using System.Text.Json.Nodes;
using LogiFlow.Tests.Integration.Infrastructure;
using LogiFlow.Tests.Integration.Operacao;
using Microsoft.EntityFrameworkCore;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;

namespace LogiFlow.Tests.Integration.Indicadores;

/// <summary>Preparação dos testes do PK-11 (dados 100% fictícios).</summary>
public static class IndicadoresKit
{
    public const string Sla = "/api/v1/admin/sla";
    public const string Reports = "/api/v1/admin/relatorios";
    public const string ClientReports = "/api/v1/cliente/relatorios";
    private static readonly TimeZoneInfo Sp = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    /// <summary>Data local (São Paulo) de hoje no relógio do teste.</summary>
    public static DateOnly Today(TestEnvironment env) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(env.Clock.GetUtcNow(), Sp).DateTime);

    /// <summary>Período que cobre os dados criados agora (janelas de coleta começam em até algumas horas).</summary>
    public static string Range(TestEnvironment env) => $"from={Today(env).AddDays(-2):yyyy-MM-dd}&to={Today(env).AddDays(6):yyyy-MM-dd}";

    public static object RangeBody(TestEnvironment env) => new { from = Today(env).AddDays(-2), to = Today(env).AddDays(6) };

    /// <summary>
    /// Motivo SLA "CLIENTE" no M25 e política do tenant em modo corrido (cálculo independente do dia da semana real) com
    /// alerta de 60 min e pausa permitida por "CLIENTE".
    /// </summary>
    public static async Task PausablePolicyAsync(TestEnvironment env, OpsScenario s)
    {
        await CreateAsync(s.Os.Api, $"/api/v1/admin/motivos/{Guid.NewGuid()}",
            Entregas.EntregasTestKit.Reason("CLIENTE", "sla", 1, false, "Aguardando cliente", "Aguardando seu retorno"));
        await env.Data.ExecuteAsync(async db =>
        {
            foreach (var p in await db.SlaPolicies.Where(x => x.TenantId == s.T.TenantId).ToListAsync())
            {
                p.Mode = "elapsed";
                p.Minutes = 480;
                p.AlertMinutes = 60;
                p.PauseCodes = ["CLIENTE"];
            }
        });
    }

    public static async Task<JsonNode> ClockOfAsync(ApiClient api, Guid shipmentOrPickup)
    {
        var page = await api.GetJsonAsync($"{Sla}?pageSize=100");
        return page["items"]!.AsArray().Single(i => (string?)i!["shipmentId"] == shipmentOrPickup.ToString() || (string?)i!["pickupId"] == shipmentOrPickup.ToString())!;
    }

    public static async Task<Guid> PickupAsync(ApiClient api, TestEnvironment env, OpsScenario s, string reference, Guid? clientId = null, Guid? branchId = null)
    {
        var body = OperacaoTestKit.PickupBody(env, s.Service, reference, clientId: clientId ?? s.T.Client1, branchId: branchId ?? s.T.BranchA);
        var created = await (await api.PostAsync("/api/v1/admin/coletas", body)).JsonAsync(HttpStatusCode.Created);
        return OperacaoTestKit.Id(created);
    }

    public static JsonNode MetricOf(JsonNode dashboard, string key) =>
        dashboard["metrics"]!.AsArray().Single(m => (string?)m!["key"] == key)!;

    public static async Task<byte[]> DownloadBytesAsync(ApiClient api, string url)
    {
        var res = await api.GetAsync(url);
        Assert.True(res.StatusCode == HttpStatusCode.OK, $"GET {url} → {(int)res.StatusCode}: {await res.Content.ReadAsStringAsync()}");
        return await res.Content.ReadAsByteArrayAsync();
    }
}
