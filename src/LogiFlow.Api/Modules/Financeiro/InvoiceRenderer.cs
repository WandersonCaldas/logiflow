using System.Globalization;
using LogiFlow.Api.Modules.Operacao.Documentos;
using SkiaSharp;

namespace LogiFlow.Api.Modules.Financeiro;

public sealed record InvoiceSnapshotItem(string Description, DateOnly Competence, string Kind, string Amount, string? Reference);

/// <summary>
/// Conteúdo congelado na emissão (RN-21-02): emitente, cliente, período, vencimento, itens e total. Base imutável do PDF
/// (o PDF original é mantido; anonimização posterior não altera documentos emitidos, como nos romaneios, D18).
/// </summary>
public sealed record InvoiceSnapshot(
    string Number, int DocumentVersion, string IssuedAtLocal, string IssuerName, string? IssuerTaxId, string BranchCode, string BranchName,
    string BranchAddress, string ClientCode, string ClientName, string? ClientTaxId, string? ClientAddress, DateOnly PeriodFrom, DateOnly PeriodTo,
    DateOnly DueDate, IReadOnlyList<InvoiceSnapshotItem> Items, string Total, string TemplateVersion,
    // PK-12 · M24: chaves derivadas (hash) do e-mail e do documento de cobrança, só para localizar o titular depois que o
    // cadastro do cliente for anonimizado. Não aparecem no PDF; ausentes em faturas emitidas antes do PK-12.
    IReadOnlyList<string>? ContactKeys = null);

/// <summary>
/// PDF A4 da fatura operacional (RNF-19): emitente, cliente, número com Code 128 conferível, competência, vencimento,
/// itens paginados, total e aviso de caráter operacional. Mesma pilha das minutas e romaneios (SkiaSharp, Liberation
/// Sans embutida do PK-04), área segura de 3 mm, número e versão em todas as páginas.
/// </summary>
public static class InvoiceRenderer
{
    public const string TemplateVersion = "pk10-fatura-v1";
    private const float Mm = 72f / 25.4f;
    public const float A4Width = 210 * Mm;
    public const float A4Height = 297 * Mm;
    private const float Safe = 3 * Mm;

    private static readonly Lazy<SKTypeface> Regular = new(() => Load("LiberationSans-Regular.ttf"));
    private static readonly Lazy<SKTypeface> Bold = new(() => Load("LiberationSans-Bold.ttf"));

    private static SKTypeface Load(string file)
    {
        var asm = typeof(InvoiceRenderer).Assembly;
        var name = asm.GetManifestResourceNames().Single(n => n.EndsWith(file, StringComparison.Ordinal));
        using var s = asm.GetManifestResourceStream(name)!;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return SKTypeface.FromData(SKData.CreateCopy(ms.ToArray())) ?? throw new InvalidOperationException("Fonte inválida: " + file);
    }

    public static string KindLabel(string kind) => kind switch
    {
        ChargeKinds.Freight => "Frete",
        ChargeKinds.Pickup => "Coleta",
        ChargeKinds.Adjustment => "Ajuste",
        ChargeKinds.Redelivery => "Reentrega",
        ChargeKinds.Return => "Devolução",
        _ => kind,
    };

    private static string Brl(string amount) =>
        decimal.TryParse(amount, NumberStyles.Number, CultureInfo.InvariantCulture, out var v)
            ? v.ToString("C2", CultureInfo.GetCultureInfo("pt-BR"))
            : amount;

