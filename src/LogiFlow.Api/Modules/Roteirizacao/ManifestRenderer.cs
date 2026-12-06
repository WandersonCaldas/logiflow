using LogiFlow.Api.Modules.Operacao.Documentos;
using SkiaSharp;

namespace LogiFlow.Api.Modules.Roteirizacao;

public sealed record SnapshotVolume(Guid VolumeId, Guid ShipmentId, string Code, string WeightKg);

public sealed record SnapshotStop(
    Guid StopId, int Ordinal, string Kind, Guid TargetId, string Label, string WindowText, string EtaLocal, int ServiceMinutes, string? ContactName,
    string? AddressLine, IReadOnlyList<SnapshotVolume> Volumes, string Kg, Guid? ClientId = null, IReadOnlyList<string>? ContactKeys = null);

/// <summary>
/// Conteúdo imutável de uma revisão fechada (RN-15-01): recursos, paradas em sequência, volumes e totais, sem valores
/// financeiros. Referências escopadas (IDs) e conteúdo de impressão.
/// </summary>
public sealed record ManifestSnapshot(
    string Number, int Revision, int? Supersedes, string? Reason, string ClosedAtLocal, DateOnly Date, string BranchCode, string BranchName,
    Guid RouteId, Guid CourierId, string CourierCode, string CourierName, Guid VehicleId, string VehicleCode, string? VehiclePlate,
    string VehicleKind, string StartDepot, string EndDepot, string WindowText, IReadOnlyList<SnapshotStop> Stops, string TotalKg,
    string TotalCubicM, int TotalVolumes, int TotalMinutes, int ReturnMinutes, string TravelFactor, string TravelSpeedKmh, string EngineVersion);

/// <summary>
/// PDF A4 do romaneio (RNF-19): cabeçalho com número, revisão e Code 128 do número, recursos e jornada, sequência de
/// paradas com janela, chegada estimada, contato e volumes, totais e campos de conferência. Fontes incorporadas
/// (Liberation Sans) do PK-04; área segura de 3 mm; continuação paginada com número e revisão em cada página.
/// </summary>
public static class ManifestRenderer
{
    public const string TemplateVersion = "pk08-romaneio-v1";
    private const float Mm = 72f / 25.4f;
    public const float A4Width = 210 * Mm;
    public const float A4Height = 297 * Mm;
    private const float Safe = 3 * Mm;

    private static readonly Lazy<SKTypeface> Regular = new(() => Load("LiberationSans-Regular.ttf"));
    private static readonly Lazy<SKTypeface> Bold = new(() => Load("LiberationSans-Bold.ttf"));

    private static SKTypeface Load(string file)
    {
        var asm = typeof(ManifestRenderer).Assembly;
        var name = asm.GetManifestResourceNames().Single(n => n.EndsWith(file, StringComparison.Ordinal));
        using var s = asm.GetManifestResourceStream(name)!;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return SKTypeface.FromData(SKData.CreateCopy(ms.ToArray())) ?? throw new InvalidOperationException("Fonte inválida: " + file);
    }

    public static byte[] Render(IReadOnlyList<ManifestSnapshot> manifests)
    {
        using var ms = new MemoryStream();
        var title = manifests.Count == 1 ? $"Romaneio {manifests[0].Number} rev. {manifests[0].Revision}" : $"Lote de {manifests.Count} romaneios";
        using (var doc = SKDocument.CreatePdf(ms, new SKDocumentPdfMetadata
               {
                   Title = title, Creator = "LogiFlow", Producer = "LogiFlow " + TemplateVersion, RasterDpi = 300, EncodingQuality = 100,
               }))
        {
            foreach (var m in manifests) Draw(doc, m);
        }
        return ms.ToArray();
    }

    public static byte[] Render(ManifestSnapshot m) => Render([m]);

    private static string KindLabel(string kind) => kind switch
    {
        StopKinds.Pickup => "Coleta",
        StopKinds.Delivery => "Entrega",
        _ => "Retorno",
    };

