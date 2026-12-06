using System.Globalization;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Custodia;
using LogiFlow.Api.Modules.Entregas;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Api.Modules.Roteirizacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Indicadores;

/// <summary>
/// Painéis (EP-20-07/08, RN-20-03): cada métrica reporta atualizadoEm, numerador/denominador e o link do relatório com os
/// mesmos filtros (mesma projeção de <see cref="ReportSource"/>); proporções com denominador zero têm valor nulo.
/// Contadores de fila (pendências) são fotografia corrente do escopo.
/// </summary>
public sealed class DashboardService(ReportSource source, OpsKit kit)
{
    private const int RecentCount = 10;

    private bool Has(string cap) => kit.Rc.Has(cap);

    public static Metric Count(string key, string label, long n, string? url) => new(key, label, n, null, null, "count", url);

    /// <summary>Proporção com 4 casas; denominador zero → valor nulo (“Sem entregas no período”).</summary>
    public static Metric Ratio(string key, string label, long numerator, long denominator, string? url) =>
        new(key, label, denominator == 0 ? null : Math.Round((decimal)numerator / denominator, 4), numerator, denominator, "ratio", url);

    public static string Url(string basePath, params (string Key, object? Value)[] q)
    {
        var parts = q.Where(x => x.Value is not null).Select(x => x.Key + "=" + Uri.EscapeDataString(x.Value switch
        {
            DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            _ => x.Value!.ToString()!,
        }));
        var s = string.Join('&', parts);
        return s.Length == 0 ? basePath : basePath + "?" + s;
    }

    private async Task<IQueryable<ReportRecord>> Report(string type, ReportFilter f, CancellationToken ct) =>
        await source.QueryAsync(source.Validate(type, f, null), ct);

    // ------------------------------------------------------------------------------------------------- administrativo

