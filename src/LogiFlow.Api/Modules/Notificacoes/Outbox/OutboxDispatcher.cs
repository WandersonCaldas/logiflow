using System.Text.Json;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LogiFlow.Api.Modules.Notificacoes.Outbox;

/// <summary>Consumidor de eventos da outbox. O efeito é gravado junto do recibo (sys.event_receipt).</summary>
public interface IEventConsumer
{
    /// <summary>Nome estável do consumidor (chave do recibo).</summary>
    string Name { get; }
    bool Handles(string eventType);
    /// <summary>Aplica o efeito no DbContext informado (transação e escopo de sistema já abertos).</summary>
    Task ConsumeAsync(AppDbContext db, OutboxMessage message, EventPayload payload, CancellationToken ct);
}

/// <summary>
/// Despacho da outbox (RN-23-02): lease global com SKIP LOCKED, processamento no escopo do tenant, recibo único por
/// consumidor e evento no mesmo commit do efeito (exatamente um efeito, NT-06). Falhas seguem 1/5/15/60/180 min e
/// terminam em revisão.
/// </summary>
public sealed class OutboxDispatcher(
    NpgsqlDataSource ds, IServiceScopeFactory scopes, IEnumerable<IEventConsumer> consumers, TimeProvider clock,
    ILogger<OutboxDispatcher> log)
{
    public const int LeaseSeconds = 120;

    public async Task<int> RunOnceAsync(int limit = 50, CancellationToken ct = default)
    {
        var leased = await Leasing.LeaseAsync(ds, "sys.fn_lease_outbox", limit, LeaseSeconds, clock.GetUtcNow(), ct);
        foreach (var item in leased) await ProcessAsync(item.Id, item.TenantId, ct);
        return leased.Count;
    }

    private async Task ProcessAsync(Guid id, Guid tenantId, CancellationToken ct)
    {
        string? correlation = null;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.InScopeAsync(ScopeValues.System(tenantId), async () =>
            {
                var msg = await db.Outbox.SingleOrDefaultAsync(o => o.Id == id && o.TenantId == tenantId, ct);
                if (msg is null || msg.State != "processing") return;
                correlation = msg.CorrelationId;
                using var _ = log.BeginScope(new Dictionary<string, object?> { ["correlationId"] = msg.CorrelationId, ["eventId"] = msg.Id });
                var payload = JsonSerializer.Deserialize<EventPayload>(msg.PayloadJson, JsonDefaults.Web)
                              ?? new EventPayload(1, new Dictionary<string, string>(), null);
                var now = clock.GetUtcNow();
                foreach (var c in consumers.Where(c => c.Handles(msg.EventType)))
                {
                    var done = await db.EventReceipts.AnyAsync(r => r.TenantId == tenantId && r.Consumer == c.Name && r.EventId == msg.Id, ct);
                    if (done) continue;
                    db.EventReceipts.Add(new EventReceipt
                    {
                        Id = Guid.CreateVersion7(), TenantId = tenantId, BranchId = msg.BranchId, ClientId = msg.ClientId,
                        Consumer = c.Name, EventId = msg.Id, ProcessedAt = now,
                    });
                    // Recibo primeiro: concorrente com o mesmo evento bloqueia na UQ e aborta sem efeito.
                    await db.SaveChangesAsync(ct);
                    await c.ConsumeAsync(db, msg, payload, ct);
                    await db.SaveChangesAsync(ct);
                }
                msg.State = "done";
                msg.LeaseUntil = null;
                msg.LastError = null;
                await db.SaveChangesAsync(ct);
                log.LogInformation("Evento {EventType} despachado", msg.EventType);
            }, ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Outro worker já confirmou o efeito deste evento (lease recuperada/concorrência): nada a repetir.
            log.LogInformation("Evento {EventId} já consumido por outro worker", id);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            using var _ = log.BeginScope(new Dictionary<string, object?> { ["correlationId"] = correlation, ["eventId"] = id });
            log.LogWarning("Falha ao despachar evento {EventId}: {Error}", id, ex.GetType().Name);
            await FailAsync(id, tenantId, ex, ct);
        }
    }

    private async Task FailAsync(Guid id, Guid tenantId, Exception ex, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.InScopeAsync(ScopeValues.System(tenantId), async () =>
        {
            var msg = await db.Outbox.SingleOrDefaultAsync(o => o.Id == id && o.TenantId == tenantId, ct);
            if (msg is null || msg.State != "processing") return;
            msg.Retries++;
            msg.LeaseUntil = null;
            msg.LastError = ex.GetType().Name;
            var delay = Backoff.After(msg.Retries);
            if (delay is { } d)
            {
                msg.State = "pending";
                msg.AvailableAt = clock.GetUtcNow() + d;
            }
            else
            {
                msg.State = "review";
            }
            await db.SaveChangesAsync(ct);
        }, ct);
    }
}
