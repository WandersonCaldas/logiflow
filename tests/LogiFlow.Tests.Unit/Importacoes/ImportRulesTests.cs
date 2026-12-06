using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Importacoes;

namespace LogiFlow.Tests.Unit.Importacoes;

/// <summary>Regras puras do PK-06: leitura de CSV/XLSX, cabeçalho, normalização, agrupamento e mapeamento de erros.</summary>
public sealed class ImportRulesTests
{
    private static readonly List<string> ShipmentHeader = ImportTemplates.Shipments.Select(c => c.Name).ToList();

    private static MemoryStream Utf8(string text, bool bom = true) =>
        new([.. (bom ? new byte[] { 0xEF, 0xBB, 0xBF } : []), .. Encoding.UTF8.GetBytes(text)]);

    private static Dictionary<string, string> Shipment(string reference, int volume, string kg = "1,5") => new()
    {
        ["referencia"] = reference, ["servico"] = "expresso", ["origem_nome"] = "Remetente Fictício", ["origem_cep"] = "01310-100",
        ["origem_uf"] = "sp", ["origem_municipio"] = "São Paulo", ["origem_logradouro"] = "Rua Fictícia", ["origem_numero"] = "10",
        ["origem_bairro"] = "Centro", ["destinatario"] = "Destinatária Fictícia", ["cep"] = "01310100", ["uf"] = "SP", ["municipio"] = "São Paulo",
        ["logradouro"] = "Avenida Fictícia", ["numero"] = "20", ["bairro"] = "Centro", ["email"] = "destino@exemplo.test",
        ["volume_indice"] = volume.ToString(System.Globalization.CultureInfo.InvariantCulture), ["peso_kg"] = kg, ["altura_cm"] = "10",
        ["largura_cm"] = "10", ["comprimento_cm"] = "10",
    };

    private static ParsedRow Parse(Dictionary<string, string> values, int line = 2, string kind = ImportKinds.Shipments)
    {
        var header = ImportTemplates.For(kind).Select(c => c.Name).ToList();
        var cells = header.Select(h => values.GetValueOrDefault(h) ?? "").ToList();
        return ImportRules.ParseRow(new SheetRow(line, cells), kind, ImportRules.HeaderMap(header), header.Count);
    }

    // ------------------------------------------------------------------------------------------- CSV

    [Fact]
    public void Csv_reader_handles_bom_quotes_embedded_newlines_and_blank_lines()
    {
        var text = "a;b;c\r\n\"x;1\";\"linha\nquebrada\";\"aspas \"\"duplas\"\"\"\r\n;;\r\nfim;2;3";
        using var reader = new CsvSheetReader(Utf8(text));
        Assert.Equal(["a", "b", "c"], reader.Header);
        var rows = reader.Rows().ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal(["x;1", "linha\nquebrada", "aspas \"duplas\""], rows[0].Cells);
        Assert.Equal(2, rows[0].Line);
        Assert.Equal(5, rows[1].Line); // a quebra dentro das aspas conta como linha física
        Assert.Equal(["fim", "2", "3"], rows[1].Cells);
    }

    [Theory]
    [InlineData("a;b\r\n\"aberta;x\r\n", "ENTRADA_INVALIDA", 400)]
    [InlineData("a;b\r\nx\"y;1\r\n", "ENTRADA_INVALIDA", 400)]
    public void Csv_reader_rejects_malformed_quotes(string text, string code, int status)
    {
        using var reader = new CsvSheetReader(Utf8(text));
        var e = Assert.Throws<SheetFormatException>(() => reader.Rows().ToList());
        Assert.Equal(code, e.Code);
        Assert.Equal(status, e.Status);
    }

    [Fact]
    public void Csv_reader_is_strict_utf8_even_with_bom()
    {
        var bytes = new MemoryStream([0xEF, 0xBB, 0xBF, .. "a;b\r\n"u8.ToArray(), 0xC3, 0x28, (byte)';', (byte)'1']);
        // O decodificador lê adiante: a falha pode surgir já na leitura do cabeçalho.
        var e = Assert.Throws<SheetFormatException>(() =>
        {
            using var reader = new CsvSheetReader(bytes);
            _ = reader.Rows().ToList();
        });
        Assert.Equal("TIPO_NAO_SUPORTADO", e.Code);
        Assert.Equal(415, e.Status);
    }

