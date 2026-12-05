using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Organizacao;
using LogiFlow.Api.Modules.Organizacao.Data;
using Microsoft.EntityFrameworkCore;
using Calendar = LogiFlow.Api.Modules.Organizacao.Data.Calendar;

namespace LogiFlow.Api.Modules.Cadastros;

/// <summary>
/// M25 · política da empresa, calendários e motivos (RF-25-01) e persistência da política de SLA de M20 (TL-20-02).
/// Toda alteração tem motivo (exceto a política de SLA, cujo contrato não o prevê), vigência e diff auditado.
/// </summary>
public sealed class ConfiguracoesService(CadastroKit kit, AuditWriter audit, Idempotency idempotency)
    : IOperationalSettings, ICalendarCatalog, ISlaPolicyCatalog, IReasonCatalog
{
    private readonly AppDbContext db = kit.Db;

    // ================================================================== política da empresa (SettingsVersion)

    /// <summary>Forma persistida em cfg.settings_version.settings (schema explícito, dados.md).</summary>
    private sealed class StoredSettings
    {
        public string Schema { get; set; } = "settings-input";
        public int SchemaVersion { get; set; } = 1;
        public bool AllowCoverageException { get; set; }
        public int RedeliveryRequestHours { get; set; } = 48;
        public int MaxExtraAttempts { get; set; } = 1;
        public int MaxBackdateHours { get; set; } = 72;
        public string BillingTrigger { get; set; } = "completion";
        public int BulkLimit { get; set; } = 500;
        public string TravelFactor { get; set; } = "1.30";
        public string TravelSpeedKmh { get; set; } = "22.00";
        public int DefaultStopMinutes { get; set; } = 8;
    }

    private static readonly JsonSerializerOptions StoreJson = new(JsonSerializerDefaults.Web);

    private static StoredSettings Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<StoredSettings>(json, StoreJson) ?? new StoredSettings();
        }
        catch (JsonException)
        {
            return new StoredSettings();
        }
    }

    private static SettingsView ToSettingsView(StoredSettings s) => new(s.AllowCoverageException, s.RedeliveryRequestHours,
        s.MaxExtraAttempts, s.MaxBackdateHours, s.BillingTrigger, s.BulkLimit, s.TravelFactor, s.TravelSpeedKmh, s.DefaultStopMinutes);

    private static Dictionary<string, string?> Flat(StoredSettings s) => new()
    {
        ["allowCoverageException"] = s.AllowCoverageException ? "true" : "false",
        ["redeliveryRequestHours"] = s.RedeliveryRequestHours.ToString(CultureInfo.InvariantCulture),
        ["maxExtraAttempts"] = s.MaxExtraAttempts.ToString(CultureInfo.InvariantCulture),
        ["maxBackdateHours"] = s.MaxBackdateHours.ToString(CultureInfo.InvariantCulture),
        ["billingTrigger"] = s.BillingTrigger,
        ["bulkLimit"] = s.BulkLimit.ToString(CultureInfo.InvariantCulture),
        ["travelFactor"] = s.TravelFactor, ["travelSpeedKmh"] = s.TravelSpeedKmh,
        ["defaultStopMinutes"] = s.DefaultStopMinutes.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>EP-25-01: versão vigente, diferenças para a anterior e próxima versão prevista.</summary>
    public async Task<SettingsVersionView> CurrentSettingsAsync(CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var now = kit.Now;
        var rows = await db.SettingsVersions.AsNoTracking().Where(s => s.TenantId == tenant).OrderBy(s => s.EffectiveAt).ToListAsync(ct);
        if (rows.Count == 0) throw Errors.NotFound();
        var current = rows.LastOrDefault(r => r.EffectiveAt <= now) ?? rows[0];
        return SettingsViewOf(current, rows, now);
    }

    private static SettingsVersionView SettingsViewOf(SettingsVersion current, List<SettingsVersion> rows, DateTimeOffset now)
    {
        var idx = rows.IndexOf(current);
        var settings = Parse(current.SettingsJson);
        var changes = idx > 0
            ? AuditWriter.Diff(Flat(Parse(rows[idx - 1].SettingsJson)), Flat(settings)).Select(c => new SettingsChange(c.Field, c.Before, c.After)).ToList()
            : [];
        var upcoming = rows.FirstOrDefault(r => r.EffectiveAt > now && r.EffectiveAt > current.EffectiveAt);
        return new SettingsVersionView(current.Id, current.Version, current.CreatedAt, current.UpdatedAt, current.Revision,
            ToSettingsView(settings), current.EffectiveAt, current.Reason, changes,
            upcoming is null ? null : new UpcomingVersion(upcoming.Revision, upcoming.EffectiveAt));
    }

    /// <summary>EP-25-02: publica nova versão (POST com Idempotency-Key). Limites da fundação são tetos (RN-25-03).</summary>
    public async Task<SettingsVersionView> PublishSettingsAsync(SettingsVersionInput input, CancellationToken ct)
    {
        var s = input.Settings ?? throw Errors.Field("/settings", "obrigatorio", "Informe os parâmetros.");
        var stored = new StoredSettings
        {
            AllowCoverageException = s.AllowCoverageException!.Value,
            RedeliveryRequestHours = CadastroValidation.IntRange("/settings/redeliveryRequestHours", s.RedeliveryRequestHours, 1, 720),
            MaxExtraAttempts = CadastroValidation.IntRange("/settings/maxExtraAttempts", s.MaxExtraAttempts, 0, 5),
            MaxBackdateHours = CadastroValidation.IntRange("/settings/maxBackdateHours", s.MaxBackdateHours, 0, 168),
            BillingTrigger = s.BillingTrigger?.Trim() is "accept" or "completion" ? s.BillingTrigger.Trim()
                : throw Errors.Field("/settings/billingTrigger", "invalido", "Use accept ou completion."),
            // RNF-09: lotes de até 500 itens.
            BulkLimit = CadastroValidation.IntRange("/settings/bulkLimit", s.BulkLimit, 1, 500),
            TravelFactor = Dec2("/settings/travelFactor", s.TravelFactor, 1m, 3m),
            TravelSpeedKmh = Dec2("/settings/travelSpeedKmh", s.TravelSpeedKmh, 1m, 120m),
            DefaultStopMinutes = CadastroValidation.IntRange("/settings/defaultStopMinutes", s.DefaultStopMinutes, 1, 120),
        };
        var effectiveAt = input.EffectiveAt!.Value.ToUniversalTime();
        var reason = OrgValidation.Text("/reason", input.Reason, 1000);
        var canonical = new { stored, effectiveAt, reason };

        var (result, _) = await idempotency.RunAsync("configuracoes.settings.publish", canonical, async () =>
        {
            var tenant = kit.Tenant;
            await kit.LockAsync("settings", ct);
            var rows = await db.SettingsVersions.AsNoTracking().Where(x => x.TenantId == tenant)
                .Select(x => new VersionRow(x.Id, "settings", x.Revision, x.EffectiveAt, true)).ToListAsync(ct);
            var revision = Versioning.NextRevision(rows, effectiveAt, kit.Now);
            var previous = await db.SettingsVersions.AsNoTracking().Where(x => x.TenantId == tenant).OrderByDescending(x => x.EffectiveAt)
                .FirstOrDefaultAsync(ct);
            var row = new SettingsVersion
            {
                TenantId = tenant, Revision = revision, EffectiveAt = effectiveAt, Reason = reason,
                SettingsJson = JsonSerializer.Serialize(stored, StoreJson),
            };
            db.SettingsVersions.Add(row);
            await kit.SaveAsync(ct, "Já existe versão com esta vigência.");
            var diff = AuditWriter.Diff(previous is null ? new Dictionary<string, string?>() : Flat(Parse(previous.SettingsJson)), Flat(stored))
                .Append(new FieldChange("effectiveAt", previous?.EffectiveAt.UtcDateTime.ToString("O"), effectiveAt.UtcDateTime.ToString("O")))
                .Append(new FieldChange("revision", previous?.Revision.ToString(CultureInfo.InvariantCulture), revision.ToString(CultureInfo.InvariantCulture)));
            audit.Record("configuracoes.settings.publish", "settings_version", row.Id, diff, reason);
            await db.SaveChangesAsync(ct);
            return new Idempotency.Replay(row.Id.ToString(), 201);
        }, ct);

        var id = Guid.Parse(result.ResultRef!);
        var all = await db.SettingsVersions.AsNoTracking().Where(x => x.TenantId == kit.Tenant).OrderBy(x => x.EffectiveAt).ToListAsync(ct);
        return SettingsViewOf(all.Single(x => x.Id == id), all, kit.Now);
    }

    private static string Dec2(string field, string? raw, decimal min, decimal max)
    {
        var s = (raw ?? "").Trim();
        if (!decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) || v < min || v > max ||
            (s.Contains('.') && s[(s.IndexOf('.') + 1)..].Length > 2))
            throw Errors.Field(field, "invalido", $"Use decimal com até duas casas entre {min:0.00} e {max:0.00}.");
        return v.ToString("0.00", CultureInfo.InvariantCulture);
    }

    public async Task<SettingsSnapshot> ResolveAsync(DateTimeOffset at, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var row = await db.SettingsVersions.AsNoTracking().Where(x => x.TenantId == tenant && x.EffectiveAt <= at)
                      .OrderByDescending(x => x.EffectiveAt).FirstOrDefaultAsync(ct)
                  ?? await db.SettingsVersions.AsNoTracking().Where(x => x.TenantId == tenant).OrderBy(x => x.EffectiveAt).FirstOrDefaultAsync(ct);
        var s = row is null ? new StoredSettings() : Parse(row.SettingsJson);
        return new SettingsSnapshot(row?.Revision ?? 0, s.AllowCoverageException, s.RedeliveryRequestHours, s.MaxExtraAttempts,
            s.MaxBackdateHours, s.BillingTrigger, s.BulkLimit, decimal.Parse(s.TravelFactor, CultureInfo.InvariantCulture),
            decimal.Parse(s.TravelSpeedKmh, CultureInfo.InvariantCulture), s.DefaultStopMinutes);
    }

    // ================================================================== calendários

    private static readonly Dictionary<string, Expression<Func<Calendar, object>>> CalendarSort = new()
    {
        ["createdAt"] = c => c.CreatedAt, ["code"] = c => c.Code, ["name"] = c => c.Name, ["effectiveAt"] = c => c.EffectiveAt,
    };

    public async Task<Page<CalendarView>> ListCalendarsAsync(PageQuery page, CancellationToken ct)
    {
        var q = page.Validate(CalendarSort.Keys);
        var tenant = kit.Tenant;
        var query = db.Calendars.AsNoTracking().Where(c => c.TenantId == tenant);
        if (q is not null)
        {
            var p = CadastroKit.Like(q);
            query = query.Where(c => EF.Functions.ILike(EF.Functions.Unaccent(c.Code), EF.Functions.Unaccent(p)) ||
                                     EF.Functions.ILike(EF.Functions.Unaccent(c.Name), EF.Functions.Unaccent(p)));
        }
        var result = await query.ToPageAsync(page, CalendarSort, c => c.Id, c => c, ct: ct);
        var views = await CalendarViewsAsync(result.Items, ct);
        return new Page<CalendarView>(views, result.PageNumber, result.PageSize, result.Total);
    }

    private async Task<List<CalendarView>> CalendarViewsAsync(IReadOnlyList<Calendar> items, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var codes = items.Select(c => c.Code).Distinct().ToList();
        var rows = await db.Calendars.AsNoTracking().Where(c => c.TenantId == tenant && codes.Contains(c.Code))
            .Select(c => new VersionRow(c.Id, c.Code, c.Revision, c.EffectiveAt, true)).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var branchRefs = await db.Branches.AsNoTracking().Where(b => b.TenantId == tenant && ids.Contains(b.CalendarId))
            .Select(b => new { b.Id, b.CalendarId }).ToListAsync(ct);
        var current = Versioning.CurrentByCode(rows, kit.Now);
        return items.Select(c =>
        {
            var codeIds = rows.Where(r => r.Code == c.Code).Select(r => r.Id).ToHashSet();
            var branches = branchRefs.Where(b => codeIds.Contains(b.CalendarId)).Select(b => b.Id).Order().ToList();
            return ToView(c, Versioning.StatusOf(new VersionRow(c.Id, c.Code, c.Revision, c.EffectiveAt), current, kit.Now), branches);
        }).ToList();
    }

    private static CalendarView ToView(Calendar c, string status, IReadOnlyList<Guid> branchIds) => new(
        c.Id, c.Version, c.CreatedAt, c.UpdatedAt, c.Code, c.Name, c.Revision,
        c.Weekdays.OrderBy(d => d.Weekday).Select(d => new DayWindowsDto(d.Weekday,
            d.Windows.Select(w => new TimeWindowDto(w.OpensAt, w.ClosesAt)).ToList())).ToList(),
        c.Holidays.Order().ToList(), c.EffectiveAt, c.Reason, status, branchIds);

    public async Task<CalendarView> GetCalendarAsync(Guid id, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var c = await db.Calendars.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct) ?? throw Errors.NotFound();
        return (await CalendarViewsAsync([c], ct))[0];
    }

    public Task<Saved<CalendarView>> PutCalendarAsync(Guid id, CalendarInput input, CancellationToken ct) =>
        kit.WithOptionalKeyAsync("configuracoes.calendar.put", id, input, () => PutCalendarCoreAsync(id, input, ct),
            () => GetCalendarAsync(id, ct), ct);

    private async Task<Saved<CalendarView>> PutCalendarCoreAsync(Guid id, CalendarInput input, CancellationToken ct)
    {
        var code = OrgValidation.Code("/code", input.Code);
        var name = OrgValidation.Text("/name", input.Name);
        var weekdays = BusinessCalendar.ValidateWeek(input.Weekdays);
        var holidays = input.Holidays ?? [];
        if (holidays.Count > 400) throw Errors.Field("/holidays", "limite", "Use até 400 feriados por versão.");
        if (holidays.Distinct().Count() != holidays.Count) throw Errors.Field("/holidays", "duplicado", "Data de feriado repetida.");
        var effectiveAt = input.EffectiveAt!.Value.ToUniversalTime();
        var reason = OrgValidation.Text("/reason", input.Reason, 1000);
        var tenant = kit.Tenant;
        var hasWindow = weekdays.Any(d => d.Windows.Count > 0);

        await kit.LockAsync("calendar:" + code, ct);
        var rows = await db.Calendars.AsNoTracking().Where(c => c.TenantId == tenant && c.Code == code)
            .Select(c => new VersionRow(c.Id, c.Code, c.Revision, c.EffectiveAt, true)).ToListAsync(ct);
        if (!hasWindow && rows.Count > 0)
        {
            var ids = rows.Select(r => r.Id).ToList();
            if (await db.SlaPolicies.AsNoTracking().AnyAsync(p => p.TenantId == tenant && p.Mode == "business" && ids.Contains(p.CalendarId), ct))
                throw new ProblemException(422, "REGRA_VIOLADA", "Calendário vinculado a SLA em minutos úteis exige ao menos uma janela útil na semana.",
                    [new FieldError("/weekdays", "sem_janela", "Inclua ao menos uma janela útil.")]);
        }

        if (kit.CreateOnly)
        {
            kit.RequireCreateHeaders();
            await kit.EnsureNewIdAsync(db.Calendars, id, ct);
            var revision = Versioning.NextRevision(rows, effectiveAt, kit.Now);
            var c = new Calendar
            {
                Id = id, TenantId = tenant, Code = code, Name = name, Revision = revision, Weekdays = weekdays,
                Holidays = holidays.Order().ToList(), EffectiveAt = effectiveAt, Reason = reason,
            };
            db.Calendars.Add(c);
            await kit.SaveAsync(ct, "Já existe versão deste calendário com a mesma vigência.");
            audit.Record("configuracoes.calendar.publish", "calendar", id,
                CalendarSnapshotOf(c).Select(kv => new FieldChange(kv.Key, null, kv.Value)), reason);
            await db.SaveChangesAsync(ct);
            return new Saved<CalendarView>(await GetCalendarAsync(id, ct), true);
        }

        var cal = await db.Calendars.SingleOrDefaultAsync(c => c.TenantId == tenant && c.Id == id, ct) ?? throw Errors.NotFound();
        kit.RequireMatch(cal.Version);
        if (cal.Code != code) throw Errors.Field("/code", "imutavel", "O código do calendário não muda entre versões.");
        Versioning.RequireEditable(rows, id, effectiveAt, kit.Now);
        var before = CalendarSnapshotOf(cal);
        cal.Name = name;
        cal.Weekdays = weekdays;
        cal.Holidays = holidays.Order().ToList();
        cal.EffectiveAt = effectiveAt;
        cal.Reason = reason;
        var changes = AuditWriter.Diff(before, CalendarSnapshotOf(cal)).ToList();
        if (changes.Count == 0) return new Saved<CalendarView>(await GetCalendarAsync(id, ct), false);
        db.Entry(cal).Property(x => x.UpdatedAt).IsModified = true;
        await kit.SaveAsync(ct, "Já existe versão deste calendário com a mesma vigência.");
        audit.Record("configuracoes.calendar.update", "calendar", id, changes, reason);
        await db.SaveChangesAsync(ct);
        return new Saved<CalendarView>(await GetCalendarAsync(id, ct), false);
    }

    private static Dictionary<string, string?> CalendarSnapshotOf(Calendar c) => new()
    {
        ["code"] = c.Code, ["name"] = c.Name, ["revision"] = c.Revision.ToString(CultureInfo.InvariantCulture),
        ["weekdays"] = string.Join(' ', c.Weekdays.OrderBy(d => d.Weekday)
            .Select(d => d.Weekday + "=" + string.Join(',', d.Windows.Select(w => w.OpensAt + "-" + w.ClosesAt)))),
        ["holidays"] = string.Join(',', c.Holidays.Order().Select(h => h.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))),
        ["effectiveAt"] = c.EffectiveAt.UtcDateTime.ToString("O"),
    };

    async Task<CalendarSnapshot?> ICalendarCatalog.ResolveAsync(Guid calendarId, DateTimeOffset at, CancellationToken ct)
    {
        var c = await ResolveCalendarRowAsync(calendarId, at, ct);
        return c is null ? null : CalendarSnapshot.From(c);
    }

    private async Task<Calendar?> ResolveCalendarRowAsync(Guid calendarId, DateTimeOffset at, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var row = await db.Calendars.AsNoTracking().SingleOrDefaultAsync(c => c.TenantId == tenant && c.Id == calendarId, ct);
        if (row is null) return null;
        return await db.Calendars.AsNoTracking().Where(c => c.TenantId == tenant && c.Code == row.Code && c.EffectiveAt <= at)
            .OrderByDescending(c => c.EffectiveAt).FirstOrDefaultAsync(ct) ?? row;
    }

    // ================================================================== motivos

    private static readonly IReadOnlySet<string> Categories = new HashSet<string> { "delivery", "pickup", "return", "sla", "custody" };

    private static readonly Dictionary<string, Expression<Func<Reason, object>>> ReasonSort = new()
    {
        ["createdAt"] = r => r.CreatedAt, ["code"] = r => r.Code, ["category"] = r => r.Category, ["severity"] = r => r.Severity,
    };

    public static ReasonView ToView(Reason r) => new(r.Id, r.Version, r.CreatedAt, r.UpdatedAt, r.Code, r.Revision, r.Category, r.Severity,
        r.Label, r.PublicLabel, r.RequiresEvidence, r.BlocksProgress, r.Active);

    public async Task<Page<ReasonView>> ListReasonsAsync(PageQuery page, string? category, bool? active, CancellationToken ct)
    {
        var q = page.Validate(ReasonSort.Keys);
        if (category is not null && !Categories.Contains(category)) throw Errors.Field("/query/category", "invalido", "Categoria desconhecida.");
        var tenant = kit.Tenant;
        var query = db.Reasons.AsNoTracking().Where(r => r.TenantId == tenant);
        if (category is not null) query = query.Where(r => r.Category == category);
        if (active is not null) query = query.Where(r => r.Active == active);
        if (q is not null)
        {
            var p = CadastroKit.Like(q);
            query = query.Where(r => EF.Functions.ILike(r.Code, p) || EF.Functions.ILike(EF.Functions.Unaccent(r.Label), EF.Functions.Unaccent(p)));
        }
        var result = await query.ToPageAsync(page, ReasonSort, r => r.Id, r => r, ct: ct);
        return new Page<ReasonView>(result.Items.Select(ToView).ToList(), result.PageNumber, result.PageSize, result.Total);
    }

    public async Task<ReasonView> GetReasonAsync(Guid id, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        return ToView(await db.Reasons.AsNoTracking().SingleOrDefaultAsync(r => r.TenantId == tenant && r.Id == id, ct) ?? throw Errors.NotFound());
    }

    public Task<Saved<ReasonView>> PutReasonAsync(Guid id, ReasonInput input, CancellationToken ct) =>
        kit.WithOptionalKeyAsync("configuracoes.reason.put", id, input, () => PutReasonCoreAsync(id, input, ct),
            () => GetReasonAsync(id, ct), ct);

    private async Task<Saved<ReasonView>> PutReasonCoreAsync(Guid id, ReasonInput input, CancellationToken ct)
    {
        var code = OrgValidation.Code("/code", input.Code);
        var category = (input.Category ?? "").Trim();
        if (!Categories.Contains(category)) throw Errors.Field("/category", "invalido", "Use delivery, pickup, return, sla ou custody.");
        var severity = CadastroValidation.IntRange("/severity", input.Severity, 1, 5);
        var label = OrgValidation.Text("/label", input.Label);
        var publicLabel = OrgValidation.OptionalText("/publicLabel", input.PublicLabel);
        var changeReason = OrgValidation.Text("/reason", input.Reason, 1000);
        var tenant = kit.Tenant;

        if (kit.CreateOnly)
        {
            kit.RequireCreateHeaders();
            await kit.EnsureNewIdAsync(db.Reasons, id, ct);
            if (await db.Reasons.AsNoTracking().AnyAsync(r => r.TenantId == tenant && r.Code == code, ct))
                throw Errors.Duplicate("Já existe motivo com este código.");
            var r = new Reason
            {
                Id = id, TenantId = tenant, Code = code, Revision = 1, Category = category, Severity = severity, Label = label,
                PublicLabel = publicLabel, RequiresEvidence = input.RequiresEvidence!.Value, BlocksProgress = input.BlocksProgress!.Value,
                Active = input.Active!.Value,
            };
            db.Reasons.Add(r);
            db.ReasonHistory.Add(History(r, changeReason));
            await kit.SaveAsync(ct, "Já existe motivo com este código.");
            audit.Record("configuracoes.reason.create", "reason", id, ReasonSnapshot(r).Select(kv => new FieldChange(kv.Key, null, kv.Value)),
                changeReason);
            await db.SaveChangesAsync(ct);
            return new Saved<ReasonView>(ToView(r), true);
        }

        var reason = await db.Reasons.SingleOrDefaultAsync(r => r.TenantId == tenant && r.Id == id, ct) ?? throw Errors.NotFound();
        kit.RequireMatch(reason.Version);
        if (reason.Code != code) throw Errors.Field("/code", "imutavel", "O código do motivo é estável e não pode ser alterado.");
        var before = ReasonSnapshot(reason);
        reason.Category = category;
        reason.Severity = severity;
        reason.Label = label;
        reason.PublicLabel = publicLabel;
        reason.RequiresEvidence = input.RequiresEvidence!.Value;
        reason.BlocksProgress = input.BlocksProgress!.Value;
        reason.Active = input.Active!.Value;
        var changes = AuditWriter.Diff(before, ReasonSnapshot(reason)).ToList();
        if (changes.Count == 0) return new Saved<ReasonView>(ToView(reason), false);
        // Publicação de nova versão: ocorrências anteriores guardam código e fotografia resolvida (RN-25-02).
        reason.Revision++;
        db.ReasonHistory.Add(History(reason, changeReason));
        await kit.SaveAsync(ct);
        var action = before["active"] == "true" && !reason.Active ? "configuracoes.reason.deactivate"
            : before["active"] == "false" && reason.Active ? "configuracoes.reason.activate" : "configuracoes.reason.publish";
        audit.Record(action, "reason", id, changes.Append(new FieldChange("revision", (reason.Revision - 1).ToString(CultureInfo.InvariantCulture),
            reason.Revision.ToString(CultureInfo.InvariantCulture))), changeReason);
        await db.SaveChangesAsync(ct);
        return new Saved<ReasonView>(ToView(reason), false);
    }

    private ReasonHistory History(Reason r, string changeReason) => new()
    {
        Id = Guid.CreateVersion7(), TenantId = r.TenantId, ReasonId = r.Id, Code = r.Code, Revision = r.Revision, Category = r.Category,
        Severity = r.Severity, Label = r.Label, PublicLabel = r.PublicLabel, RequiresEvidence = r.RequiresEvidence,
        BlocksProgress = r.BlocksProgress, Active = r.Active, ChangeReason = changeReason, CreatedBy = kit.Rc.MembershipId,
        CreatedAt = kit.Now,
    };

    private static Dictionary<string, string?> ReasonSnapshot(Reason r) => new()
    {
        ["category"] = r.Category, ["severity"] = r.Severity.ToString(CultureInfo.InvariantCulture), ["label"] = r.Label,
        ["publicLabel"] = r.PublicLabel, ["requiresEvidence"] = r.RequiresEvidence ? "true" : "false",
        ["blocksProgress"] = r.BlocksProgress ? "true" : "false", ["active"] = r.Active ? "true" : "false",
    };

    async Task<ReasonSnapshot?> IReasonCatalog.ResolveAsync(string code, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var r = await db.Reasons.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Code == code, ct);
        return r is null ? null : new ReasonSnapshot(r.Id, r.Code, r.Revision, r.Category, r.Severity, r.Label, r.PublicLabel,
            r.RequiresEvidence, r.BlocksProgress, r.Active);
    }

    // ================================================================== política de SLA (M20, persistência PK-03)

    private static readonly Dictionary<string, Expression<Func<SlaPolicy, object>>> PolicySort = new()
    {
        ["createdAt"] = p => p.CreatedAt, ["code"] = p => p.Code, ["effectiveAt"] = p => p.EffectiveAt,
    };

    public async Task<Page<SlaPolicyView>> ListPoliciesAsync(PageQuery page, CancellationToken ct)
    {
        var q = page.Validate(PolicySort.Keys);
        var tenant = kit.Tenant;
        var query = db.SlaPolicies.AsNoTracking().Where(p => p.TenantId == tenant);
        if (q is not null)
        {
            var like = CadastroKit.Like(q);
            query = query.Where(p => EF.Functions.ILike(p.Code, like));
        }
        var result = await query.ToPageAsync(page, PolicySort, p => p.Id, p => p, ct: ct);
        return new Page<SlaPolicyView>(await PolicyViewsAsync(result.Items, ct), result.PageNumber, result.PageSize, result.Total);
    }

    private async Task<List<SlaPolicyView>> PolicyViewsAsync(IReadOnlyList<SlaPolicy> items, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var codes = items.Select(p => p.Code).Distinct().ToList();
        var rows = await db.SlaPolicies.AsNoTracking().Where(p => p.TenantId == tenant && codes.Contains(p.Code))
            .Select(p => new VersionRow(p.Id, p.Code, p.Revision, p.EffectiveAt, true)).ToListAsync(ct);
        var current = Versioning.CurrentByCode(rows, kit.Now);
        return items.Select(p => new SlaPolicyView(p.Id, p.Version, p.CreatedAt, p.UpdatedAt, p.Code, p.Revision, p.CalendarId, p.Minutes,
            p.Mode, p.AlertMinutes, p.PauseCodes, p.EffectiveAt,
            Versioning.StatusOf(new VersionRow(p.Id, p.Code, p.Revision, p.EffectiveAt), current, kit.Now))).ToList();
    }

    public async Task<SlaPolicyView> GetPolicyAsync(Guid id, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var p = await db.SlaPolicies.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct) ?? throw Errors.NotFound();
        return (await PolicyViewsAsync([p], ct))[0];
    }

    public Task<Saved<SlaPolicyView>> PutPolicyAsync(Guid id, SlaPolicyInput input, CancellationToken ct) =>
        kit.WithOptionalKeyAsync("indicadores.policy.put", id, input, () => PutPolicyCoreAsync(id, input, ct),
            () => GetPolicyAsync(id, ct), ct);

    private async Task<Saved<SlaPolicyView>> PutPolicyCoreAsync(Guid id, SlaPolicyInput input, CancellationToken ct)
    {
        var code = OrgValidation.Code("/code", input.Code);
        var mode = (input.Mode ?? "").Trim();
        if (mode is not ("business" or "elapsed")) throw Errors.Field("/mode", "invalido", "Use business ou elapsed.");
        var minutes = CadastroValidation.IntRange("/minutes", input.Minutes, 1, 525_600);
        var alert = CadastroValidation.IntRange("/alertMinutes", input.AlertMinutes, 0, minutes - 1);
        var calendarId = input.CalendarId!.Value;
        var effectiveAt = input.EffectiveAt!.Value.ToUniversalTime();
        var tenant = kit.Tenant;
        var pauseCodes = (input.PauseCodes ?? []).Select(c => (c ?? "").Trim().ToUpperInvariant()).ToList();
        if (pauseCodes.Count > 20) throw Errors.Field("/pauseCodes", "limite", "Use até 20 motivos de pausa.");
        if (pauseCodes.Distinct().Count() != pauseCodes.Count) throw Errors.Field("/pauseCodes", "duplicado", "Motivo repetido.");
        var known = await db.Reasons.AsNoTracking().Where(r => r.TenantId == tenant && pauseCodes.Contains(r.Code) && r.Category == "sla" && r.Active)
            .Select(r => r.Code).ToListAsync(ct);
        for (var i = 0; i < pauseCodes.Count; i++)
            if (!known.Contains(pauseCodes[i]))
                throw Errors.Field($"/pauseCodes/{i}", "invalido", "Use motivos ativos da categoria SLA.");
        var calendar = await db.Calendars.AsNoTracking().SingleOrDefaultAsync(c => c.TenantId == tenant && c.Id == calendarId, ct)
                       ?? throw Errors.Field("/calendarId", "inexistente", "Calendário inexistente.");
        if (mode == "business" && !CalendarSnapshot.From(calendar).HasBusinessWindow)
            throw new ProblemException(422, "REGRA_VIOLADA", "SLA em minutos úteis exige calendário com ao menos uma janela útil.",
                [new FieldError("/calendarId", "sem_janela", "Escolha um calendário com janela útil.")]);

        await kit.LockAsync("sla-policy:" + code, ct);
        var rows = await db.SlaPolicies.AsNoTracking().Where(p => p.TenantId == tenant && p.Code == code)
            .Select(p => new VersionRow(p.Id, p.Code, p.Revision, p.EffectiveAt, true)).ToListAsync(ct);

        if (kit.CreateOnly)
        {
            kit.RequireCreateHeaders();
            await kit.EnsureNewIdAsync(db.SlaPolicies, id, ct);
            var revision = Versioning.NextRevision(rows, effectiveAt, kit.Now);
            var p = new SlaPolicy
            {
                Id = id, TenantId = tenant, Code = code, Revision = revision, CalendarId = calendarId, Minutes = minutes, Mode = mode,
                AlertMinutes = alert, PauseCodes = pauseCodes, EffectiveAt = effectiveAt,
            };
            db.SlaPolicies.Add(p);
            await kit.SaveAsync(ct, "Já existe versão desta política com a mesma vigência.");
            audit.Record("indicadores.policy.publish", "sla_policy", id, PolicySnapshot(p).Select(kv => new FieldChange(kv.Key, null, kv.Value)));
            await db.SaveChangesAsync(ct);
            return new Saved<SlaPolicyView>(await GetPolicyAsync(id, ct), true);
        }

        var policy = await db.SlaPolicies.SingleOrDefaultAsync(p => p.TenantId == tenant && p.Id == id, ct) ?? throw Errors.NotFound();
        kit.RequireMatch(policy.Version);
        if (policy.Code != code) throw Errors.Field("/code", "imutavel", "O código da política não muda entre versões.");
        Versioning.RequireEditable(rows, id, effectiveAt, kit.Now);
        var before = PolicySnapshot(policy);
        policy.CalendarId = calendarId;
        policy.Minutes = minutes;
        policy.Mode = mode;
        policy.AlertMinutes = alert;
        policy.PauseCodes = pauseCodes;
        policy.EffectiveAt = effectiveAt;
        var changes = AuditWriter.Diff(before, PolicySnapshot(policy)).ToList();
        if (changes.Count == 0) return new Saved<SlaPolicyView>(await GetPolicyAsync(id, ct), false);
        db.Entry(policy).Property(x => x.UpdatedAt).IsModified = true;
        await kit.SaveAsync(ct, "Já existe versão desta política com a mesma vigência.");
        audit.Record("indicadores.policy.update", "sla_policy", id, changes);
        await db.SaveChangesAsync(ct);
        return new Saved<SlaPolicyView>(await GetPolicyAsync(id, ct), false);
    }

    private static Dictionary<string, string?> PolicySnapshot(SlaPolicy p) => new()
    {
        ["code"] = p.Code, ["revision"] = p.Revision.ToString(CultureInfo.InvariantCulture), ["calendarId"] = p.CalendarId.ToString(),
        ["minutes"] = p.Minutes.ToString(CultureInfo.InvariantCulture), ["mode"] = p.Mode,
        ["alertMinutes"] = p.AlertMinutes.ToString(CultureInfo.InvariantCulture), ["pauseCodes"] = string.Join(',', p.PauseCodes),
        ["effectiveAt"] = p.EffectiveAt.UtcDateTime.ToString("O"),
    };

    async Task<SlaPolicySnapshot?> ISlaPolicyCatalog.ResolveAsync(Guid policyId, DateTimeOffset at, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var row = await db.SlaPolicies.AsNoTracking().SingleOrDefaultAsync(p => p.TenantId == tenant && p.Id == policyId, ct);
        if (row is null) return null;
        var p = await db.SlaPolicies.AsNoTracking().Where(x => x.TenantId == tenant && x.Code == row.Code && x.EffectiveAt <= at)
            .OrderByDescending(x => x.EffectiveAt).FirstOrDefaultAsync(ct) ?? row;
        var calendar = await ResolveCalendarRowAsync(p.CalendarId, at, ct) ?? throw new InvalidOperationException("Calendário da política ausente.");
        return new SlaPolicySnapshot(p.Id, p.Code, p.Revision, p.Mode, p.Minutes, p.AlertMinutes, p.PauseCodes, p.EffectiveAt,
            CalendarSnapshot.From(calendar));
    }
}
