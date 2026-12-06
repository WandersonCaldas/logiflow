using System.Globalization;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Operacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Roteirizacao;

/// <summary>
/// Sondas do PK-03 implementadas pelo PK-08 (Cadastros/Contracts.cs). Rodam no escopo RLS do ator: listam só rotas e
/// reservas visíveis a ele (type "route" para rotas, "pickup" para atribuição manual de coleta).
/// </summary>
public sealed class RoutingProbes(OpsKit kit) : IFleetDependencyProbe, IRouteConflictProbe
{
    private static readonly string[] Active = [RouteStates.Published, RouteStates.Executing];

    private static string Label(Route r) => $"Rota de {r.ServiceDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} ({r.Status})";

    /// <summary>RN-05-02 · inativar entregador/veículo: rotas publicadas ou em rota e reservas ativas futuras.</summary>
    private async Task<IReadOnlyList<CadastroDependency>> ForResourceAsync(string kind, Guid id, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var now = kit.Now;
        var routes = await kit.Db.Set<Route>().AsNoTracking()
            .Where(r => r.TenantId == tenant && Active.Contains(r.Status) && (kind == "courier" ? r.CourierId == id : r.VehicleId == id))
            .OrderBy(r => r.WindowStart).Take(20).ToListAsync(ct);
        var deps = routes.Select(r => new CadastroDependency("route", r.Id, Label(r))).ToList();
        var pickups = await kit.Db.Set<RouteReservation>().AsNoTracking()
            .Where(x => x.TenantId == tenant && x.Active && x.PickupId != null && x.ResourceKind == kind && x.ResourceId == id && x.RangeEnd > now)
            .Select(x => x.PickupId!.Value).Distinct().ToListAsync(ct);
        if (pickups.Count > 0) deps.Add(new CadastroDependency("pickup", null, "Coleta atribuída manualmente", pickups.Count));
        return deps;
    }

    public Task<IReadOnlyList<CadastroDependency>> ForCourierAsync(Guid courierId, CancellationToken ct) => ForResourceAsync("courier", courierId, ct);

    public Task<IReadOnlyList<CadastroDependency>> ForVehicleAsync(Guid vehicleId, CancellationToken ct) => ForResourceAsync("vehicle", vehicleId, ct);

    /// <summary>RN-05-02 · bloqueio que colide com rota publicada/em rota no intervalo → 409 lista as rotas.</summary>
    public async Task<IReadOnlyList<CadastroDependency>> ConflictsAsync(Guid? courierId, Guid? vehicleId, DateTimeOffset startAt, DateTimeOffset endAt,
        CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var routes = await kit.Db.Set<Route>().AsNoTracking()
            .Where(r => r.TenantId == tenant && Active.Contains(r.Status) &&
                        ((courierId != null && r.CourierId == courierId) || (vehicleId != null && r.VehicleId == vehicleId)) &&
                        r.WindowStart < endAt && r.WindowEnd > startAt)
            .OrderBy(r => r.WindowStart).Take(20).ToListAsync(ct);
        return routes.Select(r => new CadastroDependency("route", r.Id, Label(r))).ToList();
    }
}
