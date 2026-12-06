using System.Net;
using LogiFlow.Api.Modules.Entregas;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;
using static LogiFlow.Tests.Integration.Entregas.EntregasTestKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;

namespace LogiFlow.Tests.Integration.Entregas;

/// <summary>M16 · entregas e tentativas (EP-16-01..07, TE-16-01, TE-16-02) e M18 · comprovantes (TE-18-01, TE-18-02).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class EntregasTests(TestEnvironment env)
{
    /// <summary>
    /// TE-16-01: baixa de um de dois volumes com evidência limpa; só o volume informado fica entregue. Sem comprovante
    /// exigido, com comprovante em rascunho ou fora da posse do entregador nenhum efeito é persistido.
    /// </summary>
    [Fact]
    public async Task TE_16_01_partial_delivery_with_valid_proof_and_possession()
    {
        var d = await DeliveryScenarioAsync(env);
        var at = env.Clock.GetUtcNow().AddMinutes(-5);
        var current = await DeliveryAsync(d.Os, d.Shipment);
        Assert.True((bool)current["directAllowed"]!);
        Assert.Equal(3, (int)current["attemptLimit"]!);
        Assert.Contains("signature", current["requiredProofKinds"]!.AsArray().Select(x => (string?)x));

        // Sem If-Match → 428; sem comprovante → 422 PROVA_OBRIGATORIA.
        await d.Os.PostAsync($"/api/v1/admin/entregas/{d.Shipment}/concluir", FinishBody(d, [d.Volumes[0]], null, at))
            .AssertStatusAsync(HttpStatusCode.PreconditionRequired);
        await d.Os.PostAsync($"/api/v1/admin/entregas/{d.Shipment}/concluir", FinishBody(d, [d.Volumes[0]], null, at), ifMatch: Tag(current))
            .AssertStatusAsync((HttpStatusCode)422, "PROVA_OBRIGATORIA");
        // Comprovante em rascunho (não validado) → 422.
        var file = await FileAsync(env, d.T, d.OsMembership);
        var draft = await (await d.Os.PostAsync("/api/v1/admin/comprovantes", ProofBody(d.Shipment, file, at))).JsonAsync(HttpStatusCode.Created);
        await d.Os.PostAsync($"/api/v1/admin/entregas/{d.Shipment}/concluir", FinishBody(d, [d.Volumes[0]], Id(draft), at), ifMatch: Tag(current))
            .AssertStatusAsync((HttpStatusCode)422, "PROVA_OBRIGATORIA");
        var proof = await (await d.Os.PostAsync($"/api/v1/admin/comprovantes/{Id(draft)}/validar", new { }, ifMatch: Tag(draft))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("validated", (string?)proof["status"]);
        // Validar não altera a posse (TE-18-01).
        Assert.Equal("with-courier", await VolumeStateAsync(env, d.Volumes[0]));
        // Outro entregador sem a posse → 422 REGRA_VIOLADA.
        var (other, _) = await FleetAsync(env, d.Os, d.T.BranchA, "2");
        await d.Os.PostAsync($"/api/v1/admin/entregas/{d.Shipment}/concluir", FinishBody(d, [d.Volumes[0]], Id(proof), at, courier: other), ifMatch: Tag(current))
            .AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        // Operador sem parada em execução não faz entrega direta (supervisor).
        var op = await SignedAsync(env, d.T, "OP", [d.T.BranchA]);
        await op.Api.PostAsync($"/api/v1/admin/entregas/{d.Shipment}/concluir", FinishBody(d, [d.Volumes[0]], Id(proof), at), ifMatch: Tag(current))
            .AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        Assert.Equal(0, await AttemptRowsAsync(env, d.Shipment));

        var done = await FinishAsync(d.Os, d, FinishBody(d, [d.Volumes[0]], Id(proof), at));
        Assert.Equal("in-operation", (string?)done["trackingState"]);
        Assert.Equal(1, (int)done["counts"]!["delivered"]!);
        Assert.Equal(1, (int)done["attempts"]!);
        Assert.Equal("delivered", await VolumeStateAsync(env, d.Volumes[0]));
        Assert.Equal("with-courier", await VolumeStateAsync(env, d.Volumes[1]));
        var linked = await d.Os.GetJsonAsync($"/api/v1/admin/comprovantes/{Id(proof)}");
        Assert.Equal("linked", (string?)linked["status"]);
        // Comprovante já vinculado não serve a outro resultado.
        await d.Os.PostAsync($"/api/v1/admin/entregas/{d.Shipment}/concluir", FinishBody(d, [d.Volumes[1]], Id(proof), at), ifMatch: Tag(done))
            .AssertStatusAsync((HttpStatusCode)422, "PROVA_OBRIGATORIA");

        var history = await d.Os.GetJsonAsync($"/api/v1/admin/entregas/{d.Shipment}/tentativas");
        var attempt = history["items"]![0]!;
        Assert.Equal("success", (string?)attempt["outcome"]);
        Assert.True((bool)attempt["direct"]!);
        Assert.Equal(d.Volumes[0].ToString(), (string?)attempt["volumeIds"]![0]);

        await using var db = env.MigratorDb();
        Assert.Equal(1, await db.Outbox.CountAsync(o => o.EventType == ExecutionEvents.Attempt && o.AggregateId == Id(attempt)));
        Assert.Equal(1, await db.Audit.CountAsync(a => a.Action == "entregas.finish" && a.ResourceId == Id(attempt)));
        Assert.Equal(1, await db.Movements.CountAsync(m => m.VolumeId == d.Volumes[0] && m.Action == "delivery"));

        // Segundo volume entregue: encomenda encerrada, relógio concluído e desfecho terminal publicado.
        var proof2 = await ValidProofAsync(env, d);
        var all = await FinishAsync(d.Os, d, FinishBody(d, [d.Volumes[1]], Id(proof2), at.AddMinutes(1)));
        Assert.Equal("delivered", (string?)all["trackingState"]);
        Assert.Equal(1, await db.Outbox.CountAsync(o => o.EventType == ExecutionEvents.ShipmentClosed && o.AggregateId == d.Shipment));
        Assert.Equal("completed", await db.SlaClocks.Where(c => c.ShipmentId == d.Shipment).Select(c => c.Status).SingleAsync());
        // Encomenda encerrada não recebe novo resultado.
        await d.Os.PostAsync($"/api/v1/admin/entregas/{d.Shipment}/tentativas", FailBody(d, [d.Volumes[1]], at), ifMatch: Tag(all))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");
    }

    /// <summary>
    /// TE-16-02: mesma Idempotency-Key gera um evento; no limite, nova tentativa falha até decisão autorizada; compensação
    /// bloqueia com tratativa incompatível; ocorrência aberta/atualizada pelo insucesso; evidência exigida pelo motivo.
    /// </summary>
    [Fact]
    public async Task TE_16_02_failures_idempotency_limit_and_incident()
    {
        var d = await DeliveryScenarioAsync(env);
        var at = env.Clock.GetUtcNow().AddMinutes(-30);
        var key = Guid.NewGuid();
        var first = await FailAsync(d.Os, d, FailBody(d, d.Volumes, at), key: key);
        Assert.Equal("failure", (string?)first["outcome"]);
        // Repetição com a mesma chave devolve o mesmo resultado (a versão enviada é a original).
        var replay = await (await d.Os.PostAsync($"/api/v1/admin/entregas/{d.Shipment}/tentativas", FailBody(d, d.Volumes, at), key: key,
            ifMatch: $"\"v{(long)(await DeliveryAsync(d.Os, d.Shipment))["version"]! - 1}\"")).JsonAsync(HttpStatusCode.Created);
        Assert.Equal(Id(first), Id(replay));
        Assert.Equal(1, await AttemptRowsAsync(env, d.Shipment));
        // Insucesso não altera posse e abre ocorrência (atualizada na repetição do motivo).
        Assert.Equal("with-courier", await VolumeStateAsync(env, d.Volumes[0]));
        await FailAsync(d.Os, d, FailBody(d, d.Volumes, at.AddMinutes(5)));
        await using (var db = env.MigratorDb())
        {
            Assert.Equal(1, await db.Incidents.CountAsync(i => i.ShipmentId == d.Shipment && i.ReasonCode == "AUSENTE"));
            Assert.Equal(1, await db.Outbox.CountAsync(o => o.EventType == ExecutionEvents.Attempt && o.AggregateId == Id(first)));
        }
        // Motivo que exige evidência sem anexo → 400; motivo de custódia não serve à tentativa → 400.
        await d.Os.PostAsync($"/api/v1/admin/entregas/{d.Shipment}/tentativas", FailBody(d, d.Volumes, at, "AVARIA"),
            ifMatch: Tag(await DeliveryAsync(d.Os, d.Shipment))).AssertStatusAsync(HttpStatusCode.BadRequest);
        await FailAsync(d.Os, d, FailBody(d, [d.Volumes[0]], at.AddMinutes(10), "RECUSA"));
        // Limite do serviço (3) atingido: nova tentativa e entrega → 422 LIMITE_TENTATIVAS.
        await d.Os.PostAsync($"/api/v1/admin/entregas/{d.Shipment}/tentativas", FailBody(d, d.Volumes, at.AddMinutes(15)),
            ifMatch: Tag(await DeliveryAsync(d.Os, d.Shipment))).AssertStatusAsync((HttpStatusCode)422, "LIMITE_TENTATIVAS");
        var proof = await ValidProofAsync(env, d);
        await d.Os.PostAsync($"/api/v1/admin/entregas/{d.Shipment}/concluir", FinishBody(d, [d.Volumes[0]], Id(proof), at.AddMinutes(16)),
            ifMatch: Tag(await DeliveryAsync(d.Os, d.Shipment))).AssertStatusAsync((HttpStatusCode)422, "LIMITE_TENTATIVAS");

        // Decisão autorizada: reentrega aprovada com uma tentativa adicional (D02) libera a entrega.
        var redelivery = await (await d.Os.PostAsync("/api/v1/admin/reentregas", new { shipmentId = d.Shipment, volumeIds = d.Volumes, reason = "Cliente pediu nova visita" }))
            .JsonAsync(HttpStatusCode.Created);
        await d.Os.PostAsync($"/api/v1/admin/reversa/{Id(redelivery)}/decidir", new { decision = "approve", reason = "Nova visita", attemptsGranted = 2 },
            ifMatch: Tag(redelivery)).AssertStatusAsync(HttpStatusCode.BadRequest);
        await (await d.Os.PostAsync($"/api/v1/admin/reversa/{Id(redelivery)}/decidir", new { decision = "approve", reason = "Nova visita", attemptsGranted = 1, extraCharge = "15.00" },
            ifMatch: Tag(redelivery))).JsonAsync(HttpStatusCode.OK);
        var done = await FinishAsync(d.Os, d, FinishBody(d, [d.Volumes[0]], Id(proof), at.AddMinutes(20)));
        Assert.Equal(1, (int)done["counts"]!["delivered"]!);
        var detail = await d.Os.GetJsonAsync($"/api/v1/admin/reversa/{Id(redelivery)}");
        Assert.Equal("partial", (string?)detail["status"]);
        Assert.Equal("15", (string?)detail["extraCharge"]);

        // Compensação bloqueada por tratativa de devolução ativa sobre o volume (ajuste prévio).
        var attempts = await d.Os.GetJsonAsync($"/api/v1/admin/entregas/{d.Shipment}/tentativas");
        var failure = attempts["items"]!.AsArray().First(a => (string?)a!["outcome"] == "failure" && a["volumeIds"]!.AsArray().Count == 2)!;
        var cancel = await (await d.Os.PostAsync($"/api/v1/admin/reversa/{Id(redelivery)}/cancelar", new { reason = "Teste" }, ifMatch: Tag(detail)))
            .JsonAsync(HttpStatusCode.Conflict);
        Assert.Equal("ESTADO_INVALIDO", (string?)cancel["code"]);
        await using (var db = env.MigratorDb())
        {
            Assert.Equal(1, (await OutboxPayloadsAsync(env, ExecutionEvents.Reverse, Id(redelivery))).Count(p => p.Contains("approve")));
        }
        var evidence = await FileAsync(env, d.T, d.OsMembership, "incident");
        var compensated = await (await d.Os.PostAsync($"/api/v1/admin/entregas/{d.Shipment}/tentativas/{Id(failure)}/compensar",
            new { volumeIds = new[] { d.Volumes[1] }, occurredAt = at.AddMinutes(25), evidenceId = evidence, reason = "Tentativa registrada por engano" },
            ifMatch: Tag(await DeliveryAsync(d.Os, d.Shipment)))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("reversal", (string?)compensated["outcome"]);
        Assert.Equal(Id(failure).ToString(), (string?)compensated["reversesId"]);
        // Operador não compensa (supervisor).
        var op = await SignedAsync(env, d.T, "OP", [d.T.BranchA]);
        await op.Api.PostAsync($"/api/v1/admin/entregas/{d.Shipment}/tentativas/{Id(failure)}/compensar",
            new { volumeIds = new[] { d.Volumes[0] }, occurredAt = at.AddMinutes(25), evidenceId = evidence, reason = "x" },
            ifMatch: Tag(await DeliveryAsync(d.Os, d.Shipment))).AssertStatusAsync(HttpStatusCode.Forbidden);
    }

    /// <summary>
    /// RN-16-03: compensação de sucesso pelo supervisor reabre o volume por lançamento compensatório (M12), invalida e
    /// despublica o comprovante (cliente deixa de baixar), reabre o relógio e não pode ser repetida.
    /// </summary>
    [Fact]
    public async Task Success_compensation_reopens_custody_and_revokes_published_proof()
    {
        var d = await DeliveryScenarioAsync(env, volumes: 1);
        var at = env.Clock.GetUtcNow().AddMinutes(-20);
        var proof = await ValidProofAsync(env, d);
        await FinishAsync(d.Os, d, FinishBody(d, d.Volumes, Id(proof), at));
        var linked = await d.Os.GetJsonAsync($"/api/v1/admin/comprovantes/{Id(proof)}");
        var published = await (await d.Os.PostAsync($"/api/v1/admin/comprovantes/{Id(proof)}/publicar", new { }, ifMatch: Tag(linked))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("published", (string?)published["status"]);

        // TE-18-02: cliente do vínculo baixa o PDF publicado; outro cliente → 404; interno exige permissão.
        var ca = await SignedAsync(env, d.T, "CA", clientId: d.T.Client1);
        var pdf = await ca.Api.GetAsync($"/api/v1/cliente/comprovantes/{Id(proof)}/arquivo");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        var bytes = await pdf.Content.ReadAsByteArrayAsync();
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        var mine = await ca.Api.GetJsonAsync("/api/v1/cliente/comprovantes");
        Assert.Equal(1, (long)mine["total"]!);
        Assert.Null(mine["items"]![0]!["internalNotes"]);
        var other = await SignedAsync(env, d.T, "CA", clientId: d.T.Client2);
        await other.Api.GetAsync($"/api/v1/cliente/comprovantes/{Id(proof)}/arquivo").AssertStatusAsync(HttpStatusCode.NotFound);
        await d.Os.GetAsync($"/api/v1/admin/comprovantes/{Id(proof)}/arquivo").AssertStatusAsync(HttpStatusCode.OK);

        var attempt = (await d.Os.GetJsonAsync($"/api/v1/admin/entregas/{d.Shipment}/tentativas"))["items"]![0]!;
        var evidence = await FileAsync(env, d.T, d.OsMembership, "incident");
        var body = new { volumeIds = d.Volumes.ToArray(), occurredAt = at.AddMinutes(5), evidenceId = evidence, reason = "Baixa no volume errado" };
        var reversal = await (await d.Os.PostAsync($"/api/v1/admin/entregas/{d.Shipment}/tentativas/{Id(attempt)}/compensar", body,
            ifMatch: Tag(await DeliveryAsync(d.Os, d.Shipment)))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("reversal", (string?)reversal["outcome"]);
        Assert.Equal("with-courier", await VolumeStateAsync(env, d.Volumes[0]));
        var after = await DeliveryAsync(d.Os, d.Shipment);
        Assert.Equal("in-operation", (string?)after["trackingState"]);
        Assert.Equal(0, (int)after["attempts"]!);
        Assert.Equal("invalidated", (string?)(await d.Os.GetJsonAsync($"/api/v1/admin/comprovantes/{Id(proof)}"))["status"]);
        await ca.Api.GetAsync($"/api/v1/cliente/comprovantes/{Id(proof)}/arquivo").AssertStatusAsync(HttpStatusCode.NotFound);
        var evidence2 = await FileAsync(env, d.T, d.OsMembership, "incident");
        await d.Os.PostAsync($"/api/v1/admin/entregas/{d.Shipment}/tentativas/{Id(attempt)}/compensar", body with { evidenceId = evidence2 },
            ifMatch: Tag(after)).AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");

        await using var db = env.MigratorDb();
        Assert.Equal("active", await db.SlaClocks.Where(c => c.ShipmentId == d.Shipment).Select(c => c.Status).SingleAsync());
        Assert.Equal(1, await db.Movements.CountAsync(m => m.VolumeId == d.Volumes[0] && m.ReversesId != null));
        Assert.Equal(1, await db.Audit.CountAsync(a => a.Action == "entregas.reverse" && a.ResourceId == Id(attempt)));
        Assert.Equal(1, await db.Audit.CountAsync(a => a.Action == "comprovantes.download-client" && a.ResourceId == Id(proof)));
        // Publicação ao cliente com restrição de contato segue o padrão do M24 (aviso só administrativo): evento existe.
        Assert.True(await db.Outbox.AnyAsync(o => o.EventType == "entrega.evento" && o.AggregateId == d.Shipment));
    }

    /// <summary>TE-18-01: anexo em quarentena não serve como prova; método fora do serviço → 422; substituição coordenada.</summary>
    [Fact]
    public async Task TE_18_01_quarantined_file_and_replacement()
    {
        var d = await DeliveryScenarioAsync(env, volumes: 1);
        var at = env.Clock.GetUtcNow().AddMinutes(-10);
        var pending = await FileAsync(env, d.T, d.OsMembership, state: "quarantined");
        var draft = await (await d.Os.PostAsync("/api/v1/admin/comprovantes", ProofBody(d.Shipment, pending, at))).JsonAsync(HttpStatusCode.Created);
        await d.Os.PostAsync($"/api/v1/admin/comprovantes/{Id(draft)}/validar", new { }, ifMatch: Tag(draft))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ARQUIVO_PENDENTE");
        // Método não aceito pelo serviço (assinatura) → 422.
        var pdfFile = await FileAsync(env, d.T, d.OsMembership, mime: "application/pdf");
        var doc = await (await d.Os.PostAsync("/api/v1/admin/comprovantes", ProofBody(d.Shipment, pdfFile, at, method: "document"))).JsonAsync(HttpStatusCode.Created);
        await d.Os.PostAsync($"/api/v1/admin/comprovantes/{Id(doc)}/validar", new { }, ifMatch: Tag(doc))
            .AssertStatusAsync((HttpStatusCode)422, "PROVA_OBRIGATORIA");
        // Arquivo de outro usuário não pode ser anexado; o mesmo arquivo não serve a duas provas.
        var stranger = await FileAsync(env, d.T, Guid.Empty == d.OsMembership ? Guid.NewGuid() : (await SignedAsync(env, d.T, "OP", [d.T.BranchA])).Membership);
        await d.Os.PostAsync("/api/v1/admin/comprovantes", ProofBody(d.Shipment, stranger, at)).AssertStatusAsync(HttpStatusCode.BadRequest);
        await d.Os.PostAsync("/api/v1/admin/comprovantes", ProofBody(d.Shipment, pending, at)).AssertStatusAsync(HttpStatusCode.Conflict);

        // Invalidação antes do vínculo exige motivo; vinculada só por substituição.
        var invalid = await (await d.Os.PostAsync($"/api/v1/admin/comprovantes/{Id(draft)}/invalidar", new { reason = "Foto ilegível" }, ifMatch: Tag(draft)))
            .JsonAsync(HttpStatusCode.OK);
        Assert.Equal("invalidated", (string?)invalid["status"]);
        var proof = await ValidProofAsync(env, d);
        await FinishAsync(d.Os, d, FinishBody(d, d.Volumes, Id(proof), at));
        var linked = await d.Os.GetJsonAsync($"/api/v1/admin/comprovantes/{Id(proof)}");
        await d.Os.PostAsync($"/api/v1/admin/comprovantes/{Id(proof)}/invalidar", new { reason = "x" }, ifMatch: Tag(linked))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");
        var replacement = await ValidProofAsync(env, d);
        Assert.Equal(4, (int)replacement["revision"]!);
        var old = await (await d.Os.PostAsync($"/api/v1/admin/comprovantes/{Id(proof)}/substituir", new { newProofId = Id(replacement), reason = "Assinatura melhor" },
            ifMatch: Tag(linked))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("invalidated", (string?)old["status"]);
        Assert.Equal(Id(replacement).ToString(), (string?)old["supersededById"]);
        var now = await d.Os.GetJsonAsync($"/api/v1/admin/comprovantes/{Id(replacement)}");
        Assert.Equal("linked", (string?)now["status"]);
        Assert.Equal(Id(replacement).ToString(), (string?)(await d.Os.GetJsonAsync($"/api/v1/admin/entregas/{d.Shipment}/tentativas"))["items"]![0]!["proofId"]);
    }

    /// <summary>Autorização negativa e isolamento por filial e tenant (EP-16, EP-18).</summary>
    [Fact]
    public async Task Authorization_and_scope_isolation()
    {
        var d = await DeliveryScenarioAsync(env, volumes: 1);
        var plB = await SignedAsync(env, d.T, "PL", [d.T.BranchB]);
        await plB.Api.GetAsync($"/api/v1/admin/entregas/{d.Shipment}").AssertStatusAsync(HttpStatusCode.NotFound);
        Assert.Equal(0, (long)(await plB.Api.GetJsonAsync("/api/v1/admin/entregas"))["total"]!);
        var pl = await SignedAsync(env, d.T, "PL", [d.T.BranchA]);
        Assert.Equal(1, (long)(await pl.Api.GetJsonAsync($"/api/v1/admin/entregas?courierId={d.Courier}"))["total"]!);
        var current = await DeliveryAsync(pl.Api, d.Shipment);
        await pl.Api.PostAsync($"/api/v1/admin/entregas/{d.Shipment}/tentativas", FailBody(d, d.Volumes, env.Clock.GetUtcNow()), ifMatch: Tag(current))
            .AssertStatusAsync(HttpStatusCode.Forbidden);
        await pl.Api.PostAsync("/api/v1/admin/comprovantes", ProofBody(d.Shipment, Guid.NewGuid(), env.Clock.GetUtcNow())).AssertStatusAsync(HttpStatusCode.Forbidden);
        var osB = await SignedAsync(env, d.T, "OS", [d.T.BranchB]);
        await osB.Api.PostAsync($"/api/v1/admin/entregas/{d.Shipment}/tentativas", FailBody(d, d.Volumes, env.Clock.GetUtcNow()), ifMatch: Tag(current))
            .AssertStatusAsync(HttpStatusCode.NotFound);
        var cl = await SignedAsync(env, d.T, "CL", clientId: d.T.Client1);
        await cl.Api.GetAsync("/api/v1/admin/entregas").AssertStatusAsync(HttpStatusCode.Forbidden);
        var otherTenant = await env.Data.TenantAsync();
        var os2 = await SignedAsync(env, otherTenant, "OS", allBranches: true);
        await os2.Api.GetAsync($"/api/v1/admin/entregas/{d.Shipment}").AssertStatusAsync(HttpStatusCode.NotFound);
        await os2.Api.GetAsync($"/api/v1/admin/entregas/{d.Shipment}/tentativas").AssertStatusAsync(HttpStatusCode.NotFound);
        // Concorrência: versão desatualizada → 412.
        await FailAsync(d.Os, d, FailBody(d, d.Volumes, env.Clock.GetUtcNow().AddMinutes(-1)));
        await d.Os.PostAsync($"/api/v1/admin/entregas/{d.Shipment}/tentativas", FailBody(d, d.Volumes, env.Clock.GetUtcNow()), ifMatch: Tag(current))
            .AssertStatusAsync(HttpStatusCode.PreconditionFailed);
    }

    /// <summary>Lote de entregas (EP-16-04): item sem posse falha sem afetar o item válido.</summary>
    [Fact]
    public async Task Delivery_batch_runs_items_independently()
    {
        var d = await DeliveryScenarioAsync(env, volumes: 1);
        var at = env.Clock.GetUtcNow().AddMinutes(-5);
        var current = await DeliveryAsync(d.Os, d.Shipment);
        var accepted = await (await d.Os.PostAsync("/api/v1/admin/entregas/lotes", new
        {
            items = new object[]
            {
                new { itemKey = Guid.NewGuid(), id = d.Shipment, version = (long)current["version"]!, action = "insucesso", payload = FailBody(d, d.Volumes, at) },
                new { itemKey = Guid.NewGuid(), id = Guid.NewGuid(), version = 1L, action = "insucesso", payload = FailBody(d, d.Volumes, at) },
            },
        })).JsonAsync(HttpStatusCode.Accepted);
        await RunJobsAsync(env);
        Assert.Equal("partial", (string?)(await JobAsync(d.Os, Id(accepted)))["status"]);
        Assert.Equal(1, await AttemptRowsAsync(env, d.Shipment));
        await d.Os.PostAsync("/api/v1/admin/entregas/lotes", new { items = new object[] { new { itemKey = Guid.NewGuid(), id = d.Shipment, version = 1L, action = "x" } } })
            .AssertStatusAsync(HttpStatusCode.BadRequest);
    }
}
