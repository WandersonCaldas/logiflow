using System.Linq.Expressions;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Organizacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Cadastros;

/// <summary>
/// M05 · entregadores, veículos e disponibilidade (RF-05-01/02). Alcance por filial: veículo e janela pela filial
/// (RLS); entregador pelas filiais habilitadas (filtro validado no serviço).
/// </summary>
public sealed class FrotaService(CadastroKit kit, AuditWriter audit, IEnumerable<IFleetDependencyProbe> fleetProbes,
    IEnumerable<IRouteConflictProbe> routeProbes) : IFleetAvailability
{
    private readonly AppDbContext db = kit.Db;

    /// <summary>
    /// Telefone do entregador só para quem tem acesso operacional ao recurso (projecoes.md): gestão de frota, de
    /// disponibilidade ou consulta operacional de atendimento.
    /// </summary>
    private bool PhoneVisible => kit.Rc.Has("frota.manage") || kit.Rc.Has("frota.manage-availability") || kit.Rc.Has("servicos.check");

    // ================================================================== entregadores

    private IQueryable<Courier> VisibleCouriers()
    {
        var tenant = kit.Tenant;
        var q = db.Couriers.Where(c => c.TenantId == tenant);
        if (!kit.Global)
        {
            var ids = kit.Branches.ToList();
            q = q.Where(c => db.CourierBranches.Any(cb => cb.TenantId == c.TenantId && cb.CourierId == c.Id && ids.Contains(cb.BranchId)));
        }
        return q;
    }

    private static readonly Dictionary<string, Expression<Func<Courier, object>>> CourierSort = new()
    {
        ["createdAt"] = c => c.CreatedAt, ["code"] = c => c.Code, ["name"] = c => c.Name, ["active"] = c => c.Active,
    };

    public async Task<Page<CourierView>> ListCouriersAsync(PageQuery page, Guid? branchId, bool? active, CancellationToken ct)
    {
        var q = page.Validate(CourierSort.Keys);
        var query = VisibleCouriers().AsNoTracking();
        if (branchId is { } b)
            query = query.Where(c => db.CourierBranches.Any(cb => cb.TenantId == c.TenantId && cb.CourierId == c.Id && cb.BranchId == b));
        if (active is not null) query = query.Where(c => c.Active == active);
        if (q is not null)
        {
            var p = CadastroKit.Like(q);
            query = query.Where(c => EF.Functions.ILike(EF.Functions.Unaccent(c.Code), EF.Functions.Unaccent(p)) ||
                                     EF.Functions.ILike(EF.Functions.Unaccent(c.Name), EF.Functions.Unaccent(p)));
        }
        var result = await query.ToPageAsync(page, CourierSort, c => c.Id, c => c, ct: ct);
        var links = await CourierLinksAsync(result.Items.Select(c => c.Id).ToList(), ct);
        return new Page<CourierView>(result.Items.Select(c => ToView(c, links.GetValueOrDefault(c.Id, []))).ToList(),
            result.PageNumber, result.PageSize, result.Total);
    }

    private async Task<Dictionary<Guid, List<Guid>>> CourierLinksAsync(List<Guid> ids, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var rows = await db.CourierBranches.AsNoTracking().Where(cb => cb.TenantId == tenant && ids.Contains(cb.CourierId))
            .Select(cb => new { cb.CourierId, cb.BranchId }).ToListAsync(ct);
        return rows.GroupBy(r => r.CourierId).ToDictionary(g => g.Key, g => g.Select(r => r.BranchId).Order().ToList());
    }

    public async Task<CourierView> GetCourierAsync(Guid id, CancellationToken ct)
    {
        var c = await VisibleCouriers().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Errors.NotFound();
        return ToView(c, (await CourierLinksAsync([id], ct)).GetValueOrDefault(id, []));
    }

    private CourierView ToView(Courier c, IReadOnlyList<Guid> branchIds) => new(
        c.Id, c.Version, c.CreatedAt, c.UpdatedAt, c.Code, c.Name, PhoneVisible ? c.Phone : null, branchIds, c.Active);

    public Task<Saved<CourierView>> PutCourierAsync(Guid id, CourierInput input, CancellationToken ct) =>
        kit.WithOptionalKeyAsync("frota.courier.put", id, input, () => PutCourierCoreAsync(id, input, ct),
            () => GetCourierAsync(id, ct), ct);

    private async Task<Saved<CourierView>> PutCourierCoreAsync(Guid id, CourierInput input, CancellationToken ct)
    {
        var code = OrgValidation.Code("/code", input.Code);
        var name = OrgValidation.Text("/name", input.Name);
        var phone = CadastroValidation.Phone("/phone", input.Phone);
        var branchIds = input.BranchIds ?? [];
        if (branchIds.Count == 0) throw Errors.Field("/branchIds", "obrigatorio", "Informe ao menos uma filial habilitada.");
        if (branchIds.Distinct().Count() != branchIds.Count) throw Errors.Field("/branchIds", "duplicado", "Filial repetida.");
        var active = input.Active!.Value;
        var reason = OrgValidation.OptionalText("/reason", input.Reason, 1000);
        var tenant = kit.Tenant;
        var branches = await db.Branches.AsNoTracking().Where(b => b.TenantId == tenant && branchIds.Contains(b.Id))
            .Select(b => new { b.Id, b.Active }).ToListAsync(ct);
        for (var i = 0; i < branchIds.Count; i++)
        {
            if (!branches.Any(b => b.Id == branchIds[i]) || !kit.InScope(branchIds[i]))
                throw Errors.Field($"/branchIds/{i}", "fora_do_alcance", "Filial inexistente ou fora do seu alcance.");
        }

        if (kit.CreateOnly)
        {
            kit.RequireCreateHeaders();
            await kit.EnsureNewIdAsync(db.Couriers, id, ct);
            for (var i = 0; i < branchIds.Count; i++)
                if (!branches.Single(b => b.Id == branchIds[i]).Active)
                    throw Errors.Field($"/branchIds/{i}", "inativa", "Filial inativa.");
            await EnsureUniqueCourierCodeAsync(code, null, ct);
            var c = new Courier { Id = id, TenantId = tenant, Code = code, Name = name, Phone = phone, Active = active };
            db.Couriers.Add(c);
            foreach (var b in branchIds)
                db.CourierBranches.Add(new CourierBranch { TenantId = tenant, CourierId = id, BranchId = b, CreatedAt = kit.Now });
            await kit.SaveAsync(ct, "Já existe entregador com este código.");
            audit.Record("frota.courier.create", "courier", id,
                CourierSnapshot(c, branchIds).Select(kv => new FieldChange(kv.Key, null, kv.Value)), reason);
            await db.SaveChangesAsync(ct);
            return new Saved<CourierView>(ToView(c, branchIds.Order().ToList()), true);
        }

        var courier = await VisibleCouriers().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Errors.NotFound();
        kit.RequireMatch(courier.Version);
        var current = await db.CourierBranches.Where(cb => cb.TenantId == tenant && cb.CourierId == id).ToListAsync(ct);
        var currentIds = current.Select(x => x.BranchId).ToList();
        if (!kit.Covers(currentIds.Union(branchIds)))
            throw Errors.Forbidden("O entregador atende filiais fora do seu alcance.");
        var added = branchIds.Except(currentIds).ToList();
        var removed = currentIds.Except(branchIds).ToList();
        foreach (var b in added)
            if (!branches.Single(x => x.Id == b).Active)
                throw Errors.Field($"/branchIds/{branchIds.IndexOf(b)}", "inativa", "Filial inativa.");
        // Janelas futuras ativas na filial retirada precisam ser tratadas antes (agenda coerente com as filiais).
        if (removed.Count > 0)
        {
            var now = kit.Now;
            var pending = await db.Availabilities.AsNoTracking()
                .Where(a => a.TenantId == tenant && a.CourierId == id && a.Active && a.EndAt > now && removed.Contains(a.BranchId))
                .CountAsync(ct);
            if (pending > 0)
                throw Errors.ActiveDependency("Há janelas futuras do entregador na filial retirada.",
                    [new CadastroDependency("availability", null, null, pending)]);
        }
        if (courier.Active && !active)
        {
            var deps = new List<CadastroDependency>();
            foreach (var p in fleetProbes) deps.AddRange(await p.ForCourierAsync(id, ct));
            if (deps.Count > 0)
                throw Errors.ActiveDependency("O entregador está reservado em rota ativa. Replaneje antes de inativar.", deps);
        }
        if (!string.Equals(courier.Code, code, StringComparison.Ordinal)) await EnsureUniqueCourierCodeAsync(code, id, ct);

        var before = CourierSnapshot(courier, currentIds);
        courier.Code = code;
        courier.Name = name;
        courier.Phone = phone;
        courier.Active = active;
        var changes = AuditWriter.Diff(before, CourierSnapshot(courier, branchIds)).ToList();
        if (changes.Count == 0) return new Saved<CourierView>(ToView(courier, currentIds.Order().ToList()), false);
        db.CourierBranches.RemoveRange(current.Where(cb => removed.Contains(cb.BranchId)));
        foreach (var b in added)
            db.CourierBranches.Add(new CourierBranch { TenantId = tenant, CourierId = id, BranchId = b, CreatedAt = kit.Now });
        db.Entry(courier).Property(x => x.UpdatedAt).IsModified = true;
        await kit.SaveAsync(ct, "Já existe entregador com este código.");
        audit.Record(ActiveAction("frota.courier", before["active"], active), "courier", id, changes, reason);
        await db.SaveChangesAsync(ct);
        return new Saved<CourierView>(ToView(courier, branchIds.Order().ToList()), false);
    }

    private async Task EnsureUniqueCourierCodeAsync(string code, Guid? except, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        if (await db.Couriers.AsNoTracking().AnyAsync(c => c.TenantId == tenant && c.Code == code && c.Id != except, ct))
            throw Errors.Duplicate("Já existe entregador com este código.");
    }

    private static Dictionary<string, string?> CourierSnapshot(Courier c, IEnumerable<Guid> branchIds) => new()
    {
        ["code"] = c.Code, ["name"] = c.Name, ["phone"] = CadastroValidation.Mask(c.Phone),
        ["branchIds"] = string.Join(',', branchIds.Order()), ["active"] = c.Active ? "true" : "false",
    };

    private static string ActiveAction(string prefix, string? before, bool active) =>
        before == "true" && !active ? prefix + ".deactivate" : before == "false" && active ? prefix + ".activate" : prefix + ".update";

    // ================================================================== veículos

    private IQueryable<Vehicle> VisibleVehicles()
    {
        var tenant = kit.Tenant;
        var q = db.Vehicles.Where(v => v.TenantId == tenant);
        if (!kit.Global)
        {
            var ids = kit.Branches.ToList();
            q = q.Where(v => ids.Contains(v.BranchId));
        }
        return q;
    }

    private static readonly Dictionary<string, Expression<Func<Vehicle, object>>> VehicleSort = new()
    {
        ["createdAt"] = v => v.CreatedAt, ["code"] = v => v.Code, ["kind"] = v => v.Kind, ["active"] = v => v.Active,
    };

    public async Task<Page<VehicleView>> ListVehiclesAsync(PageQuery page, Guid? branchId, string? kind, bool? active, CancellationToken ct)
    {
        var q = page.Validate(VehicleSort.Keys);
        if (kind is not null && !FleetRules.Kinds.Contains(kind)) throw Errors.Field("/query/kind", "invalido", "Categoria desconhecida.");
        var query = VisibleVehicles().AsNoTracking();
        if (branchId is not null) query = query.Where(v => v.BranchId == branchId);
        if (kind is not null) query = query.Where(v => v.Kind == kind);
        if (active is not null) query = query.Where(v => v.Active == active);
        if (q is not null)
        {
            var p = CadastroKit.Like(q);
            var plate = CadastroKit.Like(new string(q.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray()));
            query = query.Where(v => EF.Functions.ILike(v.Code, p) || (v.Plate != null && EF.Functions.ILike(v.Plate, plate)));
        }
        var result = await query.ToPageAsync(page, VehicleSort, v => v.Id, v => v, ct: ct);
        return new Page<VehicleView>(result.Items.Select(ToView).ToList(), result.PageNumber, result.PageSize, result.Total);
    }

    public static VehicleView ToView(Vehicle v) => new(v.Id, v.Version, v.CreatedAt, v.UpdatedAt, v.BranchId, v.Code, v.Kind, v.Plate,
        CadastroValidation.Dec(v.Kg), CadastroValidation.Dec(v.CubicM), v.Packages, v.Active);

    public async Task<VehicleView> GetVehicleAsync(Guid id, CancellationToken ct) =>
        ToView(await VisibleVehicles().AsNoTracking().SingleOrDefaultAsync(v => v.Id == id, ct) ?? throw Errors.NotFound());

    public Task<Saved<VehicleView>> PutVehicleAsync(Guid id, VehicleInput input, CancellationToken ct) =>
        kit.WithOptionalKeyAsync("frota.vehicle.put", id, input, () => PutVehicleCoreAsync(id, input, ct),
            () => GetVehicleAsync(id, ct), ct);

    private async Task<Saved<VehicleView>> PutVehicleCoreAsync(Guid id, VehicleInput input, CancellationToken ct)
    {
        var branchId = input.BranchId!.Value;
        var code = OrgValidation.Code("/code", input.Code);
        var kind = (input.Kind ?? "").Trim();
        if (!FleetRules.Kinds.Contains(kind))
            throw Errors.Field("/kind", "invalido", "Use walking, bicycle, motorcycle, car, van ou truck.");
        var plate = FleetRules.Plate("/plate", input.Plate, kind);
        var kg = CadastroValidation.PositiveDecimal("/kg", input.Kg, 3, 100_000m);
        var cubic = CadastroValidation.PositiveDecimal("/cubicM", input.CubicM, 6, 1_000m);
        var packages = CadastroValidation.IntRange("/packages", input.Packages, 1, 100_000);
        var active = input.Active!.Value;
        var reason = OrgValidation.OptionalText("/reason", input.Reason, 1000);
        var tenant = kit.Tenant;
        var branch = await db.Branches.AsNoTracking().Where(b => b.TenantId == tenant && b.Id == branchId).Select(b => new { b.Active })
            .SingleOrDefaultAsync(ct);
        if (branch is null || !kit.InScope(branchId))
            throw Errors.Field("/branchId", "fora_do_alcance", "Filial inexistente ou fora do seu alcance.");

        if (kit.CreateOnly)
        {
            kit.RequireCreateHeaders();
            await kit.EnsureNewIdAsync(db.Vehicles, id, ct);
            if (!branch.Active) throw Errors.Field("/branchId", "inativa", "Filial inativa.");
            await EnsureUniqueVehicleAsync(code, plate, null, ct);
            var v = new Vehicle
            {
                Id = id, TenantId = tenant, BranchId = branchId, Code = code, Kind = kind, Plate = plate, Kg = kg, CubicM = cubic,
                Packages = packages, Active = active,
            };
            db.Vehicles.Add(v);
            await kit.SaveAsync(ct, "Já existe veículo com este código ou placa.");
            audit.Record("frota.vehicle.create", "vehicle", id, VehicleSnapshot(v).Select(kv => new FieldChange(kv.Key, null, kv.Value)),
                reason, branchId: branchId);
            await db.SaveChangesAsync(ct);
            return new Saved<VehicleView>(ToView(v), true);
        }

        var vehicle = await VisibleVehicles().SingleOrDefaultAsync(v => v.Id == id, ct) ?? throw Errors.NotFound();
        kit.RequireMatch(vehicle.Version);
        var moving = vehicle.BranchId != branchId;
        if (moving)
        {
            if (!branch.Active) throw Errors.Field("/branchId", "inativa", "Filial de destino inativa.");
            if (await db.Availabilities.AsNoTracking().AnyAsync(a => a.TenantId == tenant && a.VehicleId == id, ct))
                throw Errors.Rule("Veículo com agenda registrada não pode mudar de filial; cadastre um novo recurso.");
        }
        if (vehicle.Active && !active)
        {
            var deps = new List<CadastroDependency>();
            foreach (var p in fleetProbes) deps.AddRange(await p.ForVehicleAsync(id, ct));
            if (deps.Count > 0)
                throw Errors.ActiveDependency("O veículo está reservado em rota ativa. Replaneje antes de inativar.", deps);
        }
        if (code != vehicle.Code || plate != vehicle.Plate) await EnsureUniqueVehicleAsync(code, plate, id, ct);
        var before = VehicleSnapshot(vehicle);
        vehicle.Code = code;
        vehicle.Kind = kind;
        vehicle.Plate = plate;
        vehicle.Kg = kg;
        vehicle.CubicM = cubic;
        vehicle.Packages = packages;
        vehicle.Active = active;
        var after = VehicleSnapshot(vehicle);
        after["branchId"] = branchId.ToString();
        var changes = AuditWriter.Diff(before, after).ToList();
        if (changes.Count == 0) return new Saved<VehicleView>(ToView(vehicle), false);
        if (moving)
        {
            // branch_id integra a chave alternativa (tenant, branch, id): alteração direta condicionada à versão.
            var n = await db.Vehicles.Where(v => v.Id == id && v.Version == vehicle.Version)
                .ExecuteUpdateAsync(s => s.SetProperty(v => v.BranchId, branchId), ct);
            if (n != 1) throw Errors.StaleVersion(vehicle.Version);
        }
        db.Entry(vehicle).Property(x => x.UpdatedAt).IsModified = true;
        await kit.SaveAsync(ct, "Já existe veículo com este código ou placa.");
        if (moving)
        {
            db.Entry(vehicle).State = EntityState.Detached;
            vehicle = await VisibleVehicles().AsNoTracking().SingleAsync(v => v.Id == id, ct);
        }
        audit.Record(moving ? "frota.vehicle.transfer" : ActiveAction("frota.vehicle", before["active"], active), "vehicle", id, changes,
            reason, branchId: branchId);
        await db.SaveChangesAsync(ct);
        return new Saved<VehicleView>(ToView(vehicle), false);
    }

    private async Task EnsureUniqueVehicleAsync(string code, string? plate, Guid? except, CancellationToken ct)
    {
        // Unicidade no tenant: a RLS limita a leitura às filiais do ator; a UNIQUE (tenant, code|plate) é a garantia final.
        var tenant = kit.Tenant;
        if (await db.Vehicles.AsNoTracking().AnyAsync(v => v.TenantId == tenant && v.Code == code && v.Id != except, ct))
            throw Errors.Duplicate("Já existe veículo com este código.");
        if (plate is not null &&
            await db.Vehicles.AsNoTracking().AnyAsync(v => v.TenantId == tenant && v.Plate == plate && v.Id != except, ct))
            throw Errors.Duplicate("Já existe veículo com esta placa.");
    }

    private static Dictionary<string, string?> VehicleSnapshot(Vehicle v) => new()
    {
        ["branchId"] = v.BranchId.ToString(), ["code"] = v.Code, ["kind"] = v.Kind, ["plate"] = v.Plate,
        ["kg"] = CadastroValidation.Dec(v.Kg), ["cubicM"] = CadastroValidation.Dec(v.CubicM), ["packages"] = v.Packages.ToString(),
        ["active"] = v.Active ? "true" : "false",
    };

    // ================================================================== disponibilidade

    private IQueryable<Availability> VisibleAvailability()
    {
        var tenant = kit.Tenant;
        var q = db.Availabilities.Where(a => a.TenantId == tenant);
        if (!kit.Global)
        {
            var ids = kit.Branches.ToList();
            q = q.Where(a => ids.Contains(a.BranchId));
        }
        return q;
    }

    private static readonly Dictionary<string, Expression<Func<Availability, object>>> AvailabilitySort = new()
    {
        ["startAt"] = a => a.StartAt, ["createdAt"] = a => a.CreatedAt,
    };

    public static AvailabilityView ToView(Availability a) => new(a.Id, a.Version, a.CreatedAt, a.UpdatedAt, a.BranchId, a.CourierId,
        a.VehicleId, a.StartAt, a.EndAt, a.Kind, a.Reason, a.Active);

    /// <summary>EP-05-04: janelas que interceptam o recorte local [from, to) no fuso de cada filial.</summary>
    public async Task<Page<AvailabilityView>> ListAvailabilityAsync(PageQuery page, Guid? branchId, DateOnly? from, DateOnly? to,
        Guid? resourceId, CancellationToken ct)
    {
        page.Validate(AvailabilitySort.Keys);
        if (page.Q is not null) throw Errors.Field("/query/q", "invalido", "A agenda não aceita busca textual.");
        var tenant = kit.Tenant;
        var branches = await db.Branches.AsNoTracking().Where(b => b.TenantId == tenant && (branchId == null || b.Id == branchId))
            .Select(b => new { b.Id, b.Timezone }).ToListAsync(ct);
        var anyZone = TimeZoneInfo.FindSystemTimeZoneById(branches.FirstOrDefault()?.Timezone ?? "America/Sao_Paulo");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(kit.Now, anyZone).DateTime);
        var (f, t) = CadastroKit.DateRange(from, to, today);

        var parts = branches.GroupBy(b => b.Timezone).Select(g =>
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(g.Key);
            var lo = BusinessCalendar.ToUtc(f, 0, zone);
            var hi = BusinessCalendar.ToUtc(t, 0, zone);
            var ids = g.Select(b => b.Id).ToList();
            Expression<Func<Availability, bool>> e = a => ids.Contains(a.BranchId) && a.StartAt < hi && a.EndAt > lo;
            return e;
        });
        var query = VisibleAvailability().AsNoTracking().Where(parts.OrElse());
        if (resourceId is { } r) query = query.Where(a => a.CourierId == r || a.VehicleId == r);
        return await query.ToPageAsync(page, AvailabilitySort, a => a.Id, a => new AvailabilityView(a.Id, a.Version, a.CreatedAt,
            a.UpdatedAt, a.BranchId, a.CourierId, a.VehicleId, a.StartAt, a.EndAt, a.Kind, a.Reason, a.Active), defaultSort: "startAt", ct: ct);
    }

    public async Task<AvailabilityView> GetAvailabilityAsync(Guid id, CancellationToken ct) =>
        ToView(await VisibleAvailability().AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw Errors.NotFound());

    public Task<Saved<AvailabilityView>> PutAvailabilityAsync(Guid id, AvailabilityInput input, CancellationToken ct) =>
        kit.WithOptionalKeyAsync("frota.availability.put", id, input, () => PutAvailabilityCoreAsync(id, input, ct),
            () => GetAvailabilityAsync(id, ct), ct);

    private async Task<Saved<AvailabilityView>> PutAvailabilityCoreAsync(Guid id, AvailabilityInput input, CancellationToken ct)
    {
        if ((input.CourierId is null) == (input.VehicleId is null))
            throw Errors.Field("/courierId", "recurso", "Informe exatamente um recurso: entregador ou veículo.");
        var branchId = input.BranchId!.Value;
        var start = input.StartAt!.Value.ToUniversalTime();
        var end = input.EndAt!.Value.ToUniversalTime();
        if (end <= start) throw Errors.Field("/endAt", "invalido", "O fim deve ser posterior ao início.");
        if (end - start > TimeSpan.FromDays(366)) throw Errors.Field("/endAt", "invalido", "Use intervalos de até 366 dias.");
        var kind = (input.Kind ?? "").Trim();
        if (kind is not ("available" or "blocked")) throw Errors.Field("/kind", "invalido", "Use available ou blocked.");
        var reason = OrgValidation.OptionalText("/reason", input.Reason, 1000);
        if (kind == "blocked" && reason is null) throw Errors.Field("/reason", "obrigatorio", "Informe o motivo do bloqueio.");
        var active = input.Active!.Value;
        var tenant = kit.Tenant;

        if (!kit.InScope(branchId) || !await db.Branches.AsNoTracking().AnyAsync(b => b.TenantId == tenant && b.Id == branchId, ct))
            throw Errors.Field("/branchId", "fora_do_alcance", "Filial inexistente ou fora do seu alcance.");
        if (input.CourierId is { } courierId &&
            !await db.CourierBranches.AsNoTracking().AnyAsync(cb => cb.TenantId == tenant && cb.CourierId == courierId && cb.BranchId == branchId, ct))
            throw Errors.Field("/courierId", "fora_da_filial", "Entregador inexistente ou não habilitado na filial.");
        if (input.VehicleId is { } vehicleId &&
            !await VisibleVehicles().AsNoTracking().AnyAsync(v => v.Id == vehicleId && v.BranchId == branchId, ct))
            throw Errors.Field("/vehicleId", "fora_da_filial", "Veículo inexistente ou de outra filial.");

        // RN-05-02: bloqueio que colide com rota ativa exige replanejamento antes de confirmar.
        async Task RequireNoRouteConflictAsync()
        {
            if (kind != "blocked" || !active) return;
            var deps = new List<CadastroDependency>();
            foreach (var p in routeProbes) deps.AddRange(await p.ConflictsAsync(input.CourierId, input.VehicleId, start, end, ct));
            if (deps.Count > 0)
                throw Errors.ActiveDependency("O bloqueio colide com rota publicada. Replaneje a rota antes de confirmar.", deps);
        }

        if (kit.CreateOnly)
        {
            kit.RequireCreateHeaders();
            await kit.EnsureNewIdAsync(db.Availabilities, id, ct);
            await RequireNoRouteConflictAsync();
            var a = new Availability
            {
                Id = id, TenantId = tenant, BranchId = branchId, CourierId = input.CourierId, VehicleId = input.VehicleId,
                StartAt = start, EndAt = end, Kind = kind, Reason = reason, Active = active,
            };
            db.Availabilities.Add(a);
            await kit.SaveAsync(ct);
            audit.Record("frota.availability.create", "availability", id,
                AvailabilitySnapshot(a).Select(kv => new FieldChange(kv.Key, null, kv.Value)), reason, branchId: branchId);
            await db.SaveChangesAsync(ct);
            return new Saved<AvailabilityView>(ToView(a), true);
        }

        var row = await VisibleAvailability().SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw Errors.NotFound();
        kit.RequireMatch(row.Version);
        if (row.BranchId != branchId || row.CourierId != input.CourierId || row.VehicleId != input.VehicleId)
            throw Errors.Field("/branchId", "imutavel", "Filial e recurso da janela não mudam; desative e cadastre outra.");
        var before = AvailabilitySnapshot(row);
        row.StartAt = start;
        row.EndAt = end;
        row.Kind = kind;
        row.Reason = reason;
        row.Active = active;
        var changes = AuditWriter.Diff(before, AvailabilitySnapshot(row)).ToList();
        if (changes.Count == 0) return new Saved<AvailabilityView>(ToView(row), false);
        await RequireNoRouteConflictAsync();
        await kit.SaveAsync(ct);
        audit.Record(before["active"] == "true" && !active ? "frota.availability.deactivate" : "frota.availability.update",
            "availability", id, changes, reason, branchId: branchId);
        await db.SaveChangesAsync(ct);
        return new Saved<AvailabilityView>(ToView(row), false);
    }

    private static Dictionary<string, string?> AvailabilitySnapshot(Availability a) => new()
    {
        ["courierId"] = a.CourierId?.ToString(), ["vehicleId"] = a.VehicleId?.ToString(),
        ["startAt"] = a.StartAt.UtcDateTime.ToString("O"), ["endAt"] = a.EndAt.UtcDateTime.ToString("O"), ["kind"] = a.Kind,
        ["reason"] = a.Reason, ["active"] = a.Active ? "true" : "false",
    };

    // ------------------------------------------------------------------ IFleetAvailability

    public async Task<AvailabilityCheck> CheckAsync(Guid? courierId, Guid? vehicleId, DateTimeOffset startAt, DateTimeOffset endAt,
        CancellationToken ct)
    {
        if ((courierId is null) == (vehicleId is null)) throw new ArgumentException("Informe exatamente um recurso.");
        var tenant = kit.Tenant;
        var active = courierId is { } c
            ? await db.Couriers.AsNoTracking().Where(x => x.TenantId == tenant && x.Id == c).Select(x => (bool?)x.Active).SingleOrDefaultAsync(ct)
            : await db.Vehicles.AsNoTracking().Where(x => x.TenantId == tenant && x.Id == vehicleId).Select(x => (bool?)x.Active).SingleOrDefaultAsync(ct);
        if (active is null) return new AvailabilityCheck(false, "inactive");
        var slots = await db.Availabilities.AsNoTracking()
            .Where(a => a.TenantId == tenant && a.Active && (courierId != null ? a.CourierId == courierId : a.VehicleId == vehicleId) &&
                        a.StartAt < endAt && a.EndAt > startAt)
            .Select(a => new FleetRules.Slot(a.StartAt, a.EndAt, a.Kind == "blocked")).ToListAsync(ct);
        var reason = FleetRules.Unavailability(active.Value, slots, startAt, endAt);
        return new AvailabilityCheck(reason is null, reason);
    }

    public async Task<IReadOnlyList<string>> CapacityViolationsAsync(Guid vehicleId, Load load, CancellationToken ct)
    {
        var v = await VisibleVehicles().AsNoTracking().SingleOrDefaultAsync(x => x.Id == vehicleId, ct) ?? throw Errors.NotFound();
        return FleetRules.CapacityViolations(new Load(v.Kg, v.CubicM, v.Packages), load);
    }
}

