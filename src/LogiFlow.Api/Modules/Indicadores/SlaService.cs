using System.Globalization;
using System.Linq.Expressions;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Operacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Indicadores;

/// <summary>
/// Extensão do relógio do PK-04 (<see cref="ISlaClockExtension"/>): limiar de risco no início e pausa aberta completada no
/// término/cancelamento, com o novo prazo efetivo gravado no mesmo commit do desfecho.
/// </summary>
public sealed class SlaClockExtension(SlaCalendars calendars, OpsKit kit) : ISlaClockExtension
{
    public void OnStarted(SlaClock clock, SlaPolicySnapshot policy, TimeZoneInfo zone) =>
        clock.RiskAt = SlaMath.RiskAt(clock.StartsAt, clock.EffectiveDueAt, policy.AlertMinutes, policy.Mode, policy.Calendar, zone);

    public async Task OnClosingAsync(SlaClock clock, DateTimeOffset at, CancellationToken ct)
    {
        if (clock.Status != SlaStatuses.Paused) return;
        var tenant = kit.Tenant;
        var open = await kit.Db.Set<SlaPause>().SingleOrDefaultAsync(p => p.TenantId == tenant && p.ClockId == clock.Id && p.EndsAt == null, ct);
        if (open is null) return;
        open.EndsAt = at < open.StartsAt ? open.StartsAt : at;
        open.ResumeReason = "Encerramento do relógio";
        open.ResumedBy = kit.Rc.MembershipId;
        await calendars.RecomputeAsync(clock, ct, closing: open);
    }
}

/// <summary>Política e calendário fixados no relógio (versões imutáveis) e recálculo do prazo efetivo.</summary>
public sealed class SlaCalendars(OpsKit kit)
{
    public sealed record Fixed(SlaPolicy Policy, CalendarSnapshot Calendar, TimeZoneInfo Zone);

    private readonly Dictionary<(Guid, Guid), CalendarSnapshot> _calendars = [];
    private readonly Dictionary<Guid, SlaPolicy> _policies = [];

    public async Task<Fixed> ForAsync(SlaClock c, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        if (!_policies.TryGetValue(c.PolicyId, out var policy))
        {
            policy = await kit.Db.SlaPolicies.AsNoTracking().SingleAsync(p => p.TenantId == tenant && p.Id == c.PolicyId, ct);
            _policies[c.PolicyId] = policy;
        }
        if (!_calendars.TryGetValue((tenant, c.CalendarId), out var cal))
        {
            var row = await kit.Db.Calendars.AsNoTracking().SingleAsync(x => x.TenantId == tenant && x.Id == c.CalendarId, ct);
            cal = CalendarSnapshot.From(row);
            _calendars[(tenant, c.CalendarId)] = cal;
        }
        return new Fixed(policy, cal, SlaMath.Zone(c.Timezone));
    }

    /// <summary>
    /// Prazo efetivo = original + minutos elegíveis congelados nas pausas encerradas (RN-20-02); limiar de risco refeito e
    /// alerta rearmado quando o prazo efetivo muda. <paramref name="closing"/> é a pausa encerrada ainda não gravada.
    /// </summary>
    public async Task RecomputeAsync(SlaClock c, CancellationToken ct, SlaPause? closing = null)
    {
        var tenant = kit.Tenant;
        var f = await ForAsync(c, ct);
        var closed = await kit.Db.Set<SlaPause>().Where(p => p.TenantId == tenant && p.ClockId == c.Id && p.EndsAt != null)
            .Select(p => new { p.Id, p.StartsAt, EndsAt = p.EndsAt!.Value }).ToListAsync(ct);
        var intervals = closed.Where(p => closing is null || p.Id != closing.Id).Select(p => (p.StartsAt, p.EndsAt)).ToList();
        if (closing is { EndsAt: { } end })
        {
            intervals.Add((closing.StartsAt, end));
            closing.FrozenMinutes = (int)SlaMath.Eligible(closing.StartsAt, end, f.Policy.Mode, f.Calendar, f.Zone);
        }
        var before = c.EffectiveDueAt;
        c.EffectiveDueAt = SlaMath.EffectiveDue(c.OriginalDueAt, intervals, f.Policy.Mode, f.Calendar, f.Zone, out var frozen);
        c.PausedMinutes = (int)frozen;
        c.RiskAt = SlaMath.RiskAt(c.StartsAt, c.EffectiveDueAt, f.Policy.AlertMinutes, f.Policy.Mode, f.Calendar, f.Zone);
        if (c.EffectiveDueAt != before) c.AlertedAt = null;
        if (closing is not null && c.EffectiveDueAt != before)
        {
            kit.Audit.Record("indicadores.sla.prazo", "sla_clock", c.Id,
                [new FieldChange("effectiveDueAt", Iso(before), Iso(c.EffectiveDueAt)), new FieldChange("pausedMinutes", null, c.PausedMinutes.ToString(CultureInfo.InvariantCulture))],
                branchId: c.BranchId, clientId: c.ClientId);
        }
    }

