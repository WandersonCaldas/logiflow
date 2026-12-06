using System.Linq.Expressions;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Notificacoes;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Api.Modules.Organizacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Roteirizacao;

/// <summary>Paradas resolvidas a partir de StopInput (entidades ainda não gravadas).</summary>
public sealed record ResolvedStops(List<Stop> Stops, List<StopVolume> Volumes);

/// <summary>
/// M14 · planejamento manual (EP-14-01..06, EP-14-10). Rascunho editável por PUT; validação sem mutação; publicação
/// reserva entregador, veículo, volumes e coletas no índice comum do PK-04 (exclusion constraint → 409
/// RECURSO_RESERVADO) e atribui as coletas da rota; despublicação controlada cancela o romaneio não liberado e libera
/// as reservas; arquivamento só de rascunho sem reserva.
/// </summary>
public sealed class RouteService(OpsKit kit, CadastroKit cadastro, RoutePlanner planner, IFleetReservations reservations, ManifestService manifests)
{
    private AppDbContext Db => kit.Db;
    public const int MaxStops = 300;

    private static readonly IReadOnlyDictionary<string, Expression<Func<Route, object>>> Sort = new Dictionary<string, Expression<Func<Route, object>>>
    {
        ["createdAt"] = r => r.CreatedAt, ["windowStart"] = r => r.WindowStart, ["status"] = r => r.Status, ["date"] = r => r.ServiceDate,
    };

    private IQueryable<Route> Visible()
    {
        var tenant = kit.Tenant;
        var q = Db.Set<Route>().Where(r => r.TenantId == tenant);
        if (!kit.Global)
        {
            var scope = kit.Branches.ToList();
            q = q.Where(r => scope.Contains(r.BranchId));
        }
        return q;
    }

    public async Task<Route> LoadAsync(Guid id, bool track, CancellationToken ct)
    {
        var q = Visible().Where(r => r.Id == id);
        return await (track ? q : q.AsNoTracking()).SingleOrDefaultAsync(ct) ?? throw Errors.NotFound();
    }

    // ================================================================== leitura

    /// <summary>EP-14-01.</summary>
    public async Task<Page<RouteView>> ListAsync(PageQuery page, Guid? branchId, DateOnly? date, string? status, Guid? courierId, CancellationToken ct)
    {
        page.Validate(Sort.Keys.ToList());
        var q = Visible().AsNoTracking();
        if (branchId is { } b) q = q.Where(r => r.BranchId == b);
        if (date is { } d) q = q.Where(r => r.ServiceDate == d);
        if (status is not null)
        {
            if (!RouteStates.All.Contains(status)) throw Errors.Field("/status", "invalido", "Status desconhecido.");
            q = q.Where(r => r.Status == status);
        }
        if (courierId is { } c) q = q.Where(r => r.CourierId == c);
        var result = await q.ToPageAsync(page, Sort, r => r.Id, r => r, ct: ct);
        var ids = result.Items.Select(r => r.Id).ToList();
        var active = await ActiveManifestsAsync(ids, ct);
        return new Page<RouteView>(result.Items.Select(r => ToView(r, active.TryGetValue(r.Id, out var m) ? m : null)).ToList(), result.PageNumber, result.PageSize, result.Total);
    }

    private async Task<Dictionary<Guid, Guid>> ActiveManifestsAsync(List<Guid> routeIds, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        return await Db.Set<Manifest>().AsNoTracking()
            .Where(m => m.TenantId == tenant && routeIds.Contains(m.RouteId) &&
                        (m.Status == ManifestStates.Draft || m.Status == ManifestStates.Closed || m.Status == ManifestStates.Executing))
            .ToDictionaryAsync(m => m.RouteId, m => m.Id, ct);
    }

