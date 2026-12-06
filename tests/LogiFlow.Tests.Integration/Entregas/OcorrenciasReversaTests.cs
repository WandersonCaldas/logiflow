using System.Net;
using LogiFlow.Api.Modules.Auditoria.Privacy;
using LogiFlow.Api.Modules.Auditoria.Retention;
using LogiFlow.Api.Modules.Entregas;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;
using static LogiFlow.Tests.Integration.Entregas.EntregasTestKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;
using static LogiFlow.Tests.Integration.Roteirizacao.RoteirizacaoTestKit;

namespace LogiFlow.Tests.Integration.Entregas;

/// <summary>M17 · ocorrências e correções (TE-17-01..03) e M19 · reentregas, devoluções e perdas (TE-19-01, TE-19-02).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class OcorrenciasReversaTests(TestEnvironment env)
{
    private static object Address(string street = "Rua Nova Fictícia", string cep = CoveredCep) => new
    {
        cep, uf = "SP", municipality = "São Paulo", ibgeCode = "3550308", street, number = "200", complement = (string?)null, district = "Centro",
        lat = (string?)null, lng = (string?)null,
    };

    /// <summary>
    /// TE-17-01: publicação sanitizada aparece ao cliente sem notas internas; resolução exige motivo e preserva eventos;
    /// uma ocorrência ativa por causa lógica e conjunto de volumes; reabertura com motivo.
    /// </summary>
    [Fact]
    public async Task TE_17_01_publish_resolve_reopen_and_client_view()
    {
        var d = await DeliveryScenarioAsync(env);
        var at = env.Clock.GetUtcNow().AddMinutes(-15);
        var body = new { shipmentId = d.Shipment, volumeIds = new[] { d.Volumes[0] }, reasonCode = "AUSENTE", occurredAt = at, notes = "Nota interna sigilosa" };
        var opened = await (await d.Os.PostAsync("/api/v1/admin/ocorrencias", body)).JsonAsync(HttpStatusCode.Created);
        Assert.Equal("open", (string?)opened["status"]);
        await d.Os.PostAsync("/api/v1/admin/ocorrencias", body).AssertStatusAsync(HttpStatusCode.Conflict, "REFERENCIA_DUPLICADA");
        // Avaria exige evidência.
        await d.Os.PostAsync("/api/v1/admin/ocorrencias", new { shipmentId = d.Shipment, volumeIds = new[] { d.Volumes[1] }, reasonCode = "AVARIA", occurredAt = at })
            .AssertStatusAsync(HttpStatusCode.BadRequest);

        var ca = await SignedAsync(env, d.T, "CA", clientId: d.T.Client1);
        Assert.Equal(0, (long)(await ca.Api.GetJsonAsync("/api/v1/cliente/ocorrencias"))["total"]!);
        await ca.Api.GetAsync($"/api/v1/cliente/ocorrencias/{Id(opened)}").AssertStatusAsync(HttpStatusCode.NotFound);

        var detail = await d.Os.GetJsonAsync($"/api/v1/admin/ocorrencias/{Id(opened)}");
        var assigned = await PostVersionedAsync(d.Os, $"/api/v1/admin/ocorrencias/{Id(opened)}/acoes",
            new { action = "assign", assigneeId = d.OsMembership, note = "Verificar com o entregador" }, detail);
        Assert.Equal("in-analysis", (string?)assigned["status"]);
        var published = await PostVersionedAsync(d.Os, $"/api/v1/admin/ocorrencias/{Id(opened)}/acoes",
            new { action = "await-client", publicMessage = "Confirme um horário para a nova visita." }, assigned);
        Assert.Equal("awaiting-client", (string?)published["status"]);

        var list = await ca.Api.GetJsonAsync("/api/v1/cliente/ocorrencias?needsAction=true");
        Assert.Equal(1, (long)list["total"]!);
        var view = await ca.Api.GetJsonAsync($"/api/v1/cliente/ocorrencias/{Id(opened)}");
        Assert.Equal("Destinatário ausente", (string?)view["publicReason"]);
        Assert.Equal("Confirme um horário para a nova visita.", (string?)view["publicMessage"]);
        Assert.True((bool)view["needsAction"]!);
        Assert.Null(view["notes"]);
        Assert.DoesNotContain("sigilosa", view.ToJsonString());
        Assert.NotEmpty(view["timeline"]!.AsArray());
        var other = await SignedAsync(env, d.T, "CA", clientId: d.T.Client2);
        await other.Api.GetAsync($"/api/v1/cliente/ocorrencias/{Id(opened)}").AssertStatusAsync(HttpStatusCode.NotFound);

        // Resolução exige texto; reabertura exige motivo; operador do planejamento (PL) não gerencia.
        await d.Os.PostAsync($"/api/v1/admin/ocorrencias/{Id(opened)}/acoes", new { action = "resolve" }, ifMatch: Tag(published))
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        var pl = await SignedAsync(env, d.T, "PL", [d.T.BranchA]);
        await pl.Api.PostAsync($"/api/v1/admin/ocorrencias/{Id(opened)}/acoes", new { action = "resolve", resolution = "x" }, ifMatch: Tag(published))
            .AssertStatusAsync(HttpStatusCode.Forbidden);
        var resolved = await PostVersionedAsync(d.Os, $"/api/v1/admin/ocorrencias/{Id(opened)}/acoes",
            new { action = "resolve", resolution = "Entrega reagendada com o destinatário" }, published);
        Assert.Equal("resolved", (string?)resolved["status"]);
        await d.Os.PostAsync($"/api/v1/admin/ocorrencias/{Id(opened)}/acoes", new { action = "assign", assigneeId = d.OsMembership }, ifMatch: Tag(resolved))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");
        // Nova ocorrência com o mesmo motivo é permitida após a resolução; a reabertura da anterior então conflita.
        await (await d.Os.PostAsync("/api/v1/admin/ocorrencias", body)).JsonAsync(HttpStatusCode.Created);
        await d.Os.PostAsync($"/api/v1/admin/ocorrencias/{Id(opened)}/acoes", new { action = "reopen", reason = "Destinatário não recebeu" }, ifMatch: Tag(resolved))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");
        Assert.True(resolved["timeline"]!.AsArray().Count >= 4);

        // Lote de ocorrências (EP-17-10): assign em item válido e item inexistente.
        var second = await (await d.Os.PostAsync("/api/v1/admin/ocorrencias", new { shipmentId = d.Shipment, volumeIds = d.Volumes, reasonCode = "RECUSA", occurredAt = at }))
            .JsonAsync(HttpStatusCode.Created);
        var job = await (await d.Os.PostAsync("/api/v1/admin/ocorrencias/lotes", new
        {
            items = new object[]
            {
                new { itemKey = Guid.NewGuid(), id = Id(second), version = (long)second["version"]!, action = "assign", payload = new { action = "assign", assigneeId = d.OsMembership } },
                new { itemKey = Guid.NewGuid(), id = Guid.NewGuid(), version = 1L, action = "resolve", payload = new { action = "resolve", resolution = "x" } },
            },
        })).JsonAsync(HttpStatusCode.Accepted);
        await RunJobsAsync(env);
        Assert.Equal("partial", (string?)(await JobAsync(d.Os, Id(job)))["status"]);
        Assert.Equal("in-analysis", (string?)(await d.Os.GetJsonAsync($"/api/v1/admin/ocorrencias/{Id(second)}"))["status"]);

        await using var db = env.MigratorDb();
        Assert.True(await db.Outbox.AnyAsync(o => o.EventType == "ocorrencia.publicada" && o.AggregateId == Id(opened)));
        Assert.Equal(1, await db.Audit.CountAsync(a => a.Action == "ocorrencias.resolve" && a.ResourceId == Id(opened)));
    }

    /// <summary>
    /// TE-17-02 e TE-17-03: correção com carga em rota não é aplicada; aprovação fora de rota exige ciência do recálculo,
    /// aplica o endereço e cancela documentos; cliente acompanha só as próprias propostas, sem o aprovador.
    /// </summary>
    [Fact]
    public async Task TE_17_02_03_address_correction_waits_route_and_client_tracks_own()
    {
        var d = await DeliveryScenarioAsync(env, volumes: 1);
        var ca = await SignedAsync(env, d.T, "CA", clientId: d.T.Client1);
        var created = await (await ca.Api.PostAsync($"/api/v1/cliente/encomendas/{d.Shipment}/correcoes-de-endereco",
            new { address = Address(), reason = "Número informado errado" })).JsonAsync(HttpStatusCode.Created);
        Assert.Equal("pending", (string?)created["status"]);
        Assert.Null(created["approverId"]);
        await ca.Api.PostAsync($"/api/v1/cliente/encomendas/{d.Shipment}/correcoes-de-endereco", new { address = Address(), reason = "Outra" })
            .AssertStatusAsync(HttpStatusCode.Conflict, "REFERENCIA_DUPLICADA");
        var other = await SignedAsync(env, d.T, "CA", clientId: d.T.Client2);
        await other.Api.GetAsync($"/api/v1/cliente/encomendas/{d.Shipment}/correcoes-de-endereco").AssertStatusAsync(HttpStatusCode.NotFound);
        await other.Api.PostAsync($"/api/v1/cliente/encomendas/{d.Shipment}/correcoes-de-endereco", new { address = Address(), reason = "x" })
            .AssertStatusAsync(HttpStatusCode.NotFound);

        await using (var db = env.MigratorDb())
        {
            var incident = await db.Incidents.SingleAsync(i => i.ShipmentId == d.Shipment);
            Assert.Equal(IncidentService.CorrectionReason, incident.ReasonCode);
        }
        var cid = Id(created);
        // Volume com o entregador: aprovação aguarda o retorno (409).
        var admin = await d.Os.GetJsonAsync($"/api/v1/admin/ocorrencias?status=active");
        var incidentDetail = await d.Os.GetJsonAsync($"/api/v1/admin/ocorrencias/{(string)admin["items"]![0]!["id"]!}");
        var pending = incidentDetail["pendingCorrection"]!;
        Assert.Equal(cid.ToString(), (string?)pending["id"]);
        await d.Os.PostAsync($"/api/v1/admin/correcoes-de-endereco/{cid}/decidir", new { decision = "approve", reason = "Confirmado", repriceAcknowledged = true },
            ifMatch: Tag(pending)).AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");
        await ToDepotAsync(env, d, d.Volumes);
        // Sem ciência do recálculo → 422; operador sem permissão de decisão → 403.
        await d.Os.PostAsync($"/api/v1/admin/correcoes-de-endereco/{cid}/decidir", new { decision = "approve", reason = "Confirmado" }, ifMatch: Tag(pending))
            .AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        var op = await SignedAsync(env, d.T, "OP", [d.T.BranchA]);
        await op.Api.PostAsync($"/api/v1/admin/correcoes-de-endereco/{cid}/decidir", new { decision = "approve", reason = "x", repriceAcknowledged = true },
            ifMatch: Tag(pending)).AssertStatusAsync(HttpStatusCode.Forbidden);
        var approved = await PostVersionedAsync(d.Os, $"/api/v1/admin/correcoes-de-endereco/{cid}/decidir",
            new { decision = "approve", reason = "Confirmado com o cliente", repriceAcknowledged = true }, pending);
        Assert.Equal("approved", (string?)approved["status"]);
        Assert.Equal("Rua Nova Fictícia", (string?)approved["proposedAddress"]!["street"]);
        Assert.NotEqual("Rua Nova Fictícia", (string?)approved["oldAddress"]!["street"]);
        var shipment = await d.Os.GetJsonAsync($"/api/v1/admin/encomendas/{d.Shipment}");
        Assert.Equal("Rua Nova Fictícia", (string?)shipment["destination"]!["address"]!["street"]);

        var mine = await ca.Api.GetJsonAsync($"/api/v1/cliente/encomendas/{d.Shipment}/correcoes-de-endereco");
        Assert.Equal(1, (long)mine["total"]!);
        Assert.Equal("approved", (string?)mine["items"]![0]!["status"]);
        Assert.Null(mine["items"]![0]!["approverId"]);
        Assert.DoesNotContain(d.OsMembership.ToString(), mine.ToJsonString());
    }

    /// <summary>
    /// TE-19-01: reentrega solicitada pelo cliente após insucesso e retorno ao depósito é aprovada com nova janela, sem
    /// novo código de rastreio; duas aprovações concorrentes não reservam duas reentregas.
    /// </summary>
    [Fact]
    public async Task TE_19_01_redelivery_after_failure_with_new_window()
    {
        var d = await DeliveryScenarioAsync(env, volumes: 1);
        var ca = await SignedAsync(env, d.T, "CA", clientId: d.T.Client1);
        var body = new { shipmentId = d.Shipment, volumeIds = d.Volumes, reason = "Estarei em casa amanhã", window = (object?)null };
        // Sem insucesso anterior → 422.
        await ca.Api.PostAsync("/api/v1/cliente/reentregas", body).AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        await FailAsync(d.Os, d, FailBody(d, d.Volumes, env.Clock.GetUtcNow().AddMinutes(-20)));
        await ToDepotAsync(env, d, d.Volumes);
        var trackingBefore = (string?)(await DeliveryAsync(d.Os, d.Shipment))["trackingCode"];

        var created = await (await ca.Api.PostAsync("/api/v1/cliente/reentregas",
            new { shipmentId = d.Shipment, volumeIds = Array.Empty<Guid>(), reason = "Estarei em casa amanhã", window = (object?)null })).JsonAsync(HttpStatusCode.Created);
        Assert.Equal(1, (int)created["counts"]!["pending"]!);
        Assert.Equal("requested", (string?)created["status"]);
        Assert.Equal("redelivery", (string?)created["kind"]);
        await ca.Api.PostAsync("/api/v1/cliente/reentregas", body).AssertStatusAsync(HttpStatusCode.Conflict, "REFERENCIA_DUPLICADA");
        var cl = await SignedAsync(env, d.T, "CL", clientId: d.T.Client1);
        await cl.Api.PostAsync("/api/v1/cliente/reentregas", body).AssertStatusAsync(HttpStatusCode.Forbidden);
        Assert.Equal(1, (long)(await cl.Api.GetJsonAsync("/api/v1/cliente/reversa"))["total"]!);

        var current = await d.Os.GetJsonAsync($"/api/v1/admin/reversa/{Id(created)}");
        var now = env.Clock.GetUtcNow();
        var start = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, TimeSpan.Zero).AddDays(1);
        var decision = new { decision = "approve", reason = "Nova janela combinada", window = Win(start, 4), attemptsGranted = 1 };
        var calls = await Task.WhenAll(
            d.Os.PostAsync($"/api/v1/admin/reversa/{Id(created)}/decidir", decision, ifMatch: Tag(current)),
            d.Os.PostAsync($"/api/v1/admin/reversa/{Id(created)}/decidir", decision, ifMatch: Tag(current)));
        Assert.Equal(1, calls.Count(c => c.StatusCode == HttpStatusCode.OK));
        Assert.Contains(calls, c => c.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict);
        var approved = await d.Os.GetJsonAsync($"/api/v1/admin/reversa/{Id(created)}");
        Assert.Equal("scheduled", (string?)approved["status"]);
        Assert.Equal(1, (int)approved["attemptsGranted"]!);
        var after = await DeliveryAsync(d.Os, d.Shipment);
        Assert.Equal(trackingBefore, (string?)after["trackingCode"]);
        Assert.Equal(4, (int)after["attemptLimit"]!);
        // Prazo original preservado; janela de entrega segue a reentrega.
        Assert.Equal(start, DateTimeOffset.Parse((string)after["window"]!["startAt"]!));
        var mine = await ca.Api.GetJsonAsync($"/api/v1/cliente/reversa/{Id(created)}");
        Assert.Equal("scheduled", (string?)mine["status"]);
        Assert.Contains(mine["timeline"]!.AsArray(), e => (string?)e!["label"] == "Reentrega aprovada");
        Assert.Null(mine["decisionBy"]);

        await using var db = env.MigratorDb();
        Assert.Equal(1, await db.ReverseCases.CountAsync(c => c.ShipmentId == d.Shipment));
        Assert.Equal(1, await db.Audit.CountAsync(a => a.Action == "reversa.decide" && a.ResourceId == Id(created)));
    }

    /// <summary>
    /// TE-19-02: devolução de um volume exige posse e comprovante de devolução; o segundo permanece pendente. Perda só
    /// encerra após evidência e aprovação por outro supervisor. Compensação de devolução volta a posse ao portador.
    /// </summary>
    [Fact]
    public async Task TE_19_02_partial_return_and_loss_with_second_approver()
    {
        var d = await DeliveryScenarioAsync(env);
        var request = new
        {
            shipmentId = d.Shipment, volumeIds = d.Volumes, reason = "Recusa do destinatário",
            destination = new { name = "Remetente Fictício", phone = "+5511912345678", email = "remetente@exemplo.test", address = Address("Rua do Remetente") },
        };
        var created = await (await d.Os.PostAsync("/api/v1/admin/devolucoes", request)).JsonAsync(HttpStatusCode.Created);
        var current = await d.Os.GetJsonAsync($"/api/v1/admin/reversa/{Id(created)}");
        var approved = await PostVersionedAsync(d.Os, $"/api/v1/admin/reversa/{Id(created)}/decidir", new { decision = "approve", reason = "Autorizada pelo cliente" }, current);
        Assert.Equal("approved", (string?)approved["status"]);
        // Comprovante de entrega não serve à devolução; volume fora da posse do portador → 422.
        var wrong = await ValidProofAsync(env, d);
        var at = env.Clock.GetUtcNow().AddMinutes(-5);
        await d.Os.PostAsync($"/api/v1/admin/devolucoes/{Id(created)}/confirmar", new { volumeIds = new[] { d.Volumes[0] }, proofId = Id(wrong), occurredAt = at },
            ifMatch: Tag(approved)).AssertStatusAsync((HttpStatusCode)422, "PROVA_OBRIGATORIA");
        var returnProof = await ValidProofAsync(env, d, kind: "return");
        var confirmed = await PostVersionedAsync(d.Os, $"/api/v1/admin/devolucoes/{Id(created)}/confirmar",
            new { volumeIds = new[] { d.Volumes[0] }, proofId = Id(returnProof), occurredAt = at }, approved);
        Assert.Equal("partial", (string?)confirmed["status"]);
        Assert.Equal(1, (int)confirmed["counts"]!["resolved"]!);
        Assert.Equal(1, (int)confirmed["counts"]!["pending"]!);
        Assert.Equal("returned", await VolumeStateAsync(env, d.Volumes[0]));
        Assert.Equal("with-courier", await VolumeStateAsync(env, d.Volumes[1]));

        // Perda do segundo volume: proposta com evidência; aprovação pelo mesmo ator → 422; outro supervisor encerra.
        var evidence = await FileAsync(env, d.T, d.OsMembership, "custody");
        var proposed = await PostVersionedAsync(d.Os, $"/api/v1/admin/reversa/{Id(created)}/registrar-perda",
            new { volumeIds = new[] { d.Volumes[1] }, evidenceId = evidence, reason = "Volume extraviado na rota", stage = "propose" }, confirmed);
        Assert.Equal("with-courier", await VolumeStateAsync(env, d.Volumes[1]));
        await d.Os.PostAsync($"/api/v1/admin/reversa/{Id(created)}/registrar-perda",
            new { volumeIds = new[] { d.Volumes[1] }, evidenceId = evidence, reason = "Aprovo", stage = "approve" }, ifMatch: Tag(proposed))
            .AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        var os2 = await SignedAsync(env, d.T, "OS", allBranches: true);
        var lost = await PostVersionedAsync(os2.Api, $"/api/v1/admin/reversa/{Id(created)}/registrar-perda",
            new { volumeIds = new[] { d.Volumes[1] }, evidenceId = evidence, reason = "Extravio confirmado", stage = "approve" }, proposed);
        Assert.Equal("completed", (string?)lost["status"]);
        Assert.Equal("lost", await VolumeStateAsync(env, d.Volumes[1]));
        var shipment = await DeliveryAsync(d.Os, d.Shipment);
        Assert.Equal("closed-partially", (string?)shipment["trackingState"]);

        await using (var db = env.MigratorDb())
        {
            Assert.Equal(1, (await OutboxPayloadsAsync(env, ExecutionEvents.Loss, Id(created))).Count(p => p.Contains("approved")));
            Assert.Equal(1, (await OutboxPayloadsAsync(env, ExecutionEvents.ShipmentClosed, d.Shipment)).Count(p => p.Contains("mixed")));
            Assert.Equal("completed", await db.SlaClocks.Where(c => c.ShipmentId == d.Shipment).Select(c => c.Status).SingleAsync());
        }

        // Compensação de devolução indevida (supervisor): posse volta ao portador; comprovante invalidado.
        var ev2 = await FileAsync(env, d.T, d.OsMembership, "custody");
        var compensated = await PostVersionedAsync(d.Os, $"/api/v1/admin/devolucoes/{Id(created)}/compensar",
            new { volumeIds = new[] { d.Volumes[0] }, occurredAt = env.Clock.GetUtcNow().AddMinutes(-1), evidenceId = ev2, reason = "Devolução registrada por engano" },
            lost);
        Assert.Equal("partial", (string?)compensated["status"]);
        Assert.Equal("with-courier", await VolumeStateAsync(env, d.Volumes[0]));
        Assert.Equal("invalidated", (string?)(await d.Os.GetJsonAsync($"/api/v1/admin/comprovantes/{Id(returnProof)}"))["status"]);
        Assert.Equal("active", (await env.MigratorDb().SlaClocks.Where(c => c.ShipmentId == d.Shipment).Select(c => c.Status).SingleAsync()));
    }

    /// <summary>Perda em tratativa própria (EP-19-13), cancelamento antes de movimento e isolamento.</summary>
    [Fact]
    public async Task Own_loss_case_cancel_and_scope()
    {
        var d = await DeliveryScenarioAsync(env, volumes: 1);
        var evidence = await FileAsync(env, d.T, d.OsMembership, "custody");
        var op = await SignedAsync(env, d.T, "OP", [d.T.BranchA]);
        await op.Api.PostAsync("/api/v1/admin/perdas", new { shipmentId = d.Shipment, volumeIds = d.Volumes, evidenceId = evidence, reason = "x" })
            .AssertStatusAsync(HttpStatusCode.Forbidden);
        var loss = await (await d.Os.PostAsync("/api/v1/admin/perdas", new { shipmentId = d.Shipment, volumeIds = d.Volumes, evidenceId = evidence, reason = "Avaria irrecuperável" }))
            .JsonAsync(HttpStatusCode.Created);
        Assert.Equal("loss", (string?)loss["kind"]);
        var detail = await d.Os.GetJsonAsync($"/api/v1/admin/reversa/{Id(loss)}");
        Assert.Equal(d.OsMembership.ToString(), (string?)detail["lossProposedBy"]);
        var osB = await SignedAsync(env, d.T, "OS", [d.T.BranchB]);
        await osB.Api.GetAsync($"/api/v1/admin/reversa/{Id(loss)}").AssertStatusAsync(HttpStatusCode.NotFound);
        var canceled = await PostVersionedAsync(d.Os, $"/api/v1/admin/reversa/{Id(loss)}/cancelar", new { reason = "Volume localizado" }, detail);
        Assert.Equal("canceled", (string?)canceled["status"]);
        Assert.Equal("with-courier", await VolumeStateAsync(env, d.Volumes[0]));
        // Volume liberado: nova tratativa é aceita.
        var ev2 = await FileAsync(env, d.T, d.OsMembership, "custody");
        await (await d.Os.PostAsync("/api/v1/admin/perdas", new { shipmentId = d.Shipment, volumeIds = d.Volumes, evidenceId = ev2, reason = "Nova avaliação" }))
            .JsonAsync(HttpStatusCode.Created);
        var fi = await SignedAsync(env, d.T, "FI", allBranches: true);
        Assert.Equal(2, (long)(await fi.Api.GetJsonAsync($"/api/v1/admin/reversa?kind=loss"))["total"]!);
    }

    /// <summary>M24: recebedor do comprovante localizado pelo contato do destinatário, mesmo após anonimizar o pedido; retenção das imagens.</summary>
    [Fact]
    public async Task Privacy_and_retention_of_proofs()
    {
        var s = await LogiFlow.Tests.Integration.Operacao.OperacaoTestKit.ScenarioAsync(env);
        await ReasonsAsync(s.Os.Api);
        var email = $"destino.{Guid.NewGuid():N}@exemplo.test";
        var body = ShipmentBody(s.Service, $"PRIV-{Guid.NewGuid():N}"[..14], 1, clientId: s.T.Client1, branchId: s.T.BranchA);
        var json = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(body, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)))!;
        json["destination"]!["email"] = email;
        var created = await CreateShipmentAsync(s.Os.Api, json);
        var accepted = await AcceptAsync(s.Os.Api, Id(created));
        var file = await FileAsync(env, s.T, s.Os.Membership);
        var draft = await (await s.Os.Api.PostAsync("/api/v1/admin/comprovantes", ProofBody(Id(accepted), file, env.Clock.GetUtcNow().AddMinutes(-1))))
            .JsonAsync(HttpStatusCode.Created);

        var subject = new PrivacySubject(s.T.TenantId, s.T.Client1, Guid.NewGuid(), email);
        var (items, anonymized) = await AsSystemAsync(env, s.T, async (sp, db) =>
        {
            var source = sp.GetServices<IPersonalDataSource>().OfType<EntregasPrivacy>().Single();
            var found = await source.ExtractAsync(db, subject, default);
            // A fonte do pedido (PK-04) anonimiza antes; o comprovante continua localizável pelas chaves derivadas.
            foreach (var other in sp.GetServices<IPersonalDataSource>().Where(x => x.Category.StartsWith("operacao", StringComparison.Ordinal)))
                await other.AnonymizeAsync(db, subject, default);
            return (found, await source.AnonymizeAsync(db, subject, default));
        });
        Assert.Contains(items, i => i.Field == "recebedor" && i.Value == "Recebedora Fictícia");
        Assert.Equal(1, anonymized);
        Assert.Equal("Recebedor anonimizado", (string?)(await s.Os.Api.GetJsonAsync($"/api/v1/admin/comprovantes/{Id(draft)}"))["receiverName"]);

        var policy = env.Factory.Services.GetServices<IRetentionPolicy>().OfType<ProofFileRetention>().Single();
        Assert.Equal(90, policy.DefaultDays);
        var due = await AsSystemAsync(env, s.T, async (_, db) =>
            await policy.DueAsync(db, s.T.TenantId, env.Clock.GetUtcNow(), env.Clock.GetUtcNow().AddDays(1), 100, default));
        Assert.Contains(due, c => c.Id == Id(draft));
    }
}
