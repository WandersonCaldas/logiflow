using System.Globalization;
using SkiaSharp;

namespace LogiFlow.Api.Modules.Operacao.Documentos;

/// <summary>Linha de volume na minuta.</summary>
public sealed record WaybillVolume(int Ordinal, string Code, string WeightKg, string Dimensions);

/// <summary>Conteúdo da minuta (RN-11-01): documento operacional sem valor fiscal.</summary>
public sealed record WaybillData(
    string Number, int Revision, int? SupersedesRevision, string IssuedAtLocal, string BranchCode, string BranchName, string ClientName,
    string Ref, string TrackingCode, string ServiceName, string? WindowText, string SenderName, string SenderAddress, string RecipientName,
    string RecipientAddress, IReadOnlyList<WaybillVolume> Volumes, string TotalWeightKg, string? Notes, string? Reason);

/// <summary>Conteúdo da etiqueta (RN-11-02): código opaco nas duas simbologias, sequência, filial e roteamento.</summary>
public sealed record LabelData(
    string VolumeCode, int Ordinal, int Total, string BranchCode, string RoutingSummary, string? RecipientName, string? RecipientAddress,
    string Ref, string TrackingCode, string WeightKg, int Revision, string IssuedAtLocal);

/// <summary>
/// Renderização PDF (SkiaSharp) com fontes incorporadas (Liberation Sans, SIL OFL 1.1), área segura de 3 mm,
/// Code 128 e QR em escala real com zona silenciosa. Formatos: A4 (minuta) e 100×150 mm (etiqueta).
/// </summary>
public static class DocumentRenderer
{
    public const string TemplateVersion = "pk04-v1";
    private const float Mm = 72f / 25.4f;
    public const float A4Width = 210 * Mm;
    public const float A4Height = 297 * Mm;
    public const float LabelWidth = 100 * Mm;
    public const float LabelHeight = 150 * Mm;
    private const float Safe = 3 * Mm;

    private static readonly Lazy<SKTypeface> Regular = new(() => Load("LiberationSans-Regular.ttf"));
    private static readonly Lazy<SKTypeface> Bold = new(() => Load("LiberationSans-Bold.ttf"));

    private static SKTypeface Load(string file)
    {
        var asm = typeof(DocumentRenderer).Assembly;
        var name = asm.GetManifestResourceNames().Single(n => n.EndsWith(file, StringComparison.Ordinal));
        using var s = asm.GetManifestResourceStream(name)!;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return SKTypeface.FromData(SKData.CreateCopy(ms.ToArray())) ?? throw new InvalidOperationException("Fonte inválida: " + file);
    }

    private static SKDocumentPdfMetadata Metadata(string title) => new()
    {
        Title = title, Creator = "LogiFlow", Producer = "LogiFlow " + TemplateVersion, RasterDpi = 300, EncodingQuality = 100,
    };

    // ------------------------------------------------------------------------------------------- minuta A4

