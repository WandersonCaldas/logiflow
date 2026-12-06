using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using LogiFlow.Api.Infrastructure.Http;
using SkiaSharp;

namespace LogiFlow.Api.Modules.Notificacoes.Files;

/// <summary>
/// Validação de conteúdo (docs/fundacao/seguranca.md): assinatura por sniffing, extensão e MIME declarado
/// coerentes, limites por tipo, dimensões de imagem, páginas de PDF e descompactação de XLSX.
/// </summary>
public static partial class FileInspector
{
    public const long MiB = 1024 * 1024;
    public const long MaxUpload = 15 * MiB;
    public const long MaxPixels = 24_000_000;
    public const int MaxPdfPages = 50;
    public const long MaxXlsxUncompressed = 100 * MiB;
    public const int MaxXlsxEntries = 10_000;

    public sealed record Spec(FileKind Kind, string Mime, string Extension, long MaxBytes, string[] DeclaredMimes);

    public static readonly IReadOnlyDictionary<FileKind, Spec> Specs = new Dictionary<FileKind, Spec>
    {
        [FileKind.Jpeg] = new(FileKind.Jpeg, "image/jpeg", "jpg", 10 * MiB, ["image/jpeg", "image/jpg", "image/pjpeg"]),
        [FileKind.Png] = new(FileKind.Png, "image/png", "png", 10 * MiB, ["image/png"]),
        [FileKind.Pdf] = new(FileKind.Pdf, "application/pdf", "pdf", 15 * MiB, ["application/pdf"]),
        [FileKind.Csv] = new(FileKind.Csv, "text/csv", "csv", 10 * MiB, ["text/csv", "text/plain", "application/csv", "application/vnd.ms-excel"]),
        [FileKind.Xlsx] = new(FileKind.Xlsx, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "xlsx", 10 * MiB,
            ["application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"]),
    };

