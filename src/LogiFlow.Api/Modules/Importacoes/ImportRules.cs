using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Api.Modules.Organizacao;

namespace LogiFlow.Api.Modules.Importacoes;

/// <summary>Erro por campo da linha (FieldError + valor seguro, já mascarado quando a coluna é dado pessoal).</summary>
public sealed record ImportFieldError(string Field, string Code, string Message, int? Line = null, string? Value = null);

/// <summary>Linha lida e normalizada (sem acesso a banco).</summary>
public sealed class ParsedRow
{
    public int Line { get; init; }
    public Dictionary<string, string> Values { get; init; } = new(StringComparer.Ordinal);
    public List<ImportFieldError> Errors { get; } = [];
    public string GroupKey { get; set; } = "";
    public string? Reference { get; set; }
    public int? VolumeIndex { get; set; }
    public bool Valid => Errors.Count == 0;

    public string? Get(string column) => Values.TryGetValue(column, out var v) && v.Length > 0 ? v : null;
}

/// <summary>
/// Regras sintáticas e de agrupamento do M08 (RN-08-01/RN-08-02). As regras de negócio de coletas e encomendas não
/// são reproduzidas aqui: os grupos válidos são revalidados pelos comandos de domínio do PK-04 (prévia em transação
/// desfeita; aplicação real na confirmação), e os erros devolvidos são traduzidos para coluna e linha.
/// </summary>
public static partial class ImportRules
{
    public const string TransientCode = "ERRO_TRANSITORIO";

    // ------------------------------------------------------------------------------------------- cabeçalho

