using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Acesso.Data;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Acesso;

/// <summary>
/// Membros internos (EP-02-08, 09, 11) e equipe do cliente (EP-02-15, 16, 18). Redução de alcance incrementa a revisão
/// de autorização (RN-02-02); sempre resta um administrador ativo; alterações auditadas na mesma transação.
/// </summary>
public sealed class MembersService(AppDbContext db, RequestContext rc, AccessPolicy policy, AuditWriter audit, TimeProvider clock)
{
    public sealed class MemberRow
    {
        public Guid Id { get; set; }
        public long Version { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
        public Guid AccountId { get; set; }
        public string Name { get; set; } = "";
        public string Email { get; set; } = "";
        public Guid RoleId { get; set; }
        public string RoleName { get; set; } = "";
        public bool Active { get; set; }
        public bool AllBranches { get; set; }
        public Guid? ClientId { get; set; }
    }

    private static readonly Dictionary<string, System.Linq.Expressions.Expression<Func<MemberRow, object>>> Sorts = new()
    {
        ["createdAt"] = x => x.CreatedAt,
        ["name"] = x => x.Name,
        ["email"] = x => x.Email,
    };

    private IQueryable<MemberRow> Rows(Guid? clientId)
    {
        var tenant = rc.RequireTenant();
        return from m in db.Memberships.AsNoTracking()
               join a in db.Accounts.AsNoTracking() on m.AccountId equals a.Id
               join r in db.Roles.AsNoTracking() on new { m.TenantId, Id = m.RoleId } equals new { r.TenantId, r.Id }
               where m.TenantId == tenant && m.ClientId == clientId
               select new MemberRow
               {
                   Id = m.Id, Version = m.Version, CreatedAt = m.CreatedAt, UpdatedAt = m.UpdatedAt, AccountId = a.Id,
                   Name = a.Name, Email = a.EmailNorm, RoleId = r.Id, RoleName = r.Name, Active = m.Active,
                   AllBranches = m.AllBranches, ClientId = m.ClientId,
               };
    }

    /// <summary>Internos visíveis: ator global vê todos; restrito vê vínculos com alguma filial no seu alcance.</summary>
    private IQueryable<MemberRow> InternalRows()
    {
        var q = Rows(null);
        if (policy.ActorIsGlobal) return q;
        var scope = policy.ActorBranches.ToList();
        return q.Where(x => !x.AllBranches &&
                            db.MembershipBranches.Any(mb => mb.MembershipId == x.Id && scope.Contains(mb.BranchId)));
    }

    private static IQueryable<MemberRow> Filter(IQueryable<MemberRow> q, string? term, string? status)
    {
        if (term is not null)
        {
            var like = "%" + term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            q = q.Where(x => EF.Functions.ILike(x.Name, like) || EF.Functions.ILike(x.Email, like));
        }
        return status switch
        {
            null => q,
            "active" => q.Where(x => x.Active),
            "inactive" => q.Where(x => !x.Active),
            _ => throw Errors.Field("/query/status", "invalido", "Use active ou inactive."),
        };
    }

    // ------------------------------------------------------------------ administrativo

    public async Task<Page<MembershipView>> ListInternalAsync(PageQuery page, string? status, Guid? roleId, Guid? branchId,
        CancellationToken ct)
    {
        var term = page.Validate(Sorts.Keys);
        var q = Filter(InternalRows(), term, status);
        if (roleId is { } rid) q = q.Where(x => x.RoleId == rid);
        if (branchId is { } bid)
            q = q.Where(x => x.AllBranches || db.MembershipBranches.Any(mb => mb.MembershipId == x.Id && mb.BranchId == bid));
        var rows = await q.ToPageAsync(page, Sorts, x => x.Id, x => x, ct: ct);
        var branches = await BranchesOfAsync(rows.Items.Select(r => r.Id).ToList(), ct);
        return new Page<MembershipView>(rows.Items.Select(r => ToView(r, branches, internalView: true)).ToList(),
            rows.PageNumber, rows.PageSize, rows.Total);
    }

    public async Task<MembershipView> GetInternalAsync(Guid id, CancellationToken ct)
    {
        var row = await InternalRows().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Errors.NotFound();
        var branches = await BranchesOfAsync([row.Id], ct);
        return ToView(row, branches, internalView: true);
    }

