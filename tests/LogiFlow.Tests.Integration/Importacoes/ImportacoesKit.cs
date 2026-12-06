using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using LogiFlow.Api.Modules.Importacoes;
using LogiFlow.Api.Modules.Notificacoes;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;

namespace LogiFlow.Tests.Integration.Importacoes;

/// <summary>Interrupção controlada do worker entre grupos (TE-08-02).</summary>
public sealed class FaultSwitch : IImportFaultInjector
{
    public ConcurrentDictionary<Guid, int> FailAfter { get; } = new();

    public Task AfterGroupAsync(Guid batchId, int processed, CancellationToken ct)
    {
        if (FailAfter.TryGetValue(batchId, out var n) && processed == n && FailAfter.TryRemove(batchId, out _))
            throw new IOException("Interrupção simulada do worker.");
        return Task.CompletedTask;
    }
}

/// <summary>Scanner real (ClamAV) com marcador fictício adicional para o caminho de rejeição.</summary>
public sealed class MarkerScanner(ClamAvScanner real) : IMalwareScanner
{
    public const string Marker = "MALWARE-FICTICIO-PK06";

    public async Task<ScanResult> ScanAsync(Stream content, CancellationToken ct)
    {
        var verdict = await real.ScanAsync(content, ct);
        if (verdict.Verdict != ScanVerdict.Clean) return verdict;
        content.Position = 0;
        using var r = new StreamReader(content, Encoding.UTF8, false, 4096, leaveOpen: true);
        var text = await r.ReadToEndAsync(ct);
        content.Position = 0;
        return text.Contains(Marker, StringComparison.Ordinal) ? new ScanResult(ScanVerdict.Infected, "Teste.Marcador") : verdict;
    }
}

/// <summary>Workers do M23 com injeção de falhas do PK-06 (mesmo banco/armazenamento do ambiente).</summary>
public sealed class ImportHost
{
    private static readonly ConcurrentDictionary<TestEnvironment, ImportHost> Hosts = new();
    public FaultSwitch Faults { get; } = new();
    public WebApplicationFactory<Program> Factory { get; }

    private ImportHost(TestEnvironment env)
    {
        Factory = env.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.AddSingleton<IImportFaultInjector>(Faults);
            s.AddSingleton<ClamAvScanner>();
            s.AddSingleton<IMalwareScanner>(sp => new MarkerScanner(sp.GetRequiredService<ClamAvScanner>()));
        }));
    }

    public static ImportHost For(TestEnvironment env) => Hosts.GetOrAdd(env, e => new ImportHost(e));

    public Task<int> DrainAsync() => Factory.Services.GetRequiredService<WorkerCycle>().DrainAsync();
}

public static class ImportacoesKit
{
    public const string Csv = "text/csv";
    public const string XlsxMime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public static Dictionary<string, string> ShipmentRow(string reference, int volume, string? cep = null, string kg = "1,5") => new()
    {
        ["referencia"] = reference, ["servico"] = "EXPRESSO", ["origem_nome"] = "Remetente Fictício", ["origem_cep"] = "01310100", ["origem_uf"] = "SP",
        ["origem_municipio"] = "São Paulo", ["origem_logradouro"] = "Rua Fictícia", ["origem_numero"] = "100", ["origem_bairro"] = "Centro",
        ["origem_complemento"] = "", ["origem_email"] = "remetente@exemplo.test", ["origem_telefone"] = "+5511911112222",
        ["destinatario"] = "Destinatária Fictícia", ["cep"] = cep ?? "01310-100", ["uf"] = "sp", ["municipio"] = "São Paulo", ["logradouro"] = "Avenida Exemplo",
        ["numero"] = "200", ["complemento"] = "Sala 1", ["bairro"] = "Bela Vista", ["email"] = "destino@exemplo.test", ["telefone"] = "+5511933334444",
        ["janela_inicio"] = "", ["janela_fim"] = "", ["volume_indice"] = volume.ToString(CultureInfo.InvariantCulture), ["peso_kg"] = kg,
        ["altura_cm"] = "10", ["largura_cm"] = "10", ["comprimento_cm"] = "20",
    };

