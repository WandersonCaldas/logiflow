using System.Net;
using LogiFlow.Api.Modules.Entregas;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Api.Modules.Roteirizacao;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;
using static LogiFlow.Tests.Integration.Entregas.EntregasTestKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;
using static LogiFlow.Tests.Integration.Roteirizacao.RoteirizacaoTestKit;

namespace LogiFlow.Tests.Integration.Entregas;

/// <summary>Integração PK-08 × PK-09: desfecho das paradas pelos resultados de entrega e encerramento do romaneio.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class ExecucaoRomaneioTests(TestEnvironment env)
{
    [Fact]
    public async Task Manifest_finish_requires_recorded_delivery_outcomes()
    {
        var r = await RouteScenarioAsync(env);
        await ReasonsAsync(r.Os);
        var (routeId, manifest) = await PublishedWithManifestAsync(r);
        var id = Id(manifest);
        var closed = await PostVersionedAsync(r.Os, $"/api/v1/admin/romaneios/{id}/fechar", new { }, manifest);
        var volumes = closed["volumes"]!.AsArray().Select(v => Guid.Parse((string)v!["id"]!)).ToList();
        var byShipment = closed["volumes"]!.AsArray().GroupBy(v => Guid.Parse((string)v!["shipmentId"]!))
            .ToDictionary(g => g.Key, g => g.Select(v => Guid.Parse((string)v!["id"]!)).ToList());
        var start = env.Clock.GetUtcNow().AddMinutes(-60);
        await AsSystemAsync(env, r.T, async (sp, _) =>
        {
            await sp.GetRequiredService<IManifestRelease>().ActivateAsync(id, 1, start, null, default);
            await sp.GetRequiredService<ICustodyLedger>().MoveAsync(new CustodyMove(volumes, new HolderRef(HolderKinds.Courier, r.Courier, r.T.BranchA),
                "dispatch-load", start, "manifest", id), default);
            return true;
        });

        var first = await DeliveryAsync(r.Os, r.Shipments[0]);
        Assert.Equal(id.ToString(), (string?)first["manifestId"]);
        Assert.Equal(r.Courier.ToString(), (string?)first["courierId"]);
        Assert.Equal(id.ToString(), (string?)first["activeStop"]!["manifestId"]);
        Assert.False(string.IsNullOrEmpty((string?)first["activeStop"]!["manifestNumber"]));
        var stop1 = Guid.Parse((string)first["stopId"]!);
        var at = env.Clock.GetUtcNow().AddMinutes(-30);

        // Entrega na parada em execução (não é direta) — operador basta; entregador diferente do romaneio → 422.
        var op = await SignedAsync(env, r.T, "OP", [r.T.BranchA]);
        var file = await FileAsync(env, r.T, op.Membership);
        var draft = await (await op.Api.PostAsync("/api/v1/admin/comprovantes", ProofBody(r.Shipments[0], file, at))).JsonAsync(HttpStatusCode.Created);
        var proof = await PostVersionedAsync(op.Api, $"/api/v1/admin/comprovantes/{Id(draft)}/validar", new { }, draft);
        var (other, _) = await FleetAsync(env, r.Os, r.T.BranchA, "9");
        await op.Api.PostAsync($"/api/v1/admin/entregas/{r.Shipments[0]}/concluir",
            new { volumeIds = byShipment[r.Shipments[0]], courierId = other, stopId = stop1, occurredAt = at, proofId = Id(proof) }, ifMatch: Tag(first))
            .AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        // Só um volume entregue: parada ainda sem desfecho.
        var one = await PostVersionedAsync(op.Api, $"/api/v1/admin/entregas/{r.Shipments[0]}/concluir",
            new { volumeIds = new[] { byShipment[r.Shipments[0]][0] }, courierId = r.Courier, occurredAt = at, proofId = Id(proof) }, first);
        await using (var db = env.MigratorDb())
        {
            Assert.Equal(StopStates.Planned, await db.Stops.Where(s => s.Id == stop1).Select(s => s.Status).SingleAsync());
            var attempt = await db.DeliveryAttempts.SingleAsync(a => a.ShipmentId == r.Shipments[0]);
            Assert.Equal(stop1, attempt.StopId);
            Assert.Equal(id, attempt.ManifestId);
            Assert.False(attempt.Direct);
        }
        var proof2 = await ValidProofForAsync(op.Api, r.T, op.Membership, r.Shipments[0], at);
        await PostVersionedAsync(op.Api, $"/api/v1/admin/entregas/{r.Shipments[0]}/concluir",
            new { volumeIds = new[] { byShipment[r.Shipments[0]][1] }, courierId = r.Courier, occurredAt = at.AddMinutes(1), proofId = Id(proof2) }, one);

        // Segunda encomenda volta ao depósito sem resultado registrado: encerramento recusado (parada sem desfecho).
        var later = env.Clock.GetUtcNow().AddMinutes(-10);
        await AsSystemAsync(env, r.T, async (sp, _) =>
        {
            await sp.GetRequiredService<ICustodyLedger>().MoveAsync(new CustodyMove(byShipment[r.Shipments[1]],
                new HolderRef(HolderKinds.Depot, r.T.DepotA, r.T.BranchA), "return-receive", later, "manifest", id), default);
            return true;
        });
        var executing = await r.Os.GetJsonAsync($"/api/v1/admin/romaneios/{id}");
        var problem = await (await r.Os.PostAsync($"/api/v1/admin/romaneios/{id}/encerrar", new { occurredAt = later }, ifMatch: Tag(executing)))
            .JsonAsync(HttpStatusCode.Conflict);
        Assert.Contains("sem desfecho registrado", (string?)problem["detail"]);

        // Insucesso registrado com os volumes já no depósito, vindos do entregador do romaneio: parada falha.
        var second = await DeliveryAsync(r.Os, r.Shipments[1]);
        await PostVersionedAsync(op.Api, $"/api/v1/admin/entregas/{r.Shipments[1]}/tentativas",
            new { volumeIds = byShipment[r.Shipments[1]], courierId = r.Courier, occurredAt = at, reasonCode = "AUSENTE" }, second, HttpStatusCode.Created);
        // Mesma execução na mesma parada não se repete para o volume.
        await op.Api.PostAsync($"/api/v1/admin/entregas/{r.Shipments[1]}/tentativas",
                new { volumeIds = byShipment[r.Shipments[1]], courierId = r.Courier, occurredAt = at, reasonCode = "AUSENTE" },
                ifMatch: Tag(await DeliveryAsync(r.Os, r.Shipments[1])))
            .AssertStatusAsync(HttpStatusCode.Conflict);

        executing = await r.Os.GetJsonAsync($"/api/v1/admin/romaneios/{id}");
        var finished = await PostVersionedAsync(r.Os, $"/api/v1/admin/romaneios/{id}/encerrar", new { occurredAt = later }, executing);
        Assert.Equal("finished", (string?)finished["status"]);
        Assert.Equal(1, (int)finished["outcome"]!["stopsExecuted"]!);
        Assert.Equal(1, (int)finished["outcome"]!["stopsFailed"]!);
        Assert.Equal(2, (int)finished["outcome"]!["delivered"]!);
        Assert.Equal("completed", (string?)(await r.Os.GetJsonAsync($"/api/v1/admin/rotas/{routeId}"))["status"]);

        // Projeções congeladas do PK-11.
        var (attempts, outcomes) = await AsSystemAsync(env, r.T, async (sp, _) =>
        {
            var reader = sp.GetRequiredService<IExecutionReader>();
            return (await reader.AttemptsAsync(start, env.Clock.GetUtcNow().AddMinutes(1), r.T.BranchA, default),
                await reader.OutcomesAsync(r.Shipments, default));
        });
        Assert.Equal(3, attempts.Count);
        Assert.All(attempts, a => Assert.Equal(id, a.ManifestId));
        var delivered = outcomes.Single(o => o.ShipmentId == r.Shipments[0]);
        Assert.Equal("delivered", delivered.Outcome);
        Assert.True(delivered.OnTimeEligible);
        Assert.Equal(2, delivered.Attempts);
        var pending = outcomes.Single(o => o.ShipmentId == r.Shipments[1]);
        Assert.Null(pending.Outcome);
        Assert.Equal(1, pending.FailedAttempts);
        Assert.Equal(2, pending.Pending);
    }

    private async Task<System.Text.Json.Nodes.JsonNode> ValidProofForAsync(ApiClient api, TenantSeed t, Guid uploader, Guid shipment, DateTimeOffset at)
    {
        var file = await FileAsync(env, t, uploader);
        var draft = await (await api.PostAsync("/api/v1/admin/comprovantes", ProofBody(shipment, file, at))).JsonAsync(HttpStatusCode.Created);
        return await PostVersionedAsync(api, $"/api/v1/admin/comprovantes/{Id(draft)}/validar", new { }, draft);
    }
}