/// <summary>
/// Dependências de frota e cobertura ao inativar filial (RN-03-03): veículos e áreas ativos da filial. Registrado como
/// <see cref="IOrganizacaoDependencyProbe"/> do M03; devolve somente itens visíveis ao ator.
/// </summary>
public sealed class CadastrosBranchProbe(AppDbContext db, Infrastructure.Security.RequestContext rc) : IOrganizacaoDependencyProbe
{
    public async Task<IReadOnlyList<DependencyRef>> ForBranchAsync(Guid branchId, CancellationToken ct)
    {
        var tenant = rc.RequireTenant();
        var deps = new List<DependencyRef>();
        deps.AddRange(await db.Vehicles.AsNoTracking().Where(v => v.TenantId == tenant && v.BranchId == branchId && v.Active)
            .OrderBy(v => v.Code).Select(v => new DependencyRef("vehicle", v.Id, v.Code, 1)).ToListAsync(ct));
        var areas = await db.Areas.AsNoTracking().CountAsync(a => a.TenantId == tenant && a.BranchId == branchId && a.Active, ct);
        if (areas > 0) deps.Add(new DependencyRef("area", null, null, areas));
        return deps;
    }

    public Task<IReadOnlyList<DependencyRef>> ForDepotAsync(Guid depotId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<DependencyRef>>([]);
}
