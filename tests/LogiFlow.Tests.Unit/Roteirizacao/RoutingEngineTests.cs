using System.Diagnostics;
using LogiFlow.Api.Modules.Roteirizacao;

namespace LogiFlow.Tests.Unit.Roteirizacao;

/// <summary>Motor local e simulador do PK-08 (TE-14-02, NT-08): determinismo, restrições e limites.</summary>
public sealed class RoutingEngineTests
{
    private static readonly DateTimeOffset Day = new(2026, 12, 10, 8, 0, 0, TimeSpan.FromHours(-3));
    private static readonly TravelSettings Travel = new(1.3m, 30m);
    private static readonly GeoPoint Depot = new(-23.5505, -46.6333);

    private static Guid G(int n) => new($"00000000-0000-7000-8000-{n:D12}");

    private static PlanResource Resource(int n, Cargo? capacity = null, IReadOnlyList<TimeSlot>? breaks = null, int hours = 10) =>
        new(G(1000 + n), G(2000 + n), G(3000), G(3000), Depot, Depot, Day, Day.AddHours(hours), breaks ?? [], null,
            capacity ?? new Cargo(500, 5, 100));

    private static PlanStop Stop(int n, double dLat, double dLng, int fromH = 0, int toH = 10, string kind = StopKinds.Delivery,
        Cargo? load = null, Guid? pred = null, bool coords = true, int? manual = null) =>
        new(G(n), kind, Day.AddHours(fromH), Day.AddHours(toH), coords ? new GeoPoint(Depot.Lat + dLat, Depot.Lng + dLng) : null, manual, 5,
            load ?? new Cargo(2, 0.01m, 1), pred);

    [Fact]
    public void Haversine_and_estimate_use_factor_and_speed_rounding_up()
    {
        var km = RouteSimulator.HaversineKm(new GeoPoint(0, 0), new GeoPoint(0, 1));
        Assert.InRange(km, 111.19m, 111.20m);
        var est = RouteSimulator.Estimate(new GeoPoint(0, 0), new GeoPoint(0, 0.1), new TravelSettings(1.3m, 30m))!.Value;
        Assert.Equal(Math.Round(RouteSimulator.HaversineKm(new GeoPoint(0, 0), new GeoPoint(0, 0.1)) * 1.3m, 3), est.Km);
        Assert.Equal((int)Math.Ceiling(est.Km / 30m * 60m), est.Minutes);
        Assert.Null(RouteSimulator.Estimate(null, new GeoPoint(0, 0), Travel));
    }

    [Fact]
    public void Manual_travel_minutes_replace_missing_coordinates()
    {
        var r = Resource(1) with { StartPoint = null, EndPoint = null, ManualReturnMinutes = 20 };
        var stops = new[] { Stop(1, 0, 0, coords: false, manual: 15), Stop(2, 0, 0, coords: false, manual: 10) };
        var sim = RouteSimulator.Simulate(r, stops, Travel);
        Assert.True(sim.Valid, string.Join("; ", sim.Violations.Select(v => v.Message)));
        Assert.Equal(Day.AddMinutes(15), sim.Stops[0].Eta);
        Assert.Equal(Day.AddMinutes(15 + 5 + 10), sim.Stops[1].Eta);
        Assert.Equal(15 + 5 + 10 + 5 + 20, sim.TotalMinutes);

        var missing = RouteSimulator.Simulate(r, [Stop(1, 0, 0, coords: false)], Travel);
        Assert.Contains(missing.Violations, v => v.Code == RoutingCodes.NoCoordinate && v.Field == "/stops/0/travelMinutes");
    }

    [Fact]
    public void Window_capacity_shift_and_precedence_are_reported()
    {
        var r = Resource(1, new Cargo(5, 1, 10));
        var late = RouteSimulator.Simulate(r, [Stop(1, 0.5, 0.5, 0, 0)], Travel);
        Assert.Contains(late.Violations, v => v.Code == RoutingCodes.Window);

        var heavy = RouteSimulator.Simulate(r, [Stop(1, 0.01, 0, load: new Cargo(6, 0.1m, 1))], Travel);
        Assert.Contains(heavy.Violations, v => v.Code == RoutingCodes.Capacity);

        var shortShift = RouteSimulator.Simulate(Resource(1, hours: 1), [Stop(1, 0.3, 0.3)], Travel);
        Assert.Contains(shortShift.Violations, v => v.Code == RoutingCodes.Shift);

        var pickup = Stop(1, 0.01, 0, kind: StopKinds.Pickup, load: new Cargo(4, 0.1m, 2));
        var delivery = Stop(2, 0.02, 0, load: new Cargo(4, 0.1m, 2), pred: pickup.Id);
        var wrong = RouteSimulator.Simulate(r, [delivery, pickup], Travel);
        Assert.Contains(wrong.Violations, v => v.Code == RoutingCodes.Precedence);
        var right = RouteSimulator.Simulate(r, [pickup, delivery], Travel);
        Assert.True(right.Valid);
        Assert.Equal(new Cargo(4, 0.1m, 2), right.Peak);
    }

    [Fact]
    public void Breaks_delay_travel_and_service()
    {
        var pause = new TimeSlot(Day.AddMinutes(10), Day.AddMinutes(40));
        var r = Resource(1, breaks: [pause]) with { StartPoint = null, EndPoint = null, ManualReturnMinutes = 5 };
        var sim = RouteSimulator.Simulate(r, [Stop(1, 0, 0, coords: false, manual: 15)], Travel);
        Assert.True(sim.Valid);
        Assert.Equal(Day.AddMinutes(40 + 15), sim.Stops[0].Eta);
    }

