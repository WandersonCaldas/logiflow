using System.Globalization;
using System.Linq.Expressions;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Operacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Financeiro;

/// <summary>
/// M22 · políticas versionadas (EP-22-01..03), lançamentos (EP-22-04), simulação (EP-22-05) e compensação (EP-22-12).
/// Os lançamentos nascem na sincronização (BillingSync) a partir dos eventos de coleta (PK-04) e desfechos (PK-09).
/// </summary>
public sealed class CommissionService(FinanceKit kit, CadastroKit ck)
{
    private AppDbContext Db => kit.Db;

    // ================================================================================================ políticas

    public static string Situation(CommissionPolicy p, DateTimeOffset now) =>
        p.From > now ? "scheduled" : p.Until is { } u && u <= now ? "ended" : "current";

    private CommissionPolicyView View(CommissionPolicy p) => new(p.Id, p.Version, p.CreatedAt, p.UpdatedAt, p.BranchId, p.CourierId, p.EventType, p.Unit,
        p.Mode, FinanceRules.Text(p.Amount), p.Pct is { } pct ? FinanceRules.Pct(pct) : null, p.IncludeExtras, p.From, p.Until, p.Revision, Situation(p, kit.Now));

    /// <summary>Políticas visíveis: gerais (sem filial) e das filiais do escopo.</summary>
    private IQueryable<CommissionPolicy> VisiblePolicies()
    {
        var tenant = kit.Tenant;
        var q = Db.CommissionPolicies.Where(p => p.TenantId == tenant);
        if (!kit.Ops.Global)
        {
            var branches = kit.Ops.Branches;
            q = q.Where(p => p.BranchId == null || branches.Contains(p.BranchId.Value));
        }
        return q;
    }

    private static readonly Dictionary<string, Expression<Func<CommissionPolicy, object>>> PolicySort = new()
    {
        ["createdAt"] = p => p.CreatedAt, ["from"] = p => p.From, ["eventType"] = p => p.EventType, ["revision"] = p => p.Revision,
    };

    public async Task<Page<CommissionPolicyView>> ListPoliciesAsync(PageQuery page, Guid? branchId, Guid? courierId, string? eventType, CancellationToken ct)
    {
        page.Validate(PolicySort.Keys);
        if (eventType is not null && !CommissionEvents.Policy.Contains(eventType)) throw Errors.Field("/query/eventType", "invalido", "Evento inválido.");
        var q = VisiblePolicies().AsNoTracking();
        if (branchId is { } b) q = q.Where(p => p.BranchId == b);
        if (courierId is { } c) q = q.Where(p => p.CourierId == c);
        if (eventType is not null) q = q.Where(p => p.EventType == eventType);
        var rows = await q.ToPageAsync(page, PolicySort, p => p.Id, p => p, "-from", ct);
        return new Page<CommissionPolicyView>(rows.Items.Select(View).ToList(), rows.PageNumber, rows.PageSize, rows.Total);
    }

    public async Task<CommissionPolicyView> GetPolicyAsync(Guid id, CancellationToken ct)
    {
        var p = await VisiblePolicies().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Errors.NotFound();
        return View(p);
    }

    private sealed record ParsedPolicy(Guid? BranchId, Guid? CourierId, string EventType, string Unit, string Mode, decimal? Amount, decimal? Pct,
        bool IncludeExtras, DateTimeOffset From, DateTimeOffset? Until);

    private async Task<ParsedPolicy> ParseAsync(CommissionPolicyInput input, CancellationToken ct)
    {
        var eventType = (input.EventType ?? "").Trim();
        if (!CommissionEvents.Policy.Contains(eventType)) throw Errors.Field("/eventType", "invalido", "Use pickup, delivery, attempt ou return.");
        var unit = (input.Unit ?? "").Trim();
        if (unit is not (CommissionUnits.Shipment or CommissionUnits.Volume)) throw Errors.Field("/unit", "invalido", "Use shipment ou volume.");
        var mode = (input.Mode ?? "").Trim();
        decimal? amount = null, pct = null;
        if (mode == CommissionModes.Fixed)
        {
            if (!string.IsNullOrWhiteSpace(input.Pct)) throw Errors.Field("/pct", "exclusivo", "Regra fixa não aceita percentual.");
            amount = FinanceRules.ParseMoney("/amount", input.Amount, allowZero: false, max: 100_000m);
        }
        else if (mode == CommissionModes.Percentage)
        {
            if (!string.IsNullOrWhiteSpace(input.Amount)) throw Errors.Field("/amount", "exclusivo", "Regra percentual não aceita valor fixo.");
            pct = FinanceRules.ParsePct("/pct", input.Pct);
        }
        else
        {
            throw Errors.Field("/mode", "invalido", "Use fixed ou percentage.");
        }
        if (input.IncludeExtras && mode != CommissionModes.Percentage)
            throw Errors.Field("/includeExtras", "invalido", "Adicionais só se aplicam à base percentual.");
        var from = input.From!.Value;
        if (input.Until is { } until && until <= from) throw Errors.Field("/until", "invalido", "O fim da vigência deve ser posterior ao início.");
        var tenant = kit.Tenant;
        if (input.BranchId is { } b)
        {
            if (!kit.InScope(b) || !await Db.Branches.AsNoTracking().AnyAsync(x => x.TenantId == tenant && x.Id == b, ct))
                throw Errors.Field("/branchId", "inexistente", "Filial inexistente ou fora do seu escopo.");
        }
        else if (!kit.Ops.Global)
        {
            throw Errors.Forbidden("Política geral (todas as filiais) exige escopo de todas as filiais.");
        }
        if (input.CourierId is { } c && !await Db.Couriers.AsNoTracking().AnyAsync(x => x.TenantId == tenant && x.Id == c, ct))
            throw Errors.Field("/courierId", "inexistente", "Entregador inexistente.");
        return new ParsedPolicy(input.BranchId, input.CourierId, eventType, unit, mode, amount, pct, input.IncludeExtras, from, input.Until);
    }

