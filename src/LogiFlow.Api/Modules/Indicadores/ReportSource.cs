using System.Linq.Expressions;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Entregas;
using LogiFlow.Api.Modules.Operacao;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace LogiFlow.Api.Modules.Indicadores;

/// <summary>Critério validado de um relatório: tipo, portal, recorte local e filtros da família.</summary>
public sealed record ReportCriteria(ReportType Type, bool Client, DateOnly From, DateOnly To, ReportFilter Filter, string? Search);

/// <summary>
/// Origem única das projeções analíticas (RN-20-03/04): relatório paginado, painel e exportação usam o mesmo IQueryable
/// por tipo, com escopo de tenant/filial/cliente (RLS + predicado explícito da filial no alcance), recorte por fuso da
/// filial (início incluído, fim excluído) e os grants originais de cada finalidade.
/// </summary>
public sealed class ReportSource(OpsKit kit, IServiceCatalog services, IFinancialReportReader financial)
{
    private const string DefaultZone = "America/Sao_Paulo";

    private bool Client => kit.ClientPortal;

    /// <summary>Valida tipo, grants e filtros (fora da família → 400) e resolve o recorte.</summary>
    public ReportCriteria Validate(string type, ReportFilter f, string? search)
    {
        var client = Client;
        var t = ReportCatalog.Resolve(type, client);
        var cap = client ? t.ClientCapability : t.AdminCapability;
        if (cap is null || !kit.Rc.Has(cap)) throw Errors.Forbidden();
        void Check(string name, bool present)
        {
            if (present && !t.Allows(name, client))
                throw Errors.Field("/" + name, "desconhecido", "Filtro não aceito por este relatório.");
        }
        Check("branchId", f.BranchId is not null);
        Check("clientId", f.ClientId is not null);
        Check("serviceId", f.ServiceId is not null);
        Check("status", f.Status is not null);
        Check("courierId", f.CourierId is not null);
        Check("dateBasis", f.DateBasis is not null);
        Check("kind", f.Kind is not null);
        if (f.Status is not null && !t.Statuses.Contains(f.Status)) throw Errors.Field("/status", "invalido", "Situação desconhecida para este relatório.");
        if (f.DateBasis is not null and not ("started" or "completed")) throw Errors.Field("/dateBasis", "invalido", "Use started ou completed.");
        if (f.Kind is not null and not ("pickup" or "delivery")) throw Errors.Field("/kind", "invalido", "Use pickup ou delivery.");
        if (f.BranchId is { } b && !kit.InScope(b)) throw Errors.Field("/branchId", "invalido", "Filial fora do seu alcance.");
        if (search is not null && (search.Trim().Length is < 2 or > 120)) throw Errors.Field("/q", "invalido", "A busca deve ter de 2 a 120 caracteres.");
        var (from, to) = ReportRange.Resolve(f.From, f.To, ReportRange.Today(kit.Now));
        return new ReportCriteria(t, client, from, to, f, search?.Trim());
    }

    // ---------------------------------------------------------------------------------------------- recorte por filial

    private sealed record Zones(List<(Guid Id, string Timezone)> Known, bool Others);