    private static void Draw(SKDocument doc, ManifestSnapshot d)
    {
        var page = new Canvas(doc);
        var x = Safe + 9 * Mm;
        var right = A4Width - Safe - 9 * Mm;
        var w = right - x;
        var y = Safe + 12 * Mm;
        var pageNo = 1;

        page.Text("ROMANEIO DE CARGA", x, y, 16, true);
        page.Text($"Nº {d.Number} · revisão {d.Revision}", right, y, 12, true, SKTextAlign.Right);
        y += 6 * Mm;
        page.Text("Documento operacional sem valores financeiros.", x, y, 9);
        page.Text($"Fechado em {d.ClosedAtLocal}", right, y, 9, false, SKTextAlign.Right);
        if (d.Supersedes is { } prev)
        {
            y += 5 * Mm;
            y = page.Wrap($"Esta revisão substitui a revisão {prev}." + (d.Reason is null ? "" : " Motivo da reabertura: " + d.Reason), x, y, w, 9, true) - 4 * Mm;
        }
        y += 4 * Mm;
        var bars = Code128.Encode(d.Number);
        var module = Math.Min(0.33f * Mm, w / bars.Length);
        page.Bars(bars, x, y, module, 12 * Mm);
        y += 12 * Mm + 4 * Mm;
        page.Text(d.Number, x, y, 9, true);
        y += 3 * Mm;
        page.Line(x, y, right, y);
        y += 7 * Mm;

        y = page.Pairs(x, y, w, [
            ("Filial", $"{d.BranchCode} · {d.BranchName}"), ("Data", d.Date.ToString("dd/MM/yyyy")),
            ("Entregador", $"{d.CourierCode} · {d.CourierName}"), ("Veículo", $"{d.VehicleCode} · {d.VehicleKind}" + (d.VehiclePlate is null ? "" : $" · {d.VehiclePlate}")),
            ("Depósito de saída", d.StartDepot), ("Depósito de retorno", d.EndDepot),
            ("Jornada", d.WindowText), ("Totais", $"{d.Stops.Count} parada(s) · {d.TotalVolumes} volume(s) · {d.TotalKg} kg · {d.TotalCubicM} m³"),
        ]);
        y = page.Wrap($"Tempo total estimado {d.TotalMinutes} min (retorno {d.ReturnMinutes} min). Estimativas por distância em linha reta × fator " +
                      $"{d.TravelFactor} a {d.TravelSpeedKmh} km/h ({d.EngineVersion}); não substituem as janelas.", x, y, w, 8);
        y += 3 * Mm;

        float[] cols = [x, x + 10 * Mm, x + 30 * Mm, x + 52 * Mm, x + 137 * Mm];
        void Header()
        {
            string[] head = ["Nº", "Tipo", "Chegada", "Parada, contato e endereço", "Volumes"];
            for (var i = 0; i < head.Length; i++) page.Text(head[i], cols[i], y, 8, true);
            y += 2 * Mm;
            page.Line(x, y, right, y);
            y += 4.5f * Mm;
        }
        void Continue()
        {
            page.Footer($"{d.Number} · rev. {d.Revision} · página {pageNo} · {TemplateVersion}", x, right);
            page.Next();
            pageNo++;
            y = Safe + 15 * Mm;
            page.Text($"Romaneio {d.Number} · revisão {d.Revision} (continuação)", x, y, 9, true);
            y += 8 * Mm;
            Header();
        }
        Header();
        foreach (var s in d.Stops)
        {
            var lines = 2 + (s.ContactName is null ? 0 : 1) + (s.AddressLine is null ? 0 : 1) + (s.Volumes.Count + 2) / 3;
            if (y + lines * 4.2f * Mm > A4Height - Safe - 45 * Mm) Continue();
            var top = y;
            page.Text(s.Ordinal.ToString(), cols[0], y, 9, true);
            page.Text(KindLabel(s.Kind), cols[1], y, 9);
            page.Text(s.EtaLocal, cols[2], y, 9);
            var ty = page.Wrap(s.Label, cols[3], y, cols[4] - cols[3] - 2 * Mm, 9, true);
            ty = page.Wrap($"Janela {s.WindowText} · serviço {s.ServiceMinutes} min", cols[3], ty, cols[4] - cols[3] - 2 * Mm, 8);
            if (s.ContactName is not null) ty = page.Wrap(s.ContactName, cols[3], ty, cols[4] - cols[3] - 2 * Mm, 8);
            if (s.AddressLine is not null) ty = page.Wrap(s.AddressLine, cols[3], ty, cols[4] - cols[3] - 2 * Mm, 8);
            var vy = top;
            if (s.Volumes.Count > 0)
            {
                page.Text($"{s.Volumes.Count} vol. · {s.Kg} kg", cols[4], vy, 8, true);
                vy = page.Wrap(string.Join(" ", s.Volumes.Select(v => v.Code)), cols[4], vy + 4 * Mm, right - cols[4], 7);
            }
            else
            {
                page.Text(s.Kind == StopKinds.Pickup ? "a recolher" : "—", cols[4], vy, 8);
                vy += 4 * Mm;
            }
            y = Math.Max(ty, vy) + 1.5f * Mm;
            page.Line(x, y - 1 * Mm, right, y - 1 * Mm, 0.3f);
            y += 2.5f * Mm;
        }

        if (y > A4Height - Safe - 50 * Mm) Continue();
        y += 4 * Mm;
        page.Text("CONFERÊNCIA", x, y, 10, true);
        y += 6 * Mm;
        page.Text("Volumes conferidos na saída: ________   Responsável pela expedição: ______________________________", x, y, 9);
        y += 8 * Mm;
        page.Text("Volumes devolvidos no retorno: ________   Assinatura do entregador: ______________________________", x, y, 9);
        page.Footer($"{d.Number} · rev. {d.Revision} · página {pageNo} · {TemplateVersion}", x, right);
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
