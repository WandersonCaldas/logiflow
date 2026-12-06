using System.Diagnostics;

namespace LogiFlow.Api.Modules.Roteirizacao;

// =====================================================================================================================
// Motor local de roteirização (RN-14-02, RN-14-03, M14 · detalhes operacionais). Código puro e determinístico, sem
// relógio, aleatoriedade, banco ou serviço externo: mesmas entradas, política e versão produzem a mesma saída.
//
// Estimativa de deslocamento: distância geodésica (haversine, raio médio 6.371,0088 km) × fator viário configurável
// (M25 travelFactor) ÷ velocidade típica (M25 travelSpeedKmh), arredondada para cima em minutos. Sem coordenadas nas
// duas pontas, o trecho só é admitido com minutos informados manualmente.
//
// Simulação de uma rota (a mesma para validação manual e para o motor):
//  - parte do depósito de início no começo da jornada; cada trecho/serviço que colidiria com uma pausa é adiado para o
//    fim da pausa (pausas não coincidem com serviço nem deslocamento); espera por janela ocupa a jornada;
//  - o serviço deve começar dentro da janela [início, fim) da parada; atraso estimado nunca substitui a janela;
//  - carga cumulativa: entregas saem carregadas do depósito, coleta adiciona sua carga, entrega cuja coleta está antes na
//    mesma rota (precedência) descarrega o que foi coletado, e retorno descarrega toda a carga coletada até ali;
//  - termina no depósito de destino, dentro da jornada; picos de kg, m³ e quantidade são comparados ao veículo.
//
// Motor (proposta): ordena a demanda por fim da janela, SLA e ID; para cada parada testa todas as posições em cada rota
// corrente e escolhe o menor aumento de minutos factível (desempate: ID do recurso e posição). Até duas passagens
// determinísticas de troca de vizinhos melhoram rotas sem violar restrições. Recusas: SEM_COORDENADA, SEM_RECURSO,
// CAPACIDADE, JANELA, PRECEDENCIA e LIMITE_PROCESSAMENTO (300 paradas e 30 recursos por job; prazo de processamento).
// =====================================================================================================================

public sealed record GeoPoint(double Lat, double Lng);

/// <summary>Carga (peso, cubagem e quantidade de volumes).</summary>
public readonly record struct Cargo(decimal Kg, decimal CubicM, int Count)
{
    public static readonly Cargo Zero = new(0, 0, 0);
    public static Cargo operator +(Cargo a, Cargo b) => new(a.Kg + b.Kg, a.CubicM + b.CubicM, a.Count + b.Count);
    public static Cargo operator -(Cargo a, Cargo b) => new(a.Kg - b.Kg, a.CubicM - b.CubicM, a.Count - b.Count);
    public static Cargo Max(Cargo a, Cargo b) => new(Math.Max(a.Kg, b.Kg), Math.Max(a.CubicM, b.CubicM), Math.Max(a.Count, b.Count));
}

public sealed record TravelSettings(decimal Factor, decimal SpeedKmh);

public sealed record TimeSlot(DateTimeOffset Start, DateTimeOffset End);

/// <summary>Parada de entrada do simulador/motor. <paramref name="PredecessorId"/>: coleta que precisa vir antes.</summary>
public sealed record PlanStop(
    Guid Id, string Kind, DateTimeOffset WindowStart, DateTimeOffset WindowEnd, GeoPoint? Point, int? ManualTravelMinutes,
    int ServiceMinutes, Cargo Load, Guid? PredecessorId = null, DateTimeOffset? DueAt = null);

/// <summary>Recurso (entregador + veículo) com depósitos, jornada, pausas e capacidade.</summary>
public sealed record PlanResource(
    Guid CourierId, Guid VehicleId, Guid StartDepotId, Guid EndDepotId, GeoPoint? StartPoint, GeoPoint? EndPoint, DateTimeOffset Start,
    DateTimeOffset End, IReadOnlyList<TimeSlot> Breaks, int? ManualReturnMinutes, Cargo Capacity);

