using System.Data.Common;
using System.Globalization;
using System.Linq.Expressions;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Organizacao;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace LogiFlow.Api.Modules.Cadastros;

/// <summary>
/// M06 · áreas de atendimento (RN-06-01), serviços versionados (RN-06-03) e elegibilidade (RN-06-02).
/// </summary>
public sealed class ServicosService(CadastroKit kit, AuditWriter audit, IOperationalSettings settings, ICalendarCatalog calendars)
    : IServiceCatalog, IEligibilityService
{
    private readonly AppDbContext db = kit.Db;

    public static readonly IReadOnlySet<string> ServiceKinds = new HashSet<string> { "pickup", "delivery", "both" };
    public static readonly IReadOnlySet<string> ProofKinds = new HashSet<string> { "signature", "photo", "document", "manual" };

    // ================================================================== áreas

    private static readonly Dictionary<string, Expression<Func<Area, object>>> AreaSort = new()
    {
        ["createdAt"] = a => a.CreatedAt, ["municipality"] = a => a.Municipality, ["firstCep"] = a => a.FirstCep, ["active"] = a => a.Active,
    };

    public static AreaView ToView(Area a) => new(a.Id, a.Version, a.CreatedAt, a.UpdatedAt, a.BranchId, a.Uf, a.Municipality, a.FirstCep,
        a.LastCep, a.Active);

    /// <summary>Áreas das filiais do alcance (RLS também restringe por filial).</summary>
    private IQueryable<Area> VisibleAreas()
    {
        var tenant = kit.Tenant;
        var q = db.Areas.Where(a => a.TenantId == tenant);
        if (!kit.Global)
        {
            var branches = kit.Branches.ToList();
            q = q.Where(a => branches.Contains(a.BranchId));
        }
        return q;
    }

    public async Task<Page<AreaView>> ListAreasAsync(PageQuery page, Guid? branchId, string? uf, string? municipality, bool? active,
        CancellationToken ct)
    {
        var q = page.Validate(AreaSort.Keys);
        var query = VisibleAreas().AsNoTracking();
        if (branchId is not null) query = query.Where(a => a.BranchId == branchId);
        if (uf is not null)
        {
            var u = uf.Trim().ToUpperInvariant();
            if (!CadastroValidation.IbgeUf.ContainsKey(u)) throw Errors.Field("/query/uf", "invalido", "UF desconhecida.");
            query = query.Where(a => a.Uf == u);
        }
        if (!string.IsNullOrWhiteSpace(municipality))
        {
            var m = CadastroKit.Like(municipality.Trim());
            query = query.Where(a => EF.Functions.ILike(EF.Functions.Unaccent(a.Municipality), EF.Functions.Unaccent(m)));
        }
        if (active is not null) query = query.Where(a => a.Active == active);
        if (q is not null)
        {
            var digits = new string(q.Where(char.IsAsciiDigit).ToArray());
            if (digits.Length == 8 && digits.Length == q.Replace("-", "").Trim().Length)
                query = query.Where(a => string.Compare(a.FirstCep, digits) <= 0 && string.Compare(digits, a.LastCep) <= 0);
            else
            {
                var p = CadastroKit.Like(q);
                query = query.Where(a => EF.Functions.ILike(EF.Functions.Unaccent(a.Municipality), EF.Functions.Unaccent(p)));
            }
        }
        var result = await query.ToPageAsync(page, AreaSort, a => a.Id, a => a, ct: ct);
        return new Page<AreaView>(result.Items.Select(ToView).ToList(), result.PageNumber, result.PageSize, result.Total);
    }

    public async Task<AreaView> GetAreaAsync(Guid id, CancellationToken ct) =>
        ToView(await VisibleAreas().AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw Errors.NotFound());

    public Task<Saved<AreaView>> PutAreaAsync(Guid id, AreaInput input, CancellationToken ct) =>
        kit.WithOptionalKeyAsync("servicos.area.put", id, input, () => PutAreaCoreAsync(id, input, ct), () => GetAreaAsync(id, ct), ct);

    private async Task<Saved<AreaView>> PutAreaCoreAsync(Guid id, AreaInput input, CancellationToken ct)
    {
        var branchId = input.BranchId!.Value;
        var uf = (input.Uf ?? "").Trim().ToUpperInvariant();
        if (!CadastroValidation.IbgeUf.ContainsKey(uf)) throw Errors.Field("/uf", "invalido", "UF desconhecida.");
        var municipality = OrgValidation.Text("/municipality", input.Municipality);
        var first = CadastroValidation.Cep("/firstCep", input.FirstCep);
        var last = CadastroValidation.Cep("/lastCep", input.LastCep);
        if (string.CompareOrdinal(first, last) > 0) throw Errors.Field("/lastCep", "invalido", "A faixa final deve ser maior ou igual à inicial.");
        var active = input.Active!.Value;
        var tenant = kit.Tenant;

        if (!kit.InScope(branchId)) throw Errors.Forbidden("A filial está fora do seu alcance.");
        var branch = await db.Branches.AsNoTracking().SingleOrDefaultAsync(b => b.TenantId == tenant && b.Id == branchId, ct)
                     ?? throw Errors.Field("/branchId", "inexistente", "Filial inexistente.");

        Area area;
        Dictionary<string, string?>? before = null;
        var created = kit.CreateOnly;
        if (created)
        {
            kit.RequireCreateHeaders();
            await kit.EnsureNewIdAsync(db.Areas, id, ct);
            area = new Area { Id = id, TenantId = tenant };
        }
        else
        {
            area = await VisibleAreas().SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw Errors.NotFound();
            kit.RequireMatch(area.Version);
            if (!kit.InScope(area.BranchId)) throw Errors.Forbidden("A área pertence a filial fora do seu alcance.");
            before = AreaSnapshot(area);
        }
        if (active && !branch.Active && (created || !area.Active || area.BranchId != branchId))
            throw Errors.Field("/branchId", "inativa", "Filial inativa não recebe novas áreas ativas.");

        area.BranchId = branchId;
        area.Uf = uf;
        area.Municipality = municipality;
        area.FirstCep = first;
        area.LastCep = last;
        area.Active = active;

        if (active)
        {
            // RN-06-01: empate de escopo e faixa concorrente rejeitados na gravação (serializado por filial).
            await kit.LockAsync("areas:" + branchId, ct);
            var others = await db.Areas.AsNoTracking()
                .Where(a => a.TenantId == tenant && a.BranchId == branchId && a.Active && a.Id != id &&
                            string.Compare(a.FirstCep, last) <= 0 && string.Compare(first, a.LastCep) <= 0)
                .Select(a => new CepRange(a.Id, a.BranchId, a.FirstCep, a.LastCep)).ToListAsync(ct);
            var ties = CoverageRules.Ties(others, new CepRange(id, branchId, first, last));
            if (ties.Count > 0)
                throw Errors.ActiveDependency("Faixa concorrente de mesmo tamanho na filial: não haveria área vencedora.",
                    ties.Select(t => (object)new CadastroDependency("area", t.Id, $"{t.FirstCep}–{t.LastCep}")).ToList());
        }

        if (created) db.Areas.Add(area);
        var after = AreaSnapshot(area);
        var changes = before is null ? after.Select(kv => new FieldChange(kv.Key, null, kv.Value)).ToList() : AuditWriter.Diff(before, after).ToList();
        if (!created && changes.Count == 0) return new Saved<AreaView>(ToView(area), false);
        if (!created) db.Entry(area).Property(x => x.UpdatedAt).IsModified = true;
        await kit.SaveAsync(ct);
        var action = created ? "servicos.area.create"
            : before!["active"] == "true" && !active ? "servicos.area.deactivate"
            : before["active"] == "false" && active ? "servicos.area.activate" : "servicos.area.update";
        audit.Record(action, "area", id, changes, branchId: branchId);
        await db.SaveChangesAsync(ct);
        return new Saved<AreaView>(ToView(area), created);
    }

    private static Dictionary<string, string?> AreaSnapshot(Area a) => new()
    {
        ["branchId"] = a.BranchId.ToString(), ["uf"] = a.Uf, ["municipality"] = a.Municipality, ["firstCep"] = a.FirstCep,
        ["lastCep"] = a.LastCep, ["active"] = a.Active ? "true" : "false",
    };

    // ================================================================== serviços (versões)

    private static readonly Dictionary<string, Expression<Func<ServiceVersion, object>>> ServiceSort = new()
    {
        ["createdAt"] = s => s.CreatedAt, ["code"] = s => s.Code, ["name"] = s => s.Name, ["effectiveAt"] = s => s.EffectiveAt,
    };

    private static ServiceView ToView(ServiceVersion s, string status) => new(s.Id, s.Version, s.CreatedAt, s.UpdatedAt, s.Code, s.Name,
        s.Revision, s.Kind, CadastroValidation.Dec(s.MaxVolumeKg), CadastroValidation.Dec(s.MaxShipmentKg), CadastroValidation.Dec(s.MaxCubicM),
        s.MaxVolumes, s.ContactRequired, s.ProofKinds, s.MaxAttempts, s.SlaPolicyId, s.EffectiveAt, s.Active, status);

    private static ServiceSnapshot Snapshot(ServiceVersion s) => new(s.Id, s.Code, s.Name, s.Revision, s.Kind, s.MaxVolumeKg, s.MaxShipmentKg,
        s.MaxCubicM, s.MaxVolumes, s.ContactRequired, s.ProofKinds, s.MaxAttempts, s.SlaPolicyId, s.EffectiveAt, s.Active);

    /// <summary>EP-06-06: todas as versões, com estado computado (scheduled/current/superseded/ended).</summary>
    public async Task<Page<ServiceView>> ListServicesAsync(PageQuery page, bool? active, string? kind, CancellationToken ct)
    {
        var q = page.Validate(ServiceSort.Keys);
        if (kind is not null && !ServiceKinds.Contains(kind)) throw Errors.Field("/query/kind", "invalido", "Use pickup, delivery ou both.");
        var tenant = kit.Tenant;
        var query = db.ServiceVersions.AsNoTracking().Where(s => s.TenantId == tenant);
        if (active is not null) query = query.Where(s => s.Active == active);
        if (kind is not null) query = query.Where(s => s.Kind == kind);
        if (q is not null)
        {
            var p = CadastroKit.Like(q);
            query = query.Where(s => EF.Functions.ILike(s.Code, p) || EF.Functions.ILike(EF.Functions.Unaccent(s.Name), EF.Functions.Unaccent(p)));
        }
        var result = await query.ToPageAsync(page, ServiceSort, s => s.Id, s => s, ct: ct);
        return new Page<ServiceView>(await ServiceViewsAsync(result.Items, ct), result.PageNumber, result.PageSize, result.Total);
    }

    private async Task<List<ServiceView>> ServiceViewsAsync(IReadOnlyList<ServiceVersion> items, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var codes = items.Select(s => s.Code).Distinct().ToList();
        var rows = await db.ServiceVersions.AsNoTracking().Where(s => s.TenantId == tenant && codes.Contains(s.Code))
            .Select(s => new VersionRow(s.Id, s.Code, s.Revision, s.EffectiveAt, s.Active)).ToListAsync(ct);
        var current = Versioning.CurrentByCode(rows, kit.Now);
        return items.Select(s => ToView(s, Versioning.StatusOf(new VersionRow(s.Id, s.Code, s.Revision, s.EffectiveAt, s.Active), current, kit.Now)))
            .ToList();
    }

    public async Task<ServiceView> GetServiceAsync(Guid id, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var s = await db.ServiceVersions.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct) ?? throw Errors.NotFound();
        return (await ServiceViewsAsync([s], ct))[0];
    }

    /// <summary>Versões vigentes (última com effectiveAt ≤ agora por código).</summary>
    private IQueryable<ServiceVersion> CurrentVersions()
    {
        var tenant = kit.Tenant;
        var now = kit.Now;
        return db.ServiceVersions.Where(s => s.TenantId == tenant && s.EffectiveAt <= now &&
            !db.ServiceVersions.Any(o => o.TenantId == tenant && o.Code == s.Code && o.EffectiveAt <= now && o.EffectiveAt > s.EffectiveAt));
    }

    private static readonly Dictionary<string, Expression<Func<ServiceVersion, object>>> ClientServiceSort = new()
    {
        ["code"] = s => s.Code, ["name"] = s => s.Name,
    };

    /// <summary>EP-06-09: serviços vigentes e ativos para o cliente; filtro kind inclui serviços "both".</summary>
    public async Task<Page<ClientServiceView>> ListClientServicesAsync(PageQuery page, string? kind, CancellationToken ct)
    {
        var q = page.Validate(ClientServiceSort.Keys);
        if (kind is not null && !ServiceKinds.Contains(kind)) throw Errors.Field("/query/kind", "invalido", "Use pickup, delivery ou both.");
        var query = CurrentVersions().AsNoTracking().Where(s => s.Active);
        if (kind is "pickup" or "delivery") query = query.Where(s => s.Kind == kind || s.Kind == "both");
        else if (kind == "both") query = query.Where(s => s.Kind == "both");
        if (q is not null)
        {
            var p = CadastroKit.Like(q);
            query = query.Where(s => EF.Functions.ILike(s.Code, p) || EF.Functions.ILike(EF.Functions.Unaccent(s.Name), EF.Functions.Unaccent(p)));
        }
        var result = await query.ToPageAsync(page, ClientServiceSort, s => s.Id, s => s, defaultSort: "code", ct: ct);
        return new Page<ClientServiceView>(result.Items.Select(s => new ClientServiceView(s.Id, s.Code, s.Name, s.Kind,
            CadastroValidation.Dec(s.MaxVolumeKg), CadastroValidation.Dec(s.MaxShipmentKg), CadastroValidation.Dec(s.MaxCubicM), s.MaxVolumes,
            s.ContactRequired, s.ProofKinds)).ToList(), result.PageNumber, result.PageSize, result.Total);
    }

    public Task<Saved<ServiceView>> PutServiceAsync(Guid id, ServiceInput input, CancellationToken ct) =>
        kit.WithOptionalKeyAsync("servicos.service.put", id, input, () => PutServiceCoreAsync(id, input, ct),
            () => GetServiceAsync(id, ct), ct);

    private async Task<Saved<ServiceView>> PutServiceCoreAsync(Guid id, ServiceInput input, CancellationToken ct)
    {
        var code = OrgValidation.Code("/code", input.Code);
        var name = OrgValidation.Text("/name", input.Name);
        var kind = (input.Kind ?? "").Trim();
        if (!ServiceKinds.Contains(kind)) throw Errors.Field("/kind", "invalido", "Use pickup, delivery ou both.");
        var maxVolumeKg = CadastroValidation.PositiveDecimal("/maxVolumeKg", input.MaxVolumeKg, 3, 100_000m);
        var maxShipmentKg = CadastroValidation.PositiveDecimal("/maxShipmentKg", input.MaxShipmentKg, 3, 1_000_000m);
        if (maxShipmentKg < maxVolumeKg)
            throw Errors.Field("/maxShipmentKg", "invalido", "O limite da encomenda não pode ser menor que o limite por volume.");
        var maxCubicM = CadastroValidation.PositiveDecimal("/maxCubicM", input.MaxCubicM, 6, 1000m);
        var maxVolumes = CadastroValidation.IntRange("/maxVolumes", input.MaxVolumes, 1, 10_000);
        var maxAttempts = CadastroValidation.IntRange("/maxAttempts", input.MaxAttempts, 1, 10);
        var proofs = (input.ProofKinds ?? []).Select(p => (p ?? "").Trim()).ToList();
        if (proofs.Count == 0) throw Errors.Field("/proofKinds", "obrigatorio", "Informe ao menos um formato de comprovante.");
        for (var i = 0; i < proofs.Count; i++)
            if (!ProofKinds.Contains(proofs[i])) throw Errors.Field($"/proofKinds/{i}", "invalido", "Use signature, photo, document ou manual.");
        if (proofs.Distinct().Count() != proofs.Count) throw Errors.Field("/proofKinds", "duplicado", "Formato repetido.");
        var slaPolicyId = input.SlaPolicyId!.Value;
        var effectiveAt = input.EffectiveAt!.Value.ToUniversalTime();
        var active = input.Active!.Value;
        var tenant = kit.Tenant;
        if (!await db.SlaPolicies.AsNoTracking().AnyAsync(p => p.TenantId == tenant && p.Id == slaPolicyId, ct))
            throw Errors.Field("/slaPolicyId", "inexistente", "Política de SLA inexistente.");

        await kit.LockAsync("service:" + code, ct);
        var rows = await db.ServiceVersions.AsNoTracking().Where(s => s.TenantId == tenant && s.Code == code)
            .Select(s => new VersionRow(s.Id, s.Code, s.Revision, s.EffectiveAt, s.Active)).ToListAsync(ct);

        if (kit.CreateOnly)
        {
            kit.RequireCreateHeaders();
            await kit.EnsureNewIdAsync(db.ServiceVersions, id, ct);
            var revision = Versioning.NextRevision(rows, effectiveAt, kit.Now);
            var s = new ServiceVersion
            {
                Id = id, TenantId = tenant, Code = code, Name = name, Revision = revision, Kind = kind, MaxVolumeKg = maxVolumeKg,
                MaxShipmentKg = maxShipmentKg, MaxCubicM = maxCubicM, MaxVolumes = maxVolumes, ContactRequired = input.ContactRequired!.Value,
                ProofKinds = proofs, MaxAttempts = maxAttempts, SlaPolicyId = slaPolicyId, EffectiveAt = effectiveAt, Active = active,
            };
            db.ServiceVersions.Add(s);
            await kit.SaveAsync(ct, "Já existe versão deste serviço com a mesma vigência.");
            audit.Record("servicos.service.publish", "service_version", id, ServiceSnapshotOf(s).Select(kv => new FieldChange(kv.Key, null, kv.Value)));
            await db.SaveChangesAsync(ct);
            return new Saved<ServiceView>(await GetServiceAsync(id, ct), true);
        }

        var sv = await db.ServiceVersions.SingleOrDefaultAsync(s => s.TenantId == tenant && s.Id == id, ct) ?? throw Errors.NotFound();
        kit.RequireMatch(sv.Version);
        if (sv.Code != code) throw Errors.Field("/code", "imutavel", "O código do serviço não muda entre versões.");
        Versioning.RequireEditable(rows, id, effectiveAt, kit.Now);
        var before = ServiceSnapshotOf(sv);
        sv.Name = name;
        sv.Kind = kind;
        sv.MaxVolumeKg = maxVolumeKg;
        sv.MaxShipmentKg = maxShipmentKg;
        sv.MaxCubicM = maxCubicM;
        sv.MaxVolumes = maxVolumes;
        sv.ContactRequired = input.ContactRequired!.Value;
        sv.ProofKinds = proofs;
        sv.MaxAttempts = maxAttempts;
        sv.SlaPolicyId = slaPolicyId;
        sv.EffectiveAt = effectiveAt;
        sv.Active = active;
        var changes = AuditWriter.Diff(before, ServiceSnapshotOf(sv)).ToList();
        if (changes.Count == 0) return new Saved<ServiceView>(await GetServiceAsync(id, ct), false);
        db.Entry(sv).Property(x => x.UpdatedAt).IsModified = true;
        await kit.SaveAsync(ct, "Já existe versão deste serviço com a mesma vigência.");
        audit.Record("servicos.service.update", "service_version", id, changes);
        await db.SaveChangesAsync(ct);
        return new Saved<ServiceView>(await GetServiceAsync(id, ct), false);
    }

    private static Dictionary<string, string?> ServiceSnapshotOf(ServiceVersion s) => new()
    {
        ["code"] = s.Code, ["name"] = s.Name, ["revision"] = s.Revision.ToString(CultureInfo.InvariantCulture), ["kind"] = s.Kind,
        ["maxVolumeKg"] = CadastroValidation.Dec(s.MaxVolumeKg), ["maxShipmentKg"] = CadastroValidation.Dec(s.MaxShipmentKg),
        ["maxCubicM"] = CadastroValidation.Dec(s.MaxCubicM), ["maxVolumes"] = s.MaxVolumes.ToString(CultureInfo.InvariantCulture),
        ["contactRequired"] = s.ContactRequired ? "true" : "false", ["proofKinds"] = string.Join(',', s.ProofKinds),
        ["maxAttempts"] = s.MaxAttempts.ToString(CultureInfo.InvariantCulture), ["slaPolicyId"] = s.SlaPolicyId.ToString(),
        ["effectiveAt"] = s.EffectiveAt.UtcDateTime.ToString("O"), ["active"] = s.Active ? "true" : "false",
    };

    // ------------------------------------------------------------------ IServiceCatalog

    public async Task<ServiceSnapshot?> FindVersionAsync(Guid serviceVersionId, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var s = await db.ServiceVersions.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == serviceVersionId, ct);
        return s is null ? null : Snapshot(s);
    }

    public async Task<ServiceSnapshot?> ResolveAsync(string code, DateTimeOffset at, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var s = await db.ServiceVersions.AsNoTracking().Where(x => x.TenantId == tenant && x.Code == code && x.EffectiveAt <= at)
            .OrderByDescending(x => x.EffectiveAt).FirstOrDefaultAsync(ct);
        return s is null ? null : Snapshot(s);
    }

    public async Task<IReadOnlyList<ServiceSnapshot>> VersionsAsync(string code, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var list = await db.ServiceVersions.AsNoTracking().Where(x => x.TenantId == tenant && x.Code == code).OrderBy(x => x.EffectiveAt)
            .ToListAsync(ct);
        return list.Select(Snapshot).ToList();
    }

    // ================================================================== elegibilidade

    public Task<EligibilityView> CheckAdminAsync(AdminEligibilityInput input, CancellationToken ct) =>
        CheckAsync(new EligibilityRequest(input.ClientId!.Value, input.BranchId!.Value, input.Address, input.ServiceId!.Value, input.Volumes,
            input.ExpectedVolumes, input.Operation, input.Window), clientPortal: false, ct);

    public Task<EligibilityView> CheckClientAsync(ClientEligibilityInput input, CancellationToken ct) =>
        CheckAsync(new EligibilityRequest(kit.Rc.RequireClient(), null, input.Address, input.ServiceId!.Value, input.Volumes,
            input.ExpectedVolumes, input.Operation, input.Window), clientPortal: true, ct);

    private sealed record BranchCandidate(Guid Id, string Timezone, Guid CalendarId, bool Active, bool IsDefault);

    private sealed record Cargo(decimal TotalKg, decimal TotalCubicM, int Count, List<(int Index, decimal Kg)> Volumes);

    public async Task<EligibilityView> CheckAsync(EligibilityRequest request, bool clientPortal, CancellationToken ct)
    {
        // Validação sintática (400) antes do ensaio de regra.
        var address = CadastroValidation.Address("/address", request.Address);
        var operation = (request.Operation ?? "").Trim();
        if (operation is not ("pickup" or "delivery")) throw Errors.Field("/operation", "invalido", "Use pickup ou delivery.");
        var cargo = ParseCargo(request.Volumes, request.ExpectedVolumes);
        if (request.Window is { } w && !(w.EndAt!.Value > w.StartAt!.Value))
            throw Errors.Field("/window/endAt", "invalido", "O fim da janela deve ser posterior ao início.");
        var tenant = kit.Tenant;
        var now = kit.Now;

        var chosen = await db.ServiceVersions.AsNoTracking().SingleOrDefaultAsync(s => s.TenantId == tenant && s.Id == request.ServiceId, ct)
                     ?? throw Errors.Field("/serviceId", "inexistente", "Serviço inexistente.");
        var fields = new List<FieldError>();

        // Cliente e filiais elegíveis.
        List<BranchCandidate> branches;
        if (clientPortal)
        {
            branches = (await ClientBranchesAsync(ct)).Where(b => b.Active).OrderByDescending(b => b.IsDefault).ToList();
            if (branches.Count == 0) fields.Add(new FieldError("/address", "sem-filial", "Nenhuma filial ativa atende este cliente."));
        }
        else
        {
            var branchId = request.BranchId!.Value;
            if (!kit.InScope(branchId)) throw Errors.Forbidden("A filial está fora do seu alcance.");
            var client = await db.Clients.AsNoTracking().Where(c => c.TenantId == tenant && c.Id == request.ClientId)
                .Select(c => new { c.Active, Linked = db.ClientBranches.Any(cb => cb.TenantId == tenant && cb.ClientId == c.Id && cb.BranchId == branchId) })
                .SingleOrDefaultAsync(ct) ?? throw Errors.Field("/clientId", "inexistente", "Cliente inexistente.");
            var branch = await db.Branches.AsNoTracking().Where(b => b.TenantId == tenant && b.Id == branchId)
                .Select(b => new BranchCandidate(b.Id, b.Timezone, b.CalendarId, b.Active, false)).SingleOrDefaultAsync(ct)
                ?? throw Errors.Field("/branchId", "inexistente", "Filial inexistente.");
            if (!client.Active) fields.Add(new FieldError("/clientId", "cliente-inativo", "Cliente inativo não recebe novas operações."));
            if (!client.Linked) fields.Add(new FieldError("/branchId", "sem-vinculo", "O cliente não está associado a esta filial."));
            if (!branch.Active) fields.Add(new FieldError("/branchId", "filial-inativa", "Filial inativa."));
            branches = [branch];
        }

        // Área: menor faixa ativa contendo o CEP, na UF do endereço, na primeira filial (padrão antes) que cobre.
        Area? area = null;
        BranchCandidate? servingBranch = null;
        if (branches.Count > 0)
        {
            var ids = branches.Select(b => b.Id).ToList();
            var cep = address.Cep;
            var candidates = await db.Areas.AsNoTracking()
                .Where(a => a.TenantId == tenant && a.Active && ids.Contains(a.BranchId) && a.Uf == address.Uf &&
                            string.Compare(a.FirstCep, cep) <= 0 && string.Compare(cep, a.LastCep) <= 0)
                .ToListAsync(ct);
            foreach (var b in branches)
            {
                var pick = CoverageRules.Select(candidates.Where(a => a.BranchId == b.Id).Select(a => new CepRange(a.Id, a.BranchId, a.FirstCep, a.LastCep)), cep);
                if (pick is null) continue;
                area = candidates.Single(a => a.Id == pick.Id);
                servingBranch = b;
                break;
            }
        }
        var outOfCoverage = area is null && branches.Count > 0;
        if (outOfCoverage)
        {
            fields.Add(new FieldError("/address/cep", "fora-cobertura", "O CEP não está em área de atendimento ativa."));
            if (!clientPortal && (await settings.ResolveAsync(now, ct)).AllowCoverageException)
                fields.Add(new FieldError("/address/cep", "excecao-disponivel",
                    "Supervisor pode aceitar exceção de cobertura registrando motivo, prazo e tarifa explícitos."));
        }

        // Serviço escolhido: versão vigente do código (nova versão altera ensaios futuros, TE-06-02).
        var calendar = servingBranch is null ? null : await calendars.ResolveAsync(servingBranch.CalendarId, now, ct);
        var current = await CurrentVersions().AsNoTracking().Where(s => s.Active).ToListAsync(ct);
        var resolved = current.SingleOrDefault(s => s.Code == chosen.Code);
        if (resolved is null)
            fields.Add(new FieldError("/serviceId", "servico-indisponivel", "Serviço sem versão vigente ativa."));
        else
            fields.AddRange(ServiceFields(resolved, operation, cargo, request.Window, calendar, servingBranch));

        // Alternativas: outros serviços vigentes que atenderiam a mesma solicitação.
        var alternatives = new List<NamedRef>();
        var structuralOk = !outOfCoverage && branches.Count > 0 && !fields.Any(f => f.Field is "/clientId" or "/branchId");
        if (structuralOk)
        {
            alternatives = current.Where(s => s.Code != chosen.Code && !ServiceFields(s, operation, cargo, request.Window, calendar, servingBranch).Any())
                .OrderBy(s => s.Code, StringComparer.Ordinal).Select(s => new NamedRef(s.Id, s.Name)).ToList();
        }

        var eligible = fields.Count == 0;
        var code = eligible ? null : outOfCoverage ? "FORA_COBERTURA" : "REGRA_VIOLADA";
        // Portal do cliente: sem área interna e sem privilégios de exceção.
        return new EligibilityView(eligible, clientPortal ? null : area?.Id, code, fields, alternatives);
    }

    private static List<FieldError> ServiceFields(ServiceVersion s, string operation, Cargo cargo, WindowInput? window,
        CalendarSnapshot? calendar, BranchCandidate? branch)
    {
        var f = new List<FieldError>();
        if (s.Kind != "both" && s.Kind != operation)
            f.Add(new FieldError("/operation", "tipo-incompativel", "O serviço não atende este tipo de operação."));
        foreach (var (index, kg) in cargo.Volumes)
            if (kg > s.MaxVolumeKg)
                f.Add(new FieldError($"/volumes/{index}/weightKg", "limite-volume",
                    $"Volume acima do limite de {CadastroValidation.Dec(s.MaxVolumeKg)} kg do serviço."));
        if (cargo.TotalKg > s.MaxShipmentKg)
            f.Add(new FieldError("/volumes", "limite-encomenda", $"Peso total acima do limite de {CadastroValidation.Dec(s.MaxShipmentKg)} kg."));
        if (cargo.TotalCubicM > s.MaxCubicM)
            f.Add(new FieldError("/volumes", "limite-cubagem", $"Cubagem acima do limite de {CadastroValidation.Dec(s.MaxCubicM)} m³."));
        if (cargo.Count > s.MaxVolumes)
            f.Add(new FieldError(cargo.Volumes.Count >= cargo.Count ? "/volumes" : "/expectedVolumes", "limite-quantidade",
                $"Quantidade acima do limite de {s.MaxVolumes} volumes."));
        if (window is not null && calendar is not null && branch is not null &&
            !BusinessCalendar.Intersects(window.StartAt!.Value, window.EndAt!.Value, calendar, Zone(branch.Timezone)))
            f.Add(new FieldError("/window", "fora-janela", "A janela não coincide com o horário de atendimento da filial."));
        return f;
    }

    private static TimeZoneInfo Zone(string id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
        }
    }

    private static Cargo ParseCargo(IReadOnlyList<VolumeInput>? volumes, int? expected)
    {
        var list = volumes ?? [];
        if (list.Count > 10_000) throw Errors.Field("/volumes", "limite", "Use até 10000 volumes.");
        var parsed = new List<(int Index, decimal Kg)>();
        decimal kg = 0, m3 = 0;
        var ordinals = new HashSet<int>();
        for (var i = 0; i < list.Count; i++)
        {
            var v = list[i];
            if (v.Ordinal is not { } ord || ord < 1 || !ordinals.Add(ord))
                throw Errors.Field($"/volumes/{i}/ordinal", "invalido", "Ordinal positivo e único por volume.");
            var w = CadastroValidation.PositiveDecimal($"/volumes/{i}/weightKg", v.WeightKg, 3, 100_000m);
            var l = CadastroValidation.PositiveDecimal($"/volumes/{i}/lengthCm", v.LengthCm, 1, 10_000m);
            var wd = CadastroValidation.PositiveDecimal($"/volumes/{i}/widthCm", v.WidthCm, 1, 10_000m);
            var h = CadastroValidation.PositiveDecimal($"/volumes/{i}/heightCm", v.HeightCm, 1, 10_000m);
            parsed.Add((i, w));
            kg += w;
            m3 += l * wd * h / 1_000_000m;
        }
        if (expected is { } e && (e < 1 || e > 10_000)) throw Errors.Field("/expectedVolumes", "invalido", "Use um inteiro entre 1 e 10000.");
        if (expected is { } e2 && list.Count > 0 && e2 < list.Count)
            throw Errors.Field("/expectedVolumes", "invalido", "A quantidade prevista não pode ser menor que os volumes informados.");
        return new Cargo(kg, m3, Math.Max(list.Count, expected ?? 0), parsed);
    }

    /// <summary>Filiais do cliente do vínculo (função SECURITY DEFINER; o portal cliente não lê org.branch).</summary>
    private async Task<List<BranchCandidate>> ClientBranchesAsync(CancellationToken ct)
    {
        var conn = db.Database.GetDbConnection();
        await using DbCommand cmd = conn.CreateCommand();
        cmd.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        cmd.CommandText = "SELECT branch_id, timezone, calendar_id, active, coalesce(is_default, false) FROM org.fn_client_branches()";
        var result = new List<BranchCandidate>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            result.Add(new BranchCandidate(reader.GetGuid(0), reader.GetString(1), reader.GetGuid(2), reader.GetBoolean(3), reader.GetBoolean(4)));
        return result;
    }
}