    public static Dictionary<string, string> PickupRow(TestEnvironment env, string reference, int expected = 2) => new()
    {
        ["referencia"] = reference, ["servico"] = "EXPRESSO", ["remetente"] = "Expedição Fictícia", ["cep"] = "01310100", ["uf"] = "SP",
        ["municipio"] = "São Paulo", ["logradouro"] = "Rua da Coleta", ["numero"] = "S/N", ["complemento"] = "", ["bairro"] = "Centro",
        ["email"] = "coleta@exemplo.test", ["telefone"] = "+5511955556666",
        ["janela_inicio"] = env.Clock.GetUtcNow().AddHours(2).ToOffset(TimeSpan.FromHours(-3)).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture),
        ["janela_fim"] = env.Clock.GetUtcNow().AddDays(4).ToOffset(TimeSpan.FromHours(-3)).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture),
        ["volumes_previstos"] = expected.ToString(CultureInfo.InvariantCulture), ["observacao"] = "Portão lateral; tocar \"interfone\"",
    };

    private static string Cell(string v) =>
        v.IndexOfAny([';', '"', '\n']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;

    /// <summary>CSV com BOM e ponto e vírgula; colunas em ordem própria (ordem livre do RN-08-01).</summary>
    public static byte[] BuildCsv(string kind, IEnumerable<Dictionary<string, string>> rows, IReadOnlyList<string>? header = null)
    {
        header ??= ImportTemplates.For(kind).Select(c => c.Name).Reverse().ToList();
        var sb = new StringBuilder();
        sb.Append(string.Join(';', header)).Append("\r\n");
        foreach (var r in rows) sb.Append(string.Join(';', header.Select(h => Cell(r.GetValueOrDefault(h) ?? "")))).Append("\r\n");
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    /// <summary>XLSX mínimo com strings compartilhadas e inline, opcionalmente com célula mesclada ou fórmula.</summary>
    public static byte[] BuildXlsx(string kind, IEnumerable<Dictionary<string, string>> rows, string? sheetName = null, bool merged = false,
        bool formula = false)
    {
        var header = ImportTemplates.For(kind).Select(c => c.Name).ToList();
        using var ms = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
        {
            var wb = doc.AddWorkbookPart();
            wb.Workbook = new Workbook();
            var sst = wb.AddNewPart<SharedStringTablePart>();
            sst.SharedStringTable = new SharedStringTable();
            var ws = wb.AddNewPart<WorksheetPart>();
            var data = new SheetData();
            var shared = new List<string>();
            Cell Make(int col, int row, string v, bool useShared)
            {
                if (!useShared) return new Cell { CellReference = ImportTemplates.Ref(col, row), DataType = CellValues.InlineString, InlineString = new InlineString(new Text(v)) };
                var idx = shared.IndexOf(v);
                if (idx < 0) { shared.Add(v); idx = shared.Count - 1; sst.SharedStringTable.Append(new SharedStringItem(new Text(v))); }
                return new Cell { CellReference = ImportTemplates.Ref(col, row), DataType = CellValues.SharedString, CellValue = new CellValue(idx.ToString(CultureInfo.InvariantCulture)) };
            }
            var h = new Row { RowIndex = 1 };
            for (var i = 0; i < header.Count; i++) h.Append(Make(i, 1, header[i], true));
            data.Append(h);
            var n = 2;
            foreach (var r in rows)
            {
                var row = new Row { RowIndex = (uint)n };
                for (var i = 0; i < header.Count; i++)
                {
                    var v = r.GetValueOrDefault(header[i]) ?? "";
                    if (v.Length == 0) continue; // células ausentes (planilha esparsa)
                    row.Append(Make(i, n, v, i % 2 == 0));
                }
                if (formula && n == 2) row.Append(new Cell { CellReference = ImportTemplates.Ref(header.Count + 2, n), CellFormula = new CellFormula("1+1"), CellValue = new CellValue("2") });
                data.Append(row);
                n++;
            }
            ws.Worksheet = new Worksheet(data);
            if (merged) ws.Worksheet.Append(new MergeCells(new MergeCell { Reference = "A2:B2" }));
            wb.Workbook.Append(new Sheets(new Sheet { Name = sheetName ?? ImportTemplates.SheetName(kind), SheetId = 1, Id = wb.GetIdOfPart(ws) }));
            wb.Workbook.Save();
        }
        return ms.ToArray();
    }

    public static Task<HttpResponseMessage> UploadAsync(ApiClient api, string portal, byte[] data, string name, string mime, string kind,
        Guid? clientId = null, Guid? branchId = null, Guid? key = null)
    {
        var content = new MultipartFormDataContent();
        var f = new ByteArrayContent(data);
        f.Headers.ContentType = MediaTypeHeaderValue.Parse(mime);
        content.Add(f, "file", name);
        content.Add(new StringContent(kind), "kind");
        if (clientId is { } c) content.Add(new StringContent(c.ToString()), "clientId");
        if (branchId is { } b) content.Add(new StringContent(b.ToString()), "branchId");
        var url = portal == "admin" ? "/api/v1/admin/importacoes" : "/api/v1/cliente/importacoes";
        return api.SendAsync(HttpMethod.Post, url, null, idempotent: true, key: key, content: content);
    }

    public static async Task<Guid> StartAsync(ApiClient api, string portal, byte[] data, string name, string mime, string kind, Guid? clientId = null,
        Guid? branchId = null)
    {
        var res = await UploadAsync(api, portal, data, name, mime, kind, clientId, branchId);
        var body = await res.JsonAsync(HttpStatusCode.Accepted);
        Assert.Equal($"/api/v1/{(portal == "admin" ? "admin" : "cliente")}/importacoes/{(string)body["importId"]!}", res.Headers.Location?.ToString());
        return Guid.Parse((string)body["importId"]!);
    }

    public static Task<JsonNode> DetailAsync(ApiClient api, string portal, Guid id, string query = "") =>
        api.GetJsonAsync($"/api/v1/{(portal == "admin" ? "admin" : "cliente")}/importacoes/{id}{query}");

    public static string Tag(JsonNode n) => $"\"v{(long)n["version"]!}\"";
}
