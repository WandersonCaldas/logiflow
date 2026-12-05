using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace LogiFlow.Api.Infrastructure.Security;

/// <summary>Chave ES256 de assinatura carregada de arquivo; kid derivado da chave pública.</summary>
public sealed class SigningKeys
{
    public ECDsaSecurityKey PrivateKey { get; }
    public ECDsaSecurityKey PublicKey { get; }
    public string KeyId { get; }

    public SigningKeys(IOptions<LogiFlowOptions> opt)
    {
        var pem = File.ReadAllText(opt.Value.Secrets.PathOf("jwt_signing_key.pem"));
        var ec = ECDsa.Create();
        ec.ImportFromPem(pem);
        var pub = ECDsa.Create(ec.ExportParameters(false));
        KeyId = Convert.ToHexString(SHA256.HashData(pub.ExportSubjectPublicKeyInfo()))[..16].ToLowerInvariant();
        PrivateKey = new ECDsaSecurityKey(ec) { KeyId = KeyId };
        PublicKey = new ECDsaSecurityKey(pub) { KeyId = KeyId };
    }
}

/// <summary>Claims do access token (até 10 min, só em memória no frontend).</summary>
public sealed record AccessClaims(Guid AccountId, Guid SessionId, string Stage, Guid? MembershipId, long AuthRevision);

public sealed class TokenService(SigningKeys keys, IOptions<LogiFlowOptions> opt, TimeProvider clock)
{
    public const string StageClaim = "stg";
    public const string MembershipClaim = "mid";
    public const string RevisionClaim = "rev";

    public (string Token, int ExpiresIn) IssueAccess(AccessClaims c)
    {
        var o = opt.Value.Auth;
        var now = clock.GetUtcNow();
        var exp = now.AddMinutes(o.AccessTokenMinutes);
        var claims = new Dictionary<string, object>
        {
            [JwtRegisteredClaimNames.Sub] = c.AccountId.ToString(),
            ["sid"] = c.SessionId.ToString(),
            [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString(),
            [StageClaim] = c.Stage,
            [RevisionClaim] = c.AuthRevision,
        };
        if (c.MembershipId is { } m) claims[MembershipClaim] = m.ToString();
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = o.Issuer,
            Audience = o.Audience,
            Claims = claims,
            NotBefore = now.UtcDateTime,
            IssuedAt = now.UtcDateTime,
            Expires = exp.UtcDateTime,
            SigningCredentials = new SigningCredentials(keys.PrivateKey, SecurityAlgorithms.EcdsaSha256),
        });
        return (token, o.AccessTokenMinutes * 60);
    }

    public TokenValidationParameters ValidationParameters() => new()
    {
        ValidIssuer = opt.Value.Auth.Issuer,
        ValidAudience = opt.Value.Auth.Audience,
        IssuerSigningKey = keys.PublicKey,
        ValidAlgorithms = [SecurityAlgorithms.EcdsaSha256],
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        RequireExpirationTime = true,
        RequireSignedTokens = true,
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = JwtRegisteredClaimNames.Sub,
    };
}

/// <summary>Tokens opacos (refresh, convite, redefinição) e seus hashes.</summary>
public static class OpaqueTokens
{
    /// <summary>256 bits aleatórios em base64url.</summary>
    public static string New() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    /// <summary>Código legível para repasse manual (sem caracteres ambíguos), 20 símbolos ≈ 100 bits.</summary>
    public static string NewHumanCode()
    {
        const string alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
        var chars = new char[20];
        for (var i = 0; i < chars.Length; i++) chars[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        return $"{new string(chars, 0, 5)}-{new string(chars, 5, 5)}-{new string(chars, 10, 5)}-{new string(chars, 15, 5)}";
    }

    public static string NormalizeHumanCode(string code) =>
        new string(code.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    /// <summary>Chave pseudonimizada para antifraude/limites (HMAC do e-mail normalizado).</summary>
    public static string Pseudonym(string value, byte[] key) =>
        Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(value)))[..32].ToLowerInvariant();
}
