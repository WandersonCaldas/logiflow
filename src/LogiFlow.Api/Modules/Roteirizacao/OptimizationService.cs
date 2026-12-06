using System.Globalization;
using System.Text.Json;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Notificacoes;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Operacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Roteirizacao;

// Snapshot versionado da entrada da roteirização (ops.optimization.input) e proposta calculada (ops.optimization.proposal).
public sealed record OptStop(
    Guid Id, string Kind, Guid TargetId, List<Guid> VolumeIds, DateTimeOffset WindowStart, DateTimeOffset WindowEnd, decimal? Lat, decimal? Lng,
    int ServiceMinutes, decimal Kg, decimal CubicM, int Count, Guid? PredecessorId, DateTimeOffset? DueAt);

public sealed record OptResource(
    Guid CourierId, Guid VehicleId, Guid StartDepotId, Guid EndDepotId, decimal? StartLat, decimal? StartLng, decimal? EndLat, decimal? EndLng,
    DateTimeOffset Start, DateTimeOffset End, List<RouteBreak> Breaks, int? ReturnTravelMinutes, decimal Kg, decimal CubicM, int Packages);

public sealed record OptInput(Guid BranchId, DateOnly Date, decimal TravelFactor, decimal TravelSpeedKmh, int SettingsRevision, List<OptStop> Stops,
    List<OptResource> Resources)
{
    public List<PlanStop> PlanStops() => Stops.Select(s => new PlanStop(s.Id, s.Kind, s.WindowStart, s.WindowEnd, RoutePlanner.Point(s.Lat, s.Lng), null,
        s.ServiceMinutes, new Cargo(s.Kg, s.CubicM, s.Count), s.PredecessorId, s.DueAt)).ToList();

    public List<PlanResource> PlanResources() => Resources.Select(r => new PlanResource(r.CourierId, r.VehicleId, r.StartDepotId, r.EndDepotId,
        RoutePlanner.Point(r.StartLat, r.StartLng), RoutePlanner.Point(r.EndLat, r.EndLng), r.Start, r.End,
        r.Breaks.Select(b => new TimeSlot(b.StartAt, b.EndAt)).ToList(), r.ReturnTravelMinutes, new Cargo(r.Kg, r.CubicM, r.Packages))).ToList();
}

public sealed record StoredRoute(
    Guid Id, int ResourceIndex, List<Guid> StopIds, List<DateTimeOffset> Etas, int TotalMinutes, decimal PeakKg, decimal PeakCubicM, int PeakVolumes);

public sealed record StoredProposal(List<StoredRoute> Routes, List<Unassigned> Unassigned);