public sealed record StopTiming(Guid StopId, int TravelMinutes, decimal? Km, bool Estimated, int WaitMinutes, DateTimeOffset Eta, DateTimeOffset Departure);

/// <summary>Violação: ponteiro do campo, código estável e mensagem em português.</summary>
public sealed record Violation(string Field, string Code, string Message);

public sealed record Simulation(
    IReadOnlyList<StopTiming> Stops, IReadOnlyList<Violation> Violations, int ReturnMinutes, decimal? ReturnKm, bool ReturnEstimated,
    DateTimeOffset End, int TotalMinutes, Cargo Peak)
{
    public bool Valid => Violations.Count == 0;
}

/// <summary>Códigos de recusa/violação (motor e validação).</summary>
public static class RoutingCodes
{
    public const string NoCoordinate = "SEM_COORDENADA";
    public const string NoResource = "SEM_RECURSO";
    public const string Capacity = "CAPACIDADE";
    public const string Window = "JANELA";
    public const string Precedence = "PRECEDENCIA";
    public const string Limit = "LIMITE_PROCESSAMENTO";
    public const string Shift = "JORNADA";
}

public static class RouteSimulator
{
    public const string EngineVersion = "pk08-insercao-v1";
    private const double EarthRadiusKm = 6371.0088;

