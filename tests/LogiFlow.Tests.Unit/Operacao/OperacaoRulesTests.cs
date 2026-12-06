using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Api.Modules.Operacao.Documentos;

namespace LogiFlow.Tests.Unit.Operacao;

/// <summary>Regras puras do PK-04: transições de coleta/encomenda/posse, projeção de estado e códigos opacos.</summary>
public sealed class OperacaoRulesTests
{
    [Theory]
    [InlineData(HolderKinds.None, HolderKinds.Courier, true)]
    [InlineData(HolderKinds.None, HolderKinds.Depot, true)]
    [InlineData(HolderKinds.Courier, HolderKinds.Depot, true)]
    [InlineData(HolderKinds.Courier, HolderKinds.Recipient, true)]
    [InlineData(HolderKinds.Depot, HolderKinds.Transfer, true)]
    [InlineData(HolderKinds.Transfer, HolderKinds.Depot, true)]
    [InlineData(HolderKinds.None, HolderKinds.Recipient, false)]
    [InlineData(HolderKinds.Depot, HolderKinds.Recipient, false)]
    [InlineData(HolderKinds.Recipient, HolderKinds.Courier, false)]
    [InlineData(HolderKinds.Courier, HolderKinds.Lost, true)] // PK-09 · perda aprovada (M19)
    [InlineData(HolderKinds.Recipient, HolderKinds.Lost, false)]
    [InlineData(HolderKinds.Courier, HolderKinds.Courier, false)]
    public void Custody_transitions_follow_M12(string from, string to, bool allowed) => Assert.Equal(allowed, HolderKinds.CanMove(from, to));

    [Fact]
    public void Every_holder_maps_to_a_volume_state()
    {
        Assert.Equal(HolderKinds.All.Count, HolderKinds.All.Select(HolderKinds.VolumeState).Distinct().Count());
        Assert.Throws<ArgumentOutOfRangeException>(() => HolderKinds.VolumeState("x"));
    }

    [Fact]
    public void Pickup_transitions()
    {
        Assert.True(OperacaoRules.CanSchedule(PickupStates.Requested));
        Assert.False(OperacaoRules.CanSchedule(PickupStates.Scheduled));
        Assert.True(OperacaoRules.CanReschedule(PickupStates.Failed));
        Assert.False(OperacaoRules.CanReschedule(PickupStates.Collected));
        Assert.True(OperacaoRules.CanCollect(PickupStates.Assigned));
        Assert.False(OperacaoRules.CanCollect(PickupStates.Scheduled));
        Assert.True(OperacaoRules.CanCancel(PickupStates.Requested, clientPortal: true));
        Assert.False(OperacaoRules.CanCancel(PickupStates.Scheduled, clientPortal: true));
        Assert.True(OperacaoRules.CanCancel(PickupStates.Assigned, clientPortal: false));
        Assert.False(OperacaoRules.CanCancel(PickupStates.Collected, clientPortal: false));
    }

    [Fact]
    public void Shipment_edit_and_cancel_rules()
    {
        Assert.True(OperacaoRules.CanEdit(ShipmentStates.Requested));
        Assert.False(OperacaoRules.CanEdit(ShipmentStates.Accepted));
        Assert.True(OperacaoRules.CanCancelShipment(ShipmentStates.Accepted, anyCustody: false, clientPortal: false));
        Assert.False(OperacaoRules.CanCancelShipment(ShipmentStates.Accepted, anyCustody: true, clientPortal: false));
        Assert.False(OperacaoRules.CanCancelShipment(ShipmentStates.Accepted, anyCustody: false, clientPortal: true));
        Assert.False(OperacaoRules.CanCancelShipment(ShipmentStates.InOperation, anyCustody: true, clientPortal: false));
    }

