using System.Globalization;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Api.Modules.Organizacao.Data;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Roteirizacao;

/// <summary>Dados carregados de uma rota (persistida ou em gravação) para simulação, validação, rótulos e snapshot.</summary>
public sealed class PlanData
{
    public required Route Route { get; init; }
    public required List<Stop> Stops { get; init; }
    public required List<StopVolume> StopVolumes { get; init; }
    public required Dictionary<Guid, Pickup> Pickups { get; init; }
    public required Dictionary<Guid, Shipment> Shipments { get; init; }
    public required Dictionary<Guid, Volume> Volumes { get; init; }
    public required Dictionary<Guid, Depot> Depots { get; init; }
    /// <summary>Encomendas ativas vinculadas a cada coleta (carga da coleta e precedência).</summary>
    public required Dictionary<Guid, List<Guid>> PickupShipments { get; init; }
    public required Courier? Courier { get; init; }
    public required Vehicle? Vehicle { get; init; }
    public required SettingsSnapshot Settings { get; init; }
    public required string Timezone { get; init; }
    public required PlanResource Resource { get; init; }
    public required List<PlanStop> PlanStops { get; init; }

    public TravelSettings Travel => new(Settings.TravelFactor, Settings.TravelSpeedKmh);

    public IEnumerable<Guid> VolumeIdsOf(Guid stopId) => StopVolumes.Where(v => v.StopId == stopId).Select(v => v.VolumeId);

    public string Label(Stop s) => s.Kind switch
    {
        StopKinds.Pickup when Pickups.TryGetValue(s.PickupId!.Value, out var p) => $"Coleta {p.Ref} · {p.OriginAddress.Municipality}",
        StopKinds.Delivery when Shipments.TryGetValue(s.ShipmentId!.Value, out var sh) => $"{sh.TrackingCode} · {sh.DestinationAddress.Municipality}",
        StopKinds.Return when Depots.TryGetValue(s.DepotId!.Value, out var d) => $"Retorno {d.Code} · {d.Name}",
        _ => s.TargetId.ToString()[..8],
    };
}

/// <summary>
/// Carrega o contexto escopado de uma rota e aplica o simulador puro (<see cref="RouteSimulator"/>) — mesma regra para
/// gravação, validação, publicação, fechamento de romaneio e proposta automática.
/// </summary>
public sealed class RoutePlanner(OpsKit kit, IOperationalSettings settings, IFleetAvailability fleet)
{
    private AppDbContext Db => kit.Db;

    public static Cargo LoadOf(IEnumerable<Volume> volumes) => volumes.Aggregate(Cargo.Zero,
        (acc, v) => acc + new Cargo(v.WeightKg, Math.Round(v.LengthCm * v.WidthCm * v.HeightCm / 1_000_000m, 6), 1));

    public static GeoPoint? Point(decimal? lat, decimal? lng) => lat is { } a && lng is { } b ? new GeoPoint((double)a, (double)b) : null;

    public static GeoPoint? Point(Address a) => Point(a.Lat, a.Lng);

    /// <summary>Linha de endereço do romaneio: logradouro · bairro · município/UF · CEP (as duas últimas partes são regionais).</summary>
    public static string AddressLine(Address a) =>
        $"{a.Street}, {a.Number}{(a.Complement is null ? "" : " " + a.Complement)} · {a.District} · {a.Municipality}/{a.Uf} · CEP {a.Cep}";

