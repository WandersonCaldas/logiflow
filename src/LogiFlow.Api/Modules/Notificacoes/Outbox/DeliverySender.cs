using LogiFlow.Api.Infrastructure;
using LogiFlow.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace LogiFlow.Api.Modules.Notificacoes.Outbox;

public sealed record EmailMessage(string To, string Subject, string Body);

public enum EmailOutcome
{
    Sent,
    /// <summary>Falha antes da aceitação pelo servidor: pode ser repetida.</summary>
    Transient,
    /// <summary>Rejeição definitiva (destinatário inválido etc.).</summary>
    Permanent,
    /// <summary>Confirmação ambígua (ex.: conexão caiu após DATA): não reenviar automaticamente.</summary>
    Ambiguous,
}

/// <summary>Canal SMTP opcional (D05: desativado por padrão).</summary>
public interface IEmailSender
{
    bool Available { get; }
    Task<EmailOutcome> SendAsync(EmailMessage message, CancellationToken ct);
}

/// <summary>
/// Ponto de extensão para mensagens externas transacionais de outros módulos (ex.: M02 `acesso.convite.entrega-smtp` e
/// `acesso.senha.entrega-smtp`). Fluxo: o módulo dono registra um <see cref="IEventConsumer"/> que, ao consumir o
/// evento, grava <see cref="ExternalDelivery.Smtp"/> (chave de destinatário opaca, sem segredo); o
/// <see cref="DeliverySender"/> faz lease/retentativas e, fora de rede, chama o compositor registrado para o tipo de
/// evento, que pode decifrar o segredo (ex.: Data Protection) e montar a mensagem. O conteúdo nunca é persistido nem
/// registrado em log; null marca a entrega como falha (ex.: desafio consumido/revogado).
/// </summary>
public interface IExternalMessageComposer
{
    bool Handles(string eventType);
    /// <summary>Chamado em transação com escopo de sistema do tenant do evento; sem chamadas de rede.</summary>
    Task<EmailMessage?> ComposeAsync(AppDbContext db, OutboxMessage evt, NotificationDelivery delivery, CancellationToken ct);
}

public static class ExternalDelivery
{
    /// <summary>Registro de entrega SMTP pendente (UQ tenant/evento/canal/destinatário) para um compositor.</summary>
    public static NotificationDelivery Smtp(OutboxMessage evt, string recipientKey, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(), TenantId = evt.TenantId, BranchId = evt.BranchId, ClientId = evt.ClientId, EventId = evt.Id,
        RecipientKey = recipientKey, Channel = "smtp", State = "pending", CreatedAt = now, UpdatedAt = now,
    };
}

/// <summary>Padrão provisório D05: sem SMTP; nenhum registro externo é criado.</summary>
public sealed class DisabledEmailSender : IEmailSender
{
    public bool Available => false;
    public Task<EmailOutcome> SendAsync(EmailMessage message, CancellationToken ct) => Task.FromResult(EmailOutcome.Permanent);
}

