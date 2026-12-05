using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Notificacoes.Outbox;

/// <summary>Vínculo ativo com papel e alcance correntes (relido do banco a cada consumo; grants podem ter mudado).</summary>
public sealed record MemberGrant(Guid MembershipId, Guid AccountId, Guid? ClientId, string Portal, bool AllBranches,
    IReadOnlyList<Guid> BranchIds, IReadOnlySet<string> Permissions)
{
    public bool Has(string? capability) => capability is not null && Permissions.Contains(capability);

    /// <summary>Alcance do recurso: cliente igual no portal cliente; filial no alcance no administrativo.</summary>
    public bool Reaches(Guid? branchId, Guid? clientId) => Portal == "client"
        ? clientId is not null && clientId == ClientId
        : branchId is null || AllBranches || BranchIds.Contains(branchId.Value);
}

public static class Members
{
    /// <summary>
    /// Vínculos ativos (conta, papel e vínculo ativos) do tenant corrente. Exige escopo de sistema/tenant aplicado.
    /// Capacidades filtradas pelo portal do papel, como no SessionResolver.
    /// </summary>
    public static async Task<List<MemberGrant>> ActiveAsync(AppDbContext db, Guid tenantId, Guid? onlyMember,
        CancellationToken ct)
    {
        var rows = await (
            from m in db.Memberships
            join r in db.Roles on new { m.TenantId, Id = m.RoleId } equals new { r.TenantId, r.Id }
            join a in db.Accounts on m.AccountId equals a.Id
            where m.TenantId == tenantId && m.Active && r.Active && a.Active
                  && (onlyMember == null || m.Id == onlyMember)
            select new { m.Id, m.AccountId, m.ClientId, m.AllBranches, r.Realm, r.Permissions })
            .AsNoTracking().ToListAsync(ct);
        if (rows.Count == 0) return [];

        var ids = rows.Select(r => r.Id).ToList();
        var branches = (await db.MembershipBranches.AsNoTracking()
                .Where(b => b.TenantId == tenantId && ids.Contains(b.MembershipId))
                .Select(b => new { b.MembershipId, b.BranchId }).ToListAsync(ct))
            .ToLookup(b => b.MembershipId, b => b.BranchId);

        return rows.Select(r =>
        {
            var portal = r.Realm == "client" ? "client" : "admin";
            var perms = r.Permissions.Where(p => portal == "client"
                ? CapabilityCatalog.IsClientCapability(p) : CapabilityCatalog.IsAdminCapability(p)).ToHashSet(StringComparer.Ordinal);
            return new MemberGrant(r.Id, r.AccountId, r.ClientId, portal, r.AllBranches, branches[r.Id].ToList(), perms);
        }).ToList();
    }
}
