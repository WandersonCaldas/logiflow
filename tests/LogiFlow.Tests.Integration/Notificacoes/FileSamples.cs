using System.IO.Compression;
using System.Text;
using SkiaSharp;

namespace LogiFlow.Tests.Integration.Notificacoes;

/// <summary>Dataset fictício de arquivos (NT-05): válidos, inválidos, divergentes, grandes e maliciosos de teste.</summary>
public static class FileSamples
{
    public const string Marker = "SEGREDO-METADADO-FICTICIO";

    /// <summary>String de teste EICAR (padrão da indústria, inofensiva), montada em partes.</summary>
    public static byte[] Eicar() => Encoding.ASCII.GetBytes(
        "X5O!P%@AP[4\\PZX54(P^)7CC)7}$" + "EICAR-STANDARD-ANTIVIRUS-" + "TEST-FILE!$H+H*");

    private static byte[] Encode(SKEncodedImageFormat format, int w = 32, int h = 24)
    {
        using var bmp = new SKBitmap(w, h);
        using (var c = new SKCanvas(bmp)) c.Clear(new SKColor(30, 120, 200));
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(format, 90);
        return data.ToArray();
    }

    /// <summary>JPEG com segmento APP1/EXIF contendo texto marcador (deve sumir após o reprocessamento).</summary>
    public static byte[] JpegWithExif()
    {
        var jpeg = Encode(SKEncodedImageFormat.Jpeg);
        var tiff = new List<byte>();
        tiff.AddRange("Exif\0\0"u8.ToArray());
        tiff.AddRange(new byte[] { 0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 });
        tiff.AddRange(Encoding.ASCII.GetBytes(Marker));
        var len = tiff.Count + 2;
        var app1 = new List<byte> { 0xFF, 0xE1, (byte)(len >> 8), (byte)(len & 0xFF) };
        app1.AddRange(tiff);
        return [.. jpeg.Take(2), .. app1, .. jpeg.Skip(2)];
    }

    /// <summary>PNG com chunk tEXt contendo texto marcador.</summary>
    public static byte[] PngWithText()
    {
        var png = Encode(SKEncodedImageFormat.Png);
        var payload = Encoding.Latin1.GetBytes("Comment\0" + Marker);
        var type = "tEXt"u8.ToArray();
        var chunk = new List<byte>();
        chunk.AddRange(BigEndian(payload.Length));
        chunk.AddRange(type);
        chunk.AddRange(payload);
        chunk.AddRange(BigEndian((int)Crc32([.. type, .. payload])));
        // Após assinatura (8) + IHDR (25).
        return [.. png.Take(33), .. chunk, .. png.Skip(33)];
    }

    public static byte[] Pdf(int pages = 1)
    {
        var sb = new StringBuilder("%PDF-1.4\n1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj\n");
        sb.Append($"2 0 obj << /Type /Pages /Kids [] /Count {pages} >> endobj\n");
        for (var i = 0; i < pages; i++) sb.Append($"{i + 3} 0 obj << /Type /Page /Parent 2 0 R >> endobj\n");
        sb.Append("trailer << /Root 1 0 R >>\n%%EOF\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    public static byte[] Csv() => "codigo;valor\nA1;10\nB2;20\n"u8.ToArray();

    public static byte[] Xlsx(string sheetCell = "<c r=\"A1\"><v>1</v></c>", Action<ZipArchive>? extra = null)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml", "<?xml version=\"1.0\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"/>");
            Add(zip, "xl/workbook.xml", "<?xml version=\"1.0\"?><workbook/>");
            Add(zip, "xl/worksheets/sheet1.xml", $"<?xml version=\"1.0\"?><worksheet><sheetData><row r=\"1\">{sheetCell}</row></sheetData></worksheet>");
            extra?.Invoke(zip);
        }
        return ms.ToArray();
    }

    /// <summary>XLSX cuja descompactação excede 100 MiB (bomba de descompressão).</summary>
    public static byte[] XlsxBomb() => Xlsx(extra: zip =>
    {
        var e = zip.CreateEntry("xl/sharedStrings.xml", CompressionLevel.SmallestSize);
        using var s = e.Open();
        var block = new byte[1024 * 1024];
        Array.Fill(block, (byte)' ');
        for (var i = 0; i < 101; i++) s.Write(block);
    });

    public static byte[] XlsxWithMacro() => Xlsx(extra: zip => Add(zip, "xl/vbaProject.bin", "macro"));

    private static void Add(ZipArchive zip, string name, string text)
    {
        using var s = zip.CreateEntry(name).Open();
        s.Write(Encoding.UTF8.GetBytes(text));
    }

    private static byte[] BigEndian(int v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        return ~crc;
    }
}