    private static string KeyOf(Guid? branchId, Guid? courierId, string eventType) => $"commission-policy:{branchId}:{courierId}:{eventType}";

    private async Task CheckOverlapAsync(ParsedPolicy p, Guid selfId, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var until = p.Until ?? DateTimeOffset.MaxValue;
        var overlap = await Db.CommissionPolicies.AsNoTracking().Where(x => x.TenantId == tenant && x.Id != selfId && x.BranchId == p.BranchId &&
                                                                         x.CourierId == p.CourierId && x.EventType == p.EventType &&
                                                                         x.From < until && (x.Until == null || x.Until > p.From))
            .Select(x => new { x.Id, x.Revision }).FirstOrDefaultAsync(ct);
        if (overlap is not null)
            throw Errors.ActiveDependency("A vigência sobrepõe outra versão da mesma chave (filial, entregador e evento).",
                [new { type = "commission_policy", id = overlap.Id, label = $"Versão {overlap.Revision}" }]);
    }

    /// <summary>
    /// EP-22-03 · cria versão (If-None-Match: *) ou altera (If-Match). Sem vigência retroativa; criar versão nova
    /// encerra a versão aberta anterior da mesma chave no início da nova. Versão já vigente ou usada só aceita encerrar.
    /// </summary>
    public Task<Saved<CommissionPolicyView>> PutPolicyAsync(Guid id, CommissionPolicyInput input, CancellationToken ct) =>
        ck.WithOptionalKeyAsync("comissoes.policy.put", id, input, () => PutPolicyCoreAsync(id, input, ct), () => GetPolicyAsync(id, ct), ct);