    public static string Iso(DateTimeOffset at) => at.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
}

/// <summary>M20 · acompanhamento de SLA (EP-20-01), pausa (EP-20-05) e retomada (EP-20-06).</summary>
public sealed class SlaService(OpsKit kit, SlaCalendars calendars, IServiceCatalog services)
{
    private static readonly Dictionary<string, Expression<Func<SlaClock, object>>> Sort = new()
    {
        ["createdAt"] = c => c.CreatedAt, ["startsAt"] = c => c.StartsAt, ["effectiveDueAt"] = c => c.EffectiveDueAt,
        ["originalDueAt"] = c => c.OriginalDueAt, ["status"] = c => c.Status,
    };

    private Guid Tenant => kit.Tenant;

    /// <summary>
    /// Filtro de estado pela projeção (mesma regra de <see cref="SlaStatuses.Project"/>): atrasado e em risco só para
    /// relógios ativos; "active" significa ativo fora do limiar de risco.
    /// </summary>
    public static IQueryable<SlaClock> WhereStatus(IQueryable<SlaClock> q, string status, DateTimeOffset now) => status switch
    {
        SlaStatuses.Overdue => q.Where(c => c.Status == SlaStatuses.Active && c.EffectiveDueAt < now),
        SlaStatuses.AtRisk => q.Where(c => c.Status == SlaStatuses.Active && c.EffectiveDueAt >= now && (c.RiskAt ?? c.EffectiveDueAt) <= now),
        SlaStatuses.Active => q.Where(c => c.Status == SlaStatuses.Active && (c.RiskAt ?? c.EffectiveDueAt) > now),
        _ => q.Where(c => c.Status == status),
    };

    /// <summary>IDs de todas as versões do serviço (filtro por serviço agrupa as versões do mesmo código).</summary>
    public async Task<List<Guid>> ServiceVersionIdsAsync(Guid serviceId, CancellationToken ct)
    {
        var v = await services.FindVersionAsync(serviceId, ct) ?? throw Errors.Field("/query/serviceId", "invalido", "Serviço não encontrado.");
        return (await services.VersionsAsync(v.Code, ct)).Select(x => x.Id).ToList();
    }

    public async Task<Page<SlaView>> ListAsync(PageQuery page, Guid? branchId, Guid? serviceId, string? status, DateOnly? from, DateOnly? to,
        CancellationToken ct)
    {
        var search = page.Validate(Sort.Keys.ToList());
        if (status is not null && !SlaStatuses.All.Contains(status)) throw Errors.Field("/query/status", "invalido", "Situação desconhecida.");
        var tenant = Tenant;
        var now = kit.Now;
        var query = kit.Db.SlaClocks.AsNoTracking().Where(c => c.TenantId == tenant);
        if (!kit.Global) { var mine = kit.Branches.ToList(); query = query.Where(c => mine.Contains(c.BranchId)); }
        if (branchId is { } b)
        {
            if (!kit.InScope(b)) throw Errors.Field("/query/branchId", "invalido", "Filial fora do seu alcance.");
            query = query.Where(c => c.BranchId == b);
        }
        if (serviceId is { } sid)
        {
            var ids = await ServiceVersionIdsAsync(sid, ct);
            query = query.Where(c => kit.Db.Shipments.Any(s => s.TenantId == c.TenantId && s.Id == c.ShipmentId && ids.Contains(s.ServiceId)) ||
                                     kit.Db.Pickups.Any(p => p.TenantId == c.TenantId && p.Id == c.PickupId && ids.Contains(p.ServiceId)));
        }
        if (status is not null) query = WhereStatus(query, status, now);
        if (from is not null || to is not null)
        {
            var (f, t) = ReportRange.Resolve(from, to, ReportRange.Today(now));
            var zones = await query.Select(c => c.Timezone).Distinct().ToListAsync(ct);
            query = query.Where(zones.Select(z => ReportRange.Between<SlaClock>(c => c.Timezone == z, c => c.StartsAt, f, t, SlaMath.Zone(z))).OrElse());
        }
        if (search is not null)
        {
            var upper = search.ToUpperInvariant();
            var like = "%" + search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(c => kit.Db.Shipments.Any(s => s.TenantId == c.TenantId && s.Id == c.ShipmentId && (s.TrackingCode == upper || EF.Functions.ILike(s.Ref, like))) ||
                                     kit.Db.Pickups.Any(p => p.TenantId == c.TenantId && p.Id == c.PickupId && EF.Functions.ILike(p.Ref, like)));
        }
        var result = await query.ToPageAsync(page, Sort, c => c.Id, c => c, defaultSort: "effectiveDueAt", ct: ct);
        return new Page<SlaView>(await ViewsAsync(result.Items, ct), result.PageNumber, result.PageSize, result.Total);
    }