    public async Task<IReadOnlyList<Guid>> IdsByOptimizationAsync(Guid optimizationId, CancellationToken ct) =>
        await Visible().AsNoTracking().Where(r => r.OptimizationId == optimizationId).OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).Select(r => r.Id).ToListAsync(ct);

    public async Task<List<RouteView>> ViewsAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var list = ids.ToList();
        var rows = await Visible().AsNoTracking().Where(r => list.Contains(r.Id)).ToListAsync(ct);
        var active = await ActiveManifestsAsync(list, ct);
        return rows.OrderBy(r => list.IndexOf(r.Id)).Select(r => ToView(r, active.TryGetValue(r.Id, out var m) ? m : null)).ToList();
    }

    public static RouteView ToView(Route r, Guid? manifestId) => new(r.Id, r.Version, r.CreatedAt, r.UpdatedAt, r.BranchId, r.StartDepotId, r.EndDepotId,
        r.CourierId, r.VehicleId, new WindowView(r.WindowStart, r.WindowEnd), r.Status, r.StopsCount, r.VolumeCount, r.TotalMinutes, r.ServiceDate,
        manifestId);

    /// <summary>EP-14-02.</summary>
    public async Task<RouteDetail> DetailAsync(Guid id, CancellationToken ct)
    {
        var r = await LoadAsync(id, false, ct);
        var d = await planner.LoadAsync(r, false, ct);
        var manifest = (await ActiveManifestsAsync([r.Id], ct)).GetValueOrDefault(r.Id);
        return ToDetail(d, manifest == Guid.Empty ? null : manifest);
    }

    public static RouteDetail ToDetail(PlanData d, Guid? manifestId)
    {
        var r = d.Route;
        var stops = d.Stops.OrderBy(s => s.Ordinal).Select(s => new RouteStopView(s.Id, s.Ordinal, s.Kind, s.TargetId,
            d.VolumeIdsOf(s.Id).Order().ToList(), new WindowView(s.WindowStart, s.WindowEnd), s.TravelMinutes, s.ServiceMinutes, s.Eta, s.Status,
            d.Label(s), s.Lat is { } la && s.Lng is { } lo ? new CoordinatesView(la, lo) : null,
            s.KmEstimate is { } km ? OpsKit.Dec(km) : null, s.ManualTravelMinutes is null)).ToList();
        return new RouteDetail(r.Id, r.Version, r.CreatedAt, r.UpdatedAt, r.BranchId, r.StartDepotId, r.EndDepotId, r.CourierId, r.VehicleId,
            new WindowView(r.WindowStart, r.WindowEnd), r.Status, r.StopsCount, r.VolumeCount, r.TotalMinutes, r.ServiceDate, manifestId,
            r.Breaks.OrderBy(b => b.StartAt).Select(b => new WindowView(b.StartAt, b.EndAt)).ToList(), r.ReturnTravelMinutes, r.PublishedAt,
            r.EngineVersion, stops, r.ManualReturnMinutes is null && r.StopsCount > 0, r.ReturnKmEstimate is { } rk ? OpsKit.Dec(rk) : null,
            OpsKit.Dec(r.PeakKg), RoutePlanner.Dec(r.PeakCubicM), r.PeakVolumes,
            new EstimateView(RoutePlanner.Dec(d.Settings.TravelFactor), RoutePlanner.Dec(d.Settings.TravelSpeedKmh), RouteSimulator.EngineVersion),
            r.StatusReason);
    }

    // ================================================================== gravação (EP-14-03)

    public Task<Saved<RouteDetail>> PutAsync(Guid id, RouteInput input, CancellationToken ct) =>
        cadastro.WithOptionalKeyAsync("roteirizacao.route.put", id, input, () => PutCoreAsync(id, input, ct), () => DetailAsync(id, ct), ct);

    private async Task<Saved<RouteDetail>> PutCoreAsync(Guid id, RouteInput input, CancellationToken ct)
    {
        Route r;
        var created = cadastro.CreateOnly;
        if (created)
        {
            cadastro.RequireCreateHeaders();
            await cadastro.EnsureNewIdAsync(Db.Set<Route>().Where(x => x.TenantId == kit.Tenant), id, ct);
            r = new Route { Id = id, TenantId = kit.Tenant };
        }
        else
        {
            r = await LoadAsync(id, true, ct);
            cadastro.RequireMatch(r.Version);
            if (r.Status != RouteStates.Draft)
                throw Errors.State("Somente rota em rascunho é editável. Despublique a rota antes de alterar (o romaneio será regenerado).");
            if (input.BranchId != r.BranchId) throw Errors.Field("/branchId", "imutavel", "A filial da rota não muda; crie outra rota.");
        }
        await kit.LockAsync("route:" + id, ct);
        await FillAsync(r, input, ct);
        if (!created)
        {
            var tenant = kit.Tenant;
            await Db.Set<StopVolume>().Where(v => v.TenantId == tenant && v.RouteId == id).ExecuteDeleteAsync(ct);
            await Db.Set<Stop>().Where(s => s.TenantId == tenant && s.RouteId == id).ExecuteDeleteAsync(ct);
        }
        var resolved = await ResolveStopsAsync(r, input.Stops ?? [], "/stops", ct);
        var d = await planner.BuildAsync(r, resolved.Stops, resolved.Volumes, true, ct);
        RoutePlanner.Apply(d, RoutePlanner.Simulate(d));
        if (created) Db.Add(r);
        else Db.Entry(r).Property(x => x.UpdatedAt).IsModified = true;
        Db.AddRange(resolved.Stops);
        Db.AddRange(resolved.Volumes);
        kit.Audit.Record(created ? "roteirizacao.create" : "roteirizacao.edit", "route", r.Id,
        [
            new FieldChange("courierId", null, r.CourierId.ToString()), new FieldChange("vehicleId", null, r.VehicleId.ToString()),
            new FieldChange("stops", null, resolved.Stops.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new FieldChange("window", null, $"{r.WindowStart:O}/{r.WindowEnd:O}"),
        ], branchId: r.BranchId);
        await kit.SaveAsync(ct, "Já existe parada com este identificador em outra rota.");
        return new Saved<RouteDetail>(await DetailAsync(id, ct), created);
    }

    /// <summary>Cabeçalho da rota (filial, depósitos, recursos, jornada e pausas) validado no escopo do ator.</summary>
    private async Task FillAsync(Route r, RouteInput input, CancellationToken ct)
    {
        var branchId = input.BranchId!.Value;
        var tenant = kit.Tenant;
        var branch = await Db.Branches.AsNoTracking().Where(b => b.TenantId == tenant && b.Id == branchId).Select(b => new { b.Active, b.Timezone })
            .SingleOrDefaultAsync(ct);
        if (branch is null || !kit.InScope(branchId)) throw Errors.Field("/branchId", "fora_do_alcance", "Filial inexistente ou fora do seu alcance.");
        if (!branch.Active && r.Version == 0) throw Errors.Field("/branchId", "inativa", "Filial inativa.");
        foreach (var (field, depotId) in new[] { ("/startDepotId", input.StartDepotId!.Value), ("/endDepotId", input.EndDepotId!.Value) })
            if (!await Db.Depots.AsNoTracking().AnyAsync(d => d.TenantId == tenant && d.Id == depotId && d.BranchId == branchId, ct))
                throw Errors.Field(field, "inexistente", "Depósito inexistente ou de outra filial.");
        var courierId = input.CourierId!.Value;
        if (!await Db.CourierBranches.AsNoTracking().AnyAsync(cb => cb.TenantId == tenant && cb.CourierId == courierId && cb.BranchId == branchId, ct))
            throw Errors.Field("/courierId", "inexistente", "Entregador inexistente ou não habilitado na filial.");
        var vehicleId = input.VehicleId!.Value;
        if (!await Db.Vehicles.AsNoTracking().AnyAsync(v => v.TenantId == tenant && v.Id == vehicleId && v.BranchId == branchId, ct))
            throw Errors.Field("/vehicleId", "inexistente", "Veículo inexistente ou de outra filial.");
        var (start, end) = Shift("/window", input.Window);
        var breaks = Breaks("/breaks", input.Breaks, start, end);
        RoutePlanner.RequireRange("/returnTravelMinutes", input.ReturnTravelMinutes, 0, 1440);

        r.BranchId = branchId;
        r.StartDepotId = input.StartDepotId.Value;
        r.EndDepotId = input.EndDepotId.Value;
        r.CourierId = courierId;
        r.VehicleId = vehicleId;
        r.WindowStart = start;
        r.WindowEnd = end;
        r.Breaks = breaks;
        r.ManualReturnMinutes = input.ReturnTravelMinutes;
        r.ServiceDate = RoutePlanner.LocalDate(start, branch.Timezone);
    }

    /// <summary>Jornada: início &lt; fim, até 24 h.</summary>
    public static (DateTimeOffset Start, DateTimeOffset End) Shift(string field, WindowInput? w)
    {
        if (w?.StartAt is not { } s || w.EndAt is not { } e) throw Errors.Field(field, "obrigatorio", "Informe início e fim da jornada.");
        if (e <= s) throw Errors.Field(field + "/endAt", "invalido", "O fim da jornada deve ser posterior ao início.");
        if (e - s > TimeSpan.FromHours(24)) throw Errors.Field(field + "/endAt", "invalido", "A jornada pode ter até 24 horas.");
        return (s, e);
    }

    /// <summary>Pausas dentro da jornada, sem sobreposição (até 10).</summary>
    public static List<RouteBreak> Breaks(string field, List<WindowInput>? input, DateTimeOffset start, DateTimeOffset end)
    {
        var list = input ?? [];
        if (list.Count > 10) throw Errors.Field(field, "limite", "Use até 10 pausas.");
        var result = new List<RouteBreak>();
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i]?.StartAt is not { } s || list[i].EndAt is not { } e) throw Errors.Field($"{field}/{i}", "obrigatorio", "Informe início e fim da pausa.");
            if (e <= s) throw Errors.Field($"{field}/{i}/endAt", "invalido", "O fim da pausa deve ser posterior ao início.");
            if (s < start || e > end) throw Errors.Field($"{field}/{i}", "fora_da_jornada", "A pausa precisa estar dentro da jornada.");
            if (result.Any(b => s < b.EndAt && e > b.StartAt)) throw Errors.Field($"{field}/{i}", "sobreposta", "As pausas não podem se sobrepor.");
            result.Add(new RouteBreak { StartAt = s, EndAt = e });
        }
        return result.OrderBy(b => b.StartAt).ToList();
    }

    /// <summary>
    /// Resolve StopInput[] (ordem do array = ordinal) em entidades: alvo do tipo na filial da rota, volumes da encomenda
    /// (vazio = todos os não finalizados), coordenadas (informadas ou do endereço do alvo) e durações.
    /// </summary>
    public async Task<ResolvedStops> ResolveStopsAsync(Route r, List<StopInput> inputs, string prefix, CancellationToken ct, bool optimizer = false)
    {
        if (inputs.Count > MaxStops && !optimizer) throw Errors.Field(prefix, "limite", $"Use até {MaxStops} paradas por rota.");
        var tenant = kit.Tenant;
        var ids = new HashSet<Guid>();
        for (var i = 0; i < inputs.Count; i++)
        {
            var s = inputs[i];
            if (s is null || s.Id is not { } sid || sid == Guid.Empty || !ids.Add(sid))
                throw Errors.Field($"{prefix}/{i}/id", "invalido", "Identificador da parada obrigatório e sem repetição.");
            var kind = (s.Kind ?? "").Trim();
            if (!StopKinds.All.Contains(kind) || (optimizer && kind == StopKinds.Return))
                throw Errors.Field($"{prefix}/{i}/kind", "invalido", optimizer ? "Use pickup ou delivery." : "Use pickup, delivery ou return.");
            if (s.TargetId is null) throw Errors.Field($"{prefix}/{i}/targetId", "obrigatorio", "Informe o alvo da parada.");
            if (s.Window?.StartAt is not { } ws || s.Window.EndAt is not { } we) throw Errors.Field($"{prefix}/{i}/window", "obrigatorio", "Informe a janela da parada.");
            if (we <= ws) throw Errors.Field($"{prefix}/{i}/window/endAt", "invalido", "O fim da janela deve ser posterior ao início.");
            if (s.ServiceMinutes is not { } sm || sm < 0 || sm > 1440) throw Errors.Field($"{prefix}/{i}/serviceMinutes", "invalido", "Informe de 0 a 1440 minutos.");
            RoutePlanner.RequireRange($"{prefix}/{i}/travelMinutes", s.TravelMinutes, 0, 1440);
            if (s.Coordinates is { } c && (c.Lat is not { } lat || c.Lng is not { } lng || lat is < -90 or > 90 || lng is < -180 or > 180 ||
                                           decimal.Round(lat, 6) != lat || decimal.Round(lng, 6) != lng))
                throw Errors.Field($"{prefix}/{i}/coordinates", "invalido", "Latitude entre -90 e 90 e longitude entre -180 e 180, até 6 casas.");
            if (kind != StopKinds.Delivery && s.VolumeIds is { Count: > 0 })
                throw Errors.Field($"{prefix}/{i}/volumeIds", "invalido", "Somente entregas levam volumes.");
        }
        if (!optimizer && r.Id != Guid.Empty)
        {
            var used = await Db.Set<Stop>().AsNoTracking().Where(s => s.TenantId == tenant && ids.Contains(s.Id) && s.RouteId != r.Id).Select(s => s.Id)
                .FirstOrDefaultAsync(ct);
            if (used != Guid.Empty)
                throw Errors.Field($"{prefix}/{inputs.FindIndex(x => x.Id == used)}/id", "em_uso", "Identificador de parada já usado em outra rota.");
        }

        var pickupIds = inputs.Where(s => s.Kind.Trim() == StopKinds.Pickup).Select(s => s.TargetId!.Value).ToList();
        var shipmentIds = inputs.Where(s => s.Kind.Trim() == StopKinds.Delivery).Select(s => s.TargetId!.Value).ToList();
        var depotIds = inputs.Where(s => s.Kind.Trim() == StopKinds.Return).Select(s => s.TargetId!.Value).ToList();
        var pickups = await Db.Set<Pickup>().AsNoTracking().Where(p => p.TenantId == tenant && pickupIds.Contains(p.Id) && p.BranchId == r.BranchId)
            .ToDictionaryAsync(p => p.Id, ct);
        var shipments = await Db.Set<Shipment>().AsNoTracking().Where(s => s.TenantId == tenant && shipmentIds.Contains(s.Id) && s.BranchId == r.BranchId)
            .ToDictionaryAsync(s => s.Id, ct);
        var depots = await Db.Depots.AsNoTracking().Where(d => d.TenantId == tenant && depotIds.Contains(d.Id) && d.BranchId == r.BranchId)
            .ToDictionaryAsync(d => d.Id, ct);
        var volumes = (await Db.Set<Volume>().AsNoTracking().Where(v => v.TenantId == tenant && shipmentIds.Contains(v.ShipmentId)).ToListAsync(ct))
            .GroupBy(v => v.ShipmentId).ToDictionary(g => g.Key, g => g.OrderBy(v => v.Ordinal).ToList());

        var stops = new List<Stop>();
        var stopVolumes = new List<StopVolume>();
        var seenTargets = new HashSet<Guid>();
        var seenVolumes = new HashSet<Guid>();
        for (var i = 0; i < inputs.Count; i++)
        {
            var s = inputs[i];
            var kind = s.Kind.Trim();
            var target = s.TargetId!.Value;
            var f = $"{prefix}/{i}";
            var stop = new Stop
            {
                Id = s.Id!.Value, TenantId = tenant, BranchId = r.BranchId, RouteId = r.Id, Ordinal = i + 1, Kind = kind,
                WindowStart = s.Window.StartAt!.Value, WindowEnd = s.Window.EndAt!.Value, ManualTravelMinutes = optimizer ? null : s.TravelMinutes,
                ServiceMinutes = s.ServiceMinutes!.Value, Status = StopStates.Planned,
            };
            Address? address = null;
            switch (kind)
            {
                case StopKinds.Pickup:
                    if (!pickups.TryGetValue(target, out var p)) throw Errors.Field(f + "/targetId", "inexistente", "Coleta inexistente ou de outra filial.");
                    if (!seenTargets.Add(target)) throw Errors.Field(f + "/targetId", "repetido", "A coleta já está em outra parada da rota.");
                    stop.PickupId = target;
                    stop.ClientId = p.ClientId;
                    address = p.OriginAddress;
                    break;
                case StopKinds.Delivery:
                    if (!shipments.TryGetValue(target, out var sh)) throw Errors.Field(f + "/targetId", "inexistente", "Encomenda inexistente ou de outra filial.");
                    stop.ShipmentId = target;
                    stop.ClientId = sh.ClientId;
                    address = sh.DestinationAddress;
                    var all = volumes.GetValueOrDefault(target, []);
                    var chosen = s.VolumeIds is { Count: > 0 }
                        ? s.VolumeIds.Distinct().Select(v => all.FirstOrDefault(x => x.Id == v)
                                                                ?? throw Errors.Field(f + "/volumeIds", "inexistente", "Volume inexistente nesta encomenda.")).ToList()
                        : all.Where(v => !VolumeStates.Terminal(v.State)).ToList();
                    foreach (var v in chosen)
                    {
                        if (!seenVolumes.Add(v.Id)) throw Errors.Field(f + "/volumeIds", "repetido", $"O volume {v.Code} já está em outra parada da rota.");
                        stopVolumes.Add(new StopVolume
                        {
                            Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = r.BranchId, ClientId = sh.ClientId, RouteId = r.Id, StopId = stop.Id,
                            ShipmentId = sh.Id, VolumeId = v.Id,
                        });
                    }
                    break;
                default:
                    if (!depots.TryGetValue(target, out var d)) throw Errors.Field(f + "/targetId", "inexistente", "Depósito inexistente ou de outra filial.");
                    stop.DepotId = target;
                    address = d.Address;
                    break;
            }
            if (s.Coordinates is { } c)
            {
                stop.Lat = c.Lat;
                stop.Lng = c.Lng;
            }
            else if (address is { Lat: not null, Lng: not null })
            {
                stop.Lat = address.Lat;
                stop.Lng = address.Lng;
            }
            stops.Add(stop);
        }
        return new ResolvedStops(stops, stopVolumes);
    }

    /// <summary>Cria um rascunho a partir de uma proposta aplicada (EP-14-09), sem cabeçalhos HTTP.</summary>
    public async Task<Route> CreateDraftAsync(Guid id, RouteInput input, Guid optimizationId, CancellationToken ct)
    {
        var r = new Route { Id = id, TenantId = kit.Tenant, OptimizationId = optimizationId };
        await FillAsync(r, input, ct);
        var resolved = await ResolveStopsAsync(r, input.Stops ?? [], "/stops", ct);
        var d = await planner.BuildAsync(r, resolved.Stops, resolved.Volumes, true, ct);
        RoutePlanner.Apply(d, RoutePlanner.Simulate(d));
        Db.Add(r);
        Db.AddRange(resolved.Stops);
        Db.AddRange(resolved.Volumes);
        kit.Audit.Record("roteirizacao.create", "route", r.Id,
            [new FieldChange("optimizationId", null, optimizationId.ToString()), new FieldChange("stops", null, resolved.Stops.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))],
            branchId: r.BranchId);
        return r;
    }

    // ================================================================== validação e publicação

    /// <summary>EP-14-04 · sem mutação.</summary>
    public async Task<RouteValidation> ValidateAsync(Guid id, CancellationToken ct)
    {
        var r = await LoadAsync(id, false, ct);
        var d = await planner.LoadAsync(r, false, ct);
        var sim = RoutePlanner.Simulate(d);
        return RoutePlanner.ToValidation(await planner.ValidateAsync(d, sim, ct), sim);
    }

    /// <summary>EP-14-05 · RN-14-01/02: validação completa, reservas exclusivas e atribuição das coletas no mesmo commit.</summary>
    public async Task<Route> PublishAsync(Guid id, long expectedVersion, CancellationToken ct)
    {
        await kit.LockAsync("route:" + id, ct);
        var r = await LoadAsync(id, true, ct);
        OpsKit.RequireVersion(r.Version, expectedVersion);
        if (r.Status != RouteStates.Draft) throw Errors.State("Somente rota em rascunho pode ser publicada.");
        var d = await planner.LoadAsync(r, true, ct);
        var sim = RoutePlanner.Simulate(d);
        var errors = await planner.ValidateAsync(d, sim, ct);
        // Recurso ou item já reservado por outro originador no intervalo: conflito (409), como a exclusion constraint.
        var reserved = errors.Where(e => e.Code == "reservado").ToList();
        if (reserved.Count > 0)
            throw new ProblemException(409, "RECURSO_RESERVADO", "Recurso ou item já reservado em intervalo sobreposto. Escolha outro recurso ou janela.", reserved);
        if (errors.Count > 0) throw new ProblemException(422, "REGRA_VIOLADA", "A rota não é viável. Corrija os itens apontados antes de publicar.", errors);
        RoutePlanner.Apply(d, sim);

        await reservations.ReserveAsync(new FleetReservationRequest(r.BranchId, r.Id, null, null,
            [new ReservedResource("courier", r.CourierId), new ReservedResource("vehicle", r.VehicleId)], r.WindowStart, r.WindowEnd), ct);
        var items = d.StopVolumes.Select(v => (v.ClientId, Res: new ReservedResource("volume", v.VolumeId)))
            .Concat(d.Stops.Where(s => s.PickupId != null).Select(s => (ClientId: s.ClientId!.Value, Res: new ReservedResource("pickup", s.PickupId!.Value))));
        foreach (var g in items.GroupBy(x => x.ClientId).OrderBy(g => g.Key))
            await reservations.ReserveAsync(new FleetReservationRequest(r.BranchId, r.Id, null, g.Key, g.Select(x => x.Res).ToList(), r.WindowStart, r.WindowEnd), ct);

        var now = kit.Now;
        foreach (var s in d.Stops.Where(s => s.PickupId != null))
        {
            var p = d.Pickups[s.PickupId!.Value];
            if (p.Status != PickupStates.Scheduled) continue;
            p.Status = PickupStates.Assigned;
            p.CourierId = r.CourierId;
            p.VehicleId = r.VehicleId;
            p.UpdatedAt = now;
            kit.AppendPickupEvent(p, "pickup.assigned", now, $"Coleta incluída na rota publicada (parada {s.Ordinal}).",
                [new FieldChangeView("courierId", null, r.CourierId.ToString()), new FieldChangeView("routeId", null, r.Id.ToString())],
                new OpsKit.PublicData("Coleta em preparação", null, p.OriginAddress.Municipality), r.Id);
        }
        r.Status = RouteStates.Published;
        r.PublishedAt = now;
        r.StatusReason = null;
        kit.Audit.Record("roteirizacao.publish", "route", r.Id,
        [
            new FieldChange("status", RouteStates.Draft, RouteStates.Published),
            new FieldChange("reservations", null, $"courier,vehicle,{d.StopVolumes.Count} volume(s),{d.Stops.Count(s => s.PickupId != null)} coleta(s)"),
        ], branchId: r.BranchId);
        await kit.SaveAsync(ct);
        return r;
    }

    /// <summary>
    /// EP-14-06 · despublicação controlada pré-saída (RN-14-01, guardas M15): romaneio ativo não liberado é cancelado
    /// (expedições abertas invalidadas pelo PK-07), reservas liberadas e coletas devolvidas ao agendamento.
    /// </summary>
    public async Task<Route> UnpublishAsync(Guid id, long expectedVersion, RouteReasonInput input, CancellationToken ct)
    {
        var reason = OrgValidation.Text("/reason", input.Reason, 1000);
        await kit.LockAsync("route:" + id, ct);
        var r = await LoadAsync(id, true, ct);
        OpsKit.RequireVersion(r.Version, expectedVersion);
        if (r.Status == RouteStates.Executing)
            throw Errors.State("A rota já saiu do depósito. Remanescentes seguem o encerramento do romaneio e as ocorrências de entrega.");
        if (r.Status != RouteStates.Published) throw Errors.State("Somente rota publicada pode ser despublicada.");
        await manifests.CancelForRouteAsync(r, reason, ct);
        await reservations.ReleaseAsync(null, r.Id, "Despublicação da rota", ct);

        var tenant = kit.Tenant;
        var pickupIds = await Db.Set<Stop>().Where(s => s.TenantId == tenant && s.RouteId == r.Id && s.PickupId != null).Select(s => s.PickupId!.Value)
            .ToListAsync(ct);
        var pickups = await Db.Set<Pickup>().Where(p => p.TenantId == tenant && pickupIds.Contains(p.Id)).ToListAsync(ct);
        var now = kit.Now;
        foreach (var p in pickups.Where(p => p.Status == PickupStates.Assigned && p.CourierId == r.CourierId))
        {
            p.Status = PickupStates.Scheduled;
            p.CourierId = null;
            p.VehicleId = null;
            p.UpdatedAt = now;
            kit.AppendPickupEvent(p, "pickup.unassigned", now, "Rota despublicada: a coleta volta ao agendamento.",
                [new FieldChangeView("routeId", r.Id.ToString(), null)], null, r.Id);
        }
        r.Status = RouteStates.Draft;
        r.PublishedAt = null;
        r.StatusReason = reason;
        kit.Audit.Record("roteirizacao.unpublish", "route", r.Id, [new FieldChange("status", RouteStates.Published, RouteStates.Draft)], reason,
            branchId: r.BranchId);
        await kit.SaveAsync(ct);
        return r;
    }

    /// <summary>EP-14-10 · arquivar só rascunho sem reserva (estado cancelada, versão preservada).</summary>
    public async Task<Route> ArchiveAsync(Guid id, long expectedVersion, RouteReasonInput input, CancellationToken ct)
    {
        var reason = OrgValidation.Text("/reason", input.Reason, 1000);
        await kit.LockAsync("route:" + id, ct);
        var r = await LoadAsync(id, true, ct);
        OpsKit.RequireVersion(r.Version, expectedVersion);
        if (r.Status != RouteStates.Draft) throw Errors.State("Somente rota em rascunho pode ser arquivada. Despublique antes.");
        var tenant = kit.Tenant;
        if (await Db.Set<RouteReservation>().AnyAsync(x => x.TenantId == tenant && x.RouteId == r.Id && x.Active, ct))
            throw Errors.State("A rota ainda tem reservas ativas.");
        r.Status = RouteStates.Canceled;
        r.CanceledAt = kit.Now;
        r.StatusReason = reason;
        kit.Audit.Record("roteirizacao.archive", "route", r.Id, [new FieldChange("status", RouteStates.Draft, RouteStates.Canceled)], reason,
            branchId: r.BranchId);
        await kit.SaveAsync(ct);
        return r;
    }
}
