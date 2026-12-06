using System.Globalization;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace LogiFlow.Api.Modules.Importacoes;

/// <summary>Linha física da planilha (número da linha no arquivo; cabeçalho é a linha 1).</summary>
public sealed record SheetRow(int Line, IReadOnlyList<string> Cells);

/// <summary>Violação de formato/modelo (RN-08-01). <see cref="Code"/>: MODELO_INVALIDO ou ENTRADA_INVALIDA.</summary>
public sealed class SheetFormatException(string code, string field, string fieldCode, string message, int? line = null, int status = 400)
    : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public string Field { get; } = field;
    public string FieldCode { get; } = fieldCode;
    public int? Line { get; } = line;
}

/// <summary>Leitura em streaming (memória limitada por linha) de CSV e XLSX.</summary>
public abstract class SheetReader : IDisposable
{
    public abstract IReadOnlyList<string> Header { get; }

    /// <summary>Linhas de dados (sem o cabeçalho e sem linhas totalmente vazias).</summary>
    public abstract IEnumerable<SheetRow> Rows();

    public virtual void Dispose() => GC.SuppressFinalize(this);

    /// <summary>Abre o conteúdo já inspecionado (FileInspector) conforme o formato detectado.</summary>
    public static SheetReader Open(Stream content, string format, string kind) =>
        format == "xlsx" ? new XlsxSheetReader(content, kind) : new CsvSheetReader(content);

    protected static bool Blank(IReadOnlyList<string> cells) => cells.All(string.IsNullOrWhiteSpace);
}

/// <summary>
/// CSV UTF-8 (BOM opcional), delimitador ponto e vírgula, aspas conforme RFC 4180 (aspas duplas escapadas por
/// duplicação, quebras de linha dentro de aspas). O número da linha é o da primeira linha física do registro.
/// </summary>
public sealed class CsvSheetReader : SheetReader
{
    public const char Delimiter = ';';
    private readonly Stream _content;
    private readonly List<string> _header;

    public CsvSheetReader(Stream content)
    {
        _content = content;
        content.Position = 0;
        var reader = new Parser(content);
        var first = reader.Next() ?? throw new SheetFormatException("MODELO_INVALIDO", "/file", "cabecalho-ausente", "O arquivo não tem cabeçalho.");
        if (first.Line != 1) throw new SheetFormatException("MODELO_INVALIDO", "/file", "cabecalho-ausente", "O cabeçalho deve estar na primeira linha.");
        _header = first.Cells.Select((c, i) => (i == 0 ? c.TrimStart('﻿') : c).Trim()).ToList();
    }

    public override IReadOnlyList<string> Header => _header;

    public override IEnumerable<SheetRow> Rows()
    {
        _content.Position = 0;
        var p = new Parser(_content);
        p.Next(); // cabeçalho
        while (p.Next() is { } row)
            if (!Blank(row.Cells)) yield return row;
    }

    /// <summary>Máquina de estados RFC 4180 sobre o texto decodificado.</summary>
    private sealed class Parser(Stream s)
    {
        // Sem detecção de BOM pelo StreamReader: ao detectar o BOM ele troca o decodificador estrito por um
        // tolerante (que substitui bytes inválidos). O BOM é descartado manualmente.
        private readonly StreamReader _r = new(s, new UTF8Encoding(false, true), false, 81920, leaveOpen: true);
        private bool _started;
        public int LineNumber { get; private set; } = 1;

        public SheetRow? Next()
        {
            try
            {
                if (!_started)
                {
                    _started = true;
                    if (_r.Peek() == '\uFEFF') _r.Read();
                }
                return NextCore();
            }
            catch (DecoderFallbackException)
            {
                throw new SheetFormatException("TIPO_NAO_SUPORTADO", "/file", "codificacao", "O CSV deve estar em UTF-8.", LineNumber, 415);
            }
        }

        private SheetRow? NextCore()
        {
            if (_r.Peek() < 0) return null;
            var start = LineNumber;
            var cells = new List<string>();
            var sb = new StringBuilder();
            var quoted = false;
            var fieldStart = true;
            while (true)
            {
                var c = _r.Read();
                if (c < 0)
                {
                    if (quoted) throw new SheetFormatException("ENTRADA_INVALIDA", "/file", "aspas", "Aspas não fechadas no CSV.", start);
                    cells.Add(sb.ToString());
                    return new SheetRow(start, cells);
                }
                var ch = (char)c;
                if (quoted)
                {
                    if (ch == '"')
                    {
                        if (_r.Peek() == '"') { _r.Read(); sb.Append('"'); }
                        else quoted = false;
                    }
                    else
                    {
                        if (ch == '\n') LineNumber++;
                        sb.Append(ch);
                    }
                    continue;
                }
                switch (ch)
                {
                    case '"' when fieldStart:
                        quoted = true;
                        fieldStart = false;
                        break;
                    case Delimiter:
                        cells.Add(sb.ToString());
                        sb.Clear();
                        fieldStart = true;
                        break;
                    case '\r':
                        if (_r.Peek() == '\n') _r.Read();
                        LineNumber++;
                        cells.Add(sb.ToString());
                        return new SheetRow(start, cells);
                    case '\n':
                        LineNumber++;
                        cells.Add(sb.ToString());
                        return new SheetRow(start, cells);
                    default:
                        if (ch == '"') throw new SheetFormatException("ENTRADA_INVALIDA", "/file", "aspas", "Aspas fora de um campo entre aspas.", start);
                        sb.Append(ch);
                        fieldStart = false;
                        break;
                }
            }
        }
    }
}

