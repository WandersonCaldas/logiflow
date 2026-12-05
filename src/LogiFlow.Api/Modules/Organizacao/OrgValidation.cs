using System.Globalization;
using System.Text.RegularExpressions;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;

namespace LogiFlow.Api.Modules.Organizacao;

/// <summary>Validações de tipos compartilhados usadas por M03 (texto, código, fuso IANA, UF, Address, docBR).</summary>
public static partial class OrgValidation
{
    public static readonly IReadOnlySet<string> Ufs = new HashSet<string>(StringComparer.Ordinal)
    {
        "AC", "AL", "AP", "AM", "BA", "CE", "DF", "ES", "GO", "MA", "MT", "MS", "MG", "PA", "PB", "PR", "PE", "PI",
        "RJ", "RN", "RS", "RO", "RR", "SC", "SP", "SE", "TO",
    };

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,39}$")]
    private static partial Regex CodePattern();

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9-]{0,38}[a-z0-9])?$")]
    private static partial Regex SlugPattern();

    [GeneratedRegex(@"^[^@\s]{1,64}@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailPattern();

    /// <summary>Texto aparado (1–max) sem caracteres de controle.</summary>
    public static string Text(string field, string? value, int max = 200, bool required = true)
    {
        var v = value?.Trim() ?? "";
        if (v.Length == 0)
        {
            if (required) throw Errors.Field(field, "obrigatorio", "Campo obrigatório.");
            return "";
        }
        if (v.Length > max) throw Errors.Field(field, "tamanho", $"Use até {max} caracteres.");
        if (v.Any(char.IsControl)) throw Errors.Field(field, "invalido", "Remova caracteres de controle.");
        return v;
    }

    public static string? OptionalText(string field, string? value, int max = 200)
    {
        var v = Text(field, value, max, required: false);
        return v.Length == 0 ? null : v;
    }

    /// <summary>Código de negócio (até 40), normalizado em maiúsculas.</summary>
    public static string Code(string field, string? value)
    {
        var v = Text(field, value, 40);
        if (!CodePattern().IsMatch(v)) throw Errors.Field(field, "invalido", "Use letras, números, ponto, hífen ou sublinhado.");
        return v.ToUpperInvariant();
    }

    public static string Slug(string field, string? value)
    {
        var v = (value ?? "").Trim();
        if (!SlugPattern().IsMatch(v)) throw Errors.Field(field, "invalido", "Use 1 a 40 letras minúsculas, números ou hífen.");
        return v;
    }

    public static string Email(string field, string? value)
    {
        var v = (value ?? "").Trim().ToLowerInvariant();
        if (v.Length > 254 || !EmailPattern().IsMatch(v)) throw Errors.Field(field, "invalido", "Informe um e-mail válido.");
        return v;
    }

    /// <summary>Fuso IANA válido (não aceita identificadores Windows).</summary>
    public static string Timezone(string field, string? value)
    {
        var v = (value ?? "").Trim();
        var ok = v.Length is > 0 and <= 64 && (v == "UTC" || TimeZoneInfo.TryConvertIanaIdToWindowsId(v, out _))
                 && TimeZoneInfo.TryFindSystemTimeZoneById(v, out _);
        if (!ok) throw Errors.Field(field, "invalido", "Informe um fuso IANA válido, por exemplo America/Sao_Paulo.");
        return v;
    }

    public static string Uf(string field, string? value)
    {
        var v = (value ?? "").Trim();
        if (!Ufs.Contains(v)) throw Errors.Field(field, "invalido", "Informe uma UF brasileira válida.");
        return v;
    }

    public static Address Address(string field, AddressInput? a)
    {
        if (a is null) throw Errors.Field(field, "obrigatorio", "Campo obrigatório.");
        var cep = (a.Cep ?? "").Trim();
        if (cep.Length != 8 || !cep.All(char.IsAsciiDigit)) throw Errors.Field(field + "/cep", "invalido", "Informe o CEP com oito dígitos.");
        var number = Text(field + "/number", a.Number, 20).ToUpperInvariant() == "S/N" ? "S/N" : Text(field + "/number", a.Number, 20);
        var ibge = OptionalText(field + "/ibgeCode", a.IbgeCode, 7);
        if (ibge is not null && (ibge.Length != 7 || !ibge.All(char.IsAsciiDigit)))
            throw Errors.Field(field + "/ibgeCode", "invalido", "Código IBGE tem sete dígitos.");
        var lat = Coordinate(field + "/lat", a.Lat, 90);
        var lng = Coordinate(field + "/lng", a.Lng, 180);
        if (lat.HasValue != lng.HasValue) throw Errors.Field(field + "/lat", "par", "Informe latitude e longitude juntas.");
        return new Address
        {
            Cep = cep,
            Uf = Uf(field + "/uf", a.Uf),
            Municipality = Text(field + "/municipality", a.Municipality),
            IbgeCode = ibge,
            Street = Text(field + "/street", a.Street),
            Number = number,
            Complement = OptionalText(field + "/complement", a.Complement),
            District = Text(field + "/district", a.District),
            Lat = lat,
            Lng = lng,
        };
    }

    private static decimal? Coordinate(string field, string? raw, decimal limit)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim();
        if (!decimal.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)
            || v < -limit || v > limit || (s.Contains('.') && s[(s.IndexOf('.') + 1)..].Length > 6))
            throw Errors.Field(field, "invalido", $"Use decimal com até seis casas entre -{limit} e {limit}.");
        return v;
    }

    public static AddressView ToView(Address a) => new(
        a.Cep, a.Uf, a.Municipality, a.IbgeCode, a.Street, a.Number, a.Complement, a.District,
        a.Lat?.ToString("0.######", CultureInfo.InvariantCulture), a.Lng?.ToString("0.######", CultureInfo.InvariantCulture));

    /// <summary>Snapshot plano para diff de auditoria.</summary>
    public static string Flatten(Address a) =>
        $"{a.Street}, {a.Number}{(a.Complement is null ? "" : " " + a.Complement)} - {a.District}, {a.Municipality}/{a.Uf} {a.Cep}";

    /// <summary>
    /// CNPJ (inclusive alfanumérico) ou CPF com dígitos verificadores. Devolve apenas os caracteres significativos.
    /// </summary>
    public static string TaxId(string field, string? value)
    {
        var v = new string((value ?? "").Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
        var ok = v.Length switch
        {
            14 => v[..12].All(char.IsAsciiLetterOrDigit) && v[12..].All(char.IsAsciiDigit) && CnpjCheck(v[..12]) == v[12..],
            11 => v.All(char.IsAsciiDigit) && v.Distinct().Count() > 1 && CpfCheck(v[..9]) == v[9..],
            _ => false,
        };
        if (!ok) throw Errors.Field(field, "invalido", "Informe CNPJ ou CPF válido.");
        return v;
    }

    /// <summary>Dígitos verificadores de CNPJ (valor de cada caractere = código ASCII − 48).</summary>
    public static string CnpjCheck(string base12)
    {
        static int Digit(string s, int[] weights)
        {
            var sum = 0;
            for (var i = 0; i < s.Length; i++) sum += (s[i] - '0') * weights[i];
            var r = sum % 11;
            return r < 2 ? 0 : 11 - r;
        }
        int[] w1 = [5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];
        int[] w2 = [6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];
        var d1 = Digit(base12, w1);
        var d2 = Digit(base12 + d1, w2);
        return $"{d1}{d2}";
    }

    private static string CpfCheck(string base9)
    {
        static int Digit(string s)
        {
            var sum = 0;
            for (var i = 0; i < s.Length; i++) sum += (s[i] - '0') * (s.Length + 1 - i);
            var r = sum * 10 % 11;
            return r == 10 ? 0 : r;
        }
        var d1 = Digit(base9);
        var d2 = Digit(base9 + d1);
        return $"{d1}{d2}";
    }
}