    [Fact]
    public void Csv_reader_without_bom_reads_header()
    {
        using var reader = new CsvSheetReader(Utf8("referencia;servico\r\nA;B\r\n", bom: false));
        Assert.Equal(["referencia", "servico"], reader.Header);
        Assert.Single(reader.Rows());
    }

    // ------------------------------------------------------------------------------------------- XLSX e modelos

    [Theory]
    [InlineData(ImportKinds.Shipments, "Encomendas")]
    [InlineData(ImportKinds.Pickups, "Coletas")]
    public void Xlsx_template_round_trips_through_the_reader(string kind, string sheet)
    {
        var bytes = ImportTemplates.Xlsx(kind);
        using var reader = SheetReader.Open(new MemoryStream(bytes), "xlsx", kind);
        Assert.Equal(ImportTemplates.For(kind).Select(c => c.Name), reader.Header);
        Assert.Empty(reader.Rows());
        Assert.Empty(ImportRules.CheckHeader(reader.Header, kind));
        Assert.Equal(sheet, ImportTemplates.SheetName(kind));
    }

    [Fact]
    public void Csv_template_has_bom_and_header_only()
    {
        var bytes = ImportTemplates.Csv(ImportKinds.Pickups);
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        using var reader = SheetReader.Open(new MemoryStream(bytes), "csv", ImportKinds.Pickups);
        Assert.Equal(ImportTemplates.Pickups.Select(c => c.Name), reader.Header);
        Assert.Empty(reader.Rows());
        Assert.Equal("modelo-coletas-v1.csv", ImportTemplates.FileName(ImportKinds.Pickups, "csv"));
        Assert.Equal("modelo-encomendas-v1.xlsx", ImportTemplates.FileName(ImportKinds.Shipments, "xlsx"));
    }

    private static byte[] Xlsx(Action<SheetData> fill, string sheetName = "Encomendas", bool merged = false)
    {
        var ms = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
        {
            var wb = doc.AddWorkbookPart();
            wb.Workbook = new Workbook();
            var ws = wb.AddNewPart<WorksheetPart>();
            var data = new SheetData();
            fill(data);
            ws.Worksheet = new Worksheet(data);
            if (merged) ws.Worksheet.Append(new MergeCells(new MergeCell { Reference = "A2:B2" }));
            wb.Workbook.AppendChild(new Sheets(new Sheet { Id = wb.GetIdOfPart(ws), SheetId = 1, Name = sheetName }));
        }
        return ms.ToArray();
    }

    private static Cell Text(string reference, string value) =>
        new() { CellReference = reference, DataType = CellValues.InlineString, InlineString = new InlineString(new Text(value)) };

    [Fact]
    public void Xlsx_reader_handles_sparse_cells_and_raw_numbers()
    {
        var bytes = Xlsx(d =>
        {
            d.Append(new Row(Text("A1", "referencia"), Text("B1", "servico"), Text("C1", "peso_kg")) { RowIndex = 1 });
            d.Append(new Row(Text("A2", "R-1"), new Cell { CellReference = "C2", CellValue = new CellValue("2.5") }) { RowIndex = 2 });
            d.Append(new Row(Text("A4", "R-2")) { RowIndex = 4 });
        });
        using var reader = SheetReader.Open(new MemoryStream(bytes), "xlsx", ImportKinds.Shipments);
        var rows = reader.Rows().ToList();
        Assert.Equal(["R-1", "", "2.5"], rows[0].Cells);
        Assert.Equal(4, rows[1].Line);
    }