    public static string Dec(decimal v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    public static TimeZoneInfo Zone(string id) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(id, out var z) ? z : TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    public async Task<string> TimezoneAsync(Guid branchId, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        return await Db.Branches.AsNoTracking().Where(b => b.TenantId == tenant && b.Id == branchId).Select(b => b.Timezone).SingleAsync(ct);
    }

    /// <summary>Carrega a rota persistida com paradas e volumes (rastreados quando <paramref name="track"/>).</summary>
    public async Task<PlanData> LoadAsync(Route r, bool track, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var stopsQ = Db.Set<Stop>().Where(s => s.TenantId == tenant && s.RouteId == r.Id);
        var volsQ = Db.Set<StopVolume>().Where(v => v.TenantId == tenant && v.RouteId == r.Id);
        if (!track)
        {
            stopsQ = stopsQ.AsNoTracking();
            volsQ = volsQ.AsNoTracking();
        }
        var stops = await stopsQ.OrderBy(s => s.Ordinal).ToListAsync(ct);
        var vols = await volsQ.ToListAsync(ct);
        return await BuildAsync(r, stops, vols, track, ct);
    }

    /// <summary>Monta o contexto para paradas ainda não gravadas (ou já carregadas).</summary>
    public async Task<PlanData> BuildAsync(Route r, List<Stop> stops, List<StopVolume> stopVolumes, bool track, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var pickupIds = stops.Where(s => s.PickupId != null).Select(s => s.PickupId!.Value).Distinct().ToList();
        var pickupsQ = Db.Set<Pickup>().Where(p => p.TenantId == tenant && pickupIds.Contains(p.Id));
        var pickups = await (track ? pickupsQ : pickupsQ.AsNoTracking()).ToDictionaryAsync(p => p.Id, ct);
        var links = await Db.Set<PickupShipment>().AsNoTracking()
            .Where(x => x.TenantId == tenant && x.Active && pickupIds.Contains(x.PickupId)).Select(x => new { x.PickupId, x.ShipmentId }).ToListAsync(ct);
        var pickupShipments = links.GroupBy(x => x.PickupId).ToDictionary(g => g.Key, g => g.Select(x => x.ShipmentId).ToList());

        var shipmentIds = stops.Where(s => s.ShipmentId != null).Select(s => s.ShipmentId!.Value)
            .Concat(links.Select(l => l.ShipmentId)).Distinct().ToList();
        var shipments = await Db.Set<Shipment>().AsNoTracking().Where(s => s.TenantId == tenant && shipmentIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var volumeIds = stopVolumes.Select(v => v.VolumeId).ToList();
        var linkedShipments = links.Select(l => l.ShipmentId).Distinct().ToList();
        var volumes = await Db.Set<Volume>().AsNoTracking()
            .Where(v => v.TenantId == tenant && (volumeIds.Contains(v.Id) || linkedShipments.Contains(v.ShipmentId))).ToDictionaryAsync(v => v.Id, ct);

        var depotIds = stops.Where(s => s.DepotId != null).Select(s => s.DepotId!.Value).Append(r.StartDepotId).Append(r.EndDepotId).Distinct().ToList();
        var depots = await Db.Depots.AsNoTracking().Where(d => d.TenantId == tenant && depotIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, ct);
        var courier = await Db.Couriers.AsNoTracking().SingleOrDefaultAsync(c => c.TenantId == tenant && c.Id == r.CourierId, ct);
        var vehicle = await Db.Vehicles.AsNoTracking().SingleOrDefaultAsync(v => v.TenantId == tenant && v.Id == r.VehicleId, ct);
        var snapshot = await settings.ResolveAsync(r.WindowStart, ct);
        var tz = await TimezoneAsync(r.BranchId, ct);

        var resource = new PlanResource(r.CourierId, r.VehicleId, r.StartDepotId, r.EndDepotId,
            depots.TryGetValue(r.StartDepotId, out var sd) ? Point(sd.Address) : null,
            depots.TryGetValue(r.EndDepotId, out var ed) ? Point(ed.Address) : null,
            r.WindowStart, r.WindowEnd, r.Breaks.Select(b => new TimeSlot(b.StartAt, b.EndAt)).ToList(), r.ManualReturnMinutes,
            vehicle is null ? new Cargo(decimal.MaxValue, decimal.MaxValue, int.MaxValue) : new Cargo(vehicle.Kg, vehicle.CubicM, vehicle.Packages));

        // Precedência: entrega cuja encomenda é recolhida por uma coleta desta rota.
        var pickupOfShipment = new Dictionary<Guid, Guid>();
        foreach (var s in stops.Where(s => s.Kind == StopKinds.Pickup))
            foreach (var sh in pickupShipments.GetValueOrDefault(s.PickupId!.Value, []))
                pickupOfShipment.TryAdd(sh, s.Id);

        var planStops = new List<PlanStop>(stops.Count);
        foreach (var s in stops)
        {
            Cargo load;
            Guid? pred = null;
            switch (s.Kind)
            {
                case StopKinds.Pickup:
                    var linked = pickupShipments.GetValueOrDefault(s.PickupId!.Value, []);
                    load = linked.Count > 0
                        ? LoadOf(volumes.Values.Where(v => linked.Contains(v.ShipmentId)))
                        : new Cargo(0, 0, pickups.TryGetValue(s.PickupId.Value, out var p) ? p.ExpectedVolumes : 0);
                    break;
                case StopKinds.Delivery:
                    var mine = stopVolumes.Where(v => v.StopId == s.Id).Select(v => v.VolumeId).ToHashSet();
                    load = LoadOf(volumes.Values.Where(v => mine.Contains(v.Id)));
                    if (pickupOfShipment.TryGetValue(s.ShipmentId!.Value, out var ps)) pred = ps;
                    break;
                default:
                    load = Cargo.Zero;
                    break;
            }
            planStops.Add(new PlanStop(s.Id, s.Kind, s.WindowStart, s.WindowEnd, Point(s.Lat, s.Lng), s.ManualTravelMinutes, s.ServiceMinutes, load, pred));
        }

        return new PlanData
        {
            Route = r, Stops = stops, StopVolumes = stopVolumes, Pickups = pickups, Shipments = shipments, Volumes = volumes, Depots = depots,
            PickupShipments = pickupShipments, Courier = courier, Vehicle = vehicle, Settings = snapshot, Timezone = tz, Resource = resource,
            PlanStops = planStops,
        };
    }

    public static Simulation Simulate(PlanData d) => RouteSimulator.Simulate(d.Resource, d.PlanStops, d.Travel);

    /// <summary>Grava tempos estimados, ETA e totais na rota e nas paradas (rascunho).</summary>
    public static void Apply(PlanData d, Simulation sim)
    {
        for (var i = 0; i < d.Stops.Count; i++)
        {
            var s = d.Stops[i];
            var t = sim.Stops[i];
            s.TravelMinutes = t.TravelMinutes;
            s.KmEstimate = t.Km;
            s.Eta = t.Eta;
        }
        var r = d.Route;
        r.ReturnTravelMinutes = sim.ReturnMinutes;
        r.ReturnKmEstimate = sim.ReturnKm;
        r.TotalMinutes = sim.TotalMinutes;
        r.StopsCount = d.Stops.Count;
        r.VolumeCount = d.StopVolumes.Count;
        r.PeakKg = sim.Peak.Kg;
        r.PeakCubicM = sim.Peak.CubicM;
        r.PeakVolumes = sim.Peak.Count;
        r.EngineVersion = RouteSimulator.EngineVersion;
    }

    /// <summary>
    /// Validação completa (EP-14-04/05, RN-14-01/02): recursos ativos e disponíveis, reservas de terceiros, estado dos
    /// alvos e volumes, e as violações do simulador (janela, jornada, pausas, precedência, deslocamento sem estimativa).
    /// Capacidade conferida pelo contrato de frota do PK-03 (pico cumulativo da rota).
    /// </summary>
    public async Task<List<FieldError>> ValidateAsync(PlanData d, Simulation sim, CancellationToken ct)
    {
        var r = d.Route;
        var tenant = kit.Tenant;
        var errors = new List<FieldError>();
        if (d.Stops.Count == 0) errors.Add(new FieldError("/stops", "obrigatorio", "Inclua ao menos uma parada."));
        if (r.WindowEnd <= kit.Now) errors.Add(new FieldError("/window/endAt", "passado", "A jornada já terminou."));

        if (d.Courier is null || !d.Courier.Active) errors.Add(new FieldError("/courierId", "inactive", "Entregador inativo."));
        else if (!await Db.CourierBranches.AsNoTracking().AnyAsync(cb => cb.TenantId == tenant && cb.CourierId == r.CourierId && cb.BranchId == r.BranchId, ct))
            errors.Add(new FieldError("/courierId", "nao_habilitado", "Entregador não habilitado na filial da rota."));
        else if (await fleet.CheckAsync(r.CourierId, null, r.WindowStart, r.WindowEnd, ct) is { Available: false } ca)
            errors.Add(new FieldError("/courierId", ca.Reason ?? "indisponivel", AvailabilityText(ca.Reason)));
        if (d.Vehicle is null || !d.Vehicle.Active) errors.Add(new FieldError("/vehicleId", "inactive", "Veículo inativo."));
        else if (await fleet.CheckAsync(null, r.VehicleId, r.WindowStart, r.WindowEnd, ct) is { Available: false } va)
            errors.Add(new FieldError("/vehicleId", va.Reason ?? "indisponivel", AvailabilityText(va.Reason)));
        foreach (var (field, depotId) in new[] { ("/startDepotId", r.StartDepotId), ("/endDepotId", r.EndDepotId) })
            if (!d.Depots.TryGetValue(depotId, out var dep) || !dep.Active) errors.Add(new FieldError(field, "inactive", "Depósito inativo."));

        // Reservas de frota de outros originadores (rota ou coleta) no mesmo intervalo.
        var fleetConflicts = await Db.Set<RouteReservation>().AsNoTracking()
            .Where(x => x.TenantId == tenant && x.Active && (x.RouteId == null || x.RouteId != r.Id) &&
                        ((x.ResourceKind == "courier" && x.ResourceId == r.CourierId) || (x.ResourceKind == "vehicle" && x.ResourceId == r.VehicleId)) &&
                        x.RangeStart < r.WindowEnd && x.RangeEnd > r.WindowStart)
            .Select(x => x.ResourceKind).Distinct().ToListAsync(ct);
        foreach (var kind in fleetConflicts)
            errors.Add(new FieldError(kind == "courier" ? "/courierId" : "/vehicleId", "reservado",
                kind == "courier" ? "O entregador já está reservado em intervalo sobreposto." : "O veículo já está reservado em intervalo sobreposto."));

        var itemIds = d.StopVolumes.Select(v => v.VolumeId).Concat(d.Stops.Where(s => s.PickupId != null).Select(s => s.PickupId!.Value)).ToList();
        var reservedItems = (await Db.Set<RouteReservation>().AsNoTracking()
            .Where(x => x.TenantId == tenant && x.Active && (x.RouteId == null || x.RouteId != r.Id) && itemIds.Contains(x.ResourceId) &&
                        (x.ResourceKind == "volume" || x.ResourceKind == "pickup"))
            .Select(x => x.ResourceId).ToListAsync(ct)).ToHashSet();

        var executing = r.Status == RouteStates.Executing;
        for (var i = 0; i < d.Stops.Count; i++)
        {
            var s = d.Stops[i];
            var f = $"/stops/{i}";
            switch (s.Kind)
            {
                case StopKinds.Pickup:
                    var p = d.Pickups.GetValueOrDefault(s.PickupId!.Value);
                    var ownAssigned = p is not null && p.Status == PickupStates.Assigned && r.Status != RouteStates.Draft && p.CourierId == r.CourierId;
                    if (p is null || !(p.Status == PickupStates.Scheduled || ownAssigned || (executing && p.Status is PickupStates.Collected or PickupStates.Failed)))
                        errors.Add(new FieldError(f + "/targetId", "estado", $"Parada {i + 1}: somente coleta agendada (sem atribuição manual) entra na rota."));
                    if (reservedItems.Contains(s.PickupId.Value))
                        errors.Add(new FieldError(f + "/targetId", "reservado", $"Parada {i + 1}: a coleta já está em outro planejamento ativo."));
                    break;
                case StopKinds.Delivery:
                    var sh = d.Shipments.GetValueOrDefault(s.ShipmentId!.Value);
                    if (sh is null || sh.AcceptedAt is null || sh.CanceledAt is not null)
                        errors.Add(new FieldError(f + "/targetId", "estado", $"Parada {i + 1}: somente encomenda aceita e não cancelada entra na rota."));
                    var vids = d.VolumeIdsOf(s.Id).ToList();
                    if (vids.Count == 0) errors.Add(new FieldError(f + "/volumeIds", "obrigatorio", $"Parada {i + 1}: a entrega não tem volumes a levar."));
                    foreach (var vid in vids)
                    {
                        if (!d.Volumes.TryGetValue(vid, out var v)) continue;
                        if (VolumeStates.Terminal(v.State) || (v.State == VolumeStates.WithCourier && !executing))
                        {
                            errors.Add(new FieldError(f + "/volumeIds", "estado", $"Parada {i + 1}: o volume {v.Code} não está disponível para expedição."));
                            break;
                        }
                    }
                    if (vids.Any(reservedItems.Contains))
                        errors.Add(new FieldError(f + "/volumeIds", "reservado", $"Parada {i + 1}: há volume já reservado em outro planejamento ativo."));
                    break;
                case StopKinds.Return:
                    if (!d.Depots.TryGetValue(s.DepotId!.Value, out var dep) || !dep.Active)
                        errors.Add(new FieldError(f + "/targetId", "inactive", $"Parada {i + 1}: depósito de retorno inativo."));
                    break;
            }
        }

        foreach (var v in sim.Violations.Where(v => v.Code != RoutingCodes.Capacity)) errors.Add(new FieldError(v.Field, v.Code, v.Message));
        if (d.Vehicle is not null)
            foreach (var limit in await fleet.CapacityViolationsAsync(r.VehicleId, new Load(sim.Peak.Kg, sim.Peak.CubicM, sim.Peak.Count), ct))
                errors.Add(new FieldError("/vehicleId", RoutingCodes.Capacity, $"A carga acumulada da rota excede o limite do veículo ({limit})."));
        return errors;
    }

    public static string AvailabilityText(string? reason) => reason switch
    {
        "inactive" => "Recurso inativo.",
        "blocked" => "Recurso bloqueado no intervalo da jornada.",
        "no-window" => "Recurso sem janela de disponibilidade cadastrada.",
        "outside-window" => "A jornada fica fora da janela de disponibilidade do recurso.",
        _ => "Recurso indisponível no intervalo.",
    };

    public static RouteValidation ToValidation(List<FieldError> errors, Simulation sim) =>
        new(errors.Count == 0, errors, sim.TotalMinutes, OpsKit.Dec(sim.Peak.Kg), Dec(sim.Peak.CubicM), sim.Peak.Count);

    /// <summary>Data local do início da jornada no fuso da filial.</summary>
    public static DateOnly LocalDate(DateTimeOffset at, string tz) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, Zone(tz)).DateTime);

    public static void RequireRange(string field, int? value, int min, int max)
    {
        if (value is { } v && (v < min || v > max)) throw Errors.Field(field, "invalido", $"Use um inteiro entre {min} e {max}.");
    }
}