    public async Task<Dashboard> AdminAsync(DateOnly? from, DateOnly? to, Guid? branchId, Guid? serviceId, CancellationToken ct)
    {
        var (f, t) = ReportRange.Resolve(from, to, ReportRange.Today(kit.Now));
        if (branchId is { } b0 && !kit.InScope(b0)) throw Errors.Field("/branchId", "invalido", "Filial fora do seu alcance.");
        var tenant = kit.Tenant;
        var now = kit.Now;
        var metrics = new List<Metric>();
        var pending = new List<PendingItem>();
        const string R = "/admin/indicadores/relatorios";
        (string, object?)[] Common(string type, params (string, object?)[] extra) =>
            [("type", type), ("from", f), ("to", t), ("branchId", branchId), .. extra];

        if (Has("coletas.read"))
        {
            var q = await Report("pickups", new ReportFilter(f, t, branchId, ServiceId: serviceId), ct);
            metrics.Add(Count("pickups", "Coletas no período", await q.LongCountAsync(ct), Url(R, Common("pickups", ("serviceId", serviceId)))));
            var divergent = await Report("pickups", new ReportFilter(f, t, branchId, ServiceId: serviceId, Status: PickupStates.Collected), ct);
            var ids = divergent.Select(r => r.Id);
            var n = await kit.Db.Pickups.AsNoTracking().LongCountAsync(p => p.TenantId == tenant && ids.Contains(p.Id) && p.DiscrepancyReason != null, ct);
            metrics.Add(Count("pickupDivergences", "Coletas com divergência de contagem", n,
                Url(R, Common("pickups", ("serviceId", serviceId), ("status", PickupStates.Collected)))));
            var requested = await kit.Db.Pickups.AsNoTracking().Where(await source.BranchesAsync<Pickup>(branchId, p => p.BranchId, ct))
                .CountAsync(p => p.TenantId == tenant && p.Status == PickupStates.Requested, ct);
            pending.Add(new PendingItem("pickups-requested", requested, Url("/admin/operacao/coletas", ("status", PickupStates.Requested), ("branchId", branchId))));
        }
        if (Has("encomendas.read"))
        {
            var requested = await kit.Db.Shipments.AsNoTracking().Where(await source.BranchesAsync<Shipment>(branchId, s => s.BranchId, ct))
                .CountAsync(s => s.TenantId == tenant && s.TrackingState == ShipmentStates.Requested, ct);
            pending.Add(new PendingItem("shipments-requested", requested, Url("/admin/operacao/encomendas", ("status", ShipmentStates.Requested), ("branchId", branchId))));
        }
        if (Has("custodia.read"))
        {
            var q = await Report("custody", new ReportFilter(f, t, branchId), ct);
            metrics.Add(Count("custodyVolumes", "Volumes em custódia (agora)", await q.LongCountAsync(ct), Url(R, ("type", "custody"), ("branchId", branchId))));
        }
        if (Has("expedicao.read"))
        {
            var n = await kit.Db.Dispatches.AsNoTracking().Where(await source.BranchesAsync<Dispatch>(branchId, d => d.BranchId, ct))
                .CountAsync(d => d.TenantId == tenant && (d.Status == DispatchStates.Open || d.Status == DispatchStates.Checked), ct);
            metrics.Add(Count("dispatchPending", "Expedição pendente", n, Url("/admin/operacao/expedicao", ("branchId", branchId))));
            pending.Add(new PendingItem("dispatch-pending", n, Url("/admin/operacao/expedicao", ("branchId", branchId))));
        }
        if (Has("romaneios.read"))
        {
            var n = await kit.Db.Manifests.AsNoTracking().Where(await source.BranchesAsync<Manifest>(branchId, m => m.BranchId, ct))
                .CountAsync(m => m.TenantId == tenant && m.Status == ManifestStates.Executing, ct);
            metrics.Add(Count("manifestsExecuting", "Romaneios em execução", n, Url("/admin/operacao/romaneios", ("status", ManifestStates.Executing), ("branchId", branchId))));
        }
        if (Has("indicadores.read-sla"))
        {
            var basis = new ReportFilter(f, t, branchId, ServiceId: serviceId, Status: SlaStatuses.Completed, DateBasis: "completed", Kind: "delivery");
            var q = await Report("sla", basis, ct);
            var drill = Url(R, Common("sla", ("serviceId", serviceId), ("status", SlaStatuses.Completed), ("dateBasis", "completed"), ("kind", "delivery")));
            var den = await q.LongCountAsync(r => r.OnTimeOriginal != null, ct);
            metrics.Add(Ratio("onTimeOriginal", "Entregas no prazo (prazo original)", await q.LongCountAsync(r => r.OnTimeOriginal == true, ct), den, drill));
            var denE = await q.LongCountAsync(r => r.OnTimeEffective != null, ct);
            metrics.Add(Ratio("onTimeEffective", "Entregas no prazo (prazo efetivo)", await q.LongCountAsync(r => r.OnTimeEffective == true, ct), denE, drill));
            foreach (var (st, key, label) in new[]
                     {
                         (SlaStatuses.Overdue, "slaOverdue", "Prazos atrasados em aberto"), (SlaStatuses.AtRisk, "slaAtRisk", "Prazos em risco"),
                         (SlaStatuses.Paused, "slaPaused", "Prazos pausados"), (SlaStatuses.Canceled, "canceled", "Cancelamentos"),
                     })
            {
                var sq = await Report("sla", new ReportFilter(f, t, branchId, ServiceId: serviceId, Status: st), ct);
                metrics.Add(Count(key, label, await sq.LongCountAsync(ct), Url(R, Common("sla", ("serviceId", serviceId), ("status", st)))));
            }
            // Fila: fotografia de todos os relógios abertos do escopo (sem recorte de período).
            var clocks = kit.Db.SlaClocks.AsNoTracking().Where(c => c.TenantId == tenant).Where(await source.BranchesAsync<SlaClock>(branchId, c => c.BranchId, ct));
            pending.Add(new PendingItem("sla-overdue", await SlaService.WhereStatus(clocks, SlaStatuses.Overdue, now).CountAsync(ct),
                Url("/admin/indicadores/sla", ("status", SlaStatuses.Overdue), ("branchId", branchId))));
            pending.Add(new PendingItem("sla-at-risk", await SlaService.WhereStatus(clocks, SlaStatuses.AtRisk, now).CountAsync(ct),
                Url("/admin/indicadores/sla", ("status", SlaStatuses.AtRisk), ("branchId", branchId))));
        }
        if (Has("entregas.read"))
        {
            var q = await Report("deliveries", new ReportFilter(f, t, branchId, ServiceId: serviceId, Status: ShipmentStates.Delivered), ct);
            metrics.Add(Ratio("firstAttempt", "Entregues na primeira tentativa", await q.LongCountAsync(r => r.Attempts == 1, ct), await q.LongCountAsync(ct),
                Url(R, Common("deliveries", ("serviceId", serviceId), ("status", ShipmentStates.Delivered)))));
            foreach (var (st, key, label) in new[] { (ShipmentStates.ClosedPartially, "partial", "Encerradas parcialmente"), (ShipmentStates.Returned, "returned", "Devolvidas") })
            {
                var dq = await Report("deliveries", new ReportFilter(f, t, branchId, ServiceId: serviceId, Status: st), ct);
                metrics.Add(Count(key, label, await dq.LongCountAsync(ct), Url(R, Common("deliveries", ("serviceId", serviceId), ("status", st)))));
            }
        }
        if (Has("ocorrencias.read"))
        {
            var q = await Report("incidents", new ReportFilter(f, t, branchId, ServiceId: serviceId, Status: "active"), ct);
            var n = await q.LongCountAsync(ct);
            metrics.Add(Count("openIncidents", "Ocorrências abertas", n, Url(R, Common("incidents", ("serviceId", serviceId), ("status", "active")))));
            var open = await kit.Db.Incidents.AsNoTracking().Where(await source.BranchesAsync<Incident>(branchId, i => i.BranchId, ct))
                .CountAsync(i => i.TenantId == tenant && i.Status != IncidentStates.Resolved, ct);
            pending.Add(new PendingItem("incidents-open", open, Url("/admin/operacao/ocorrencias", ("status", "active"), ("branchId", branchId))));
        }
        if (Has("reversa.read"))
        {
            var lost = await kit.Db.Movements.AsNoTracking()
                .Where(await source.PeriodAsync<Movement>(branchId, m => m.BranchId, m => m.OccurredAt, f, t, ct))
                .LongCountAsync(m => m.TenantId == tenant && m.ToKind == HolderKinds.Lost && m.ReversesId == null &&
                                     !kit.Db.Movements.Any(x => x.TenantId == m.TenantId && x.ReversesId == m.Id), ct);
            metrics.Add(Count("lostVolumes", "Volumes perdidos", lost, Url("/admin/operacao/reversa", ("kind", ReverseKinds.Loss), ("branchId", branchId))));
            var resolved = kit.Db.ReverseVolumes.AsNoTracking().Where(v => v.TenantId == tenant && v.Active)
                .Where(await source.PeriodAsync<ReverseVolume>(branchId, v => v.BranchId, v => v.ResolvedAt, f, t, ct));
            foreach (var (kind, key, label) in new[] { (ReverseKinds.Return, "returns", "devolução"), (ReverseKinds.Redelivery, "redeliveries", "reentrega") })
            {
                var mine = resolved.Where(v => kit.Db.ReverseCases.Any(c => c.TenantId == v.TenantId && c.Id == v.CaseId && c.Kind == kind));
                var url = Url("/admin/operacao/reversa", ("kind", kind), ("branchId", branchId));
                metrics.Add(Count(key + "Cases", $"Casos de {label} com conclusão", await mine.Select(v => v.CaseId).Distinct().LongCountAsync(ct), url));
                metrics.Add(Count(key + "Volumes", $"Volumes resolvidos por {label}", await mine.LongCountAsync(ct), url));
            }
        }

        var recent = new List<EventView>();
        if (Has("encomendas.read"))
        {
            var rows = await kit.Db.ShipmentEvents.AsNoTracking().Where(e => e.TenantId == tenant)
                .Where(await source.BranchesAsync<ShipmentEvent>(branchId, e => e.BranchId, ct))
                .OrderByDescending(e => e.RecordedAt).ThenByDescending(e => e.Sequence).Take(RecentCount).ToListAsync(ct);
            recent = rows.Select(e => OpsKit.ToEventView(e.Id, e.Sequence, e.EventType, e.OccurredAt, e.RecordedAt, e.ActorId, e.SourceId, e.PayloadJson)).ToList();
        }
        return new Dashboard(now, metrics, pending, recent, f, t);
    }