    [Fact]
    public void Xlsx_reader_rejects_wrong_sheet_merged_cells_and_formulas()
    {
        static void Header(SheetData d) => d.Append(new Row(Text("A1", "referencia")) { RowIndex = 1 });
        var wrong = Assert.Throws<SheetFormatException>(() => SheetReader.Open(new MemoryStream(Xlsx(Header, "Planilha1")), "xlsx", ImportKinds.Shipments));
        Assert.Equal("MODELO_INVALIDO", wrong.Code);

        var merged = Xlsx(d => { Header(d); d.Append(new Row(Text("A2", "x")) { RowIndex = 2 }); }, merged: true);
        using (var r = SheetReader.Open(new MemoryStream(merged), "xlsx", ImportKinds.Shipments))
            Assert.Equal("ENTRADA_INVALIDA", Assert.Throws<SheetFormatException>(() => r.Rows().ToList()).Code);

        var formula = Xlsx(d =>
        {
            Header(d);
            d.Append(new Row(new Cell { CellReference = "A2", CellFormula = new CellFormula("1+1"), CellValue = new CellValue("2") }) { RowIndex = 2 });
        });
        using (var r = SheetReader.Open(new MemoryStream(formula), "xlsx", ImportKinds.Shipments))
        {
            var e = Assert.Throws<SheetFormatException>(() => r.Rows().ToList());
            Assert.Equal(("TIPO_NAO_SUPORTADO", 415), (e.Code, e.Status));
        }
    }

    [Theory]
    [InlineData("A1", 0)]
    [InlineData("Z9", 25)]
    [InlineData("AA10", 26)]
    [InlineData("AC2", 28)]
    public void Column_index_from_cell_reference(string reference, int index) =>
        Assert.Equal(index, XlsxSheetReader.ColumnIndex(reference));

    // ------------------------------------------------------------------------------------------- cabeçalho

    [Fact]
    public void Header_reports_missing_unknown_and_repeated_columns_in_any_order()
    {
        var reversed = Enumerable.Reverse(ShipmentHeader).ToList();
        Assert.Empty(ImportRules.CheckHeader(reversed, ImportKinds.Shipments));

        var bad = ShipmentHeader.Where(c => c != "peso_kg").Append("peso").Append("cep").ToList();
        var errors = ImportRules.CheckHeader(bad, ImportKinds.Shipments);
        Assert.Contains(errors, e => e.Field == "/peso_kg" && e.Code == "ausente");
        Assert.Contains(errors, e => e.Field == "/peso" && e.Code == "desconhecida");
        Assert.Contains(errors, e => e.Field == "/cep" && e.Code == "repetida");
    }

    // ------------------------------------------------------------------------------------------- linha

    [Fact]
    public void Row_is_normalized()
    {
        var r = Parse(Shipment("ped-1", 1, kg: "1,25"));
        Assert.True(r.Valid, string.Join("; ", r.Errors));
        Assert.Equal("01310100", r.Get("origem_cep"));
        Assert.Equal("SP", r.Get("origem_uf"));
        Assert.Equal("EXPRESSO", r.Get("servico"));
        Assert.Equal("1.25", r.Get("peso_kg"));
        Assert.Equal("PED-1", r.GroupKey);
        Assert.Equal("ped-1", r.Reference);
        Assert.Equal(1, r.VolumeIndex);
    }

    [Theory]
    [InlineData("origem_cep", "123", "invalido")]
    [InlineData("uf", "S", "invalido")]
    [InlineData("peso_kg", "1.000,5", "invalido")]
    [InlineData("peso_kg", "0", "invalido")]
    [InlineData("volume_indice", "0", "invalido")]
    [InlineData("volume_indice", "1001", "invalido")]
    [InlineData("janela_inicio", "2026-12-10 08:00", "invalido")]
    [InlineData("destinatario", "", "obrigatorio")]
    [InlineData("numero", "1\u0007", "invalido")]
    public void Row_field_errors(string column, string value, string code)
    {
        var values = Shipment("A", 1);
        values[column] = value;
        var r = Parse(values);
        Assert.Contains(r.Errors, e => e.Field == "/" + column && e.Code == code && e.Line == 2);
    }

