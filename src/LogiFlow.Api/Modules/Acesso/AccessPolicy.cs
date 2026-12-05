using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Acesso.Data;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Acesso;

/// <summary>
/// Regras transversais de delegação (permissoes.md, RN-02-02): o ator só concede capacidades e filiais que possui,
/// grant global exige alcance global, e sempre resta um administrador ativo (empresa ou cliente com portal).
/// </summary>
public sealed class AccessPolicy(AppDbContext db, RequestContext rc)
{
    /// <summary>Capacidade que caracteriza administrador da empresa (TA) e do cliente (CA).</summary>
    public const string CompanyAdminCapability = "acesso.manage";
    public const string ClientAdminCapability = "acesso.manage-team";

    /// <summary>Ator com alcance global efetivo (grant global e sem filial selecionada).</summary>
    public bool ActorIsGlobal => rc.Portal == "admin" && rc.AllBranches && rc.SelectedBranchId is null;

    public IReadOnlyList<Guid> ActorBranches => rc.BranchIds;

    /// <summary>Delegação não pode superar a do ator (TL-02-05, permissoes.md).</summary>
    public void RequireDelegable(IEnumerable<string> permissions, string field = "/permissions")
    {
        var missing = permissions.Where(p => !rc.Has(p)).Distinct().OrderBy(p => p, StringComparer.Ordinal).ToList();
        if (missing.Count > 0)
            throw new ProblemException(422, "REGRA_VIOLADA", "A delegação excede as capacidades do seu perfil.",
                missing.Select(m => new FieldError(field, "delegacao_superior", m)).ToList());
    }

    /// <summary>
    /// Valida o alcance de filiais concedido: null exige ator global; lista explícita precisa estar no alcance do ator
    /// e referir filiais ativas do tenant (a leitura já é filtrada por RLS).
    /// </summary>
    public async Task ValidateBranchGrantAsync(List<Guid>? branches, string field, CancellationToken ct)
    {
        if (branches is null)
        {
            if (!ActorIsGlobal)
                throw new ProblemException(422, "REGRA_VIOLADA", "Somente quem tem alcance global pode concedê-lo.",
                    [new FieldError(field, "delegacao_superior", "Alcance global indisponível para o seu vínculo.")]);
            return;
        }
        var tenant = rc.RequireTenant();
        var found = await db.Branches.AsNoTracking()
            .Where(b => b.TenantId == tenant && b.Active && branches.Contains(b.Id))
            .Select(b => b.Id).ToListAsync(ct);
        for (var i = 0; i < branches.Count; i++)
        {
            if (!found.Contains(branches[i]) || !(ActorIsGlobal || rc.BranchIds.Contains(branches[i])))
                throw Errors.Field($"{field}/{i}", "fora_do_alcance", "Filial indisponível para o seu vínculo.");
        }
    }

    /// <summary>Alvo inteiramente dentro do alcance do ator (gestão); global só por ator global.</summary>
    public bool CoversTarget(bool targetAllBranches, IReadOnlyCollection<Guid> targetBranches) =>
        ActorIsGlobal || (!targetAllBranches && targetBranches.All(b => rc.BranchIds.Contains(b)));

    /// <summary>RN-02-02: deve sobrar ao menos um administrador ativo da empresa (vínculo interno, perfil ativo com acesso.manage).</summary>
    public async Task EnsureCompanyAdminRemainsAsync(CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        var tenant = rc.RequireTenant();
        var any = await (from m in db.Memberships
                         join r in db.Roles on new { m.TenantId, Id = m.RoleId } equals new { r.TenantId, r.Id }
                         where m.TenantId == tenant && m.ClientId == null && m.Active && r.Active &&
                               r.Realm == "admin" && r.Permissions.Contains(CompanyAdminCapability)
                         select m.Id).AnyAsync(ct);
        if (!any) throw Errors.Rule("A empresa precisa manter ao menos um administrador ativo.");
    }

    /// <summary>TL-02-06: cliente com portal habilitado mantém ao menos um administrador ativo.</summary>
    public async Task EnsureClientAdminRemainsAsync(Guid clientId, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        var tenant = rc.RequireTenant();
        var portal = await db.Clients.AsNoTracking().Where(c => c.TenantId == tenant && c.Id == clientId)
            .Select(c => c.PortalEnabled && c.Active).SingleOrDefaultAsync(ct);
        if (!portal) return;
        var any = await (from m in db.Memberships
                         join r in db.Roles on new { m.TenantId, Id = m.RoleId } equals new { r.TenantId, r.Id }
                         where m.TenantId == tenant && m.ClientId == clientId && m.Active && r.Active &&
                               r.Permissions.Contains(ClientAdminCapability)
                         select m.Id).AnyAsync(ct);
        if (!any) throw Errors.Rule("O cliente precisa manter ao menos um administrador ativo.");
    }

    /// <summary>Redução de alcance de perfil: novo conjunto não cobre o anterior.</summary>
    public static bool Reduces(IEnumerable<string> before, IEnumerable<string> after) =>
        before.Except(after, StringComparer.Ordinal).Any();

    /// <summary>Incrementa a revisão de autorização (sessões afetadas caem no próximo acesso).</summary>
    public static void BumpRevision(Membership m) => m.AuthRevision++;
}
