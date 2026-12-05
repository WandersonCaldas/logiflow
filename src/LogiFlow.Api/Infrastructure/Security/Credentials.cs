using System.Security.Cryptography;
using LogiFlow.Api.Infrastructure.Http;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;

namespace LogiFlow.Api.Infrastructure.Security;

/// <summary>Senhas com ASP.NET Identity PBKDF2 (V3), política 12–128 e rehash evolutivo.</summary>
public sealed class PasswordService
{
    private readonly PasswordHasher<object> _hasher = new(Microsoft.Extensions.Options.Options.Create(
        new PasswordHasherOptions { CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3, IterationCount = 600_000 }));

    /// <summary>Hash fixo usado para equalizar tempo quando a conta não existe.</summary>
    private readonly Lazy<string> _dummy;

    public PasswordService() => _dummy = new Lazy<string>(() => _hasher.HashPassword(new object(), "conta-inexistente-placeholder"));

    public static void Validate(string? password, string field = "/password")
    {
        if (password is null || password.Length < 12 || password.Length > 128)
            throw Errors.Field(field, "tamanho", "A senha deve ter de 12 a 128 caracteres.");
    }

    public string Hash(string password) => _hasher.HashPassword(new object(), password);

    /// <summary>Verifica; retorna (ok, novo hash se precisar rehash).</summary>
    public (bool Ok, string? Rehash) Verify(string? hash, string password)
    {
        var r = _hasher.VerifyHashedPassword(new object(), hash ?? _dummy.Value, password);
        if (hash is null) return (false, null);
        return r switch
        {
            PasswordVerificationResult.Success => (true, null),
            PasswordVerificationResult.SuccessRehashNeeded => (true, Hash(password)),
            _ => (false, null),
        };
    }
}

/// <summary>TOTP (RFC 6238, SHA-1, 6 dígitos, 30 s, janela ±1) com segredo cifrado e anti-replay por passo.</summary>
public sealed class TotpService(IDataProtectionProvider dp, TimeProvider clock)
{
    private readonly IDataProtector _protector = dp.CreateProtector("logiflow.totp.v1");

    public string NewSecret() => Base32.Encode(RandomNumberGenerator.GetBytes(20));
    public string Protect(string secret) => _protector.Protect(secret);
    public string Unprotect(string protectedSecret) => _protector.Unprotect(protectedSecret);

    public string ProvisioningUri(string secret, string accountLabel) =>
        $"otpauth://totp/LogiFlow:{Uri.EscapeDataString(accountLabel)}?secret={secret}&issuer=LogiFlow&digits=6&period=30";

    /// <summary>Valida o código e retorna o passo aceito (para anti-replay), ou null.</summary>
    public long? Verify(string secret, string? code, long? lastStep)
    {
        if (code is null || code.Length != 6 || !code.All(char.IsDigit)) return null;
        var key = Base32.Decode(secret);
        var step = clock.GetUtcNow().ToUnixTimeSeconds() / 30;
        for (var d = -1; d <= 1; d++)
        {
            var s = step + d;
            if (lastStep is not null && s <= lastStep) continue;
            if (CryptographicOperations.FixedTimeEquals(
                    System.Text.Encoding.ASCII.GetBytes(Compute(key, s)), System.Text.Encoding.ASCII.GetBytes(code)))
                return s;
        }
        return null;
    }

    public static string Compute(byte[] key, long step)
    {
        Span<byte> msg = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(msg, step);
        var h = HMACSHA1.HashData(key, msg);
        var o = h[^1] & 0x0f;
        var bin = ((h[o] & 0x7f) << 24) | (h[o + 1] << 16) | (h[o + 2] << 8) | h[o + 3];
        return (bin % 1_000_000).ToString("D6");
    }

    /// <summary>Gera 10 códigos de recuperação (exibidos uma vez) e seus hashes.</summary>
    public static (string[] Codes, List<string> Hashes) NewRecoveryCodes()
    {
        var codes = Enumerable.Range(0, 10).Select(_ => OpaqueTokens.NewHumanCode()[..11]).ToArray();
        return (codes, codes.Select(c => OpaqueTokens.Hash(OpaqueTokens.NormalizeHumanCode(c))).ToList());
    }
}

public static class Base32
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string Encode(byte[] data)
    {
        var sb = new System.Text.StringBuilder();
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b; bits += 8;
            while (bits >= 5) { sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]); bits -= 5; }
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    public static byte[] Decode(string s)
    {
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var c in s.TrimEnd('=').ToUpperInvariant())
        {
            var v = Alphabet.IndexOf(c);
            if (v < 0) throw new FormatException("Base32 inválido");
            buffer = (buffer << 5) | v; bits += 5;
            if (bits >= 8) { bytes.Add((byte)((buffer >> (bits - 8)) & 0xff)); bits -= 8; }
        }
        return bytes.ToArray();
    }
}