    private async Task<Saved<CommissionPolicyView>> PutPolicyCoreAsync(Guid id, CommissionPolicyInput input, CancellationToken ct)
    {
        var p = await ParseAsync(input, ct);
        var tenant = kit.Tenant;
        var now = kit.Now;
        await kit.LockAsync(KeyOf(p.BranchId, p.CourierId, p.EventType), ct);
        if (ck.CreateOnly)
        {
            ck.RequireCreateHeaders();
            await ck.EnsureNewIdAsync(Db.CommissionPolicies, id, ct);
            if (p.From < now - VersionStatus.Skew) throw Errors.Field("/from", "retroativo", "A vigência não pode começar no passado.");
            var open = await Db.CommissionPolicies.Where(x => x.TenantId == tenant && x.BranchId == p.BranchId && x.CourierId == p.CourierId &&
                                                              x.EventType == p.EventType && x.Until == null && x.From < p.From).ToListAsync(ct);
            foreach (var o in open)
            {
                o.Until = p.From;
                kit.Audit.Record("comissoes.policy.close", "commission_policy", o.Id, [new FieldChange("until", null, p.From.ToString("O"))],
                    branchId: o.BranchId);
            }
            await kit.SaveAsync(ct);
            await CheckOverlapAsync(p, id, ct);
            var revision = (await Db.CommissionPolicies.Where(x => x.TenantId == tenant && x.BranchId == p.BranchId && x.CourierId == p.CourierId &&
                                                                    x.EventType == p.EventType).MaxAsync(x => (int?)x.Revision, ct) ?? 0) + 1;
            var policy = new CommissionPolicy { Id = id, TenantId = tenant, Revision = revision };
            Apply(policy, p);
            Db.CommissionPolicies.Add(policy);
            kit.Audit.Record("comissoes.policy.create", "commission_policy", id, Changes(null, policy), branchId: policy.BranchId);
            await kit.SaveAsync(ct);
            return new Saved<CommissionPolicyView>(View(policy), true);
        }

        var current = await VisiblePolicies().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Errors.NotFound();
        ck.RequireMatch(current.Version);
        if (current.BranchId != p.BranchId || current.CourierId != p.CourierId || current.EventType != p.EventType)
            throw Errors.State("A chave da política (filial, entregador e evento) não muda; crie uma nova versão.");
        var used = await Db.Commissions.AsNoTracking().AnyAsync(c => c.TenantId == tenant && c.PolicyId == id, ct);
        var before = Changes(current, null);
        if (current.From <= now || used)
        {
            // Vigente ou usada: somente encerrar (until), sem retroagir.
            if (p.Unit != current.Unit || p.Mode != current.Mode || p.Amount != current.Amount || p.Pct != current.Pct ||
                p.IncludeExtras != current.IncludeExtras || p.From != current.From)
                throw Errors.State("Versão vigente ou já usada só pode ser encerrada; crie uma nova versão para mudar valores.");
            if (p.Until is not { } until) throw Errors.State("Versão vigente não pode ser reaberta sem fim.");
            if (until < now - VersionStatus.Skew) throw Errors.Field("/until", "retroativo", "O encerramento não pode ser no passado.");
            current.Until = until;
        }
        else
        {
            if (p.From < now - VersionStatus.Skew) throw Errors.Field("/from", "retroativo", "A vigência não pode começar no passado.");
            Apply(current, p);
        }
        await CheckOverlapAsync(p with { From = current.From, Until = current.Until }, id, ct);
        current.UpdatedAt = now;
        kit.Audit.Record("comissoes.policy.update", "commission_policy", id,
            Changes(current, null).Where(kv => before.FirstOrDefault(b => b.Field == kv.Field)?.After != kv.After)
                .Select(kv => new FieldChange(kv.Field, before.FirstOrDefault(b => b.Field == kv.Field)?.After, kv.After)).ToList(), branchId: current.BranchId);
        await kit.SaveAsync(ct);
        return new Saved<CommissionPolicyView>(View(current), false);
    }

    private static void Apply(CommissionPolicy t, ParsedPolicy p)
    {
        t.BranchId = p.BranchId;
        t.CourierId = p.CourierId;
        t.EventType = p.EventType;
        t.Unit = p.Unit;
        t.Mode = p.Mode;
        t.Amount = p.Amount;
        t.Pct = p.Pct;
        t.IncludeExtras = p.IncludeExtras;
        t.From = p.From;
        t.Until = p.Until;
    }

    private static List<FieldChange> Changes(CommissionPolicy? current, CommissionPolicy? created)
    {
        var p = current ?? created!;
        var list = new List<FieldChange>
        {
            new("eventType", null, p.EventType), new("unit", null, p.Unit), new("mode", null, p.Mode), new("amount", null, FinanceRules.Text(p.Amount)),
            new("pct", null, p.Pct is { } x ? FinanceRules.Pct(x) : null), new("includeExtras", null, p.IncludeExtras ? "true" : "false"),
            new("from", null, p.From.ToString("O")), new("until", null, p.Until?.ToString("O")), new("revision", null, p.Revision.ToString(CultureInfo.InvariantCulture)),
        };
        return list;
    }

    // ================================================================================================ lançamentos

    private static readonly Dictionary<string, Expression<Func<Commission, object>>> CommissionSort = new()
    {
        ["createdAt"] = c => c.CreatedAt, ["competence"] = c => c.Competence, ["occurredAt"] = c => c.OccurredAt, ["amount"] = c => c.Amount,
        ["status"] = c => c.Status,
    };

    public Expression<Func<Commission, CommissionView>> Projection()
    {
        var db = Db;
        return c => new CommissionView(c.Id, c.Version, c.CreatedAt, c.UpdatedAt, c.BranchId, c.CourierId, c.PolicyId, c.SourceId, c.EventType, c.SourceUnitId,
            c.Base.ToString(), c.Amount.ToString(), c.Competence, c.Status, c.PreviousId, c.Reason,
            db.SettlementItems.Where(i => i.TenantId == c.TenantId && i.CommissionId == c.Id).Select(i => (Guid?)i.SettlementId).FirstOrDefault(),
            c.ShipmentId, c.Unit, c.Formula, c.OccurredAt,
            db.Commissions.Where(x => x.TenantId == c.TenantId && x.PreviousId == c.Id && x.EventType == CommissionEvents.Compensation &&
                                      x.Status != CommissionStates.Reversed).Sum(x => -x.Amount).ToString());
    }

