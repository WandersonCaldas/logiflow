using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;
using static LogiFlow.Tests.Integration.Custodia.CustodiaTestKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;

namespace LogiFlow.Tests.Integration.Custodia;

/// <summary>M13 · transferências entre unidades (EP-13-08..14, RN-13-03/04), visibilidade bilateral e concorrência.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class TransferenciasTests(TestEnvironment env)
{
    private const string Base = "/api/v1/admin/transferencias";

    private static async Task<JsonNode> ShipAsync(ApiClient api, Guid id, IEnumerable<string> codes, DateTimeOffset at, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var cur = await api.GetJsonAsync($"{Base}/{id}");
        return await (await api.PostAsync($"{Base}/{id}/embarcar", new { scannedCodes = codes.ToArray(), occurredAt = at }, ifMatch: Tag(cur))).JsonAsync(expected);
    }

    /// <summary>
    /// TE-13-02: transferência A → B com recebimento parcial. A origem embarca com leitura exata e relação A4; o operador
    /// de B recebe mas não embarca nem vê outra carga de A; o faltante exige supervisor e fica bloqueado; tenant isolado.
    /// </summary>
    [Fact]
    public async Task TE_13_02_transfer_partial_receipt_bilateral_visibility()
    {
        var s = await ScenarioAsync(env);
        var t = s.T;
        var vols = await VolumesAsync(s, "TRF-1", 3);
        var others = await VolumesAsync(s, "TRF-2", 1);
        var at = env.Clock.GetUtcNow().AddMinutes(-90);
        foreach (var v in vols.Concat(others)) await ReceivedAsync(s.Os.Api, v.Id, t.DepotA, at);
        var opA = await SignedAsync(env, t, "OP", [t.BranchA]);
        var opB = await SignedAsync(env, t, "OP", [t.BranchB]);

        var depots = (await opA.Api.GetJsonAsync($"{Base}/depositos")).AsArray();
        Assert.Contains(depots, d => (string?)d!["depotId"] == t.DepotB.ToString());

        // Validações da criação.
        await opA.Api.PostAsync(Base, new { fromDepotId = t.DepotA, toDepotId = t.DepotA, responsibleId = opA.Membership, volumeIds = new[] { vols[0].Id } })
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        // Origem fora do alcance: depósito invisível (RLS) → 400 inexistente, sem revelar a outra filial.
        await opA.Api.PostAsync(Base, new { fromDepotId = t.DepotB, toDepotId = t.DepotA, responsibleId = opA.Membership, volumeIds = new[] { vols[0].Id } })
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        var notHere = await VolumesAsync(s, "TRF-3", 1);
        await opA.Api.PostAsync(Base, new { fromDepotId = t.DepotA, toDepotId = t.DepotB, responsibleId = opA.Membership, volumeIds = new[] { notHere[0].Id } })
            .AssertStatusAsync(HttpStatusCode.UnprocessableEntity, "REGRA_VIOLADA");

        var created = await (await opA.Api.PostAsync(Base, new
        {
            fromDepotId = t.DepotA, toDepotId = t.DepotB, responsibleId = opA.Membership, volumeIds = vols.Select(v => v.Id).ToArray(),
        })).JsonAsync(HttpStatusCode.Created);
        var id = Id(created);
        Assert.Equal("prepared", (string?)created["status"]);
        Assert.Matches(@"^TRF-[A-Z0-9]+-\d{4}-\d{6}$", (string)created["number"]!);
        Assert.Equal(3, (int)created["expected"]!);
        Assert.False((bool)created["fileReady"]!);
        // Volume já reservado em transferência ativa → 409.
        await opA.Api.PostAsync(Base, new { fromDepotId = t.DepotA, toDepotId = t.DepotB, responsibleId = opA.Membership, volumeIds = new[] { vols[0].Id } })
            .AssertStatusAsync(HttpStatusCode.Conflict, "RECURSO_RESERVADO");

        // Destino não embarca; leitura divergente → 422.
        await opB.Api.PostAsync($"{Base}/{id}/embarcar", new { scannedCodes = vols.Select(v => v.Code).ToArray(), occurredAt = at.AddMinutes(10) }, ifMatch: Tag(created))
            .AssertStatusAsync(HttpStatusCode.Forbidden);
        await ShipAsync(opA.Api, id, vols.Take(2).Select(v => v.Code), at.AddMinutes(10), HttpStatusCode.UnprocessableEntity);

        // NT-06: embarques concorrentes, exatamente um vence.
        var cur = await opA.Api.GetJsonAsync($"{Base}/{id}");
        var ships = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ =>
            opA.Api.PostAsync($"{Base}/{id}/embarcar", new { scannedCodes = vols.Select(v => v.Code).ToArray(), occurredAt = at.AddMinutes(10) }, ifMatch: Tag(cur))));
        var bodies = string.Join(" | ", await Task.WhenAll(ships.Select(async x => $"{(int)x.StatusCode} {await x.Content.ReadAsStringAsync()}")));
        Assert.True(ships.Count(x => x.StatusCode == HttpStatusCode.OK) == 1, bodies);
        Assert.All(ships.Where(x => x.StatusCode != HttpStatusCode.OK), x => Assert.Equal(HttpStatusCode.PreconditionFailed, x.StatusCode));
        var shipped = await opA.Api.GetJsonAsync($"{Base}/{id}");
        Assert.Equal("in-transit", (string?)shipped["status"]);
        Assert.Equal(3, (int)shipped["sent"]!);
        Assert.True((bool)shipped["fileReady"]!);
        foreach (var v in vols) Assert.Equal("in-transfer", (string?)(await VolumeAsync(opA.Api, v.Id))["state"]);
        // Relação A4 para as duas pontas.
        foreach (var api in new[] { opA.Api, opB.Api })
        {
            var res = await api.GetAsync($"{Base}/{id}/arquivo");
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            Assert.Equal("application/pdf", res.Content.Headers.ContentType?.MediaType);
            var pdf = await res.Content.ReadAsByteArrayAsync();
            Assert.StartsWith("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        }
        // Não cancela depois da saída.
        await opA.Api.PostAsync($"{Base}/{id}/cancelar", new { reason = "Tarde" }, ifMatch: Tag(shipped)).AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");

        // Destino vê a transferência e os volumes dela, mas não outra carga de A.
        await opB.Api.GetAsync($"{Base}/{id}").AssertStatusAsync(HttpStatusCode.OK);
        await opB.Api.GetAsync($"/api/v1/admin/custodia/volumes/{vols[0].Id}").AssertStatusAsync(HttpStatusCode.OK);
        await opB.Api.GetAsync($"/api/v1/admin/custodia/volumes/{others[0].Id}").AssertStatusAsync(HttpStatusCode.NotFound);
        Assert.Contains(id.ToString(), (await opB.Api.GetJsonAsync(Base))["items"]!.AsArray().Select(i => (string?)i!["id"]));

        // Recebimento parcial com excedente; origem não recebe.
        await opA.Api.PostAsync($"{Base}/{id}/receber", new { scannedCodes = new[] { vols[0].Code }, occurredAt = at.AddMinutes(40) }, ifMatch: Tag(shipped))
            .AssertStatusAsync(HttpStatusCode.Forbidden);
        var partial = await (await opB.Api.PostAsync($"{Base}/{id}/receber",
            new { scannedCodes = new[] { vols[0].Code, vols[1].Code, "ZZEXCEDENTE9" }, occurredAt = at.AddMinutes(40) }, ifMatch: Tag(shipped))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("partial", (string?)partial["status"]);
        Assert.Equal(2, (int)partial["received"]!);
        Assert.Contains(partial["discrepancies"]!.AsArray(), d => (string?)d!["reason"] == "unexpected" && (int)d["count"]! == 1);
        var v0 = await VolumeAsync(opB.Api, vols[0].Id);
        Assert.Equal("at-depot", (string?)v0["state"]);
        Assert.Equal(t.DepotB.ToString(), (string?)v0["depotId"]);

        // Tratativa do faltante: OP de B não tem custodia.resolve; supervisor mantém bloqueado; perda → 422.
        var resolution = new { scannedCodes = Array.Empty<string>(), occurredAt = at.AddMinutes(50),
            discrepancies = new[] { new { volumeId = vols[2].Id, decision = "keep-blocked", note = "Não chegou no caminhão" } } };
        await opB.Api.PostAsync($"{Base}/{id}/receber", resolution, ifMatch: Tag(partial)).AssertStatusAsync(HttpStatusCode.Forbidden);
        await s.Os.Api.PostAsync($"{Base}/{id}/receber", new { scannedCodes = Array.Empty<string>(), occurredAt = at.AddMinutes(50),
                discrepancies = new[] { new { volumeId = vols[2].Id, decision = "resolve-loss", note = "Perdido" } } }, ifMatch: Tag(partial))
            .AssertStatusAsync(HttpStatusCode.UnprocessableEntity, "REGRA_VIOLADA");
        var closed = await (await s.Os.Api.PostAsync($"{Base}/{id}/receber", resolution, ifMatch: Tag(partial))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("closed-with-discrepancy", (string?)closed["status"]);
        Assert.NotNull(closed["closedAt"]);
        var missing = await VolumeAsync(s.Os.Api, vols[2].Id);
        Assert.True((bool)missing["blocked"]!);
        Assert.Equal("transfer", (string?)missing["blockReason"]);
        Assert.Equal("resolved", (string?)closed["items"]!.AsArray().Single(i => (string?)i!["volumeId"] == vols[2].Id.ToString())!["status"]);

        // Tenant isolado.
        var other = await env.Data.TenantAsync();
        var otherOs = await SignedAsync(env, other, "OS", allBranches: true);
        await otherOs.Api.GetAsync($"{Base}/{id}").AssertStatusAsync(HttpStatusCode.NotFound);
        await otherOs.Api.GetAsync($"{Base}/{id}/arquivo").AssertStatusAsync(HttpStatusCode.NotFound);

        await using var db = env.MigratorDb();
        foreach (var v in vols) Assert.Equal(1, await db.Movements.CountAsync(m => m.VolumeId == v.Id && m.Action == "transfer-ship"));
        Assert.Equal(2, await db.Movements.CountAsync(m => vols.Select(v => v.Id).Contains(m.VolumeId) && m.Action == "transfer-receive"));
        Assert.Equal(1, await db.Outbox.CountAsync(o => o.AggregateId == id && o.EventType == "transferencia.embarcada"));
        Assert.Equal(1, await db.Audit.CountAsync(a => a.ResourceId == id && a.Action == "expedicao.ship-transfer"));
        Assert.Equal(2, await db.Audit.CountAsync(a => a.ResourceId == id && a.Action == "expedicao.receive-transfer"));
    }

    /// <summary>EP-12-02 na ponta de destino conclui o item da transferência; EP-13-13 cancela preparada e libera a reserva.</summary>
    [Fact]
    public async Task Station_receipt_closes_transfer_and_cancel_releases_reservation()
    {
        var s = await ScenarioAsync(env);
        var t = s.T;
        var vols = await VolumesAsync(s, "TRF-S1", 2);
        var at = env.Clock.GetUtcNow().AddMinutes(-80);
        foreach (var v in vols) await ReceivedAsync(s.Os.Api, v.Id, t.DepotA, at);
        var opB = await SignedAsync(env, t, "OP", [t.BranchB]);

        // Cancelamento: OP de B não cancela; motivo obrigatório; volume volta a poder ser transferido.
        var first = await (await s.Os.Api.PostAsync(Base, new { fromDepotId = t.DepotA, toDepotId = t.DepotB, responsibleId = s.Os.Membership, volumeIds = new[] { vols[0].Id } }))
            .JsonAsync(HttpStatusCode.Created);
        await opB.Api.PostAsync($"{Base}/{Id(first)}/cancelar", new { reason = "Engano" }, ifMatch: Tag(first)).AssertStatusAsync(HttpStatusCode.Forbidden);
        var canceled = await (await s.Os.Api.PostAsync($"{Base}/{Id(first)}/cancelar", new { reason = "Engano na seleção" }, ifMatch: Tag(first))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("canceled", (string?)canceled["status"]);
        Assert.Equal("at-depot", (string?)(await VolumeAsync(s.Os.Api, vols[0].Id))["state"]);

        var transfer = await (await s.Os.Api.PostAsync(Base, new
        {
            fromDepotId = t.DepotA, toDepotId = t.DepotB, responsibleId = s.Os.Membership, volumeIds = vols.Select(v => v.Id).ToArray(),
        })).JsonAsync(HttpStatusCode.Created);
        var id = Id(transfer);
        await ShipAsync(s.Os.Api, id, vols.Select(v => v.Code), at.AddMinutes(10));

        // Estação de custódia no destino recebe volume a volume (um com avaria): a transferência fecha.
        await ReceivedAsync(opB.Api, vols[0].Id, t.DepotB, at.AddMinutes(30));
        Assert.Equal("partial", (string?)(await opB.Api.GetJsonAsync($"{Base}/{id}"))["status"]);
        // Estação no depósito da origem (fora do alcance de B, invisível) → 400.
        await ReceiveAsync(opB.Api, vols[1].Id, t.DepotA, at.AddMinutes(31)).AssertStatusAsync(HttpStatusCode.BadRequest);
        await ReceivedAsync(opB.Api, vols[1].Id, t.DepotB, at.AddMinutes(31), "damaged");
        var done = await opB.Api.GetJsonAsync($"{Base}/{id}");
        Assert.Equal("received", (string?)done["status"]);
        Assert.Equal(2, (int)done["received"]!);
        var dv = await VolumeAsync(opB.Api, vols[1].Id);
        Assert.Equal("at-depot", (string?)dv["state"]);
        Assert.True((bool)dv["blocked"]!);

        var filtered = await s.Os.Api.GetJsonAsync($"{Base}?status=received&branchId={t.BranchB}");
        Assert.Contains(id.ToString(), filtered["items"]!.AsArray().Select(i => (string?)i!["id"]));

        await using var db = env.MigratorDb();
        Assert.Equal(0, await db.TransferVolumes.CountAsync(i => i.TransferId == Id(first) && i.Active));
        Assert.Equal(1, await db.Audit.CountAsync(a => a.ResourceId == Id(first) && a.Action == "expedicao.cancel-transfer"));
    }
}