    [Theory]
    [InlineData(true, true, "delivered", false, ShipmentStates.Canceled)]
    [InlineData(false, false, "no-custody,no-custody", false, ShipmentStates.Requested)]
    [InlineData(false, true, "no-custody,no-custody", false, ShipmentStates.Accepted)]
    [InlineData(false, true, "with-courier,no-custody", true, ShipmentStates.InOperation)]
    [InlineData(false, true, "delivered,delivered", true, ShipmentStates.Delivered)]
    [InlineData(false, true, "returned,returned", true, ShipmentStates.Returned)]
    [InlineData(false, true, "delivered,lost", true, ShipmentStates.ClosedPartially)]
    [InlineData(false, true, "delivered,at-depot", true, ShipmentStates.InOperation)]
    public void Projection_precedence(bool canceled, bool accepted, string states, bool moved, string expected) =>
        Assert.Equal(expected, OperacaoRules.Project(canceled, accepted, states.Split(','), moved));

    [Fact]
    public void Counts_split_terminal_states()
    {
        var c = OperacaoRules.Counts(["delivered", "returned", "lost", "at-depot", "with-courier"]);
        Assert.Equal(new VolumeCounts(5, 1, 1, 1, 2), c);
    }

    [Fact]
    public void Codes_are_opaque_crockford_and_scan_normalizes()
    {
        var codes = Enumerable.Range(0, 200).Select(_ => OperacaoRules.NewVolumeCode()).ToList();
        Assert.All(codes, c => Assert.Matches("^V[0-9A-HJKMNP-TV-Z]{12}$", c));
        Assert.Equal(codes.Count, codes.Distinct().Count());
        Assert.Matches("^LF[0-9A-HJKMNP-TV-Z]{10}$", OperacaoRules.NewTrackingCode());
        Assert.Equal("VABC123", OperacaoRules.NormalizeScan("  vabc123 "));
        Assert.Null(OperacaoRules.NormalizeScan("V-1; DROP"));
        Assert.Null(OperacaoRules.NormalizeScan("V1"));
        Assert.Null(OperacaoRules.NormalizeScan(null));
        Assert.Equal("PED 12 A", OperacaoRules.NormalizeRef("  ped   12 a "));
    }
}

/// <summary>Simbologias próprias (Code 128-B e QR 1–6/M) e dimensões dos PDFs (RN-11-02, RNF-19).</summary>
public sealed partial class DocumentosTests
{
    [Fact]
    public void Code128_patterns_have_eleven_modules_and_stop_has_thirteen()
    {
        Assert.Equal(107, Code128.Patterns.Length);
        Assert.All(Code128.Patterns.Take(106), p => Assert.Equal(11, p.Sum(c => c - '0')));
        Assert.Equal(13, Code128.Patterns[106].Sum(c => c - '0'));
    }

    [Fact]
    public void Code128_check_symbol_and_round_trip()
    {
        // PJJ123C: 104 + 48·1 + 42·2 + 42·3 + 17·4 + 18·5 + 19·6 + 35·7 = 879 → 879 mod 103 = 55.
        var symbols = Code128.Symbols("PJJ123C");
        Assert.Equal(104, symbols[0]);
        Assert.Equal(55, symbols[^2]);
        Assert.Equal(106, symbols[^1]);
        foreach (var text in new[] { "V0123456789AB", "LFABCDEFGHJK", "a b~!" })
        {
            var modules = Code128.Encode(text);
            Assert.All(modules.Take(Code128.QuietZone), m => Assert.False(m));
            Assert.All(modules.TakeLast(Code128.QuietZone), m => Assert.False(m));
            Assert.Equal(text, Code128.Decode(modules));
        }
        Assert.Throws<ArgumentException>(() => Code128.Symbols("ç"));
    }

    [Fact]
    public void Code128_decode_rejects_corrupted_bars()
    {
        var modules = Code128.Encode("V0123456789AB");
        var i = Array.IndexOf(modules, true) + 30;
        modules[i] = !modules[i];
        Assert.NotEqual("V0123456789AB", Code128.Decode(modules));
    }

