using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace LogiFlow.Api.Modules.Importacoes;

/// <summary>Tipo sintático da coluna (RN-08-01 · detalhes operacionais do M08).</summary>
public enum ColumnType { Text, Reference, Service, Cep, Uf, DateTime, Decimal, Integer, Email, Phone }

/// <summary>
/// Coluna do modelo. <paramref name="Common"/>: dado comum do pedido (encomendas agrupam linhas pela referência; dados
/// comuns divergentes invalidam o grupo). <paramref name="Pii"/>: valor mascarado na prévia e no arquivo de erros.
/// </summary>
public sealed record ImportColumn(string Name, ColumnType Type, bool Required, int MaxLength, bool Common, bool Pii, string Help);

/// <summary>
/// Modelos versionados de cabeçalho (RN-08-01). Cabeçalho exato com ordem livre; versão nova de cabeçalhos exige novo
/// modelo e o arquivo antigo é recusado com MODELO_INVALIDO. Os modelos não trazem linha de instrução nos dados: o XLSX
/// leva comentários nos cabeçalhos e o portal exibe o guia lateral.
/// </summary>
public static class ImportTemplates
{
    public const string Version = "v1";
    public const string ShipmentsSheet = "Encomendas";
    public const string PickupsSheet = "Coletas";
    public const int MaxRows = 10_000;

    private const string DateHelp = "Data e hora ISO 8601 com fuso, ex.: 2026-12-10T08:00:00-03:00.";

    private static IEnumerable<ImportColumn> Address(string prefix, string label, bool common) =>
    [
        new($"{prefix}cep", ColumnType.Cep, true, 9, common, false, $"CEP {label} com 8 dígitos, como texto (ex.: 01310100)."),
        new($"{prefix}uf", ColumnType.Uf, true, 2, common, false, $"UF {label} com duas letras (ex.: SP)."),
        new($"{prefix}municipio", ColumnType.Text, true, 200, common, false, $"Município {label}."),
        new($"{prefix}logradouro", ColumnType.Text, true, 200, common, true, $"Logradouro {label}."),
        new($"{prefix}numero", ColumnType.Text, true, 20, common, false, $"Número {label} (aceita S/N)."),
        new($"{prefix}complemento", ColumnType.Text, false, 200, common, true, $"Complemento {label} (opcional)."),
        new($"{prefix}bairro", ColumnType.Text, true, 200, common, false, $"Bairro {label}."),
        new($"{prefix}email", ColumnType.Email, false, 254, common, true, $"E-mail {label} (opcional, exigido por alguns serviços)."),
        new($"{prefix}telefone", ColumnType.Phone, false, 20, common, true, $"Telefone {label} em E.164 (ex.: +5511999990000; opcional, exigido por alguns serviços)."),
    ];

    /// <summary>Encomendas: uma linha por volume; dados do pedido repetidos em cada linha do mesmo pedido.</summary>
    public static readonly IReadOnlyList<ImportColumn> Shipments =
    [
        new("referencia", ColumnType.Reference, true, 100, true, false, "Referência do pedido no cliente; repita em cada volume do mesmo pedido."),
        new("servico", ColumnType.Service, true, 40, true, false, "Código do serviço contratado (ex.: EXPRESSO)."),
        new("origem_nome", ColumnType.Text, true, 200, true, true, "Nome do remetente."),
        .. Address("origem_", "da origem", true),
        new("destinatario", ColumnType.Text, true, 200, true, true, "Nome do destinatário."),
        .. Address("", "do destino", true),
        new("janela_inicio", ColumnType.DateTime, false, 40, true, false, "Início da janela de entrega (opcional). " + DateHelp),
        new("janela_fim", ColumnType.DateTime, false, 40, true, false, "Fim da janela de entrega (opcional, junto com o início). " + DateHelp),
        new("volume_indice", ColumnType.Integer, true, 4, false, false, "Número do volume no pedido: 1, 2, 3… sem lacunas."),
        new("peso_kg", ColumnType.Decimal, true, 20, false, false, "Peso do volume em kg; decimal com vírgula ou ponto, sem separador de milhar."),
        new("altura_cm", ColumnType.Decimal, true, 20, false, false, "Altura do volume em cm."),
        new("largura_cm", ColumnType.Decimal, true, 20, false, false, "Largura do volume em cm."),
        new("comprimento_cm", ColumnType.Decimal, true, 20, false, false, "Comprimento do volume em cm."),
    ];

