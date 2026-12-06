using System.Net;
using System.Text.Json.Nodes;
using LogiFlow.Tests.Integration.Infrastructure;
using LogiFlow.Tests.Integration.Roteirizacao;
using Microsoft.EntityFrameworkCore;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;
using static LogiFlow.Tests.Integration.Custodia.CustodiaTestKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;
using static LogiFlow.Tests.Integration.Roteirizacao.RoteirizacaoTestKit;

namespace LogiFlow.Tests.Integration.Custodia;

/// <summary>M13 · expedição integrada ao romaneio do PK-08 (EP-13-01..07, RN-13-01/02).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class ExpedicaoTests(TestEnvironment env)
{
    private const string Base = "/api/v1/admin/expedicoes";

    /// <summary>Romaneio fechado com os volumes recebidos no depósito de início da rota.</summary>
    private async Task<(RouteScenario R, Guid Route, Guid Manifest, List<Vol> Volumes, DateTimeOffset At)> ClosedManifestAsync()
    {
        var r = await RouteScenarioAsync(env);
        var (routeId, manifest) = await PublishedWithManifestAsync(r);
        var id = Id(manifest);
        var closed = await PostVersionedAsync(r.Os, $"/api/v1/admin/romaneios/{id}/fechar", new { }, manifest);
        var at = env.Clock.GetUtcNow().AddMinutes(-60);
        var vols = new List<Vol>();
        foreach (var v in closed["volumes"]!.AsArray())
        {
            var vid = Guid.Parse((string)v!["id"]!);
            var view = await VolumeAsync(r.Os, vid);
            vols.Add(new Vol(vid, (string)view["code"]!, Guid.Parse((string)view["shipmentId"]!)));
            await ReceivedAsync(r.Os, vid, r.T.DepotA, at);
        }
        return (r, routeId, id, vols, at);
    }

    private static async Task<JsonNode> CheckAsync(ApiClient api, Guid id, IEnumerable<string> codes, string[]? damaged = null, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var cur = await api.GetJsonAsync($"{Base}/{id}");
        return await (await api.PostAsync($"{Base}/{id}/conferir", new { scannedCodes = codes.ToArray(), damagedCodes = damaged }, ifMatch: Tag(cur))).JsonAsync(expected);
    }

    /// <summary>
    /// TE-13-01: conferência exata libera a saída; a posse depósito → entregador e a ativação do romaneio acontecem na
    /// mesma transação (falha na ativação mantém os volumes no depósito); divergência bloqueia a liberação.
    /// </summary>
    [Fact]
    public async Task TE_13_01_exact_check_releases_custody_and_activates_manifest_atomically()
    {
        var (r, routeId, manifestId, vols, at) = await ClosedManifestAsync();
        var t = r.T;
        var op = await SignedAsync(env, t, "OP", [t.BranchA]);

        // Abertura: depósito de início da rota; romaneio em rascunho/inexistente recusado; duplicada → 409.
        await r.Os.PostAsync(Base, new { manifestId, depotId = t.DepotB }).AssertStatusAsync(HttpStatusCode.BadRequest);
        await op.Api.PostAsync(Base, new { manifestId = Guid.NewGuid(), depotId = t.DepotA }).AssertStatusAsync(HttpStatusCode.NotFound);
        // Depósito omitido: o de início da rota.
        var opened = await (await op.Api.PostAsync(Base, new { manifestId })).JsonAsync(HttpStatusCode.Created);
        var id = Id(opened);
        Assert.Equal(t.DepotA.ToString(), (string?)opened["depotId"]);
        Assert.Equal("open", (string?)opened["status"]);
        Assert.Equal(vols.Count, (int)opened["expected"]!);
        Assert.Equal(1, (int)opened["manifestRevision"]!);
        Assert.Equal(r.Courier.ToString(), (string?)opened["courierId"]);
        await op.Api.PostAsync(Base, new { manifestId, depotId = t.DepotA }).AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");

        // Conferência parcial com código desconhecido e duplicado: separados; liberação recusada.
        var partial = await CheckAsync(op.Api, id, vols.Skip(1).Select(v => v.Code).Append("XXNAOEXISTE").Append(vols[1].Code));
        Assert.Equal("open", (string?)partial["status"]);
        var disc = partial["discrepancies"]!.AsArray();
        Assert.Contains(disc, d => (string?)d!["reason"] == "missing" && (string?)d["code"] == vols[0].Code);
        Assert.Contains(disc, d => (string?)d!["reason"] == "unexpected" && d["code"] is null && (int)d["count"]! == 1);
        Assert.Contains(disc, d => (string?)d!["reason"] == "duplicate" && (string?)d["code"] == vols[1].Code);
        Assert.Equal("pending", (string?)partial["items"]!.AsArray().Single(i => (string?)i!["volumeId"] == vols[0].Id.ToString())!["status"]);
        await op.Api.PostAsync($"{Base}/{id}/liberar", new { occurredAt = at.AddMinutes(30) }, ifMatch: Tag(partial))
            .AssertStatusAsync(HttpStatusCode.UnprocessableEntity, "CONFERENCIA_DIVERGENTE");

        var checkedView = await CheckAsync(op.Api, id, vols.Select(v => v.Code));
        Assert.Equal("checked", (string?)checkedView["status"]);
        Assert.Empty(checkedView["discrepancies"]!.AsArray());
        Assert.Equal(vols.Count, (int)checkedView["checked"]!);

        // PL lê mas não confere/libera; OP da filial B e outro tenant não veem.
        var pl = await SignedAsync(env, t, "PL", [t.BranchA]);
        await pl.Api.GetAsync($"{Base}/{id}").AssertStatusAsync(HttpStatusCode.OK);
        await pl.Api.PostAsync($"{Base}/{id}/liberar", new { occurredAt = at.AddMinutes(30) }, ifMatch: Tag(checkedView)).AssertStatusAsync(HttpStatusCode.Forbidden);
        var opB = await SignedAsync(env, t, "OP", [t.BranchB]);
        await opB.Api.GetAsync($"{Base}/{id}").AssertStatusAsync(HttpStatusCode.NotFound);
        Assert.DoesNotContain(id.ToString(), (await opB.Api.GetJsonAsync(Base))["items"]!.AsArray().Select(i => (string?)i!["id"]));
        var other = await env.Data.TenantAsync();
        var otherOs = await SignedAsync(env, other, "OS", allBranches: true);
        await otherOs.Api.GetAsync($"{Base}/{id}").AssertStatusAsync(HttpStatusCode.NotFound);

        // Falha na ativação (rota deixa de estar publicada) desfaz a mudança de posse.
        await env.Data.ExecuteAsync(db => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE ops.route SET status = 'draft' WHERE id = {routeId}"));
        await op.Api.PostAsync($"{Base}/{id}/liberar", new { occurredAt = at.AddMinutes(30) }, ifMatch: Tag(checkedView))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");
        foreach (var v in vols) Assert.Equal("at-depot", (string?)(await VolumeAsync(op.Api, v.Id))["state"]);
        Assert.Equal("checked", (string?)(await op.Api.GetJsonAsync($"{Base}/{id}"))["status"]);
        await env.Data.ExecuteAsync(db => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE ops.route SET status = 'published' WHERE id = {routeId}"));

        // Liberações concorrentes: exatamente uma vence.
        var releases = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ =>
            op.Api.PostAsync($"{Base}/{id}/liberar", new { occurredAt = at.AddMinutes(30) }, ifMatch: Tag(checkedView))));
        Assert.Single(releases, x => x.StatusCode == HttpStatusCode.OK);
        Assert.All(releases.Where(x => x.StatusCode != HttpStatusCode.OK), x => Assert.Equal(HttpStatusCode.PreconditionFailed, x.StatusCode));
        var released = await op.Api.GetJsonAsync($"{Base}/{id}");
        Assert.Equal("released", (string?)released["status"]);
        Assert.NotNull(released["releasedAt"]);
        foreach (var v in vols)
        {
            var view = await VolumeAsync(op.Api, v.Id);
            Assert.Equal("with-courier", (string?)view["state"]);
            Assert.Equal(r.Courier.ToString(), (string?)view["holder"]!["id"]);
        }
        var manifest = await r.Os.GetJsonAsync($"/api/v1/admin/romaneios/{manifestId}");
        Assert.Equal("executing", (string?)manifest["status"]);
        Assert.Equal("executing", (string?)(await r.Os.GetJsonAsync($"/api/v1/admin/rotas/{routeId}"))["status"]);
        // Liberada não cancela nem confere de novo.
        await op.Api.PostAsync($"{Base}/{id}/cancelar", new { reason = "Tarde" }, ifMatch: Tag(released)).AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");
        await op.Api.PostAsync($"{Base}/{id}/conferir", new { scannedCodes = vols.Select(v => v.Code).ToArray() }, ifMatch: Tag(released))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");

        var list = await op.Api.GetJsonAsync($"{Base}?status=released&depotId={t.DepotA}");
        Assert.Contains(id.ToString(), list["items"]!.AsArray().Select(i => (string?)i!["id"]));

        await using var db = env.MigratorDb();
        foreach (var v in vols) Assert.Equal(1, await db.Movements.CountAsync(m => m.VolumeId == v.Id && m.Action == "dispatch-release"));
        Assert.Equal(1, await db.Audit.CountAsync(a => a.ResourceId == id && a.Action == "expedicao.release"));
        Assert.Equal(1, await db.Audit.CountAsync(a => a.ResourceId == manifestId && a.Action == "romaneios.release"));
        Assert.Equal(id, await db.Manifests.Where(m => m.Id == manifestId).Select(m => m.DispatchId).SingleAsync());
    }

    /// <summary>
    /// RN-13-02 e IManifestDispatchHooks: volume bloqueado é inelegível; a reabertura do romaneio cancela a expedição
    /// aberta e a nova revisão aceita nova abertura; cancelamento manual exige motivo.
    /// </summary>
    [Fact]
    public async Task Ineligible_volumes_and_reopen_invalidates_open_dispatch()
    {
        var (r, _, manifestId, vols, at) = await ClosedManifestAsync();
        var t = r.T;
        var opened = await (await r.Os.PostAsync(Base, new { manifestId, depotId = t.DepotA })).JsonAsync(HttpStatusCode.Created);
        var id = Id(opened);

        // Volume bloqueado por conciliação (ausente) fica inelegível mesmo lido.
        await (await r.Os.PostAsync("/api/v1/admin/custodia/conciliacoes", new
        {
            depotId = t.DepotA, expectedVolumeIds = new[] { vols[0].Id }, scannedCodes = Array.Empty<string>(), occurredAt = at.AddMinutes(5),
        })).JsonAsync(HttpStatusCode.Created);
        var check = await CheckAsync(r.Os, id, vols.Select(v => v.Code));
        Assert.Equal("open", (string?)check["status"]);
        Assert.Equal("ineligible", (string?)check["items"]!.AsArray().Single(i => (string?)i!["volumeId"] == vols[0].Id.ToString())!["status"]);
        // Avaria lida na saída separada.
        var damaged = await CheckAsync(r.Os, id, vols.Skip(2).Select(v => v.Code), [vols[1].Code]);
        Assert.Contains(damaged["discrepancies"]!.AsArray(), d => (string?)d!["reason"] == "damaged" && (string?)d["code"] == vols[1].Code);

        // Reabertura do romaneio (PK-08) chama o hook e cancela a expedição.
        var manifest = await r.Os.GetJsonAsync($"/api/v1/admin/romaneios/{manifestId}");
        var reopened = await PostVersionedAsync(r.Os, $"/api/v1/admin/romaneios/{manifestId}/reabrir", new { reason = "Troca de veículo" }, manifest);
        var canceled = await r.Os.GetJsonAsync($"{Base}/{id}");
        Assert.Equal("canceled", (string?)canceled["status"]);
        Assert.StartsWith("Romaneio invalidado", (string?)canceled["reason"]);
        // Romaneio em rascunho não abre expedição; novo fechamento (revisão 2) abre.
        await r.Os.PostAsync(Base, new { manifestId, depotId = t.DepotA }).AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");
        await PostVersionedAsync(r.Os, $"/api/v1/admin/romaneios/{manifestId}/fechar", new { }, reopened);
        var second = await (await r.Os.PostAsync(Base, new { manifestId, depotId = t.DepotA })).JsonAsync(HttpStatusCode.Created);
        Assert.Equal(2, (int)second["manifestRevision"]!);

        // Cancelamento manual: OP pode, sem motivo → 400; não move posse.
        var op = await SignedAsync(env, t, "OP", [t.BranchA]);
        await op.Api.PostAsync($"{Base}/{Id(second)}/cancelar", new { reason = "" }, ifMatch: Tag(second)).AssertStatusAsync(HttpStatusCode.BadRequest);
        var cancel = await (await op.Api.PostAsync($"{Base}/{Id(second)}/cancelar", new { reason = "Entregador indisponível" }, ifMatch: Tag(second)))
            .JsonAsync(HttpStatusCode.OK);
        Assert.Equal("canceled", (string?)cancel["status"]);
        Assert.Equal("at-depot", (string?)(await VolumeAsync(op.Api, vols[2].Id))["state"]);

        await using var db = env.MigratorDb();
        Assert.Equal(2, await db.Audit.CountAsync(a => a.Action == "expedicao.cancel" && (a.ResourceId == id || a.ResourceId == Id(second))));
    }

    /// <summary>EP-13-06: lote abre e libera expedições item a item.</summary>
    [Fact]
    public async Task Batch_opens_and_releases()
    {
        var (r, _, manifestId, vols, at) = await ClosedManifestAsync();
        var t = r.T;
        var manifest = await r.Os.GetJsonAsync($"/api/v1/admin/romaneios/{manifestId}");
        var job = await (await r.Os.PostAsync($"{Base}/lotes", new
        {
            items = new object[] { new { itemKey = Guid.NewGuid(), id = manifestId, version = (long)manifest["version"]!, action = "abrir", payload = new { depotId = t.DepotA } } },
        })).JsonAsync(HttpStatusCode.Accepted);
        await RunJobsAsync(env);
        Assert.Equal("completed", (string?)(await JobAsync(r.Os, Id(job)))["status"]);
        var list = await r.Os.GetJsonAsync($"{Base}?status=open");
        var dispatch = list["items"]!.AsArray().Single(i => (string?)i!["manifestId"] == manifestId.ToString())!;
        var checkedView = await CheckAsync(r.Os, Id(dispatch), vols.Select(v => v.Code));
        var release = await (await r.Os.PostAsync($"{Base}/lotes", new
        {
            items = new object[]
            {
                new { itemKey = Guid.NewGuid(), id = Id(checkedView), version = (long)checkedView["version"]!, action = "liberar", payload = new { occurredAt = at.AddMinutes(20) } },
            },
        })).JsonAsync(HttpStatusCode.Accepted);
        await RunJobsAsync(env);
        Assert.Equal("completed", (string?)(await JobAsync(r.Os, Id(release)))["status"]);
        Assert.Equal("released", (string?)(await r.Os.GetJsonAsync($"{Base}/{Id(checkedView)}"))["status"]);
        var au = await SignedAsync(env, t, "AU", allBranches: true);
        await au.Api.PostAsync($"{Base}/lotes", new { items = new object[] { new { itemKey = Guid.NewGuid(), id = manifestId, version = 1, action = "abrir", payload = new { } } } })
            .AssertStatusAsync(HttpStatusCode.Forbidden);
    }
}
