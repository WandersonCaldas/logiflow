using System.Text.Json;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Auditoria.Retention;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LogiFlow.Api.Modules.Auditoria.Privacy;

/// <summary>
/// Inventário de tratamento observável (RNF-16): fontes de dados pessoais e políticas de retenção registradas pelos
/// módulos, com a última execução de expurgo por categoria (lida da trilha do próprio tenant) e retenções ativas.
/// </summary>
public sealed class PrivacyInventory(AppDbContext db, RequestContext rc, IEnumerable<IPersonalDataSource> sources,
    IEnumerable<IRetentionPolicy> policies, IOptions<RetentionOptions> options)
{
    public async Task<PrivacyInventoryView> GetAsync(CancellationToken ct)
    {
        var tenant = rc.RequireTenant();
        var runs = await db.Audit.AsNoTracking()
            .Where(a => a.TenantId == tenant && a.Action == RetentionRunner.AuditAction)
            .OrderByDescending(a => a.OccurredAt).Take(200)
            .Select(a => new { a.OccurredAt, a.ChangesJson }).ToListAsync(ct);
        var last = new Dictionary<string, (DateTimeOffset At, int Purged, int Held)>(StringComparer.Ordinal);
        foreach (var r in runs)
        {
            var f = Fields(r.ChangesJson);
            if (!f.TryGetValue("category", out var cat) || cat is null || last.ContainsKey(cat)) continue;
            if (f.GetValueOrDefault("dryRun") == "true") continue;
            last[cat] = (r.OccurredAt, int.TryParse(f.GetValueOrDefault("purged"), out var p) ? p : 0,
                int.TryParse(f.GetValueOrDefault("held"), out var h) ? h : 0);
        }
        var retention = policies.Select(p =>
        {
            var days = options.Value.DaysFor(p);
            var has = last.TryGetValue(p.Category, out var l);
            return new RetentionPolicyView(p.Category, p.Label, p.Module, Math.Max(days, 0), p.Effect, days >= 0,
                has ? l.At : null, has ? l.Purged : null, has ? l.Held : null);
        }).OrderBy(p => p.Category, StringComparer.Ordinal).ToList();
        var src = sources.Select(s => new PersonalDataSourceView(s.Category, s.Label, s.Module, Supports(s.Supports)))
            .OrderBy(s => s.Category, StringComparer.Ordinal).ToList();
        var holds = await db.LegalHolds.CountAsync(h => h.TenantId == tenant && h.Active, ct);
        return new PrivacyInventoryView(src, retention, holds);
    }

    private static IReadOnlyList<string> Supports(PersonalDataSupport s)
    {
        var list = new List<string>();
        if (s.HasFlag(PersonalDataSupport.Extract)) list.Add("extract");
        if (s.HasFlag(PersonalDataSupport.Restrict)) list.Add("restrict");
        if (s.HasFlag(PersonalDataSupport.Anonymize)) list.Add("anonymize");
        return list;
    }

    private static Dictionary<string, string?> Fields(string json)
    {
        var d = new Dictionary<string, string?>(StringComparer.Ordinal);
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var e in doc.RootElement.EnumerateArray())
                if (e.TryGetProperty("field", out var f) && f.GetString() is { } k)
                    d[k] = e.TryGetProperty("after", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
        }
        catch (JsonException) { }
        return d;
    }
}