    public static decimal HaversineKm(GeoPoint a, GeoPoint b)
    {
        static double Rad(double d) => d * Math.PI / 180d;
        var dLat = Rad(b.Lat - a.Lat);
        var dLng = Rad(b.Lng - a.Lng);
        var h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(Rad(a.Lat)) * Math.Cos(Rad(b.Lat)) * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        var km = 2 * EarthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(h)));
        return Math.Round((decimal)km, 3, MidpointRounding.AwayFromZero);
    }

    /// <summary>Distância estimada (geodésica × fator) e minutos (velocidade típica), ou null sem coordenadas.</summary>
    public static (int Minutes, decimal Km)? Estimate(GeoPoint? from, GeoPoint? to, TravelSettings s)
    {
        if (from is null || to is null) return null;
        var km = Math.Round(HaversineKm(from, to) * s.Factor, 3, MidpointRounding.AwayFromZero);
        var minutes = s.SpeedKmh <= 0 ? 0 : (int)Math.Ceiling(km / s.SpeedKmh * 60m);
        return (minutes, km);
    }

    /// <summary>Adia o início de um segmento [t, t+d) que colidiria com alguma pausa para o fim dela.</summary>
    public static DateTimeOffset AvoidBreaks(DateTimeOffset t, int minutes, IReadOnlyList<TimeSlot> breaks)
    {
        var moved = true;
        while (moved)
        {
            moved = false;
            foreach (var b in breaks)
            {
                if (t < b.End && t.AddMinutes(minutes) > b.Start && (minutes > 0 || t > b.Start))
                {
                    t = b.End;
                    moved = true;
                }
            }
        }
        return t;
    }

    public static Simulation Simulate(PlanResource r, IReadOnlyList<PlanStop> stops, TravelSettings s, bool useManualTravel = true)
    {
        var violations = new List<Violation>();
        var timings = new List<StopTiming>(stops.Count);
        var breaks = r.Breaks.OrderBy(b => b.Start).ToList();
        var inRoute = stops.Select(x => x.Id).ToHashSet();
        var placed = new HashSet<Guid>();

        // Entregas sem coleta precedente na rota saem carregadas do depósito.
        var outbound = stops.Where(x => x.Kind == StopKinds.Delivery && (x.PredecessorId is null || !inRoute.Contains(x.PredecessorId.Value)))
            .Aggregate(Cargo.Zero, (acc, x) => acc + x.Load);
        var collected = Cargo.Zero;
        var peak = outbound;
        var t = r.Start;
        var pos = r.StartPoint;

        for (var i = 0; i < stops.Count; i++)
        {
            var st = stops[i];
            var field = $"/stops/{i}";
            if (st.PredecessorId is { } pred && inRoute.Contains(pred) && !placed.Contains(pred))
                violations.Add(new Violation(field, RoutingCodes.Precedence, $"A parada {i + 1} precisa vir depois da coleta que recolhe os seus volumes."));

            int travel;
            decimal? km = null;
            var estimated = false;
            if (useManualTravel && st.ManualTravelMinutes is { } manual)
            {
                travel = manual;
            }
            else if (Estimate(pos, st.Point, s) is { } est)
            {
                (travel, km) = est;
                estimated = true;
            }
            else
            {
                travel = 0;
                violations.Add(new Violation(field + "/travelMinutes", RoutingCodes.NoCoordinate,
                    $"Parada {i + 1}: sem coordenadas para estimar o deslocamento. Informe os minutos do trecho."));
            }

            t = AvoidBreaks(t, travel, breaks);
            var arrival = t.AddMinutes(travel);
            var serviceStart = arrival < st.WindowStart ? st.WindowStart : arrival;
            serviceStart = AvoidBreaks(serviceStart, st.ServiceMinutes, breaks);
            if (serviceStart >= st.WindowEnd)
                violations.Add(new Violation(field + "/window", RoutingCodes.Window,
                    $"Parada {i + 1}: a chegada estimada fica fora da janela da parada."));
            var wait = (int)Math.Max(0, (serviceStart - arrival).TotalMinutes);
            var departure = serviceStart.AddMinutes(st.ServiceMinutes);
            timings.Add(new StopTiming(st.Id, travel, km, estimated, wait, serviceStart, departure));

            switch (st.Kind)
            {
                case StopKinds.Pickup:
                    collected += st.Load;
                    break;
                case StopKinds.Delivery when st.PredecessorId is { } p && inRoute.Contains(p):
                    collected -= st.Load;
                    break;
                case StopKinds.Delivery:
                    outbound -= st.Load;
                    break;
                case StopKinds.Return:
                    collected = Cargo.Zero;
                    break;
            }
            peak = Cargo.Max(peak, outbound + collected);
            placed.Add(st.Id);
            pos = st.Point;
            t = departure;
        }

        int ret;
        decimal? retKm = null;
        var retEstimated = false;
        if (stops.Count == 0)
        {
            ret = 0;
        }
        else if (useManualTravel && r.ManualReturnMinutes is { } manualReturn)
        {
            ret = manualReturn;
        }
        else if (Estimate(pos, r.EndPoint, s) is { } back)
        {
            (ret, retKm) = back;
            retEstimated = true;
        }
        else
        {
            ret = 0;
            violations.Add(new Violation("/returnTravelMinutes", RoutingCodes.NoCoordinate,
                "Sem coordenadas para estimar a volta ao depósito de destino. Informe os minutos do retorno."));
        }
        t = AvoidBreaks(t, ret, breaks);
        var end = t.AddMinutes(ret);
        if (end > r.End)
            violations.Add(new Violation("/window/endAt", RoutingCodes.Shift, "A rota termina depois do fim da jornada."));

        if (peak.Kg > r.Capacity.Kg)
            violations.Add(new Violation("/vehicleId", RoutingCodes.Capacity, "A carga acumulada excede o peso suportado pelo veículo."));
        if (peak.CubicM > r.Capacity.CubicM)
            violations.Add(new Violation("/vehicleId", RoutingCodes.Capacity, "A carga acumulada excede a cubagem do veículo."));
        if (peak.Count > r.Capacity.Count)
            violations.Add(new Violation("/vehicleId", RoutingCodes.Capacity, "A carga acumulada excede a quantidade de volumes do veículo."));

        var total = stops.Count == 0 ? 0 : (int)Math.Ceiling((end - r.Start).TotalMinutes);
        return new Simulation(timings, violations, ret, retKm, retEstimated, end, total, peak);
    }
}