    [Fact]
    public void Row_window_must_be_complete_and_is_sent_to_the_domain_in_utc()
    {
        var values = Shipment("A", 1);
        values["janela_inicio"] = "2026-12-10T08:00:00-03:00";
        Assert.Contains(Parse(values).Errors, e => e.Field == "/janela_fim" && e.Code == "incompleto");

        values["janela_fim"] = "2026-12-10T12:00:00-03:00";
        var r = Parse(values);
        Assert.True(r.Valid);
        var input = ImportRules.Shipment([r], Guid.NewGuid());
        Assert.Equal(TimeSpan.Zero, input.Window!.StartAt!.Value.Offset);
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 11, 0, 0, TimeSpan.Zero), input.Window.StartAt);
    }

    [Fact]
    public void Row_with_values_beyond_header_and_too_long_values()
    {
        var header = ShipmentHeader;
        var cells = header.Select(h => Shipment("A", 1).GetValueOrDefault(h) ?? "").Append("extra").ToList();
        var r = ImportRules.ParseRow(new SheetRow(3, cells), ImportKinds.Shipments, ImportRules.HeaderMap(header), header.Count);
        Assert.Contains(r.Errors, e => e.Code == "colunas-excedentes");

        var values = Shipment(new string('R', 101), 1);
        Assert.Contains(Parse(values).Errors, e => e.Field == "/referencia" && e.Code == "tamanho");
    }

    // ------------------------------------------------------------------------------------------- agrupamento

    [Fact]
    public void Grouping_by_normalized_reference_with_divergence_and_contiguity()
    {
        var a1 = Parse(Shipment("ped-1", 2), 2);
        var a2 = Parse(Shipment("PED-1", 1), 3);
        var divergent = Shipment("B", 2);
        divergent["destinatario"] = "Outra Pessoa";
        var b1 = Parse(Shipment("B", 1), 4);
        var b2 = Parse(divergent, 5);
        var c1 = Parse(Shipment("C", 1), 6);
        var c3 = Parse(Shipment("C", 3), 7);
        var d1 = Parse(Shipment("D", 1), 8);
        var d1b = Parse(Shipment("D", 1), 9);

        var groups = ImportRules.Group([a1, a2, b1, b2, c1, c3, d1, d1b], ImportKinds.Shipments);
        Assert.Equal(["PED-1", "B", "C", "D"], groups.Select(g => g[0].GroupKey));
        Assert.True(a1.Valid && a2.Valid);
        var input = ImportRules.Shipment(groups[0], Guid.NewGuid());
        Assert.Equal([1, 2], input.Volumes!.Select(v => v.Ordinal!.Value));
        Assert.Equal("ped-1", input.Ref);

        Assert.Contains(b2.Errors, e => e.Code == "divergente" && e.Field == "/destinatario" && e.Value == "O***");
        Assert.Contains(b1.Errors, e => e.Code == "grupo-invalido");
        Assert.All([c1, c3], r => Assert.Contains(r.Errors, e => e.Code == "nao-contiguo"));
        Assert.Contains(d1b.Errors, e => e.Code == "repetido");
        Assert.Contains(d1.Errors, e => e.Code == "grupo-invalido");
    }

    [Fact]
    public void Pickup_references_must_be_unique_in_the_file()
    {
        Dictionary<string, string> P(string reference) => new()
        {
            ["referencia"] = reference, ["servico"] = "EXPRESSO", ["remetente"] = "Expedição Fictícia", ["cep"] = "01310100", ["uf"] = "SP",
            ["municipio"] = "São Paulo", ["logradouro"] = "Rua Fictícia", ["numero"] = "1", ["bairro"] = "Centro",
            ["janela_inicio"] = "2026-12-10T08:00:00-03:00", ["janela_fim"] = "2026-12-10T12:00:00-03:00", ["volumes_previstos"] = "2",
        };
        var rows = new[] { Parse(P("c-1"), 2, ImportKinds.Pickups), Parse(P("C-1"), 3, ImportKinds.Pickups), Parse(P("C-2"), 4, ImportKinds.Pickups) };
        Assert.All(rows, r => Assert.True(r.Valid, string.Join("; ", r.Errors)));
        ImportRules.Group(rows, ImportKinds.Pickups);
        Assert.Equal("repetida", rows[0].Errors.Single().Code);
        Assert.Equal("repetida", rows[1].Errors.Single().Code);
        Assert.True(rows[2].Valid);
        var input = ImportRules.Pickup(rows[2], Guid.NewGuid());
        Assert.Equal(2, input.ExpectedVolumes);
        Assert.Equal(TimeSpan.Zero, input.Window.EndAt!.Value.Offset);
    }

    // ------------------------------------------------------------------------------------------- erros do domínio

    [Fact]
    public void Domain_errors_are_located_by_column_and_line()
    {
        var r1 = Parse(Shipment("A", 2), 2);
        var r2 = Parse(Shipment("A", 1), 3);
        var group = new List<ParsedRow> { r1, r2 };
        Assert.Equal(("peso_kg", 3), ImportRules.Locate(ImportKinds.Shipments, "/volumes/0/weightKg", group));
        Assert.Equal(("altura_cm", 2), ImportRules.Locate(ImportKinds.Shipments, "/volumes/1/heightCm", group));
        Assert.Equal(("origem_cep", 2), ImportRules.Locate(ImportKinds.Shipments, "/origin/address/cep", group));
        Assert.Equal(("email", 2), ImportRules.Locate(ImportKinds.Shipments, "/destination/email", group));
        Assert.Equal(("destinatario", 2), ImportRules.Locate(ImportKinds.Shipments, "/destination/name", group));
        Assert.Equal(("janela_fim", 2), ImportRules.Locate(ImportKinds.Shipments, "/window/endAt", group));
        Assert.Equal(("remetente", 2), ImportRules.Locate(ImportKinds.Pickups, "/origin/name", group));
        Assert.Equal(("volumes_previstos", 2), ImportRules.Locate(ImportKinds.Pickups, "/expectedVolumes", group));

        var pe = new ProblemException(400, "ENTRADA_INVALIDA", "x", [new FieldError("/volumes/1/weightKg", "limite", "Acima do limite.")]);
        var mapped = ImportRules.FromProblem(pe, ImportKinds.Shipments, group);
        Assert.Equal("/peso_kg", mapped[2].Single().Field);
        Assert.Equal("1.5", mapped[2].Single().Value);
        Assert.Equal("grupo-invalido", mapped[3].Single().Code);

        var dup = ImportRules.FromProblem(Errors.Duplicate("Já existe."), ImportKinds.Shipments, group);
        Assert.Equal(("/referencia", "duplicada"), (dup[2].Single().Field, dup[2].Single().Code));

        var rule = ImportRules.FromProblem(Errors.Rule("Cliente bloqueado."), ImportKinds.Shipments, group);
        Assert.Equal(("/linha", "regra-violada"), (rule[2].Single().Field, rule[2].Single().Code));
    }

    // ------------------------------------------------------------------------------------------- valores seguros

    [Fact]
    public void Personal_data_is_masked_and_csv_cells_are_neutralized()
    {
        ImportColumn Col(string name) => ImportTemplates.Shipments.Single(c => c.Name == name);
        Assert.Equal("D***", ImportRules.Safe(Col("destinatario"), "Destinatária Fictícia"));
        Assert.Equal("d***@exemplo.test", ImportRules.Safe(Col("email"), "destino@exemplo.test"));
        Assert.Equal("***4444", ImportRules.Safe(Col("telefone"), "+5511933334444"));
        Assert.Equal("123", ImportRules.Safe(Col("cep"), "123"));
        Assert.Equal(61, ImportRules.Safe(new ImportColumn("livre", ColumnType.Text, false, 200, false, false, ""), new string('x', 100)).Length);

        Assert.Equal("'=1+1", ImportRules.CsvCell("=1+1"));
        Assert.Equal("'@SUM(A1)", ImportRules.CsvCell("@SUM(A1)"));
        Assert.Equal("\"a;b\"", ImportRules.CsvCell("a;b"));
        Assert.Equal("\"x \"\"y\"\"\"", ImportRules.CsvCell("x \"y\""));
        Assert.Equal("a;'-2\r\n", ImportRules.CsvLine(["a", "-2"]));
    }

    [Fact]
    public void Stored_rows_round_trip()
    {
        var r = Parse(Shipment("A", 1));
        var back = ImportRules.FromStored(r.Line, r.Reference, r.VolumeIndex, r.GroupKey, ImportRules.ValuesJson(r.Values));
        Assert.Equal(r.Values, back.Values);
        var errors = new[] { new ImportFieldError("/cep", "invalido", "Inválido.", 2, "123") };
        Assert.Equal(errors, ImportRules.ReadErrors(ImportRules.ErrorsJson(errors)));
    }
}
