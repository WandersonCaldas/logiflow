using System.Globalization;
using System.Text;
using System.Text.Json;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Indicadores;

/// <summary>
/// Exportação de relatório (RN-20-04, RNF-09) via jobs do M23: roda no escopo RLS do solicitante com grants relidos no
/// consumo, reconsulta a mesma projeção do relatório em blocos por chave (instante de corte + id, memória limitada),
/// grava CSV (fórmulas neutralizadas) ou XLSX (texto inline, sem fórmulas; planilha de metadados) em arquivo temporário e
/// publica no bucket de artefatos com TTL de 7 dias (D04). Retomada após lease vencida refaz o arquivo do zero
/// (idempotente: o item só é registrado ao final). Download exige de novo os grants do tipo e o alcance da filial.
/// </summary>
public sealed class ReportExportJob : IJobHandler
{
    public const string KindName = "indicadores.exportacao";
    public const int Chunk = 2_000;

    public string Kind => KindName;
    public string Label => "Exportação de relatório";
    public string? AdminCapability => "indicadores.export";
    public string? ClientCapability => "indicadores.export-client";
    public TimeSpan ResultTtl => TimeSpan.FromDays(7);

    /// <summary>Linhas por bloco (ajustável em testes de carga).</summary>
    public static int ChunkSize { get; set; } = Chunk;

    public static ReportExportPayload Read(string json) =>
        JsonSerializer.Deserialize<ReportExportPayload>(json, JsonDefaults.Web) ?? throw new InvalidOperationException("payload inválido");

    /// <summary>Download (EP-23-09/12): grants originais do tipo ainda vigentes e filial do filtro ainda no alcance.</summary>
    public bool CanDownload(string payloadJson, RequestContext rc)
    {
        var p = Read(payloadJson);
        var client = rc.Portal == "client";
        if (!ReportCatalog.Types.TryGetValue(p.Type, out var t)) return false;
        var cap = client ? t.ClientCapability : t.AdminCapability;
        if (cap is null || !rc.Has(cap)) return false;
        return client || p.Filters.BranchId is not { } b || rc.BranchInScope(b);
    }

    public async Task ExecuteAsync(JobContext ctx, CancellationToken ct)
    {
        var p = Read(ctx.PayloadJson);
        var generatedAt = DateTimeOffset.UtcNow;
        // Grants e filtros reconsultados no consumo (perda do grant do tipo → item falha com SEM_PERMISSAO).
        ReportCriteria criteria;
        long total;
        RequestContext rc;
        try
        {
            (criteria, total, rc) = await ctx.InRequesterScopeAsync(async (_, sp) =>
            {
                var src = sp.GetRequiredService<ReportSource>();
                var c = src.Validate(p.Type, p.Filters, null);
                var n = await src.CountAsync(c, ct);
                generatedAt = sp.GetRequiredService<TimeProvider>().GetUtcNow();
                return (c, n, sp.GetRequiredService<RequestContext>());
            }, ct);
        }
        catch (ProblemException problem)
        {
            await ctx.RunItemAsync("arquivo", (_, _) => Task.FromResult(ItemResult.Failed(problem.Code)), ct);
            return;
        }
        if (total > ReportCatalog.MaxExportRows)
        {
            await ctx.RunItemAsync("arquivo", (_, _) => Task.FromResult(ItemResult.Failed("LOTE_GRANDE")), ct);
            return;
        }
        var columns = criteria.Type.ColumnsFor(criteria.Client);
        await using var tmp = TempFiles.Create();
        long rows;
        var name = $"relatorio-{criteria.Type.Key}-{criteria.From:yyyyMMdd}-{criteria.To:yyyyMMdd}.{p.Format}";
        if (p.Format == "xlsx")
        {
            rows = await WriteXlsxAsync(tmp, ctx, criteria, columns, rc, generatedAt, ct);
        }
        else
        {
            rows = await WriteCsvAsync(tmp, ctx, criteria, columns, rc, ct);
        }
        tmp.Position = 0;
        await ctx.SaveResultAsync(tmp, name, p.Format == "xlsx" ? XlsxMime : "text/csv", ct);
        var result = JsonSerializer.Serialize(new
        {
            rows, projection = criteria.Type.Projection, generatedAt, from = criteria.From, to = criteria.To, format = p.Format,
        }, JsonDefaults.Web);
        await ctx.RunItemAsync("arquivo", (_, _) => Task.FromResult(ItemResult.Done(json: result)), ct);
    }

