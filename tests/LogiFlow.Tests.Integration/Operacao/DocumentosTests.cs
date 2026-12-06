using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;

namespace LogiFlow.Tests.Integration.Operacao;

/// <summary>M11 · minutas e etiquetas (EP-11-01..05, TE-11-01, TE-11-02, RN-11-01..03).</summary>
[Collection(IntegrationCollection.Name)]
public sealed partial class DocumentosTests(TestEnvironment env)
{
    [GeneratedRegex(@"/MediaBox\s*\[\s*0\s+0\s+([0-9.]+)\s+([0-9.]+)\s*\]")]
    private static partial Regex MediaBox();

    private static (double W, double H) PageSize(byte[] pdf)
    {
        var m = MediaBox().Match(Encoding.Latin1.GetString(pdf));
        Assert.True(m.Success, "PDF sem MediaBox");
        return (double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
    }

    private static void Mm(double expectedMm, double points) => Assert.InRange(points / 72 * 25.4, expectedMm - 0.5, expectedMm + 0.5);

    private async Task<JsonNode> IssueAsync(ApiClient api, Guid shipmentId, object body)
    {
        var job = await (await api.PostAsync($"/api/v1/admin/encomendas/{shipmentId}/documentos", body)).JsonAsync(HttpStatusCode.Accepted);
        await RunJobsAsync(env);
        var done = await JobAsync(api, Id(job));
        Assert.Equal("completed", (string?)done["status"]);
        return done;
    }

    private static async Task<List<JsonNode>> DocsAsync(ApiClient api, Guid shipmentId, string kind) =>
        (await api.GetJsonAsync($"/api/v1/admin/documentos?shipmentId={shipmentId}&kind={kind}&sort=revision&pageSize=100"))["items"]!.AsArray()
        .Select(x => x!).ToList();

    private static async Task<byte[]> DownloadAsync(ApiClient api, Guid docId)
    {
        var res = await api.GetAsync($"/api/v1/admin/documentos/{docId}/arquivo");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("application/pdf", res.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", res.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Contains("no-store", res.Headers.CacheControl?.ToString());
        Assert.Equal("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single());
        return await res.Content.ReadAsByteArrayAsync();
    }

    /// <summary>
    /// TE-11-01: minuta A4 representa os volumes aceitos, versão e número; reimprimir mantém número e conteúdo; gerar
    /// revisão preserva a anterior e identifica a via substituída.
    /// </summary>
    [Fact]
    public async Task TE_11_01_waybill_reprint_keeps_number_and_revision_supersedes_previous()
    {
        var s = await ScenarioAsync(env);
        var requested = await CreateShipmentAsync(s.Os.Api, ShipmentBody(s.Service, "PED-DOC-0", clientId: s.T.Client1, branchId: s.T.BranchA));
        // Antes do aceite: 409.
        await s.Os.Api.PostAsync($"/api/v1/admin/encomendas/{Id(requested)}/documentos", new { kind = "waybill", format = "a4" })
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");
        var shipment = await AcceptAsync(s.Os.Api, Id(requested));
        var sid = Id(shipment);
        // Combinações inválidas → 400.
        await s.Os.Api.PostAsync($"/api/v1/admin/encomendas/{sid}/documentos", new { kind = "waybill", format = "label100x150" }).AssertStatusAsync(HttpStatusCode.BadRequest);
        await s.Os.Api.PostAsync($"/api/v1/admin/encomendas/{sid}/documentos", new { kind = "recibo", format = "a4" }).AssertStatusAsync(HttpStatusCode.BadRequest);

        await IssueAsync(s.Os.Api, sid, new { kind = "waybill", format = "a4" });
        var first = Assert.Single(await DocsAsync(s.Os.Api, sid, "waybill"));
        Assert.Equal("active", (string?)first["status"]);
        Assert.Equal(1, (int)first["revision"]!);
        Assert.True((bool)first["fileReady"]!);
        var number = (string)first["number"]!;
        var year = env.Clock.GetUtcNow().ToOffset(TimeSpan.FromHours(-3)).Year;
        Assert.Equal($"MIN-CTR-{year}-000001", number);
        var pdf1 = await DownloadAsync(s.Os.Api, Id(first));
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(pdf1, 0, 4));
        var (w, h) = PageSize(pdf1);
        Mm(210, w);
        Mm(297, h);

        // Reimpressão sem motivo: mesmo documento, número e conteúdo.
        await IssueAsync(s.Os.Api, sid, new { kind = "waybill", format = "a4" });
        var again = Assert.Single(await DocsAsync(s.Os.Api, sid, "waybill"));
        Assert.Equal((string?)first["id"], (string?)again["id"]);
        Assert.Equal(pdf1, await DownloadAsync(s.Os.Api, Id(again)));

        // Nova revisão com motivo: mesmo número, revisão 2; a anterior fica substituída e continua baixável.
        await IssueAsync(s.Os.Api, sid, new { kind = "waybill", format = "a4", reason = "Correção do complemento" });
        var docs = await DocsAsync(s.Os.Api, sid, "waybill");
        Assert.Equal([1, 2], docs.Select(d => (int)d["revision"]!));
        Assert.Equal(["superseded", "active"], docs.Select(d => (string?)d["status"]));
        Assert.All(docs, d => Assert.Equal(number, (string?)d["number"]));
        Assert.Equal(pdf1, await DownloadAsync(s.Os.Api, Id(docs[0])));
        Assert.NotEqual(pdf1, await DownloadAsync(s.Os.Api, Id(docs[1])));

        // Segunda encomenda da mesma filial recebe o número seguinte.
        var second = await AcceptedShipmentAsync(s, "PED-DOC-2", volumes: 1);
        await IssueAsync(s.Os.Api, Id(second), new { kind = "waybill", format = "a4" });
        Assert.Equal($"MIN-CTR-{year}-000002", (string?)Assert.Single(await DocsAsync(s.Os.Api, Id(second), "waybill"))["number"]);

        await using var db = env.MigratorDb();
        Assert.True(await db.Audit.CountAsync(a => a.Action == "minutas-etiquetas.download" && a.ResourceId == Id(first)) >= 2);
        Assert.Equal(2, await db.Audit.CountAsync(a => a.Action == "minutas-etiquetas.generate" && a.ClientId == s.T.Client1 &&
                                                       (a.ResourceId == Id(docs[0]) || a.ResourceId == Id(docs[1]))));
        var file = await db.Files.SingleAsync(f => f.OwnerId == Id(docs[1]));
        Assert.Equal("operational-document", file.Purpose);
        Assert.Equal(64, file.Sha256.Length);

        // Cancelamento sem posse invalida os documentos ativos.
        var current = await s.Os.Api.GetJsonAsync($"/api/v1/admin/encomendas/{sid}");
        await (await s.Os.Api.PostAsync($"/api/v1/admin/encomendas/{sid}/cancelar", new { reason = "Desistência" }, ifMatch: Cadastros.CadastrosTestKit.Tag(current)))
            .JsonAsync(HttpStatusCode.OK);
        Assert.Equal(["superseded", "canceled"], (await DocsAsync(s.Os.Api, sid, "waybill")).Select(d => (string?)d["status"]));
    }

    /// <summary>
    /// TE-11-02: leitor de teclado e de QR retornam o mesmo volume autorizado; PDF 100×150 mm verificável; etiqueta de
    /// outro tenant → 404.
    /// </summary>
    [Fact]
    public async Task TE_11_02_labels_are_100x150_scan_finds_same_volume_and_other_tenant_gets_404()
    {
        var s = await ScenarioAsync(env);
        var shipment = await AcceptedShipmentAsync(s, "PED-ETQ-1", volumes: 3);
        var sid = Id(shipment);
        var first = shipment["volumes"]!.AsArray()[0]!;
        // Somente o primeiro volume; volume de outra encomenda → 400.
        await s.Os.Api.PostAsync($"/api/v1/admin/encomendas/{sid}/documentos", new { kind = "label", format = "label100x150", volumeIds = new[] { Guid.NewGuid() } })
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        await IssueAsync(s.Os.Api, sid, new { kind = "label", format = "label100x150", volumeIds = new[] { Id(first) } });
        var labels = await DocsAsync(s.Os.Api, sid, "label");
        var label = Assert.Single(labels);
        Assert.Equal((string?)first["code"], (string?)label["number"]);
        var (w, h) = PageSize(await DownloadAsync(s.Os.Api, Id(label)));
        Mm(100, w);
        Mm(150, h);
        // Demais volumes (sem volumeIds = todos): o já etiquetado é reimpresso, os outros recebem revisão 1.
        await IssueAsync(s.Os.Api, sid, new { kind = "label", format = "label100x150" });
        Assert.Equal(3, (await DocsAsync(s.Os.Api, sid, "label")).Count);

        // Leitura: teclado (código exato) e QR (mesmo texto; aceita minúsculas/espaços) → mesmo volume.
        var code = (string)first["code"]!;
        var keyboard = await s.Os.Api.GetJsonAsync($"/api/v1/admin/volumes/por-codigo/{code}");
        var qr = await s.Os.Api.GetJsonAsync($"/api/v1/admin/volumes/por-codigo/{code.ToLowerInvariant()}");
        Assert.Equal((string?)keyboard["id"], (string?)qr["id"]);
        Assert.Equal("accepted", (string?)keyboard["shipmentState"]);
        Assert.Equal(3, (int)keyboard["shipmentVolumes"]!);
        Assert.Equal(1, (int)keyboard["ordinal"]!);
        var pl = await SignedAsync(env, s.T, "PL", allBranches: true);
        Assert.Equal((string?)keyboard["id"], (string?)(await pl.Api.GetJsonAsync($"/api/v1/admin/volumes/por-codigo/{code}"))["id"]);
        // PL não emite nem baixa.
        await pl.Api.PostAsync($"/api/v1/admin/encomendas/{sid}/documentos", new { kind = "label", format = "label100x150" }).AssertStatusAsync(HttpStatusCode.Forbidden);
        await pl.Api.GetAsync($"/api/v1/admin/documentos/{Id(label)}/arquivo").AssertStatusAsync(HttpStatusCode.Forbidden);

        // Outro tenant, outra filial e código inexistente → 404.
        var s2 = await ScenarioAsync(env);
        await s2.Os.Api.GetAsync($"/api/v1/admin/volumes/por-codigo/{code}").AssertStatusAsync(HttpStatusCode.NotFound);
        await s2.Os.Api.GetAsync($"/api/v1/admin/documentos/{Id(label)}/arquivo").AssertStatusAsync(HttpStatusCode.NotFound);
        var opB = await SignedAsync(env, s.T, "OP", [s.T.BranchB]);
        await opB.Api.GetAsync($"/api/v1/admin/volumes/por-codigo/{code}").AssertStatusAsync(HttpStatusCode.NotFound);
        await s.Os.Api.GetAsync("/api/v1/admin/volumes/por-codigo/NAOEXISTE123").AssertStatusAsync(HttpStatusCode.NotFound);

        // Lote de documentos: emitir minuta para a encomenda (versão atual) e item com versão desatualizada falha sozinho.
        var other = await AcceptedShipmentAsync(s, "PED-ETQ-2", volumes: 1);
        var batch = await (await s.Os.Api.PostAsync("/api/v1/admin/documentos/lotes", new
        {
            items = new object[]
            {
                new { itemKey = Guid.NewGuid(), id = Id(other), version = (long)other["version"]!, action = "emitir", payload = new { kind = "waybill", format = "a4" } },
                new { itemKey = Guid.NewGuid(), id = sid, version = 999L, action = "emitir", payload = new { kind = "waybill", format = "a4" } },
            },
        })).JsonAsync(HttpStatusCode.Accepted);
        await RunJobsAsync(env);
        Assert.Equal("partial", (string?)(await JobAsync(s.Os.Api, Id(batch)))["status"]);
        Assert.Equal("active", (string?)Assert.Single(await DocsAsync(s.Os.Api, Id(other), "waybill"))["status"]);
        Assert.Empty(await DocsAsync(s.Os.Api, sid, "waybill"));
    }
}