    /// <summary>Coletas: uma linha por coleta; remetente e endereço indicam o ponto de coleta.</summary>
    public static readonly IReadOnlyList<ImportColumn> Pickups =
    [
        new("referencia", ColumnType.Reference, true, 100, true, false, "Referência da coleta no cliente (única por coleta)."),
        new("servico", ColumnType.Service, true, 40, true, false, "Código do serviço contratado (ex.: EXPRESSO)."),
        new("remetente", ColumnType.Text, true, 200, true, true, "Nome do responsável pelo ponto de coleta."),
        .. Address("", "do ponto de coleta", true),
        new("janela_inicio", ColumnType.DateTime, true, 40, true, false, "Início da janela de coleta. " + DateHelp),
        new("janela_fim", ColumnType.DateTime, true, 40, true, false, "Fim da janela de coleta. " + DateHelp),
        new("volumes_previstos", ColumnType.Integer, true, 4, true, false, "Quantidade prevista de volumes (1 a 1000)."),
        new("observacao", ColumnType.Text, false, 1000, true, true, "Observação para a coleta (opcional)."),
    ];

    public static IReadOnlyList<ImportColumn> For(string kind) => kind == ImportKinds.Pickups ? Pickups : Shipments;

    public static string SheetName(string kind) => kind == ImportKinds.Pickups ? PickupsSheet : ShipmentsSheet;

    public static string FileName(string kind, string format) =>
        $"modelo-{(kind == ImportKinds.Pickups ? "coletas" : "encomendas")}-{Version}.{format}";

    // ---------------------------------------------------------------------------------------------- CSV

