using System.Text.Json;
using LogiFlow.Api.Infrastructure;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Notificacoes.Outbox;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LogiFlow.Api.Modules.Acesso;

/// <summary>
/// Entrega SMTP de convites e redefinições (integração M02 → M23). A outbox carrega só a referência do desafio;
/// o código é decifrado no momento do envio e nunca é gravado em log, payload ou entrega.
/// </summary>
public sealed class AcessoEmailDelivery(IDataProtectionProvider dataProtection, IOptions<LogiFlowOptions> options, TimeProvider clock)
    : IEventConsumer, IExternalMessageComposer
{
    private readonly IDataProtector _protector = dataProtection.CreateProtector(ChallengeProtection.Purpose);

    public string Name => "acesso.entrega-smtp";

    public bool Handles(string eventType) =>
        eventType is InvitationService.OutboxEvent or CredentialService.ResetOutboxEvent;

    /// <summary>Payload no formato do despacho M23: só identificadores, sem segredo.</summary>
    public static string Payload(Guid challengeId, string template, Guid? accountId)
    {
        var data = new Dictionary<string, string> { ["challengeId"] = challengeId.ToString(), ["template"] = template };
        if (accountId is { } a) data["accountId"] = a.ToString();
        return JsonSerializer.Serialize(new EventPayload(1, data, null), JsonDefaults.Web);
    }

    public Task ConsumeAsync(AppDbContext db, OutboxMessage message, EventPayload payload, CancellationToken ct)
    {
        var challengeId = payload.Data.TryGetValue("challengeId", out var c) ? c : message.AggregateId.ToString();
        var key = payload.Data.TryGetValue("accountId", out var a) ? $"c:{challengeId}:a:{a}" : $"c:{challengeId}";
        db.NotificationDeliveries.Add(ExternalDelivery.Smtp(message, key, clock.GetUtcNow()));
        return Task.CompletedTask;
    }

    public async Task<EmailMessage?> ComposeAsync(AppDbContext db, OutboxMessage evt, NotificationDelivery delivery, CancellationToken ct)
    {
        var parts = delivery.RecipientKey.Split(':');
        if (parts.Length < 2 || parts[0] != "c" || !Guid.TryParse(parts[1], out var challengeId)) return null;
        if (parts.Length == 4 && parts[2] == "a" && Guid.TryParse(parts[3], out var accountId))
            // Redefinição por e-mail não tem tenant: o desafio só é visível no escopo da própria conta.
            await db.ApplyAsync(ScopeValues.System(evt.TenantId) with { AccountId = accountId }, ct);

        var ch = await db.Challenges.SingleOrDefaultAsync(x => x.Id == challengeId, ct);
        var now = clock.GetUtcNow();
        if (ch is null || ch.ProtectedPayload is null || ch.ConsumedAt is not null || ch.RevokedAt is not null
            || ch.ExpiresAt <= now || string.IsNullOrEmpty(ch.EmailNorm))
            return null;

        var code = _protector.Unprotect(ch.ProtectedPayload);
        var origin = options.Value.PublicOrigin.Split(',', StringSplitOptions.TrimEntries)[0].TrimEnd('/');
        var validade = ch.ExpiresAt.ToOffset(TimeSpan.FromHours(-3)).ToString("dd/MM/yyyy HH:mm");
        return ch.Kind == "invite"
            ? new EmailMessage(ch.EmailNorm, "Convite para o LogiFlow",
                $"Você recebeu um convite para acessar o LogiFlow.\n\nAcesse {origin}/convite e informe o código:\n\n{code}\n\n" +
                $"O código é de uso único e vale até {validade} (horário de Brasília). Se você não esperava este convite, ignore esta mensagem.")
            : new EmailMessage(ch.EmailNorm, "Redefinição de senha do LogiFlow",
                $"Recebemos um pedido de redefinição de senha.\n\nAcesse {origin}/recuperar-acesso e informe o código:\n\n{code}\n\n" +
                $"O código é de uso único e vale até {validade} (horário de Brasília). Se você não fez o pedido, ignore esta mensagem.");
    }
}
