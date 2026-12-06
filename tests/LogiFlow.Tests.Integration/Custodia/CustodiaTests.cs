using System.Net;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Custodia;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;
using static LogiFlow.Tests.Integration.Custodia.CustodiaTestKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;
using static LogiFlow.Tests.Integration.Roteirizacao.RoteirizacaoTestKit;

namespace LogiFlow.Tests.Integration.Custodia;

/// <summary>M12 · custódia completa: recebimento, triagem, lote, conciliação, tratativa e compensação (EP-12-01..09).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class CustodiaTests(TestEnvironment env)
{
    private const string Base = "/api/v1/admin/custodia";

    /// <summary>
    /// TE-12-01: recebimento cria um único movimento mesmo com leitura repetida/concorrente; avaria e origem inesperada
    /// entram bloqueadas; triagem preserva o depósito; capacidade, escopo de filial e tenant isolados (NT-02).
    /// </summary>
    [Fact]
    public async Task TE_12_01_receive_once_block_disputes_sort_and_isolate()
    {
        var s = await ScenarioAsync(env);
        var t = s.T;
        var vols = await VolumesAsync(s, "CUS-1", 3);
        var op = await SignedAsync(env, t, "OP", [t.BranchA]);
        var at = env.Clock.GetUtcNow().AddMinutes(-90);

        // Recebimento e repetição com a mesma chave: mesmo movimento.
        var key = Guid.NewGuid();
        var tag = Tag(await VolumeAsync(op.Api, vols[0].Id));
        var first = await (await ReceiveAsync(op.Api, vols[0].Id, t.DepotA, at, ifMatch: tag, key: key)).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("depot-receive", (string?)first["action"]);
        Assert.Equal("depot", (string?)first["toHolder"]!["kind"]);
        Assert.Equal("none", (string?)first["fromHolder"]!["kind"]);
        var again = await (await ReceiveAsync(op.Api, vols[0].Id, t.DepotA, at, ifMatch: tag, key: key)).JsonAsync(HttpStatusCode.OK);
        Assert.Equal((string?)first["id"], (string?)again["id"]);
        // Nova leitura (outra chave, versão antiga) no mesmo depósito devolve o recebimento corrente.
        var reread = await (await ReceiveAsync(op.Api, vols[0].Id, t.DepotA, at, ifMatch: tag)).JsonAsync(HttpStatusCode.OK);
        Assert.Equal((string?)first["id"], (string?)reread["id"]);
        var view = await VolumeAsync(op.Api, vols[0].Id);
        Assert.Equal("at-depot", (string?)view["state"]);
        Assert.Equal(t.DepotA.ToString(), (string?)view["depotId"]);
        Assert.False((bool)view["blocked"]!);

        // Leituras concorrentes do mesmo volume: um único movimento.
        var tag1 = Tag(await VolumeAsync(op.Api, vols[1].Id));
        var concurrent = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => ReceiveAsync(op.Api, vols[1].Id, t.DepotA, at, ifMatch: tag1)));
        Assert.All(concurrent, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));

        // Avaria: recebido bloqueado.
        var damaged = await ReceivedAsync(op.Api, vols[2].Id, t.DepotA, at, "damaged");
        Assert.Equal("depot-receive", (string?)damaged["action"]);
        var dview = await VolumeAsync(op.Api, vols[2].Id);
        Assert.True((bool)dview["blocked"]!);
        Assert.Equal("damaged", (string?)dview["blockReason"]);

        // Origem inesperada: encomenda da filial B recebida no depósito A entra bloqueada (pendência).
        var foreign = await VolumesAsync(s, "CUS-2", 1, t.Client2, t.BranchB);
        await ReceivedAsync(s.Os.Api, foreign[0].Id, t.DepotA, at);
        var fview = await VolumeAsync(s.Os.Api, foreign[0].Id);
        Assert.True((bool)fview["blocked"]!);
        Assert.Equal("unexpected", (string?)fview["blockReason"]);

        // Triagem: muda a posição e preserva o depósito; repetir a mesma posição não move; retroativo → 400.
        var cur = await VolumeAsync(op.Api, vols[0].Id);
        var sorted = await (await op.Api.PostAsync($"{Base}/volumes/{vols[0].Id}/triar",
            new { depotId = t.DepotA, sortingLabel = "Rua 3 · Box 12", occurredAt = at.AddMinutes(5) }, ifMatch: Tag(cur))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("depot-sort", (string?)sorted["action"]);
        Assert.Equal("Rua 3 · Box 12", (string?)sorted["toHolder"]!["locationLabel"]);
        cur = await VolumeAsync(op.Api, vols[0].Id);
        Assert.Equal("Rua 3 · Box 12", (string?)cur["sortingLabel"]);
        var same = await (await op.Api.PostAsync($"{Base}/volumes/{vols[0].Id}/triar",
            new { depotId = t.DepotA, sortingLabel = "Rua 3 · Box 12", occurredAt = at.AddMinutes(6) }, ifMatch: Tag(cur))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal((string?)sorted["id"], (string?)same["id"]);
        await op.Api.PostAsync($"{Base}/volumes/{vols[0].Id}/triar", new { depotId = t.DepotA, sortingLabel = "Rua 4", occurredAt = at.AddMinutes(-30) },
            ifMatch: Tag(cur)).AssertStatusAsync(HttpStatusCode.BadRequest);
        // Versão desatualizada → 412; triagem de volume fora do depósito → 409.
        await op.Api.PostAsync($"{Base}/volumes/{vols[0].Id}/triar", new { depotId = t.DepotA, sortingLabel = "Rua 5", occurredAt = at.AddMinutes(7) },
            ifMatch: "\"v1\"").AssertStatusAsync(HttpStatusCode.PreconditionFailed);
        var loose = await VolumesAsync(s, "CUS-3", 1);
        await op.Api.PostAsync($"{Base}/volumes/{loose[0].Id}/triar", new { depotId = t.DepotA, sortingLabel = "Rua 5", occurredAt = at.AddMinutes(7) },
            ifMatch: Tag(await VolumeAsync(op.Api, loose[0].Id))).AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");

        // Posição, contadores e extrato.
        var list = await op.Api.GetJsonAsync($"{Base}/volumes?depotId={t.DepotA}&pageSize=50");
        var ids = list["items"]!.AsArray().Select(i => (string?)i!["id"]).ToList();
        Assert.Contains(vols[0].Id.ToString(), ids);
        Assert.DoesNotContain(loose[0].Id.ToString(), ids);
        var blocked = await op.Api.GetJsonAsync($"{Base}/volumes?depotId={t.DepotA}&blocked=true&pageSize=50");
        Assert.Contains(vols[2].Id.ToString(), blocked["items"]!.AsArray().Select(i => (string?)i!["id"]));
        Assert.DoesNotContain(vols[0].Id.ToString(), blocked["items"]!.AsArray().Select(i => (string?)i!["id"]));
        var counters = await op.Api.GetJsonAsync($"{Base}/volumes/contadores?depotId={t.DepotA}");
        Assert.True((int)counters["states"]!["at-depot"]! >= 3);
        Assert.True((int)counters["blocked"]! >= 1);
        var movements = await MovementsAsync(op.Api, vols[0].Id);
        Assert.Equal(["depot-sort", "depot-receive"], movements["items"]!.AsArray().Select(m => (string)m!["action"]!).ToArray());

        // Autorização negativa e escopo.
        var au = await SignedAsync(env, t, "AU", allBranches: true);
        await au.Api.GetAsync($"{Base}/volumes/{vols[0].Id}").AssertStatusAsync(HttpStatusCode.OK);
        await au.Api.PostAsync($"{Base}/volumes/{loose[0].Id}/receber", new { depotId = t.DepotA, occurredAt = at, condition = "ok" }, ifMatch: "\"v1\"")
            .AssertStatusAsync(HttpStatusCode.Forbidden);
        // PL lê a custódia (EP-12-01); FI não tem custodia.read.
        var pl = await SignedAsync(env, t, "PL", [t.BranchA]);
        await pl.Api.GetAsync($"{Base}/volumes").AssertStatusAsync(HttpStatusCode.OK);
        var fi = await SignedAsync(env, t, "FI", [t.BranchA]);
        await fi.Api.GetAsync($"{Base}/volumes").AssertStatusAsync(HttpStatusCode.Forbidden);
        var opB = await SignedAsync(env, t, "OP", [t.BranchB]);
        await opB.Api.GetAsync($"{Base}/volumes/{vols[0].Id}").AssertStatusAsync(HttpStatusCode.NotFound);
        Assert.DoesNotContain(vols[0].Id.ToString(),
            (await opB.Api.GetJsonAsync($"{Base}/volumes?pageSize=50"))["items"]!.AsArray().Select(i => (string?)i!["id"]));
        var foreignB = await VolumesAsync(s, "CUS-4", 1, t.Client2, t.BranchB);
        await opB.Api.PostAsync($"{Base}/volumes/{foreignB[0].Id}/receber", new { depotId = t.DepotA, occurredAt = at, condition = "ok" },
            ifMatch: Tag(await VolumeAsync(opB.Api, foreignB[0].Id))).AssertStatusAsync(HttpStatusCode.BadRequest); // depósito fora do alcance é invisível
        var other = await env.Data.TenantAsync();
        var otherOs = await SignedAsync(env, other, "OS", allBranches: true);
        await otherOs.Api.GetAsync($"{Base}/volumes/{vols[0].Id}").AssertStatusAsync(HttpStatusCode.NotFound);
        await otherOs.Api.GetAsync($"{Base}/volumes/{vols[0].Id}/movimentos").AssertStatusAsync(HttpStatusCode.NotFound);

        await using var db = env.MigratorDb();
        Assert.Equal(1, await db.Movements.CountAsync(m => m.VolumeId == vols[0].Id && m.Action == "depot-receive"));
        Assert.Equal(1, await db.Movements.CountAsync(m => m.VolumeId == vols[1].Id && m.Action == "depot-receive"));
        Assert.Equal(2, await db.Audit.CountAsync(a => a.ResourceId == vols[0].Id && a.Action == "custodia.move"));
        Assert.Equal(1, await db.Audit.CountAsync(a => a.ResourceId == vols[2].Id && a.Action == "custodia.block"));
        Assert.True(await db.Outbox.AnyAsync(o => o.AggregateId == vols[0].ShipmentId && o.EventType == "custodia.movimentada"));
        Assert.True(await db.ShipmentEvents.AnyAsync(e => e.ShipmentId == vols[2].ShipmentId && e.EventType == "custody.blocked"));
    }

    /// <summary>EP-12-04: lote de recebimento e triagem, um item por transação; item inválido não derruba os válidos.</summary>
    [Fact]
    public async Task Batch_receives_and_sorts_item_by_item()
    {
        var s = await ScenarioAsync(env);
        var t = s.T;
        var vols = await VolumesAsync(s, "CUS-L1", 2);
        var at = env.Clock.GetUtcNow().AddMinutes(-60);
        var v0 = await VolumeAsync(s.Os.Api, vols[0].Id);
        var v1 = await VolumeAsync(s.Os.Api, vols[1].Id);
        var job = await (await s.Os.Api.PostAsync($"{Base}/lotes", new
        {
            items = new object[]
            {
                new { itemKey = Guid.NewGuid(), id = vols[0].Id, version = (long)v0["version"]!, action = "receber",
                    payload = new { depotId = t.DepotA, occurredAt = at, condition = "ok" } },
                new { itemKey = Guid.NewGuid(), id = vols[1].Id, version = (long)v1["version"]!, action = "triar",
                    payload = new { depotId = t.DepotA, sortingLabel = "Box 1", occurredAt = at } },
            },
        })).JsonAsync(HttpStatusCode.Accepted);
        await RunJobsAsync(env);
        Assert.Equal("partial", (string?)(await JobAsync(s.Os.Api, Id(job)))["status"]);
        Assert.Equal("at-depot", (string?)(await VolumeAsync(s.Os.Api, vols[0].Id))["state"]);
        Assert.Equal("no-custody", (string?)(await VolumeAsync(s.Os.Api, vols[1].Id))["state"]);

        // AU não enfileira; ação desconhecida → 400.
        var au = await SignedAsync(env, t, "AU", allBranches: true);
        await au.Api.PostAsync($"{Base}/lotes", new { items = new object[] { new { itemKey = Guid.NewGuid(), id = vols[1].Id, version = 1, action = "receber", payload = new { } } } })
            .AssertStatusAsync(HttpStatusCode.Forbidden);
        await s.Os.Api.PostAsync($"{Base}/lotes", new { items = new object[] { new { itemKey = Guid.NewGuid(), id = vols[1].Id, version = 1, action = "expedir", payload = new { } } } })
            .AssertStatusAsync(HttpStatusCode.BadRequest);
    }

    /// <summary>
    /// TE-12-02 (RN-12-03): compensação do último movimento com evidência e motivo preserva o original, restaura a posse
    /// anterior e libera o bloqueio gerado por ele; não estorna duas vezes nem estorna a compensação.
    /// </summary>
    [Fact]
    public async Task TE_12_02_compensation_preserves_original_and_restores_holder()
    {
        var s = await ScenarioAsync(env);
        var t = s.T;
        var vols = await VolumesAsync(s, "CUS-C1", 2);
        var at = env.Clock.GetUtcNow().AddMinutes(-80);
        var received = await ReceivedAsync(s.Os.Api, vols[0].Id, t.DepotA, at, "damaged");
        var movementId = Guid.Parse((string)received["id"]!);
        var evidence = await EvidenceAsync(env, t, s.Os.Membership);

        // OP não compensa; sem evidência → 400.
        var op = await SignedAsync(env, t, "OP", [t.BranchA]);
        var cur = await VolumeAsync(s.Os.Api, vols[0].Id);
        await op.Api.PostAsync($"{Base}/volumes/{vols[0].Id}/compensar", new { movementId, occurredAt = at.AddMinutes(5), evidenceId = evidence, reason = "Leitura errada" },
            ifMatch: Tag(cur)).AssertStatusAsync(HttpStatusCode.Forbidden);
        await s.Os.Api.PostAsync($"{Base}/volumes/{vols[0].Id}/compensar", new { movementId, occurredAt = at.AddMinutes(5), evidenceId = (Guid?)null, reason = "Leitura errada" },
            ifMatch: Tag(cur)).AssertStatusAsync(HttpStatusCode.BadRequest);
        // Evidência de outro vínculo → 400.
        var foreignEvidence = await EvidenceAsync(env, t, op.Membership);
        await s.Os.Api.PostAsync($"{Base}/volumes/{vols[0].Id}/compensar", new { movementId, occurredAt = at.AddMinutes(5), evidenceId = foreignEvidence, reason = "Leitura errada" },
            ifMatch: Tag(cur)).AssertStatusAsync(HttpStatusCode.BadRequest);

        var comp = await (await s.Os.Api.PostAsync($"{Base}/volumes/{vols[0].Id}/compensar",
            new { movementId, occurredAt = at.AddMinutes(5), evidenceId = evidence, reason = "Leitura errada no depósito" }, ifMatch: Tag(cur))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("compensation", (string?)comp["action"]);
        Assert.Equal(movementId.ToString(), (string?)comp["reversesId"]);
        Assert.Equal("none", (string?)comp["toHolder"]!["kind"]);
        Assert.Equal(evidence.ToString(), (string?)comp["evidenceId"]);
        cur = await VolumeAsync(s.Os.Api, vols[0].Id);
        Assert.Equal("no-custody", (string?)cur["state"]);
        Assert.False((bool)cur["blocked"]!);
        var movements = (await MovementsAsync(s.Os.Api, vols[0].Id))["items"]!.AsArray();
        Assert.Equal(2, movements.Count);
        Assert.True((bool)movements.Single(m => (string?)m!["id"] == movementId.ToString())!["reversed"]!);

        // Já compensado → 409; compensação não é estornável → 409.
        await s.Os.Api.PostAsync($"{Base}/volumes/{vols[0].Id}/compensar", new { movementId, occurredAt = at.AddMinutes(6), evidenceId = evidence, reason = "De novo" },
            ifMatch: Tag(cur)).AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");
        var ev2 = await EvidenceAsync(env, t, s.Os.Membership);
        await s.Os.Api.PostAsync($"{Base}/volumes/{vols[0].Id}/compensar",
                new { movementId = Guid.Parse((string)comp["id"]!), occurredAt = at.AddMinutes(6), evidenceId = ev2, reason = "Estorno do estorno" }, ifMatch: Tag(cur))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");

        // Movimento já sucedido → 409.
        var r1 = await ReceivedAsync(s.Os.Api, vols[1].Id, t.DepotA, at);
        var v1 = await VolumeAsync(s.Os.Api, vols[1].Id);
        await (await s.Os.Api.PostAsync($"{Base}/volumes/{vols[1].Id}/triar", new { depotId = t.DepotA, sortingLabel = "Box 9", occurredAt = at.AddMinutes(2) },
            ifMatch: Tag(v1))).JsonAsync(HttpStatusCode.OK);
        v1 = await VolumeAsync(s.Os.Api, vols[1].Id);
        await s.Os.Api.PostAsync($"{Base}/volumes/{vols[1].Id}/compensar",
                new { movementId = Guid.Parse((string)r1["id"]!), occurredAt = at.AddMinutes(6), evidenceId = ev2, reason = "Antigo" }, ifMatch: Tag(v1))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");

        await using var db = env.MigratorDb();
        Assert.Equal(2, await db.Movements.CountAsync(m => m.VolumeId == vols[0].Id));
        Assert.Equal(1, await db.Audit.CountAsync(a => a.ResourceId == vols[0].Id && a.Action == "custodia.reverse"));
        Assert.Equal(1, await db.Audit.CountAsync(a => a.ResourceId == vols[0].Id && a.Action == "custodia.unblock"));
        Assert.Equal("movement", await db.Files.Where(f => f.Id == evidence).Select(f => f.OwnerType).SingleAsync());
    }

    /// <summary>
    /// EP-12-05/06/07/08 (RN-12-02): a conciliação separa conferido, ausente, excedente, avariado, duplicado e código
    /// desconhecido; bloqueia os volumes em disputa; a tratativa exige supervisor e encerra a sessão.
    /// </summary>
    [Fact]
    public async Task Reconciliation_blocks_disputes_and_supervisor_resolves()
    {
        var s = await ScenarioAsync(env);
        var t = s.T;
        var vols = await VolumesAsync(s, "CUS-R1", 3);
        var stray = await VolumesAsync(s, "CUS-R2", 1);
        var at = env.Clock.GetUtcNow().AddMinutes(-70);
        foreach (var v in vols) await ReceivedAsync(s.Os.Api, v.Id, t.DepotA, at);
        var op = await SignedAsync(env, t, "OP", [t.BranchA]);

        var created = await (await op.Api.PostAsync($"{Base}/conciliacoes", new
        {
            depotId = t.DepotA, expectedVolumeIds = vols.Select(v => v.Id).ToArray(),
            scannedCodes = new[] { vols[0].Code, vols[0].Code, stray[0].Code, "ZZDESCONHECIDO1" }, damagedCodes = new[] { vols[1].Code },
            occurredAt = at.AddMinutes(10),
        })).JsonAsync(HttpStatusCode.Created);
        var id = Id(created);
        Assert.Equal("open", (string?)created["status"]);
        Assert.Equal(1, (int)created["unknownCount"]!);
        var items = created["items"]!.AsArray();
        string Result(Guid volume) => (string)items.First(i => (string?)i!["volumeId"] == volume.ToString() && (string?)i["result"] != "duplicate")!["result"]!;
        Assert.Equal("ok", Result(vols[0].Id));
        Assert.Equal("damaged", Result(vols[1].Id));
        Assert.Equal("missing", Result(vols[2].Id));
        Assert.Equal("unexpected", Result(stray[0].Id));
        Assert.Contains(items, i => (string?)i!["result"] == "duplicate");
        Assert.True((bool)(await VolumeAsync(op.Api, vols[1].Id))["blocked"]!);
        Assert.Equal("missing", (string?)(await VolumeAsync(op.Api, vols[2].Id))["blockReason"]);
        Assert.True((bool)(await VolumeAsync(op.Api, stray[0].Id))["blocked"]!);
        Assert.False((bool)(await VolumeAsync(op.Api, vols[0].Id))["blocked"]!);

        // Listagem e detalhe; OP não trata (supervisor); FI não lê (custodia.read é por capacidade, ver D19).
        var list = await op.Api.GetJsonAsync($"{Base}/conciliacoes?depotId={t.DepotA}&status=open");
        Assert.Contains(id.ToString(), list["items"]!.AsArray().Select(i => (string?)i!["id"]));
        var detail = await op.Api.GetJsonAsync($"{Base}/conciliacoes/{id}");
        string Item(string result, Guid? volume = null) =>
            (string)detail["items"]!.AsArray().First(i => (string?)i!["result"] == result && (volume is null || (string?)i["volumeId"] == volume.ToString()))!["id"]!;
        await op.Api.PostAsync($"{Base}/conciliacoes/{id}/resolver",
                new { items = new[] { new { itemId = Item("missing"), decision = "release", note = "Achado" } }, reason = "Conferência" }, ifMatch: Tag(detail))
            .AssertStatusAsync(HttpStatusCode.Forbidden);
        var fi = await SignedAsync(env, t, "FI", [t.BranchA]);
        await fi.Api.GetAsync($"{Base}/conciliacoes/{id}").AssertStatusAsync(HttpStatusCode.Forbidden);

        // Perda vira proposta no M19 (PK-09) e exige evidência → 400 sem ela; contagem aceita em ausente → 400.
        await s.Os.Api.PostAsync($"{Base}/conciliacoes/{id}/resolver",
                new { items = new[] { new { itemId = Item("missing"), decision = "resolve-loss", note = "Perdido" } }, reason = "Perda" }, ifMatch: Tag(detail))
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        await s.Os.Api.PostAsync($"{Base}/conciliacoes/{id}/resolver",
                new { items = new[] { new { itemId = Item("missing"), decision = "accept-count", note = "Aceito" } }, reason = "Contagem" }, ifMatch: Tag(detail))
            .AssertStatusAsync(HttpStatusCode.BadRequest);

        // Tratativa parcial mantém a sessão aberta.
        var partial = await (await s.Os.Api.PostAsync($"{Base}/conciliacoes/{id}/resolver",
            new { items = new[] { new { itemId = Item("damaged"), decision = "release", note = "Avaria superficial" } }, reason = "Inspeção" },
            ifMatch: Tag(detail))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("open", (string?)partial["status"]);
        Assert.False((bool)(await VolumeAsync(op.Api, vols[1].Id))["blocked"]!);

        var unknownItem = (string)detail["items"]!.AsArray().First(i => (string?)i!["result"] == "unexpected" && i["volumeId"] is null)!["id"]!;
        var resolved = await (await s.Os.Api.PostAsync($"{Base}/conciliacoes/{id}/resolver", new
        {
            items = new object[]
            {
                new { itemId = Item("missing"), decision = "keep-blocked", note = "Em busca" },
                new { itemId = Item("unexpected", stray[0].Id), decision = "accept-count", note = "Volume da casa" },
                new { itemId = Item("duplicate"), decision = "accept-count", note = "Leitura dupla" },
                new { itemId = unknownItem, decision = "accept-count", note = "Etiqueta ilegível" },
            },
            reason = "Fechamento da conciliação",
        }, ifMatch: Tag(partial))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("resolved", (string?)resolved["status"]);
        var strayView = await VolumeAsync(op.Api, stray[0].Id);
        Assert.Equal("at-depot", (string?)strayView["state"]);
        Assert.False((bool)strayView["blocked"]!);
        Assert.True((bool)(await VolumeAsync(op.Api, vols[2].Id))["blocked"]!);
        // Sessão encerrada não recebe nova tratativa.
        await s.Os.Api.PostAsync($"{Base}/conciliacoes/{id}/resolver",
                new { items = new[] { new { itemId = Item("missing"), decision = "release", note = "Achado" } }, reason = "Tarde" }, ifMatch: Tag(resolved))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");

        // Sem divergência: sessão nasce resolvida. Outra filial/tenant não vê.
        var clean = await (await op.Api.PostAsync($"{Base}/conciliacoes", new
        {
            depotId = t.DepotA, expectedVolumeIds = new[] { vols[0].Id }, scannedCodes = new[] { vols[0].Code }, occurredAt = at.AddMinutes(20),
        })).JsonAsync(HttpStatusCode.Created);
        Assert.Equal("resolved", (string?)clean["status"]);
        var opB = await SignedAsync(env, t, "OP", [t.BranchB]);
        await opB.Api.GetAsync($"{Base}/conciliacoes/{id}").AssertStatusAsync(HttpStatusCode.NotFound);
        var other = await env.Data.TenantAsync();
        var otherOs = await SignedAsync(env, other, "OS", allBranches: true);
        await otherOs.Api.GetAsync($"{Base}/conciliacoes/{id}").AssertStatusAsync(HttpStatusCode.NotFound);

        await using var db = env.MigratorDb();
        Assert.Equal(1, await db.Audit.CountAsync(a => a.ResourceId == id && a.Action == "custodia.reconcile"));
        Assert.Equal(2, await db.Audit.CountAsync(a => a.ResourceId == id && a.Action == "custodia.resolve"));
        Assert.Equal(1, await db.Movements.CountAsync(m => m.VolumeId == stray[0].Id && m.Action == "reconciliation-accept"));
        // Código desconhecido fica só na linha da sessão, nunca na auditoria.
        Assert.DoesNotContain(await db.Audit.Where(a => a.ResourceId == id).Select(a => a.ChangesJson + (a.Reason ?? "")).ToListAsync(), c => c.Contains("ZZDESCONHECIDO1"));
    }

    /// <summary>IClientDependencyProbe (PK-03): volumes do cliente sob custódia na filial impedem retirar o vínculo.</summary>
    [Fact]
    public async Task Probe_reports_custody_on_client_branch()
    {
        var s = await ScenarioAsync(env);
        var t = s.T;
        var vols = await VolumesAsync(s, "CUS-P1", 1);
        var probe = () => AsSystemAsync(env, t, async (sp, _) =>
            await sp.GetServices<IClientDependencyProbe>().OfType<CustodyDependencyProbe>().Single().ForClientBranchAsync(t.Client1, t.BranchA, default));
        Assert.Empty(await probe());
        await ReceivedAsync(s.Os.Api, vols[0].Id, t.DepotA, env.Clock.GetUtcNow().AddMinutes(-10));
        var deps = await probe();
        Assert.Contains(deps, d => d.Type == "custody" && d.Count == 1);
    }
}