    public static byte[] Waybill(WaybillData d)
    {
        using var ms = new MemoryStream();
        using (var doc = SKDocument.CreatePdf(ms, Metadata("Minuta " + d.Number)))
        {
            var page = new Page(doc, A4Width, A4Height);
            var x = Safe + 9 * Mm;
            var right = A4Width - Safe - 9 * Mm;
            var w = right - x;
            var y = Safe + 12 * Mm;

            page.Text("MINUTA OPERACIONAL", x, y, 16, true);
            page.Text($"Nº {d.Number} · revisão {d.Revision}", right, y, 12, true, SKTextAlign.Right);
            y += 6 * Mm;
            page.Text("Documento operacional sem valor fiscal.", x, y, 9);
            page.Text($"Emitida em {d.IssuedAtLocal}", right, y, 9, false, SKTextAlign.Right);
            if (d.SupersedesRevision is { } prev)
            {
                y += 5 * Mm;
                page.Text($"Esta revisão substitui a revisão {prev}." + (d.Reason is null ? "" : " Motivo: " + d.Reason), x, y, 9, true);
            }
            y += 4 * Mm;
            page.Line(x, y, right, y);
            y += 7 * Mm;

            y = page.Pairs(x, y, w, [
                ("Filial", $"{d.BranchCode} · {d.BranchName}"), ("Cliente", d.ClientName), ("Referência", d.Ref), ("Rastreio", d.TrackingCode),
                ("Serviço", d.ServiceName), ("Janela", d.WindowText ?? "Sem janela definida"),
            ]);
            y += 3 * Mm;
            var half = (w - 6 * Mm) / 2;
            var y1 = page.Block("REMETENTE", d.SenderName, d.SenderAddress, x, y, half);
            var y2 = page.Block("DESTINATÁRIO", d.RecipientName, d.RecipientAddress, x + half + 6 * Mm, y, half);
            y = Math.Max(y1, y2) + 5 * Mm;

            page.Text($"VOLUMES ({d.Volumes.Count}) · peso total {d.TotalWeightKg} kg", x, y, 11, true);
            y += 6 * Mm;
            float[] cols = [x, x + 18 * Mm, x + 70 * Mm, x + 105 * Mm];
            string[] head = ["Vol.", "Código", "Peso (kg)", "Dimensões (cm)"];
            for (var i = 0; i < head.Length; i++) page.Text(head[i], cols[i], y, 9, true);
            y += 2 * Mm;
            page.Line(x, y, right, y);
            y += 5 * Mm;
            foreach (var v in d.Volumes)
            {
                if (y > A4Height - Safe - 40 * Mm)
                {
                    page.Next();
                    y = Safe + 15 * Mm;
                    page.Text($"Minuta {d.Number} · revisão {d.Revision} (continuação)", x, y, 9, true);
                    y += 8 * Mm;
                }
                page.Text($"{v.Ordinal}/{d.Volumes.Count}", cols[0], y, 9);
                page.Text(v.Code, cols[1], y, 9);
                page.Text(v.WeightKg, cols[2], y, 9);
                page.Text(v.Dimensions, cols[3], y, 9);
                y += 5 * Mm;
            }
            y += 3 * Mm;
            page.Text("ORIENTAÇÕES DE MANUSEIO", x, y, 10, true);
            y += 5 * Mm;
            y = page.Wrap("Confira a quantidade de volumes e a integridade das embalagens na entrega e no recebimento. Não empilhe sobre volumes " +
                          "frágeis. Leia a etiqueta de cada volume na estação de leitura antes de movimentar.", x, y, w, 9);
            if (d.Notes is not null)
            {
                y += 2 * Mm;
                y = page.Wrap("Observações do pedido: " + d.Notes, x, y, w, 9);
            }
            page.Text($"LogiFlow · {TemplateVersion}", x, A4Height - Safe - 6 * Mm, 7);
            page.Close();
        }
        return ms.ToArray();
    }

    // ------------------------------------------------------------------------------------------- etiqueta 100×150

    public static byte[] Label(LabelData d)
    {
        using var ms = new MemoryStream();
        using (var doc = SKDocument.CreatePdf(ms, Metadata("Etiqueta " + d.VolumeCode)))
        {
            var page = new Page(doc, LabelWidth, LabelHeight);
            var x = Safe + 2 * Mm;
            var right = LabelWidth - Safe - 2 * Mm;
            var w = right - x;
            var y = Safe + 7 * Mm;
            page.Text(d.BranchCode, x, y, 16, true);
            page.Text($"VOLUME {d.Ordinal}/{d.Total}", right, y, 16, true, SKTextAlign.Right);
            y += 7 * Mm;
            y = page.Wrap(d.RoutingSummary, x, y, w, 13, true);
            y += 1 * Mm;
            page.Line(x, y, right, y);
            y += 4 * Mm;

            // Code 128: módulo de 0,45 mm (≈ 13 caracteres cabem com zona silenciosa de 10 módulos por lado).
            var bars = Code128.Encode(d.VolumeCode);
            var module = Math.Min(0.45f * Mm, (LabelWidth - 2 * Safe) / bars.Length);
            var barWidth = bars.Length * module;
            var bx = (LabelWidth - barWidth) / 2;
            page.Bars(bars, bx, y, module, 18 * Mm);
            y += 18 * Mm + 5 * Mm;
            page.Text(d.VolumeCode, LabelWidth / 2, y, 14, true, SKTextAlign.Center);
            y += 4 * Mm;

            // QR: módulo de 0,9 mm com zona silenciosa de 4 módulos.
            var qr = QrCode.Encode(d.VolumeCode);
            var qrModule = 0.9f * Mm;
            var qrSide = (qr.Size + 2 * QrCode.QuietZone) * qrModule;
            page.Qr(qr.Modules, x, y, qrModule);
            var tx = x + qrSide + 3 * Mm;
            var ty = y + 6 * Mm;
            page.Text("Referência", tx, ty, 7);
            ty = page.Wrap(d.Ref, tx, ty + 4 * Mm, right - tx, 10, true);
            page.Text("Rastreio", tx, ty + 1 * Mm, 7);
            page.Text(d.TrackingCode, tx, ty + 5 * Mm, 10, true);
            page.Text("Peso", tx, ty + 10 * Mm, 7);
            page.Text(d.WeightKg + " kg", tx, ty + 14 * Mm, 10, true);
            y += qrSide + 2 * Mm;

            if (d.RecipientName is not null)
            {
                page.Line(x, y, right, y);
                y += 4 * Mm;
                page.Text("DESTINATÁRIO", x, y, 7);
                y += 4 * Mm;
                y = page.Wrap(d.RecipientName, x, y, w, 10, true);
                if (d.RecipientAddress is not null) page.Wrap(d.RecipientAddress, x, y, w, 9);
            }
            page.Text($"Rev. {d.Revision} · {d.IssuedAtLocal} · {TemplateVersion}", x, LabelHeight - Safe - 2 * Mm, 6);
            page.Close();
        }
        return ms.ToArray();
    }

