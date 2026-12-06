using LogiFlow.Api.Modules.Operacao.Documentos;
using SkiaSharp;

namespace LogiFlow.Api.Modules.Entregas;

/// <summary>Arquivo anexado ao comprovante, como impresso (hash e horário; ID somente na versão interna).</summary>
public sealed record ProofPrintFile(string Kind, string Mime, string Sha256, string RecordedLocal, Guid? FileId);

/// <summary>Conteúdo impresso do comprovante (projeção já aplicada: cliente sem notas internas nem IDs de objeto).</summary>
public sealed record ProofPrint(
    string Kind, int Revision, string TrackingCode, string ShipmentRef, string Status, string OccurredLocal, string ReceiverName, string Relation,
    string Method, string DestinationLine, IReadOnlyList<string> Volumes, IReadOnlyList<ProofPrintFile> Files, string? InternalNotes, string? PublishedLocal,
    string IssuedLocal, bool Internal, Guid? ProofId);

/// <summary>
/// PDF A4 do comprovante (RNF-19): título, código de rastreio em Code 128 (conferível por leitor), revisão e situação em
/// cada página, recebedor, relação, método, volumes e hash dos anexos. Fontes incorporadas (Liberation Sans) do PK-04.
/// A versão do cliente omite observações internas e identificadores de objetos (RN-18-03, TE-18-02).
/// </summary>
public static class ProofRenderer
{
    public const string TemplateVersion = "pk09-comprovante-v1";
    private const float Mm = 72f / 25.4f;
    public const float A4Width = 210 * Mm;
    public const float A4Height = 297 * Mm;
    private const float Safe = 3 * Mm;

    private static readonly Lazy<SKTypeface> Regular = new(() => Load("LiberationSans-Regular.ttf"));
    private static readonly Lazy<SKTypeface> Bold = new(() => Load("LiberationSans-Bold.ttf"));

    private static SKTypeface Load(string file)
    {
        var asm = typeof(ProofRenderer).Assembly;
        var name = asm.GetManifestResourceNames().Single(n => n.EndsWith(file, StringComparison.Ordinal));
        using var s = asm.GetManifestResourceStream(name)!;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return SKTypeface.FromData(SKData.CreateCopy(ms.ToArray())) ?? throw new InvalidOperationException("Fonte inválida: " + file);
    }

    public static string Title(string kind) => kind == ProofKinds.Return ? "COMPROVANTE DE DEVOLUÇÃO" : "COMPROVANTE DE ENTREGA";

    public static byte[] Render(ProofPrint p)
    {
        using var ms = new MemoryStream();
        using (var doc = SKDocument.CreatePdf(ms, new SKDocumentPdfMetadata
               {
                   Title = $"Comprovante {p.TrackingCode} rev. {p.Revision}", Creator = "LogiFlow", Producer = "LogiFlow " + TemplateVersion,
                   RasterDpi = 300, EncodingQuality = 100,
               }))
        {
            Draw(doc, p);
        }
        return ms.ToArray();
    }

    private static void Draw(SKDocument doc, ProofPrint p)
    {
        var canvas = doc.BeginPage(A4Width, A4Height);
        using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        var x = Safe + 12 * Mm;
        var right = A4Width - Safe - 12 * Mm;
        var w = right - x;
        var y = Safe + 14 * Mm;

        void Text(string text, float tx, float ty, float size, bool bold = false, SKTextAlign align = SKTextAlign.Left)
        {
            using var font = new SKFont(bold ? Bold.Value : Regular.Value, size) { Subpixel = true };
            canvas.DrawText(text, tx, ty, align, font, ink);
        }
        float Wrap(string text, float tx, float ty, float width, float size, bool bold = false)
        {
            using var font = new SKFont(bold ? Bold.Value : Regular.Value, size) { Subpixel = true };
            var line = "";
            foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = line.Length == 0 ? word : line + " " + word;
                if (font.MeasureText(candidate) > width && line.Length > 0)
                {
                    canvas.DrawText(line, tx, ty, SKTextAlign.Left, font, ink);
                    ty += size * 1.35f;
                    line = word;
                }
                else line = candidate;
            }
            if (line.Length > 0)
            {
                canvas.DrawText(line, tx, ty, SKTextAlign.Left, font, ink);
                ty += size * 1.35f;
            }
            return ty;
        }
        void Line(float y1, float width = 0.6f)
        {
            using var lp = new SKPaint { Color = SKColors.Black, StrokeWidth = width, IsStroke = true };
            canvas.DrawLine(x, y1, right, y1, lp);
        }

