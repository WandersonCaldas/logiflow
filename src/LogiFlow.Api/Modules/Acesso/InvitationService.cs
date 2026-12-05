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
/// Convites (RN-02-03, RN-02-05): token opaco de uso único guardado só como hash, validade de 48 h, destinatário fixo,
/// revogável antes do consumo. Entrega manual (código exibido uma vez) ou SMTP via outbox, com o código cifrado no
/// desafio (protectedPayload) até a entrega; nunca em log, replay ou trilha.
/// </summary>
public sealed class InvitationService(
    AppDbContext db,
    RequestContext rc,
    AccessPolicy policy,
    MembersService members,
    AuditWriter audit,
    Idempotency idempotency,
    SessionResolver resolver,
    SessionCookies cookies,
    PasswordService passwords,
    AuthThrottle throttle,
    SecurityEventWriter security,
    IDataProtectionProvider dataProtection,
    TimeProvider clock,
    ILogger<InvitationService> log)
{
    public static readonly TimeSpan Validity = TimeSpan.FromHours(48);
    public const string OutboxEvent = "acesso.convite.entrega-smtp";
    private readonly IDataProtector _protector = dataProtection.CreateProtector(ChallengeProtection.Purpose);

    private static readonly Dictionary<string, System.Linq.Expressions.Expression<Func<Challenge, object>>> Sorts = new()
    {
        ["createdAt"] = x => x.CreatedAt,
        ["email"] = x => x.EmailNorm!,
        ["expiresAt"] = x => x.ExpiresAt,
    };

    // ------------------------------------------------------------------ emissão

    private sealed record IssueSpec(Guid? ClientId, Guid RoleId, List<Guid>? Branches, string Email, string Delivery);

    /// <summary>EP-02-10: convite interno com perfil administrativo e filiais (null = global).</summary>
    public async Task<InvitationView> InviteInternalAsync(AdminInviteRequest req, CancellationToken ct)
    {
        if (!PatchFields.Present(req.BranchIds))
            throw Errors.Field("/branchIds", "obrigatorio", "Informe as filiais do vínculo ou null para alcance global.");
        var branches = PatchFields.Branches(req.BranchIds, "/branchIds");
        var email = SessionService.NormalizeEmail(req.Email);
        var input = new { email, req.RoleId, branches, req.Delivery };
        return await RunIssueAsync("acesso.convite.emitir", input, async () =>
        {
            var tenant = rc.RequireTenant();
            var role = await db.Roles.AsNoTracking()
                .SingleOrDefaultAsync(r => r.TenantId == tenant && r.Id == req.RoleId && r.Realm == "admin" && r.ClientId == null && r.Active, ct)
                ?? throw Errors.Field("/roleId", "invalido", "Perfil interno ativo não encontrado.");
            policy.RequireDelegable(role.Permissions, "/roleId");
            await policy.ValidateBranchGrantAsync(branches, "/branchIds", ct);
            return new IssueSpec(null, role.Id, branches, email, req.Delivery);
        }, ct);
    }

    /// <summary>EP-02-17: convite para a equipe do próprio cliente, com modelo CA/CO/CF/CL.</summary>
    public async Task<InvitationView> InviteTeamAsync(TeamInviteRequest req, CancellationToken ct)
    {
        var email = SessionService.NormalizeEmail(req.Email);
        var input = new { email, req.RoleId, req.Delivery };
        return await RunIssueAsync("acesso.equipe.convidar", input, async () =>
        {
            var role = await members.ClientTemplateAsync(req.RoleId!.Value, ct)
                       ?? throw Errors.Field("/roleId", "invalido", "Perfil do cliente não encontrado.");
            return new IssueSpec(rc.RequireClient(), role.Id, [], email, req.Delivery);
        }, ct);
    }

    /// <summary>EP-02-34: TA provisiona o primeiro administrador (CA) de cliente ativo e habilitado (RN-02-05).</summary>
    public async Task<InvitationView> ProvisionClientAdminAsync(Guid clientId, ClientAccessInviteRequest req, CancellationToken ct)
    {
        var email = SessionService.NormalizeEmail(req.Email);
        var input = new { clientId, email, req.Delivery };
        return await RunIssueAsync("acesso.cliente.provisionar", input, async () =>
        {
            var tenant = rc.RequireTenant();
            var client = await RequireClientAsync(clientId, ct);
            if (!client.Active || !client.PortalEnabled)
                throw Errors.Rule("Habilite o portal de um cliente ativo antes de convidar o administrador.");
            var ca = await db.Roles.AsNoTracking()
                .SingleOrDefaultAsync(r => r.TenantId == tenant && r.BuiltIn && r.BaseCode == "CA" && r.Active, ct)
                ?? throw Errors.Rule("Perfil-base de administrador do cliente indisponível.");
            var hasAdmin = await (from m in db.Memberships
                                  join r in db.Roles on new { m.TenantId, Id = m.RoleId } equals new { r.TenantId, r.Id }
                                  where m.TenantId == tenant && m.ClientId == clientId && m.Active && r.Active &&
                                        r.Permissions.Contains(AccessPolicy.ClientAdminCapability)
                                  select m.Id).AnyAsync(ct);
            if (hasAdmin)
                throw Errors.State("O cliente já possui administrador ativo; novos convites são geridos pela equipe do cliente.");
            return new IssueSpec(clientId, ca.Id, [], email, req.Delivery);
        }, ct);
    }

    private async Task<InvitationView> RunIssueAsync(string action, object input, Func<Task<IssueSpec>> prepare, CancellationToken ct)
    {
        string? manualCode = null;
        var (result, replayed) = await idempotency.RunAsync(action, input, async () =>
        {
            var spec = await prepare();
            var (challenge, code) = await IssueAsync(spec, ct);
            manualCode = code;
            return new Idempotency.Replay(challenge.Id.ToString(), 200);
        }, ct);
        var id = Guid.Parse(result.ResultRef!);
        var ch = await db.Challenges.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw Errors.NotFound();
        // Código só na criação manual inédita; replay nunca devolve segredo.
        return ToView(ch, replayed ? null : manualCode);
    }

    private async Task<(Challenge Challenge, string? ManualCode)> IssueAsync(IssueSpec spec, CancellationToken ct)
    {
        var tenant = rc.RequireTenant();
        var now = clock.GetUtcNow();

        var alreadyMember = await (from m in db.Memberships
                                   join a in db.Accounts on m.AccountId equals a.Id
                                   where m.TenantId == tenant && m.ClientId == spec.ClientId && m.Active && a.EmailNorm == spec.Email
                                   select m.Id).AnyAsync(ct);
        if (alreadyMember) throw Errors.State("Este e-mail já possui vínculo ativo neste contexto.");

        // Convites concorrentes para o mesmo vínculo: só o mais recente permanece ativo.
        var pending = await db.Challenges.Where(c => c.Kind == "invite" && c.TenantId == tenant && c.ClientId == spec.ClientId &&
                                                     c.EmailNorm == spec.Email && c.ConsumedAt == null && c.RevokedAt == null &&
                                                     c.ExpiresAt > now).ToListAsync(ct);
        foreach (var p in pending)
        {
            p.RevokedAt = now;
            p.RevokeReason = "substituído por convite mais recente";
            p.ProtectedPayload = null;
        }

        var code = OpaqueTokens.NewHumanCode();
        var ch = new Challenge
        {
            Id = Guid.CreateVersion7(), Kind = "invite", TokenHash = ChallengeProtection.HashCode(code), TenantId = tenant,
            ClientId = spec.ClientId, RoleId = spec.RoleId, BranchIds = spec.Branches ?? [], AllBranches = spec.Branches is null,
            EmailNorm = spec.Email, Delivery = spec.Delivery, IssuedByMembershipId = rc.MembershipId,
            IssuedByAccountId = rc.AccountId, CreatedAt = now, ExpiresAt = now + Validity,
        };
        if (spec.Delivery == "smtp") ch.ProtectedPayload = _protector.Protect(code);
        db.Challenges.Add(ch);

        if (spec.Delivery == "smtp")
        {
            var outbox = new OutboxMessage
            {
                Id = Guid.CreateVersion7(), TenantId = tenant, ClientId = spec.ClientId, EventType = OutboxEvent,
                AggregateType = "iam.challenge", AggregateId = ch.Id,
                // Somente referência: o entregador SMTP decifra o código do desafio no envio.
                PayloadJson = JsonSerializer.Serialize(new { challengeId = ch.Id, template = "convite", schema = 1 }),
                OccurredAt = now, AvailableAt = now, CorrelationId = rc.CorrelationId,
            };
            db.Outbox.Add(outbox);
            log.LogInformation("Convite {ChallengeId} enfileirado para entrega SMTP (outbox {OutboxId})", ch.Id, outbox.Id);
        }

        audit.Record("acesso.convite.emitir", "iam.challenge", ch.Id,
        [
            new FieldChange("roleId", null, spec.RoleId.ToString()),
            new FieldChange("branchIds", null, spec.Branches is null ? "global" : string.Join(',', spec.Branches)),
            new FieldChange("delivery", null, spec.Delivery),
            new FieldChange("superseded", null, pending.Count.ToString()),
        ], clientId: spec.ClientId);
        await db.SaveChangesAsync(ct);
        return (ch, spec.Delivery == "manual" ? code : null);
    }

    // ------------------------------------------------------------------ leitura

    public Task<Page<InvitationView>> ListInternalAsync(PageQuery page, string? status, CancellationToken ct)
    {
        var tenant = rc.RequireTenant();
        var q = db.Challenges.AsNoTracking().Where(c => c.Kind == "invite" && c.TenantId == tenant && c.ClientId == null);
        if (!policy.ActorIsGlobal)
        {
            // Restrito: apenas convites com filiais inteiramente no seu alcance.
            var scope = policy.ActorBranches.ToList();
            q = q.Where(c => !c.AllBranches && c.BranchIds.All(b => scope.Contains(b)));
        }
        return PageAsync(q, page, status, ct);
    }

    public Task<Page<InvitationView>> ListTeamAsync(PageQuery page, string? status, CancellationToken ct)
    {
        var tenant = rc.RequireTenant();
        var client = rc.RequireClient();
        return PageAsync(db.Challenges.AsNoTracking().Where(c => c.Kind == "invite" && c.TenantId == tenant && c.ClientId == client),
            page, status, ct);
    }

    public async Task<Page<InvitationView>> ListClientAccessAsync(Guid clientId, PageQuery page, CancellationToken ct)
    {
        await RequireClientAsync(clientId, ct);
        var tenant = rc.RequireTenant();
        return await PageAsync(db.Challenges.AsNoTracking().Where(c => c.Kind == "invite" && c.TenantId == tenant && c.ClientId == clientId),
            page, null, ct);
    }

    private async Task<Page<InvitationView>> PageAsync(IQueryable<Challenge> q, PageQuery page, string? status, CancellationToken ct)
    {
        var term = page.Validate(Sorts.Keys);
        var now = clock.GetUtcNow();
        if (term is not null)
        {
            var like = "%" + term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            q = q.Where(c => EF.Functions.ILike(c.EmailNorm!, like));
        }
        q = status switch
        {
            null => q,
            "pending" => q.Where(c => c.ConsumedAt == null && c.RevokedAt == null && c.ExpiresAt > now),
            "accepted" => q.Where(c => c.ConsumedAt != null),
            "revoked" => q.Where(c => c.ConsumedAt == null && c.RevokedAt != null),
            "expired" => q.Where(c => c.ConsumedAt == null && c.RevokedAt == null && c.ExpiresAt <= now),
            _ => throw Errors.Field("/query/status", "invalido", "Use pending, accepted, revoked ou expired."),
        };
        var rows = await q.ToPageAsync(page, Sorts, x => x.Id, x => x, ct: ct);
        return new Page<InvitationView>(rows.Items.Select(c => ToView(c, null)).ToList(), rows.PageNumber, rows.PageSize, rows.Total);
    }

    private InvitationView ToView(Challenge c, string? manualCode) =>
        new(c.Id, c.EmailNorm ?? "", c.RoleId ?? Guid.Empty, StatusOf(c), c.ExpiresAt, manualCode);

    private string StatusOf(Challenge c) =>
        c.ConsumedAt is not null ? "accepted"
        : c.RevokedAt is not null ? "revoked"
        : c.ExpiresAt <= clock.GetUtcNow() ? "expired"
        : "pending";

    // ------------------------------------------------------------------ revogação

    public Task RevokeInternalAsync(Guid id, string reason, CancellationToken ct) =>
        RevokeAsync("acesso.convite.revogar", id, null, reason, internalScope: true, ct);

    public Task RevokeTeamAsync(Guid id, string reason, CancellationToken ct) =>
        RevokeAsync("acesso.equipe.revogar-convite", id, rc.RequireClient(), reason, internalScope: false, ct);

    public async Task RevokeClientAccessAsync(Guid clientId, Guid id, string reason, CancellationToken ct)
    {
        await RequireClientAsync(clientId, ct);
        await RevokeAsync("acesso.cliente.revogar-convite", id, clientId, reason, internalScope: false, ct);
    }

    private async Task RevokeAsync(string action, Guid id, Guid? clientId, string reason, bool internalScope, CancellationToken ct)
    {
        reason = reason.Trim();
        if (reason.Length == 0) throw Errors.Field("/reason", "obrigatorio", "Informe o motivo.");
        await idempotency.RunAsync(action, new { id, clientId, reason }, async () =>
        {
            var tenant = rc.RequireTenant();
            var ch = await db.Challenges.SingleOrDefaultAsync(c => c.Kind == "invite" && c.TenantId == tenant && c.Id == id &&
                                                                   c.ClientId == clientId, ct) ?? throw Errors.NotFound();
            if (internalScope && !policy.CoversTarget(ch.AllBranches, ch.BranchIds)) throw Errors.NotFound();
            if (StatusOf(ch) != "pending") throw Errors.State("Somente convites pendentes podem ser revogados.");
            ch.RevokedAt = clock.GetUtcNow();
            ch.RevokeReason = reason;
            ch.ProtectedPayload = null;
            audit.Record(action, "iam.challenge", ch.Id, [new FieldChange("status", "pending", "revoked")], reason,
                clientId: ch.ClientId);
            await db.SaveChangesAsync(ct);
            return new Idempotency.Replay(ch.Id.ToString(), 204);
        }, ct);
    }

    private async Task<Organizacao.Data.Client> RequireClientAsync(Guid clientId, CancellationToken ct)
    {
        var tenant = rc.RequireTenant();
        return await db.Clients.AsNoTracking().SingleOrDefaultAsync(c => c.TenantId == tenant && c.Id == clientId, ct)
               ?? throw Errors.NotFound();
    }

    // ------------------------------------------------------------------ aceite (público)

    private sealed class AccountLookup
    {
        public Guid Id { get; set; }
        public string PasswordHash { get; set; } = "";
        public bool Active { get; set; }
        public bool MfaEnabled { get; set; }
    }

    /// <summary>
    /// EP-02-19: consome o convite uma única vez. Conta existente precisa estar autenticada (bearer) e ser a
    /// destinatária; conta nova recebe nome e senha. Erros de código são indistintos (inválido, usado, revogado, expirado).
    /// </summary>
    public async Task AcceptAsync(HttpContext http, AcceptInviteRequest req, CancellationToken ct)
    {
        var bearer = http.User.Identity?.IsAuthenticated == true;
        if (bearer) await resolver.ResolveAsync(http.User, ct);
        else cookies.RequireCsrf(http.Request, null);

        var ip = http.Connection.RemoteIpAddress?.ToString() ?? "?";
        throttle.EnsureAllowed(ip, null);
        var hash = ChallengeProtection.HashCode(req.Code);
        var found = await db.Database.SqlQuery<ChallengeLookup>(
                $"SELECT id, tenant_id, client_id, account_id, email_norm, expires_at, consumed_at, revoked_at FROM iam.fn_find_challenge('invite', {hash})")
            .SingleOrDefaultAsync(ct);
        var now = clock.GetUtcNow();
        if (found is null || found.ConsumedAt is not null || found.RevokedAt is not null || found.ExpiresAt <= now ||
            found.TenantId is null || found.EmailNorm is null)
        {
            throttle.Fail(ip, null);
            await security.WriteAsync("invite-accept", "invalid-code", null, rc.CorrelationId);
            throw InvalidCode();
        }

        var existing = await db.Database.SqlQuery<AccountLookup>(
                $"SELECT id, password_hash, active, mfa_enabled FROM iam.fn_account_by_email({found.EmailNorm})")
            .SingleOrDefaultAsync(ct);
        Guid accountId;
        if (existing is not null)
        {
            // RN-02-03: usuário existente autentica para aceitar; destinatário fixo.
            if (!bearer) throw Errors.Unauthorized("Entre com a sua conta para aceitar este convite.");
            if (rc.AccountId != existing.Id || !existing.Active)
                throw Errors.Rule("Este convite pertence a outro destinatário.");
            accountId = existing.Id;
        }
        else
        {
            var name = req.Name?.Trim();
            if (string.IsNullOrEmpty(name)) throw Errors.Field("/name", "obrigatorio", "Informe seu nome.");
            if (name.Any(char.IsControl)) throw Errors.Field("/name", "invalido", "Nome com caracteres não permitidos.");
            PasswordService.Validate(req.Password);
            accountId = Guid.CreateVersion7();
            await db.ApplyAsync(AcceptScope(accountId, found), ct);
            db.Accounts.Add(new UserAccount
            {
                Id = accountId, EmailNorm = found.EmailNorm, Name = name, PasswordHash = passwords.Hash(req.Password!),
                PasswordChangedAt = now,
            });
            await db.SaveChangesAsync(ct);
        }

        await db.ApplyAsync(AcceptScope(accountId, found), ct);
        rc.AccountId = accountId;
        var ch = await db.Challenges.SingleAsync(c => c.Id == found.Id, ct);
        if (ch.ClientId is { } clientId)
        {
            var client = await db.Clients.AsNoTracking().SingleOrDefaultAsync(c => c.TenantId == ch.TenantId && c.Id == clientId, ct);
            if (client is null || !client.Active || !client.PortalEnabled)
                throw Errors.Rule("O portal deste cliente não está habilitado.");
        }
        var role = await db.Roles.AsNoTracking().SingleOrDefaultAsync(r => r.TenantId == ch.TenantId && r.Id == ch.RoleId && r.Active, ct)
                   ?? throw Errors.Rule("O perfil do convite não está mais disponível.");

        var membership = await db.Memberships.SingleOrDefaultAsync(m => m.TenantId == ch.TenantId && m.AccountId == accountId &&
                                                                        m.ClientId == ch.ClientId, ct);
        if (membership is { Active: true }) throw Errors.State("Você já possui este vínculo.");
        if (membership is null)
        {
            membership = new Membership
            {
                Id = Guid.CreateVersion7(), TenantId = ch.TenantId!.Value, AccountId = accountId, RoleId = role.Id,
                ClientId = ch.ClientId, AllBranches = ch.AllBranches, CreatedBy = ch.IssuedByMembershipId,
            };
            db.Memberships.Add(membership);
        }
        else
        {
            // Reativação por novo convite: substitui perfil e filiais.
            membership.Active = true;
            membership.RoleId = role.Id;
            membership.AllBranches = ch.AllBranches;
            AccessPolicy.BumpRevision(membership);
            db.MembershipBranches.RemoveRange(await db.MembershipBranches
                .Where(b => b.TenantId == ch.TenantId && b.MembershipId == membership.Id).ToListAsync(ct));
            await db.SaveChangesAsync(ct);
        }
        if (role.Realm == "admin" && !ch.AllBranches)
        {
            foreach (var b in ch.BranchIds)
                db.MembershipBranches.Add(new MembershipBranch { TenantId = ch.TenantId!.Value, MembershipId = membership.Id, BranchId = b, CreatedAt = now });
        }

        // Ator da trilha: a conta aceitante no contexto do convite (não o contexto corrente do bearer).
        rc.TenantId = ch.TenantId;
        rc.ClientId = ch.ClientId;
        rc.MembershipId = membership.Id;
        ch.ConsumedAt = now;
        ch.AccountId = accountId;
        ch.ProtectedPayload = null;
        audit.Record("acesso.convite.aceitar", "iam.membership", membership.Id,
            [new FieldChange("challengeId", null, ch.Id.ToString()), new FieldChange("roleId", null, role.Id.ToString())],
            tenantId: ch.TenantId, clientId: ch.ClientId);
        await db.SaveChangesAsync(ct);
        throttle.Success(ip, null);
        await security.WriteAsync("invite-accept", "success", null, rc.CorrelationId);
    }

    /// <summary>Escopo restrito do aceite: conta aceitante e tenant/cliente do convite já validado por token.</summary>
    private static ScopeValues AcceptScope(Guid accountId, ChallengeLookup c) => new()
    {
        AccountId = accountId, TenantId = c.TenantId, ClientId = c.ClientId, Portal = "system", AllBranches = true,
    };

    private static ProblemException InvalidCode() =>
        new(422, "REGRA_VIOLADA", "Código inválido, expirado ou já utilizado.");
}

/// <summary>Linha mínima de iam.fn_find_challenge.</summary>
public sealed class ChallengeLookup
{
    public Guid Id { get; set; }
    public Guid? TenantId { get; set; }
    public Guid? ClientId { get; set; }
    public Guid? AccountId { get; set; }
    public string? EmailNorm { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}

/// <summary>Hash e cifra de códigos de desafio (convite, redefinição).</summary>
public static class ChallengeProtection
{
    public const string Purpose = "logiflow.challenge.v1";

    public static string HashCode(string code) => OpaqueTokens.Hash(OpaqueTokens.NormalizeHumanCode(code));
}
