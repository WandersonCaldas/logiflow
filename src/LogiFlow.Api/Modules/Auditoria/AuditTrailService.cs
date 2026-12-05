using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Notificacoes;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Auditoria;

/// <summary>Critérios normalizados de leitura da trilha (intervalo fechado-aberto [From, To)).</summary>
public sealed record AuditCriteria(DateTimeOffset From, DateTimeOffset To, Guid? BranchId, Guid? ActorId, string? Action, string? Entity,
    string? CorrelationId, string? Search = null);

/// <summary>
/// RF-24-01 · leitura da trilha (EP-24-01/02) e exportação assíncrona (EP-24-03). Leitura restrita ao tenant do
/// contexto e às filiais do vínculo (RLS + filtro explícito); entradas sem filial são de nível empresa. Valores são
/// mascarados na projeção. Exportar é ato auditado.
/// </summary>
public sealed class AuditTrailService(AppDbContext db, RequestContext rc, AuditWriter audit, JobService jobs, Idempotency idempotency,
    TimeProvider clock)
{
    public const int DefaultDays = 30;
    public const int MaxDays = 366;
    public static readonly TimeZoneInfo LocalZone = ResolveZone();

    private static readonly Dictionary<string, Expression<Func<AuditEntry, object>>> Sort = new()
    {
        ["occurredAt"] = a => a.OccurredAt, ["action"] = a => a.Action, ["resourceType"] = a => a.ResourceType,
        ["outcome"] = a => a.Outcome,
    };

    /// <summary>Consulta base no escopo do ator: tenant + filiais do vínculo (linhas sem filial são da empresa).</summary>
    public static IQueryable<AuditEntry> Scoped(AppDbContext db, RequestContext rc)
    {
        var tenant = rc.RequireTenant();
        var q = db.Audit.AsNoTracking().Where(a => a.TenantId == tenant);
        if (!(rc.AllBranches && rc.SelectedBranchId is null))
        {
            var ids = rc.BranchIds.ToList();
            q = q.Where(a => a.BranchId == null || ids.Contains(a.BranchId.Value));
        }
        return q;
    }

    public static IQueryable<AuditEntry> Apply(IQueryable<AuditEntry> q, AuditCriteria c)
    {
        q = q.Where(a => a.OccurredAt >= c.From && a.OccurredAt < c.To);
        if (c.BranchId is { } b) q = q.Where(a => a.BranchId == b);
        if (c.ActorId is { } actor) q = q.Where(a => a.ActorId == actor);
        if (c.Action is { } action) q = q.Where(a => a.Action == action || a.Action.StartsWith(action + "."));
        if (c.Entity is { } entity) q = q.Where(a => a.ResourceType == entity);
        if (c.CorrelationId is { } corr) q = q.Where(a => a.CorrelationId == corr);
        if (c.Search is { } s) q = q.Where(a => EF.Functions.ILike(a.Action, "%" + s + "%") || EF.Functions.ILike(a.ResourceType, "%" + s + "%"));
        return q;
    }

    public async Task<Page<AuditView>> ListAsync(PageQuery page, string? branchId, string? actorId, string? action, string? entity,
        string? from, string? to, string? correlationId, CancellationToken ct)
    {
        var search = page.Validate(Sort.Keys);
        var criteria = Criteria(from, to, ParseId("/branchId", branchId), ParseId("/actorId", actorId), action, entity, correlationId) with
        {
            Search = search,
        };
        if (criteria.BranchId is { } bf && !rc.BranchInScope(bf))
            return new Page<AuditView>([], page.EffectivePage, page.EffectiveSize, 0); // filtro fora do alcance: vazio
        var rows = await Apply(Scoped(db, rc), criteria).ToPageAsync(page, Sort, a => a.Id, a => a, "-occurredAt", ct);
        return new Page<AuditView>(rows.Items.Select(ToView).ToList(), rows.PageNumber, rows.PageSize, rows.Total);
    }

    public async Task<AuditView> GetAsync(Guid id, CancellationToken ct)
    {
        var entry = await Scoped(db, rc).SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw Errors.NotFound();
        return ToView(entry);
    }

    /// <summary>EP-24-03 · valida o filtro, audita a exportação e enfileira o job na mesma transação.</summary>
    public async Task<JobRef> ExportAsync(AuditExportRequest req, CancellationToken ct)
    {
        var f = req.Filters ?? throw Errors.Field("/filters", "obrigatorio", "Informe os filtros.");
        var c = Normalize(f.From ?? throw Errors.Field("/filters/from", "obrigatorio", "Informe o início."),
            f.To ?? throw Errors.Field("/filters/to", "obrigatorio", "Informe o fim."),
            f.BranchId, f.ActorId, f.Action, f.Entity, f.CorrelationId, "/filters");
        if (c.BranchId is { } b && !rc.BranchInScope(b)) throw Errors.NotFound();
        var payload = new AuditExportPayload(c.From, c.To, c.BranchId, c.ActorId, c.Action, c.Entity, c.CorrelationId);
        var (result, _) = await idempotency.RunAsync("auditoria.exportar", payload, async () =>
        {
            var job = await jobs.EnqueueAsync(AuditExportJob.KindName, payload, branchId: c.BranchId, ct: ct);
            audit.Record("auditoria.exportar", "job", job.Id,
            [
                new FieldChange("from", null, c.From.ToString("O", CultureInfo.InvariantCulture)),
                new FieldChange("to", null, c.To.ToString("O", CultureInfo.InvariantCulture)),
                new FieldChange("branchId", null, c.BranchId?.ToString()),
                new FieldChange("actorId", null, c.ActorId?.ToString()),
                new FieldChange("action", null, c.Action),
                new FieldChange("entity", null, c.Entity),
                new FieldChange("correlationId", null, c.CorrelationId),
            ], branchId: c.BranchId);
            await db.SaveChangesAsync(ct);
            return new Idempotency.Replay(job.Id.ToString(), 202);
        }, ct);
        var id = Guid.Parse(result.ResultRef!);
        var status = await db.Jobs.AsNoTracking().Where(j => j.Id == id).Select(j => j.Status).SingleOrDefaultAsync(ct)
                     ?? throw Errors.NotFound();
        return new JobRef(id, status);
    }

    public static AuditView ToView(AuditEntry a)
    {
        var changes = Deserialize(a.ChangesJson);
        return new AuditView(a.Id, a.ActorId, a.ServiceActor, a.ResourceType, a.ResourceId, a.Action, a.Outcome, a.OccurredAt,
            a.CorrelationId, a.RequestId, AuditMasking.Mask(a.ResourceType, changes),
            a.Reason is null ? null : AuditMasking.MaskText(a.Reason));
    }

    private static IReadOnlyList<FieldChange> Deserialize(string json)
    {
        try
        {
            var raw = JsonSerializer.Deserialize<List<RawChange>>(json, ReadOptions) ?? [];
            return raw.Where(r => !string.IsNullOrWhiteSpace(r.Field)).Select(r => new FieldChange(r.Field!, Str(r.Before), Str(r.After))).ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string? Str(JsonElement? e) => e is not { } v ? null : v.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.String => v.GetString(),
        _ => v.GetRawText(),
    };

    private sealed record RawChange(string? Field, JsonElement? Before, JsonElement? After);

    private static readonly JsonSerializerOptions ReadOptions = new(JsonSerializerDefaults.Web);

    // ------------------------------------------------------------------ filtros

    private AuditCriteria Criteria(string? from, string? to, Guid? branchId, Guid? actorId, string? action, string? entity,
        string? correlationId)
    {
        var now = clock.GetUtcNow();
        // Sem fim informado: inclui o instante corrente (intervalo fechado-aberto).
        var toTs = to is null ? now.AddSeconds(1) : ParseBound("/to", to, end: true);
        var fromTs = from is null ? toTs.AddDays(-DefaultDays) : ParseBound("/from", from, end: false);
        return Normalize(fromTs, toTs, branchId, actorId, action, entity, correlationId, "");
    }

    private static AuditCriteria Normalize(DateTimeOffset from, DateTimeOffset to, Guid? branchId, Guid? actorId, string? action,
        string? entity, string? correlationId, string prefix)
    {
        if (to <= from) throw Errors.Field(prefix + "/to", "invalido", "O fim deve ser posterior ao início.");
        if ((to - from).TotalDays > MaxDays) throw Errors.Field(prefix + "/from", "invalido", $"O intervalo máximo é de {MaxDays} dias.");
        return new AuditCriteria(from, to, branchId, actorId, Clean(prefix + "/action", action, 100), Clean(prefix + "/entity", entity, 60),
            Clean(prefix + "/correlationId", correlationId, 100));
    }

    private static string? Clean(string field, string? v, int max)
    {
        if (v is null) return null;
        v = v.Trim();
        if (v.Length == 0) return null;
        if (v.Length > max) throw Errors.Field(field, "invalido", $"Use até {max} caracteres.");
        return v;
    }

    private static Guid? ParseId(string field, string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        return Guid.TryParse(v, out var g) ? g : throw Errors.Field(field, "invalido", "Identificador inválido.");
    }

    /// <summary>Data (corte local, fuso de operação) ou timestamp ISO 8601 com offset. Fim por data é inclusivo.</summary>
    public static DateTimeOffset ParseBound(string field, string v, bool end)
    {
        if (DateOnly.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
        {
            var local = (end ? d.AddDays(1) : d).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
            return new DateTimeOffset(local, LocalZone.GetUtcOffset(local)).ToUniversalTime();
        }
        var t = v.IndexOf('T');
        var tail = t >= 0 ? v[t..] : "";
        if (t > 0 && (tail.EndsWith('Z') || tail.Contains('+') || tail.Contains('-')) &&
            DateTimeOffset.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out var ts))
            return ts.ToUniversalTime();
        throw Errors.Field(field, "invalido", "Use data AAAA-MM-DD ou timestamp ISO 8601 com fuso.");
    }

    private static TimeZoneInfo ResolveZone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.Utc; }
    }
}

/// <summary>Payload do job de exportação (filtros já normalizados; sem dados pessoais).</summary>
public sealed record AuditExportPayload(DateTimeOffset From, DateTimeOffset To, Guid? BranchId, Guid? ActorId, string? Action,
    string? Entity, string? CorrelationId);
