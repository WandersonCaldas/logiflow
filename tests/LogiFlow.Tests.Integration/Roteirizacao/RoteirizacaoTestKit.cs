using System.Net;
using System.Text.Json.Nodes;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Tests.Integration.Infrastructure;
using LogiFlow.Tests.Integration.Operacao;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;

namespace LogiFlow.Tests.Integration.Roteirizacao;

/// <summary>Cenário do PK-08: frota disponível e encomendas aceitas na filial A (dados 100% fictícios).</summary>
public sealed record RouteScenario(OpsScenario S, Guid Courier, Guid Vehicle, IReadOnlyList<Guid> Shipments, DateTimeOffset Start)
{
    public TenantSeed T => S.T;
    public ApiClient Os => S.Os.Api;
}

public static class RoteirizacaoTestKit
{
    public static async Task<RouteScenario> RouteScenarioAsync(TestEnvironment env, int shipments = 2)
    {
        var s = await ScenarioAsync(env);
        var (courier, vehicle) = await FleetAsync(env, s.Os.Api, s.T.BranchA);
        var ids = new List<Guid>();
        for (var i = 0; i < shipments; i++) ids.Add(Id(await AcceptedShipmentAsync(s, $"ROT-{i + 1}")));
        return new RouteScenario(s, courier, vehicle, ids, env.Clock.GetUtcNow().AddDays(1));
    }

    public static object Win(DateTimeOffset start, double hours) => new { startAt = start, endAt = start.AddHours(hours) };

    public static object Delivery(Guid id, Guid shipment, DateTimeOffset start, int travel = 20, double hours = 8, Guid[]? volumes = null,
        object? coordinates = null) =>
        new { id, kind = "delivery", targetId = shipment, volumeIds = volumes ?? [], window = Win(start, hours), coordinates, travelMinutes = (int?)travel, serviceMinutes = 5 };

    public static object Pickup(Guid id, Guid pickup, DateTimeOffset start, int travel = 15, double hours = 8) =>
        new { id, kind = "pickup", targetId = pickup, volumeIds = Array.Empty<Guid>(), window = Win(start, hours), coordinates = (object?)null, travelMinutes = (int?)travel, serviceMinutes = 10 };

    public static object RouteBody(RouteScenario r, IEnumerable<object> stops, Guid? courier = null, Guid? vehicle = null, DateTimeOffset? start = null,
        double hours = 8, int? returnMinutes = 15, Guid? branchId = null, Guid? depot = null) => new
    {
        branchId = branchId ?? r.T.BranchA, startDepotId = depot ?? r.T.DepotA, endDepotId = depot ?? r.T.DepotA, courierId = courier ?? r.Courier,
        vehicleId = vehicle ?? r.Vehicle, window = Win(start ?? r.Start, hours), breaks = Array.Empty<object>(), returnTravelMinutes = returnMinutes,
        stops = stops.ToArray(),
    };

    public static async Task<JsonNode> CreateRouteAsync(ApiClient api, Guid id, object body) =>
        await (await api.PutAsync($"/api/v1/admin/rotas/{id}", body, createOnly: true)).JsonAsync(HttpStatusCode.Created);

    public static async Task<JsonNode> PostVersionedAsync(ApiClient api, string url, object body, JsonNode current, HttpStatusCode expected = HttpStatusCode.OK) =>
        await (await api.PostAsync(url, body, ifMatch: Tag(current))).JsonAsync(expected);

    /// <summary>Rota de duas entregas publicada e romaneio criado (rascunho).</summary>
    public static async Task<(Guid Route, JsonNode Manifest)> PublishedWithManifestAsync(RouteScenario r)
    {
        var routeId = Guid.NewGuid();
        var created = await CreateRouteAsync(r.Os, routeId, RouteBody(r, r.Shipments.Select((sh, i) => Delivery(Guid.NewGuid(), sh, r.Start, 20 + i))));
        await PostVersionedAsync(r.Os, $"/api/v1/admin/rotas/{routeId}/publicar", new { }, created);
        var manifest = await (await r.Os.PostAsync("/api/v1/admin/romaneios", new { routeId })).JsonAsync(HttpStatusCode.Created);
        return (routeId, manifest);
    }

    /// <summary>Executa trabalho como rotina de sistema do tenant (como o PK-07/PK-09 farão pelos contratos).</summary>
    public static async Task<T> AsSystemAsync<T>(TestEnvironment env, TenantSeed t, Func<IServiceProvider, AppDbContext, Task<T>> work)
    {
        await using var scope = env.Factory.Services.CreateAsyncScope();
        var rc = scope.ServiceProvider.GetRequiredService<LogiFlow.Api.Infrastructure.Security.RequestContext>();
        rc.TenantId = t.TenantId;
        rc.Portal = "system";
        rc.AllBranches = true;
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.InScopeAsync(ScopeValues.System(t.TenantId), () => work(scope.ServiceProvider, db));
    }
}