    private static readonly Dictionary<string, FileKind> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["jpg"] = FileKind.Jpeg, ["jpeg"] = FileKind.Jpeg, ["png"] = FileKind.Png, ["pdf"] = FileKind.Pdf,
        ["csv"] = FileKind.Csv, ["xlsx"] = FileKind.Xlsx,
    };

    public static ProblemException Unsupported(string detail = "Formato não suportado para esta finalidade.") =>
        new(415, "TIPO_NAO_SUPORTADO", detail);

    public static ProblemException TooLarge(long max) =>
        new(413, "ARQUIVO_GRANDE", $"O arquivo excede o tamanho permitido de {max / MiB} MiB.");

    /// <summary>Tipo pela extensão do nome original (somente para coerência; nunca decide sozinho).</summary>
    public static FileKind? KindFromName(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot < 0 ? null : Extensions.TryGetValue(name[(dot + 1)..], out var k) ? k : null;
    }

    /// <summary>Inspeciona o conteúdo já gravado em arquivo temporário. Lança 413/415 conforme a violação.</summary>
    public static Spec Inspect(Stream content, string originalName, string? declaredMime, IReadOnlySet<FileKind> allowed)
    {
        var byName = KindFromName(originalName) ?? throw Unsupported("Extensão não suportada.");
        var sniffed = Sniff(content) ?? throw Unsupported("Conteúdo não corresponde a um formato aceito.");
        if (sniffed != byName) throw Unsupported("A extensão não corresponde ao conteúdo do arquivo.");
        if (!allowed.Contains(sniffed)) throw Unsupported();
        var spec = Specs[sniffed];
        var declared = (declaredMime ?? "").Split(';')[0].Trim().ToLowerInvariant();
        if (declared.Length > 0 && declared != "application/octet-stream" && !spec.DeclaredMimes.Contains(declared))
            throw Unsupported("O tipo informado não corresponde ao conteúdo do arquivo.");
        if (content.Length > spec.MaxBytes) throw TooLarge(spec.MaxBytes);
        if (content.Length == 0) throw Unsupported("Arquivo vazio.");

        content.Position = 0;
        switch (sniffed)
        {
            case FileKind.Jpeg or FileKind.Png: CheckImage(content); break;
            case FileKind.Pdf: CheckPdf(content); break;
            case FileKind.Csv: CheckCsv(content); break;
            case FileKind.Xlsx: CheckXlsx(content); break;
        }
        content.Position = 0;
        return spec;
    }

    public static FileKind? Sniff(Stream s)
    {
        s.Position = 0;
        Span<byte> h = stackalloc byte[8];
        var n = s.ReadAtLeast(h, 8, throwOnEndOfStream: false);
        s.Position = 0;
        if (n >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF) return FileKind.Jpeg;
        if (n >= 8 && h.SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return FileKind.Png;
        if (n >= 5 && h[..5].SequenceEqual("%PDF-"u8)) return FileKind.Pdf;
        if (n >= 4 && h[0] == 0x50 && h[1] == 0x4B && h[2] == 0x03 && h[3] == 0x04) return IsXlsx(s) ? FileKind.Xlsx : null;
        return LooksLikeText(s) ? FileKind.Csv : null;
    }

    private static bool IsXlsx(Stream s)
    {
        try
        {
            s.Position = 0;
            using var zip = new ZipArchive(s, ZipArchiveMode.Read, leaveOpen: true);
            return zip.GetEntry("[Content_Types].xml") is not null && zip.GetEntry("xl/workbook.xml") is not null;
        }
        catch (InvalidDataException)
        {
            return false;
        }
        finally
        {
            s.Position = 0;
        }
    }

    private static bool LooksLikeText(Stream s)
    {
        s.Position = 0;
        var buf = new byte[Math.Min(s.Length, 8192)];
        var n = s.ReadAtLeast(buf, buf.Length, throwOnEndOfStream: false);
        s.Position = 0;
        if (n == 0) return false;
        foreach (var b in buf.AsSpan(0, n))
            if (b == 0 || (b < 0x20 && b is not (0x09 or 0x0A or 0x0D))) return false;
        return true;
    }

    private static void CheckImage(Stream s)
    {
        using var codec = SKCodec.Create(new SKManagedStream(s, disposeManagedStream: false))
                          ?? throw Unsupported("Imagem inválida ou corrompida.");
        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0) throw Unsupported("Imagem inválida ou corrompida.");
        if ((long)info.Width * info.Height > MaxPixels)
            throw new ProblemException(413, "ARQUIVO_GRANDE", "A imagem excede 24 megapixels.");
    }

    [GeneratedRegex(@"/Type\s*/Page(?![A-Za-z])")]
    private static partial Regex PageRegex();

    [GeneratedRegex(@"/Count\s+(\d{1,9})")]
    private static partial Regex CountRegex();

    private static void CheckPdf(Stream s)
    {
        s.Position = 0;
        using var r = new StreamReader(s, Encoding.Latin1, false, 81920, leaveOpen: true);
        var text = r.ReadToEnd();
        var tail = text.Length > 2048 ? text[^2048..] : text;
        if (!tail.Contains("%%EOF", StringComparison.Ordinal)) throw Unsupported("PDF inválido ou incompleto.");
        var pages = PageRegex().Count(text);
        var declared = CountRegex().Matches(text).Select(m => long.Parse(m.Groups[1].Value)).DefaultIfEmpty(0).Max();
        if (pages > MaxPdfPages || declared > MaxPdfPages)
            throw new ProblemException(413, "ARQUIVO_GRANDE", $"O PDF excede {MaxPdfPages} páginas.");
    }

    private static void CheckCsv(Stream s)
    {
        // BOM UTF-8 é pulado manualmente: com detectEncodingFromByteOrderMarks o StreamReader troca o decodificador
        // estrito por um tolerante (substitui bytes inválidos em vez de falhar). BOM UTF-16/32 falha como UTF-8 inválido.
        s.Position = 0;
        Span<byte> bom = stackalloc byte[3];
        var read = s.ReadAtLeast(bom, 3, throwOnEndOfStream: false);
        s.Position = read == 3 && bom.SequenceEqual(Utf8Bom) ? 3 : 0;
        var strict = new UTF8Encoding(false, throwOnInvalidBytes: true);
        using var r = new StreamReader(s, strict, false, 81920, leaveOpen: true);
        var buf = new char[81920];
        try
        {
            int n;
            while ((n = r.Read(buf, 0, buf.Length)) > 0)
                foreach (var ch in buf.AsSpan(0, n))
                    if (char.IsControl(ch) && ch is not ('\t' or '\r' or '\n'))
                        throw Unsupported("CSV com caracteres de controle não é aceito.");
        }
        catch (DecoderFallbackException)
        {
            throw Unsupported("CSV deve estar em UTF-8.");
        }
    }

    /// <summary>
    /// XLSX: descompactação real limitada a 100 MiB (proteção contra bomba), sem macros, vínculos externos ou
    /// fórmulas.
    /// </summary>
    private static void CheckXlsx(Stream s)
    {
        s.Position = 0;
        using var zip = new ZipArchive(s, ZipArchiveMode.Read, leaveOpen: true);
        if (zip.Entries.Count > MaxXlsxEntries) throw Unsupported("Planilha com estrutura inválida.");
        long total = 0;
        var buf = new byte[81920];
        foreach (var e in zip.Entries)
        {
            var name = e.FullName;
            if (name.Contains("..", StringComparison.Ordinal) || name.StartsWith('/'))
                throw Unsupported("Planilha com estrutura inválida.");
            if (name.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("xl/externalLinks/", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("xl/embeddings/", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("xl/activeX/", StringComparison.OrdinalIgnoreCase))
                throw Unsupported("Planilhas com macros, objetos ou vínculos externos não são aceitas.");
            var isSheet = name.StartsWith("xl/worksheets/", StringComparison.OrdinalIgnoreCase) &&
                          name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase);
            using var es = e.Open();
            var carry = Array.Empty<byte>();
            int n;
            while ((n = es.Read(buf, 0, buf.Length)) > 0)
            {
                total += n;
                if (total > MaxXlsxUncompressed)
                    throw new ProblemException(413, "ARQUIVO_GRANDE", "A planilha descompactada excede 100 MiB.");
                if (!isSheet) continue;
                var window = carry.Concat(buf.Take(n)).ToArray();
                if (HasFormula(window)) throw Unsupported("Planilhas com fórmulas não são aceitas.");
                carry = window[Math.Max(0, window.Length - FormulaCarry)..];
            }
        }
    }

    private static ReadOnlySpan<byte> Utf8Bom => [0xEF, 0xBB, 0xBF];

    /// <summary>Bytes mantidos entre janelas de leitura: cobre um nome de elemento com prefixo partido na fronteira.</summary>
    private const int FormulaCarry = 64;

    /// <summary>
    /// Elemento de fórmula da SpreadsheetML com ou sem prefixo de namespace (<c>&lt;f&gt;</c>, <c>&lt;f r="..."&gt;</c>,
    /// <c>&lt;f/&gt;</c>, <c>&lt;x:f&gt;</c>, <c>&lt;x:f t="shared"/&gt;</c>): nome local exatamente <c>f</c>. Nome sem
    /// delimitador no fim da janela é ignorado aqui e reavaliado na próxima janela (carry).
    /// </summary>
    private static bool HasFormula(ReadOnlySpan<byte> data)
    {
        for (var i = data.IndexOf((byte)'<'); i >= 0;)
        {
            var start = i + 1;
            var end = start;
            while (end < data.Length && !IsNameEnd(data[end])) end++;
            if (end < data.Length)
            {
                var name = data[start..end];
                var colon = name.LastIndexOf((byte)':');
                var local = colon >= 0 ? name[(colon + 1)..] : name;
                if (local.Length == 1 && local[0] == (byte)'f') return true;
            }
            var next = data[start..].IndexOf((byte)'<');
            i = next < 0 ? -1 : start + next;
        }
        return false;
    }

    private static bool IsNameEnd(byte b) => b is (byte)'>' or (byte)'/' or (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or (byte)'<';

    /// <summary>Nome higienizado (sem caminho do usuário), com extensão canônica do tipo detectado.</summary>
    public static string SafeName(string original, Spec spec)
    {
        var name = original.Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        var dot = name.LastIndexOf('.');
        var stem = dot > 0 ? name[..dot] : name;
        var sb = new StringBuilder();
        foreach (var ch in stem.Normalize(NormalizationForm.FormC))
            sb.Append(char.IsLetterOrDigit(ch) || ch is '-' or '_' or ' ' ? ch : '_');
        var clean = Regex.Replace(sb.ToString().Trim(' ', '_', '.'), "[ _]{2,}", "_");
        if (clean.Length == 0) clean = "arquivo";
        if (clean.Length > 120) clean = clean[..120];
        return $"{clean}.{spec.Extension}";
    }
}