    public const string XlsxMime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>Lê a projeção em blocos ordenados por (corte, id), sem OFFSET: cada bloco parte da última chave emitida.</summary>
    public static async IAsyncEnumerable<List<ReportRecord>> ChunksAsync(JobContext ctx, ReportCriteria criteria,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        if (criteria.Type.Financial)
        {
            // PK-10 (IFinancialReports): fatias por deslocamento na ordem fixa do contrato.
            for (var offset = 0; ; offset += ChunkSize)
            {
                var o = offset;
                var slice = await ctx.InRequesterScopeAsync(async (_, sp) =>
                    (await sp.GetRequiredService<ReportSource>().Finance.SliceAsync(criteria, o, ChunkSize, ct)).Rows.ToList(), ct);
                if (slice.Count == 0) yield break;
                yield return slice;
                if (slice.Count < ChunkSize) yield break;
            }
        }
        DateTimeOffset? lastAt = null;
        var lastId = Guid.Empty;
        while (true)
        {
            var (at, id) = (lastAt, lastId);
            var chunk = await ctx.InRequesterScopeAsync(async (_, sp) =>
            {
                var q = await sp.GetRequiredService<ReportSource>().QueryAsync(criteria, ct);
                if (at is { } a) q = q.Where(r => r.At > a || (r.At == a && r.Id > id));
                return await q.OrderBy(r => r.At).ThenBy(r => r.Id).Take(ChunkSize).ToListAsync(ct);
            }, ct);
            if (chunk.Count == 0) yield break;
            yield return chunk;
            lastAt = chunk[^1].At;
            lastId = chunk[^1].Id;
            if (chunk.Count < ChunkSize) yield break;
        }
    }

    private static async Task<long> WriteCsvAsync(Stream tmp, JobContext ctx, ReportCriteria criteria, IReadOnlyList<ReportColumn> columns,
        RequestContext rc, CancellationToken ct)
    {
        long rows = 0;
        await using var writer = new StreamWriter(tmp, new UTF8Encoding(true), leaveOpen: true);
        await writer.WriteLineAsync(string.Join(';', new[] { "type", "id" }.Concat(columns.Select(c => c.Name))));
        await foreach (var chunk in ChunksAsync(ctx, criteria, ct))
        {
            foreach (var r in chunk)
            {
                var cells = new List<string> { criteria.Type.Key, r.Id.ToString() };
                cells.AddRange(columns.Select(c => Csv(c, ReportService.Masked(c, r, rc))));
                await writer.WriteLineAsync(string.Join(';', cells));
                rows++;
            }
        }
        await writer.FlushAsync(ct);
        return rows;
    }

    /// <summary>
    /// Célula CSV: texto com =, +, -, @, tab, CR ou LF iniciais vira texto seguro (prefixo apóstrofo); aspas quando houver
    /// separador, aspas ou quebra de linha. Números, datas e identificadores tipados não passam pela neutralização.
    /// </summary>
    public static string Csv(ReportColumn c, object? value)
    {
        var v = ReportCatalog.Text(value);
        if (string.IsNullOrEmpty(v)) return "";
        if (c.Kind == ColumnKind.Text) v = Neutralize(v);
        return v.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }

    public static string Neutralize(string v) => v.Length > 0 && v[0] is '=' or '+' or '-' or '@' or '\t' or '\r' or '\n' ? "'" + v : v;

