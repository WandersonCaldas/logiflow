using System.Text;
using LogiFlow.Api.Infrastructure;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Acesso.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LogiFlow.Api.Modules.Acesso;

/// <summary>
/// Sessões (EP-02-01 a EP-02-07): login neutro, contexto único por vez, refresh opaco rotativo por família com
/// detecção de reuso, logout e revogação. Executa dentro da transação aberta pelo ScopeGate.
/// </summary>
public sealed class SessionService(
    AppDbContext db,
    RequestContext rc,
    SessionResolver resolver,
    TokenService tokens,
    SessionCookies cookies,
    PasswordService passwords,
    TotpService totp,
    AuthThrottle throttle,
    SecurityEventWriter security,
    IOptions<LogiFlowOptions> opt,
    IDbContextFactory<AppDbContext> dbFactory,
    TimeProvider clock)
{
    private readonly byte[] _pseudoKey = Encoding.UTF8.GetBytes(opt.Value.Secrets.Read("csrf_key"));

    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    public string AccountKey(string emailNorm) => OpaqueTokens.Pseudonym(emailNorm, _pseudoKey);

    private sealed class AccountLookup
    {
        public Guid Id { get; set; }
        public string PasswordHash { get; set; } = "";
        public bool Active { get; set; }
        public bool MfaEnabled { get; set; }
    }

    public async Task<AuthResult> LoginAsync(HttpContext http, LoginRequest req, CancellationToken ct)
    {
        cookies.RequireCsrf(http.Request, null);
        var email = NormalizeEmail(req.Email);
        var ip = http.Connection.RemoteIpAddress?.ToString() ?? "?";
        var key = AccountKey(email);
        throttle.EnsureAllowed(ip, key);

        var found = await db.Database.SqlQuery<AccountLookup>(
                $"SELECT id, password_hash, active, mfa_enabled FROM iam.fn_account_by_email({email})")
            .SingleOrDefaultAsync(ct);
        var (ok, rehash) = passwords.Verify(found?.PasswordHash, req.Password);
        if (found is null || !ok || !found.Active)
        {
            throttle.Fail(ip, key);
            await security.WriteAsync("login", "failed", key, rc.CorrelationId);
            throw InvalidCredentials();
        }

        await db.ApplyAsync(ScopeValues.ForAccount(found.Id), ct);
        var account = await db.Accounts.SingleAsync(a => a.Id == found.Id, ct);

        if (account.TotpSecret is not null)
        {
            if (string.IsNullOrEmpty(req.MfaCode))
                return new AuthResult("mfa-required");
            if (!VerifySecondFactor(account, req.MfaCode))
            {
                throttle.Fail(ip, key);
                await security.WriteAsync("login-mfa", "failed", key, rc.CorrelationId);
                throw InvalidCredentials();
            }
        }

        if (rehash is not null) account.PasswordHash = rehash;
        throttle.Success(ip, key);

        var contexts = await resolver.MyContextsAsync(ct);
        var stage = MfaEnrollmentRequired(account, contexts) ? "mfa-enroll" : "context-required";
        var (session, refresh) = NewSession(account.Id, stage, http);
        db.Sessions.Add(session);
        await db.SaveChangesAsync(ct);
        cookies.SetSession(http.Response, refresh, session.FamilyId, session.AbsoluteExpiresAt);
        await security.WriteAsync("login", "success", key, rc.CorrelationId);
        return Issue(session, null);
    }

    /// <summary>TOTP com anti-replay ou código de recuperação de uso único.</summary>
    internal bool VerifySecondFactor(UserAccount account, string code)
    {
        var digits = code.Trim();
        if (digits.Length == 6 && digits.All(char.IsDigit))
        {
            var step = totp.Verify(totp.Unprotect(account.TotpSecret!), digits, account.TotpLastStep);
            if (step is null) return false;
            account.TotpLastStep = step;
            return true;
        }
        var hash = OpaqueTokens.Hash(OpaqueTokens.NormalizeHumanCode(code));
        if (!account.RecoveryHashes.Contains(hash)) return false;
        account.RecoveryHashes = account.RecoveryHashes.Where(h => h != hash).ToList();
        return true;
    }

    internal bool MfaEnrollmentRequired(UserAccount account, IEnumerable<SessionResolver.ContextRow> contexts) =>
        opt.Value.Auth.EnforceMfa && account.TotpSecret is null &&
        contexts.Any(c => c.RoleCode is not null && BaseRoleTemplates.RequireMfa.Contains(c.RoleCode));

    public async Task<IReadOnlyList<ContextView>> ContextsAsync(CancellationToken ct) =>
        (await resolver.MyContextsAsync(ct)).Select(c => ToView(c, null)).ToList();

    public async Task<AuthResult> SelectAsync(HttpContext http, SelectContextRequest req, CancellationToken ct)
    {
        var contexts = await resolver.MyContextsAsync(ct);
        var target = contexts.SingleOrDefault(c => c.MembershipId == req.MembershipId) ?? throw Errors.NotFound();
        if (req.BranchId is { } b && (target.Realm != "admin" || !target.Branches.Any(x => x.Id == b)))
            throw Errors.Field("/branchId", "fora_do_alcance", "Filial indisponível para este vínculo.");

        var session = await db.Sessions.SingleAsync(s => s.Id == rc.SessionId, ct);
        var account = await db.Accounts.AsNoTracking().SingleAsync(a => a.Id == rc.AccountId, ct);
        var refresh = OpaqueTokens.New();
        var now = clock.GetUtcNow();
        session.PreviousRefreshHash = session.RefreshHash;
        session.RefreshHash = OpaqueTokens.Hash(refresh);
        session.RotatedAt = now;
        session.ExpiresAt = Min(now.AddHours(opt.Value.Auth.RefreshIdleHours), session.AbsoluteExpiresAt);

        if (opt.Value.Auth.EnforceMfa && account.TotpSecret is null && target.RoleCode is not null &&
            BaseRoleTemplates.RequireMfa.Contains(target.RoleCode))
        {
            session.Stage = "mfa-enroll";
            session.MembershipId = null;
            session.TenantId = null;
            session.BranchId = null;
        }
        else
        {
            session.Stage = "ready";
            session.MembershipId = target.MembershipId;
            session.TenantId = target.TenantId;
            session.BranchId = req.BranchId;
            session.AuthRevision = target.AuthRevision;
        }
        await db.SaveChangesAsync(ct);
        cookies.SetSession(http.Response, refresh, session.FamilyId, session.AbsoluteExpiresAt);
        await security.WriteAsync("context-select", "success", null, rc.CorrelationId);
        return Issue(session, session.Stage == "ready" ? ToView(target, req.BranchId) : null);
    }

    public async Task<SessionView> SessionAsync(CancellationToken ct)
    {
        var account = await db.Accounts.AsNoTracking().SingleAsync(a => a.Id == rc.AccountId, ct);
        var now = clock.GetUtcNow();
        var sessions = await db.Sessions.AsNoTracking()
            .Where(s => s.AccountId == rc.AccountId && s.RevokedAt == null && s.AbsoluteExpiresAt > now && s.ExpiresAt > now)
            .OrderByDescending(s => s.LastSeenAt)
            .Select(s => new SessionItemView(s.Id, s.LastSeenAt, s.ExpiresAt, s.Id == rc.SessionId))
            .ToListAsync(ct);
        ContextView? ctxView = null;
        if (rc.IsReady)
        {
            var row = await resolver.LoadContextAsync(rc.RequireMembership(), ct);
            if (row is not null) ctxView = ToView(row, rc.SelectedBranchId);
            // Contexto RLS foi sobrescrito por fn_my_contexts? Não: SqlQuery não altera set_config.
        }
        return new SessionView(ctxView, new SessionUserView(account.Id, account.Name, account.EmailNorm), rc.Stage!,
            rc.Permissions.OrderBy(p => p, StringComparer.Ordinal).ToList(), account.TotpSecret is not null, sessions);
    }

    private sealed class RefreshLookup
    {
        public Guid Id { get; set; }
        public Guid AccountId { get; set; }
        public Guid FamilyId { get; set; }
        public bool Reused { get; set; }
    }

    public async Task<AuthResult> RefreshAsync(HttpContext http, CancellationToken ct)
    {
        var presented = http.Request.Cookies[SessionCookies.RefreshCookie];
        if (string.IsNullOrEmpty(presented)) throw Errors.Unauthorized();
        var hash = OpaqueTokens.Hash(presented);
        var found = await db.Database.SqlQuery<RefreshLookup>(
                $"SELECT id, account_id, family_id, reused FROM iam.fn_session_by_refresh({hash})")
            .SingleOrDefaultAsync(ct);
        if (found is null)
        {
            cookies.Clear(http.Response);
            throw Errors.Unauthorized();
        }
        cookies.RequireCsrf(http.Request, found.FamilyId);
        await db.ApplyAsync(ScopeValues.ForAccount(found.AccountId), ct);
        var now = clock.GetUtcNow();

        if (found.Reused)
        {
            // Reuso de refresh rotacionado: revoga a família inteira em transação própria (persiste apesar do 401).
            await using (var own = await dbFactory.CreateDbContextAsync(ct))
            {
                await own.InScopeAsync(ScopeValues.ForAccount(found.AccountId), async () =>
                {
                    var now2 = clock.GetUtcNow();
                    var fam = await own.Sessions.Where(s => s.FamilyId == found.FamilyId && s.RevokedAt == null).ToListAsync(ct);
                    foreach (var s in fam) { s.RevokedAt = now2; s.RevokeReason = "refresh-reuse"; }
                    await own.SaveChangesAsync(ct);
                }, ct);
            }
            cookies.Clear(http.Response);
            await security.WriteAsync("refresh-reuse", "revoked", null, rc.CorrelationId);
            throw Errors.Unauthorized();
        }

        var session = await db.Sessions.SingleAsync(s => s.Id == found.Id, ct);
        var account = await db.Accounts.AsNoTracking().SingleAsync(a => a.Id == found.AccountId, ct);
        if (session.RevokedAt is not null || session.ExpiresAt <= now || session.AbsoluteExpiresAt <= now || !account.Active)
        {
            cookies.Clear(http.Response);
            throw Errors.Unauthorized();
        }

        ContextView? ctxView = null;
        if (session.Stage == "ready")
        {
            var row = await resolver.LoadContextAsync(session.MembershipId!.Value, ct);
            if (row is null || row.AuthRevision != session.AuthRevision ||
                (session.BranchId is { } b && !row.AllBranches && !row.BranchIds.Contains(b)))
            {
                session.RevokedAt = now;
                session.RevokeReason = "auth-revision";
                await db.SaveChangesAsync(ct);
                cookies.Clear(http.Response);
                throw Errors.Unauthorized();
            }
            ctxView = ToView(row, session.BranchId);
        }

        var refresh = OpaqueTokens.New();
        session.PreviousRefreshHash = session.RefreshHash;
        session.RefreshHash = OpaqueTokens.Hash(refresh);
        session.RotatedAt = now;
        session.LastSeenAt = now;
        session.ExpiresAt = Min(now.AddHours(opt.Value.Auth.RefreshIdleHours), session.AbsoluteExpiresAt);
        await db.SaveChangesAsync(ct);
        cookies.SetSession(http.Response, refresh, session.FamilyId, session.AbsoluteExpiresAt);
        return Issue(session, ctxView);
    }

    public async Task LogoutAsync(HttpContext http, CancellationToken ct)
    {
        cookies.RequireCsrf(http.Request, rc.FamilyId);
        await RevokeFamilyAsync(rc.FamilyId!.Value, "logout", ct);
        await db.SaveChangesAsync(ct);
        cookies.Clear(http.Response);
        await security.WriteAsync("logout", "success", null, rc.CorrelationId);
    }

    public async Task RevokeSessionAsync(Guid id, string reason, CancellationToken ct)
    {
        var s = await db.Sessions.SingleOrDefaultAsync(x => x.Id == id && x.AccountId == rc.AccountId, ct)
                ?? throw Errors.NotFound();
        if (s.RevokedAt is null)
        {
            s.RevokedAt = clock.GetUtcNow();
            s.RevokeReason = Truncate(reason, 1000);
            await db.SaveChangesAsync(ct);
        }
        await security.WriteAsync("session-revoke", "success", null, rc.CorrelationId);
    }

    /// <summary>Revoga todas as demais famílias da conta (troca de senha/MFA — RN-02-04).</summary>
    public async Task RevokeOtherFamiliesAsync(Guid accountId, Guid? keepFamily, string reason, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var list = await db.Sessions.Where(s => s.AccountId == accountId && s.RevokedAt == null &&
                                                (keepFamily == null || s.FamilyId != keepFamily)).ToListAsync(ct);
        foreach (var s in list) { s.RevokedAt = now; s.RevokeReason = reason; }
    }

    private async Task RevokeFamilyAsync(Guid familyId, string reason, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var list = await db.Sessions.Where(s => s.FamilyId == familyId && s.RevokedAt == null).ToListAsync(ct);
        foreach (var s in list) { s.RevokedAt = now; s.RevokeReason = reason; }
    }

    private (Session Session, string Refresh) NewSession(Guid accountId, string stage, HttpContext http)
    {
        var now = clock.GetUtcNow();
        var refresh = OpaqueTokens.New();
        var o = opt.Value.Auth;
        var absolute = now.AddDays(o.RefreshAbsoluteDays);
        var ua = http.Request.Headers.UserAgent.ToString();
        return (new Session
        {
            Id = Guid.CreateVersion7(),
            AccountId = accountId,
            FamilyId = Guid.NewGuid(),
            RefreshHash = OpaqueTokens.Hash(refresh),
            Stage = stage,
            CreatedAt = now,
            LastSeenAt = now,
            ExpiresAt = Min(now.AddHours(o.RefreshIdleHours), absolute),
            AbsoluteExpiresAt = absolute,
            UserAgentLabel = UserAgentLabel(ua),
        }, refresh);
    }

    private AuthResult Issue(Session s, ContextView? context)
    {
        var (token, expiresIn) = tokens.IssueAccess(new AccessClaims(s.AccountId, s.Id, s.Stage, s.MembershipId, s.AuthRevision));
        return new AuthResult(s.Stage, token, "Bearer", expiresIn, context);
    }

    public static ContextView ToView(SessionResolver.ContextRow c, Guid? selectedBranch) => new(
        c.MembershipId, c.TenantId, c.TenantName, c.Realm == "client" ? "client" : "admin", c.ClientId, c.ClientName,
        selectedBranch, c.Branches.Select(b => new BranchRefView(b.Id, b.Name)).ToList(), c.AllBranches);

    private static ProblemException InvalidCredentials() =>
        new(401, "SESSAO_INVALIDA", "E-mail, senha ou código inválidos.");

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;

    private static string Truncate(string s, int n) => s.Length <= n ? s : s[..n];

    /// <summary>Rótulo genérico do navegador, sem identificadores (minimização).</summary>
    private static string UserAgentLabel(string ua) =>
        ua.Contains("Firefox", StringComparison.Ordinal) ? "Firefox"
        : ua.Contains("Edg/", StringComparison.Ordinal) ? "Edge"
        : ua.Contains("Chrome", StringComparison.Ordinal) ? "Chrome"
        : ua.Contains("Safari", StringComparison.Ordinal) ? "Safari"
        : "Navegador";
}
