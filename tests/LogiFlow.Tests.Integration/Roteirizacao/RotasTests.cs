using System.Net;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;
using static LogiFlow.Tests.Integration.Roteirizacao.RoteirizacaoTestKit;

namespace LogiFlow.Tests.Integration.Roteirizacao;

/// <summary>M14 · rotas manuais, publicação com reserva exclusiva e despublicação (EP-14-01..06, EP-14-10, TE-14-01).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class RotasTests(TestEnvironment env)
{
    /// <summary>
    /// TE-14-01: rota criada sem coordenadas com minutos manuais por trecho, paradas reordenadas, publicação viável e
    /// conflito ao reutilizar o recurso na mesma janela.
    /// </summary>
    [Fact]
    public async Task TE_14_01_manual_route_reorder_publish_and_resource_conflict()
    {
        var r = await RouteScenarioAsync(env, 3);
        var pl = await SignedAsync(env, r.T, "PL", [r.T.BranchA]);
        var routeId = Guid.NewGuid();
        var s1 = Guid.NewGuid();
        var s2 = Guid.NewGuid();

        var created = await CreateRouteAsync(pl.Api, routeId, RouteBody(r, [Delivery(s1, r.Shipments[0], r.Start, 25), Delivery(s2, r.Shipments[1], r.Start, 10)]));
        Assert.Equal("draft", (string?)created["status"]);
        Assert.Equal(2, (int)created["stopsCount"]!);
        Assert.Equal(4, (int)created["volumeCount"]!);
        Assert.Equal([s1.ToString(), s2.ToString()], created["stops"]!.AsArray().Select(s => (string?)s!["id"]));
        Assert.False((bool)created["stops"]![0]!["travelEstimated"]!);
        Assert.Equal(25 + 5 + 10 + 5 + 15, (int)created["totalMinutes"]!);
        Assert.True((DateTimeOffset.Parse((string)created["stops"]![0]!["eta"]!) - r.Start.AddMinutes(25)).Duration() < TimeSpan.FromSeconds(1));

        // Reordenação (mesma semântica do mover com teclado): a ordem do array define o ordinal.
        var reordered = await (await pl.Api.PutAsync($"/api/v1/admin/rotas/{routeId}",
            RouteBody(r, [Delivery(s2, r.Shipments[1], r.Start, 10), Delivery(s1, r.Shipments[0], r.Start, 25)]), ifMatch: Tag(created))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal([s2.ToString(), s1.ToString()], reordered["stops"]!.AsArray().Select(s => (string?)s!["id"]));
        Assert.Equal([1, 2], reordered["stops"]!.AsArray().Select(s => (int)s!["ordinal"]!));
        // Sem If-Match → 428; versão antiga → 412.
        await pl.Api.PutAsync($"/api/v1/admin/rotas/{routeId}", RouteBody(r, [Delivery(s1, r.Shipments[0], r.Start)])).AssertStatusAsync((HttpStatusCode)428);
        await pl.Api.PutAsync($"/api/v1/admin/rotas/{routeId}", RouteBody(r, [Delivery(s1, r.Shipments[0], r.Start)]), ifMatch: Tag(created))
            .AssertStatusAsync(HttpStatusCode.PreconditionFailed);

        var validation = await (await pl.Api.PostAsync($"/api/v1/admin/rotas/{routeId}/validar", null, idempotent: false)).JsonAsync(HttpStatusCode.OK);
        Assert.True((bool)validation["valid"]!, validation.ToJsonString());
        Assert.Equal("6", (string?)validation["peakKg"]);

        // Publicar: reserva entregador, veículo e volumes.
        await pl.Api.PostAsync($"/api/v1/admin/rotas/{routeId}/publicar", new { }).AssertStatusAsync((HttpStatusCode)428);
        var published = await PostVersionedAsync(pl.Api, $"/api/v1/admin/rotas/{routeId}/publicar", new { }, reordered);
        Assert.Equal("published", (string?)published["status"]);
        Assert.NotNull(published["publishedAt"]);
        await using (var db = env.MigratorDb())
        {
            var res = await db.RouteReservations.AsNoTracking().Where(x => x.RouteId == routeId && x.Active).ToListAsync();
            Assert.Equal(["courier", "vehicle", "volume", "volume", "volume", "volume"], res.Select(x => x.ResourceKind).Order());
            Assert.Equal(1, await db.Audit.CountAsync(a => a.ResourceId == routeId && a.Action == "roteirizacao.publish"));
            Assert.Equal(1, await db.Audit.CountAsync(a => a.ResourceId == routeId && a.Action == "roteirizacao.create"));
        }
        // Rota publicada não é editada.
        await pl.Api.PutAsync($"/api/v1/admin/rotas/{routeId}", RouteBody(r, [Delivery(s1, r.Shipments[0], r.Start)]), ifMatch: Tag(published))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");

        // Mesmo entregador, outro veículo, janela sobreposta → 409 na publicação.
        var (_, vehicle2) = await FleetAsync(env, r.Os, r.T.BranchA, "2");
        var other = Guid.NewGuid();
        var draft = await CreateRouteAsync(pl.Api, other, RouteBody(r, [Delivery(Guid.NewGuid(), r.Shipments[2], r.Start)], vehicle: vehicle2, start: r.Start.AddHours(4)));
        var check = await (await pl.Api.PostAsync($"/api/v1/admin/rotas/{other}/validar", null, idempotent: false)).JsonAsync(HttpStatusCode.OK);
        Assert.False((bool)check["valid"]!);
        Assert.Contains(check["errors"]!.AsArray(), e => (string?)e!["field"] == "/courierId" && (string?)e["code"] == "reservado");
        var conflict = await (await pl.Api.PostAsync($"/api/v1/admin/rotas/{other}/publicar", new { }, ifMatch: Tag(draft))).JsonAsync(HttpStatusCode.Conflict);
        Assert.Equal("RECURSO_RESERVADO", (string?)conflict["code"]);
        // Volume já reservado também conflita: rota com a mesma encomenda em outro horário.
        var dup = Guid.NewGuid();
        var dupDraft = await CreateRouteAsync(pl.Api, dup, RouteBody(r, [Delivery(Guid.NewGuid(), r.Shipments[0], r.Start.AddHours(9))], vehicle: vehicle2,
            start: r.Start.AddHours(9)));
        Assert.Equal("RECURSO_RESERVADO", (string?)(await (await pl.Api.PostAsync($"/api/v1/admin/rotas/{dup}/publicar", new { }, ifMatch: Tag(dupDraft)))
            .JsonAsync(HttpStatusCode.Conflict))["code"]);

        // Despublicar (motivo obrigatório) libera as reservas; a segunda rota passa a publicar.
        await pl.Api.PostAsync($"/api/v1/admin/rotas/{routeId}/despublicar", new { reason = "" }, ifMatch: Tag(published)).AssertStatusAsync(HttpStatusCode.BadRequest);
        var unpublished = await PostVersionedAsync(pl.Api, $"/api/v1/admin/rotas/{routeId}/despublicar", new { reason = "Troca de entregador" }, published);
        Assert.Equal("draft", (string?)unpublished["status"]);
        Assert.Equal("Troca de entregador", (string?)unpublished["statusReason"]);
        var ok = await PostVersionedAsync(pl.Api, $"/api/v1/admin/rotas/{other}/publicar", new { }, draft);
        Assert.Equal("published", (string?)ok["status"]);

        // Arquivar rascunho; a lista filtra por status e data.
        var archived = await PostVersionedAsync(pl.Api, $"/api/v1/admin/rotas/{routeId}/arquivar", new { reason = "Plano descartado" }, unpublished);
        Assert.Equal("canceled", (string?)archived["status"]);
        var list = await pl.Api.GetJsonAsync($"/api/v1/admin/rotas?status=published&date={(string?)ok["date"]}");
        Assert.Equal(other.ToString(), (string?)list["items"]!.AsArray().Single()!["id"]);
        await pl.Api.GetAsync("/api/v1/admin/rotas?foo=1").AssertStatusAsync(HttpStatusCode.BadRequest);
    }

    /// <summary>Validações de entrada e regras de viabilidade (422) com ponteiros de campo.</summary>
    [Fact]
    public async Task Invalid_plans_are_rejected_with_field_pointers()
    {
        var r = await RouteScenarioAsync(env, 1);
        var api = r.Os;
        // Depósito de outra filial → 400; jornada acima de 24 h → 400; pausa fora da jornada → 400.
        await api.PutAsync($"/api/v1/admin/rotas/{Guid.NewGuid()}", RouteBody(r, [], depot: r.T.DepotB), createOnly: true).AssertStatusAsync(HttpStatusCode.BadRequest);
        await api.PutAsync($"/api/v1/admin/rotas/{Guid.NewGuid()}", RouteBody(r, [], hours: 25), createOnly: true).AssertStatusAsync(HttpStatusCode.BadRequest);
        // Encomenda de outra filial → 400.
        var s = r.S;
        var shipB = Id(await AcceptedShipmentAsync(s, "ROT-B", clientId: s.T.Client2, branchId: s.T.BranchB));
        await api.PutAsync($"/api/v1/admin/rotas/{Guid.NewGuid()}", RouteBody(r, [Delivery(Guid.NewGuid(), shipB, r.Start)]), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);

        // Sem minutos nem coordenadas: rascunho salvo, validação aponta o trecho, publicação → 422.
        var id = Guid.NewGuid();
        var draft = await CreateRouteAsync(api, id, RouteBody(r, [new
        {
            id = Guid.NewGuid(), kind = "delivery", targetId = r.Shipments[0], volumeIds = Array.Empty<Guid>(), window = Win(r.Start, 8),
            coordinates = (object?)null, travelMinutes = (int?)null, serviceMinutes = 5,
        }]));
        var v = await (await api.PostAsync($"/api/v1/admin/rotas/{id}/validar", null, idempotent: false)).JsonAsync(HttpStatusCode.OK);
        Assert.False((bool)v["valid"]!);
        Assert.Contains(v["errors"]!.AsArray(), e => (string?)e!["field"] == "/stops/0/travelMinutes" && (string?)e["code"] == "SEM_COORDENADA");
        await api.PostAsync($"/api/v1/admin/rotas/{id}/publicar", new { }, ifMatch: Tag(draft)).AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");

        // Janela da parada antes da chegada possível → JANELA.
        var late = Guid.NewGuid();
        await CreateRouteAsync(api, late, RouteBody(r, [Delivery(Guid.NewGuid(), r.Shipments[0], r.Start.AddMinutes(-60), travel: 90, hours: 1)]));
        var lv = await (await api.PostAsync($"/api/v1/admin/rotas/{late}/validar", null, idempotent: false)).JsonAsync(HttpStatusCode.OK);
        Assert.Contains(lv["errors"]!.AsArray(), e => (string?)e!["code"] == "JANELA");
    }

    /// <summary>Coleta agendada na rota: publicação atribui ao entregador da rota; despublicação devolve para agendada.</summary>
    [Fact]
    public async Task Pickup_stop_is_assigned_on_publish_and_restored_on_unpublish()
    {
        var r = await RouteScenarioAsync(env, 1);
        var created = await (await r.Os.PostAsync("/api/v1/admin/coletas", PickupBody(env, r.S.Service, "COL-ROT", 2, r.T.Client1, r.T.BranchA)))
            .JsonAsync(HttpStatusCode.Created);
        var scheduled = await PostVersionedAsync(r.Os, $"/api/v1/admin/coletas/{Id(created)}/aceitar", new { window = Window(env) }, created);
        var pickupId = Id(scheduled);
        var routeId = Guid.NewGuid();
        var draft = await CreateRouteAsync(r.Os, routeId, RouteBody(r, [Pickup(Guid.NewGuid(), pickupId, r.Start), Delivery(Guid.NewGuid(), r.Shipments[0], r.Start)]));
        Assert.Equal(["pickup", "delivery"], draft["stops"]!.AsArray().Select(s => (string?)s!["kind"]));
        var published = await PostVersionedAsync(r.Os, $"/api/v1/admin/rotas/{routeId}/publicar", new { }, draft);

        var pickup = await r.Os.GetJsonAsync($"/api/v1/admin/coletas/{pickupId}");
        Assert.Equal("assigned", (string?)pickup["status"]);
        Assert.Equal(r.Courier.ToString(), (string?)pickup["courierId"]);
        // Atribuição manual concorrente recusada: a coleta já está reservada pela rota.
        await using (var db = env.MigratorDb())
            Assert.Equal(1, await db.RouteReservations.CountAsync(x => x.RouteId == routeId && x.ResourceKind == "pickup" && x.Active));

        await PostVersionedAsync(r.Os, $"/api/v1/admin/rotas/{routeId}/despublicar", new { reason = "Replanejamento" }, published);
        pickup = await r.Os.GetJsonAsync($"/api/v1/admin/coletas/{pickupId}");
        Assert.Equal("scheduled", (string?)pickup["status"]);
        Assert.Null(pickup["courierId"]);
        await using (var db = env.MigratorDb())
            Assert.Equal(0, await db.RouteReservations.CountAsync(x => x.RouteId == routeId && x.Active));
    }

    /// <summary>Capacidades por perfil, alcance de filial e isolamento entre tenants.</summary>
    [Fact]
    public async Task Capabilities_branch_scope_and_tenant_isolation()
    {
        var r = await RouteScenarioAsync(env, 1);
        var routeId = Guid.NewGuid();
        var draft = await CreateRouteAsync(r.Os, routeId, RouteBody(r, [Delivery(Guid.NewGuid(), r.Shipments[0], r.Start)]));

        // OP lê, mas não edita nem publica; AU lê; CO (portal cliente) não acessa.
        var op = await SignedAsync(env, r.T, "OP", [r.T.BranchA]);
        await op.Api.GetJsonAsync($"/api/v1/admin/rotas/{routeId}");
        await op.Api.PutAsync($"/api/v1/admin/rotas/{Guid.NewGuid()}", RouteBody(r, []), createOnly: true).AssertStatusAsync(HttpStatusCode.Forbidden);
        await op.Api.PostAsync($"/api/v1/admin/rotas/{routeId}/publicar", new { }, ifMatch: Tag(draft)).AssertStatusAsync(HttpStatusCode.Forbidden);
        await op.Api.PostAsync($"/api/v1/admin/rotas/{routeId}/validar", null, idempotent: false).AssertStatusAsync(HttpStatusCode.Forbidden);
        var co = await SignedAsync(env, r.T, "CO", clientId: r.T.Client1);
        await co.Api.GetAsync("/api/v1/admin/rotas").AssertStatusAsync(HttpStatusCode.Forbidden);

        // PL da filial B não vê a rota da filial A (404) nem cria rota na filial A (400).
        var plB = await SignedAsync(env, r.T, "PL", [r.T.BranchB]);
        await plB.Api.GetAsync($"/api/v1/admin/rotas/{routeId}").AssertStatusAsync(HttpStatusCode.NotFound);
        Assert.Equal(0, (long)(await plB.Api.GetJsonAsync("/api/v1/admin/rotas"))["total"]!);
        await plB.Api.PutAsync($"/api/v1/admin/rotas/{Guid.NewGuid()}", RouteBody(r, []), createOnly: true).AssertStatusAsync(HttpStatusCode.BadRequest);

        // Outro tenant: 404 e lista vazia.
        var other = await env.Data.TenantAsync();
        var os2 = await SignedAsync(env, other, "OS", allBranches: true);
        await os2.Api.GetAsync($"/api/v1/admin/rotas/{routeId}").AssertStatusAsync(HttpStatusCode.NotFound);
        Assert.Equal(0, (long)(await os2.Api.GetJsonAsync("/api/v1/admin/rotas"))["total"]!);
        // Mesmo ID de parada em outra rota → 400 (em_uso).
        var stopId = Guid.Parse((string)draft["stops"]![0]!["id"]!);
        await r.Os.PutAsync($"/api/v1/admin/rotas/{Guid.NewGuid()}", RouteBody(r, [Delivery(stopId, r.Shipments[0], r.Start)]), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);
    }

    /// <summary>Probes do PK-03: rota publicada bloqueia inativar recurso e bloquear disponibilidade no intervalo.</summary>
    [Fact]
    public async Task Fleet_probes_report_published_routes()
    {
        var r = await RouteScenarioAsync(env, 1);
        var routeId = Guid.NewGuid();
        var draft = await CreateRouteAsync(r.Os, routeId, RouteBody(r, [Delivery(Guid.NewGuid(), r.Shipments[0], r.Start)]));
        await PostVersionedAsync(r.Os, $"/api/v1/admin/rotas/{routeId}/publicar", new { }, draft);

        var conflict = await (await r.Os.PutAsync($"/api/v1/admin/disponibilidades/{Guid.NewGuid()}", new
        {
            courierId = (Guid?)r.Courier, vehicleId = (Guid?)null, branchId = r.T.BranchA, startAt = r.Start.AddHours(1), endAt = r.Start.AddHours(2),
            kind = "blocked", reason = "Consulta médica", active = true,
        }, createOnly: true)).JsonAsync(HttpStatusCode.Conflict);
        Assert.Equal("DEPENDENCIA_ATIVA", (string?)conflict["code"]);
        Assert.Equal(routeId.ToString(), (string?)conflict["dependencies"]![0]!["id"]);

        var vehicle = await r.Os.GetJsonAsync($"/api/v1/admin/veiculos/{r.Vehicle}");
        var inactivate = await (await r.Os.PutAsync($"/api/v1/admin/veiculos/{r.Vehicle}", new
        {
            branchId = r.T.BranchA, code = "V1", kind = "van", plate = "ABC1D21", kg = "800", cubicM = "6.5", packages = 120, active = false, reason = "Venda",
        }, ifMatch: Tag(vehicle))).JsonAsync(HttpStatusCode.Conflict);
        Assert.Equal("route", (string?)inactivate["dependencies"]![0]!["type"]);

        // Contrato direto.
        var deps = await AsSystemAsync(env, r.T, async (sp, _) =>
            await sp.GetServices<IRouteConflictProbe>().Single(p => p.GetType().Name == "RoutingProbes")
                .ConflictsAsync(null, r.Vehicle, r.Start.AddDays(2), r.Start.AddDays(3), default));
        Assert.Empty(deps);
    }
}