        Text(Title(p.Kind), x, y, 16, true);
        Text($"Revisão {p.Revision}", right, y, 12, true, SKTextAlign.Right);
        y += 6 * Mm;
        Text(p.Internal ? "Via interna · contém observações operacionais" : "Via do cliente", x, y, 9);
        Text($"Situação: {p.Status}", right, y, 9, false, SKTextAlign.Right);
        y += 6 * Mm;
        var bars = Code128.Encode(p.TrackingCode);
        var module = Math.Min(0.33f * Mm, w / bars.Length);
        using (var bp = new SKPaint { Color = SKColors.Black, IsAntialias = false })
        {
            for (var i = 0; i < bars.Length; i++)
            {
                if (!bars[i]) continue;
                var start = i;
                while (i + 1 < bars.Length && bars[i + 1]) i++;
                canvas.DrawRect(x + start * module, y, (i - start + 1) * module, 12 * Mm, bp);
            }
        }
        y += 12 * Mm + 4 * Mm;
        Text(p.TrackingCode, x, y, 10, true);
        y += 3 * Mm;
        Line(y);
        y += 8 * Mm;

        (string Label, string Value)[] pairs =
        [
            ("Pedido", p.ShipmentRef), ("Código de rastreio", p.TrackingCode),
            ("Ocorrido em", p.OccurredLocal), ("Método", p.Method),
            ("Recebedor", p.ReceiverName), ("Relação com o destinatário", p.Relation),
            ("Destino", p.DestinationLine), ("Publicado em", p.PublishedLocal ?? "—"),
        ];
        var col = w / 2;
        for (var i = 0; i < pairs.Length; i++)
        {
            var cx = x + (i % 2) * col;
            if (i % 2 == 0 && i > 0) y += 12 * Mm;
            Text(pairs[i].Label.ToUpperInvariant(), cx, y, 7);
            Wrap(pairs[i].Value, cx, y + 4.5f * Mm, col - 4 * Mm, 10, true);
        }
        y += 14 * Mm;
        Line(y, 0.3f);
        y += 7 * Mm;
        Text($"VOLUMES ({p.Volumes.Count})", x, y, 9, true);
        y += 5 * Mm;
        y = Wrap(p.Volumes.Count == 0 ? "—" : string.Join("   ", p.Volumes), x, y, w, 9);
        y += 4 * Mm;
        Text($"EVIDÊNCIAS ANEXADAS ({p.Files.Count})", x, y, 9, true);
        y += 5 * Mm;
        if (p.Files.Count == 0) y = Wrap("Registro manual sem arquivo anexado.", x, y, w, 9);
        foreach (var f in p.Files)
        {
            var id = p.Internal && f.FileId is { } fid ? $" · arquivo {fid}" : "";
            y = Wrap($"{f.Kind} ({f.Mime}) · SHA-256 {f.Sha256} · registrado em {f.RecordedLocal}{id}", x, y, w, 8);
            if (y > A4Height - Safe - 60 * Mm) break;
        }
        if (p.Internal && !string.IsNullOrWhiteSpace(p.InternalNotes))
        {
            y += 4 * Mm;
            Text("OBSERVAÇÕES INTERNAS", x, y, 9, true);
            y += 5 * Mm;
            y = Wrap(p.InternalNotes!, x, y, w, 9);
        }
        y += 6 * Mm;
        Wrap("A assinatura capturada é evidência operacional. Documento de identidade completo não é coletado. " +
             "Confira o código de rastreio pelo leitor e a revisão vigente no portal.", x, y, w, 8);

        Line(A4Height - Safe - 12 * Mm, 0.3f);
        var footer = $"{p.TrackingCode} · revisão {p.Revision} · emitido em {p.IssuedLocal} · {TemplateVersion}";
        if (p.Internal && p.ProofId is { } pid) footer += $" · {pid}";
        Text(footer, x, A4Height - Safe - 7 * Mm, 7);
        doc.EndPage();
    }
}