    /// <summary>
    /// Filiais do recorte. Administrativo: filiais no alcance (RLS de org.branch + alcance do vínculo), restritas ao filtro.
    /// Cliente: filiais vinculadas (org.fn_client_branches); vínculo histórico de outra filial usa o fuso padrão.
    /// </summary>
    private async Task<Zones> ZonesAsync(Guid? branchId, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        if (Client)
        {
            var list = new List<(Guid, string)>();
            var conn = kit.Db.Database.GetDbConnection();
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = kit.Db.Database.CurrentTransaction?.GetDbTransaction();
            cmd.CommandText = "SELECT branch_id, timezone FROM org.fn_client_branches()";
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) list.Add((r.GetGuid(0), r.GetString(1)));
            return new Zones(list, true);
        }
        var rows = await kit.Db.Branches.AsNoTracking().Where(x => x.TenantId == tenant).Select(x => new { x.Id, x.Timezone }).ToListAsync(ct);
        var known = rows.Where(x => kit.InScope(x.Id) && (branchId is null || x.Id == branchId)).Select(x => (x.Id, x.Timezone)).ToList();
        return new Zones(known, false);
    }

    private static Expression<Func<T, bool>> Cut<T>(Zones z, Expression<Func<T, Guid>> branch, Expression<Func<T, DateTimeOffset>> at, DateOnly from,
        DateOnly to)
    {
        var parts = new List<Expression<Func<T, bool>>> { ReportRange.ByBranch(z.Known, branch, at, from, to) };
        if (z.Others) parts.Add(ReportRange.Between(Not(ReportRange.In(branch, z.Known.Select(k => k.Id).ToList())), at, from, to, SlaMath.Zone(DefaultZone)));
        return parts.OrElse();
    }

    private static Expression<Func<T, bool>> Cut<T>(Zones z, Expression<Func<T, Guid>> branch, Expression<Func<T, DateTimeOffset?>> at, DateOnly from,
        DateOnly to)
    {
        var parts = new List<Expression<Func<T, bool>>> { ReportRange.ByBranch(z.Known, branch, at, from, to) };
        if (z.Others) parts.Add(ReportRange.Between(Not(ReportRange.In(branch, z.Known.Select(k => k.Id).ToList())), at, from, to, SlaMath.Zone(DefaultZone)));
        return parts.OrElse();
    }

    /// <summary>Recorte de período por filial no escopo corrente (painéis: mesma regra dos relatórios).</summary>
    public async Task<Expression<Func<T, bool>>> PeriodAsync<T>(Guid? branchId, Expression<Func<T, Guid>> branch, Expression<Func<T, DateTimeOffset>> at,
        DateOnly from, DateOnly to, CancellationToken ct) => Cut(await ZonesAsync(branchId, ct), branch, at, from, to);

    public async Task<Expression<Func<T, bool>>> PeriodAsync<T>(Guid? branchId, Expression<Func<T, Guid>> branch, Expression<Func<T, DateTimeOffset?>> at,
        DateOnly from, DateOnly to, CancellationToken ct) => Cut(await ZonesAsync(branchId, ct), branch, at, from, to);

    /// <summary>Filiais do alcance (snapshot sem recorte de data), restritas ao filtro.</summary>
    public async Task<Expression<Func<T, bool>>> BranchesAsync<T>(Guid? branchId, Expression<Func<T, Guid>> branch, CancellationToken ct)
    {
        if (Client) return _ => true;
        var z = await ZonesAsync(branchId, ct);
        return ReportRange.In(branch, z.Known.Select(k => k.Id).ToList());
    }

    private static Expression<Func<T, bool>> Not<T>(Expression<Func<T, bool>> e) => Expression.Lambda<Func<T, bool>>(Expression.Not(e.Body), e.Parameters);

    public async Task<List<Guid>?> ServiceIdsAsync(Guid? serviceId, CancellationToken ct)
    {
        if (serviceId is not { } sid) return null;
        var v = await services.FindVersionAsync(sid, ct) ?? throw Errors.Field("/serviceId", "invalido", "Serviço não encontrado.");
        return (await services.VersionsAsync(v.Code, ct)).Select(x => x.Id).ToList();
    }

    private static string Like(string s) => "%" + s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    // ---------------------------------------------------------------------------------------------- projeções por tipo

    public async Task<IQueryable<ReportRecord>> QueryAsync(ReportCriteria c, CancellationToken ct)
    {
        var zones = await ZonesAsync(c.Filter.BranchId, ct);
        var svc = await ServiceIdsAsync(c.Filter.ServiceId, ct);
        return c.Type.Key switch
        {
            "pickups" => Pickups(c, zones, svc),
            "deliveries" => Deliveries(c, zones, svc),
            "custody" => Custody(c, zones),
            "incidents" => Incidents(c, zones, svc),
            "sla" => Sla(c, zones, svc),
            "billing" => Financial(c, zones, invoices: true),
            "commissions" => Financial(c, zones, invoices: false),
            _ => throw Errors.NotFound(),
        };
    }

    private IQueryable<ReportRecord> Pickups(ReportCriteria c, Zones z, List<Guid>? svc)
    {
        var tenant = kit.Tenant;
        var f = c.Filter;
        var q = kit.Db.Pickups.AsNoTracking().Where(p => p.TenantId == tenant);
        if (c.Client) { var cid = kit.Rc.RequireClient(); q = q.Where(p => p.ClientId == cid); }
        q = q.Where(Cut<Pickup>(z, p => p.BranchId, p => p.WindowStart, c.From, c.To));
        if (svc is not null) q = q.Where(p => svc.Contains(p.ServiceId));
        if (f.Status is { } st) q = q.Where(p => p.Status == st);
        if (f.ClientId is { } cl) q = q.Where(p => p.ClientId == cl);
        if (f.CourierId is { } co) q = q.Where(p => p.CourierId == co);
        if (c.Search is { } s) { var like = Like(s); q = q.Where(p => EF.Functions.ILike(p.Ref, like)); }
        return q.Select(p => new ReportRecord
        {
            Id = p.Id, At = p.WindowStart, Ref = p.Ref, WindowStart = p.WindowStart, WindowEnd = p.WindowEnd, CollectedAt = p.CollectedAt, Status = p.Status,
            Volumes = p.CollectedVolumes ?? p.ExpectedVolumes, Municipality = p.OriginAddress.Municipality, BranchId = p.BranchId, ClientId = p.ClientId,
            CourierId = p.CourierId,
        });
    }

    /// <summary>Tentativas vigentes (com algum volume ativo, sem reversões nem resultados compensados) — mesma regra do IExecutionReader.</summary>
    private IQueryable<DeliveryAttempt> ValidAttempts()
    {
        var tenant = kit.Tenant;
        var av = kit.Db.AttemptVolumes;
        return kit.Db.DeliveryAttempts.AsNoTracking()
            .Where(a => a.TenantId == tenant && av.Any(v => v.TenantId == a.TenantId && v.AttemptId == a.Id && v.Active));
    }

    private IQueryable<ReportRecord> Deliveries(ReportCriteria c, Zones z, List<Guid>? svc)
    {
        var f = c.Filter;
        var valid = ValidAttempts();
        var av = kit.Db.AttemptVolumes;
        var volumes = kit.Db.Volumes;
        // Última tentativa vigente da encomenda (corte por ocorridoEm, desempate pelo número da tentativa).
        var last = valid.Where(a => !valid.Any(b => b.ShipmentId == a.ShipmentId &&
                                                    (b.OccurredAt > a.OccurredAt || (b.OccurredAt == a.OccurredAt && b.AttemptNo > a.AttemptNo))));
        if (c.Client) { var cid = kit.Rc.RequireClient(); last = last.Where(a => a.ClientId == cid); }
        last = last.Where(Cut<DeliveryAttempt>(z, a => a.BranchId, a => a.OccurredAt, c.From, c.To));
        if (f.ClientId is { } cl) last = last.Where(a => a.ClientId == cl);
        if (f.CourierId is { } co) last = last.Where(a => a.CourierId == co);
        var q = from a in last
                join s in kit.Db.Shipments.AsNoTracking() on new { a.TenantId, Id = a.ShipmentId } equals new { s.TenantId, s.Id }
                select new { a, s };
        if (svc is not null) q = q.Where(x => svc.Contains(x.s.ServiceId));
        if (f.Status is { } st) q = q.Where(x => x.s.TrackingState == st);
        if (c.Search is { } term)
        {
            var upper = term.ToUpperInvariant();
            var like = Like(term);
            q = q.Where(x => x.s.TrackingCode == upper || EF.Functions.ILike(x.s.Ref, like));
        }
        return q.Select(x => new ReportRecord
        {
            Id = x.s.Id, At = x.a.OccurredAt, Ref = x.s.Ref, TrackingCode = x.s.TrackingCode, OccurredAt = x.a.OccurredAt, Status = x.s.TrackingState,
            AttemptedVolumes = av.Where(v => v.TenantId == x.s.TenantId && v.ShipmentId == x.s.Id && v.Active).Select(v => v.VolumeId).Distinct().Count(),
            DeliveredVolumes = volumes.Count(v => v.TenantId == x.s.TenantId && v.ShipmentId == x.s.Id && v.State == VolumeStates.Delivered),
            Attempts = valid.Count(b => b.ShipmentId == x.s.Id),
            Municipality = x.s.DestinationAddress.Municipality, BranchId = x.s.BranchId, ClientId = x.s.ClientId, CourierId = x.a.CourierId,
        });
    }

    /// <summary>Fotografia corrente (datas aceitas só pela consistência do envelope): filial corrente da posse.</summary>
    private IQueryable<ReportRecord> Custody(ReportCriteria c, Zones z)
    {
        var tenant = kit.Tenant;
        var f = c.Filter;
        var states = ReportCatalog.CustodyStatuses.ToList();
        var q = kit.Db.Volumes.AsNoTracking().Where(v => v.TenantId == tenant && states.Contains(v.State));
        var ids = z.Known.Select(k => k.Id).ToList();
        q = q.Where(ReportRange.In<Volume>(v => v.HolderBranchId ?? v.BranchId, ids));
        if (f.Status is { } st) q = q.Where(v => v.State == st);
        if (f.ClientId is { } cl) q = q.Where(v => v.ClientId == cl);
        if (c.Search is { } s) { var upper = s.ToUpperInvariant(); q = q.Where(v => v.Code.StartsWith(upper)); }
        return q.Select(v => new ReportRecord
        {
            Id = v.Id, At = v.LastMovementAt ?? v.CreatedAt, VolumeCode = v.Code, Status = v.State, LastMovedAt = v.LastMovementAt,
            DepotId = v.HolderKind == HolderKinds.Depot ? v.HolderId : null, HolderKind = v.HolderKind, BranchId = v.HolderBranchId ?? v.BranchId,
            ClientId = v.ClientId,
        });
    }

    private IQueryable<ReportRecord> Incidents(ReportCriteria c, Zones z, List<Guid>? svc)
    {
        var tenant = kit.Tenant;
        var f = c.Filter;
        var client = c.Client;
        var q = kit.Db.Incidents.AsNoTracking().Where(i => i.TenantId == tenant);
        if (client) { var cid = kit.Rc.RequireClient(); q = q.Where(i => i.ClientId == cid && i.PublishedAt != null); }
        q = q.Where(Cut<Incident>(z, i => i.BranchId, i => i.OccurredAt, c.From, c.To));
        if (f.Status == "active") q = q.Where(i => i.Status != IncidentStates.Resolved);
        else if (f.Status is { } st) q = q.Where(i => i.Status == st);
        if (f.ClientId is { } cl) q = q.Where(i => i.ClientId == cl);
        var j = from i in q
                join s in kit.Db.Shipments.AsNoTracking() on new { i.TenantId, Id = i.ShipmentId } equals new { s.TenantId, s.Id }
                select new { i, s };
        if (svc is not null) j = j.Where(x => svc.Contains(x.s.ServiceId));
        if (c.Search is { } term)
        {
            var upper = term.ToUpperInvariant();
            var like = Like(term);
            j = j.Where(x => x.s.TrackingCode == upper || EF.Functions.ILike(x.s.Ref, like));
        }
        return j.Select(x => new ReportRecord
        {
            Id = x.i.Id, At = x.i.OccurredAt, Ref = x.s.Ref, OccurredAt = x.i.OccurredAt,
            Reason = client ? (x.i.PublicLabel ?? x.i.Label) : x.i.Label, Status = x.i.Status, PublicMessage = x.i.PublicMessage,
            Severity = client ? null : x.i.Severity, BranchId = x.i.BranchId, ClientId = x.i.ClientId,
        });
    }

    /// <summary>
    /// SLA: corte pelo início do relógio (dateBasis=started, padrão) ou pela conclusão (completed, usado pelo indicador de
    /// pontualidade). Pontualidade só para desfecho integral (entrega de todos os volumes ou coleta realizada); fechar
    /// exatamente no vencimento é pontual.
    /// </summary>
    private IQueryable<ReportRecord> Sla(ReportCriteria c, Zones z, List<Guid>? svc)
    {
        var tenant = kit.Tenant;
        var f = c.Filter;
        var now = kit.Now;
        var completed = f.DateBasis == "completed";
        var shipments = kit.Db.Shipments;
        var pickups = kit.Db.Pickups;
        var volumes = kit.Db.Volumes;
        var q = kit.Db.SlaClocks.AsNoTracking().Where(x => x.TenantId == tenant);
        if (c.Client)
        {
            var cid = kit.Rc.RequireClient();
            q = q.Where(x => x.ClientId == cid);
            if (!kit.Rc.Has("coletas.read-client")) q = q.Where(x => x.PickupId == null);
        }
        q = completed
            ? q.Where(Cut<SlaClock>(z, x => x.BranchId, x => x.CompletedAt, c.From, c.To))
            : q.Where(Cut<SlaClock>(z, x => x.BranchId, x => x.StartsAt, c.From, c.To));
        if (f.Status is { } st) q = SlaService.WhereStatus(q, st, now);
        if (f.Kind == "pickup") q = q.Where(x => x.PickupId != null);
        if (f.Kind == "delivery") q = q.Where(x => x.ShipmentId != null);
        if (f.ClientId is { } cl) q = q.Where(x => x.ClientId == cl);
        if (svc is not null)
            q = q.Where(x => shipments.Any(s => s.TenantId == x.TenantId && s.Id == x.ShipmentId && svc.Contains(s.ServiceId)) ||
                             pickups.Any(p => p.TenantId == x.TenantId && p.Id == x.PickupId && svc.Contains(p.ServiceId)));
        if (c.Search is { } term)
        {
            var upper = term.ToUpperInvariant();
            var like = Like(term);
            q = q.Where(x => shipments.Any(s => s.TenantId == x.TenantId && s.Id == x.ShipmentId && (s.TrackingCode == upper || EF.Functions.ILike(s.Ref, like))) ||
                             pickups.Any(p => p.TenantId == x.TenantId && p.Id == x.PickupId && EF.Functions.ILike(p.Ref, like)));
        }
        var rows = q.Select(x => new
        {
            x,
            Eligible = x.Status == SlaStatuses.Completed && x.CompletedAt != null &&
                       (x.PickupId != null
                           ? pickups.Any(p => p.TenantId == x.TenantId && p.Id == x.PickupId && p.Status == PickupStates.Collected)
                           : volumes.Any(v => v.TenantId == x.TenantId && v.ShipmentId == x.ShipmentId) &&
                             !volumes.Any(v => v.TenantId == x.TenantId && v.ShipmentId == x.ShipmentId && v.State != VolumeStates.Delivered)),
        });
        return rows.Select(r => new ReportRecord
        {
            Id = r.x.ShipmentId ?? r.x.PickupId ?? r.x.Id,
            At = completed ? r.x.CompletedAt ?? r.x.StartsAt : r.x.StartsAt,
            Ref = r.x.ShipmentId != null
                ? shipments.Where(s => s.TenantId == r.x.TenantId && s.Id == r.x.ShipmentId).Select(s => s.Ref).FirstOrDefault()
                : pickups.Where(p => p.TenantId == r.x.TenantId && p.Id == r.x.PickupId).Select(p => p.Ref).FirstOrDefault(),
            Kind = r.x.PickupId != null ? "pickup" : "delivery",
            StartsAt = r.x.StartsAt, OriginalDueAt = r.x.OriginalDueAt, EffectiveDueAt = r.x.EffectiveDueAt, CompletedAt = r.x.CompletedAt,
            Status = r.x.Status != SlaStatuses.Active ? r.x.Status
                : r.x.EffectiveDueAt < now ? SlaStatuses.Overdue
                : (r.x.RiskAt ?? r.x.EffectiveDueAt) <= now ? SlaStatuses.AtRisk : SlaStatuses.Active,
            OnTimeOriginal = r.Eligible ? r.x.CompletedAt <= r.x.OriginalDueAt : null,
            OnTimeEffective = r.Eligible ? r.x.CompletedAt <= r.x.EffectiveDueAt : null,
            BranchId = r.x.BranchId, ClientId = r.x.ClientId,
        });
    }

    private IQueryable<ReportRecord> Financial(ReportCriteria c, Zones z, bool invoices)
    {
        if (!financial.Available) throw ClosedFinancialReportReader.Unavailable();
        var f = c.Filter;
        var criteria = new FinancialCriteria(c.Client, c.Client ? kit.Rc.RequireClient() : f.ClientId, f.BranchId, f.Status, f.CourierId);
        var q = invoices ? financial.Invoices(criteria) : financial.Commissions(criteria);
        if (c.Client) { var cid = kit.Rc.RequireClient(); q = q.Where(r => r.ClientId == cid); }
        q = q.Where(Cut<ReportRecord>(z, r => r.BranchId, r => r.At, c.From, c.To));
        if (f.Status is { } st) q = q.Where(r => r.Status == st);
        if (f.ClientId is { } cl) q = q.Where(r => r.ClientId == cl);
        if (f.CourierId is { } co) q = q.Where(r => r.CourierId == co);
        if (c.Search is { } s) { var like = Like(s); q = q.Where(r => r.Number != null && EF.Functions.ILike(r.Number, like)); }
        return q;
    }
}