// ------------------------------------------------------------------------------------------------ motor (proposta)

public sealed record EngineLimits(int MaxStops = 300, int MaxResources = 30, TimeSpan? Budget = null)
{
    public static readonly EngineLimits Default = new(300, 30, TimeSpan.FromSeconds(55));
}

public sealed record ProposedRoute(int ResourceIndex, PlanResource Resource, IReadOnlyList<PlanStop> Stops, Simulation Simulation);

public sealed record Unassigned(Guid StopId, string Code, string Detail);

public sealed record Proposal(IReadOnlyList<ProposedRoute> Routes, IReadOnlyList<Unassigned> Unassigned);

public static class RoutingEngine
{
    private static readonly Dictionary<string, string> Details = new(StringComparer.Ordinal)
    {
        [RoutingCodes.NoCoordinate] = "Parada sem coordenadas: a estimativa não é possível. Planeje manualmente com duração explícita.",
        [RoutingCodes.NoResource] = "Nenhum recurso informado para receber a parada.",
        [RoutingCodes.Capacity] = "Nenhum veículo comporta a carga acumulada com esta parada.",
        [RoutingCodes.Window] = "Nenhuma rota alcança a parada dentro da janela e da jornada.",
        [RoutingCodes.Precedence] = "A coleta que recolhe os volumes desta entrega não foi alocada.",
        [RoutingCodes.Limit] = "Limite de processamento do job atingido (300 paradas, 30 recursos ou prazo).",
    };

    public static string Detail(string code) => Details.GetValueOrDefault(code, code);

    /// <summary>Ordem determinística dos recursos: veículo e entregador (ID do recurso).</summary>
    private static List<(PlanResource R, int Index)> Order(IReadOnlyList<PlanResource> resources) =>
        resources.Select((r, i) => (r, i)).OrderBy(x => x.r.VehicleId).ThenBy(x => x.r.CourierId).ThenBy(x => x.i).ToList();