    /// <summary>EP-02-11: alterar perfil, filiais (null = global) e situação.</summary>
    public async Task<MembershipView> PatchInternalAsync(Guid id, MembershipPatch patch, HttpRequest req, CancellationToken ct)
    {
        var tenant = rc.RequireTenant();
        var visible = await InternalRows().AnyAsync(x => x.Id == id, ct);
        if (!visible) throw Errors.NotFound();
        var m = await db.Memberships.SingleAsync(x => x.TenantId == tenant && x.Id == id && x.ClientId == null, ct);
        ETags.RequireMatch(req, m.Version);

        var currentBranches = await db.MembershipBranches.Where(x => x.TenantId == tenant && x.MembershipId == id).ToListAsync(ct);
        var currentRole = await db.Roles.AsNoTracking().SingleAsync(r => r.TenantId == tenant && r.Id == m.RoleId, ct);
        // Não administra quem tem alcance ou capacidades superiores às do ator.
        if (!policy.CoversTarget(m.AllBranches, currentBranches.Select(b => b.BranchId).ToList()))
            throw Errors.Rule("O vínculo tem alcance de filiais superior ao seu.");
        policy.RequireDelegable(currentRole.Permissions, "/roleId");

        var changes = new List<FieldChange>();
        var reduces = false;

        if (PatchFields.Present(patch.RoleId))
        {
            var roleId = PatchFields.RequiredGuid(patch.RoleId, "/roleId");
            if (roleId != m.RoleId)
            {
                var role = await db.Roles.AsNoTracking()
                    .SingleOrDefaultAsync(r => r.TenantId == tenant && r.Id == roleId && r.Realm == "admin" && r.Active, ct)
                    ?? throw Errors.Field("/roleId", "invalido", "Perfil interno ativo não encontrado.");
                policy.RequireDelegable(role.Permissions, "/roleId");
                reduces |= AccessPolicy.Reduces(currentRole.Permissions, role.Permissions);
                changes.Add(new FieldChange("roleId", m.RoleId.ToString(), role.Id.ToString()));
                m.RoleId = role.Id;
            }
        }

        if (PatchFields.Present(patch.BranchIds))
        {
            var branches = PatchFields.Branches(patch.BranchIds, "/branchIds");
            await policy.ValidateBranchGrantAsync(branches, "/branchIds", ct);
            var before = m.AllBranches ? null : currentBranches.Select(b => b.BranchId).OrderBy(x => x).ToList();
            var after = branches?.OrderBy(x => x).ToList();
            var same = before is null ? after is null : after is not null && before.SequenceEqual(after);
            if (!same)
            {
                // Redução: perder grant global ou remover alguma filial.
                reduces |= (m.AllBranches && branches is not null) ||
                           (!m.AllBranches && branches is not null && before!.Except(branches).Any());
                var keep = branches ?? [];
                db.MembershipBranches.RemoveRange(currentBranches.Where(b => !keep.Contains(b.BranchId)));
                m.AllBranches = branches is null;
                foreach (var b in keep.Where(b => currentBranches.All(c => c.BranchId != b)))
                    db.MembershipBranches.Add(new MembershipBranch { TenantId = tenant, MembershipId = m.Id, BranchId = b, CreatedAt = clock.GetUtcNow() });
                changes.Add(new FieldChange("branchIds", before is null ? "global" : string.Join(',', before),
                    after is null ? "global" : string.Join(',', after)));
            }
        }

        if (PatchFields.Present(patch.Active))
        {
            var active = PatchFields.RequiredBool(patch.Active, "/active");
            if (active != m.Active)
            {
                reduces |= !active;
                changes.Add(new FieldChange("active", m.Active ? "true" : "false", active ? "true" : "false"));
                m.Active = active;
            }
        }

        if (changes.Count > 0)
        {
            if (reduces) AccessPolicy.BumpRevision(m);
            await policy.EnsureCompanyAdminRemainsAsync(ct);
            audit.Record(reduces ? "acesso.membro.reduzir" : "acesso.membro.alterar", "iam.membership", m.Id, changes);
            await db.SaveChangesAsync(ct);
        }
        return await GetInternalAsync(id, ct);
    }

    // ------------------------------------------------------------------ cliente

