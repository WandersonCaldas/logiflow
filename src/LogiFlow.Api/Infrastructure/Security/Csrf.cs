using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using LogiFlow.Api.Infrastructure.Http;

namespace LogiFlow.Api.Infrastructure.Security;

/// <summary>
/// Cookies de sessão e anti-CSRF de dupla apresentação. Refresh: HttpOnly, SameSite=Strict, Path=/api/v1/auth.
/// Intenção CSRF: cookie legível pelo frontend vinculado à família (HMAC), enviado em X-CSRF-Token.
/// Antes de existir sessão (login), aceita par cookie/cabeçalho gerado no navegador + Origin do próprio domínio.
/// </summary>
public sealed class SessionCookies(IOptions<LogiFlowOptions> opt)
{
    public const string RefreshCookie = "lf_refresh";
    public const string CsrfCookie = "lf_csrf";
    public const string CsrfHeader = "X-CSRF-Token";
    private const string RefreshPath = "/api/v1/auth";

    private readonly byte[] _key = Encoding.UTF8.GetBytes(opt.Value.Secrets.Read("csrf_key"));
    private bool Secure => opt.Value.Auth.SecureCookies;

    public string CsrfFor(Guid familyId) =>
        Base64UrlEncoder.Encode(HMACSHA256.HashData(_key, familyId.ToByteArray()));

    public void SetSession(HttpResponse res, string refresh, Guid familyId, DateTimeOffset absoluteExpiry)
    {
        res.Cookies.Append(RefreshCookie, refresh, new CookieOptions
        {
            HttpOnly = true, Secure = Secure, SameSite = SameSiteMode.Strict, Path = RefreshPath,
            Expires = absoluteExpiry, IsEssential = true,
        });
        res.Cookies.Append(CsrfCookie, CsrfFor(familyId), new CookieOptions
        {
            HttpOnly = false, Secure = Secure, SameSite = SameSiteMode.Strict, Path = "/",
            Expires = absoluteExpiry, IsEssential = true,
        });
    }

    public void Clear(HttpResponse res)
    {
        res.Cookies.Delete(RefreshCookie, new CookieOptions { Path = RefreshPath, Secure = Secure, SameSite = SameSiteMode.Strict });
        res.Cookies.Delete(CsrfCookie, new CookieOptions { Path = "/", Secure = Secure, SameSite = SameSiteMode.Strict });
    }

    /// <summary>Origin precisa ser o domínio público configurado (ou ausente apenas em chamadas não-navegador de mesmo host).</summary>
    public void RequireSameOrigin(HttpRequest req)
    {
        var origin = req.Headers.Origin.ToString();
        if (string.IsNullOrEmpty(origin))
        {
            var fetchSite = req.Headers["Sec-Fetch-Site"].ToString();
            if (fetchSite is "cross-site" or "same-site") throw Errors.Forbidden("Origem não autorizada.");
            return;
        }
        var allowed = opt.Value.PublicOrigin.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (!allowed.Any(a => string.Equals(origin.TrimEnd('/'), a.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)))
            throw Errors.Forbidden("Origem não autorizada.");
    }

    /// <summary>Dupla apresentação: cabeçalho igual ao cookie; com família, cookie igual ao HMAC da família.</summary>
    public void RequireCsrf(HttpRequest req, Guid? familyId)
    {
        RequireSameOrigin(req);
        var header = req.Headers[CsrfHeader].ToString();
        var cookie = req.Cookies[CsrfCookie] ?? "";
        if (header.Length < 16 || !FixedEquals(header, cookie)) throw Errors.Forbidden("Falha na verificação de segurança da sessão.");
        if (familyId is { } f && !FixedEquals(cookie, CsrfFor(f))) throw Errors.Forbidden("Falha na verificação de segurança da sessão.");
    }

    private static bool FixedEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