    public static Proposal Optimize(IReadOnlyList<PlanStop> stops, IReadOnlyList<PlanResource> resources, TravelSettings settings,
        EngineLimits? limits = null)
    {
        limits ??= EngineLimits.Default;
        var watch = Stopwatch.StartNew();
        var unassigned = new List<Unassigned>();
        var ordered = Order(resources);
        var usable = ordered.Take(limits.MaxResources).ToList();
        var routes = usable.Select(_ => new List<PlanStop>()).ToList();
        var sims = usable.Select(x => RouteSimulator.Simulate(x.R, [], settings, useManualTravel: false)).ToList();
        var where = new Dictionary<Guid, int>();

        // Demanda por fim de janela, SLA e ID; dependentes logo após a coleta precedente (precedência).
        var byId = stops.ToDictionary(s => s.Id);
        var queue = stops.OrderBy(s => s.WindowEnd).ThenBy(s => s.DueAt ?? DateTimeOffset.MaxValue).ThenBy(s => s.Id).ToList();
        var dependents = queue.Where(s => s.PredecessorId is { } p && byId.ContainsKey(p)).GroupBy(s => s.PredecessorId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());
        var sequence = new List<PlanStop>();
        void Push(PlanStop s)
        {
            sequence.Add(s);
            if (dependents.TryGetValue(s.Id, out var deps))
                foreach (var d in deps) Push(d);
        }
        foreach (var s in queue.Where(s => s.PredecessorId is not { } p || !byId.ContainsKey(p))) Push(s);

        for (var n = 0; n < sequence.Count; n++)
        {
            var s = sequence[n];
            if (n >= limits.MaxStops || (limits.Budget is { } budget && watch.Elapsed > budget))
            {
                unassigned.Add(new Unassigned(s.Id, RoutingCodes.Limit, Detail(RoutingCodes.Limit)));
                continue;
            }
            if (s.Point is null)
            {
                unassigned.Add(new Unassigned(s.Id, RoutingCodes.NoCoordinate, Detail(RoutingCodes.NoCoordinate)));
                continue;
            }
            if (usable.Count == 0)
            {
                unassigned.Add(new Unassigned(s.Id, RoutingCodes.NoResource, Detail(RoutingCodes.NoResource)));
                continue;
            }
            int? predRoute = null;
            if (s.PredecessorId is { } pred && byId.ContainsKey(pred))
            {
                if (!where.TryGetValue(pred, out var pr))
                {
                    unassigned.Add(new Unassigned(s.Id, RoutingCodes.Precedence, Detail(RoutingCodes.Precedence)));
                    continue;
                }
                predRoute = pr;
            }

            (int Route, int Pos, int Delta, Simulation Sim)? best = null;
            var failures = new HashSet<string>(StringComparer.Ordinal);
            for (var r = 0; r < usable.Count; r++)
            {
                if (predRoute is { } only && only != r) continue;
                var current = routes[r];
                var from = 0;
                if (predRoute is not null) from = current.FindIndex(x => x.Id == s.PredecessorId) + 1;
                for (var p = from; p <= current.Count; p++)
                {
                    var candidate = new List<PlanStop>(current);
                    candidate.Insert(p, s);
                    var sim = RouteSimulator.Simulate(usable[r].R, candidate, settings, useManualTravel: false);
                    if (!sim.Valid)
                    {
                        foreach (var v in sim.Violations) failures.Add(v.Code);
                        continue;
                    }
                    var delta = sim.TotalMinutes - sims[r].TotalMinutes;
                    if (best is null || delta < best.Value.Delta) best = (r, p, delta, sim);
                }
            }
            if (best is { } b)
            {
                routes[b.Route].Insert(b.Pos, s);
                sims[b.Route] = b.Sim;
                Reindex(where, routes, b.Route);
            }
            else
            {
                var code = failures.Contains(RoutingCodes.Capacity) && !failures.Contains(RoutingCodes.Window) && !failures.Contains(RoutingCodes.Shift)
                    ? RoutingCodes.Capacity
                    : failures.Contains(RoutingCodes.Precedence) && failures.Count == 1 ? RoutingCodes.Precedence : RoutingCodes.Window;
                unassigned.Add(new Unassigned(s.Id, code, Detail(code)));
            }
        }

        // Até duas passagens de troca de vizinhos (determinísticas, só aceitam melhora estrita e factível).
        for (var pass = 0; pass < 2; pass++)
        {
            var improved = false;
            for (var r = 0; r < routes.Count; r++)
            {
                var list = routes[r];
                for (var i = 0; i + 1 < list.Count; i++)
                {
                    var candidate = new List<PlanStop>(list);
                    (candidate[i], candidate[i + 1]) = (candidate[i + 1], candidate[i]);
                    var sim = RouteSimulator.Simulate(usable[r].R, candidate, settings, useManualTravel: false);
                    if (!sim.Valid || sim.TotalMinutes >= sims[r].TotalMinutes) continue;
                    routes[r] = list = candidate;
                    sims[r] = sim;
                    improved = true;
                }
            }
            if (!improved) break;
        }

        // Recursos acima do limite não recebem paradas (o pedido com mais de 30 recursos é recusado na entrada).
        var proposed = new List<ProposedRoute>();
        for (var r = 0; r < usable.Count; r++)
            if (routes[r].Count > 0)
                proposed.Add(new ProposedRoute(usable[r].Index, usable[r].R, routes[r], sims[r]));
        return new Proposal(proposed, unassigned.OrderBy(u => u.StopId).ToList());
    }

    private static void Reindex(Dictionary<Guid, int> where, List<List<PlanStop>> routes, int r)
    {
        foreach (var s in routes[r]) where[s.Id] = r;
    }
}