    public static CommissionView Normalize(CommissionView v) => v with
    {
        Base = FinanceRules.Text(decimal.Parse(v.Base, CultureInfo.InvariantCulture)),
        Amount = FinanceRules.Text(decimal.Parse(v.Amount, CultureInfo.InvariantCulture)),
        Compensated = FinanceRules.Text(decimal.Parse(v.Compensated, CultureInfo.InvariantCulture)),
    };

    public async Task<Page<CommissionView>> ListAsync(PageQuery page, Guid? branchId, Guid? courierId, DateOnly? from, DateOnly? to, string? status,
        string? eventType, CancellationToken ct)
    {
        page.Validate(CommissionSort.Keys);
        FinanceKit.CheckRange(from, to);
        if (status is not null && !CommissionStates.All.Contains(status)) throw Errors.Field("/query/status", "invalido", "Estado de comissão inválido.");
        if (eventType is not null && !CommissionEvents.Policy.Contains(eventType) && eventType is not (CommissionEvents.Compensation or CommissionEvents.BalanceCarry))
            throw Errors.Field("/query/eventType", "invalido", "Evento inválido.");
        var tenant = kit.Tenant;
        var q = Db.Commissions.AsNoTracking().Where(c => c.TenantId == tenant);
        if (branchId is { } b) q = q.Where(c => c.BranchId == b);
        if (courierId is { } cr) q = q.Where(c => c.CourierId == cr);
        if (from is { } f) q = q.Where(c => c.Competence >= f);
        if (to is { } t) q = q.Where(c => c.Competence < t);
        if (status is not null) q = q.Where(c => c.Status == status);
        if (eventType is not null) q = q.Where(c => c.EventType == eventType);
        var rows = await q.ToPageAsync(page, CommissionSort, c => c.Id, Projection(), "-occurredAt", ct);
        return rows with { Items = rows.Items.Select(Normalize).ToList() };
    }

    public async Task<CommissionView> GetAsync(Guid id, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var v = await Db.Commissions.AsNoTracking().Where(c => c.TenantId == tenant && c.Id == id).Select(Projection()).SingleOrDefaultAsync(ct)
                ?? throw Errors.NotFound();
        if (!kit.InScope(v.BranchId)) throw Errors.NotFound();
        return Normalize(v);
    }

    /// <summary>EP-22-05 · prévia sem gravar (política vigente no instante, mesma precedência do cálculo real).</summary>
    public async Task<CommissionQuote> SimulateAsync(CommissionSimulationInput input, CancellationToken ct)
    {
        var eventType = (input.EventType ?? "").Trim();
        if (!CommissionEvents.Policy.Contains(eventType)) throw Errors.Field("/eventType", "invalido", "Use pickup, delivery, attempt ou return.");
        var baseValue = FinanceRules.ParseMoney("/base", input.Base, allowZero: true);
        var units = input.UnitCount!.Value;
        if (units is < 1 or > 1000) throw Errors.Field("/unitCount", "invalido", "Informe de 1 a 1000 unidades.");
        var branchId = input.BranchId!.Value;
        if (!kit.InScope(branchId)) throw Errors.NotFound();
        var tenant = kit.Tenant;
        var courierId = input.CourierId!.Value;
        if (!await Db.Couriers.AsNoTracking().AnyAsync(c => c.TenantId == tenant && c.Id == courierId, ct))
            throw Errors.Field("/courierId", "inexistente", "Entregador inexistente.");
        var policies = await Db.CommissionPolicies.AsNoTracking().Where(x => x.TenantId == tenant && x.EventType == eventType)
            .Select(x => new PolicyCandidate(x.Id, x.BranchId, x.CourierId, x.EventType, x.Unit, x.Mode, x.Amount, x.Pct, x.IncludeExtras, x.From, x.Until,
                x.Revision)).ToListAsync(ct);
        var policy = CommissionMath.Pick(policies, branchId, courierId, eventType, input.OccurredAt!.Value);
        if (policy is null)
            return new CommissionQuote(null, FinanceRules.Text(baseValue), null, units, null, "no-policy", "Sem política vigente: o lançamento seria pendência de configuração.",
                null);
        var amount = CommissionMath.Quote(policy, baseValue, units);
        return new CommissionQuote(policy.Id, FinanceRules.Text(baseValue), FinanceRules.Text(amount), units, policy.Mode, null,
            CommissionMath.Formula(policy, baseValue, eventType, policy.Revision) + $" · {units} unidade(s)", policy.Unit);
    }

