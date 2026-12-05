using System.Linq.Expressions;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Notificacoes.Outbox;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Notificacoes;

/// <summary>Central de notificações e preferências do próprio membro (RF-23-01, RF-23-03).</summary>
public sealed class NotificationService(AppDbContext db, RequestContext rc, Idempotency idempotency, AuditWriter audit,
    IEmailSender email, TimeProvider clock)
{
    private static readonly Dictionary<string, Expression<Func<Notification, object>>> Sort = new()
    {
        ["createdAt"] = n => n.DeliveredAt, ["deliveredAt"] = n => n.DeliveredAt, ["title"] = n => n.Title,
        ["category"] = n => n.Category,
    };

    private IQueryable<Notification> Mine()
    {
        var tenant = rc.RequireTenant();
        var me = rc.RequireMembership();
        return db.Notifications.Where(n => n.TenantId == tenant && n.MemberId == me);
    }

    public async Task<Page<NotificationView>> ListAsync(PageQuery q, bool? unread, string? category, CancellationToken ct)
    {
        var search = q.Validate(Sort.Keys);
        if (category is not null && !NotificationCatalog.Categories.Contains(category))
            throw Errors.Field("/category", "invalido", "Categoria desconhecida.");
        var query = Mine().AsNoTracking();
        if (unread == true) query = query.Where(n => n.ReadAt == null);
        if (unread == false) query = query.Where(n => n.ReadAt != null);
        if (category is not null) query = query.Where(n => n.Category == category);
        if (search is not null)
        {
            var pattern = "%" + search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(n => EF.Functions.ILike(EF.Functions.Unaccent(n.Title), EF.Functions.Unaccent(pattern))
                                     || EF.Functions.ILike(EF.Functions.Unaccent(n.Body), EF.Functions.Unaccent(pattern)));
        }
        var page = await query.ToPageAsync(q, Sort, n => n.Id,
            n => new NotificationView(n.Id, n.Category, n.Title, n.Body, n.ResourceType, n.ResourceId, n.DeliveredAt, n.ReadAt),
            "-deliveredAt", ct);
        // Link de recurso somente se o membro continua com a capacidade de leitura do tipo (destino reaplica regras).
        var portal = rc.Portal ?? "admin";
        var items = page.Items.Select(n => rc.Has(NotificationCatalog.ResourceCapability(n.ResourceType, portal) ?? "")
            ? n : n with { ResourceType = null, ResourceId = null }).ToList();
        return page with { Items = items };
    }

    /// <summary>EP-23-02/05: ids ou all, exclusivos. Só as do próprio membro; IDs alheios são ignorados.</summary>
    public async Task MarkReadAsync(MarkReadRequest req, CancellationToken ct)
    {
        var hasIds = req.Ids is { Count: > 0 };
        var all = req.All == true;
        if (hasIds == all)
            throw Errors.Field("/ids", "invalido", "Informe ids ou all, mas não ambos.");
        if (hasIds && req.Ids!.Distinct().Count() != req.Ids!.Count)
            throw Errors.Field("/ids", "duplicado", "IDs repetidos.");
        var ids = req.Ids ?? [];
        await idempotency.RunAsync("notificacoes.mark", new { ids = ids.OrderBy(i => i).ToList(), all }, async () =>
        {
            var now = clock.GetUtcNow();
            var q = Mine().Where(n => n.ReadAt == null);
            if (!all) q = q.Where(n => ids.Contains(n.Id));
            await q.ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now), ct);
            return new Idempotency.Replay(null, 204);
        }, ct);
    }

    public async Task<PreferencesView> GetPreferencesAsync(HttpResponse res, CancellationToken ct)
    {
        var p = await Current(ct, tracking: false);
        if (p is not null) ETags.Set(res, p.Version);
        return View(p);
    }

    /// <summary>
    /// EP-23-16/17: substituição; criação exige If-None-Match: *, atualização If-Match. Canal interno é obrigatório e
    /// não faz parte do recurso (não pode ser desativado).
    /// </summary>
    public async Task<PreferencesView> PutPreferencesAsync(PreferencesRequest req, HttpRequest http, HttpResponse res,
        CancellationToken ct)
    {
        var allowed = NotificationCatalog.CategoriesFor(rc.Portal ?? "admin");
        var events = req.EmailEvents.Select(e => e?.Trim() ?? "").ToList();
        var errors = events.Select((e, i) => (e, i)).Where(x => !allowed.Contains(x.e))
            .Select(x => new FieldError($"/emailEvents/{x.i}", "invalido", "Evento não disponível para e-mail.")).ToList();
        if (errors.Count > 0) throw Errors.Invalid("Revise os eventos informados.", [.. errors]);
        if (events.Distinct().Count() != events.Count) throw Errors.Field("/emailEvents", "duplicado", "Eventos repetidos.");
        var ordered = events.OrderBy(e => allowed.ToList().IndexOf(e)).ToList();

        var p = await Current(ct, tracking: true);
        if (p is null)
        {
            if (!ETags.IsCreateOnly(http))
            {
                if (!string.IsNullOrWhiteSpace(http.Headers.IfMatch.ToString())) throw Errors.StaleVersion(0);
                throw Errors.PreconditionRequired("Use If-None-Match: * para criar suas preferências.");
            }
            p = new NotificationPreference
            {
                Id = Guid.CreateVersion7(), TenantId = rc.RequireTenant(), ClientId = rc.ClientId, MemberId = rc.RequireMembership(), EmailEvents = ordered,
            };
            db.NotificationPreferences.Add(p);
            audit.Record("notification.preferences.create", "notification_preference", p.Id,
                [new FieldChange("emailEvents", null, string.Join(',', ordered))]);
        }
        else
        {
            if (ETags.IsCreateOnly(http)) throw Errors.StaleVersion(p.Version);
            ETags.RequireMatch(http, p.Version);
            var before = string.Join(',', p.EmailEvents);
            p.EmailEvents = ordered;
            audit.Record("notification.preferences.update", "notification_preference", p.Id,
                [new FieldChange("emailEvents", before, string.Join(',', ordered))]);
        }
        await db.SaveChangesAsync(ct);
        ETags.Set(res, p.Version);
        return View(p);
    }

    private Task<NotificationPreference?> Current(CancellationToken ct, bool tracking)
    {
        var tenant = rc.RequireTenant();
        var me = rc.RequireMembership();
        var q = db.NotificationPreferences.Where(p => p.TenantId == tenant && p.MemberId == me);
        return (tracking ? q : q.AsNoTracking()).SingleOrDefaultAsync(ct);
    }

    private PreferencesView View(NotificationPreference? p) =>
        new(p?.Version ?? 0, p?.EmailEvents ?? [], email.Available);
}
