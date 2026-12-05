using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Acesso.Data;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Acesso;

/// <summary>
/// Perfis (EP-02-12, 13, 14, 32). Perfis-base são modelos versionados e imutáveis pela API; personalizados são do
/// realm administrativo e só combinam capacidades administrativas que o ator possui. Criação por PUT com UUID proposto
/// e If-None-Match: *; edição com If-Match. Redução de capacidades incrementa a revisão dos vínculos afetados.
/// </summary>
public sealed class RolesService(AppDbContext db, RequestContext rc, AccessPolicy policy, AuditWriter audit)
{
    private static readonly Dictionary<string, System.Linq.Expressions.Expression<Func<Role, object>>> Sorts = new()
    {
        ["createdAt"] = x => x.CreatedAt,
        ["name"] = x => x.NameNorm,
    };

    public static RoleView ToView(Role r) => new(r.Id, r.Version, r.CreatedAt, r.UpdatedAt, r.Name, r.Realm,
        r.Permissions.OrderBy(p => p, StringComparer.Ordinal).ToList(), r.Active, r.BuiltIn);

    /// <summary>Perfis internos: base e personalizados do realm administrativo.</summary>
    private IQueryable<Role> AdminRoles()
    {
        var tenant = rc.RequireTenant();
        return db.Roles.AsNoTracking().Where(r => r.TenantId == tenant && r.Realm == "admin" && r.ClientId == null);
    }

    public async Task<Page<RoleView>> ListAsync(PageQuery page, CancellationToken ct)
    {
        var term = page.Validate(Sorts.Keys);
        var q = AdminRoles();
        if (term is not null)
        {
            var like = "%" + term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            q = q.Where(r => EF.Functions.ILike(r.Name, like));
        }
        var rows = await q.ToPageAsync(page, Sorts, x => x.Id, x => x, ct: ct);
        return new Page<RoleView>(rows.Items.Select(ToView).ToList(), rows.PageNumber, rows.PageSize, rows.Total);
    }

    public async Task<Role> GetAsync(Guid id, CancellationToken ct) =>
        await AdminRoles().SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw Errors.NotFound();

    /// <summary>EP-02-32: modelos permitidos ao administrador do cliente.</summary>
    public async Task<IReadOnlyList<RoleView>> ClientTemplatesAsync(CancellationToken ct)
    {
        var tenant = rc.RequireTenant();
        var list = await db.Roles.AsNoTracking()
            .Where(r => r.TenantId == tenant && r.Realm == "client" && r.BuiltIn && r.ClientId == null && r.Active)
            .ToListAsync(ct);
        var order = CapabilityCatalog.ClientRoles.ToList();
        return list.OrderBy(r => order.IndexOf(r.BaseCode ?? "")).Select(ToView).ToList();
    }