/// <summary>
/// M14 · roteirização automática local (EP-14-07..09). O pedido valida e congela a entrada (alvos, cargas, coordenadas,
/// recursos e parâmetros M25) e a impressão digital das versões; o job roda o motor puro e grava a proposta (sem reservar
/// nada). Aplicar cria rascunhos editáveis, uma vez por rota proposta, e falha com 409 se os dados mudaram.
/// </summary>
public sealed class OptimizationService(OpsKit kit, RouteService routes, RoutePlanner planner, IOperationalSettings settings, JobService jobs)
{
    public const string PolicyPrefix = "m25-r";
    private AppDbContext Db => kit.Db;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>EP-14-07 · 202 JobRef (o ID da roteirização é o do job).</summary>
    public async Task<JobRef> RequestAsync(OptimizationInput input, CancellationToken ct)
    {
        var branchId = input.BranchId!.Value;
        var tenant = kit.Tenant;
        var tz = await Db.Branches.AsNoTracking().Where(b => b.TenantId == tenant && b.Id == branchId).Select(b => b.Timezone).SingleOrDefaultAsync(ct);
        if (tz is null || !kit.InScope(branchId)) throw Errors.Field("/branchId", "fora_do_alcance", "Filial inexistente ou fora do seu alcance.");
        var resourcesIn = input.Resources ?? [];
        var stopsIn = input.CandidateStops ?? [];
        if (resourcesIn.Count == 0) throw Errors.Field("/resources", "obrigatorio", "Informe ao menos um recurso.");
        if (resourcesIn.Count > 30) throw Errors.Field("/resources", "limite", "Use até 30 recursos por roteirização.");
        if (stopsIn.Count == 0) throw Errors.Field("/candidateStops", "obrigatorio", "Informe ao menos uma parada candidata.");
        if (stopsIn.Count > 1000) throw Errors.Field("/candidateStops", "limite", "Use até 1.000 paradas candidatas (o motor processa 300 por job).");

        var versions = new Dictionary<string, long>(StringComparer.Ordinal);
        var resources = new List<OptResource>();
        var seen = new HashSet<Guid>();
        for (var i = 0; i < resourcesIn.Count; i++)
        {
            var x = resourcesIn[i];
            var f = $"/resources/{i}";
            var (start, end) = RouteService.Shift(f + "/window", x.Window);
            var breaks = RouteService.Breaks(f + "/breaks", x.Breaks, start, end);
            RoutePlanner.RequireRange(f + "/returnTravelMinutes", x.ReturnTravelMinutes, 0, 1440);
            var courierId = x.CourierId!.Value;
            var vehicleId = x.VehicleId!.Value;
            if (!seen.Add(courierId) || !seen.Add(vehicleId)) throw Errors.Field(f, "repetido", "Cada entregador e veículo entra uma única vez.");
            var courier = await Db.Couriers.AsNoTracking().SingleOrDefaultAsync(c => c.TenantId == tenant && c.Id == courierId, ct);
            if (courier is null || !courier.Active ||
                !await Db.CourierBranches.AsNoTracking().AnyAsync(cb => cb.TenantId == tenant && cb.CourierId == courierId && cb.BranchId == branchId, ct))
                throw Errors.Field(f + "/courierId", "inexistente", "Entregador inexistente, inativo ou não habilitado na filial.");
            var vehicle = await Db.Vehicles.AsNoTracking().SingleOrDefaultAsync(v => v.TenantId == tenant && v.Id == vehicleId && v.BranchId == branchId, ct);
            if (vehicle is null || !vehicle.Active) throw Errors.Field(f + "/vehicleId", "inexistente", "Veículo inexistente, inativo ou de outra filial.");
            var sd = await Db.Depots.AsNoTracking().SingleOrDefaultAsync(d => d.TenantId == tenant && d.Id == x.StartDepotId && d.BranchId == branchId, ct)
                     ?? throw Errors.Field(f + "/startDepotId", "inexistente", "Depósito inexistente ou de outra filial.");
            var ed = await Db.Depots.AsNoTracking().SingleOrDefaultAsync(d => d.TenantId == tenant && d.Id == x.EndDepotId && d.BranchId == branchId, ct)
                     ?? throw Errors.Field(f + "/endDepotId", "inexistente", "Depósito inexistente ou de outra filial.");
            versions["courier:" + courierId] = courier.Version;
            versions["vehicle:" + vehicleId] = vehicle.Version;
            versions["depot:" + sd.Id] = sd.Version;
            versions["depot:" + ed.Id] = ed.Version;
            resources.Add(new OptResource(courierId, vehicleId, sd.Id, ed.Id, sd.Address.Lat, sd.Address.Lng, ed.Address.Lat, ed.Address.Lng, start, end, breaks,
                x.ReturnTravelMinutes, vehicle.Kg, vehicle.CubicM, vehicle.Packages));
        }

        var first = resources[0];
        var probe = new Route
        {
            Id = Guid.Empty, TenantId = tenant, BranchId = branchId, StartDepotId = first.StartDepotId, EndDepotId = first.EndDepotId,
            CourierId = first.CourierId, VehicleId = first.VehicleId, WindowStart = first.Start, WindowEnd = first.End,
        };
        var resolved = await routes.ResolveStopsAsync(probe, stopsIn, "/candidateStops", ct, optimizer: true);
        var d = await planner.BuildAsync(probe, resolved.Stops, resolved.Volumes, false, ct);
        var stops = new List<OptStop>();
        for (var i = 0; i < resolved.Stops.Count; i++)
        {
            var s = resolved.Stops[i];
            var ps = d.PlanStops[i];
            DateTimeOffset? due = null;
            if (s.PickupId is { } pid)
            {
                var p = d.Pickups[pid];
                versions["pickup:" + pid] = p.Version;
                due = p.WindowEnd;
            }
            if (s.ShipmentId is { } sid)
            {
                var sh = d.Shipments[sid];
                versions["shipment:" + sid] = sh.Version;
                due = sh.DueAt;
            }
            var vids = d.VolumeIdsOf(s.Id).Order().ToList();
            foreach (var v in vids) versions["volume:" + v] = d.Volumes[v].Version;
            stops.Add(new OptStop(s.Id, s.Kind, s.TargetId, vids, s.WindowStart, s.WindowEnd, s.Lat, s.Lng, s.ServiceMinutes, ps.Load.Kg, ps.Load.CubicM,
                ps.Load.Count, ps.PredecessorId, due));
        }
        var snapshot = await settings.ResolveAsync(first.Start, ct);
        var opt = new OptInput(branchId, input.Date!.Value, snapshot.TravelFactor, snapshot.TravelSpeedKmh, snapshot.Revision, stops, resources);

        var job = await jobs.EnqueueAsync(OptimizationJob.KindName, new OptimizationJobPayload(Guid.Empty), branchId, total: 1, ct: ct);
        var o = new Optimization
        {
            Id = job.Id, TenantId = tenant, BranchId = branchId, ServiceDate = opt.Date, RequestedAt = kit.Now, InputJson = JsonSerializer.Serialize(opt, Json),
            FingerprintJson = JsonSerializer.Serialize(versions, Json), PolicyVersion = PolicyPrefix + snapshot.Revision.ToString(CultureInfo.InvariantCulture),
            EngineVersion = RouteSimulator.EngineVersion, State = "queued",
        };
        Db.Add(o);
        kit.Audit.Record("roteirizacao.optimize", "optimization", o.Id,
            [new FieldChange("stops", null, stops.Count.ToString(CultureInfo.InvariantCulture)), new FieldChange("resources", null, resources.Count.ToString(CultureInfo.InvariantCulture))],
            branchId: branchId);
        await kit.SaveAsync(ct);
        return job;
    }