    /// <summary>
    /// EP-22-12 · compensação: lançamento separado (negativo, elegível para o próximo acerto) que mantém o original e o
    /// pagamento já registrado. Compensações somadas não excedem o valor de origem.
    /// </summary>
    public async Task<Guid> CompensateAsync(Guid id, CompensationInput input, CancellationToken ct)
    {
        var amount = FinanceRules.ParseMoney("/amount", input.Amount);
        var reason = FinanceKit.Reason("/reason", input.Reason);
        await kit.LockAsync("commission:" + id, ct);
        var tenant = kit.Tenant;
        var original = await Db.Commissions.SingleOrDefaultAsync(c => c.TenantId == tenant && c.Id == id, ct) ?? throw Errors.NotFound();
        if (!kit.InScope(original.BranchId)) throw Errors.NotFound();
        if (original.EventType is CommissionEvents.Compensation or CommissionEvents.BalanceCarry) throw Errors.State("Compensação e saldo transportado não são compensáveis.");
        if (original.Status is CommissionStates.Pending or CommissionStates.Reversed || original.Amount <= 0)
            throw Errors.State("Somente comissão com valor (elegível, comprometida ou paga) pode ser compensada.");
        var done = -await Db.Commissions.Where(c => c.TenantId == tenant && c.PreviousId == original.Id && c.EventType == CommissionEvents.Compensation &&
                                                    c.Status != CommissionStates.Reversed).SumAsync(c => c.Amount, ct);
        var left = original.Amount - done;
        if (amount > left) throw new ProblemException(422, "REGRA_VIOLADA", "As compensações somadas não podem exceder o valor de origem.",
            [new FieldError("/amount", "acima-origem", $"Disponível para compensar: R$ {FinanceRules.Text(left)}.")]);
        var tz = await kit.TimezoneAsync(original.BranchId, ct);
        var row = new Commission
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = original.BranchId, ClientId = original.ClientId, CourierId = original.CourierId,
            PolicyId = original.PolicyId, SourceId = original.Id, EventType = CommissionEvents.Compensation, SourceUnitId = Guid.CreateVersion7(),
            ShipmentId = original.ShipmentId, Unit = original.Unit, Base = original.Amount, Amount = -amount, Competence = FinanceRules.LocalDate(kit.Now, tz),
            OccurredAt = kit.Now, Status = CommissionStates.Eligible, PreviousId = original.Id, Reason = reason,
            Formula = $"Compensação de R$ {FinanceRules.Text(amount)} sobre lançamento de R$ {FinanceRules.Text(original.Amount)} ({original.EventType})",
        };
        Db.Commissions.Add(row);
        kit.Audit.Record("comissoes.reverse", "commission", original.Id,
            [new FieldChange("amount", null, FinanceRules.Text(-amount)), new FieldChange("compensationId", null, row.Id.ToString())], reason,
            branchId: original.BranchId, clientId: original.ClientId);
        await kit.SaveAsync(ct);
        return row.Id;
    }
}

/// <summary>
/// M22 · acertos (EP-22-06..11, 13). Rascunho → fechado (itens comprometidos) → aprovado por outra pessoa → pago
/// (referência única) ou saldo transportado (total negativo vira lançamento no próximo período). Zero quita sem pagamento.
/// </summary>
public sealed class SettlementService(FinanceKit kit, CommissionService commissions)
{
    private AppDbContext Db => kit.Db;

    private static readonly Dictionary<string, Expression<Func<Settlement, object>>> Sort = new()
    {
        ["createdAt"] = s => s.CreatedAt, ["period"] = s => s.PeriodFrom, ["total"] = s => s.Total, ["status"] = s => s.Status,
    };

    private Expression<Func<Settlement, SettlementView>> Projection()
    {
        var db = Db;
        return s => new SettlementView(s.Id, s.Version, s.CreatedAt, s.UpdatedAt, s.BranchId, s.CourierId, new DateRangeView(s.PeriodFrom, s.PeriodTo), s.Status,
            s.Total.ToString(), s.PaidAt, s.ExternalRef, db.SettlementItems.Count(i => i.TenantId == s.TenantId && i.SettlementId == s.Id),
            db.Couriers.Where(c => c.TenantId == s.TenantId && c.Id == s.CourierId).Select(c => c.Name).FirstOrDefault());
    }

    private static SettlementView Normalize(SettlementView v) => v with { Total = FinanceRules.Text(decimal.Parse(v.Total, CultureInfo.InvariantCulture)) };

    public async Task<Page<SettlementView>> ListAsync(PageQuery page, Guid? branchId, Guid? courierId, DateOnly? from, DateOnly? to, string? status,
        CancellationToken ct)
    {
        page.Validate(Sort.Keys);
        FinanceKit.CheckRange(from, to);
        if (status is not null && !SettlementStates.All.Contains(status)) throw Errors.Field("/query/status", "invalido", "Estado de acerto inválido.");
        var tenant = kit.Tenant;
        var q = Db.Settlements.AsNoTracking().Where(s => s.TenantId == tenant);
        if (branchId is { } b) q = q.Where(s => s.BranchId == b);
        if (courierId is { } c) q = q.Where(s => s.CourierId == c);
        if (from is { } f) q = q.Where(s => s.PeriodTo > f);
        if (to is { } t) q = q.Where(s => s.PeriodFrom < t);
        if (status is not null) q = q.Where(s => s.Status == status);
        var rows = await q.ToPageAsync(page, Sort, s => s.Id, Projection(), "-createdAt", ct);
        return rows with { Items = rows.Items.Select(Normalize).ToList() };
    }