    /// <summary>EP-02-14: cria (If-None-Match: *) ou atualiza (If-Match) um perfil personalizado.</summary>
    public async Task<(RoleView View, bool Created)> PutAsync(Guid id, RoleInput input, HttpRequest req, CancellationToken ct)
    {
        var tenant = rc.RequireTenant();
        var name = input.Name.Trim();
        if (name.Length is 0 or > 200) throw Errors.Field("/name", "invalido", "Informe um nome de 1 a 200 caracteres.");
        if (name.Any(c => char.IsControl(c))) throw Errors.Field("/name", "invalido", "Nome com caracteres não permitidos.");
        var nameNorm = name.ToLowerInvariant();
        var permissions = ValidatePermissions(input.Permissions);
        policy.RequireDelegable(permissions);
        var active = input.Active!.Value;

        var createOnly = ETags.IsCreateOnly(req);
        var hasMatch = !string.IsNullOrWhiteSpace(req.Headers.IfMatch.ToString());
        if (!createOnly && !hasMatch) throw Errors.PreconditionRequired("Use If-None-Match: * para criar ou If-Match para alterar.");

        if (createOnly)
        {
            if (id == Guid.Empty) throw Errors.Field("/id", "invalido", "Identificador inválido.");
            // Existência em qualquer escopo responde igual (412), sem revelar recursos de outro tenant.
            if (await db.Roles.AsNoTracking().AnyAsync(r => r.TenantId == tenant && r.Id == id, ct)) throw AlreadyExists();
            await EnsureUniqueNameAsync(nameNorm, null, ct);
            var role = new Role
            {
                Id = id, TenantId = tenant, Name = name, NameNorm = nameNorm, Realm = "admin", Permissions = permissions,
                Active = active, BuiltIn = false, TemplateVersion = 0,
            };
            db.Roles.Add(role);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: "23505", ConstraintName: "pk_role" })
            {
                throw AlreadyExists();
            }
            audit.Record("acesso.perfil.criar", "iam.role", role.Id,
                [new FieldChange("name", null, name), new FieldChange("permissions", null, string.Join(',', permissions)),
                 new FieldChange("active", null, active ? "true" : "false")]);
            await db.SaveChangesAsync(ct);
            return (ToView(role), true);
        }

        var current = await db.Roles.SingleOrDefaultAsync(r => r.TenantId == tenant && r.Id == id && r.Realm == "admin" && r.ClientId == null, ct)
                      ?? throw Errors.NotFound();
        ETags.RequireMatch(req, current.Version);
        if (current.BuiltIn) throw Errors.Rule("Perfis-base não podem ser alterados; crie um perfil personalizado.");
        // O ator também não edita perfil que concede mais do que ele possui.
        policy.RequireDelegable(current.Permissions);
        await EnsureUniqueNameAsync(nameNorm, id, ct);

        var changes = new List<FieldChange>();
        if (current.Name != name) changes.Add(new FieldChange("name", current.Name, name));
        var before = current.Permissions.OrderBy(p => p, StringComparer.Ordinal).ToList();
        if (!before.SequenceEqual(permissions)) changes.Add(new FieldChange("permissions", string.Join(',', before), string.Join(',', permissions)));
        if (current.Active != active) changes.Add(new FieldChange("active", current.Active ? "true" : "false", active ? "true" : "false"));
        if (changes.Count == 0) return (ToView(current), false);

        var reduces = AccessPolicy.Reduces(before, permissions) || (current.Active && !active);
        current.Name = name;
        current.NameNorm = nameNorm;
        current.Permissions = permissions;
        current.Active = active;
        if (reduces)
        {
            // RN-02-02: sessões dos vínculos com este perfil caem no próximo acesso.
            var affected = await db.Memberships.Where(m => m.TenantId == tenant && m.RoleId == id).ToListAsync(ct);
            foreach (var m in affected) AccessPolicy.BumpRevision(m);
        }
        await policy.EnsureCompanyAdminRemainsAsync(ct);
        audit.Record(reduces ? "acesso.perfil.reduzir" : "acesso.perfil.alterar", "iam.role", id, changes);
        await db.SaveChangesAsync(ct);
        return (ToView(current), false);
    }

    /// <summary>Matriz admin x cliente: perfis personalizados só combinam capacidades administrativas do catálogo.</summary>
    private static List<string> ValidatePermissions(string[] input)
    {
        var errors = new List<FieldError>();
        var list = new List<string>();
        for (var i = 0; i < input.Length; i++)
        {
            var p = input[i]?.Trim() ?? "";
            if (!CapabilityCatalog.IsAdminCapability(p))
                errors.Add(new FieldError($"/permissions/{i}", "fora_da_matriz",
                    CapabilityCatalog.IsClientCapability(p) ? "Capacidade do portal do cliente não pode compor perfil interno." : "Capacidade desconhecida."));
            else if (list.Contains(p)) errors.Add(new FieldError($"/permissions/{i}", "duplicado", "Capacidade repetida."));
            else list.Add(p);
        }
        if (errors.Count > 0) throw Errors.Invalid("Revise as capacidades do perfil.", errors.ToArray());
        return list.OrderBy(p => p, StringComparer.Ordinal).ToList();
    }

    private async Task EnsureUniqueNameAsync(string nameNorm, Guid? except, CancellationToken ct)
    {
        var tenant = rc.RequireTenant();
        if (await db.Roles.AsNoTracking().AnyAsync(r => r.TenantId == tenant && r.Realm == "admin" && r.ClientId == null &&
                                                        r.NameNorm == nameNorm && r.Id != except, ct))
            throw Errors.Duplicate("Já existe um perfil com este nome.");
    }

    /// <summary>Mesma resposta para colisão visível ou em outro tenant (invisível por RLS).</summary>
    private static ProblemException AlreadyExists() =>
        new(412, "VERSAO_DESATUALIZADA", "O perfil já existe. Recarregue antes de alterar.");
}