    /// <summary>CSV UTF-8 com BOM, delimitador ponto e vírgula, somente o cabeçalho (sem linha de instrução).</summary>
    public static byte[] Csv(string kind)
    {
        var header = string.Join(';', For(kind).Select(c => c.Name)) + "\r\n";
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(header)];
    }

    // ---------------------------------------------------------------------------------------------- XLSX

    /// <summary>
    /// XLSX com a primeira planilha nomeada pelo tipo, cabeçalho em negrito, colunas formatadas como texto (CEP e
    /// referência preservam zeros) e um comentário instrutivo em cada cabeçalho. Sem fórmulas, macros ou vínculos.
    /// </summary>
    public static byte[] Xlsx(string kind)
    {
        var columns = For(kind);
        using var ms = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
        {
            var wb = doc.AddWorkbookPart();
            wb.Workbook = new Workbook();
            var styles = wb.AddNewPart<WorkbookStylesPart>();
            styles.Stylesheet = Stylesheet();

            var ws = wb.AddNewPart<WorksheetPart>();
            var cols = new Columns();
            for (var i = 0; i < columns.Count; i++)
                cols.Append(new Column { Min = (uint)(i + 1), Max = (uint)(i + 1), Width = Math.Max(14, columns[i].Name.Length + 4), CustomWidth = true, Style = 1 });
            var header = new Row { RowIndex = 1 };
            for (var i = 0; i < columns.Count; i++)
                header.Append(new Cell
                {
                    CellReference = Ref(i, 1), DataType = CellValues.InlineString, StyleIndex = 2,
                    InlineString = new InlineString(new Text(columns[i].Name)),
                });
            var sheetView = new SheetViews(new SheetView(new Pane
            {
                VerticalSplit = 1, TopLeftCell = "A2", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen,
            }) { WorkbookViewId = 0 });
            ws.Worksheet = new Worksheet(sheetView, cols, new SheetData(header));

            // Comentários instrutivos (parte de comentários + desenho VML exigido pelos editores de planilha).
            var comments = ws.AddNewPart<WorksheetCommentsPart>();
            var list = new CommentList();
            for (var i = 0; i < columns.Count; i++)
                list.Append(new Comment(new CommentText(new Run(new Text(Note(columns[i])) { Space = SpaceProcessingModeValues.Preserve })))
                {
                    Reference = Ref(i, 1), AuthorId = 0,
                });
            comments.Comments = new Comments(new Authors(new Author("LogiFlow")), list);
            var vml = ws.AddNewPart<VmlDrawingPart>();
            using (var w = new StreamWriter(vml.GetStream(FileMode.Create), new UTF8Encoding(false)))
                w.Write(Vml(columns.Count));
            ws.Worksheet.Append(new LegacyDrawing { Id = ws.GetIdOfPart(vml) });

            wb.Workbook.Append(new Sheets(new Sheet { Name = SheetName(kind), SheetId = 1, Id = wb.GetIdOfPart(ws) }));
            wb.Workbook.Save();
        }
        return ms.ToArray();
    }

    private static string Note(ImportColumn c) =>
        $"{c.Name} ({(c.Required ? "obrigatório" : "opcional")}): {c.Help} Modelo {Version}; não renomeie o cabeçalho.";

    public static string Ref(int col, int row)
    {
        var name = "";
        var n = col + 1;
        while (n > 0)
        {
            var r = (n - 1) % 26;
            name = (char)('A' + r) + name;
            n = (n - 1) / 26;
        }
        return name + row;
    }

    private static Stylesheet Stylesheet() => new(
        new NumberingFormats(new NumberingFormat { NumberFormatId = 164, FormatCode = "@" }) { Count = 1 },
        new Fonts(new Font(), new Font(new Bold())) { Count = 2 },
        new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 })) { Count = 2 },
        new Borders(new Border()) { Count = 1 },
        new CellFormats(
            new CellFormat(),
            new CellFormat { NumberFormatId = 164, ApplyNumberFormat = true },
            new CellFormat { NumberFormatId = 164, FontId = 1, ApplyNumberFormat = true, ApplyFont = true }) { Count = 3 });

    private static string Vml(int count)
    {
        var sb = new StringBuilder();
        sb.Append("<xml xmlns:v=\"urn:schemas-microsoft-com:vml\" xmlns:o=\"urn:schemas-microsoft-com:office:office\" xmlns:x=\"urn:schemas-microsoft-com:office:excel\">");
        sb.Append("<o:shapelayout v:ext=\"edit\"><o:idmap v:ext=\"edit\" data=\"1\"/></o:shapelayout>");
        sb.Append("<v:shapetype id=\"_x0000_t202\" coordsize=\"21600,21600\" o:spt=\"202\" path=\"m,l,21600r21600,l21600,xe\">");
        sb.Append("<v:stroke joinstyle=\"miter\"/><v:path gradientshapeok=\"t\" o:connecttype=\"rect\"/></v:shapetype>");
        for (var i = 0; i < count; i++)
        {
            sb.Append($"<v:shape id=\"_x0000_s{1025 + i}\" type=\"#_x0000_t202\" style=\"position:absolute;margin-left:80pt;margin-top:2pt;width:220pt;height:90pt;z-index:{i + 1};visibility:hidden\" fillcolor=\"#ffffe1\" o:insetmode=\"auto\">");
            sb.Append("<v:fill color2=\"#ffffe1\"/><v:shadow on=\"t\" color=\"black\" obscured=\"t\"/><v:path o:connecttype=\"none\"/>");
            sb.Append("<v:textbox style=\"mso-direction-alt:auto\"><div style=\"text-align:left\"></div></v:textbox>");
            sb.Append($"<x:ClientData ObjectType=\"Note\"><x:MoveWithCells/><x:SizeWithCells/><x:Anchor>{i + 1}, 15, 0, 2, {i + 4}, 15, 5, 16</x:Anchor>");
            sb.Append($"<x:AutoFill>False</x:AutoFill><x:Row>0</x:Row><x:Column>{i}</x:Column></x:ClientData></v:shape>");
        }
        sb.Append("</xml>");
        return sb.ToString();
    }
}