    [Fact]
    public void Same_input_produces_identical_proposal()
    {
        var stops = Enumerable.Range(1, 40).Select(i => Stop(i, (i % 7) * 0.01, (i % 5) * 0.012, i % 3, 10)).ToList();
        var resources = new[] { Resource(2), Resource(1), Resource(3) };
        var a = RoutingEngine.Optimize(stops, resources, Travel);
        var b = RoutingEngine.Optimize(stops.AsEnumerable().Reverse().ToList(), resources.Reverse().ToArray(), Travel);
        string Key(Proposal p) => string.Join("|", p.Routes.OrderBy(r => r.Resource.VehicleId)
            .Select(r => r.Resource.VehicleId + ":" + string.Join(",", r.Stops.Select(s => s.Id)) + ":" + r.Simulation.TotalMinutes))
            + "#" + string.Join(",", p.Unassigned.Select(u => u.StopId + u.Code));
        Assert.Equal(Key(a), Key(b));
        Assert.Equal(40, a.Routes.Sum(r => r.Stops.Count));
        Assert.All(a.Routes, r => Assert.True(r.Simulation.Valid));
    }

    [Fact]
    public void Unassigned_reasons_are_explicit()
    {
        var pickup = Stop(10, 0.01, 0, 0, 0, kind: StopKinds.Pickup);
        var stops = new[]
        {
            Stop(1, 0, 0, coords: false),
            Stop(2, 0.01, 0.01, load: new Cargo(900, 0.1m, 1)),
            Stop(3, 1.5, 1.5, 0, 1),
            pickup,
            Stop(11, 0.02, 0, pred: pickup.Id),
        };
        var p = RoutingEngine.Optimize(stops, [Resource(1)], Travel);
        var reasons = p.Unassigned.ToDictionary(u => u.StopId, u => u.Code);
        Assert.Equal(RoutingCodes.NoCoordinate, reasons[G(1)]);
        Assert.Equal(RoutingCodes.Capacity, reasons[G(2)]);
        Assert.Equal(RoutingCodes.Window, reasons[G(3)]);
        Assert.Equal(RoutingCodes.Window, reasons[G(10)]);
        Assert.Equal(RoutingCodes.Precedence, reasons[G(11)]);

        var none = RoutingEngine.Optimize([Stop(1, 0.01, 0)], [], Travel);
        Assert.Equal(RoutingCodes.NoResource, none.Unassigned.Single().Code);
    }

    [Fact]
    public void Pickup_and_dependent_delivery_stay_in_order_on_same_route()
    {
        var pickup = Stop(1, 0.03, 0, kind: StopKinds.Pickup, load: new Cargo(3, 0.05m, 2));
        var delivery = Stop(2, 0.001, 0, load: new Cargo(3, 0.05m, 2), pred: pickup.Id);
        var p = RoutingEngine.Optimize([delivery, pickup, Stop(3, 0.02, 0.01)], [Resource(1), Resource(2)], Travel);
        var route = p.Routes.Single(r => r.Stops.Any(s => s.Id == pickup.Id));
        Assert.True(route.Stops.ToList().FindIndex(s => s.Id == pickup.Id) < route.Stops.ToList().FindIndex(s => s.Id == delivery.Id));
        Assert.Empty(p.Unassigned);
    }

    [Fact]
    public void Limits_reject_excess_demand_with_processing_code()
    {
        var stops = Enumerable.Range(1, 5).Select(i => Stop(i, i * 0.001, 0)).ToList();
        var p = RoutingEngine.Optimize(stops, [Resource(1)], Travel, new EngineLimits(3, 30, null));
        Assert.Equal(2, p.Unassigned.Count(u => u.Code == RoutingCodes.Limit));
        var expired = RoutingEngine.Optimize(stops, [Resource(1)], Travel, new EngineLimits(300, 30, TimeSpan.Zero));
        Assert.All(expired.Unassigned, u => Assert.Equal(RoutingCodes.Limit, u.Code));
    }

    /// <summary>NT-08: 300 paradas e 30 recursos dentro de 60 s, com saída válida e determinística.</summary>
    [Fact]
    public void Engine_handles_300_stops_and_30_resources_within_budget()
    {
        var stops = Enumerable.Range(1, 300)
            .Select(i => Stop(i, ((i * 37) % 41 - 20) * 0.004, ((i * 53) % 43 - 21) * 0.004, (i % 4) * 2, (i % 4) * 2 + 4)).ToList();
        var resources = Enumerable.Range(1, 30).Select(i => Resource(i, new Cargo(60, 1, 30))).ToList();
        var watch = Stopwatch.StartNew();
        var p = RoutingEngine.Optimize(stops, resources, Travel);
        watch.Stop();
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60), $"Motor levou {watch.Elapsed}.");
        Assert.Equal(300, p.Routes.Sum(r => r.Stops.Count) + p.Unassigned.Count);
        Assert.True(p.Routes.Sum(r => r.Stops.Count) >= 270, $"Alocadas {p.Routes.Sum(r => r.Stops.Count)}.");
        Assert.All(p.Routes, r => Assert.True(r.Simulation.Valid));
        var again = RoutingEngine.Optimize(stops, resources, Travel);
        Assert.Equal(p.Routes.Select(r => string.Join(",", r.Stops.Select(s => s.Id))), again.Routes.Select(r => string.Join(",", r.Stops.Select(s => s.Id))));
    }
}