    // ------------------------------------------------------------------------------------------------- cliente

    public async Task<ClientDashboard> ClientAsync(DateOnly? from, DateOnly? to, Guid? serviceId, CancellationToken ct)
    {
        var (f, t) = ReportRange.Resolve(from, to, ReportRange.Today(kit.Now));
        var tenant = kit.Tenant;
        var client = kit.Rc.RequireClient();
        var now = kit.Now;
        var metrics = new List<Metric>();
        var pending = new List<PendingItem>();
        const string R = "/cliente/relatorios";
        (string, object?)[] Common(string type, params (string, object?)[] extra) => [("type", type), ("from", f), ("to", t), ("serviceId", serviceId), .. extra];
        var svc = await source.ServiceIdsAsync(serviceId, ct); // mesmo agrupamento por código de serviço dos relatórios

        if (Has("encomendas.read-client"))
        {
            var created = kit.Db.Shipments.AsNoTracking().Where(s => s.TenantId == tenant && s.ClientId == client)
                .Where(await source.PeriodAsync<Shipment>(null, s => s.BranchId, s => s.CreatedAt, f, t, ct));
            if (svc is not null) created = created.Where(s => svc.Contains(s.ServiceId));
            metrics.Add(Count("requests", "Solicitações no período", await created.LongCountAsync(ct), "/cliente/encomendas"));
            var transit = kit.Db.Shipments.AsNoTracking().Where(s => s.TenantId == tenant && s.ClientId == client && s.TrackingState == ShipmentStates.InOperation);
            if (svc is not null) transit = transit.Where(s => svc.Contains(s.ServiceId));
            metrics.Add(Count("inTransit", "Em trânsito (agora)", await transit.LongCountAsync(ct), Url("/cliente/encomendas", ("status", ShipmentStates.InOperation))));
            var delivered = await Report("deliveries", new ReportFilter(f, t, ServiceId: serviceId, Status: ShipmentStates.Delivered), ct);
            metrics.Add(Count("delivered", "Entregues no período", await delivered.LongCountAsync(ct), Url(R, Common("deliveries", ("status", ShipmentStates.Delivered)))));
            var sla = await Report("sla", new ReportFilter(f, t, ServiceId: serviceId, Status: SlaStatuses.Completed, DateBasis: "completed", Kind: "delivery"), ct);
            metrics.Add(Ratio("onTime", "Entregas no prazo", await sla.LongCountAsync(r => r.OnTimeOriginal == true, ct), await sla.LongCountAsync(r => r.OnTimeOriginal != null, ct),
                Url(R, Common("sla", ("status", SlaStatuses.Completed), ("dateBasis", "completed"), ("kind", "delivery")))));
            var requested = await kit.Db.Shipments.AsNoTracking().CountAsync(s => s.TenantId == tenant && s.ClientId == client && s.TrackingState == ShipmentStates.Requested, ct);
            pending.Add(new PendingItem("shipments-requested", requested, Url("/cliente/encomendas", ("status", ShipmentStates.Requested))));
        }
        if (Has("coletas.read-client"))
        {
            var q = await Report("pickups", new ReportFilter(f, t, ServiceId: serviceId), ct);
            metrics.Add(Count("pickups", "Coletas no período", await q.LongCountAsync(ct), Url(R, Common("pickups"))));
        }
        if (Has("ocorrencias.read-client"))
        {
            var n = await kit.Db.Incidents.AsNoTracking().CountAsync(i => i.TenantId == tenant && i.ClientId == client && i.PublishedAt != null &&
                                                                         i.Status == IncidentStates.AwaitingClient, ct);
            metrics.Add(Count("actionsRequired", "Ações requeridas", n, Url("/cliente/ocorrencias", ("needsAction", "true"))));
            pending.Add(new PendingItem("actions-required", n, Url("/cliente/ocorrencias", ("needsAction", "true"))));
        }

        var recent = new List<ClientEventView>();
        if (Has("encomendas.read-client"))
        {
            var rows = await kit.Db.ShipmentEvents.AsNoTracking().Where(e => e.TenantId == tenant && e.ClientId == client && e.PublicJson != null)
                .OrderByDescending(e => e.RecordedAt).ThenByDescending(e => e.Sequence).Take(RecentCount)
                .Select(e => new { e.EventType, e.OccurredAt, e.PublicJson }).ToListAsync(ct);
            recent = rows.Select(e => OpsKit.ToClientEventView(e.EventType, e.OccurredAt, e.PublicJson!)).ToList();
        }
        return new ClientDashboard(now, metrics, pending, recent, f, t);
    }
}
