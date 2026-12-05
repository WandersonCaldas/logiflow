using System.Text.Json;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using Npgsql;

namespace LogiFlow.Api.Modules.Notificacoes.Outbox;

/// <summary>Evento de domínio publicado na outbox. Payload é snapshot mínimo, sem PII.</summary>
public sealed record DomainEvent(
    string EventType, string AggregateType, Guid AggregateId, Guid? BranchId, Guid? ClientId,
    IReadOnlyDictionary<string, string>? Data = null, Guid? RecipientMemberId = null);

/// <summary>Snapshot versionado gravado em sys.outbox.payload.</summary>
public sealed record EventPayload(int V, IReadOnlyDictionary<string, string> Data, Guid? RecipientMemberId);

/// <summary>
/// Publicação transacional (RN-23-02): adiciona a mensagem ao mesmo DbContext/transação do comando dono. O efeito
/// só existe se o comando for confirmado.
/// </summary>
public sealed class OutboxPublisher(AppDbContext db, RequestContext rc, TimeProvider clock)
{
    public OutboxMessage Publish(DomainEvent e, Guid? tenantId = null, string? correlationId = null)
    {
        var now = clock.GetUtcNow();
        var msg = new OutboxMessage
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId ?? rc.RequireTenant(),
            BranchId = e.BranchId,
            ClientId = e.ClientId,
            EventType = e.EventType,
            AggregateType = e.AggregateType,
            AggregateId = e.AggregateId,
            PayloadJson = JsonSerializer.Serialize(
                new EventPayload(1, e.Data ?? new Dictionary<string, string>(), e.RecipientMemberId), JsonDefaults.Web),
            OccurredAt = now,
            AvailableAt = now,
            State = "pending",
            CorrelationId = correlationId ?? rc.CorrelationId,
        };
        db.Outbox.Add(msg);
        return msg;
    }
}

/// <summary>Retentativas normativas (RN-23-02): 1, 5, 15, 60 e 180 min; depois, revisão/falha final.</summary>
public static class Backoff
{
    public static readonly TimeSpan[] Delays =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(60), TimeSpan.FromMinutes(180)];

    /// <summary>Atraso após a falha de número <paramref name="failures"/> (1-based) ou null quando esgotado.</summary>
    public static TimeSpan? After(int failures) => failures >= 1 && failures <= Delays.Length ? Delays[failures - 1] : null;
}

/// <summary>Chamadas às rotinas estreitas de leasing global (somente identificadores mínimos).</summary>
public static class Leasing
{
    public sealed record Leased(Guid Id, Guid TenantId, bool Recovered = false);

    public static async Task<List<Leased>> LeaseAsync(NpgsqlDataSource ds, string function, int limit, int leaseSeconds,
        DateTimeOffset now, CancellationToken ct)
    {
        var withRecovered = function == "sys.fn_lease_deliveries";
        var cols = withRecovered ? "id, tenant_id, recovered" : "id, tenant_id";
        // Nome da função vem de constante interna; parâmetros sempre vinculados.
        await using var cmd = ds.CreateCommand($"SELECT {cols} FROM {function}($1, $2, $3)");
        cmd.Parameters.AddWithValue(limit);
        cmd.Parameters.AddWithValue(leaseSeconds);
        cmd.Parameters.AddWithValue(now);
        var list = new List<Leased>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new Leased(r.GetGuid(0), r.GetGuid(1), withRecovered && r.GetBoolean(2)));
        return list;
    }

    public static async Task<List<Leased>> ExpiredJobsAsync(NpgsqlDataSource ds, int limit, DateTimeOffset now, CancellationToken ct)
    {
        await using var cmd = ds.CreateCommand("SELECT id, tenant_id FROM sys.fn_expire_jobs($1, $2)");
        cmd.Parameters.AddWithValue(limit);
        cmd.Parameters.AddWithValue(now);
        var list = new List<Leased>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(new Leased(r.GetGuid(0), r.GetGuid(1)));
        return list;
    }
}
