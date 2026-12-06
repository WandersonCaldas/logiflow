using System.IO.Compression;
using System.Text;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Notificacoes;
using LogiFlow.Api.Modules.Notificacoes.Files;

namespace LogiFlow.Tests.Unit.Notificacoes;

/// <summary>M23 · inspeção de conteúdo: fórmulas com prefixo de namespace em XLSX e CSV com BOM e UTF-8 inválido.</summary>
public sealed class FileInspectorTests
{
    private static readonly HashSet<FileKind> Sheets = [FileKind.Csv, FileKind.Xlsx];

    private static MemoryStream Xlsx(string sheetXml)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string content)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(content);
            }

            Add("[Content_Types].xml", "<?xml version=\"1.0\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"/>");
            Add("xl/workbook.xml", "<?xml version=\"1.0\"?><workbook/>");
            Add("xl/worksheets/sheet1.xml", sheetXml);
        }
        ms.Position = 0;
        return ms;
    }

    private static string Sheet(string cell, string prefix = "") =>
        $"<?xml version=\"1.0\"?><{prefix}worksheet xmlns{(prefix.Length > 0 ? ":" + prefix.TrimEnd(':') : "")}=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
        $"<{prefix}sheetData><{prefix}row r=\"1\">{cell}</{prefix}row></{prefix}sheetData></{prefix}worksheet>";

    private static ProblemException Rejected(Stream s, string name) =>
        Assert.Throws<ProblemException>(() => FileInspector.Inspect(s, name, null, Sheets));

    [Theory]
    [InlineData("<c r=\"A1\"><f>1+1</f><v>2</v></c>", "")]
    [InlineData("<c r=\"A1\"><f t=\"shared\" si=\"0\"/></c>", "")]
    [InlineData("<x:c r=\"A1\"><x:f>SUM(B1:B2)</x:f><x:v>3</x:v></x:c>", "x:")]
    [InlineData("<x:c r=\"A1\"><x:f t=\"shared\" ref=\"A1:A3\" si=\"0\">B1</x:f></x:c>", "x:")]
    [InlineData("<x:c r=\"A1\"><x:f/></x:c>", "x:")]
    [InlineData("<ss:c r=\"A1\"><ss:f\n>B1</ss:f></ss:c>", "ss:")]
    public void Xlsx_with_formula_is_rejected_with_or_without_namespace_prefix(string cell, string prefix)
    {
        using var s = Xlsx(Sheet(cell, prefix));
        var e = Rejected(s, "planilha.xlsx");
        Assert.Equal(415, e.Status);
        Assert.Contains("fórmulas", e.Message);
    }

    [Theory]
    [InlineData("<c r=\"A1\" t=\"inlineStr\"><is><t>fill</t></is></c>", "")]
    [InlineData("<x:c r=\"A1\" t=\"inlineStr\"><x:is><x:t>Rua F</x:t></x:is></x:c>", "x:")]
    [InlineData("<x:c r=\"A1\"><x:v>1</x:v></x:c><x:font/><x:fx/>", "x:")]
    public void Xlsx_without_formula_is_accepted(string cell, string prefix)
    {
        using var s = Xlsx(Sheet(cell, prefix));
        var spec = FileInspector.Inspect(s, "planilha.xlsx", null, Sheets);
        Assert.Equal(FileKind.Xlsx, spec.Kind);
    }

    [Fact]
    public void Prefixed_formula_split_across_read_windows_is_detected()
    {
        // Preenche até a fronteira de 81 920 bytes do buffer de leitura para partir "<x:f" entre duas janelas.
        var head = Sheet("", "x:");
        var marker = "<x:row r=\"1\">";
        var at = head.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        var padLength = 81920 - Encoding.UTF8.GetByteCount(head[..at]) - "<x:c r=\"A1\">".Length - 2;
        var cell = new string(' ', padLength) + "<x:c r=\"A1\"><x:f>B1</x:f></x:c>";
        using var s = Xlsx(head.Insert(at, cell));
        Assert.Equal(415, Rejected(s, "planilha.xlsx").Status);
    }

    [Fact]
    public void Csv_with_bom_and_invalid_utf8_is_rejected()
    {
        byte[] content = [0xEF, 0xBB, 0xBF, .. "codigo;nome\n1;Jo"u8, 0xC3, 0x28, .. "o\n"u8];
        using var s = new MemoryStream(content);
        var e = Rejected(s, "lista.csv");
        Assert.Equal(415, e.Status);
        Assert.Contains("UTF-8", e.Message);
    }

    [Fact]
    public void Csv_without_bom_and_invalid_utf8_is_rejected()
    {
        byte[] content = [.. "codigo;nome\n1;Jo"u8, 0xFF, .. "o\n"u8];
        using var s = new MemoryStream(content);
        Assert.Equal(415, Rejected(s, "lista.csv").Status);
    }

    [Fact]
    public void Csv_with_bom_and_valid_utf8_is_accepted()
    {
        byte[] content = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("código;nome\n1;João\n")];
        using var s = new MemoryStream(content);
        Assert.Equal(FileKind.Csv, FileInspector.Inspect(s, "lista.csv", "text/csv", Sheets).Kind);
    }
}