/// <summary>
/// XLSX: primeira planilha (nome Encomendas ou Coletas conforme o tipo), sem células mescladas. Fórmulas, macros,
/// objetos e vínculos externos já são recusados pelo FileInspector. Leitura SAX (OpenXmlReader) linha a linha.
/// </summary>
public sealed class XlsxSheetReader : SheetReader
{
    private readonly SpreadsheetDocument _doc;
    private readonly WorksheetPart _sheet;
    private readonly List<string> _shared = [];
    private readonly List<string> _header;

    public XlsxSheetReader(Stream content, string kind)
    {
        content.Position = 0;
        try
        {
            _doc = SpreadsheetDocument.Open(content, false, new OpenSettings { MarkupCompatibilityProcessSettings = new(MarkupCompatibilityProcessMode.NoProcess, FileFormatVersions.Office2007) });
        }
        catch (Exception ex) when (ex is OpenXmlPackageException or InvalidDataException or IOException or FileFormatException)
        {
            throw new SheetFormatException("ENTRADA_INVALIDA", "/file", "xlsx-invalido", "Planilha XLSX inválida ou corrompida.");
        }
        var wb = _doc.WorkbookPart ?? throw Invalid();
        var first = wb.Workbook?.Sheets?.Elements<Sheet>().FirstOrDefault() ?? throw Invalid();
        var expected = ImportTemplates.SheetName(kind);
        if (!string.Equals(first.Name?.Value?.Trim(), expected, StringComparison.Ordinal))
            throw new SheetFormatException("MODELO_INVALIDO", "/file", "planilha", $"A primeira planilha deve se chamar {expected}.");
        if (first.Id?.Value is not { } rid || wb.GetPartById(rid) is not WorksheetPart ws) throw Invalid();
        _sheet = ws;
        if (wb.SharedStringTablePart is { } sst)
        {
            using var r = OpenXmlReader.Create(sst);
            while (r.Read())
                if (r.ElementType == typeof(SharedStringItem) && r.IsStartElement)
                    _shared.Add(r.LoadCurrentElement()!.InnerText);
        }
        var firstRow = Enumerate(includeHeader: true).FirstOrDefault()
                       ?? throw new SheetFormatException("MODELO_INVALIDO", "/file", "cabecalho-ausente", "A planilha não tem cabeçalho.");
        if (firstRow.Line != 1) throw new SheetFormatException("MODELO_INVALIDO", "/file", "cabecalho-ausente", "O cabeçalho deve estar na primeira linha.");
        _header = firstRow.Cells.Select(c => c.Trim()).ToList();
        while (_header.Count > 0 && _header[^1].Length == 0) _header.RemoveAt(_header.Count - 1);
    }

    private static SheetFormatException Invalid() => new("ENTRADA_INVALIDA", "/file", "xlsx-invalido", "Planilha XLSX inválida ou corrompida.");

    public override IReadOnlyList<string> Header => _header;

    public override IEnumerable<SheetRow> Rows() => Enumerate(includeHeader: false).Where(r => !Blank(r.Cells));

    private IEnumerable<SheetRow> Enumerate(bool includeHeader)
    {
        using var r = OpenXmlReader.Create(_sheet);
        var sawHeader = false;
        while (r.Read())
        {
            if (r.ElementType == typeof(MergeCells) && r.IsStartElement)
                throw new SheetFormatException("ENTRADA_INVALIDA", "/file", "celulas-mescladas", "Planilhas com células mescladas não são aceitas.");
            if (r.ElementType != typeof(Row) || !r.IsStartElement) continue;
            var row = (Row)r.LoadCurrentElement()!;
            var line = (int)(row.RowIndex?.Value ?? 0);
            var cells = new List<string>();
            var next = 0;
            foreach (var c in row.Elements<Cell>())
            {
                // Defesa em profundidade além do FileInspector (que procura "<f" sem prefixo de namespace).
                if (c.CellFormula is not null)
                    throw new SheetFormatException("TIPO_NAO_SUPORTADO", "/file", "formula", "Planilhas com fórmulas não são aceitas.", line, 415);
                var col = c.CellReference?.Value is { } refText ? ColumnIndex(refText) : next;
                while (cells.Count < col) cells.Add("");
                cells.Add(Value(c));
                next = col + 1;
            }
            if (line == 0) throw Invalid();
            if (!sawHeader)
            {
                sawHeader = true;
                if (includeHeader) { yield return new SheetRow(line, cells); yield break; }
                continue;
            }
            yield return new SheetRow(line, cells);
        }
    }

    private string Value(Cell c)
    {
        var type = c.DataType?.Value;
        if (type == CellValues.InlineString) return c.InlineString?.InnerText ?? "";
        var raw = c.CellValue?.Text ?? "";
        if (type == CellValues.SharedString)
            return int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i >= 0 && i < _shared.Count ? _shared[i] : "";
        if (type == CellValues.Boolean) return raw == "1" ? "TRUE" : "FALSE";
        return raw;
    }

    public static int ColumnIndex(string reference)
    {
        var n = 0;
        foreach (var ch in reference)
        {
            if (ch is >= 'A' and <= 'Z') n = n * 26 + (ch - 'A' + 1);
            else if (ch is >= 'a' and <= 'z') n = n * 26 + (ch - 'a' + 1);
            else break;
        }
        return Math.Max(0, n - 1);
    }

    public override void Dispose()
    {
        _doc.Dispose();
        base.Dispose();
    }
}
