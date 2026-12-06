using System.Net;
using System.Text.Json.Nodes;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;

namespace LogiFlow.Tests.Integration.Operacao;

/// <summary>M10 · encomendas e rastreamento (EP-10-01..13, TE-10-01, TE-10-02, TE-10-03, RN-10-01..04).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class EncomendasTests(TestEnvironment env)
{
    /// <summary>
    /// TE-10-01: cliente cria pedido de dois volumes; operador aceita com serviço, área e tarifa válidos; segundo aceite
    /// não cria novo preço nem código; alteração direta pós-aceite é recusada.
    /// </summary>
    [Fact]
    public async Task TE_10_01_client_creates_operator_accepts_once_and_post_accept_edit_is_refused()
    {
        var s = await ScenarioAsync(env);
        var co = await SignedAsync(env, s.T, "CO", clientId: s.T.Client1);
        var op = await SignedAsync(env, s.T, "OP", [s.T.BranchA]);

        var created = await (await co.Api.PostAsync("/api/v1/cliente/encomendas", ShipmentBody(s.Service, "PED-0001", extras: ["SEGURO"])))
            .JsonAsync(HttpStatusCode.Created);
        Assert.Equal("requested", (string?)created["trackingState"]);
        Assert.Null(created["branchId"]); // projeção do cliente sem filial/cliente
        var id = Id(created);
        var tracking = (string)created["trackingCode"]!;
        Assert.StartsWith("LF", tracking);

        // Filial inferida (padrão do Client1 = BranchA) e volumes com códigos opacos.
        var detail = await op.Api.GetJsonAsync($"/api/v1/admin/encomendas/{id}");
        Assert.Equal(s.T.BranchA.ToString(), (string?)detail["branchId"]);
        var codes = detail["volumes"]!.AsArray().Select(v => (string)v!["code"]!).ToList();
        Assert.Equal(2, codes.Count);
        Assert.All(codes, c => Assert.StartsWith("V", c));
        Assert.Equal(2, (int)detail["counts"]!["expected"]!);

        // Alteração antes do aceite exige versão (428 sem If-Match, 412 desatualizada) e preserva códigos.
        await op.Api.PatchAsync($"/api/v1/admin/encomendas/{id}", new { notes = "Entregar na portaria" }).AssertStatusAsync((HttpStatusCode)428);
        await op.Api.PatchAsync($"/api/v1/admin/encomendas/{id}", new { notes = "x" }, ifMatch: "\"v99\"").AssertStatusAsync(HttpStatusCode.PreconditionFailed);
        await op.Api.PatchAsync($"/api/v1/admin/encomendas/{id}", new { desconhecido = 1 }, ifMatch: Tag(detail)).AssertStatusAsync(HttpStatusCode.BadRequest);
        var patched = await (await op.Api.PatchAsync($"/api/v1/admin/encomendas/{id}", new { notes = "Entregar na portaria" }, ifMatch: Tag(detail)))
            .JsonAsync(HttpStatusCode.OK);
        Assert.Equal("Entregar na portaria", (string?)patched["notes"]);
        Assert.Equal(codes, patched["volumes"]!.AsArray().Select(v => (string)v!["code"]!));

        // Aceite: preço pela tarifa vigente (2 × (12 + 2×1) + seguro), prazo e área.
        var accepted = await (await op.Api.PostAsync($"/api/v1/admin/encomendas/{id}/aceitar", new { }, ifMatch: Tag(patched))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("accepted", (string?)accepted["trackingState"]);
        Assert.NotNull(accepted["acceptedAt"]);
        Assert.NotNull(accepted["dueAt"]);
        Assert.NotNull(accepted["areaId"]);
        Assert.Equal(tracking, (string?)accepted["trackingCode"]);
        Assert.Equal(codes, accepted["volumes"]!.AsArray().Select(v => (string)v!["code"]!));

        var price = await s.Os.Api.GetJsonAsync($"/api/v1/admin/encomendas/{id}/preco");
        var total = (string?)price["snapshot"]!["total"];
        Assert.False(string.IsNullOrEmpty(total));

        // Segundo aceite: 409 sem novo preço; alteração direta pós-aceite: 409.
        await op.Api.PostAsync($"/api/v1/admin/encomendas/{id}/aceitar", new { }, ifMatch: Tag(accepted)).AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");
        await op.Api.PatchAsync($"/api/v1/admin/encomendas/{id}", new { notes = "Depois" }, ifMatch: Tag(accepted)).AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");
        Assert.Equal(total, (string?)(await s.Os.Api.GetJsonAsync($"/api/v1/admin/encomendas/{id}/preco"))["snapshot"]!["total"]);

        await using var db = env.MigratorDb();
        Assert.Equal(1, await db.QuoteSnapshots.CountAsync(q => q.ShipmentId == id));
        var clock = await db.SlaClocks.SingleAsync(c => c.ShipmentId == id);
        Assert.Equal("active", clock.Status);
        Assert.Equal("policy", clock.DueSource);
        Assert.Equal(s.Policy, clock.PolicyId);
        Assert.Equal(1, await db.Audit.CountAsync(a => a.ResourceId == id && a.Action == "encomendas.accept"));
        Assert.Equal(1, await db.Outbox.CountAsync(o => o.AggregateId == id && o.EventType == "entrega.evento"));

        // Cliente acompanha: linha do tempo publicada, sem notas internas; ações elegíveis sem cancelamento após aceite.
        var clientDetail = await co.Api.GetJsonAsync($"/api/v1/cliente/encomendas/{id}");
        Assert.Equal("accepted", (string?)clientDetail["trackingState"]);
        Assert.Empty(clientDetail["eligibleActions"]!.AsArray());
        Assert.Null(clientDetail["destination"]!["phone"]);
        var timeline = await co.Api.GetJsonAsync($"/api/v1/cliente/encomendas/{id}/eventos");
        Assert.Equal(["Pedido registrado", "Pedido aceito"], timeline["items"]!.AsArray().Select(e => (string?)e!["label"]));
        Assert.DoesNotContain("summary", timeline.ToJsonString());
        await co.Api.PostAsync($"/api/v1/cliente/encomendas/{id}/cancelar", new { reason = "Desisti" }, ifMatch: Tag(clientDetail))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");

        // Livro interno: ordem por occurredAt e sequência.
        var events = await op.Api.GetJsonAsync($"/api/v1/admin/encomendas/{id}/eventos");
        Assert.Equal(["shipment.created", "shipment.updated", "shipment.accepted"], events["items"]!.AsArray().Select(e => (string?)e!["eventType"]));
        Assert.Equal([1L, 2L, 3L], events["items"]!.AsArray().Select(e => (long)e!["sequence"]!));
    }

    /// <summary>RN-10-01 e contrato IShipmentCommands (PK-06): referência única por cliente; repetição idêntica é idempotente.</summary>
    [Fact]
    public async Task Reference_is_unique_per_client_and_identical_repetition_is_idempotent()
    {
        var s = await ScenarioAsync(env);
        var body = ShipmentBody(s.Service, "Ped  0002", clientId: s.T.Client1, branchId: s.T.BranchA);
        var first = await CreateShipmentAsync(s.Os.Api, body);
        // Mesma referência normalizada e mesmo conteúdo com outra chave → mesmo pedido (201 com o mesmo id).
        var again = await CreateShipmentAsync(s.Os.Api, ShipmentBody(s.Service, "PED 0002", clientId: s.T.Client1, branchId: s.T.BranchA));
        Assert.Equal((string?)first["id"], (string?)again["id"]);
        // Conteúdo diferente → 409.
        await s.Os.Api.PostAsync("/api/v1/admin/encomendas", ShipmentBody(s.Service, "PED 0002", volumes: 1, clientId: s.T.Client1, branchId: s.T.BranchA))
            .AssertStatusAsync(HttpStatusCode.Conflict, "REFERENCIA_DUPLICADA");
        // Outro cliente pode usar a mesma referência.
        await CreateShipmentAsync(s.Os.Api, ShipmentBody(s.Service, "PED 0002", clientId: s.T.Client2, branchId: s.T.BranchB));
        // Mesma Idempotency-Key com outro corpo → 409 CHAVE_REUTILIZADA; sem chave → 428.
        var key = Guid.NewGuid();
        await (await s.Os.Api.PostAsync("/api/v1/admin/encomendas", ShipmentBody(s.Service, "PED-K", clientId: s.T.Client1, branchId: s.T.BranchA), key: key))
            .JsonAsync(HttpStatusCode.Created);
        await s.Os.Api.PostAsync("/api/v1/admin/encomendas", ShipmentBody(s.Service, "PED-K2", clientId: s.T.Client1, branchId: s.T.BranchA), key: key)
            .AssertStatusAsync(HttpStatusCode.Conflict, "CHAVE_REUTILIZADA");
        await s.Os.Api.PostAsync("/api/v1/admin/encomendas", ShipmentBody(s.Service, "PED-K3", clientId: s.T.Client1, branchId: s.T.BranchA), idempotent: false)
            .AssertStatusAsync((HttpStatusCode)428);

        // Validações: peso não positivo e ordinais repetidos → 400; cliente sem vínculo com a filial → 422.
        await s.Os.Api.PostAsync("/api/v1/admin/encomendas", new
        {
            @ref = "PED-X", origin = Contact(), destination = Contact(), serviceId = s.Service, clientId = s.T.Client1, branchId = s.T.BranchA,
            volumes = new[] { Volume(1, kg: "0"), Volume(1) },
        }).AssertStatusAsync(HttpStatusCode.BadRequest);
        await s.Os.Api.PostAsync("/api/v1/admin/encomendas", ShipmentBody(s.Service, "PED-Y", clientId: s.T.Client1, branchId: s.T.BranchB))
            .AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
    }

    /// <summary>
    /// TE-10-02: referência alheia → 404 item a item e fora das contagens; cliente não vê histórico de outro cliente;
    /// filial fora do alcance não vê a encomenda.
    /// </summary>
    [Fact]
    public async Task TE_10_02_foreign_client_and_branch_get_404_and_are_excluded_from_counts()
    {
        var s = await ScenarioAsync(env);
        var mine = await AcceptedShipmentAsync(s, "PED-A1");
        var other = await AcceptedShipmentAsync(s, "PED-B1", clientId: s.T.Client2, branchId: s.T.BranchB);
        var c1 = await SignedAsync(env, s.T, "CL", clientId: s.T.Client1);
        var opB = await SignedAsync(env, s.T, "OP", [s.T.BranchB]);

        await c1.Api.GetAsync($"/api/v1/cliente/encomendas/{Id(other)}").AssertStatusAsync(HttpStatusCode.NotFound);
        await c1.Api.GetAsync($"/api/v1/cliente/encomendas/{Id(other)}/eventos").AssertStatusAsync(HttpStatusCode.NotFound);
        var list = await c1.Api.GetJsonAsync("/api/v1/cliente/encomendas");
        Assert.Equal(1, (long)list["total"]!);
        Assert.Equal((string?)mine["id"], (string?)list["items"]![0]!["id"]);
        // Busca pelo código de rastreio alheio não encontra nada.
        var search = await c1.Api.GetJsonAsync($"/api/v1/cliente/encomendas?q={(string)other["trackingCode"]!}");
        Assert.Equal(0, (long)search["total"]!);
        // CL só lê: criar e cancelar → 403.
        await c1.Api.PostAsync("/api/v1/cliente/encomendas", ShipmentBody(s.Service, "PED-CL")).AssertStatusAsync(HttpStatusCode.Forbidden);

        // Filial Norte não vê a encomenda da filial Centro (404) nem a conta.
        await opB.Api.GetAsync($"/api/v1/admin/encomendas/{Id(mine)}").AssertStatusAsync(HttpStatusCode.NotFound);
        var adminList = await opB.Api.GetJsonAsync("/api/v1/admin/encomendas");
        Assert.Equal([(string?)other["id"]], adminList["items"]!.AsArray().Select(i => (string?)i!["id"]));
        // Portal cliente não acessa rotas administrativas.
        await c1.Api.GetAsync("/api/v1/admin/encomendas").AssertStatusAsync(HttpStatusCode.Forbidden);

        // Outro tenant: 404.
        var s2 = await ScenarioAsync(env);
        await s2.Os.Api.GetAsync($"/api/v1/admin/encomendas/{Id(mine)}").AssertStatusAsync(HttpStatusCode.NotFound);
    }

    /// <summary>RN-10-02: cancelamento pré-posse invalida documentos e encerra o relógio; AU não altera.</summary>
    [Fact]
    public async Task Cancel_before_custody_closes_clock_and_authorization_is_enforced()
    {
        var s = await ScenarioAsync(env);
        var accepted = await AcceptedShipmentAsync(s, "PED-C1");
        var id = Id(accepted);
        var au = await SignedAsync(env, s.T, "AU", allBranches: true);
        await au.Api.PostAsync($"/api/v1/admin/encomendas/{id}/cancelar", new { reason = "Teste" }, ifMatch: Tag(accepted))
            .AssertStatusAsync(HttpStatusCode.Forbidden);
        await s.Os.Api.PostAsync($"/api/v1/admin/encomendas/{id}/cancelar", new { reason = "" }, ifMatch: Tag(accepted))
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        var canceled = await (await s.Os.Api.PostAsync($"/api/v1/admin/encomendas/{id}/cancelar", new { reason = "Cliente desistiu" }, ifMatch: Tag(accepted)))
            .JsonAsync(HttpStatusCode.OK);
        Assert.Equal("canceled", (string?)canceled["trackingState"]);
        await using var db = env.MigratorDb();
        Assert.Equal("canceled", (await db.SlaClocks.SingleAsync(c => c.ShipmentId == id)).Status);
        // Cancelada não aceita documentos nem novo cancelamento.
        await s.Os.Api.PostAsync($"/api/v1/admin/encomendas/{id}/documentos", new { kind = "waybill", format = "a4" }).AssertStatusAsync(HttpStatusCode.Conflict);
        await s.Os.Api.PostAsync($"/api/v1/admin/encomendas/{id}/cancelar", new { reason = "De novo" }, ifMatch: Tag(canceled))
            .AssertStatusAsync(HttpStatusCode.Conflict);

        // Cliente cancela pedido apenas solicitado.
        var co = await SignedAsync(env, s.T, "CO", clientId: s.T.Client1);
        var requested = await (await co.Api.PostAsync("/api/v1/cliente/encomendas", ShipmentBody(s.Service, "PED-C2"))).JsonAsync(HttpStatusCode.Created);
        var c = await (await co.Api.PostAsync($"/api/v1/cliente/encomendas/{Id(requested)}/cancelar", new { reason = "Pedido duplicado" }, ifMatch: Tag(requested)))
            .JsonAsync(HttpStatusCode.OK);
        Assert.Equal("canceled", (string?)c["trackingState"]);
    }

    /// <summary>Aceite fora de cobertura: 422 FORA_COBERTURA (exceção desligada por padrão, D01); sem tarifa → 422 TARIFA_AUSENTE.</summary>
    [Fact]
    public async Task Accept_validates_coverage_and_tariff()
    {
        var s = await ScenarioAsync(env);
        var outside = await CreateShipmentAsync(s.Os.Api, ShipmentBody(s.Service, "PED-F1", destCep: UncoveredCep, clientId: s.T.Client1, branchId: s.T.BranchA));
        var res = await (await s.Os.Api.PostAsync($"/api/v1/admin/encomendas/{Id(outside)}/aceitar", new { }, ifMatch: Tag(outside)))
            .JsonAsync((HttpStatusCode)422);
        Assert.Equal("FORA_COBERTURA", (string?)res["code"]);
        Assert.Contains(res["errors"]!.AsArray(), e => (string?)e!["code"] == "fora-cobertura");
        Assert.DoesNotContain(res["errors"]!.AsArray(), e => (string?)e!["code"] == "excecao-disponivel");
        // Exceção informada sem estar disponível → 422.
        await s.Os.Api.PostAsync($"/api/v1/admin/encomendas/{Id(outside)}/aceitar",
            new { exception = new { reason = "Cliente estratégico", dueAt = env.Clock.GetUtcNow().AddDays(3) }, explicitPrice = "50.00", reason = "Exceção" },
            ifMatch: Tag(outside)).AssertStatusAsync((HttpStatusCode)422);

        var (_, other) = await PublishServiceAsync(s.Os.Api, env, s.T, "SEMTARIFA");
        var noTariff = await CreateShipmentAsync(s.Os.Api, ShipmentBody(other, "PED-F2", clientId: s.T.Client1, branchId: s.T.BranchA));
        await s.Os.Api.PostAsync($"/api/v1/admin/encomendas/{Id(noTariff)}/aceitar", new { }, ifMatch: Tag(noTariff))
            .AssertStatusAsync((HttpStatusCode)422, "TARIFA_AUSENTE");
        // OP não usa preço explícito (supervisor); OS aceita com preço explícito e motivo.
        var op = await SignedAsync(env, s.T, "OP", [s.T.BranchA]);
        await op.Api.PostAsync($"/api/v1/admin/encomendas/{Id(noTariff)}/aceitar", new { explicitPrice = "30.00", reason = "Negociado" }, ifMatch: Tag(noTariff))
            .AssertStatusAsync(HttpStatusCode.Forbidden);
        var ok = await (await s.Os.Api.PostAsync($"/api/v1/admin/encomendas/{Id(noTariff)}/aceitar", new { explicitPrice = "30.00", reason = "Negociado com o cliente" },
            ifMatch: Tag(noTariff))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("accepted", (string?)ok["trackingState"]);
        Assert.Equal("30.00", (string?)(await s.Os.Api.GetJsonAsync($"/api/v1/admin/encomendas/{Id(noTariff)}/preco"))["snapshot"]!["total"]);
    }

    /// <summary>Concorrência: dois aceites simultâneos com a mesma versão produzem um único snapshot de preço.</summary>
    [Fact]
    public async Task Concurrent_accepts_produce_a_single_snapshot()
    {
        var s = await ScenarioAsync(env);
        var created = await CreateShipmentAsync(s.Os.Api, ShipmentBody(s.Service, "PED-Z1", clientId: s.T.Client1, branchId: s.T.BranchA));
        var op = await SignedAsync(env, s.T, "OP", [s.T.BranchA]);
        var url = $"/api/v1/admin/encomendas/{Id(created)}/aceitar";
        var results = await Task.WhenAll(s.Os.Api.PostAsync(url, new { }, ifMatch: Tag(created)), op.Api.PostAsync(url, new { }, ifMatch: Tag(created)));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, r => r.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict);
        await using var db = env.MigratorDb();
        Assert.Equal(1, await db.QuoteSnapshots.CountAsync(q => q.ShipmentId == Id(created)));
    }

    /// <summary>
    /// TE-10-03 / RN-10-04: após transferência parcial, a filial destino vê e processa apenas o volume recebido, sem a
    /// custódia de terceiro depósito; preço e relógio seguem vinculados à encomenda original.
    /// </summary>
    [Fact]
    public async Task TE_10_03_receiving_branch_sees_only_handled_volume_and_price_stays_with_original()
    {
        var s = await ScenarioAsync(env);
        var accepted = await AcceptedShipmentAsync(s, "PED-T1");
        var id = Id(accepted);
        var volumes = accepted["volumes"]!.AsArray().Select(v => Guid.Parse((string)v!["id"]!)).ToList();
        var opB = await SignedAsync(env, s.T, "OP", [s.T.BranchB]);
        await opB.Api.GetAsync($"/api/v1/admin/encomendas/{id}").AssertStatusAsync(HttpStatusCode.NotFound);

        // Custódia (contrato ICustodyLedger): depósito da filial Centro → transferência → depósito da filial Norte (só o volume 1).
        await InAdminScopeAsync(s.T, s.Os.Membership, async sp =>
        {
            var ledger = sp.GetRequiredService<ICustodyLedger>();
            var at = env.Clock.GetUtcNow();
            await ledger.MoveAsync(new CustodyMove(volumes, new HolderRef(HolderKinds.Depot, s.T.DepotA, s.T.BranchA), "depot-receive", at, "test", Guid.NewGuid()), default);
            await ledger.MoveAsync(new CustodyMove([volumes[0]], new HolderRef(HolderKinds.Transfer, s.T.DepotB, s.T.BranchB), "transfer-dispatch", at, "test", Guid.NewGuid()), default);
            await ledger.MoveAsync(new CustodyMove([volumes[0]], new HolderRef(HolderKinds.Depot, s.T.DepotB, s.T.BranchB), "depot-receive", at, "test", Guid.NewGuid()), default);
        });

        var seen = await opB.Api.GetJsonAsync($"/api/v1/admin/encomendas/{id}");
        Assert.Equal([volumes[0].ToString()], seen["volumes"]!.AsArray().Select(v => (string?)v!["id"]));
        Assert.Equal(s.T.BranchA.ToString(), (string?)seen["branchId"]);
        Assert.Equal("in-operation", (string?)seen["trackingState"]);
        // Filial destino lê o volume recebido pela estação de leitura; o outro volume não.
        var code0 = (string)accepted["volumes"]![0]!["code"]!;
        var code1 = (string)accepted["volumes"]![1]!["code"]!;
        Assert.Equal("at-depot", (string?)(await opB.Api.GetJsonAsync($"/api/v1/admin/volumes/por-codigo/{code0}"))["state"]);
        await opB.Api.GetAsync($"/api/v1/admin/volumes/por-codigo/{code1}").AssertStatusAsync(HttpStatusCode.NotFound);
        // Preço e relógio: comandos comerciais ficam com a filial original (404 para a filial destino).
        await opB.Api.PostAsync($"/api/v1/admin/encomendas/{id}/cancelar", new { reason = "Teste" }, ifMatch: Tag(seen)).AssertStatusAsync(HttpStatusCode.NotFound);
        await using var db = env.MigratorDb();
        Assert.Equal(1, await db.SlaClocks.CountAsync(c => c.ShipmentId == id));
        Assert.Equal(s.T.BranchA, (await db.QuoteSnapshots.SingleAsync(q => q.ShipmentId == id)).BranchId);
        // Movimentos sem PII e com sequência por volume.
        Assert.Equal([1L, 2L, 3L], await db.Movements.Where(m => m.VolumeId == volumes[0]).OrderBy(m => m.Sequence).Select(m => m.Sequence).ToListAsync());
        // Transição inválida (depósito → recebedor, sem entregador) é recusada pelo ledger.
        var invalid = await Assert.ThrowsAsync<LogiFlow.Api.Infrastructure.Http.ProblemException>(() => InAdminScopeAsync(s.T, s.Os.Membership, sp =>
            sp.GetRequiredService<ICustodyLedger>().MoveAsync(new CustodyMove([volumes[1]], new HolderRef(HolderKinds.Recipient),
                "deliver", env.Clock.GetUtcNow(), "test", Guid.NewGuid()), default)));
        Assert.Equal(409, invalid.Status);
    }

    private async Task InAdminScopeAsync(TenantSeed t, Guid membership, Func<IServiceProvider, Task> work)
    {
        await using var scope = env.Factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var rc = sp.GetRequiredService<RequestContext>();
        rc.TenantId = t.TenantId;
        rc.MembershipId = membership;
        rc.Portal = "admin";
        rc.AllBranches = true;
        rc.Stage = "ready";
        rc.Permissions = CapabilityCatalog.ForBaseRole("OS").ToHashSet(StringComparer.Ordinal);
        var db = sp.GetRequiredService<AppDbContext>();
        await db.InScopeAsync(SessionResolver.Scope(rc), async () =>
        {
            await work(sp);
            return true;
        });
    }
}