/// <summary>
/// Entregas externas (RN-23-02): lease, retentativas 1/5/15/60/180 min, revisão ao esgotar e entrega indeterminada
/// sem reenvio automático quando a confirmação é ambígua (inclusive lease 'sending' recuperada).
/// Mensagem usa link autenticado e título, sem dados pessoais de terceiros.
/// </summary>
public sealed class DeliverySender(
    NpgsqlDataSource ds, IServiceScopeFactory scopes, IEmailSender email, TimeProvider clock,
    IOptions<LogiFlowOptions> options, IEnumerable<IExternalMessageComposer> composers, ILogger<DeliverySender> log)
{
    public const int LeaseSeconds = 300;

    public async Task<int> RunOnceAsync(int limit = 50, CancellationToken ct = default)
    {
        var leased = await Leasing.LeaseAsync(ds, "sys.fn_lease_deliveries", limit, LeaseSeconds, clock.GetUtcNow(), ct);
        foreach (var d in leased) await ProcessAsync(d, ct);
        return leased.Count;
    }

    private async Task ProcessAsync(Leasing.Leased leased, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var system = ScopeValues.System(leased.TenantId);

        // 1) Preparar fora de chamadas de rede.
        var prepared = await db.InScopeAsync(system, async () =>
        {
            var d = await db.NotificationDeliveries.SingleOrDefaultAsync(x => x.Id == leased.Id && x.TenantId == leased.TenantId, ct);
            if (d is null || d.State != "sending") return null;
            if (leased.Recovered || d.Channel != "smtp" || !email.Available)
            {
                d.State = leased.Recovered ? "indeterminate" : "failed";
                d.RetryAt = null;
                d.UpdatedAt = clock.GetUtcNow();
                await db.SaveChangesAsync(ct);
                return null;
            }
            var member = NotificationFanout.MemberOf(d.RecipientKey);
            if (member is null)
            {
                // Mensagem transacional de outro módulo (ex.: convite/redefinição do M02): composta pelo dono do evento.
                var evt = await db.Outbox.AsNoTracking().SingleOrDefaultAsync(o => o.Id == d.EventId && o.TenantId == leased.TenantId, ct);
                var composer = evt is null ? null : composers.FirstOrDefault(c => c.Handles(evt.EventType));
                var composed = composer is null ? null : await composer.ComposeAsync(db, evt!, d, ct);
                if (composed is null)
                {
                    d.State = "failed";
                    d.RetryAt = null;
                    d.UpdatedAt = clock.GetUtcNow();
                }
                await db.SaveChangesAsync(ct);
                return composed;
            }
            var grant = member is null ? null : (await Members.ActiveAsync(db, leased.TenantId, member, ct)).SingleOrDefault();
            var n = member is null ? null : await db.Notifications.AsNoTracking()
                .SingleOrDefaultAsync(x => x.TenantId == leased.TenantId && x.MemberId == member && x.EventId == d.EventId, ct);
            var stillOpted = grant is not null && n is not null && await db.NotificationPreferences.AsNoTracking()
                .AnyAsync(p => p.TenantId == leased.TenantId && p.MemberId == grant.MembershipId && p.EmailEvents.Contains(n.Category), ct);
            var to = grant is null ? null : await db.Accounts.AsNoTracking()
                .Where(a => a.Id == grant.AccountId).Select(a => a.EmailNorm).SingleOrDefaultAsync(ct);
            // M24 · cliente restrito depois do fan-out: nenhum e-mail ao portal do cliente.
            var restricted = grant is { Portal: "client" } &&
                             await NotificationFanout.ContactRestrictedAsync(db, leased.TenantId, grant.ClientId, ct);
            if (!stillOpted || to is null || restricted)
            {
                d.State = "failed";
                d.RetryAt = null;
                d.UpdatedAt = clock.GetUtcNow();
                await db.SaveChangesAsync(ct);
                return null;
            }
            var portalPath = grant!.Portal == "client" ? "cliente" : "admin";
            var origin = options.Value.PublicOrigin.Split(',')[0].Trim().TrimEnd('/');
            return new EmailMessage(to, n!.Title,
                $"Você tem uma nova notificação no LogiFlow: {n.Title}.\nAcesse com sua conta: {origin}/{portalPath}/notificacoes");
        }, ct);
        if (prepared is null) return;

        // 2) Envio fora de transação.
        EmailOutcome outcome;
        try
        {
            outcome = await email.SendAsync(prepared, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning("Falha de envio SMTP: {Error}", ex.GetType().Name);
            outcome = EmailOutcome.Ambiguous;
        }

        // 3) Registrar resultado.
        await db.InScopeAsync(system, async () =>
        {
            var d = await db.NotificationDeliveries.SingleAsync(x => x.Id == leased.Id && x.TenantId == leased.TenantId, ct);
            var now = clock.GetUtcNow();
            d.AttemptCount++;
            d.UpdatedAt = now;
            d.RetryAt = null;
            switch (outcome)
            {
                case EmailOutcome.Sent: d.State = "sent"; break;
                case EmailOutcome.Ambiguous: d.State = "indeterminate"; break;
                case EmailOutcome.Permanent: d.State = "failed"; break;
                default:
                    var delay = Backoff.After(d.AttemptCount);
                    if (delay is { } wait) { d.State = "retry"; d.RetryAt = now + wait; }
                    else d.State = "review";
                    break;
            }
            await db.SaveChangesAsync(ct);
        }, ct);
    }
}