    public async Task<SlaView> GetAsync(Guid id, CancellationToken ct)
    {
        var c = await LoadAsync(id, track: false, ct);
        return (await ViewsAsync([c], ct))[0];
    }

    private async Task<SlaClock> LoadAsync(Guid id, bool track, CancellationToken ct)
    {
        var tenant = Tenant;
        var q = track ? kit.Db.SlaClocks : kit.Db.SlaClocks.AsNoTracking();
        var c = await q.SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct) ?? throw Errors.NotFound();
        if (!kit.InScope(c.BranchId)) throw Errors.NotFound();
        return c;
    }

    private async Task<List<SlaView>> ViewsAsync(IReadOnlyList<SlaClock> items, CancellationToken ct)
    {
        var tenant = Tenant;
        var now = kit.Now;
        var shipIds = items.Where(c => c.ShipmentId != null).Select(c => c.ShipmentId!.Value).ToList();
        var pickIds = items.Where(c => c.PickupId != null).Select(c => c.PickupId!.Value).ToList();
        var clockIds = items.Select(c => c.Id).ToList();
        var ships = await kit.Db.Shipments.AsNoTracking().Where(s => s.TenantId == tenant && shipIds.Contains(s.Id))
            .Select(s => new { s.Id, s.TrackingCode, s.ServiceId }).ToDictionaryAsync(s => s.Id, ct);
        var picks = await kit.Db.Pickups.AsNoTracking().Where(p => p.TenantId == tenant && pickIds.Contains(p.Id))
            .Select(p => new { p.Id, p.Ref, p.ServiceId }).ToDictionaryAsync(p => p.Id, ct);
        var open = await kit.Db.Set<SlaPause>().AsNoTracking().Where(p => p.TenantId == tenant && clockIds.Contains(p.ClockId) && p.EndsAt == null)
            .ToDictionaryAsync(p => p.ClockId, ct);
        var views = new List<SlaView>(items.Count);
        foreach (var c in items)
        {
            var f = await calendars.ForAsync(c, ct);
            var pause = open.GetValueOrDefault(c.Id);
            var status = SlaStatuses.Project(c.Status, now, c.EffectiveDueAt, c.RiskAt);
            var at = c.CompletedAt ?? c.CanceledAt ?? pause?.StartsAt ?? now;
            var remaining = SlaMath.Remaining(at, c.EffectiveDueAt, f.Policy.Mode, f.Calendar, f.Zone);
            int? pauseMinutes = pause is null ? null : (int)SlaMath.Eligible(pause.StartsAt, now, f.Policy.Mode, f.Calendar, f.Zone);
            var (kind, code, service) = c.ShipmentId is { } sid && ships.TryGetValue(sid, out var s)
                ? ("delivery", s.TrackingCode, s.ServiceId)
                : c.PickupId is { } pid && picks.TryGetValue(pid, out var p) ? ("pickup", p.Ref, p.ServiceId) : (c.ShipmentId is null ? "pickup" : "delivery", "", Guid.Empty);
            views.Add(new SlaView(c.Id, c.Version, c.CreatedAt, c.UpdatedAt, c.BranchId, c.ClientId, c.ShipmentId, c.PickupId, c.PolicyId, c.StartsAt,
                c.OriginalDueAt, c.EffectiveDueAt, c.CompletedAt, c.Timezone, status, pause?.ReasonLabel, remaining, kind, code, service, pause?.StartsAt,
                pause?.ReasonCode, c.PausedMinutes, pauseMinutes, c.CanceledAt));
        }
        return views;
    }

    /// <summary>
    /// EP-20-05 · pausa por supervisor (indicadores.pause) com motivo permitido pela política fixada e ativo no M25.
    /// Relógio pausado, concluído ou cancelado → 409. Uma pausa aberta por relógio (UQ parcial).
    /// </summary>
    public async Task<Guid> PauseAsync(Guid id, long version, SlaPauseInput input, CancellationToken ct)
    {
        var code = (input.ReasonCode ?? "").Trim().ToUpperInvariant();
        if (code.Length == 0) throw Errors.Field("/reasonCode", "obrigatorio", "Informe o motivo da pausa.");
        var reason = Text("/reason", input.Reason);
        await kit.LockAsync("sla:" + id, ct);
        var c = await LoadAsync(id, track: true, ct);
        OpsKit.RequireVersion(c.Version, version);
        if (c.Status != SlaStatuses.Active)
            throw Errors.State(c.Status == SlaStatuses.Paused ? "O prazo já está pausado." : "O prazo já foi encerrado e não pode ser pausado.");
        var f = await calendars.ForAsync(c, ct);
        if (!f.Policy.PauseCodes.Contains(code))
            throw Errors.Field("/reasonCode", "invalido", "Motivo não permitido pela política de prazo deste relógio.");
        var tenant = Tenant;
        var r = await kit.Db.Reasons.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Code == code && x.Category == "sla", ct);
        if (r is null || !r.Active) throw Errors.Field("/reasonCode", "invalido", "Motivo inativo ou fora da categoria SLA.");
        var now = kit.Now;
        var pause = new SlaPause
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = c.BranchId, ClientId = c.ClientId, ClockId = c.Id, StartsAt = now, ReasonCode = code,
            ReasonLabel = r.Label, ActorId = kit.Rc.RequireMembership(), Reason = reason,
        };
        kit.Db.Add(pause);
        c.Status = SlaStatuses.Paused;
        await LedgerAsync(c, "sla-paused", now, $"Prazo pausado: {r.Label}.", ct);
        kit.Audit.Record("indicadores.pause", "sla_clock", c.Id,
            [new FieldChange("status", SlaStatuses.Active, SlaStatuses.Paused), new FieldChange("reasonCode", null, code)], reason: reason,
            branchId: c.BranchId, clientId: c.ClientId);
        await kit.SaveAsync(ct, "O prazo já está pausado.");
        return c.Id;
    }

    /// <summary>EP-20-06 · retomada: encerra a pausa aberta e grava o novo prazo efetivo no mesmo commit.</summary>
    public async Task<Guid> ResumeAsync(Guid id, long version, SlaResumeInput input, CancellationToken ct)
    {
        var reason = Text("/reason", input.Reason);
        await kit.LockAsync("sla:" + id, ct);
        var c = await LoadAsync(id, track: true, ct);
        OpsKit.RequireVersion(c.Version, version);
        if (c.Status != SlaStatuses.Paused) throw Errors.State("O prazo não está pausado.");
        var tenant = Tenant;
        var open = await kit.Db.Set<SlaPause>().SingleOrDefaultAsync(p => p.TenantId == tenant && p.ClockId == c.Id && p.EndsAt == null, ct)
                   ?? throw Errors.State("O prazo não está pausado.");
        var now = kit.Now;
        open.EndsAt = now;
        open.ResumedBy = kit.Rc.RequireMembership();
        open.ResumeReason = reason;
        var before = c.EffectiveDueAt;
        await calendars.RecomputeAsync(c, ct, closing: open);
        c.Status = SlaStatuses.Active;
        await LedgerAsync(c, "sla-resumed", now,
            $"Prazo retomado: {open.FrozenMinutes ?? 0} min congelados; prazo efetivo {OpsKit.Local(c.EffectiveDueAt, c.Timezone)}.", ct);
        kit.Audit.Record("indicadores.resume", "sla_clock", c.Id,
            [new FieldChange("status", SlaStatuses.Paused, SlaStatuses.Active), new FieldChange("effectiveDueAt", SlaCalendars.Iso(before), SlaCalendars.Iso(c.EffectiveDueAt))],
            reason: reason, branchId: c.BranchId, clientId: c.ClientId);
        await kit.SaveAsync(ct);
        return c.Id;
    }

    /// <summary>Mudança de prazo registrada no livro interno da encomenda ou coleta (sem publicação ao cliente).</summary>
    private async Task LedgerAsync(SlaClock c, string type, DateTimeOffset at, string summary, CancellationToken ct)
    {
        var tenant = Tenant;
        if (c.ShipmentId is { } sid)
        {
            var s = await kit.Db.Shipments.SingleAsync(x => x.TenantId == tenant && x.Id == sid, ct);
            kit.AppendShipmentEvent(s, type, at, summary, sourceId: c.Id);
        }
        else if (c.PickupId is { } pid)
        {
            var p = await kit.Db.Pickups.SingleAsync(x => x.TenantId == tenant && x.Id == pid, ct);
            kit.AppendPickupEvent(p, type, at, summary, sourceId: c.Id);
        }
    }

    private static string Text(string field, string? value)
    {
        var v = (value ?? "").Trim();
        if (v.Length < 3) throw Errors.Field(field, "obrigatorio", "Descreva a justificativa (mínimo de 3 caracteres).");
        if (v.Length > 500) throw Errors.Field(field, "limite", "Use até 500 caracteres.");
        return v;
    }
}
