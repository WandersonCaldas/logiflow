namespace LogiFlow.Api.Modules.Operacao.Documentos;

/// <summary>
/// Code 128 subconjunto B (ISO/IEC 15417): ASCII 32–126, start B, dígito verificador módulo 103 e stop. Saída em
/// módulos (true = barra), com zona silenciosa de 10 módulos em cada lado (RN-11-02 · zona silenciosa).
/// </summary>
public static class Code128
{
    public const int QuietZone = 10;
    private const int StartB = 104;
    private const int Stop = 106;

    /// <summary>Larguras barra/espaço alternadas de cada símbolo (0–106); o stop tem 7 elementos (13 módulos).</summary>
    public static readonly string[] Patterns =
    [
        "212222", "222122", "222221", "121223", "121322", "131222", "122213", "122312", "132212", "221213",
        "221312", "231212", "112232", "122132", "122231", "113222", "123122", "123221", "223211", "221132",
        "221231", "213212", "223112", "312131", "311222", "321122", "321221", "312212", "322112", "322211",
        "212123", "212321", "232121", "111323", "131123", "131321", "112313", "132113", "132311", "211313",
        "231113", "231311", "112133", "112331", "132131", "113123", "113321", "133121", "313121", "211331",
        "231131", "213113", "213311", "213131", "311123", "311321", "331121", "312113", "312311", "332111",
        "314111", "221411", "431111", "111224", "111422", "121124", "121421", "141122", "141221", "112214",
        "112412", "122114", "122411", "142112", "142211", "241211", "221114", "413111", "241112", "134111",
        "111242", "121142", "121241", "114212", "124112", "124211", "411212", "421112", "421211", "212141",
        "214121", "412121", "111143", "111341", "131141", "114113", "114311", "411113", "411311", "113141",
        "114131", "311141", "411131", "211412", "211214", "211232", "2331112",
    ];

    /// <summary>Valores dos símbolos: start B, dados, verificador e stop.</summary>
    public static IReadOnlyList<int> Symbols(string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);
        var values = new List<int> { StartB };
        foreach (var c in text)
        {
            if (c is < ' ' or > '~') throw new ArgumentException("Code 128-B aceita somente ASCII imprimível.", nameof(text));
            values.Add(c - 32);
        }
        var sum = StartB;
        for (var i = 1; i < values.Count; i++) sum += i * values[i];
        values.Add(sum % 103);
        values.Add(Stop);
        return values;
    }

    /// <summary>Módulos (true = barra), incluindo as zonas silenciosas.</summary>
    public static bool[] Encode(string text)
    {
        var modules = new List<bool>();
        modules.AddRange(Enumerable.Repeat(false, QuietZone));
        foreach (var v in Symbols(text))
        {
            var bar = true;
            foreach (var w in Patterns[v])
            {
                modules.AddRange(Enumerable.Repeat(bar, w - '0'));
                bar = !bar;
            }
        }
        modules.AddRange(Enumerable.Repeat(false, QuietZone));
        return modules.ToArray();
    }

    /// <summary>Decodificador de verificação (testes e diagnóstico): lê os módulos e confere verificador e stop.</summary>
    public static string? Decode(bool[] modules)
    {
        var start = Array.IndexOf(modules, true);
        var end = Array.LastIndexOf(modules, true);
        if (start < 0) return null;
        var runs = new List<int>();
        var i = start;
        while (i <= end)
        {
            var j = i;
            while (j <= end && modules[j] == modules[i]) j++;
            runs.Add(j - i);
            i = j;
        }
        if ((runs.Count - 7) % 6 != 0) return null;
        var values = new List<int>();
        for (var k = 0; k < runs.Count - 7; k += 6)
        {
            var pattern = string.Concat(runs.Skip(k).Take(6));
            var idx = Array.IndexOf(Patterns, pattern);
            if (idx < 0) return null;
            values.Add(idx);
        }
        if (string.Concat(runs.Skip(runs.Count - 7)) != Patterns[Stop]) return null;
        if (values.Count < 3 || values[0] != StartB) return null;
        var check = values[^1];
        var sum = StartB;
        for (var k = 1; k < values.Count - 1; k++) sum += k * values[k];
        if (sum % 103 != check) return null;
        return string.Concat(values.Skip(1).Take(values.Count - 2).Select(v => (char)(v + 32)));
    }
}
