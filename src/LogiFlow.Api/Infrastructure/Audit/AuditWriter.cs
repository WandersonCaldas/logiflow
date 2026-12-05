using System.Text.Json;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Infrastructure.Audit;

/// <summary>Mudança de campo para trilha; valores sensíveis devem chegar já mascarados.</summary>
public sealed record FieldChange(string Field, string? Before, string? After);

/// <summary>
/// Grava a trilha na MESMA transação do comando (RNF-07). Nunca registra senha, token, código ou segredo.
/// </summary>
public sealed class AuditWriter(AppDbContext db, RequestContext rc, TimeProvider clock)
{
    public void Record(string action, string resourceType, Guid? resourceId, IEnumerable<FieldChange>? changes = null,
        string? reason = null, string outcome = "success", Guid? branchId = null, Guid? clientId = null,
        Guid? tenantId = null, string? serviceActor = null)
    {
        db.Audit.Add(new AuditEntry
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId ?? rc.TenantId,
            BranchId = branchId,
            ClientId = clientId ?? rc.ClientId,
            ActorId = rc.MembershipId,
            ActorAccountId = rc.AccountId,
            ServiceActor = serviceActor,
            ResourceType = resourceType,
            ResourceId = resourceId,
            Action = action,
            Outcome = outcome,
            OccurredAt = clock.GetUtcNow(),
            CorrelationId = rc.CorrelationId,
            RequestId = rc.RequestId,
            ChangesJson = JsonSerializer.Serialize(changes ?? [], JsonDefaults.Web),
            Reason = reason,
        });
    }

    /// <summary>Diff simples entre dois snapshots planos (somente campos informados).</summary>
    public static IEnumerable<FieldChange> Diff(IReadOnlyDictionary<string, string?> before, IReadOnlyDictionary<string, string?> after)
    {
        foreach (var k in before.Keys.Union(after.Keys))
        {
            before.TryGetValue(k, out var b);
            after.TryGetValue(k, out var a);
            if (!string.Equals(a, b, StringComparison.Ordinal)) yield return new FieldChange(k, b, a);
        }
    }
}

/// <summary>Eventos de segurança em conexão/transação própria (persistem mesmo se o comando falhar).</summary>
public sealed class SecurityEventWriter(IDbContextFactory<AppDbContext> factory, TimeProvider clock, ILogger<SecurityEventWriter> log)
{
    public async Task WriteAsync(string eventType, string outcome, string? accountKey, string? correlationId)
    {
        try
        {
            await using var db = await factory.CreateDbContextAsync();
            db.SecurityEvents.Add(new SecurityEvent
            {
                Id = Guid.CreateVersion7(), EventType = eventType, Outcome = outcome, AccountKey = accountKey,
                CorrelationId = correlationId, OccurredAt = clock.GetUtcNow(),
            });
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Falha ao registrar evento de segurança {EventType}", eventType);
        }
    }
}
