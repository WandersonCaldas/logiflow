using LogiFlow.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Notificacoes.Outbox;

/// <summary>
/// Fan-out de notificações (RN-23-01): uma notificação interna por destinatário elegível (capacidade e alcance
/// correntes), registro único por evento/canal/destinatário e e-mail apenas com opt-in e SMTP disponível.
/// </summary>
public sealed class NotificationFanout(IEmailSender email, TimeProvider clock) : IEventConsumer
{
    public string Name => "notifications";

    public bool Handles(string eventType) => NotificationCatalog.Events.ContainsKey(eventType);

    public async Task ConsumeAsync(AppDbContext db, OutboxMessage msg, EventPayload payload, CancellationToken ct)
    {
        var spec = NotificationCatalog.Events[msg.EventType];
        var members = await Members.ActiveAsync(db, msg.TenantId, payload.RecipientMemberId, ct);
        // M24 · cliente com restrição de contato não recebe aviso no portal nem e-mail, qualquer que seja o produtor.
        var clientRestricted = await ContactRestrictedAsync(db, msg.TenantId, msg.ClientId, ct);
        var eligible = members
            .Where(m => m.Has(m.Portal == "client" ? spec.ClientCapability : spec.AdminCapability))
            .Where(m => m.Reaches(msg.BranchId, msg.ClientId))
            .Where(m => !(clientRestricted && m.Portal == "client"))
            .ToList();
        if (eligible.Count == 0) return;

        var ids = eligible.Select(m => m.MembershipId).ToList();
        var optedIn = email.Available
            ? (await db.NotificationPreferences.AsNoTracking()
                    .Where(p => p.TenantId == msg.TenantId && ids.Contains(p.MemberId) && p.EmailEvents.Contains(spec.Category))
                    .Select(p => p.MemberId).ToListAsync(ct)).ToHashSet()
            : [];

        var now = clock.GetUtcNow();
        var title = spec.Title;
        var body = Render(spec.BodyTemplate, payload.Data);
        var resourceType = NotificationCatalog.ResourceCapabilities.ContainsKey(msg.AggregateType) ? msg.AggregateType : null;
        foreach (var m in eligible)
        {
            db.Notifications.Add(new Notification
            {
                Id = Guid.CreateVersion7(), TenantId = msg.TenantId, BranchId = msg.BranchId, ClientId = msg.ClientId,
                MemberId = m.MembershipId, EventId = msg.Id, Category = spec.Category, Title = title, Body = body,
                ResourceType = resourceType, ResourceId = resourceType is null ? null : msg.AggregateId, DeliveredAt = now,
            });
            db.NotificationDeliveries.Add(Delivery(msg, m.MembershipId, "internal", "sent", now));
            if (optedIn.Contains(m.MembershipId))
                db.NotificationDeliveries.Add(Delivery(msg, m.MembershipId, "smtp", "pending", now));
        }
    }

    /// <summary>
    /// M24 · restrição de contato do cliente (ContactRestricted, bloqueio ou anonimização do titular). Relida no consumo e
    /// no envio externo, pois a restrição pode ser aplicada depois da publicação do evento.
    /// </summary>
    public static Task<bool> ContactRestrictedAsync(AppDbContext db, Guid tenantId, Guid? clientId, CancellationToken ct) =>
        clientId is { } c
            ? db.Clients.AsNoTracking().AnyAsync(x => x.TenantId == tenantId && x.Id == c && x.ContactRestricted, ct)
            : Task.FromResult(false);

    /// <summary>Chave opaca do destinatário (vínculo), sem e-mail ou nome.</summary>
    public static string RecipientKey(Guid membershipId) => "m:" + membershipId.ToString("N");

    public static Guid? MemberOf(string recipientKey) =>
        recipientKey.StartsWith("m:", StringComparison.Ordinal) && Guid.TryParseExact(recipientKey[2..], "N", out var g) ? g : null;

    private static NotificationDelivery Delivery(OutboxMessage msg, Guid member, string channel, string state, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(), TenantId = msg.TenantId, BranchId = msg.BranchId, ClientId = msg.ClientId, EventId = msg.Id,
        RecipientKey = RecipientKey(member), Channel = channel, State = state, CreatedAt = now, UpdatedAt = now,
    };

    private static string Render(string template, IReadOnlyDictionary<string, string> data)
    {
        var text = template;
        foreach (var (k, v) in data)
        {
            var safe = new string(v.Where(ch => !char.IsControl(ch)).Take(120).ToArray());
            text = text.Replace("{" + k + "}", safe, StringComparison.Ordinal);
        }
        // Marcadores sem valor não vazam chaves internas.
        return System.Text.RegularExpressions.Regex.Replace(text, @"\{[a-zA-Z]+\}", "—");
    }
}