    public async Task<Page<MembershipView>> ListTeamAsync(PageQuery page, string? status, CancellationToken ct)
    {
        var term = page.Validate(Sorts.Keys);
        var q = Filter(Rows(rc.RequireClient()), term, status);
        var rows = await q.ToPageAsync(page, Sorts, x => x.Id, x => x, ct: ct);
        return new Page<MembershipView>(rows.Items.Select(r => ToView(r, null, internalView: false)).ToList(),
            rows.PageNumber, rows.PageSize, rows.Total);
    }

    public async Task<MembershipView> GetTeamAsync(Guid id, CancellationToken ct)
    {
        var row = await Rows(rc.RequireClient()).SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Errors.NotFound();
        return ToView(row, null, internalView: false);
    }

    /// <summary>EP-02-18: trocar perfil (modelos CA/CO/CF/CL) e inativar/reativar no próprio cliente.</summary>
    public async Task<MembershipView> PatchTeamAsync(Guid id, TeamMembershipPatch patch, HttpRequest req, CancellationToken ct)
    {
        var tenant = rc.RequireTenant();
        var client = rc.RequireClient();
        var m = await db.Memberships.SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id && x.ClientId == client, ct)
                ?? throw Errors.NotFound();
        ETags.RequireMatch(req, m.Version);
        var currentRole = await db.Roles.AsNoTracking().SingleAsync(r => r.TenantId == tenant && r.Id == m.RoleId, ct);

        var changes = new List<FieldChange>();
        var reduces = false;
        if (PatchFields.Present(patch.RoleId))
        {
            var roleId = PatchFields.RequiredGuid(patch.RoleId, "/roleId");
            if (roleId != m.RoleId)
            {
                var role = await ClientTemplateAsync(roleId, ct)
                           ?? throw Errors.Field("/roleId", "invalido", "Perfil do cliente não encontrado.");
                reduces |= AccessPolicy.Reduces(currentRole.Permissions, role.Permissions);
                changes.Add(new FieldChange("roleId", m.RoleId.ToString(), role.Id.ToString()));
                m.RoleId = role.Id;
            }
        }
        if (PatchFields.Present(patch.Active))
        {
            var active = PatchFields.RequiredBool(patch.Active, "/active");
            if (active != m.Active)
            {
                reduces |= !active;
                changes.Add(new FieldChange("active", m.Active ? "true" : "false", active ? "true" : "false"));
                m.Active = active;
            }
        }
        if (changes.Count > 0)
        {
            if (reduces) AccessPolicy.BumpRevision(m);
            await policy.EnsureClientAdminRemainsAsync(client, ct);
            audit.Record(reduces ? "acesso.equipe.reduzir" : "acesso.equipe.alterar", "iam.membership", m.Id, changes);
            await db.SaveChangesAsync(ct);
        }
        return await GetTeamAsync(id, ct);
    }

    /// <summary>Modelos de perfil do cliente: perfis-base CA/CO/CF/CL ativos do tenant.</summary>
    public Task<Role?> ClientTemplateAsync(Guid roleId, CancellationToken ct)
    {
        var tenant = rc.RequireTenant();
        return db.Roles.AsNoTracking().SingleOrDefaultAsync(r => r.TenantId == tenant && r.Id == roleId &&
                                                                 r.Realm == "client" && r.BuiltIn && r.ClientId == null && r.Active, ct);
    }

    // ------------------------------------------------------------------ apoio

    private async Task<Dictionary<Guid, List<Guid>>> BranchesOfAsync(List<Guid> ids, CancellationToken ct)
    {
        var tenant = rc.RequireTenant();
        var rows = await db.MembershipBranches.AsNoTracking()
            .Where(x => x.TenantId == tenant && ids.Contains(x.MembershipId))
            .Select(x => new { x.MembershipId, x.BranchId }).ToListAsync(ct);
        return rows.GroupBy(r => r.MembershipId).ToDictionary(g => g.Key, g => g.Select(x => x.BranchId).OrderBy(x => x).ToList());
    }

    private static MembershipView ToView(MemberRow r, Dictionary<Guid, List<Guid>>? branches, bool internalView) => new(
        r.Id, r.Version, r.CreatedAt, r.UpdatedAt, r.AccountId, r.Name, r.Email, r.RoleId, r.RoleName,
        internalView && !r.AllBranches ? branches?.GetValueOrDefault(r.Id) ?? [] : null, r.Active);
}
