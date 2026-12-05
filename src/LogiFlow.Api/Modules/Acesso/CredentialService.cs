using System.Text.Json;
using LogiFlow.Api.Infrastructure;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Acesso.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Acesso;

/// <summary>
/// Credenciais (RF-02-03, RF-02-04, RN-02-04): redefinição por e-mail com resposta neutra, troca de senha, recuperação
/// manual emitida por TA/CA (token único de 30 min, motivo obrigatório), e MFA TOTP com códigos de recuperação.
/// Mudança de senha ou MFA revoga as demais famílias de sessão. Códigos nunca vão para log, trilha ou replay.
/// </summary>
public sealed class CredentialService(
    AppDbContext db,
    RequestContext rc,
    SessionService sessions,
    SessionResolver resolver,
    MembersService members,
    AccessPolicy policy,
    SessionCookies cookies,
    PasswordService passwords,
    TotpService totp,
    AuthThrottle throttle,
    AuditWriter audit,
    SecurityEventWriter security,
    IDataProtectionProvider dataProtection,
    TimeProvider clock,
    ILogger<CredentialService> log)
{
    public static readonly TimeSpan ResetValidity = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan MfaSetupValidity = TimeSpan.FromMinutes(10);
    public const string ResetOutboxEvent = "acesso.senha.entrega-smtp";
    private readonly IDataProtector _protector = dataProtection.CreateProtector(ChallengeProtection.Purpose);

    private sealed class ExclusiveRow
    {
        public bool Exclusive { get; set; }
    }

    private sealed class AccountLookup
    {
        public Guid Id { get; set; }
        public string PasswordHash { get; set; } = "";
        public bool Active { get; set; }
        public bool MfaEnabled { get; set; }
    }

    // ------------------------------------------------------------------ EP-02-20 · solicitação neutra

    /// <summary>Sempre 202: não revela se o endereço existe. Conta ativa recebe desafio de 30 min para entrega SMTP.</summary>
    public async Task RequestResetAsync(HttpContext http, ResetRequest req, CancellationToken ct)
    {
        cookies.RequireCsrf(http.Request, null);
        var email = SessionService.NormalizeEmail(req.Email);
        var ip = http.Connection.RemoteIpAddress?.ToString() ?? "?";
        var key = sessions.AccountKey(email);
        throttle.EnsureAllowed(ip, key);
        // Cada solicitação conta no limite por conta/IP, exista ou não a conta (sem oráculo por limite).
        throttle.Fail(ip, key);

        var found = await db.Database.SqlQuery<AccountLookup>(
                $"SELECT id, password_hash, active, mfa_enabled FROM iam.fn_account_by_email({email})")
            .SingleOrDefaultAsync(ct);
        if (found is null || !found.Active)
        {
            await security.WriteAsync("password-reset-request", "accepted", key, rc.CorrelationId);
            return;
        }

        await db.ApplyAsync(ScopeValues.ForAccount(found.Id), ct);
        var now = clock.GetUtcNow();
        var previous = await db.Challenges.Where(c => c.Kind == "reset" && c.TenantId == null && c.AccountId == found.Id &&
                                                      c.ConsumedAt == null && c.RevokedAt == null).ToListAsync(ct);
        foreach (var p in previous) { p.RevokedAt = now; p.RevokeReason = "substituído"; p.ProtectedPayload = null; }

        var code = OpaqueTokens.NewHumanCode();
        var ch = new Challenge
        {
            Id = Guid.CreateVersion7(), Kind = "reset", TokenHash = ChallengeProtection.HashCode(code), AccountId = found.Id,
            EmailNorm = email, Delivery = "smtp", ProtectedPayload = _protector.Protect(code), CreatedAt = now,
            ExpiresAt = now + ResetValidity,
        };
        db.Challenges.Add(ch);
        await db.SaveChangesAsync(ct);

        // Entrega pela outbox do primeiro contexto ativo da conta (escopo de tenant exigido pela fila); sem contexto,
        // o desafio fica sem canal e a recuperação segue pelo fluxo manual autorizado.
        var context = (await resolver.MyContextsAsync(ct)).FirstOrDefault();
        if (context is not null)
        {
            await db.ApplyAsync(new ScopeValues
            {
                AccountId = found.Id, TenantId = context.TenantId, ClientId = context.ClientId, Portal = "system", AllBranches = true,
            }, ct);
            var outbox = new OutboxMessage
            {
                Id = Guid.CreateVersion7(), TenantId = context.TenantId, ClientId = context.ClientId, EventType = ResetOutboxEvent,
                AggregateType = "iam.challenge", AggregateId = ch.Id,
                PayloadJson = JsonSerializer.Serialize(new { challengeId = ch.Id, template = "redefinicao-senha", schema = 1 }),
                OccurredAt = now, AvailableAt = now, CorrelationId = rc.CorrelationId,
            };
            db.Outbox.Add(outbox);
            await db.SaveChangesAsync(ct);
            log.LogInformation("Redefinição {ChallengeId} enfileirada para entrega SMTP (outbox {OutboxId})", ch.Id, outbox.Id);
        }
        await security.WriteAsync("password-reset-request", "accepted", key, rc.CorrelationId);
    }

    // ------------------------------------------------------------------ EP-02-21 · aplicar código

    public async Task ResetAsync(HttpContext http, ResetApply req, CancellationToken ct)
    {
        cookies.RequireCsrf(http.Request, null);
        var ip = http.Connection.RemoteIpAddress?.ToString() ?? "?";
        throttle.EnsureAllowed(ip, null);
        PasswordService.Validate(req.NewPassword, "/newPassword");
        var hash = ChallengeProtection.HashCode(req.Code);
        var found = await db.Database.SqlQuery<ChallengeLookup>(
                $"SELECT id, tenant_id, client_id, account_id, email_norm, expires_at, consumed_at, revoked_at FROM iam.fn_find_challenge('reset', {hash})")
            .SingleOrDefaultAsync(ct);
        var now = clock.GetUtcNow();
        if (found is null || found.AccountId is null || found.ConsumedAt is not null || found.RevokedAt is not null || found.ExpiresAt <= now)
            throw await InvalidResetAsync(ip);

        var accountId = found.AccountId.Value;
        await db.ApplyAsync(new ScopeValues
        {
            AccountId = accountId, TenantId = found.TenantId, ClientId = found.ClientId,
            Portal = found.TenantId is null ? null : "system", AllBranches = found.TenantId is not null,
        }, ct);
        var account = await db.Accounts.SingleOrDefaultAsync(a => a.Id == accountId, ct);
        if (account is null || !account.Active) throw await InvalidResetAsync(ip);

        account.PasswordHash = passwords.Hash(req.NewPassword);
        account.PasswordChangedAt = now;
        var manual = found.TenantId is not null;
        if (manual)
        {
            // Recuperação manual autorizada também redefine o segundo fator (perda do autenticador);
            // perfis que exigem MFA voltam à etapa mfa-enroll no próximo login.
            account.TotpSecret = null;
            account.TotpPendingSecret = null;
            account.TotpPendingExpiresAt = null;
            account.TotpLastStep = null;
            account.RecoveryHashes = [];
        }

        var challenges = await db.Challenges.Where(c => c.Kind == "reset" && c.AccountId == accountId && c.ConsumedAt == null &&
                                                        c.RevokedAt == null && (c.TenantId == null || c.TenantId == found.TenantId))
            .ToListAsync(ct);
        foreach (var c in challenges)
        {
            if (c.Id == found.Id) c.ConsumedAt = now;
            else { c.RevokedAt = now; c.RevokeReason = "senha redefinida"; }
            c.ProtectedPayload = null;
        }
        await sessions.RevokeOtherFamiliesAsync(accountId, null, manual ? "manual-recovery" : "password-reset", ct);

        rc.AccountId = accountId;
        rc.TenantId = found.TenantId;
        rc.ClientId = found.ClientId;
        audit.Record(manual ? "acesso.recuperacao.aplicar" : "acesso.senha.redefinir", "iam.user_account", accountId,
            [new FieldChange("password", null, "***")], tenantId: found.TenantId, clientId: found.ClientId);
        await db.SaveChangesAsync(ct);
        throttle.Success(ip, null);
        await security.WriteAsync(manual ? "manual-recovery" : "password-reset", "success", sessions.AccountKey(account.EmailNorm), rc.CorrelationId);
    }

    private async Task<ProblemException> InvalidResetAsync(string ip)
    {
        throttle.Fail(ip, null);
        await security.WriteAsync("password-reset", "invalid-code", null, rc.CorrelationId);
        return new ProblemException(422, "REGRA_VIOLADA", "Código inválido, expirado ou já utilizado.");
    }

    // ------------------------------------------------------------------ EP-02-22 · troca com senha atual

    public async Task ChangePasswordAsync(HttpContext http, ChangePasswordRequest req, CancellationToken ct)
    {
        var account = await LoadSelfAsync(ct);
        await RequirePasswordAsync(http, account, req.CurrentPassword, "/currentPassword");
        PasswordService.Validate(req.NewPassword, "/newPassword");
        if (passwords.Verify(account.PasswordHash, req.NewPassword).Ok)
            throw Errors.Field("/newPassword", "repetida", "Escolha uma senha diferente da atual.");
        account.PasswordHash = passwords.Hash(req.NewPassword);
        account.PasswordChangedAt = clock.GetUtcNow();
        await sessions.RevokeOtherFamiliesAsync(account.Id, rc.FamilyId, "password-change", ct);
        audit.Record("acesso.senha.alterar", "iam.user_account", account.Id, [new FieldChange("password", null, "***")]);
        await db.SaveChangesAsync(ct);
        await security.WriteAsync("password-change", "success", sessions.AccountKey(account.EmailNorm), rc.CorrelationId);
    }

    // ------------------------------------------------------------------ EP-02-23..25 · MFA

    public async Task<MfaSetupView> MfaSetupAsync(HttpContext http, MfaSetupRequest req, CancellationToken ct)
    {
        var account = await LoadSelfAsync(ct);
        await RequirePasswordAsync(http, account, req.Password, "/password");
        if (account.TotpSecret is not null) throw Errors.State("O segundo fator já está ativo.");
        var secret = totp.NewSecret();
        var expires = clock.GetUtcNow() + MfaSetupValidity;
        account.TotpPendingSecret = totp.Protect(secret);
        account.TotpPendingExpiresAt = expires;
        await db.SaveChangesAsync(ct);
        await security.WriteAsync("mfa-setup", "success", sessions.AccountKey(account.EmailNorm), rc.CorrelationId);
        return new MfaSetupView(totp.ProvisioningUri(secret, account.EmailNorm), expires);
    }

    /// <summary>
    /// Ativa o TOTP preparado e devolve códigos de recuperação (uma vez). Na etapa mfa-enroll a sessão passa a
    /// context-required (novo token via refresh). Revoga as demais famílias.
    /// </summary>
    public async Task<MfaEnableView> MfaEnableAsync(HttpContext http, MfaEnableRequest req, CancellationToken ct)
    {
        var account = await LoadSelfAsync(ct);
        var now = clock.GetUtcNow();
        if (account.TotpSecret is not null) throw Errors.State("O segundo fator já está ativo.");
        if (account.TotpPendingSecret is null || account.TotpPendingExpiresAt is null || account.TotpPendingExpiresAt <= now)
            throw Errors.State("Prepare o segundo fator novamente.");
        var ip = http.Connection.RemoteIpAddress?.ToString() ?? "?";
        var key = sessions.AccountKey(account.EmailNorm);
        throttle.EnsureAllowed(ip, key);
        var step = totp.Verify(totp.Unprotect(account.TotpPendingSecret), req.Code.Trim(), account.TotpLastStep);
        if (step is null)
        {
            throttle.Fail(ip, key);
            await security.WriteAsync("mfa-enable", "failed", key, rc.CorrelationId);
            throw Errors.Field("/code", "invalido", "Código inválido.");
        }
        throttle.Success(ip, key);

        var (codes, hashes) = TotpService.NewRecoveryCodes();
        account.TotpSecret = account.TotpPendingSecret;
        account.TotpPendingSecret = null;
        account.TotpPendingExpiresAt = null;
        account.TotpLastStep = step;
        account.RecoveryHashes = hashes;

        var session = await db.Sessions.SingleAsync(s => s.Id == rc.SessionId, ct);
        if (session.Stage == "mfa-enroll") session.Stage = "context-required";
        await sessions.RevokeOtherFamiliesAsync(account.Id, rc.FamilyId, "mfa-enable", ct);
        audit.Record("acesso.mfa.ativar", "iam.user_account", account.Id, [new FieldChange("mfaEnabled", "false", "true")]);
        await db.SaveChangesAsync(ct);
        await security.WriteAsync("mfa-enable", "success", key, rc.CorrelationId);
        return new MfaEnableView(codes);
    }

    public async Task MfaDisableAsync(HttpContext http, MfaDisableRequest req, CancellationToken ct)
    {
        var account = await LoadSelfAsync(ct);
        await RequirePasswordAsync(http, account, req.Password, "/password");
        if (account.TotpSecret is null) throw Errors.State("O segundo fator não está ativo.");
        var ip = http.Connection.RemoteIpAddress?.ToString() ?? "?";
        var key = sessions.AccountKey(account.EmailNorm);
        if (!sessions.VerifySecondFactor(account, req.Code))
        {
            throttle.Fail(ip, key);
            await security.WriteAsync("mfa-disable", "failed", key, rc.CorrelationId);
            throw Errors.Field("/code", "invalido", "Código inválido.");
        }
        account.TotpSecret = null;
        account.TotpLastStep = null;
        account.RecoveryHashes = [];

        // Perfil que exige MFA volta à etapa mfa-enroll (sem contexto) até nova ativação.
        var contexts = await resolver.MyContextsAsync(ct);
        if (sessions.MfaEnrollmentRequired(account, contexts))
        {
            var session = await db.Sessions.SingleAsync(s => s.Id == rc.SessionId, ct);
            session.Stage = "mfa-enroll";
            session.MembershipId = null;
            session.TenantId = null;
            session.BranchId = null;
        }
        await sessions.RevokeOtherFamiliesAsync(account.Id, rc.FamilyId, "mfa-disable", ct);
        audit.Record("acesso.mfa.desativar", "iam.user_account", account.Id, [new FieldChange("mfaEnabled", "true", "false")]);
        await db.SaveChangesAsync(ct);
        await security.WriteAsync("mfa-disable", "success", key, rc.CorrelationId);
    }

    // ------------------------------------------------------------------ EP-02-26/27 · recuperação manual

    /// <summary>EP-02-26: TA emite código de recuperação para vínculo interno no seu alcance.</summary>
    public async Task<ManualResetView> ManualResetInternalAsync(Guid membershipId, string reason, CancellationToken ct)
    {
        var view = await members.GetInternalAsync(membershipId, ct); // 404 fora do escopo
        var tenant = rc.RequireTenant();
        var m = await db.Memberships.AsNoTracking().SingleAsync(x => x.TenantId == tenant && x.Id == membershipId, ct);
        var branches = view.BranchIds ?? [];
        if (!policy.CoversTarget(m.AllBranches, branches.ToList())) throw Errors.Rule("O vínculo tem alcance de filiais superior ao seu.");
        var role = await db.Roles.AsNoTracking().SingleAsync(r => r.TenantId == tenant && r.Id == m.RoleId, ct);
        policy.RequireDelegable(role.Permissions, "/id");
        return await IssueManualAsync(m, reason, "acesso.recuperacao.emitir", ct);
    }

    /// <summary>EP-02-27: CA emite código de recuperação para membro da equipe do próprio cliente.</summary>
    public async Task<ManualResetView> ManualResetTeamAsync(Guid membershipId, string reason, CancellationToken ct)
    {
        var tenant = rc.RequireTenant();
        var client = rc.RequireClient();
        var m = await db.Memberships.AsNoTracking()
                    .SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == membershipId && x.ClientId == client, ct)
                ?? throw Errors.NotFound();
        return await IssueManualAsync(m, reason, "acesso.equipe.recuperacao-emitir", ct);
    }

    private async Task<ManualResetView> IssueManualAsync(Membership m, string reason, string action, CancellationToken ct)
    {
        reason = reason.Trim();
        if (reason.Length == 0) throw Errors.Field("/reason", "obrigatorio", "Informe o motivo.");
        // Decisão de dois atores: ninguém emite recuperação para a própria conta.
        if (m.AccountId == rc.AccountId) throw Errors.Rule("Use o fluxo da própria conta para alterar sua credencial.");
        if (!m.Active) throw Errors.State("O vínculo está inativo.");
        // Credencial é global: só é recuperável aqui se a conta não tiver vínculos em outros contextos.
        var exclusive = await db.Database.SqlQuery<ExclusiveRow>($"SELECT iam.fn_account_exclusive_to({m.Id}) AS exclusive").SingleAsync(ct);
        if (!exclusive.Exclusive)
            throw Errors.Rule("A conta possui outros vínculos; a recuperação deve ser feita pelo titular por e-mail.");

        var tenant = rc.RequireTenant();
        var now = clock.GetUtcNow();
        var previous = await db.Challenges.Where(c => c.Kind == "reset" && c.TenantId == tenant && c.AccountId == m.AccountId &&
                                                      c.ConsumedAt == null && c.RevokedAt == null).ToListAsync(ct);
        foreach (var p in previous) { p.RevokedAt = now; p.RevokeReason = "substituído"; }

        var code = OpaqueTokens.NewHumanCode();
        var ch = new Challenge
        {
            Id = Guid.CreateVersion7(), Kind = "reset", TokenHash = ChallengeProtection.HashCode(code), TenantId = tenant,
            ClientId = m.ClientId, AccountId = m.AccountId, Delivery = "manual", IssuedByMembershipId = rc.MembershipId,
            IssuedByAccountId = rc.AccountId, Reason = reason, CreatedAt = now, ExpiresAt = now + ResetValidity,
        };
        db.Challenges.Add(ch);
        // TE-02-04: trilha com motivo e identificador, sem o código.
        audit.Record(action, "iam.membership", m.Id, [new FieldChange("challengeId", null, ch.Id.ToString())], reason,
            clientId: m.ClientId);
        await db.SaveChangesAsync(ct);
        await security.WriteAsync("manual-recovery-issued", "success", null, rc.CorrelationId);
        return new ManualResetView(code, ch.ExpiresAt);
    }

    // ------------------------------------------------------------------ apoio

    private async Task<UserAccount> LoadSelfAsync(CancellationToken ct) =>
        await db.Accounts.SingleAsync(a => a.Id == rc.AccountId, ct);

    private async Task RequirePasswordAsync(HttpContext http, UserAccount account, string password, string field)
    {
        var ip = http.Connection.RemoteIpAddress?.ToString() ?? "?";
        var key = sessions.AccountKey(account.EmailNorm);
        throttle.EnsureAllowed(ip, key);
        var (ok, _) = passwords.Verify(account.PasswordHash, password);
        if (!ok)
        {
            throttle.Fail(ip, key);
            await security.WriteAsync("password-confirm", "failed", key, rc.CorrelationId);
            throw Errors.Field(field, "invalida", "Senha incorreta.");
        }
        throttle.Success(ip, key);
    }
}
