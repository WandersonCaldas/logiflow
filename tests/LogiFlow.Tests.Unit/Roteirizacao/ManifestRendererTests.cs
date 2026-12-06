using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LogiFlow.Api.Modules.Operacao.Documentos;
using LogiFlow.Api.Modules.Roteirizacao;

namespace LogiFlow.Tests.Unit.Roteirizacao;

/// <summary>NT-19 · PDF do romaneio: A4, paginação com continuação, revisão e Code 128 legível do número.</summary>
public sealed partial class ManifestRendererTests
{
    [GeneratedRegex(@"/MediaBox\s*\[\s*0\s+0\s+([0-9.]+)\s+([0-9.]+)\s*\]")]
    private static partial Regex MediaBox();

    [GeneratedRegex(@"/Type\s*/Page[^s]")]
    private static partial Regex PageObject();

    private static ManifestSnapshot Snapshot(int stops, int revision = 1) => new(
        "ROM-CTR-2026-000001", revision, revision > 1 ? revision - 1 : null, revision > 1 ? "Troca de veículo" : null, "10/12/2026 07:30",
        new DateOnly(2026, 12, 10), "CTR", "Filial Centro Fictícia", Guid.NewGuid(), Guid.NewGuid(), "ENT-01", "Entregador Fictício",
        Guid.NewGuid(), "VEI-01", "ABC1D23", "van", "CD Centro Fictício", "CD Centro Fictício", "08:00–18:00",
        Enumerable.Range(1, stops).Select(i => new SnapshotStop(Guid.NewGuid(), i, i % 3 == 0 ? StopKinds.Pickup : StopKinds.Delivery,
            Guid.NewGuid(), $"PED-{i:D4} · Loja Exemplo", "08:00–12:00", "09:15", 5, "Destinatária Fictícia",
            "Rua Exemplo, 100 · Centro · São Paulo/SP · CEP 01000-000",
            i % 3 == 0 ? [] : [new SnapshotVolume(Guid.NewGuid(), Guid.NewGuid(), $"V{i:D12}", "1,5"), new SnapshotVolume(Guid.NewGuid(), Guid.NewGuid(), $"W{i:D12}", "2")],
            "3,5")).ToList(),
        "70", "0,4", stops * 2, 300, 20, "1,3", "30", RouteSimulator.EngineVersion);

    private static int Pages(byte[] pdf) => PageObject().Matches(Encoding.Latin1.GetString(pdf)).Count;

    [Fact]
    public void Manifest_pdf_is_a4_and_paginates_long_routes()
    {
        var single = ManifestRenderer.Render(Snapshot(3));
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(single, 0, 4));
        var m = MediaBox().Match(Encoding.Latin1.GetString(single));
        Assert.True(m.Success);
        Assert.InRange(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), 595.28 - 0.5, 595.28 + 0.5);
        Assert.InRange(double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), 841.89 - 0.5, 841.89 + 0.5);
        Assert.Equal(1, Pages(single));

        var longRoute = ManifestRenderer.Render(Snapshot(60, revision: 2));
        Assert.True(Pages(longRoute) >= 3, $"Páginas: {Pages(longRoute)}");

        var batch = ManifestRenderer.Render([Snapshot(3), Snapshot(3, 2)]);
        Assert.Equal(2, Pages(batch));
    }

    [Fact]
    public void Manifest_number_barcode_round_trips()
    {
        const string number = "ROM-CTR-2026-000001";
        Assert.Equal(number, Code128.Decode(Code128.Encode(number)));
    }
}