    // ------------------------------------------------------------------------------------------- apoio

    private sealed class Page
    {
        private readonly SKDocument _doc;
        private readonly float _w;
        private readonly float _h;
        private SKCanvas _canvas;
        private readonly SKPaint _ink = new() { Color = SKColors.Black, IsAntialias = true };

        public Page(SKDocument doc, float w, float h)
        {
            _doc = doc;
            _w = w;
            _h = h;
            _canvas = doc.BeginPage(w, h);
        }

        public void Next()
        {
            _doc.EndPage();
            _canvas = _doc.BeginPage(_w, _h);
        }

        public void Close() => _doc.EndPage();

        private static SKFont Font(float size, bool bold) => new(bold ? Bold.Value : Regular.Value, size) { Subpixel = true };

        public void Text(string text, float x, float y, float size, bool bold = false, SKTextAlign align = SKTextAlign.Left)
        {
            using var font = Font(size, bold);
            _canvas.DrawText(text, x, y, align, font, _ink);
        }

        public float Wrap(string text, float x, float y, float width, float size, bool bold = false)
        {
            using var font = Font(size, bold);
            var line = "";
            foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = line.Length == 0 ? word : line + " " + word;
                if (font.MeasureText(candidate) > width && line.Length > 0)
                {
                    _canvas.DrawText(line, x, y, SKTextAlign.Left, font, _ink);
                    y += size * 1.3f;
                    line = word;
                }
                else
                {
                    line = candidate;
                }
            }
            if (line.Length > 0)
            {
                _canvas.DrawText(line, x, y, SKTextAlign.Left, font, _ink);
                y += size * 1.3f;
            }
            return y;
        }

        public float Pairs(float x, float y, float width, IReadOnlyList<(string Label, string Value)> pairs)
        {
            var col = width / 2;
            for (var i = 0; i < pairs.Count; i++)
            {
                var cx = x + (i % 2) * col;
                if (i % 2 == 0 && i > 0) y += 11 * Mm;
                Text(pairs[i].Label.ToUpper(CultureInfo.GetCultureInfo("pt-BR")), cx, y, 7);
                Wrap(pairs[i].Value, cx, y + 4.5f * Mm, col - 4 * Mm, 10, true);
            }
            return y + 11 * Mm;
        }

        public float Block(string title, string name, string address, float x, float y, float width)
        {
            using var stroke = new SKPaint { Color = SKColors.Black, IsStroke = true, StrokeWidth = 0.6f, IsAntialias = true };
            Text(title, x + 3 * Mm, y + 5 * Mm, 8, true);
            var end = Wrap(name, x + 3 * Mm, y + 11 * Mm, width - 6 * Mm, 10, true);
            end = Wrap(address, x + 3 * Mm, end, width - 6 * Mm, 9);
            _canvas.DrawRect(x, y, width, end - y, stroke);
            return end;
        }

        public void Line(float x1, float y1, float x2, float y2)
        {
            using var p = new SKPaint { Color = SKColors.Black, StrokeWidth = 0.6f, IsStroke = true };
            _canvas.DrawLine(x1, y1, x2, y2, p);
        }

        public void Bars(bool[] modules, float x, float y, float module, float height)
        {
            using var p = new SKPaint { Color = SKColors.Black, IsAntialias = false };
            for (var i = 0; i < modules.Length; i++)
            {
                if (!modules[i]) continue;
                var start = i;
                while (i + 1 < modules.Length && modules[i + 1]) i++;
                _canvas.DrawRect(x + start * module, y, (i - start + 1) * module, height, p);
            }
        }

        public void Qr(bool[,] modules, float x, float y, float module)
        {
            using var p = new SKPaint { Color = SKColors.Black, IsAntialias = false };
            var size = modules.GetLength(0);
            var q = QrCode.QuietZone;
            for (var r = 0; r < size; r++)
            for (var c = 0; c < size; c++)
                if (modules[r, c]) _canvas.DrawRect(x + (c + q) * module, y + (r + q) * module, module, module, p);
        }
    }
}