    [Fact]
    public void Qr_reed_solomon_matches_iso_example()
    {
        // ISO/IEC 18004 · "HELLO WORLD" 1-M: 16 palavras de dados → 10 de correção.
        byte[] data = [0x20, 0x5B, 0x0B, 0x78, 0xD1, 0x72, 0xDC, 0x4D, 0x43, 0x40, 0xEC, 0x11, 0xEC, 0x11, 0xEC, 0x11];
        var ec = QrCode.ReedSolomon(data, 10);
        Assert.Equal(Convert.FromHexString("C42327 77EBD7E7E25D17".Replace(" ", "")), ec);
    }

    [Theory]
    [InlineData(0, 0, 0b101010000010010)]
    [InlineData(1, 0, 0b111011111000100)]
    [InlineData(0, 5, 0b100000011001110)]
    public void Qr_format_words(int level, int mask, int expected) => Assert.Equal(expected, QrCode.FormatWord(level, mask));

    [Theory]
    [InlineData("V0123456789AB")]
    [InlineData("LFABCDEFGHJK")]
    [InlineData("https://exemplo.test/rastreio/LFABCDEFGHJK?x=1")]
    public void Qr_encode_decode_round_trip_for_every_mask(string text)
    {
        for (var mask = 0; mask < 8; mask++)
        {
            var symbol = QrCode.Encode(text, mask);
            Assert.Equal(17 + 4 * symbol.Version, symbol.Size);
            Assert.Equal(text, QrCode.Decode(symbol.Modules));
        }
        var best = QrCode.Encode(text);
        Assert.InRange(best.Mask, 0, 7);
        Assert.Equal(text, QrCode.Decode(best.Modules));
    }

    [Fact]
    public void Qr_rejects_text_beyond_version_6()
    {
        Assert.Throws<ArgumentException>(() => QrCode.Encode(new string('A', 200)));
    }

    [GeneratedRegex(@"/MediaBox\s*\[\s*0\s+0\s+([0-9.]+)\s+([0-9.]+)\s*\]")]
    private static partial Regex MediaBox();

    private static (double W, double H) Size(byte[] pdf)
    {
        var m = MediaBox().Match(Encoding.Latin1.GetString(pdf));
        Assert.True(m.Success);
        return (double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
    }

    /// <summary>Tolerância de 0,5 pt (≈ 0,18 mm): o Skia arredonda a MediaBox.</summary>
    [Fact]
    public void Waybill_is_a4_and_label_is_100x150()
    {
        var waybill = DocumentRenderer.Waybill(new WaybillData("MIN-CTR-2026-000001", 2, 1, "06/12/2026 10:00", "CTR", "Filial Centro Fictícia",
            "Loja Exemplo Um", "PED-1", "LFABCDEFGHJK", "Expresso", "06/12 08:00–12:00", "Remetente Fictício", "Avenida Fictícia, 100",
            "Destinatária Fictícia", "Rua Exemplo, 200", [new WaybillVolume(1, "V0123456789AB", "1,5", "10 × 10 × 100 cm")], "1,5", "Portão lateral",
            "Correção do complemento"));
        var (w, h) = Size(waybill);
        Assert.InRange(w, 595.28 - 0.5, 595.28 + 0.5);
        Assert.InRange(h, 841.89 - 0.5, 841.89 + 0.5);

        var label = DocumentRenderer.Label(new LabelData("V0123456789AB", 1, 3, "CTR", "SP · São Paulo · 01310", "Destinatária Fictícia",
            "Rua Exemplo, 200", "PED-1", "LFABCDEFGHJK", "1,5", 1, "06/12/2026 10:00"));
        (w, h) = Size(label);
        Assert.InRange(w, 283.46 - 0.5, 283.46 + 0.5);
        Assert.InRange(h, 425.2 - 0.5, 425.2 + 0.5);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(label, 0, 4));
    }
}
