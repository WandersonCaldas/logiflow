using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using LogiFlow.Api.Infrastructure;
using Microsoft.Extensions.Options;
using SkiaSharp;

namespace LogiFlow.Api.Modules.Notificacoes.Files;

public enum ScanVerdict { Clean, Infected, Unavailable }

public sealed record ScanResult(ScanVerdict Verdict, string? Signature = null);

public interface IMalwareScanner
{
    Task<ScanResult> ScanAsync(Stream content, CancellationToken ct);
}

/// <summary>Scanner local em container (clamd, protocolo INSTREAM). Indisponível → arquivo permanece em quarentena.</summary>
public sealed class ClamAvScanner(IOptions<LogiFlowOptions> options, ILogger<ClamAvScanner> log) : IMalwareScanner
{
    private const int Chunk = 64 * 1024;

    public async Task<ScanResult> ScanAsync(Stream content, CancellationToken ct)
    {
        var o = options.Value.Scanner;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(o.TimeoutSeconds));
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(o.Host, o.Port, timeout.Token);
            await using var net = tcp.GetStream();
            await net.WriteAsync("zINSTREAM\0"u8.ToArray(), timeout.Token);
            content.Position = 0;
            var buf = new byte[Chunk + 4];
            int n;
            while ((n = await content.ReadAsync(buf.AsMemory(4, Chunk), timeout.Token)) > 0)
            {
                BinaryPrimitives.WriteUInt32BigEndian(buf, (uint)n);
                await net.WriteAsync(buf.AsMemory(0, n + 4), timeout.Token);
            }
            await net.WriteAsync(new byte[4], timeout.Token);
            await net.FlushAsync(timeout.Token);

            using var reply = new MemoryStream();
            var rb = new byte[256];
            while ((n = await net.ReadAsync(rb, timeout.Token)) > 0)
            {
                reply.Write(rb, 0, n);
                if (Array.IndexOf(rb, (byte)0, 0, n) >= 0 || reply.Length > 4096) break;
            }
            var text = Encoding.ASCII.GetString(reply.ToArray()).TrimEnd('\0', '\n', ' ');
            content.Position = 0;
            if (text.EndsWith("OK", StringComparison.Ordinal)) return new ScanResult(ScanVerdict.Clean);
            if (text.EndsWith("FOUND", StringComparison.Ordinal))
            {
                var sig = text.Replace("stream:", "", StringComparison.Ordinal).Replace("FOUND", "", StringComparison.Ordinal).Trim();
                return new ScanResult(ScanVerdict.Infected, sig.Length > 100 ? sig[..100] : sig);
            }
            log.LogWarning("Resposta inesperada do scanner");
            return new ScanResult(ScanVerdict.Unavailable);
        }
        catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            log.LogWarning("Scanner indisponível: {Error}", ex.GetType().Name);
            return new ScanResult(ScanVerdict.Unavailable);
        }
    }
}

/// <summary>Reprocessa imagens (remove EXIF/metadados) aplicando a orientação codificada.</summary>
public static class ImageSanitizer
{
    /// <summary>Decodifica e reencoda; null se a imagem não puder ser decodificada (rejeição).</summary>
    public static MemoryStream? Reencode(Stream input, FileKind kind)
    {
        input.Position = 0;
        using var codec = SKCodec.Create(new SKManagedStream(input, disposeManagedStream: false));
        if (codec is null) return null;
        var info = codec.Info;
        if ((long)info.Width * info.Height > FileInspector.MaxPixels) return null;
        using var decoded = new SKBitmap(new SKImageInfo(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var r = codec.GetPixels(decoded.Info, decoded.GetPixels());
        if (r is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) return null;
        using var oriented = Orient(decoded, codec.EncodedOrigin);
        using var image = SKImage.FromBitmap(oriented);
        using var data = kind == FileKind.Png
            ? image.Encode(SKEncodedImageFormat.Png, 100)
            : image.Encode(SKEncodedImageFormat.Jpeg, 90);
        if (data is null) return null;
        var ms = new MemoryStream();
        data.SaveTo(ms);
        ms.Position = 0;
        return ms;
    }

    private static SKBitmap Orient(SKBitmap src, SKEncodedOrigin origin)
    {
        if (origin == SKEncodedOrigin.TopLeft) return src.Copy();
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var dst = new SKBitmap(swap ? src.Height : src.Width, swap ? src.Width : src.Height, src.ColorType, src.AlphaType);
        using var canvas = new SKCanvas(dst);
        var w = src.Width;
        var h = src.Height;
        switch (origin)
        {
            case SKEncodedOrigin.TopRight: canvas.Scale(-1, 1, w / 2f, 0); break;
            case SKEncodedOrigin.BottomRight: canvas.RotateDegrees(180, w / 2f, h / 2f); break;
            case SKEncodedOrigin.BottomLeft: canvas.Scale(1, -1, 0, h / 2f); break;
            case SKEncodedOrigin.LeftTop: canvas.RotateDegrees(90); canvas.Scale(1, -1); break;
            case SKEncodedOrigin.RightTop: canvas.Translate(h, 0); canvas.RotateDegrees(90); break;
            case SKEncodedOrigin.RightBottom: canvas.Translate(h, w); canvas.RotateDegrees(90); canvas.Scale(-1, 1); break;
            case SKEncodedOrigin.LeftBottom: canvas.Translate(0, w); canvas.RotateDegrees(270); break;
        }
        using var img = SKImage.FromBitmap(src);
        canvas.DrawImage(img, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));
        return dst;
    }
}