    /// <summary>Item do job: motor puro sobre o snapshot; grava a proposta (IDs de rota proposta estáveis).</summary>
    public async Task<Guid> RunAsync(Guid id, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var o = await Db.Set<Optimization>().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct) ?? throw Errors.NotFound();
        if (o.State == "completed") return o.Id;
        var input = JsonSerializer.Deserialize<OptInput>(o.InputJson, Json)!;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var proposal = RoutingEngine.Optimize(input.PlanStops(), input.PlanResources(), new TravelSettings(input.TravelFactor, input.TravelSpeedKmh));
        watch.Stop();
        var stored = new StoredProposal(
            proposal.Routes.Select(r => new StoredRoute(Guid.CreateVersion7(), r.ResourceIndex, r.Stops.Select(s => s.Id).ToList(),
                r.Simulation.Stops.Select(t => t.Eta).ToList(), r.Simulation.TotalMinutes, r.Simulation.Peak.Kg, r.Simulation.Peak.CubicM, r.Simulation.Peak.Count)).ToList(),
            proposal.Unassigned.ToList());
        o.ProposalJson = JsonSerializer.Serialize(stored, Json);
        o.State = "completed";
        o.DurationMs = (int)Math.Min(int.MaxValue, watch.ElapsedMilliseconds);
        kit.Audit.Record("roteirizacao.optimize-result", "optimization", o.Id,
        [
            new FieldChange("routes", null, stored.Routes.Count.ToString(CultureInfo.InvariantCulture)),
            new FieldChange("unassigned", null, stored.Unassigned.Count.ToString(CultureInfo.InvariantCulture)),
        ], branchId: o.BranchId);
        await kit.SaveAsync(ct);
        return o.Id;
    }

    private async Task<Optimization> LoadAsync(Guid id, bool track, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var q = Db.Set<Optimization>().Where(x => x.TenantId == tenant && x.Id == id);
        var o = await (track ? q : q.AsNoTracking()).SingleOrDefaultAsync(ct);
        if (o is null || !kit.InScope(o.BranchId)) throw Errors.NotFound();
        return o;
    }

    /// <summary>EP-14-08.</summary>
    public async Task<OptimizationView> ViewAsync(Guid id, CancellationToken ct)
    {
        var o = await LoadAsync(id, false, ct);
        var input = JsonSerializer.Deserialize<OptInput>(o.InputJson, Json)!;
        var stored = o.ProposalJson is null ? null : JsonSerializer.Deserialize<StoredProposal>(o.ProposalJson, Json);
        var byId = input.Stops.ToDictionary(s => s.Id);
        var routesView = (stored?.Routes ?? []).Select(r =>
        {
            var res = input.Resources[r.ResourceIndex];
            var stops = r.StopIds.Select((sid, i) =>
            {
                var s = byId[sid];
                return new ProposalStopView(s.Id, s.Kind, s.TargetId, s.VolumeIds, new WindowView(s.WindowStart, s.WindowEnd),
                    s.Lat is { } la && s.Lng is { } lo ? new CoordinatesView(la, lo) : null, null, s.ServiceMinutes, i < r.Etas.Count ? r.Etas[i] : null);
            }).ToList();
            return new ProposalRouteView(r.Id, ToResourceView(res), stops,
                new RouteValidation(true, [], r.TotalMinutes, OpsKit.Dec(r.PeakKg), RoutePlanner.Dec(r.PeakCubicM), r.PeakVolumes), o.AppliedRouteIds.Contains(r.Id));
        }).ToList();
        var unassigned = (stored?.Unassigned ?? []).Select(u => new UnassignedView(u.StopId, u.Code, u.Detail)).ToList();
        return new OptimizationView(o.Id, o.Version, o.CreatedAt, o.UpdatedAt, o.BranchId, o.RequestedAt, o.PolicyVersion, o.EngineVersion, o.State,
            routesView, unassigned, o.ServiceDate, o.DurationMs);
    }

    private static ResourceView ToResourceView(OptResource r) => new(r.CourierId, r.VehicleId, r.StartDepotId, r.EndDepotId, new WindowView(r.Start, r.End),
        r.Breaks.Select(b => new WindowView(b.StartAt, b.EndAt)).ToList(), r.ReturnTravelMinutes);

    /// <summary>EP-14-09 · rotas propostas viram rascunhos (uma vez cada); dados alterados desde a proposta → 409.</summary>
    public async Task<IReadOnlyList<Guid>> ApplyAsync(Guid id, long expectedVersion, ApplyProposalInput input, CancellationToken ct)
    {
        var selected = (input.ProposalRouteIds ?? []).Distinct().ToList();
        if (selected.Count == 0) throw Errors.Field("/proposalRouteIds", "obrigatorio", "Escolha ao menos uma rota proposta.");
        await kit.LockAsync("optimization:" + id, ct);
        var o = await LoadAsync(id, true, ct);
        OpsKit.RequireVersion(o.Version, expectedVersion);
        if (o.State != "completed" || o.ProposalJson is null) throw Errors.State("A roteirização ainda não terminou.");
        var input0 = JsonSerializer.Deserialize<OptInput>(o.InputJson, Json)!;
        var stored = JsonSerializer.Deserialize<StoredProposal>(o.ProposalJson, Json)!;
        var chosen = new List<StoredRoute>();
        for (var i = 0; i < selected.Count; i++)
        {
            var r = stored.Routes.FirstOrDefault(x => x.Id == selected[i]) ?? throw Errors.Field($"/proposalRouteIds/{i}", "inexistente", "Rota proposta inexistente.");
            if (o.AppliedRouteIds.Contains(r.Id)) throw Errors.State("A rota proposta já foi aplicada como rascunho.");
            chosen.Add(r);
        }

        // Impressão digital: alvos, volumes e recursos das rotas escolhidas precisam estar como na proposta.
        var fingerprint = JsonSerializer.Deserialize<Dictionary<string, long>>(o.FingerprintJson, Json)!;
        var byId = input0.Stops.ToDictionary(s => s.Id);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in chosen)
        {
            var res = input0.Resources[r.ResourceIndex];
            keys.UnionWith(["courier:" + res.CourierId, "vehicle:" + res.VehicleId, "depot:" + res.StartDepotId, "depot:" + res.EndDepotId]);
            foreach (var s in r.StopIds.Select(x => byId[x]))
            {
                keys.Add((s.Kind == StopKinds.Pickup ? "pickup:" : "shipment:") + s.TargetId);
                foreach (var v in s.VolumeIds) keys.Add("volume:" + v);
            }
        }
        var current = await CurrentVersionsAsync(keys, ct);
        if (keys.Any(k => !current.TryGetValue(k, out var v) || fingerprint.GetValueOrDefault(k, -1) != v))
            throw Errors.State("Os dados mudaram desde a proposta (pedido, volume ou recurso alterado). Gere uma nova roteirização.");

        var created = new List<Guid>();
        foreach (var r in chosen)
        {
            var res = input0.Resources[r.ResourceIndex];
            var stopInputs = r.StopIds.Select(x => byId[x]).Select(s => new StopInput(Guid.CreateVersion7(), s.Kind, s.TargetId, s.VolumeIds,
                new WindowInput(s.WindowStart, s.WindowEnd), s.Lat is { } la && s.Lng is { } lo ? new CoordinatesInput(la, lo) : null, null, s.ServiceMinutes)).ToList();
            var routeInput = new RouteInput(input0.BranchId, res.StartDepotId, res.EndDepotId, res.CourierId, res.VehicleId, new WindowInput(res.Start, res.End),
                res.Breaks.Select(b => new WindowInput(b.StartAt, b.EndAt)).ToList(), res.ReturnTravelMinutes, stopInputs);
            var route = await routes.CreateDraftAsync(Guid.CreateVersion7(), routeInput, o.Id, ct);
            created.Add(route.Id);
            o.AppliedRouteIds = [.. o.AppliedRouteIds, r.Id];
        }
        kit.Audit.Record("roteirizacao.apply", "optimization", o.Id, [new FieldChange("routes", null, string.Join(",", created))], branchId: o.BranchId);
        await kit.SaveAsync(ct);
        return created;
    }

    private async Task<Dictionary<string, long>> CurrentVersionsAsync(HashSet<string> keys, CancellationToken ct)
    {
        List<Guid> Ids(string prefix) => keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).Select(k => Guid.Parse(k[prefix.Length..])).ToList();
        var tenant = kit.Tenant;
        var result = new Dictionary<string, long>(StringComparer.Ordinal);
        var couriers = Ids("courier:");
        var vehicles = Ids("vehicle:");
        var depots = Ids("depot:");
        var pickups = Ids("pickup:");
        var shipments = Ids("shipment:");
        var volumes = Ids("volume:");
        foreach (var x in await Db.Couriers.AsNoTracking().Where(c => c.TenantId == tenant && couriers.Contains(c.Id)).Select(c => new { c.Id, c.Version }).ToListAsync(ct))
            result["courier:" + x.Id] = x.Version;
        foreach (var x in await Db.Vehicles.AsNoTracking().Where(c => c.TenantId == tenant && vehicles.Contains(c.Id)).Select(c => new { c.Id, c.Version }).ToListAsync(ct))
            result["vehicle:" + x.Id] = x.Version;
        foreach (var x in await Db.Depots.AsNoTracking().Where(c => c.TenantId == tenant && depots.Contains(c.Id)).Select(c => new { c.Id, c.Version }).ToListAsync(ct))
            result["depot:" + x.Id] = x.Version;
        foreach (var x in await Db.Set<Pickup>().AsNoTracking().Where(c => c.TenantId == tenant && pickups.Contains(c.Id)).Select(c => new { c.Id, c.Version }).ToListAsync(ct))
            result["pickup:" + x.Id] = x.Version;
        foreach (var x in await Db.Set<Shipment>().AsNoTracking().Where(c => c.TenantId == tenant && shipments.Contains(c.Id)).Select(c => new { c.Id, c.Version }).ToListAsync(ct))
            result["shipment:" + x.Id] = x.Version;
        foreach (var x in await Db.Set<Volume>().AsNoTracking().Where(c => c.TenantId == tenant && volumes.Contains(c.Id)).Select(c => new { c.Id, c.Version }).ToListAsync(ct))
            result["volume:" + x.Id] = x.Version;
        return result;
    }
}

public sealed record OptimizationJobPayload(Guid OptimizationId);

/// <summary>Job "roteirizacao.otimizacao": um item (a proposta). O ID da roteirização é o do próprio job.</summary>
public sealed class OptimizationJob : IJobHandler
{
    public const string KindName = "roteirizacao.otimizacao";
    public string Kind => KindName;
    public string Label => "Roteirização automática";
    public string? AdminCapability => "roteirizacao.optimize";
    public string? ClientCapability => null;
    public TimeSpan ResultTtl => TimeSpan.FromDays(7);

    public async Task ExecuteAsync(JobContext ctx, CancellationToken ct)
    {
        await ctx.RunItemAsync("proposta", async (_, sp) => ItemResult.Done(await sp.GetRequiredService<OptimizationService>().RunAsync(ctx.JobId, ct)), ct);
        ctx.ResultResourceId = ctx.JobId;
    }
}
