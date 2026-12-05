using System.Linq.Expressions;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Organizacao.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LogiFlow.Api.Modules.Organizacao;

/// <summary>
/// Verificação de dependências operacionais para inativação (RN-03-03). Módulos de operação (custódia, rotas,
/// transferências, coletas) registram implementações; cada uma devolve somente dependências visíveis ao ator.
/// </summary>
public interface IOrganizacaoDependencyProbe
{
    Task<IReadOnlyList<DependencyRef>> ForBranchAsync(Guid branchId, CancellationToken ct);
    Task<IReadOnlyList<DependencyRef>> ForDepotAsync(Guid depotId, CancellationToken ct);
}

/// <summary>Resultado de PUT: representação e se houve criação.</summary>
public sealed record PutResult<T>(T View, bool Created);

/// <summary>Comandos e consultas de M03 (empresa, filiais e depósitos) sob o escopo já aplicado pelo ScopeGate.</summary>
public sealed class OrganizacaoService(
    AppDbContext db, RequestContext rc, AuditWriter audit, Idempotency idempotency,
    IEnumerable<IOrganizacaoDependencyProbe> probes, IHttpContextAccessor http)
{
    // ------------------------------------------------------------------ empresa

    public async Task<TenantView> TenantAsync(CancellationToken ct)
    {
        var tenant = rc.RequireTenant();
        return await db.Tenants.AsNoTracking().Where(t => t.Id == tenant)
                   .Select(t => new TenantView(t.Id, t.Slug, t.LegalName, t.DisplayName, t.Active, t.Locale))
                   .SingleOrDefaultAsync(ct)
               ?? throw Errors.NotFound();
    }

    // ------------------------------------------------------------------ filiais

    private bool Global => rc.AllBranches && rc.SelectedBranchId is null;

    /// <summary>Filtro explícito de alcance (além da RLS).</summary>
    private IQueryable<Branch> Branches()
    {
        var tenant = rc.RequireTenant();
        var q = db.Branches.Where(b => b.TenantId == tenant);
        if (!Global)
        {
            var ids = rc.BranchIds.ToList();
            q = q.Where(b => ids.Contains(b.Id));
        }
        return q;
    }

    private IQueryable<Depot> Depots()
    {
        var tenant = rc.RequireTenant();
        var q = db.Depots.Where(d => d.TenantId == tenant);
        if (!Global)
        {
            var ids = rc.BranchIds.ToList();
            q = q.Where(d => ids.Contains(d.BranchId));
        }
        return q;
    }

    private static readonly Dictionary<string, Expression<Func<Branch, object>>> BranchSort = new()
    {
        ["createdAt"] = b => b.CreatedAt,
        ["code"] = b => b.Code,
        ["name"] = b => b.Name,
        ["timezone"] = b => b.Timezone,
        ["active"] = b => b.Active,
    };

    private static readonly Dictionary<string, Expression<Func<Depot, object>>> DepotSort = new()
    {
        ["createdAt"] = d => d.CreatedAt,
        ["code"] = d => d.Code,
        ["name"] = d => d.Name,
        ["branchId"] = d => d.BranchId,
        ["active"] = d => d.Active,
    };

    private static string Like(string q) =>
        "%" + q.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    public async Task<Page<BranchView>> ListBranchesAsync(PageQuery page, string? uf, bool? active, CancellationToken ct)
    {
        var q = page.Validate(BranchSort.Keys);
        var query = Branches().AsNoTracking();
        if (uf is not null)
        {
            var u = OrgValidation.Uf("/query/uf", uf);
            query = query.Where(b => b.Address.Uf == u);
        }
        if (active is not null) query = query.Where(b => b.Active == active);
        if (q is not null)
        {
            var pattern = Like(q);
            query = query.Where(b =>
                EF.Functions.ILike(EF.Functions.Unaccent(b.Code), EF.Functions.Unaccent(pattern)) ||
                EF.Functions.ILike(EF.Functions.Unaccent(b.Name), EF.Functions.Unaccent(pattern)) ||
                EF.Functions.ILike(EF.Functions.Unaccent(b.Address.Municipality), EF.Functions.Unaccent(pattern)));
        }
        var result = await query.ToPageAsync(page, BranchSort, b => b.Id, b => b, ct: ct);
        return new Page<BranchView>(result.Items.Select(ToView).ToList(), result.PageNumber, result.PageSize, result.Total);
    }

    public async Task<Branch> FindBranchAsync(Guid id, CancellationToken ct, bool track = false)
    {
        var q = track ? Branches() : Branches().AsNoTracking();
        return await q.SingleOrDefaultAsync(b => b.Id == id, ct) ?? throw Errors.NotFound();
    }

    public static BranchView ToView(Branch b) => new(
        b.Id, b.Version, b.CreatedAt, b.UpdatedAt, b.Code, b.Name, b.Timezone, OrgValidation.ToView(b.Address),
        b.CalendarId, b.Active);

    public static DepotView ToView(Depot d) => new(
        d.Id, d.Version, d.CreatedAt, d.UpdatedAt, d.BranchId, d.Code, d.Name, OrgValidation.ToView(d.Address),
        d.SortingLabel, d.Active);

    /// <summary>EP-03-04: criação (If-None-Match: *) ou atualização (If-Match), inclusive ativar/inativar.</summary>
    public Task<PutResult<BranchView>> PutBranchAsync(Guid id, BranchInput input, CancellationToken ct) =>
        WithOptionalKeyAsync("organizacao.branch.put", id, input,
            () => PutBranchCoreAsync(id, input, ct),
            async () => ToView(await FindBranchAsync(id, ct)), ct);

    private async Task<PutResult<BranchView>> PutBranchCoreAsync(Guid id, BranchInput input, CancellationToken ct)
    {
        var req = http.HttpContext!.Request;
        var createOnly = ETags.IsCreateOnly(req);
        var code = OrgValidation.Code("/code", input.Code);
        var name = OrgValidation.Text("/name", input.Name);
        var timezone = OrgValidation.Timezone("/timezone", input.Timezone);
        var address = OrgValidation.Address("/address", input.Address);
        var calendarId = input.CalendarId!.Value;
        var active = input.Active!.Value;
        var reason = OrgValidation.OptionalText("/reason", input.Reason, 1000);
        var tenant = rc.RequireTenant();

        if (!await db.Calendars.AnyAsync(c => c.TenantId == tenant && c.Id == calendarId, ct))
            throw Errors.Field("/calendarId", "inexistente", "Calendário inexistente.");

        if (createOnly)
        {
            if (!string.IsNullOrEmpty(req.Headers.IfMatch)) throw Errors.Invalid("Use If-Match ou If-None-Match, não ambos.");
            // Criar filial amplia o alcance: exige grant global de filiais sem seleção restritiva.
            if (!Global) throw Errors.Forbidden("Criar filial exige alcance sobre todas as filiais.");
            var existing = await db.Branches.AsNoTracking().Where(b => b.Id == id).Select(b => (long?)b.Version).FirstOrDefaultAsync(ct);
            if (existing is not null) throw Errors.StaleVersion(existing.Value);
            await EnsureUniqueBranchCodeAsync(code, null, ct);
            var b = new Branch
            {
                Id = id, TenantId = tenant, Code = code, Name = name, Timezone = timezone, Address = address,
                CalendarId = calendarId, Active = active,
            };
            db.Branches.Add(b);
            await SaveAsync(ct);
            audit.Record("organizacao.branch.create", "branch", b.Id, Snapshot(b).Select(kv => new FieldChange(kv.Key, null, kv.Value)),
                reason, branchId: b.Id);
            await db.SaveChangesAsync(ct);
            return new PutResult<BranchView>(ToView(b), true);
        }

        var branch = await FindBranchAsync(id, ct, track: true);
        ETags.RequireMatch(req, branch.Version);
        var before = Snapshot(branch);
        if (!string.Equals(branch.Code, code, StringComparison.Ordinal)) await EnsureUniqueBranchCodeAsync(code, id, ct);

        if (branch.Active && !active)
        {
            var deps = await BranchDependenciesAsync(branch.Id, ct);
            if (deps.Count > 0)
                throw Errors.ActiveDependency("A filial possui vínculos ativos. Resolva-os antes de inativar.", deps);
        }

        branch.Code = code;
        branch.Name = name;
        branch.Timezone = timezone;
        if (OrgValidation.Flatten(branch.Address) != OrgValidation.Flatten(address) || branch.Address.Lat != address.Lat ||
            branch.Address.Lng != address.Lng || branch.Address.IbgeCode != address.IbgeCode)
            branch.Address = address;
        branch.CalendarId = calendarId;
        branch.Active = active;

        var changes = AuditWriter.Diff(before, Snapshot(branch)).ToList();
        if (changes.Count == 0) return new PutResult<BranchView>(ToView(branch), false);

        db.Entry(branch).Property(x => x.UpdatedAt).IsModified = true;
        await SaveAsync(ct);
        var action = before["active"] == "true" && !active ? "organizacao.branch.deactivate"
            : before["active"] == "false" && active ? "organizacao.branch.activate" : "organizacao.branch.update";
        audit.Record(action, "branch", branch.Id, changes, reason, branchId: branch.Id);
        await db.SaveChangesAsync(ct);
        return new PutResult<BranchView>(ToView(branch), false);
    }

    private async Task EnsureUniqueBranchCodeAsync(string code, Guid? except, CancellationToken ct)
    {
        // Unicidade no tenant inteiro: consulta sem filtro de filial seria bloqueada pela RLS fora do alcance,
        // por isso a constraint UNIQUE (tenant_id, code) é a garantia final (ver SaveAsync).
        var tenant = rc.RequireTenant();
        if (await db.Branches.AsNoTracking().AnyAsync(b => b.TenantId == tenant && b.Code == code && b.Id != except, ct))
            throw Errors.Duplicate("Já existe filial com este código.");
    }

    /// <summary>Vínculos que impedem inativar a filial: depósitos ativos, clientes ativos e vínculos de membros.</summary>
    private async Task<List<DependencyRef>> BranchDependenciesAsync(Guid branchId, CancellationToken ct)
    {
        var tenant = rc.RequireTenant();
        var deps = new List<DependencyRef>();
        deps.AddRange(await db.Depots.AsNoTracking()
            .Where(d => d.TenantId == tenant && d.BranchId == branchId && d.Active)
            .OrderBy(d => d.Code)
            .Select(d => new DependencyRef("depot", d.Id, d.Code + " · " + d.Name, 1))
            .ToListAsync(ct));
        var clientIds = await db.ClientBranches.AsNoTracking()
            .Where(cb => cb.TenantId == tenant && cb.BranchId == branchId).Select(cb => cb.ClientId).ToListAsync(ct);
        deps.AddRange(await db.Clients.AsNoTracking()
            .Where(c => c.TenantId == tenant && c.Active && (c.DefaultBranchId == branchId || clientIds.Contains(c.Id)))
            .OrderBy(c => c.Code)
            .Select(c => new DependencyRef("client", c.Id, c.Code + " · " + c.Name, 1))
            .ToListAsync(ct));
        var members = await db.MembershipBranches.AsNoTracking()
            .Where(mb => mb.TenantId == tenant && mb.BranchId == branchId)
            .Join(db.Memberships.Where(m => m.TenantId == tenant && m.Active), mb => mb.MembershipId, m => m.Id, (mb, m) => m.Id)
            .CountAsync(ct);
        if (members > 0) deps.Add(new DependencyRef("membership", null, null, members));
        foreach (var p in probes) deps.AddRange(await p.ForBranchAsync(branchId, ct));
        return deps;
    }

    private static Dictionary<string, string?> Snapshot(Branch b) => new()
    {
        ["code"] = b.Code, ["name"] = b.Name, ["timezone"] = b.Timezone, ["address"] = OrgValidation.Flatten(b.Address),
        ["calendarId"] = b.CalendarId.ToString(), ["active"] = b.Active ? "true" : "false",
    };

    // ------------------------------------------------------------------ depósitos

    public async Task<Page<DepotView>> ListDepotsAsync(PageQuery page, Guid? branchId, bool? active, CancellationToken ct)
    {
        var q = page.Validate(DepotSort.Keys);
        var query = Depots().AsNoTracking();
        if (branchId is not null) query = query.Where(d => d.BranchId == branchId);
        if (active is not null) query = query.Where(d => d.Active == active);
        if (q is not null)
        {
            var pattern = Like(q);
            query = query.Where(d =>
                EF.Functions.ILike(EF.Functions.Unaccent(d.Code), EF.Functions.Unaccent(pattern)) ||
                EF.Functions.ILike(EF.Functions.Unaccent(d.Name), EF.Functions.Unaccent(pattern)));
        }
        var result = await query.ToPageAsync(page, DepotSort, d => d.Id, d => d, ct: ct);
        return new Page<DepotView>(result.Items.Select(ToView).ToList(), result.PageNumber, result.PageSize, result.Total);
    }

    public async Task<Depot> FindDepotAsync(Guid id, CancellationToken ct, bool track = false)
    {
        var q = track ? Depots() : Depots().AsNoTracking();
        return await q.SingleOrDefaultAsync(d => d.Id == id, ct) ?? throw Errors.NotFound();
    }

    /// <summary>EP-03-07: criação (If-None-Match: *) ou atualização (If-Match), inclusive ativar/inativar.</summary>
    public Task<PutResult<DepotView>> PutDepotAsync(Guid id, DepotInput input, CancellationToken ct) =>
        WithOptionalKeyAsync("organizacao.depot.put", id, input,
            () => PutDepotCoreAsync(id, input, ct),
            async () => ToView(await FindDepotAsync(id, ct)), ct);

    private async Task<PutResult<DepotView>> PutDepotCoreAsync(Guid id, DepotInput input, CancellationToken ct)
    {
        var req = http.HttpContext!.Request;
        var createOnly = ETags.IsCreateOnly(req);
        var branchId = input.BranchId!.Value;
        var code = OrgValidation.Code("/code", input.Code);
        var name = OrgValidation.Text("/name", input.Name);
        var address = OrgValidation.Address("/address", input.Address);
        var sorting = OrgValidation.Text("/sortingLabel", input.SortingLabel);
        var active = input.Active!.Value;
        var reason = OrgValidation.OptionalText("/reason", input.Reason, 1000);
        var tenant = rc.RequireTenant();

        // Filial de destino: visível no alcance do ator (mesmo erro para inexistente e fora do escopo).
        async Task<Branch> TargetBranchAsync() =>
            await Branches().AsNoTracking().SingleOrDefaultAsync(b => b.Id == branchId, ct)
            ?? throw Errors.Field("/branchId", "inexistente", "Filial inexistente ou fora do seu alcance.");

        if (createOnly)
        {
            var branch = await TargetBranchAsync();
            if (!string.IsNullOrEmpty(req.Headers.IfMatch)) throw Errors.Invalid("Use If-Match ou If-None-Match, não ambos.");
            var existing = await db.Depots.AsNoTracking().Where(d => d.Id == id).Select(d => (long?)d.Version).FirstOrDefaultAsync(ct);
            if (existing is not null) throw Errors.StaleVersion(existing.Value);
            if (!branch.Active) throw Errors.Rule("A filial está inativa e não pode receber novos depósitos.");
            await EnsureUniqueDepotCodeAsync(branchId, code, null, ct);
            var d = new Depot
            {
                Id = id, TenantId = tenant, BranchId = branchId, Code = code, Name = name, Address = address,
                SortingLabel = sorting, Active = active,
            };
            db.Depots.Add(d);
            await SaveAsync(ct);
            audit.Record("organizacao.depot.create", "depot", d.Id, DepotSnapshot(d).Select(kv => new FieldChange(kv.Key, null, kv.Value)),
                reason, branchId: branchId);
            await db.SaveChangesAsync(ct);
            return new PutResult<DepotView>(ToView(d), true);
        }

        var depot = await FindDepotAsync(id, ct, track: true);
        ETags.RequireMatch(req, depot.Version);
        var target = await TargetBranchAsync();
        var before = DepotSnapshot(depot);
        var originalBranch = depot.BranchId;
        var moving = branchId != originalBranch;

        if (moving)
        {
            if (depot.FirstUsedAt is not null)
                throw Errors.Rule("Depósito já utilizado não pode ser transferido para outra filial.");
            if (!target.Active) throw Errors.Rule("A filial de destino está inativa.");
        }
        if (moving || !string.Equals(depot.Code, code, StringComparison.Ordinal))
            await EnsureUniqueDepotCodeAsync(branchId, code, id, ct);

        if (depot.Active && !active)
        {
            var deps = new List<DependencyRef>();
            foreach (var p in probes) deps.AddRange(await p.ForDepotAsync(depot.Id, ct));
            if (deps.Count > 0)
                throw Errors.ActiveDependency("O depósito possui operações ativas. Resolva-as antes de inativar.", deps);
        }
        if (!depot.Active && active && !target.Active)
            throw Errors.Rule("Reative a filial antes de reativar o depósito.");

        depot.Code = code;
        depot.Name = name;
        if (OrgValidation.Flatten(depot.Address) != OrgValidation.Flatten(address) || depot.Address.Lat != address.Lat ||
            depot.Address.Lng != address.Lng || depot.Address.IbgeCode != address.IbgeCode)
            depot.Address = address;
        depot.SortingLabel = sorting;
        depot.Active = active;

        var after = DepotSnapshot(depot);
        after["branchId"] = branchId.ToString();
        var changes = AuditWriter.Diff(before, after).ToList();
        if (changes.Count == 0) return new PutResult<DepotView>(ToView(depot), false);

        if (moving)
        {
            // branch_id integra chave alternativa (tenant, branch, id): alteração direta e condicionada à versão.
            var n = await db.Depots.Where(d => d.Id == id && d.Version == depot.Version && d.FirstUsedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.BranchId, branchId), ct);
            if (n != 1) throw Errors.StaleVersion(depot.Version);
        }
        db.Entry(depot).Property(x => x.UpdatedAt).IsModified = true;
        await SaveAsync(ct);
        if (moving)
        {
            db.Entry(depot).State = EntityState.Detached;
            depot = await FindDepotAsync(id, ct);
        }

        var action = before["active"] == "true" && !active ? "organizacao.depot.deactivate"
            : before["active"] == "false" && active ? "organizacao.depot.activate"
            : moving ? "organizacao.depot.transfer" : "organizacao.depot.update";
        audit.Record(action, "depot", depot.Id, changes, reason, branchId: branchId);
        await db.SaveChangesAsync(ct);
        return new PutResult<DepotView>(ToView(depot), false);
    }

    private async Task EnsureUniqueDepotCodeAsync(Guid branchId, string code, Guid? except, CancellationToken ct)
    {
        var tenant = rc.RequireTenant();
        if (await db.Depots.AsNoTracking().AnyAsync(d => d.TenantId == tenant && d.BranchId == branchId && d.Code == code && d.Id != except, ct))
            throw Errors.Duplicate("Já existe depósito com este código na filial.");
    }

    private static Dictionary<string, string?> DepotSnapshot(Depot d) => new()
    {
        ["branchId"] = d.BranchId.ToString(), ["code"] = d.Code, ["name"] = d.Name, ["address"] = OrgValidation.Flatten(d.Address),
        ["sortingLabel"] = d.SortingLabel, ["active"] = d.Active ? "true" : "false",
    };

    // ------------------------------------------------------------------ apoio

    /// <summary>
    /// PUT já é idempotente pelas pré-condições; quando o cliente envia Idempotency-Key, a repetição igual devolve o
    /// mesmo resultado (representação recarregada sob o escopo atual) e divergência retorna 409.
    /// </summary>
    private async Task<PutResult<T>> WithOptionalKeyAsync<T>(string action, Guid id, object input,
        Func<Task<PutResult<T>>> execute, Func<Task<T>> reload, CancellationToken ct)
    {
        var req = http.HttpContext!.Request;
        if (string.IsNullOrWhiteSpace(req.Headers[Idempotency.Header])) return await execute();

        PutResult<T>? fresh = null;
        var canonical = new { id, input, ifMatch = req.Headers.IfMatch.ToString(), ifNoneMatch = req.Headers.IfNoneMatch.ToString() };
        var (result, replayed) = await idempotency.RunAsync(action, canonical, async () =>
        {
            fresh = await execute();
            return new Idempotency.Replay(id.ToString(), fresh.Created ? 201 : 200);
        }, ct);
        if (!replayed) return fresh!;
        return new PutResult<T>(await reload(), result.ResultCode == 201);
    }

    /// <summary>Salva traduzindo violações de unicidade em erros normativos sem revelar dados de outro escopo.</summary>
    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            // Identificador já usado em outro escopo: mesmo corpo de ausência (sem revelar a existência).
            if (pg.ConstraintName?.StartsWith("pk_", StringComparison.Ordinal) == true) throw Errors.NotFound();
            throw Errors.Duplicate("Já existe registro com este código.");
        }
    }
}
