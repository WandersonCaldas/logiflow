using System.Text;

namespace LogiFlow.Api.Modules.Operacao.Documentos;

/// <summary>
/// QR Code (ISO/IEC 18004) modo byte, correção M, versões 1–6 — suficiente para o código opaco do volume (RN-11-02:
/// mesmo texto do Code 128, sem PII nem link). Reed–Solomon em GF(256) (polinômio 0x11D), escolha de máscara pela
/// penalidade normativa. A zona silenciosa (4 módulos) é aplicada pelo renderizador.
/// </summary>
public static class QrCode
{
    public const int QuietZone = 4;

    /// <summary>Parâmetros do nível M: total de codewords, EC por bloco e blocos.</summary>
    private static readonly (int Total, int Ec, int Blocks)[] LevelM =
    [
        (26, 10, 1), (44, 16, 1), (70, 26, 1), (100, 18, 2), (134, 24, 2), (172, 16, 4),
    ];

    private static readonly int[][] Alignment = [[], [6, 18], [6, 22], [6, 26], [6, 30], [6, 34]];

    /// <summary>Bits do nível de correção no formato (L=01, M=00, Q=11, H=10).</summary>
    public const int FormatBitsM = 0;

    public static int MaxVersion => LevelM.Length;

    public static int DataCapacity(int version) => LevelM[version - 1].Total - LevelM[version - 1].Ec * LevelM[version - 1].Blocks;

    public sealed record Symbol(int Version, int Mask, bool[,] Modules)
    {
        public int Size => Modules.GetLength(0);
    }

    // ------------------------------------------------------------------------------------------- GF(256) e RS

    private static readonly byte[] Exp = new byte[512];
    private static readonly byte[] Log = new byte[256];

    static QrCode()
    {
        var x = 1;
        for (var i = 0; i < 255; i++)
        {
            Exp[i] = (byte)x;
            Log[x] = (byte)i;
            x <<= 1;
            if (x >= 256) x ^= 0x11D;
        }
        for (var i = 255; i < 512; i++) Exp[i] = Exp[i - 255];
    }

    private static byte Mul(byte a, byte b) => a == 0 || b == 0 ? (byte)0 : Exp[Log[a] + Log[b]];

    /// <summary>Codewords de correção (resto da divisão pelo gerador de grau <paramref name="degree"/>).</summary>
    public static byte[] ReedSolomon(IReadOnlyList<byte> data, int degree)
    {
        // Gerador: produto de (x - α^i), i = 0..degree-1; coeficientes do maior para o menor grau, sem o líder 1.
        var gen = new byte[degree];
        gen[degree - 1] = 1;
        byte root = 1;
        for (var i = 0; i < degree; i++)
        {
            for (var j = 0; j < degree; j++)
            {
                gen[j] = Mul(gen[j], root);
                if (j + 1 < degree) gen[j] ^= gen[j + 1];
            }
            root = Mul(root, 2);
        }
        var result = new byte[degree];
        foreach (var b in data)
        {
            var factor = (byte)(b ^ result[0]);
            Array.Copy(result, 1, result, 0, degree - 1);
            result[degree - 1] = 0;
            for (var j = 0; j < degree; j++) result[j] ^= Mul(gen[j], factor);
        }
        return result;
    }

    // ------------------------------------------------------------------------------------------- codificação

    public static Symbol Encode(string text, int? forceMask = null)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var version = 0;
        for (var v = 1; v <= MaxVersion; v++)
        {
            if (4 + 8 + bytes.Length * 8 <= DataCapacity(v) * 8) { version = v; break; }
        }
        if (version == 0) throw new ArgumentException("Texto longo demais para QR versão 1–6/M.", nameof(text));

        var codewords = Interleave(version, DataCodewords(version, bytes));
        var size = 17 + 4 * version;
        var modules = new bool[size, size];
        var function = new bool[size, size];
        DrawFunctionPatterns(version, modules, function);
        DrawCodewords(codewords, modules, function);

