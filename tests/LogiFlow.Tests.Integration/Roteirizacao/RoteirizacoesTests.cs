using System.Net;
using System.Text.Json.Nodes;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;
using static LogiFlow.Tests.Integration.Roteirizacao.RoteirizacaoTestKit;

namespace LogiFlow.Tests.Integration.Roteirizacao;

/// <summary>M14 · roteirização assistida em job, proposta e aplicação como rascunho (EP-14-07..09, TE-14-02).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class RoteirizacoesTests(TestEnvironment env)
{
    private static object Candidate(Guid id, Guid shipment, DateTimeOffset start, decimal lat, decimal lng) => new
    {
        id, kind = "delivery", targetId = shipment, volumeIds = Array.Empty<Guid>(), window = Win(start, 8), coordinates = new { lat, lng },
        travelMinutes = (int?)null, serviceMinutes = 5,
    };

    private async Task<(RouteScenario R, object Input)> PrepareAsync()
    {
        var r = await RouteScenarioAsync(env, 3);
        await using (var db = env.MigratorDb())
        {
            var depot = await db.Depots.SingleAsync(d => d.Id == r.T.DepotA);
            depot.Address.Lat = -23.550520m;
            depot.Address.Lng = -46.633308m;
            await db.SaveChangesAsync();
        }
        var date = DateOnly.FromDateTime(r.Start.ToOffset(TimeSpan.FromHours(-3)).DateTime);
        var input = new
        {
            branchId = r.T.BranchA, date,
            candidateStops = new object[]
            {
                Candidate(Guid.NewGuid(), r.Shipments[0], r.Start, -23.561000m, -46.655000m),
                Candidate(Guid.NewGuid(), r.Shipments[1], r.Start, -23.540000m, -46.620000m),
                new
                {
                    id = Guid.NewGuid(), kind = "delivery", targetId = r.Shipments[2], volumeIds = Array.Empty<Guid>(), window = Win(r.Start, 8),
                    coordinates = (object?)null, travelMinutes = (int?)null, serviceMinutes = 5,
                },
            },
            resources = new object[]
            {
                new { courierId = r.Courier, vehicleId = r.Vehicle, startDepotId = r.T.DepotA, endDepotId = r.T.DepotA, window = Win(r.Start, 8), breaks = Array.Empty<object>(), returnTravelMinutes = (int?)null },
            },
        };
        return (r, input);
    }

    private async Task<JsonNode> OptimizeAsync(ApiClient api, object input)
    {
        var res = await api.PostAsync("/api/v1/admin/roteirizacoes", input);
        var job = await res.JsonAsync(HttpStatusCode.Accepted);
        Assert.Equal($"/api/v1/admin/roteirizacoes/{(string?)job["id"]}", res.Headers.Location?.ToString());
        await RunJobsAsync(env);
        return await api.GetJsonAsync($"/api/v1/admin/roteirizacoes/{(string?)job["id"]}");
    }

    /// <summary>
    /// TE-14-02 (integração): proposta determinística com recusa por coordenada ausente; aplicação com dados alterados
    /// falha com conflito; nova proposta é aplicada como rascunho editável sem reservar recursos.
    /// </summary>
    [Fact]
    public async Task TE_14_02_proposal_is_deterministic_and_stale_apply_conflicts()
    {
        var (r, input) = await PrepareAsync();
        var pl = await SignedAsync(env, r.T, "PL", [r.T.BranchA]);
        var first = await OptimizeAsync(pl.Api, input);
        Assert.Equal("completed", (string?)first["state"]);
        Assert.StartsWith("m25-r", (string?)first["policyVersion"]);
        var route = first["routes"]!.AsArray().Single()!;
        Assert.Equal(2, route["stops"]!.AsArray().Count);
        Assert.True((bool)route["validation"]!["valid"]!);
        Assert.Equal("SEM_COORDENADA", (string?)first["unassigned"]!.AsArray().Single()!["code"]);

        // Mesma entrada → mesma ordem e recusas.
        var second = await OptimizeAsync(pl.Api, input);
        static string Order(JsonNode o) => string.Join(",", o["routes"]![0]!["stops"]!.AsArray().Select(s => (string?)s!["targetId"])) + "|" +
                                           string.Join(",", o["unassigned"]!.AsArray().Select(u => (string?)u!["code"]));
        Assert.Equal(Order(first), Order(second));

        // Proposta não reserva recursos.
        await using (var db = env.MigratorDb())
            Assert.Equal(0, await db.RouteReservations.CountAsync(x => x.ResourceId == r.Courier && x.Active));

        // Veículo alterado depois da proposta → aplicar falha com conflito.
        var vehicle = await r.Os.GetJsonAsync($"/api/v1/admin/veiculos/{r.Vehicle}");
        await (await r.Os.PutAsync($"/api/v1/admin/veiculos/{r.Vehicle}", new
        {
            branchId = r.T.BranchA, code = "V1", kind = "van", plate = "ABC1D21", kg = "700", cubicM = "6.5", packages = 120, active = true, reason = (string?)null,
        }, ifMatch: Tag(vehicle))).JsonAsync(HttpStatusCode.OK);
        var routeIds = new[] { Guid.Parse((string)route["id"]!) };
        await pl.Api.PostAsync($"/api/v1/admin/roteirizacoes/{Id(first)}/aplicar", new { proposalRouteIds = routeIds }, ifMatch: Tag(first))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");

        // Nova proposta aplicada como rascunho; repetição com a mesma chave devolve os mesmos rascunhos.
        var fresh = await OptimizeAsync(pl.Api, input);
        var freshIds = new[] { Guid.Parse((string)fresh["routes"]![0]!["id"]!) };
        var key = Guid.NewGuid();
        var applied = await (await pl.Api.PostAsync($"/api/v1/admin/roteirizacoes/{Id(fresh)}/aplicar", new { proposalRouteIds = freshIds }, key: key, ifMatch: Tag(fresh)))
            .JsonAsync(HttpStatusCode.Created);
        var draft = applied.AsArray().Single()!;
        Assert.Equal("draft", (string?)draft["status"]);
        Assert.Equal(2, (int)draft["stopsCount"]!);
        var replay = await (await pl.Api.PostAsync($"/api/v1/admin/roteirizacoes/{Id(fresh)}/aplicar", new { proposalRouteIds = freshIds }, key: key, ifMatch: Tag(fresh)))
            .JsonAsync(HttpStatusCode.Created);
        Assert.Equal((string?)draft["id"], (string?)replay.AsArray().Single()!["id"]);
        var after = await pl.Api.GetJsonAsync($"/api/v1/admin/roteirizacoes/{Id(fresh)}");
        Assert.True((bool)after["routes"]![0]!["applied"]!);
        // Proposta já aplicada não é aplicada de novo.
        await pl.Api.PostAsync($"/api/v1/admin/roteirizacoes/{Id(fresh)}/aplicar", new { proposalRouteIds = freshIds }, ifMatch: Tag(after))
            .AssertStatusAsync(HttpStatusCode.Conflict);

        var detail = await pl.Api.GetJsonAsync($"/api/v1/admin/rotas/{(string?)draft["id"]}");
        Assert.Equal("pk08-insercao-v1", (string?)detail["engineVersion"]);
        Assert.True((bool)detail["stops"]![0]!["travelEstimated"]!);
    }

    [Fact]
    public async Task Optimization_input_validation_and_capabilities()
    {
        var (r, input) = await PrepareAsync();
        var op = await SignedAsync(env, r.T, "OP", [r.T.BranchA]);
        await op.Api.PostAsync("/api/v1/admin/roteirizacoes", input).AssertStatusAsync(HttpStatusCode.Forbidden);
        var plB = await SignedAsync(env, r.T, "PL", [r.T.BranchB]);
        await plB.Api.PostAsync("/api/v1/admin/roteirizacoes", input).AssertStatusAsync(HttpStatusCode.BadRequest);
        await r.Os.PostAsync("/api/v1/admin/roteirizacoes", new
        {
            branchId = r.T.BranchA, date = "2026-12-10", candidateStops = Array.Empty<object>(), resources = Array.Empty<object>(),
        }).AssertStatusAsync(HttpStatusCode.BadRequest);

        var done = await OptimizeAsync(r.Os, input);
        await plB.Api.GetAsync($"/api/v1/admin/roteirizacoes/{Id(done)}").AssertStatusAsync(HttpStatusCode.NotFound);
        var au = await SignedAsync(env, r.T, "AU", allBranches: true);
        await au.Api.GetJsonAsync($"/api/v1/admin/roteirizacoes/{Id(done)}");
        await au.Api.PostAsync($"/api/v1/admin/roteirizacoes/{Id(done)}/aplicar", new { proposalRouteIds = new[] { Guid.NewGuid() } }, ifMatch: Tag(done))
            .AssertStatusAsync(HttpStatusCode.Forbidden);
    }
}