    /// <summary>Cabeçalho exato do modelo vigente, em qualquer ordem. Ausente, desconhecido ou repetido → MODELO_INVALIDO.</summary>
    public static List<ImportFieldError> CheckHeader(IReadOnlyList<string> header, string kind)
    {
        var columns = ImportTemplates.For(kind);
        var expected = columns.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        var errors = new List<ImportFieldError>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var h in header)
        {
            if (h.Length == 0) { errors.Add(new("/cabecalho", "vazio", "Há uma coluna sem nome no cabeçalho.", 1)); continue; }
            if (!seen.Add(h)) errors.Add(new("/" + Clip(h, 60), "repetida", $"A coluna {Clip(h, 60)} aparece mais de uma vez.", 1));
            else if (!expected.Contains(h)) errors.Add(new("/" + Clip(h, 60), "desconhecida", $"Coluna {Clip(h, 60)} não pertence ao modelo {ImportTemplates.Version}.", 1));
        }
        foreach (var c in columns.Where(c => !seen.Contains(c.Name)))
            errors.Add(new("/" + c.Name, "ausente", $"Falta a coluna {c.Name} do modelo {ImportTemplates.Version}.", 1));
        return errors;
    }

    /// <summary>Posição de cada coluna do modelo no cabeçalho do arquivo.</summary>
    public static Dictionary<string, int> HeaderMap(IReadOnlyList<string> header)
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < header.Count; i++) map.TryAdd(header[i], i);
        return map;
    }

    // ------------------------------------------------------------------------------------------- linha

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d{1,7})?)?(Z|[+-]\d{2}:\d{2})$")]
    private static partial Regex IsoRegex();

    [GeneratedRegex(@"^\d{1,9}([.,]\d{1,6})?$")]
    private static partial Regex DecimalRegex();

    public static ParsedRow ParseRow(SheetRow row, string kind, Dictionary<string, int> map, int headerCount)
    {
        var columns = ImportTemplates.For(kind);
        var parsed = new ParsedRow { Line = row.Line };
        for (var i = headerCount; i < row.Cells.Count; i++)
            if (!string.IsNullOrWhiteSpace(row.Cells[i]))
            {
                parsed.Errors.Add(new("/linha", "colunas-excedentes", "A linha tem valores além das colunas do cabeçalho.", row.Line));
                break;
            }
        foreach (var c in columns)
        {
            var raw = map.TryGetValue(c.Name, out var idx) && idx < row.Cells.Count ? row.Cells[idx] : "";
            var value = (raw ?? "").Trim();
            if (value.Length == 0)
            {
                if (c.Required) parsed.Errors.Add(Error(c, "obrigatorio", "Campo obrigatório.", row.Line, null));
                parsed.Values[c.Name] = "";
                continue;
            }
            if (value.Any(ch => char.IsControl(ch) && ch is not ('\n' or '\t')))
            {
                parsed.Errors.Add(Error(c, "invalido", "Remova caracteres de controle.", row.Line, value));
                parsed.Values[c.Name] = "";
                continue;
            }
            if (value.Length > c.MaxLength)
            {
                parsed.Errors.Add(Error(c, "tamanho", $"Use até {c.MaxLength} caracteres.", row.Line, value));
                parsed.Values[c.Name] = value[..c.MaxLength];
                continue;
            }
            var (normalized, error) = Normalize(c, value);
            if (error is not null) parsed.Errors.Add(Error(c, "invalido", error, row.Line, value));
            parsed.Values[c.Name] = normalized ?? value;
        }

        // Janela: ambas ou nenhuma; fim depois do início (o domínio confere as demais regras).
        if ((parsed.Get("janela_inicio") is null) != (parsed.Get("janela_fim") is null) &&
            !parsed.Errors.Any(e => e.Field is "/janela_inicio" or "/janela_fim"))
            parsed.Errors.Add(new("/janela_fim", "incompleto", "Informe início e fim da janela juntos.", row.Line));

        var reference = parsed.Get("referencia");
        parsed.Reference = reference;
        parsed.GroupKey = reference is null ? "" : OperacaoRules.NormalizeRef(reference);
        if (kind == ImportKinds.Shipments && int.TryParse(parsed.Get("volume_indice"), NumberStyles.None, CultureInfo.InvariantCulture, out var vi))
            parsed.VolumeIndex = vi;
        return parsed;
    }

    private static (string? Value, string? Error) Normalize(ImportColumn c, string v)
    {
        switch (c.Type)
        {
            case ColumnType.Cep:
            {
                var digits = v.Replace("-", "", StringComparison.Ordinal).Replace(".", "", StringComparison.Ordinal);
                return digits.Length == 8 && digits.All(char.IsAsciiDigit)
                    ? (digits, null)
                    : (null, "Informe o CEP com 8 dígitos (formate a célula como texto para manter o zero inicial).");
            }
            case ColumnType.Uf:
                return v.Length == 2 && v.All(char.IsAsciiLetter) ? (v.ToUpperInvariant(), null) : (null, "Informe a UF com duas letras.");
            case ColumnType.DateTime:
            {
                if (!IsoRegex().IsMatch(v) || !DateTimeOffset.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                    return (null, "Use data e hora ISO 8601 com fuso, ex.: 2026-12-10T08:00:00-03:00.");
                return (d.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture), null);
            }
            case ColumnType.Decimal:
            {
                if (!DecimalRegex().IsMatch(v)) return (null, "Use número decimal com vírgula ou ponto, sem separador de milhar.");
                var n = v.Replace(',', '.');
                return decimal.Parse(n, CultureInfo.InvariantCulture) <= 0 ? (null, "Informe um valor maior que zero.") : (n, null);
            }
            case ColumnType.Integer:
            {
                if (!int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var i) || i < 1 || i > 1000)
                    return (null, "Informe um número inteiro de 1 a 1000.");
                return (i.ToString(CultureInfo.InvariantCulture), null);
            }
            case ColumnType.Service:
                return (v.ToUpperInvariant(), null);
            default:
                return (v, null);
        }
    }

    private static ImportFieldError Error(ImportColumn c, string code, string message, int line, string? value) =>
        new("/" + c.Name, code, message, line, value is null ? null : Safe(c, value));

    // ------------------------------------------------------------------------------------------- agrupamento

    /// <summary>
    /// RN-08-02: encomenda agrupa linhas pela referência normalizada; volumes distintos pelo índice (contíguos a partir
    /// de 1); divergência em dados comuns invalida o grupo inteiro. Coletas: uma linha por referência.
    /// Retorna os grupos em ordem da primeira linha.
    /// </summary>
    public static List<List<ParsedRow>> Group(IReadOnlyList<ParsedRow> rows, string kind)
    {
        var groups = rows.Where(r => r.GroupKey.Length > 0).GroupBy(r => r.GroupKey, StringComparer.Ordinal)
            .Select(g => g.OrderBy(r => r.Line).ToList()).OrderBy(g => g[0].Line).ToList();
        var columns = ImportTemplates.For(kind);
        foreach (var g in groups)
        {
            if (kind == ImportKinds.Pickups)
            {
                if (g.Count > 1)
                    foreach (var r in g)
                        r.Errors.Add(new("/referencia", "repetida",
                            $"Referência repetida no arquivo (linhas {string.Join(", ", g.Select(x => x.Line))}).", r.Line, Clip(r.Reference ?? "", 60)));
                continue;
            }
            var first = g[0];
            foreach (var r in g.Skip(1))
                foreach (var c in columns.Where(c => c.Common && c.Name != "referencia"))
                    if (!string.Equals(first.Values.GetValueOrDefault(c.Name), r.Values.GetValueOrDefault(c.Name), StringComparison.Ordinal))
                        r.Errors.Add(new("/" + c.Name, "divergente", $"Diverge da linha {first.Line} do mesmo pedido.", r.Line,
                            Safe(c, r.Values.GetValueOrDefault(c.Name) ?? "")));
            var seen = new HashSet<int>();
            foreach (var r in g.Where(r => r.VolumeIndex is not null))
                if (!seen.Add(r.VolumeIndex!.Value))
                    r.Errors.Add(new("/volume_indice", "repetido", "Índice de volume repetido no pedido.", r.Line, r.VolumeIndex.ToString()));
            if (g.All(r => r.VolumeIndex is not null) && seen.Count == g.Count && seen.Max() != g.Count)
                foreach (var r in g)
                    r.Errors.Add(new("/volume_indice", "nao-contiguo", $"Use índices 1 a {g.Count} sem lacunas.", r.Line, r.VolumeIndex.ToString()));
            if (g.Count > 1000)
                first.Errors.Add(new("/volume_indice", "limite", "Use até 1000 volumes por pedido.", first.Line));
        }
        foreach (var g in groups.Where(g => g.Any(r => !r.Valid)))
            foreach (var r in g.Where(r => r.Valid))
                r.Errors.Add(new("/referencia", "grupo-invalido", "Outra linha do mesmo pedido tem erro; o pedido inteiro foi recusado.", r.Line));
        return groups;
    }

    // ------------------------------------------------------------------------------------------- domínio

    private static string? Opt(ParsedRow r, string c) => r.Get(c);

    private static ContactAddressInput Contact(ParsedRow r, string name, string prefix) => new(
        r.Get(name) ?? "", Opt(r, prefix + "telefone"), Opt(r, prefix + "email"),
        new AddressInput(r.Get(prefix + "cep") ?? "", r.Get(prefix + "uf") ?? "", r.Get(prefix + "municipio") ?? "", null,
            r.Get(prefix + "logradouro") ?? "", r.Get(prefix + "numero") ?? "", Opt(r, prefix + "complemento"), r.Get(prefix + "bairro") ?? "",
            null, null));

    private static WindowInput? Window(ParsedRow r) =>
        r.Get("janela_inicio") is { } s && r.Get("janela_fim") is { } e
            ? new WindowInput(DateTimeOffset.Parse(s, CultureInfo.InvariantCulture).ToUniversalTime(),
                DateTimeOffset.Parse(e, CultureInfo.InvariantCulture).ToUniversalTime())
            : null;

    /// <summary>ShipmentInput (tipos.md) do grupo: dados comuns da primeira linha e um volume por linha, em ordem de índice.</summary>
    public static ShipmentInput Shipment(IReadOnlyList<ParsedRow> group, Guid serviceId)
    {
        var f = group[0];
        var volumes = group.OrderBy(r => r.VolumeIndex).Select(r => new VolumeInput(r.VolumeIndex, r.Get("peso_kg") ?? "", r.Get("comprimento_cm") ?? "",
            r.Get("largura_cm") ?? "", r.Get("altura_cm") ?? "")).ToList();
        return new ShipmentInput(f.Reference ?? "", Contact(f, "origem_nome", "origem_"), Contact(f, "destinatario", ""), null, serviceId, volumes,
            Window(f), null, null);
    }

    /// <summary>PickupInput (tipos.md) da linha.</summary>
    public static PickupInput Pickup(ParsedRow r, Guid serviceId) =>
        new(r.Reference ?? "", Contact(r, "remetente", ""), Window(r) ?? new WindowInput(null, null), serviceId,
            int.TryParse(r.Get("volumes_previstos"), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null, Opt(r, "observacao"));

    private static readonly Dictionary<string, string> AddressFields = new(StringComparer.Ordinal)
    {
        ["cep"] = "cep", ["uf"] = "uf", ["municipality"] = "municipio", ["ibgeCode"] = "municipio", ["street"] = "logradouro",
        ["number"] = "numero", ["complement"] = "complemento", ["district"] = "bairro", ["lat"] = "logradouro", ["lng"] = "logradouro",
    };

    private static readonly Dictionary<string, string> VolumeFields = new(StringComparer.Ordinal)
    {
        ["ordinal"] = "volume_indice", ["weightKg"] = "peso_kg", ["lengthCm"] = "comprimento_cm", ["widthCm"] = "largura_cm", ["heightCm"] = "altura_cm",
    };

    /// <summary>Coluna e linha de um campo do domínio (JSON Pointer do ShipmentInput/PickupInput).</summary>
    public static (string Column, int Line) Locate(string kind, string field, IReadOnlyList<ParsedRow> group)
    {
        var parts = field.Trim('/').Split('/');
        var first = group[0].Line;
        string Contact(string side, string? sub, string? leaf)
        {
            var prefix = kind == ImportKinds.Shipments && side == "origin" ? "origem_" : "";
            var nameCol = kind == ImportKinds.Pickups ? "remetente" : side == "origin" ? "origem_nome" : "destinatario";
            return sub switch
            {
                "name" or null => nameCol,
                "phone" => prefix + "telefone",
                "email" => prefix + "email",
                "address" => prefix + (leaf is not null && AddressFields.TryGetValue(leaf, out var a) ? a : "logradouro"),
                _ => nameCol,
            };
        }
        switch (parts[0])
        {
            case "ref": return ("referencia", first);
            case "serviceId": return ("servico", first);
            case "origin" or "destination":
                return (Contact(parts[0], parts.ElementAtOrDefault(1), parts.ElementAtOrDefault(2)), first);
            case "window":
                return (parts.ElementAtOrDefault(1) == "endAt" ? "janela_fim" : "janela_inicio", first);
            case "expectedVolumes": return ("volumes_previstos", first);
            case "notes": return ("observacao", first);
            case "volumes":
            {
                var ordered = group.OrderBy(r => r.VolumeIndex).ToList();
                var line = int.TryParse(parts.ElementAtOrDefault(1), NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i < ordered.Count
                    ? ordered[i].Line : first;
                var leaf = parts.ElementAtOrDefault(2);
                return (leaf is not null && VolumeFields.TryGetValue(leaf, out var col) ? col : "volume_indice", line);
            }
            default: return ("", first);
        }
    }

    /// <summary>Erros do comando de domínio (problem+json) traduzidos para coluna e linha do arquivo.</summary>
    public static Dictionary<int, List<ImportFieldError>> FromProblem(ProblemException pe, string kind, IReadOnlyList<ParsedRow> group)
    {
        var columns = ImportTemplates.For(kind).ToDictionary(c => c.Name, StringComparer.Ordinal);
        var byLine = group.ToDictionary(r => r.Line, _ => new List<ImportFieldError>());
        var first = group[0];
        if (pe.Code == "REFERENCIA_DUPLICADA")
        {
            byLine[first.Line].Add(new("/referencia", "duplicada", pe.Message, first.Line, Clip(first.Reference ?? "", 60)));
        }
        else if (pe.Errors is { Count: > 0 } errors)
        {
            foreach (var e in errors)
            {
                var (col, line) = Locate(kind, e.Field, group);
                var row = group.First(r => r.Line == line);
                var value = col.Length > 0 && columns.TryGetValue(col, out var c) && row.Get(col) is { } v ? Safe(c, v) : null;
                byLine[line].Add(new(col.Length > 0 ? "/" + col : "/linha", e.Code, e.Message, line, value));
            }
        }
        else
        {
            byLine[first.Line].Add(new("/linha", pe.Code.ToLowerInvariant().Replace('_', '-'), pe.Message, first.Line));
        }
        foreach (var r in group.Where(r => byLine[r.Line].Count == 0))
            byLine[r.Line].Add(new("/referencia", "grupo-invalido", "Outra linha do mesmo pedido tem erro; o pedido inteiro foi recusado.", r.Line));
        return byLine;
    }

    // ------------------------------------------------------------------------------------------- valores seguros

    /// <summary>
    /// Valor seguro para exibição: dados pessoais mascarados (primeiro caractere + reticências; e-mail mantém o
    /// domínio), demais valores truncados e sem caracteres de controle.
    /// </summary>
    public static string Safe(ImportColumn c, string value)
    {
        var v = new string(value.Where(ch => !char.IsControl(ch)).ToArray()).Trim();
        if (!c.Pii || v.Length == 0) return Clip(v, 60);
        if (c.Type == ColumnType.Email && v.IndexOf('@') is var at and > 0) return v[0] + "***" + Clip(v[at..], 40);
        if (c.Type == ColumnType.Phone) return v.Length <= 4 ? "***" : "***" + v[^4..];
        return v[0] + "***";
    }

    public static string Clip(string v, int max) => v.Length <= max ? v : v[..max] + "…";

    // ------------------------------------------------------------------------------------------- serialização

    private static readonly JsonSerializerOptions Store = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public static string ErrorsJson(IEnumerable<ImportFieldError> errors) => JsonSerializer.Serialize(errors, Store);

    public static List<ImportFieldError> ReadErrors(string json) =>
        JsonSerializer.Deserialize<List<ImportFieldError>>(json, Store) ?? [];

    public static string ValuesJson(Dictionary<string, string> values) => JsonSerializer.Serialize(values, Store);

    public static ParsedRow FromStored(int line, string? reference, int? volumeIndex, string groupKey, string? json) => new()
    {
        Line = line, Reference = reference, VolumeIndex = volumeIndex, GroupKey = groupKey,
        Values = json is null ? new(StringComparer.Ordinal)
            : new Dictionary<string, string>(JsonSerializer.Deserialize<Dictionary<string, string>>(json, Store) ?? [], StringComparer.Ordinal),
    };

    // ------------------------------------------------------------------------------------------- arquivo de erros

    /// <summary>Célula CSV (ponto e vírgula) com aspas quando necessário e neutralização de fórmulas (=, +, -, @).</summary>
    public static string CsvCell(string? v)
    {
        var s = v ?? "";
        if (s.Length > 0 && s[0] is '=' or '+' or '-' or '@' or '\t' or '\r') s = "'" + s;
        return s.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : s;
    }

    public static string CsvLine(IEnumerable<string?> cells) => string.Join(';', cells.Select(CsvCell)) + "\r\n";

    public static readonly Encoding Utf8Bom = new UTF8Encoding(true);
}