        var best = forceMask ?? Enumerable.Range(0, 8).OrderBy(m =>
        {
            var trial = (bool[,])modules.Clone();
            ApplyMask(m, trial, function);
            DrawFormat(m, trial, function);
            return Penalty(trial);
        }).ThenBy(m => m).First();
        ApplyMask(best, modules, function);
        DrawFormat(best, modules, function);
        return new Symbol(version, best, modules);
    }

    /// <summary>Segmento byte, terminador, alinhamento e preenchimento 0xEC/0x11.</summary>
    public static byte[] DataCodewords(int version, byte[] payload)
    {
        var capacity = DataCapacity(version);
        var bits = new List<bool>();
        void Append(int value, int count)
        {
            for (var i = count - 1; i >= 0; i--) bits.Add(((value >> i) & 1) == 1);
        }
        Append(0b0100, 4);
        Append(payload.Length, 8);
        foreach (var b in payload) Append(b, 8);
        Append(0, Math.Min(4, capacity * 8 - bits.Count));
        while (bits.Count % 8 != 0) bits.Add(false);
        var result = new List<byte>();
        for (var i = 0; i < bits.Count; i += 8)
        {
            var v = 0;
            for (var j = 0; j < 8; j++) v = (v << 1) | (bits[i + j] ? 1 : 0);
            result.Add((byte)v);
        }
        for (var pad = 0; result.Count < capacity; pad++) result.Add(pad % 2 == 0 ? (byte)0xEC : (byte)0x11);
        return result.ToArray();
    }

    /// <summary>Divide em blocos, calcula EC por bloco e intercala (dados por coluna, depois EC).</summary>
    public static byte[] Interleave(int version, byte[] data)
    {
        var (total, ec, blocks) = LevelM[version - 1];
        var dataTotal = total - ec * blocks;
        var shortLen = dataTotal / blocks;
        var longCount = dataTotal % blocks;
        var parts = new List<(byte[] Data, byte[] Ec)>();
        var offset = 0;
        for (var b = 0; b < blocks; b++)
        {
            var len = shortLen + (b >= blocks - longCount ? 1 : 0);
            var chunk = data.Skip(offset).Take(len).ToArray();
            offset += len;
            parts.Add((chunk, ReedSolomon(chunk, ec)));
        }
        var result = new List<byte>(total);
        for (var i = 0; i < shortLen + 1; i++)
            foreach (var p in parts)
                if (i < p.Data.Length) result.Add(p.Data[i]);
        for (var i = 0; i < ec; i++)
            foreach (var p in parts) result.Add(p.Ec[i]);
        return result.ToArray();
    }

    private static void Set(bool[,] m, bool[,] f, int x, int y, bool dark)
    {
        m[y, x] = dark;
        f[y, x] = true;
    }

    private static void DrawFunctionPatterns(int version, bool[,] m, bool[,] f)
    {
        var size = m.GetLength(0);
        for (var i = 0; i < size; i++)
        {
            Set(m, f, 6, i, i % 2 == 0);
            Set(m, f, i, 6, i % 2 == 0);
        }
        DrawFinder(m, f, 3, 3);
        DrawFinder(m, f, size - 4, 3);
        DrawFinder(m, f, 3, size - 4);
        var pos = Alignment[version - 1];
        for (var i = 0; i < pos.Length; i++)
        for (var j = 0; j < pos.Length; j++)
        {
            if ((i == 0 && j == 0) || (i == 0 && j == pos.Length - 1) || (i == pos.Length - 1 && j == 0)) continue;
            for (var dy = -2; dy <= 2; dy++)
            for (var dx = -2; dx <= 2; dx++)
                Set(m, f, pos[i] + dx, pos[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
        }
        DrawFormat(0, m, f); // reserva a área (valores reais após a máscara)
    }

    private static void DrawFinder(bool[,] m, bool[,] f, int cx, int cy)
    {
        var size = m.GetLength(0);
        for (var dy = -4; dy <= 4; dy++)
        for (var dx = -4; dx <= 4; dx++)
        {
            int x = cx + dx, y = cy + dy;
            if (x < 0 || y < 0 || x >= size || y >= size) continue;
            var d = Math.Max(Math.Abs(dx), Math.Abs(dy));
            Set(m, f, x, y, d != 2 && d != 4);
        }
    }

    /// <summary>Palavra de formato de 15 bits: (nível, máscara) + BCH(15,5) com gerador 0x537, XOR 0x5412.</summary>
    public static int FormatWord(int levelBits, int mask)
    {
        var data = (levelBits << 3) | mask;
        var rem = data;
        for (var i = 0; i < 10; i++) rem = (rem << 1) ^ (((rem >> 9) & 1) * 0x537);
        return ((data << 10) | (rem & 0x3FF)) ^ 0x5412;
    }

    private static bool Bit(int v, int i) => ((v >> i) & 1) == 1;

    private static void DrawFormat(int mask, bool[,] m, bool[,] f)
    {
        var size = m.GetLength(0);
        var bits = FormatWord(FormatBitsM, mask);
        for (var i = 0; i <= 5; i++) Set(m, f, 8, i, Bit(bits, i));
        Set(m, f, 8, 7, Bit(bits, 6));
        Set(m, f, 8, 8, Bit(bits, 7));
        Set(m, f, 7, 8, Bit(bits, 8));
        for (var i = 9; i < 15; i++) Set(m, f, 14 - i, 8, Bit(bits, i));
        for (var i = 0; i < 8; i++) Set(m, f, size - 1 - i, 8, Bit(bits, i));
        for (var i = 8; i < 15; i++) Set(m, f, 8, size - 15 + i, Bit(bits, i));
        Set(m, f, 8, size - 8, true); // módulo escuro fixo
    }

    /// <summary>Ordem de leitura zigue-zague (pares de colunas da direita para a esquerda, pulando a coluna 6).</summary>
    public static IEnumerable<(int X, int Y)> DataOrder(bool[,] function)
    {
        var size = function.GetLength(0);
        for (var right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (var vert = 0; vert < size; vert++)
            for (var j = 0; j < 2; j++)
            {
                var x = right - j;
                var upward = ((right + 1) & 2) == 0;
                var y = upward ? size - 1 - vert : vert;
                if (!function[y, x]) yield return (x, y);
            }
        }
    }

    private static void DrawCodewords(byte[] data, bool[,] m, bool[,] f)
    {
        var i = 0;
        foreach (var (x, y) in DataOrder(f))
        {
            if (i >= data.Length * 8) break;
            m[y, x] = Bit(data[i >> 3], 7 - (i & 7));
            i++;
        }
    }

    public static bool MaskBit(int mask, int x, int y) => mask switch
    {
        0 => (x + y) % 2 == 0,
        1 => y % 2 == 0,
        2 => x % 3 == 0,
        3 => (x + y) % 3 == 0,
        4 => (x / 3 + y / 2) % 2 == 0,
        5 => x * y % 2 + x * y % 3 == 0,
        6 => (x * y % 2 + x * y % 3) % 2 == 0,
        7 => ((x + y) % 2 + x * y % 3) % 2 == 0,
        _ => throw new ArgumentOutOfRangeException(nameof(mask)),
    };

    public static void ApplyMask(int mask, bool[,] m, bool[,] f)
    {
        var size = m.GetLength(0);
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
            if (!f[y, x] && MaskBit(mask, x, y)) m[y, x] = !m[y, x];
    }

    /// <summary>Penalidade (N1 sequências, N2 blocos 2×2, N3 padrões de localizador, N4 balanço).</summary>
    public static int Penalty(bool[,] m)
    {
        var size = m.GetLength(0);
        var score = 0;
        for (var pass = 0; pass < 2; pass++)
        {
            for (var a = 0; a < size; a++)
            {
                var line = new bool[size];
                for (var b = 0; b < size; b++) line[b] = pass == 0 ? m[a, b] : m[b, a];
                var run = 1;
                for (var b = 1; b <= size; b++)
                {
                    if (b < size && line[b] == line[b - 1]) { run++; continue; }
                    if (run >= 5) score += 3 + (run - 5);
                    run = 1;
                }
                // 1:1:3:1:1 com 4 claros de um lado (borda conta como clara).
                bool At(int i) => i >= 0 && i < size && line[i];
                for (var b = -4; b < size; b++)
                {
                    bool core = At(b) && !At(b + 1) && At(b + 2) && At(b + 3) && At(b + 4) && !At(b + 5) && At(b + 6);
                    if (!core) continue;
                    bool before = !At(b - 1) && !At(b - 2) && !At(b - 3) && !At(b - 4);
                    bool after = !At(b + 7) && !At(b + 8) && !At(b + 9) && !At(b + 10);
                    if (before || after) score += 40;
                }
            }
        }
        for (var y = 0; y < size - 1; y++)
        for (var x = 0; x < size - 1; x++)
        {
            var c = m[y, x];
            if (c == m[y, x + 1] && c == m[y + 1, x] && c == m[y + 1, x + 1]) score += 3;
        }
        var dark = 0;
        foreach (var v in m) if (v) dark++;
        var total = size * size;
        var k = (Math.Abs(dark * 20 - total * 10) + total - 1) / total - 1;
        score += Math.Max(0, k) * 10;
        return score;
    }

    // ------------------------------------------------------------------------------------------- verificação

    /// <summary>
    /// Decodificador de verificação (testes): lê o formato, remove a máscara, desintercala, confere a correção de cada
    /// bloco e devolve o texto do segmento byte. Null quando inconsistente.
    /// </summary>
    public static string? Decode(bool[,] modules)
    {
        var size = modules.GetLength(0);
        var version = (size - 17) / 4;
        if (version < 1 || version > MaxVersion || 17 + 4 * version != size) return null;
        var word = 0;
        for (var i = 0; i <= 5; i++) word |= (modules[i, 8] ? 1 : 0) << i;
        word |= (modules[7, 8] ? 1 : 0) << 6;
        word |= (modules[8, 8] ? 1 : 0) << 7;
        word |= (modules[8, 7] ? 1 : 0) << 8;
        for (var i = 9; i < 15; i++) word |= (modules[8, 14 - i] ? 1 : 0) << i;
        var mask = Enumerable.Range(0, 8).Where(m => FormatWord(FormatBitsM, m) == word).DefaultIfEmpty(-1).First();
        if (mask < 0) return null;

        var scratch = new bool[size, size];
        var function = new bool[size, size];
        DrawFunctionPatterns(version, scratch, function);
        var bits = new List<bool>();
        foreach (var (x, y) in DataOrder(function)) bits.Add(modules[y, x] ^ MaskBit(mask, x, y));
        var (total, ec, blocks) = LevelM[version - 1];
        var raw = new byte[total];
        for (var i = 0; i < total; i++)
        {
            var v = 0;
            for (var j = 0; j < 8; j++) v = (v << 1) | (bits[i * 8 + j] ? 1 : 0);
            raw[i] = (byte)v;
        }
        var dataTotal = total - ec * blocks;
        var shortLen = dataTotal / blocks;
        var longCount = dataTotal % blocks;
        var lens = Enumerable.Range(0, blocks).Select(b => shortLen + (b >= blocks - longCount ? 1 : 0)).ToArray();
        var dataBlocks = lens.Select(l => new List<byte>()).ToArray();
        var k = 0;
        for (var i = 0; i < shortLen + 1; i++)
            for (var b = 0; b < blocks; b++)
                if (i < lens[b]) dataBlocks[b].Add(raw[k++]);
        var ecBlocks = Enumerable.Range(0, blocks).Select(_ => new List<byte>()).ToArray();
        for (var i = 0; i < ec; i++)
            for (var b = 0; b < blocks; b++) ecBlocks[b].Add(raw[k++]);
        for (var b = 0; b < blocks; b++)
            if (!ReedSolomon(dataBlocks[b], ec).SequenceEqual(ecBlocks[b])) return null;
        var data = dataBlocks.SelectMany(x => x).ToArray();
        if (data[0] >> 4 != 0b0100) return null;
        var len = ((data[0] & 0x0F) << 4) | (data[1] >> 4);
        var payload = new byte[len];
        for (var i = 0; i < len; i++) payload[i] = (byte)(((data[1 + i] & 0x0F) << 4) | (data[2 + i] >> 4));
        return Encoding.UTF8.GetString(payload);
    }
}
