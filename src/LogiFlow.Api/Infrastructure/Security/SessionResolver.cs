using System.Security.Claims;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Infrastructure.Security;

/// <summary>
/// Confirma no banco, a cada requisição, que sessão, conta, vínculo, tenant e revisão de autorização seguem válidos
/// (revogação no próximo acesso) e aplica o escopo RLS correspondente. Claims não substituem o vínculo ativo.
/// </summary>
public sealed class SessionResolver(AppDbContext db, RequestContext rc, TimeProvider clock)
{
    public async Task ResolveAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        if (!Guid.TryParse(user.FindFirstValue("sub"), out var accountId) ||
            !Guid.TryParse(user.FindFirstValue("sid"), out var sessionId))
            throw Errors.Unauthorized();
        var stage = user.FindFirstValue(TokenService.StageClaim) ?? "";
        Guid? claimMembership = Guid.TryParse(user.FindFirstValue(TokenService.MembershipClaim), out var m) ? m : null;
        long.TryParse(user.FindFirstValue(TokenService.RevisionClaim), out var claimRevision);

        await db.ApplyAsync(ScopeValues.ForAccount(accountId), ct);
        var now = clock.GetUtcNow();
        var session = await db.Sessions.SingleOrDefaultAsync(s => s.Id == sessionId && s.AccountId == accountId, ct);
        if (session is null || session.RevokedAt is not null || session.AbsoluteExpiresAt <= now ||
            session.Stage != stage || session.MembershipId != claimMembership)
            throw Errors.Unauthorized();

        var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == accountId, ct);
        if (account is null || !account.Active) throw Errors.Unauthorized();

        rc.AccountId = accountId;
        rc.SessionId = sessionId;
        rc.FamilyId = session.FamilyId;
        rc.Stage = stage;

        if (now - session.LastSeenAt > TimeSpan.FromMinutes(1))
        {
            session.LastSeenAt = now;
            await db.SaveChangesAsync(ct);
        }

        if (stage != "ready")
            return;

        var ctxRow = await LoadContextAsync(session.MembershipId!.Value, ct);
        if (ctxRow is null || ctxRow.AuthRevision != session.AuthRevision || ctxRow.AuthRevision != claimRevision)
        {
            // Redução de alcance ou vínculo inativo: sessão afetada deixa de valer.
            session.RevokedAt = now;
            session.RevokeReason = "auth-revision";
            await db.SaveChangesAsync(ct);
            throw Errors.Unauthorized();
        }

        rc.MembershipId = ctxRow.MembershipId;
        rc.TenantId = ctxRow.TenantId;
        rc.TenantName = ctxRow.TenantName;
        rc.ClientId = ctxRow.ClientId;
        rc.ClientName = ctxRow.ClientName;
        rc.Portal = ctxRow.Realm == "client" ? "client" : "admin";
        rc.AllBranches = ctxRow.AllBranches;
        rc.MembershipBranchIds = ctxRow.BranchIds;
        rc.RoleCode = ctxRow.RoleCode;

        if (session.BranchId is { } selected)
        {
            if (!(ctxRow.AllBranches || ctxRow.BranchIds.Contains(selected))) throw Errors.Unauthorized();
            rc.SelectedBranchId = selected;
            rc.BranchIds = [selected];
        }
        else
        {
            rc.BranchIds = ctxRow.BranchIds;
        }

        await db.ApplyAsync(Scope(rc), ct);

        var role = await db.Roles.AsNoTracking()
            .Where(r => r.TenantId == rc.TenantId && r.Id == ctxRow.RoleId)
            .Select(r => new { r.Id, r.Permissions, r.Active, r.Realm })
            .SingleOrDefaultAsync(ct);
        if (role is null || !role.Active) throw Errors.Unauthorized();
        rc.RoleId = role.Id;
        rc.Permissions = role.Permissions
            .Where(p => rc.Portal == "client" ? CapabilityCatalog.IsClientCapability(p) : CapabilityCatalog.IsAdminCapability(p))
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Escopo de banco para o contexto já validado.</summary>
    public static ScopeValues Scope(RequestContext rc) => new()
    {
        AccountId = rc.AccountId,
        MembershipId = rc.MembershipId,
        TenantId = rc.TenantId,
        ClientId = rc.ClientId,
        Portal = rc.Portal,
        AllBranches = rc.AllBranches && rc.SelectedBranchId is null,
        BranchIds = rc.BranchIds,
    };

    public sealed record ContextRow(Guid MembershipId, Guid TenantId, string TenantName, string Realm, Guid? ClientId,
        string? ClientName, bool AllBranches, IReadOnlyList<Guid> BranchIds, IReadOnlyList<(Guid Id, string Name)> Branches,
        Guid RoleId, string? RoleCode, long AuthRevision);

    /// <summary>Contextos ativos da conta corrente (rotina restrita à própria conta).</summary>
    public async Task<List<ContextRow>> MyContextsAsync(CancellationToken ct)
    {
        var rows = await db.Database.SqlQuery<ContextSql>(
            $"SELECT membership_id, tenant_id, tenant_name, realm, client_id, client_name, all_branches, branches::text AS branches, role_id, role_code, auth_revision FROM iam.fn_my_contexts()")
            .ToListAsync(ct);
        return rows.Select(r =>
        {
            var branches = System.Text.Json.JsonSerializer.Deserialize<List<BranchRef>>(r.Branches, JsonDefaults.Web) ?? [];
            return new ContextRow(r.MembershipId, r.TenantId, r.TenantName, r.Realm, r.ClientId, r.ClientName, r.AllBranches,
                branches.Select(b => b.Id).ToList(), branches.Select(b => (b.Id, b.Name)).ToList(), r.RoleId, r.RoleCode, r.AuthRevision);
        }).ToList();
    }

    public async Task<ContextRow?> LoadContextAsync(Guid membershipId, CancellationToken ct) =>
        (await MyContextsAsync(ct)).SingleOrDefault(c => c.MembershipId == membershipId);

    private sealed record BranchRef(Guid Id, string Name);

    public sealed class ContextSql
    {
        public Guid MembershipId { get; set; }
        public Guid TenantId { get; set; }
        public string TenantName { get; set; } = "";
        public string Realm { get; set; } = "";
        public Guid? ClientId { get; set; }
        public string? ClientName { get; set; }
        public bool AllBranches { get; set; }
        public string Branches { get; set; } = "[]";
        public Guid RoleId { get; set; }
        public string? RoleCode { get; set; }
        public long AuthRevision { get; set; }
    }
}
