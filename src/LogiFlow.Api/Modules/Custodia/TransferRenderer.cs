using SkiaSharp;

namespace LogiFlow.Api.Modules.Custodia;

/// <summary>Linha da relação de transferência (sem PII: códigos opacos).</summary>
public sealed record TransferSheetLine(int Ordinal, string Code, string TrackingCode);

/// <summary>Snapshot do embarque para a relação A4 numerada (M13 · detalhes operacionais).</summary>
public sealed record TransferSheet(
    string Number, string FromBranch, string FromDepot, string ToBranch, string ToDepot, string Responsible, string ShippedAtLocal,
    string IssuedAtLocal, IReadOnlyList<TransferSheetLine> Lines);

/// <summary>Relação A4 da transferência embarcada: origem, destino, responsável, hora real, códigos e totais.</summary>
public static class TransferRenderer
{
    public const string TemplateVersion = "pk07-v1";
    private const float Mm = 72f / 25.4f;
    private const float Width = 210 * Mm;
    private const float Height = 297 * Mm;
    private const float Margin = 15 * Mm;
    private const int LinesPerPage = 38;

    private static readonly Lazy<SKTypeface> Regular = new(() => Load("LiberationSans-Regular.ttf"));
    private static readonly Lazy<SKTypeface> Bold = new(() => Load("LiberationSans-Bold.ttf"));

    private static SKTypeface Load(string file)
    {
        var asm = typeof(TransferRenderer).Assembly;
        var name = asm.GetManifestResourceNames().Single(n => n.EndsWith(file, StringComparison.Ordinal));
        using var s = asm.GetManifestResourceStream(name)!;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return SKTypeface.FromData(SKData.CreateCopy(ms.ToArray())) ?? throw new InvalidOperationException("Fonte inválida: " + file);
    }

    public static byte[] Render(TransferSheet d)
    {
        using var ms = new MemoryStream();
        var meta = new SKDocumentPdfMetadata
        {
            Title = "Relação de transferência " + d.Number, Creator = "LogiFlow", Producer = "LogiFlow " + TemplateVersion, RasterDpi = 300,
        };
        using (var doc = SKDocument.CreatePdf(ms, meta))
        {
            using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true, StrokeWidth = 0.6f };
            using var box = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 0.5f, IsAntialias = true };
            var pages = Math.Max(1, (int)Math.Ceiling(d.Lines.Count / (double)LinesPerPage));
            for (var p = 0; p < pages; p++)
            {
                var c = doc.BeginPage(Width, Height);
                var y = Margin + 6 * Mm;
                Text(c, ink, "Relação de transferência entre unidades", Margin, y, 15, true);
                Text(c, ink, d.Number, Width - Margin, y, 13, true, SKTextAlign.Right);
                y += 8 * Mm;
                foreach (var (label, value) in new[]
                         {
                             ("Origem", $"{d.FromBranch} · {d.FromDepot}"), ("Destino", $"{d.ToBranch} · {d.ToDepot}"),
                             ("Responsável", d.Responsible), ("Embarque (hora real)", d.ShippedAtLocal),
                         })
                {
                    Text(c, ink, label, Margin, y, 9, true);
                    Text(c, ink, value, Margin + 45 * Mm, y, 10);
                    y += 5.5f * Mm;
                }
                y += 3 * Mm;
                c.DrawLine(Margin, y, Width - Margin, y, ink);
                y += 6 * Mm;
                Text(c, ink, "Nº", Margin, y, 9, true);
                Text(c, ink, "Código do volume", Margin + 15 * Mm, y, 9, true);
                Text(c, ink, "Rastreio da encomenda", Margin + 80 * Mm, y, 9, true);
                Text(c, ink, "Conferido no destino", Width - Margin, y, 9, true, SKTextAlign.Right);
                y += 2 * Mm;
                c.DrawLine(Margin, y, Width - Margin, y, ink);
                y += 5 * Mm;
                foreach (var line in d.Lines.Skip(p * LinesPerPage).Take(LinesPerPage))
                {
                    Text(c, ink, line.Ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture), Margin, y, 9);
                    Text(c, ink, line.Code, Margin + 15 * Mm, y, 10, true);
                    Text(c, ink, line.TrackingCode, Margin + 80 * Mm, y, 9);
                    c.DrawRect(Width - Margin - 4 * Mm, y - 3.2f * Mm, 4 * Mm, 4 * Mm, box);
                    y += 5.8f * Mm;
                }
                var footer = Height - Margin;
                if (p == pages - 1)
                {
                    Text(c, ink, $"Total de volumes: {d.Lines.Count}", Margin, footer - 18 * Mm, 11, true);
                    c.DrawLine(Margin, footer - 6 * Mm, Margin + 70 * Mm, footer - 6 * Mm, ink);
                    Text(c, ink, "Recebido por (destino)", Margin, footer - 2 * Mm, 8);
                    c.DrawLine(Width - Margin - 70 * Mm, footer - 6 * Mm, Width - Margin, footer - 6 * Mm, ink);
                    Text(c, ink, "Data e hora do recebimento", Width - Margin - 70 * Mm, footer - 2 * Mm, 8);
                }
                Text(c, ink, $"Emitida em {d.IssuedAtLocal} · página {p + 1} de {pages}", Width - Margin, footer + 6 * Mm, 7, false, SKTextAlign.Right);
                doc.EndPage();
            }
        }
        return ms.ToArray();
    }

    private static void Text(SKCanvas c, SKPaint ink, string text, float x, float y, float size, bool bold = false, SKTextAlign align = SKTextAlign.Left)
    {
        using var font = new SKFont(bold ? Bold.Value : Regular.Value, size) { Subpixel = true };
        c.DrawText(text, x, y, align, font, ink);
    }
}