    private async Task<Settlement> LoadAsync(Guid id, bool track, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var q = track ? Db.Settlements : Db.Settlements.AsNoTracking();
        var s = await q.SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct) ?? throw Errors.NotFound();
        if (!kit.InScope(s.BranchId)) throw Errors.NotFound();
        return s;
    }

    private async Task<Settlement> LockedAsync(Guid id, long version, CancellationToken ct)
    {
        await kit.LockAsync("settlement:" + id, ct);
        var s = await LoadAsync(id, true, ct);
        await Db.Entry(s).ReloadAsync(ct);
        OpsKit.RequireVersion(s.Version, version);
        return s;
    }

    public async Task<SettlementDetail> DetailAsync(Guid id, CancellationToken ct)
    {
        var s = await LoadAsync(id, false, ct);
        var tenant = kit.Tenant;
        var v = Normalize(await Db.Settlements.AsNoTracking().Where(x => x.TenantId == tenant && x.Id == id).Select(Projection()).SingleAsync(ct));
        var ids = Db.SettlementItems.Where(i => i.TenantId == tenant && i.SettlementId == id).Select(i => i.CommissionId);
        var items = (await Db.Commissions.AsNoTracking().Where(c => c.TenantId == tenant && ids.Contains(c.Id)).OrderBy(c => c.OccurredAt).ThenBy(c => c.Id)
            .Select(commissions.Projection()).ToListAsync(ct)).Select(CommissionService.Normalize).ToList();
        var pending = await Db.Commissions.AsNoTracking().CountAsync(c => c.TenantId == tenant && c.BranchId == s.BranchId && c.CourierId == s.CourierId &&
                                                                          c.Status == CommissionStates.Pending && c.Competence >= s.PeriodFrom &&
                                                                          c.Competence < s.PeriodTo, ct);
        return new SettlementDetail(v.Id, v.Version, v.CreatedAt, v.UpdatedAt, v.BranchId, v.CourierId, v.Period, v.Status, v.Total, v.PaidAt, v.ExternalRef,
            v.ItemsCount, v.CourierName, s.ClosedBy, s.ApprovedBy, s.PaymentMethod, items, pending, s.ApprovalReason, s.CancelReason, s.ClosedAt, s.ApprovedAt,
            s.CarryCommissionId, s.FileId);
    }

    private async Task<List<Commission>> SelectAsync(List<Guid> ids, Guid branchId, Guid courierId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (ids.Count == 0) throw Errors.Field("/commissionIds", "obrigatorio", "Selecione ao menos uma comissão.");
        if (ids.Count > 2000) throw Errors.Field("/commissionIds", "limite", "Use até 2000 comissões por acerto.");
        if (ids.Distinct().Count() != ids.Count) throw Errors.Field("/commissionIds", "duplicado", "Comissão repetida na seleção.");
        var tenant = kit.Tenant;
        var rows = await Db.Commissions.Where(c => c.TenantId == tenant && ids.Contains(c.Id)).ToListAsync(ct);
        if (rows.Count != ids.Count) throw Errors.Field("/commissionIds", "inexistente", "Comissão inexistente ou fora do seu alcance.");
        var taken = await Db.SettlementItems.AsNoTracking().Where(i => i.TenantId == tenant && ids.Contains(i.CommissionId)).Select(i => i.CommissionId).ToListAsync(ct);
        var errors = new List<FieldError>();
        for (var i = 0; i < ids.Count; i++)
        {
            var c = rows.Single(x => x.Id == ids[i]);
            if (c.BranchId != branchId || c.CourierId != courierId)
                errors.Add(new FieldError($"/commissionIds/{i}", "outro-escopo", "A comissão é de outra filial ou entregador."));
            else if (c.Competence < from || c.Competence >= to)
                errors.Add(new FieldError($"/commissionIds/{i}", "fora-periodo", "A competência está fora do período."));
            else if (c.Status != CommissionStates.Eligible)
                errors.Add(new FieldError($"/commissionIds/{i}", "nao-elegivel", c.Status == CommissionStates.Pending
                    ? "Pendência de configuração não é pagável." : "A comissão não está elegível."));
            else if (taken.Contains(c.Id))
                errors.Add(new FieldError($"/commissionIds/{i}", "em-outro-acerto", "A comissão já está em outro acerto."));
        }
        if (errors.Count > 0) throw new ProblemException(422, "REGRA_VIOLADA", "Revise as comissões selecionadas.", errors);
        return rows;
    }

    /// <summary>EP-22-08 · rascunho com comissões elegíveis do entregador, filial e período.</summary>
    public async Task<Guid> CreateAsync(SettlementCreateInput input, CancellationToken ct)
    {
        var branchId = input.BranchId!.Value;
        var courierId = input.CourierId!.Value;
        var (from, to) = FinanceKit.Period("/period", input.Period);
        if (!kit.InScope(branchId)) throw Errors.NotFound();
        var tenant = kit.Tenant;
        if (!await Db.Couriers.AsNoTracking().AnyAsync(c => c.TenantId == tenant && c.Id == courierId, ct))
            throw Errors.Field("/courierId", "inexistente", "Entregador inexistente.");
        await kit.LockAsync($"settlement-scope:{branchId}:{courierId}", ct);
        var rows = await SelectAsync(input.CommissionIds ?? [], branchId, courierId, from, to, ct);
        var s = new Settlement
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = branchId, CourierId = courierId, PeriodFrom = from, PeriodTo = to,
            Status = SettlementStates.Draft, Total = FinanceRules.Money(rows.Sum(c => c.Amount)),
        };
        Db.Settlements.Add(s);
        var now = kit.Now;
        foreach (var c in rows)
            Db.SettlementItems.Add(new SettlementItem
            {
                Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = branchId, SettlementId = s.Id, CommissionId = c.Id, Amount = c.Amount, CreatedAt = now,
            });
        kit.Audit.Record("comissoes.create", "settlement", s.Id,
        [
            new FieldChange("period", null, $"{from:yyyy-MM-dd}/{to:yyyy-MM-dd}"), new FieldChange("items", null, rows.Count.ToString(CultureInfo.InvariantCulture)),
            new FieldChange("total", null, FinanceRules.Text(s.Total)),
        ], branchId: branchId);
        await kit.SaveAsync(ct);
        return s.Id;
    }

    private async Task<(List<SettlementItem> Items, List<Commission> Rows)> ItemsAsync(Settlement s, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var items = await Db.SettlementItems.Where(i => i.TenantId == tenant && i.SettlementId == s.Id).ToListAsync(ct);
        var ids = items.Select(i => i.CommissionId).ToList();
        var rows = await Db.Commissions.Where(c => c.TenantId == tenant && ids.Contains(c.Id)).ToListAsync(ct);
        return (items, rows);
    }

    /// <summary>EP-22-09 · fecha o lote: itens comprometidos (bloqueados), total consolidado, quem fechou registrado.</summary>
    public async Task<Guid> CloseAsync(Guid id, long version, CancellationToken ct)
    {
        var s = await LockedAsync(id, version, ct);
        if (s.Status != SettlementStates.Draft) throw Errors.State("Somente rascunho pode ser fechado.");
        var (items, rows) = await ItemsAsync(s, ct);
        if (items.Count == 0) throw Errors.Rule("O acerto não tem itens; descarte o rascunho.");
        if (rows.Any(c => c.Status != CommissionStates.Eligible))
            throw Errors.State("Itens do acerto mudaram (reversão ou compensação). Revise o rascunho.");
        foreach (var c in rows) c.Status = CommissionStates.Committed;
        var (me, account) = kit.Actor;
        s.Total = FinanceRules.Money(items.Sum(i => i.Amount));
        s.Status = SettlementStates.Closed;
        s.ClosedBy = me;
        s.ClosedByAccount = account;
        s.ClosedAt = kit.Now;
        kit.Audit.Record("comissoes.close", "settlement", s.Id,
            [new FieldChange("status", SettlementStates.Draft, SettlementStates.Closed), new FieldChange("total", null, FinanceRules.Text(s.Total))],
            branchId: s.BranchId);
        await kit.SaveAsync(ct);
        return s.Id;
    }

    /// <summary>
    /// EP-22-10 · aprovação por pessoa distinta de quem fechou (conta e vínculo). Total negativo → saldo transportado
    /// (lançamento "balance-carry" elegível no período seguinte); zero → quitado sem pagamento.
    /// </summary>
    public async Task<Guid> ApproveAsync(Guid id, long version, SettlementApproveInput input, CancellationToken ct)
    {
        var reason = FinanceKit.Reason("/reason", input.Reason);
        var s = await LockedAsync(id, version, ct);
        if (s.Status != SettlementStates.Closed) throw Errors.State("Somente acerto fechado pode ser aprovado.");
        var (me, account) = kit.Actor;
        if (s.ClosedBy == me || s.ClosedByAccount == account)
        {
            kit.Audit.Record("comissoes.approve", "settlement", s.Id, [], "Aprovação por quem fechou recusada (separação de funções).", outcome: "denied",
                branchId: s.BranchId);
            await Db.SaveChangesAsync(ct);
            throw Errors.Rule("A aprovação exige outra pessoa, diferente de quem fechou o acerto.");
        }
        var (_, rows) = await ItemsAsync(s, ct);
        var now = kit.Now;
        s.ApprovedBy = me;
        s.ApprovedAt = now;
        s.ApprovalReason = reason;
        var before = s.Status;
        if (s.Total < 0)
        {
            var carry = new Commission
            {
                Id = Guid.CreateVersion7(), TenantId = s.TenantId, BranchId = s.BranchId, CourierId = s.CourierId, SourceId = s.Id, SourceUnitId = s.Id,
                EventType = CommissionEvents.BalanceCarry, Unit = CommissionUnits.Shipment, Base = s.Total, Amount = s.Total, Competence = s.PeriodTo,
                OccurredAt = now, Status = CommissionStates.Eligible, Reason = "Saldo negativo transportado do acerto anterior.",
                Formula = $"Saldo transportado do acerto {s.PeriodFrom:dd/MM/yyyy}–{s.PeriodTo.AddDays(-1):dd/MM/yyyy}: R$ {FinanceRules.Text(s.Total)}",
            };
            Db.Commissions.Add(carry);
            s.CarryCommissionId = carry.Id;
            s.Status = SettlementStates.BalanceCarried;
            foreach (var c in rows) c.Status = CommissionStates.Paid;
        }
        else if (s.Total == 0)
        {
            s.Status = SettlementStates.Paid;
            s.PaidAt = now;
            foreach (var c in rows) c.Status = CommissionStates.Paid;
        }
        else
        {
            s.Status = SettlementStates.Approved;
        }
        kit.Audit.Record("comissoes.approve", "settlement", s.Id,
            [new FieldChange("status", before, s.Status), new FieldChange("total", null, FinanceRules.Text(s.Total))], reason, branchId: s.BranchId);
        await kit.SaveAsync(ct);
        return s.Id;
    }

    /// <summary>EP-22-11 · pagamento integral com referência única por tenant; itens liquidados.</summary>
    public async Task<Guid> PayAsync(Guid id, long version, SettlementPayInput input, CancellationToken ct)
    {
        var method = (input.Method ?? "").Trim().ToLowerInvariant();
        if (!InvoiceService.Methods.Contains(method)) throw Errors.Field("/method", "invalido", "Use pix, boleto, transferencia, dinheiro, cartao ou outro.");
        var externalRef = Organizacao.OrgValidation.Text("/externalRef", input.ExternalRef, 120);
        var paidAt = input.PaidAt!.Value;
        if (paidAt > kit.Now + TimeSpan.FromMinutes(5)) throw Errors.Field("/paidAt", "futuro", "A data do pagamento não pode estar no futuro.");
        var s = await LockedAsync(id, version, ct);
        if (s.Status != SettlementStates.Approved) throw Errors.State("Registre o pagamento apenas em acerto aprovado.");
        if (input.FileId is { } fileId)
        {
            await kit.LinkFileAsync(fileId, "settlement", s.Id, s.BranchId, null, ct);
            s.FileId = fileId;
        }
        var (_, rows) = await ItemsAsync(s, ct);
        foreach (var c in rows) c.Status = CommissionStates.Paid;
        s.Status = SettlementStates.Paid;
        s.PaidAt = paidAt;
        s.PaymentMethod = method;
        s.ExternalRef = externalRef;
        kit.Audit.Record("comissoes.pay", "settlement", s.Id,
            [new FieldChange("status", SettlementStates.Approved, SettlementStates.Paid), new FieldChange("method", null, method),
             new FieldChange("total", null, FinanceRules.Text(s.Total))], branchId: s.BranchId);
        await kit.SaveAsync(ct);
        return s.Id;
    }

    /// <summary>EP-22-13 · descarta o rascunho e libera as comissões (motivo obrigatório).</summary>
    public async Task<Guid> DiscardAsync(Guid id, long version, DiscardInput input, CancellationToken ct)
    {
        var reason = FinanceKit.Reason("/reason", input.Reason);
        var s = await LockedAsync(id, version, ct);
        if (s.Status != SettlementStates.Draft) throw Errors.State("Somente rascunho pode ser descartado.");
        var (items, _) = await ItemsAsync(s, ct);
        Db.SettlementItems.RemoveRange(items);
        s.Status = SettlementStates.Canceled;
        s.CancelReason = reason;
        s.Total = 0;
        kit.Audit.Record("comissoes.discard", "settlement", s.Id,
            [new FieldChange("status", SettlementStates.Draft, SettlementStates.Canceled), new FieldChange("items", items.Count.ToString(CultureInfo.InvariantCulture), "0")],
            reason, branchId: s.BranchId);
        await kit.SaveAsync(ct);
        return s.Id;
    }
}