    private static async Task<long> WriteXlsxAsync(Stream tmp, JobContext ctx, ReportCriteria criteria, IReadOnlyList<ReportColumn> columns,
        RequestContext rc, DateTimeOffset generatedAt, CancellationToken ct)
    {
        long rows = 0;
        using (var doc = SpreadsheetDocument.Create(tmp, SpreadsheetDocumentType.Workbook))
        {
            var wb = doc.AddWorkbookPart();
            var dataPart = wb.AddNewPart<WorksheetPart>();
            using (var w = OpenXmlWriter.Create(dataPart))
            {
                w.WriteStartElement(new Worksheet());
                w.WriteStartElement(new SheetData());
                WriteRow(w, new[] { "type", "id" }.Concat(columns.Select(c => c.Name)).Select(h => (object?)h).ToList(), null);
                await foreach (var chunk in ChunksAsync(ctx, criteria, ct))
                {
                    foreach (var r in chunk)
                    {
                        var values = new List<object?> { criteria.Type.Key, r.Id.ToString() };
                        values.AddRange(columns.Select(c => ReportService.Masked(c, r, rc)));
                        WriteRow(w, values, columns);
                        rows++;
                    }
                }
                w.WriteEndElement();
                w.WriteEndElement();
            }
            var metaPart = wb.AddNewPart<WorksheetPart>();
            using (var w = OpenXmlWriter.Create(metaPart))
            {
                w.WriteStartElement(new Worksheet());
                w.WriteStartElement(new SheetData());
                var f = criteria.Filter;
                var meta = new (string, string?)[]
                {
                    ("relatorio", criteria.Type.Key), ("projecao", criteria.Type.Projection), ("geradoEm", ReportCatalog.Iso(generatedAt)),
                    ("from", criteria.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), ("to", criteria.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                    ("fimExcluido", "true"), ("linhas", rows.ToString(CultureInfo.InvariantCulture)), ("branchId", f.BranchId?.ToString()),
                    ("clientId", f.ClientId?.ToString()), ("serviceId", f.ServiceId?.ToString()), ("status", f.Status), ("courierId", f.CourierId?.ToString()),
                    ("dateBasis", f.DateBasis), ("kind", f.Kind),
                };
                WriteRow(w, ["campo", "valor"], null);
                foreach (var (k, v) in meta.Where(m => m.Item2 is not null)) WriteRow(w, [k, v], null);
                w.WriteEndElement();
                w.WriteEndElement();
            }
            wb.Workbook = new Workbook(new Sheets(
                new Sheet { Id = wb.GetIdOfPart(dataPart), SheetId = 1, Name = "relatorio" },
                new Sheet { Id = wb.GetIdOfPart(metaPart), SheetId = 2, Name = "metadados" }));
            wb.Workbook.Save();
        }
        return rows;
    }

    /// <summary>Linha XLSX: números e booleanos tipados; todo o resto como texto inline (nunca fórmula).</summary>
    private static void WriteRow(OpenXmlWriter w, IReadOnlyList<object?> values, IReadOnlyList<ReportColumn>? columns)
    {
        w.WriteStartElement(new Row());
        for (var i = 0; i < values.Count; i++)
        {
            var v = values[i];
            var kind = columns is not null && i >= 2 ? columns[i - 2].Kind : ColumnKind.Text;
            if (v is null) { w.WriteElement(new Cell()); continue; }
            switch (v)
            {
                case int n when kind == ColumnKind.Int:
                    w.WriteElement(new Cell { DataType = CellValues.Number, CellValue = new CellValue(n.ToString(CultureInfo.InvariantCulture)) });
                    break;
                case decimal m:
                    w.WriteElement(new Cell { DataType = CellValues.Number, CellValue = new CellValue(ReportCatalog.Money(m)) });
                    break;
                case bool b:
                    w.WriteElement(new Cell { DataType = CellValues.Boolean, CellValue = new CellValue(b ? "1" : "0") });
                    break;
                default:
                    var text = ReportCatalog.Text(v) ?? "";
                    if (kind == ColumnKind.Text) text = Neutralize(text);
                    w.WriteElement(new Cell { DataType = CellValues.InlineString, InlineString = new InlineString(new Text(text) { Space = SpaceProcessingModeValues.Preserve }) });
                    break;
            }
        }
        w.WriteEndElement();
    }
}
