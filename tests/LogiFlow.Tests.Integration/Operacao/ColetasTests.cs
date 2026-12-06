using System.Net;
using System.Text.Json.Nodes;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;

namespace LogiFlow.Tests.Integration.Operacao;

/// <summary>M09 · coletas (EP-09-01..14, TE-09-01, TE-09-02, RN-09-01..03).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class ColetasTests(TestEnvironment env)
{
    private static async Task<JsonNode> PostVersionedAsync(ApiClient api, string url, object body, JsonNode current, HttpStatusCode expected = HttpStatusCode.OK) =>
        await (await api.PostAsync(url, body, ifMatch: Tag(current))).JsonAsync(expected);

    private static async Task<JsonNode> ScheduledAsync(TestEnvironment env, OpsScenario s, string reference, int expected = 2)
    {
        var created = await (await s.Os.Api.PostAsync("/api/v1/admin/coletas", PickupBody(env, s.Service, reference, expected, s.T.Client1, s.T.BranchA)))
            .JsonAsync(HttpStatusCode.Created);
        return await PostVersionedAsync(s.Os.Api, $"/api/v1/admin/coletas/{Id(created)}/aceitar", new { window = Window(env) }, created);
    }

    /// <summary>
    /// TE-09-01: cliente solicita coleta com janela válida; administrador agenda; cliente acompanha e só cancela antes
    /// de agendada; reagendamento preserva a janela anterior no histórico.
    /// </summary>
    [Fact]
    public async Task TE_09_01_client_requests_admin_schedules_client_cancels_only_before_and_reschedule_keeps_history()
    {
        var s = await ScenarioAsync(env);
        var co = await SignedAsync(env, s.T, "CO", clientId: s.T.Client1);
        var op = await SignedAsync(env, s.T, "OP", [s.T.BranchA]);

        // Janela no passado → 400.
        await co.Api.PostAsync("/api/v1/cliente/coletas", new
        {
            @ref = "COL-0", origin = Contact(), serviceId = s.Service, expectedVolumes = 1,
            window = new { startAt = env.Clock.GetUtcNow().AddDays(-2), endAt = env.Clock.GetUtcNow().AddDays(-1) },
        }).AssertStatusAsync(HttpStatusCode.BadRequest);

        var created = await (await co.Api.PostAsync("/api/v1/cliente/coletas", PickupBody(env, s.Service, "COL-1"))).JsonAsync(HttpStatusCode.Created);
        Assert.Equal("requested", (string?)created["status"]);
        Assert.Null(created["branchId"]);
        var id = Id(created);
        Assert.Equal(1, (long)(await co.Api.GetJsonAsync("/api/v1/cliente/coletas"))["total"]!);

        // Administrador agenda (janela futura obrigatória: passada → 422).
        var adminView = await op.Api.GetJsonAsync($"/api/v1/admin/coletas/{id}");
        Assert.Equal(s.T.BranchA.ToString(), (string?)adminView["branchId"]);
        await op.Api.PostAsync($"/api/v1/admin/coletas/{id}/aceitar",
            new { window = new { startAt = env.Clock.GetUtcNow().AddHours(-1), endAt = env.Clock.GetUtcNow().AddDays(2) } }, ifMatch: Tag(adminView))
            .AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        var firstWindow = Window(env, startHours: 3);
        var scheduled = await PostVersionedAsync(op.Api, $"/api/v1/admin/coletas/{id}/aceitar", new { window = firstWindow }, adminView);
        Assert.Equal("scheduled", (string?)scheduled["status"]);

        // Cliente não cancela após agendada.
        var clientDetail = await co.Api.GetJsonAsync($"/api/v1/cliente/coletas/{id}");
        Assert.Equal("scheduled", (string?)clientDetail["status"]);
        await co.Api.PostAsync($"/api/v1/cliente/coletas/{id}/cancelar", new { reason = "Não preciso mais" }, ifMatch: Tag(clientDetail))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");

        // Reagendamento exige motivo e preserva a janela anterior no histórico.
        await op.Api.PostAsync($"/api/v1/admin/coletas/{id}/reagendar", new { window = Window(env, 30), reason = "" }, ifMatch: Tag(scheduled))
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        var rescheduled = await PostVersionedAsync(op.Api, $"/api/v1/admin/coletas/{id}/reagendar",
            new { window = Window(env, 30), reason = "Cliente pediu outro dia" }, scheduled);
        Assert.Equal("scheduled", (string?)rescheduled["status"]);
        var detail = await op.Api.GetJsonAsync($"/api/v1/admin/coletas/{id}");
        var resched = detail["timeline"]!.AsArray().Single(e => (string?)e!["eventType"] == "pickup.rescheduled")!;
        var windowChange = resched["changes"]!.AsArray().Single(c => (string?)c!["field"] == "window")!;
        Assert.NotNull((string?)windowChange["before"]);
        Assert.NotEqual((string?)windowChange["before"], (string?)windowChange["after"]);
        var timeline = await co.Api.GetJsonAsync($"/api/v1/cliente/coletas/{id}");
        Assert.Equal(["Coleta solicitada", "Coleta agendada", "Coleta reagendada"], timeline["timeline"]!.AsArray().Select(e => (string?)e!["label"]));

        // Preço da coleta: adicional COLETA da tarifa vigente; relógio pelo fim da janela aceita.
        await using (var db = env.MigratorDb())
        {
            var p = await db.Pickups.SingleAsync(x => x.Id == id);
            Assert.Equal("tariff", p.PriceSource);
            Assert.Equal(s.Tariff, p.TariffId);
            var clock = await db.SlaClocks.SingleAsync(c => c.PickupId == id);
            Assert.Equal("window", clock.DueSource);
            Assert.Equal(1, await db.Outbox.CountAsync(o => o.AggregateId == id && o.EventType == "coleta.aceita"));
        }

        // Cliente cancela coleta ainda solicitada; CL só lê.
        var other = await (await co.Api.PostAsync("/api/v1/cliente/coletas", PickupBody(env, s.Service, "COL-2"))).JsonAsync(HttpStatusCode.Created);
        var canceled = await PostVersionedAsync(co.Api, $"/api/v1/cliente/coletas/{Id(other)}/cancelar", new { reason = "Pedido em duplicidade" }, other);
        Assert.Equal("canceled", (string?)canceled["status"]);
        var cl = await SignedAsync(env, s.T, "CL", clientId: s.T.Client1);
        await cl.Api.PostAsync("/api/v1/cliente/coletas", PickupBody(env, s.Service, "COL-3")).AssertStatusAsync(HttpStatusCode.Forbidden);
        // Outro cliente: 404.
        var c2 = await SignedAsync(env, s.T, "CL", clientId: s.T.Client2);
        await c2.Api.GetAsync($"/api/v1/cliente/coletas/{id}").AssertStatusAsync(HttpStatusCode.NotFound);
        // Referência duplicada para o cliente → 409.
        await co.Api.PostAsync("/api/v1/cliente/coletas", PickupBody(env, s.Service, "col-1")).AssertStatusAsync(HttpStatusCode.Conflict, "REFERENCIA_DUPLICADA");
    }

    /// <summary>
    /// TE-09-02: recolher dois volumes vinculados grava posse para cada volume; competir com a mesma coleta impede um
    /// segundo recolhimento; um item inválido no lote não desfaz item válido.
    /// </summary>
    [Fact]
    public async Task TE_09_02_collect_moves_custody_per_volume_second_collect_conflicts_and_batch_is_per_item()
    {
        var s = await ScenarioAsync(env);
        var (courier, vehicle) = await FleetAsync(env, s.Os.Api, s.T.BranchA);
        var pickup = await ScheduledAsync(env, s, "COL-10");
        var pid = Id(pickup);

        // Recolher sem atribuição → 409; atribuição reserva entregador e veículo.
        await s.Os.Api.PostAsync($"/api/v1/admin/coletas/{pid}/recolher",
            new { shipmentIds = new[] { Guid.NewGuid() }, volumeIds = new[] { Guid.NewGuid() }, occurredAt = env.Clock.GetUtcNow() }, ifMatch: Tag(pickup))
            .AssertStatusAsync(HttpStatusCode.Conflict);
        var assigned = await PostVersionedAsync(s.Os.Api, $"/api/v1/admin/coletas/{pid}/atribuir",
            new { courierId = courier, vehicleId = vehicle, window = Window(env, 4, 1) }, pickup);
        Assert.Equal("assigned", (string?)assigned["status"]);
        Assert.Equal(courier.ToString(), (string?)assigned["courierId"]);

        // Outra coleta com o mesmo entregador em intervalo sobreposto → 409 RECURSO_RESERVADO.
        var other = await ScheduledAsync(env, s, "COL-11");
        await s.Os.Api.PostAsync($"/api/v1/admin/coletas/{Id(other)}/atribuir",
            new { courierId = courier, vehicleId = vehicle, window = Window(env, 5, 1) }, ifMatch: Tag(other))
            .AssertStatusAsync(HttpStatusCode.Conflict, "RECURSO_RESERVADO");

        // Encomenda aceita com dois volumes; sem etiqueta → 422.
        var shipment = await AcceptedShipmentAsync(s, "PED-COL-10");
        var sid = Id(shipment);
        var volumeIds = shipment["volumes"]!.AsArray().Select(v => Guid.Parse((string)v!["id"]!)).ToArray();
        var collect = new { shipmentIds = new[] { sid }, volumeIds, occurredAt = env.Clock.GetUtcNow().AddMinutes(-5) };
        await s.Os.Api.PostAsync($"/api/v1/admin/coletas/{pid}/recolher", collect, ifMatch: Tag(assigned)).AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        var job = await (await s.Os.Api.PostAsync($"/api/v1/admin/encomendas/{sid}/documentos", new { kind = "label", format = "label100x150" }))
            .JsonAsync(HttpStatusCode.Accepted);
        await RunJobsAsync(env);
        Assert.Equal("completed", (string?)(await JobAsync(s.Os.Api, Id(job)))["status"]);

        // Divergência sem justificativa → 422; quantidade prevista recolhida com posse para cada volume.
        await s.Os.Api.PostAsync($"/api/v1/admin/coletas/{pid}/recolher", new { shipmentIds = new[] { sid }, volumeIds = volumeIds[..1], occurredAt = env.Clock.GetUtcNow() },
            ifMatch: Tag(assigned)).AssertStatusAsync((HttpStatusCode)422);
        var results = await Task.WhenAll(
            s.Os.Api.PostAsync($"/api/v1/admin/coletas/{pid}/recolher", collect, ifMatch: Tag(assigned)),
            s.Os.Api.PostAsync($"/api/v1/admin/coletas/{pid}/recolher", collect, ifMatch: Tag(assigned)));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, r => r.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed);
        var detail = await s.Os.Api.GetJsonAsync($"/api/v1/admin/coletas/{pid}");
        Assert.Equal("collected", (string?)detail["status"]);
        Assert.Equal([sid.ToString()], detail["shipmentIds"]!.AsArray().Select(x => (string?)x));
        Assert.Equal(2, (int)detail["collectedVolumes"]!);
        // Recolhimento repetido com a versão nova → 409 (terminal).
        await s.Os.Api.PostAsync($"/api/v1/admin/coletas/{pid}/recolher", collect, ifMatch: Tag(detail)).AssertStatusAsync(HttpStatusCode.Conflict);

        var after = await s.Os.Api.GetJsonAsync($"/api/v1/admin/encomendas/{sid}");
        Assert.Equal("in-operation", (string?)after["trackingState"]);
        Assert.Equal(pid.ToString(), (string?)after["pickupId"]);
        Assert.All(after["volumes"]!.AsArray(), v =>
        {
            Assert.Equal("with-courier", (string?)v!["state"]);
            Assert.Equal("courier", (string?)v["holder"]!["kind"]);
            Assert.Equal(courier.ToString(), (string?)v["holder"]!["id"]);
        });
        await using (var db = env.MigratorDb())
        {
            Assert.Equal(2, await db.Movements.CountAsync(m => m.ShipmentId == sid && m.SourceId == pid && m.Action == "pickup-collect"));
            Assert.Equal("completed", (await db.SlaClocks.SingleAsync(c => c.PickupId == pid)).Status);
            Assert.False(await db.RouteReservations.AnyAsync(r => r.PickupId == pid && r.Active));
        }
        // Cliente vê "Coletado" na linha do tempo da encomenda.
        var co = await SignedAsync(env, s.T, "CO", clientId: s.T.Client1);
        var tl = await co.Api.GetJsonAsync($"/api/v1/cliente/encomendas/{sid}/eventos");
        Assert.Contains("Coletado", tl["items"]!.AsArray().Select(e => (string?)e!["label"]));

        // Lote: cancelar a coleta agendada (válido) + cancelar a recolhida (inválido) → parcial, válido preservado.
        var fresh = await s.Os.Api.GetJsonAsync($"/api/v1/admin/coletas/{Id(other)}");
        var batch = await (await s.Os.Api.PostAsync("/api/v1/admin/coletas/lotes", new
        {
            items = new object[]
            {
                new { itemKey = Guid.NewGuid(), id = Id(other), version = (long)fresh["version"]!, action = "cancelar", payload = new { reason = "Lote fictício" } },
                new { itemKey = Guid.NewGuid(), id = pid, version = (long)detail["version"]!, action = "cancelar", payload = new { reason = "Lote fictício" } },
            },
        })).JsonAsync(HttpStatusCode.Accepted);
        await RunJobsAsync(env);
        var batchJob = await JobAsync(s.Os.Api, Id(batch));
        Assert.Equal("partial", (string?)batchJob["status"]);
        Assert.Equal("canceled", (string?)(await s.Os.Api.GetJsonAsync($"/api/v1/admin/coletas/{Id(other)}"))["status"]);
        Assert.Equal("collected", (string?)(await s.Os.Api.GetJsonAsync($"/api/v1/admin/coletas/{pid}"))["status"]);
        // Lote inválido (itemKey repetido, ação desconhecida) → 400 sem enfileirar.
        var k = Guid.NewGuid();
        await s.Os.Api.PostAsync("/api/v1/admin/coletas/lotes", new
        {
            items = new object[]
            {
                new { itemKey = k, id = Guid.NewGuid(), version = 1, action = "cancelar", payload = new { reason = "x" } },
                new { itemKey = k, id = Guid.NewGuid(), version = 1, action = "cancelar", payload = new { reason = "x" } },
            },
        }).AssertStatusAsync(HttpStatusCode.BadRequest);
    }

    /// <summary>RN-09-03: insucesso com motivo do catálogo (categoria coleta) mantém o relógio aberto até reagendar.</summary>
    [Fact]
    public async Task Failure_requires_pickup_reason_and_keeps_clock_open_until_reschedule()
    {
        var s = await ScenarioAsync(env);
        await CreateAsync(s.Os.Api, $"/api/v1/admin/motivos/{Guid.NewGuid()}", new
        {
            code = "COLETA-NAO-PRONTA", category = "pickup", severity = 2, label = "Carga não estava pronta", publicLabel = "Carga não estava pronta",
            requiresEvidence = false, blocksProgress = false, active = true, reason = "Catálogo fictício",
        });
        var pickup = await ScheduledAsync(env, s, "COL-20");
        var pid = Id(pickup);
        await s.Os.Api.PostAsync($"/api/v1/admin/coletas/{pid}/insucesso", new { reasonCode = "INEXISTENTE", occurredAt = env.Clock.GetUtcNow() }, ifMatch: Tag(pickup))
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        await s.Os.Api.PostAsync($"/api/v1/admin/coletas/{pid}/insucesso",
            new { reasonCode = "COLETA-NAO-PRONTA", occurredAt = env.Clock.GetUtcNow().AddDays(-30) }, ifMatch: Tag(pickup))
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        var failed = await PostVersionedAsync(s.Os.Api, $"/api/v1/admin/coletas/{pid}/insucesso",
            new { reasonCode = "COLETA-NAO-PRONTA", occurredAt = env.Clock.GetUtcNow(), notes = "Portão fechado" }, pickup);
        Assert.Equal("failed", (string?)failed["status"]);
        Assert.Equal("COLETA-NAO-PRONTA", (string?)failed["failureReasonCode"]);
        await using (var db = env.MigratorDb())
            Assert.Equal("active", (await db.SlaClocks.SingleAsync(c => c.PickupId == pid)).Status);
        var again = await PostVersionedAsync(s.Os.Api, $"/api/v1/admin/coletas/{pid}/reagendar",
            new { window = Window(env, 48), reason = "Nova tentativa combinada" }, failed);
        Assert.Equal("scheduled", (string?)again["status"]);
        await using (var db = env.MigratorDb())
            Assert.Equal(1, await db.SlaClocks.CountAsync(c => c.PickupId == pid));
        // PL lê, mas não agenda; AU não cancela.
        var pl = await SignedAsync(env, s.T, "PL", allBranches: true);
        Assert.Equal("scheduled", (string?)(await pl.Api.GetJsonAsync($"/api/v1/admin/coletas/{pid}"))["status"]);
        await pl.Api.PostAsync($"/api/v1/admin/coletas/{pid}/reagendar", new { window = Window(env, 50), reason = "x" }, ifMatch: Tag(again))
            .AssertStatusAsync(HttpStatusCode.Forbidden);
        var canceled = await PostVersionedAsync(s.Os.Api, $"/api/v1/admin/coletas/{pid}/cancelar", new { reason = "Cliente cancelou" }, again);
        Assert.Equal("canceled", (string?)canceled["status"]);
        await using (var db = env.MigratorDb())
            Assert.Equal("canceled", (await db.SlaClocks.SingleAsync(c => c.PickupId == pid)).Status);
    }
}