    private static string Date(DateOnly d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    public static byte[] Render(InvoiceSnapshot d)
    {
        using var ms = new MemoryStream();
        using (var doc = SKDocument.CreatePdf(ms, new SKDocumentPdfMetadata
               {
                   Title = $"Fatura {d.Number}", Creator = "LogiFlow", Producer = "LogiFlow " + TemplateVersion, RasterDpi = 300, EncodingQuality = 100,
               }))
        {
            Draw(doc, d);
        }
        return ms.ToArray();
    }

    private static void Draw(SKDocument doc, InvoiceSnapshot d)
    {
        var page = new Canvas(doc);
        var x = Safe + 9 * Mm;
        var right = A4Width - Safe - 9 * Mm;
        var w = right - x;
        var y = Safe + 12 * Mm;
        var pageNo = 1;

        page.Text("FATURA OPERACIONAL", x, y, 16, true);
        page.Text($"Nº {d.Number}", right, y, 12, true, SKTextAlign.Right);
        y += 6 * Mm;
        page.Text("Documento operacional, sem valor fiscal: não substitui nota fiscal ou boleto.", x, y, 9);
        page.Text($"Emitida em {d.IssuedAtLocal} · versão {d.DocumentVersion}", right, y, 9, false, SKTextAlign.Right);
        y += 5 * Mm;
        var bars = Code128.Encode(d.Number);
        var module = Math.Min(0.33f * Mm, w / bars.Length);
        page.Bars(bars, x, y, module, 12 * Mm);
        y += 12 * Mm + 4 * Mm;
        page.Text(d.Number, x, y, 9, true);
        y += 3 * Mm;
        page.Line(x, y, right, y);
        y += 7 * Mm;

        y = page.Pairs(x, y, w, [
            ("Emitente", d.IssuerName + (d.IssuerTaxId is null ? "" : $" · {d.IssuerTaxId}")),
            ("Filial", $"{d.BranchCode} · {d.BranchName}"),
            ("Cliente", $"{d.ClientCode} · {d.ClientName}" + (d.ClientTaxId is null ? "" : $" · {d.ClientTaxId}")),
            ("Endereço de cobrança", d.ClientAddress ?? "—"),
            ("Competência", $"{Date(d.PeriodFrom)} a {Date(d.PeriodTo.AddDays(-1))}"),
            ("Vencimento", Date(d.DueDate)),
        ]);
        y += 2 * Mm;

        float[] cols = [x, x + 22 * Mm, x + 44 * Mm, right];
        void Header()
        {
            page.Text("Competência", cols[0], y, 8, true);
            page.Text("Tipo", cols[1], y, 8, true);
            page.Text("Descrição", cols[2], y, 8, true);
            page.Text("Valor", cols[3], y, 8, true, SKTextAlign.Right);
            y += 2 * Mm;
            page.Line(x, y, right, y);
            y += 4.5f * Mm;
        }
        void Continue()
        {
            page.Footer($"{d.Number} · v{d.DocumentVersion} · página {pageNo} · {TemplateVersion}", x, right);
            page.Next();
            pageNo++;
            y = Safe + 15 * Mm;
            page.Text($"Fatura {d.Number} (continuação)", x, y, 9, true);
            y += 8 * Mm;
            Header();
        }
        Header();
        foreach (var item in d.Items)
        {
            if (y > A4Height - Safe - 40 * Mm) Continue();
            page.Text(Date(item.Competence), cols[0], y, 9);
            page.Text(KindLabel(item.Kind), cols[1], y, 9);
            var ty = page.Wrap(item.Description + (item.Reference is null ? "" : $" ({item.Reference})"), cols[2], y, cols[3] - cols[2] - 30 * Mm, 9);
            page.Text(Brl(item.Amount), cols[3], y, 9, false, SKTextAlign.Right);
            y = Math.Max(ty, y + 4 * Mm) + 0.5f * Mm;
            page.Line(x, y - 1.5f * Mm, right, y - 1.5f * Mm, 0.3f);
            y += 1.5f * Mm;
        }
        if (y > A4Height - Safe - 45 * Mm) Continue();
        y += 3 * Mm;
        page.Text($"{d.Items.Count} item(ns)", x, y, 9);
        page.Text("TOTAL", cols[3] - 40 * Mm, y, 11, true);
        page.Text(Brl(d.Total), cols[3], y, 11, true, SKTextAlign.Right);
        y += 9 * Mm;
        y = page.Wrap("Baixas, créditos e estornos são registrados no livro da fatura como lançamentos próprios e não alteram este documento. " +
                      "Consulte o saldo atualizado no portal do cliente.", x, y, w, 8);
        page.Footer($"{d.Number} · v{d.DocumentVersion} · página {pageNo} · {TemplateVersion}", x, right);
        page.Close();
    }

    private sealed class Canvas
    {
        private readonly SKDocument _doc;
        private SKCanvas _canvas;
        private readonly SKPaint _ink = new() { Color = SKColors.Black, IsAntialias = true };

        public Canvas(SKDocument doc)
        {
            _doc = doc;
            _canvas = doc.BeginPage(A4Width, A4Height);
        }

        public void Next()
        {
            _doc.EndPage();
            _canvas = _doc.BeginPage(A4Width, A4Height);
        }

        public void Close() => _doc.EndPage();

        private static SKFont Font(float size, bool bold) => new(bold ? Bold.Value : Regular.Value, size) { Subpixel = true };

        public void Text(string text, float x, float y, float size, bool bold = false, SKTextAlign align = SKTextAlign.Left)
        {
            using var font = Font(size, bold);
            _canvas.DrawText(text, x, y, align, font, _ink);
        }

        public void Footer(string text, float x, float right)
        {
            Line(x, A4Height - Safe - 10 * Mm, right, A4Height - Safe - 10 * Mm, 0.3f);
            Text(text, x, A4Height - Safe - 6 * Mm, 7);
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
                if (i % 2 == 0 && i > 0) y += 10 * Mm;
                Text(pairs[i].Label.ToUpperInvariant(), cx, y, 7);
                Wrap(pairs[i].Value, cx, y + 4.5f * Mm, col - 4 * Mm, 10, true);
            }
            return y + 11 * Mm;
        }

        public void Line(float x1, float y1, float x2, float y2, float width = 0.6f)
        {
            using var p = new SKPaint { Color = SKColors.Black, StrokeWidth = width, IsStroke = true };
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
    }
}
