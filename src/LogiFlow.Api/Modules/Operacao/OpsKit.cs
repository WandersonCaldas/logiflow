using System.Globalization;
using System.Text.Json;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Organizacao;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LogiFlow.Api.Modules.Operacao;

/// <summary>
/// Apoio comum dos serviços do PK-04, sem dependência de HttpContext (os mesmos comandos rodam em itens de job do M23).
/// </summary>
public sealed class OpsKit(AppDbContext db, RequestContext rc, TimeProvider clock, AuditWriter audit)
{
    public AppDbContext Db => db;
    public RequestContext Rc => rc;
    public AuditWriter Audit => audit;
    public DateTimeOffset Now => clock.GetUtcNow();
    public Guid Tenant => rc.RequireTenant();
    public bool ClientPortal => rc.Portal == "client";

    /// <summary>Ator administrativo com alcance global efetivo ou rotina de sistema.</summary>
    public bool Global => (rc.Portal == "admin" && rc.AllBranches && rc.SelectedBranchId is null) || rc.Portal == "system";

    public bool InScope(Guid branchId) => Global || rc.BranchIds.Contains(branchId);

    public IReadOnlyList<Guid> Branches => rc.BranchIds;

    /// <summary>Supervisor (D07/D15): aceite + ajuste de preço (TA/OS). Exigido para exceção de cobertura e preço explícito.</summary>
    public bool Supervisor(string acceptCapability) => rc.Has(acceptCapability) && rc.Has("tarifas.adjust");

    /// <summary>Serializa comandos concorrentes do mesmo agregado (lock transacional por chave estável).</summary>
    public Task LockAsync(string key, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({Tenant + ":" + key}, 0))", ct);

    /// <summary>Precondição de versão (If-Match já lido pelo controller ou item de lote).</summary>
    public static void RequireVersion(long current, long expected)
    {
        if (current != expected) throw Errors.StaleVersion(current);
    }

    /// <summary>Salva traduzindo restrições em erros normativos sem revelar registros de outro escopo.</summary>
    public async Task SaveAsync(CancellationToken ct, string? duplicate = null)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg)
        {
            throw Translate(pg, duplicate) ?? (Exception)ex;
        }
    }

    public static ProblemException? Translate(PostgresException pg, string? duplicate) => pg.SqlState switch
    {
        PostgresErrorCodes.ExclusionViolation => new ProblemException(409, "RECURSO_RESERVADO",
            "O entregador ou o veículo já está reservado em intervalo sobreposto."),
        PostgresErrorCodes.UniqueViolation when pg.ConstraintName == "ux_route_reservation_item_active" =>
            new ProblemException(409, "RECURSO_RESERVADO", "O item já está reservado em outro planejamento ativo."),
        PostgresErrorCodes.UniqueViolation when pg.ConstraintName == "ux_movement_source" =>
            Errors.State("Este volume já foi movimentado por esta operação."),
        PostgresErrorCodes.UniqueViolation when pg.ConstraintName == "ux_pickup_shipment_active" =>
            Errors.State("A encomenda já está vinculada a outra coleta ativa."),
        PostgresErrorCodes.UniqueViolation when pg.ConstraintName?.StartsWith("pk_", StringComparison.Ordinal) == true => Errors.NotFound(),
        PostgresErrorCodes.UniqueViolation => Errors.Duplicate(duplicate ?? "Registro duplicado."),
        PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected =>
            Errors.State("Operação concorrente sobre o mesmo registro. Recarregue e tente novamente."),
        _ => null,
    };

    // ---------------------------------------------------------------- validação de entradas compartilhadas

    public static (string Name, string? Phone, string? Email, Address Address) Contact(string field, ContactAddressInput? c)
    {
        if (c is null) throw Errors.Field(field, "obrigatorio", "Campo obrigatório.");
        return (OrgValidation.Text(field + "/name", c.Name), CadastroValidation.OptionalPhone(field + "/phone", c.Phone),
            CadastroValidation.OptionalEmail(field + "/email", c.Email), CadastroValidation.Address(field + "/address", c.Address));
    }

    public static ContactAddressView ContactView(string name, string? phone, string? email, Address a) =>
        new(name, phone, email, OrgValidation.ToView(a));

    public static WindowView? Window(DateTimeOffset? start, DateTimeOffset? end) =>
        start is { } s && end is { } e ? new WindowView(s, e) : null;

    public static string Dec(decimal v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    // ---------------------------------------------------------------- livro de eventos

    private static readonly JsonSerializerOptions Store = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public sealed record StoredPayload(string Summary, IReadOnlyList<FieldChangeView>? Changes);

    public sealed record PublicData(string Label, string? Detail = null, string? Municipality = null, string? Action = null);

    /// <summary>Acrescenta evento ao livro da encomenda (sequência monotônica do pedido). A encomenda deve estar rastreada.</summary>
    public ShipmentEvent AppendShipmentEvent(Shipment s, string type, DateTimeOffset occurredAt, string summary,
        IReadOnlyList<FieldChangeView>? changes = null, PublicData? published = null, Guid? sourceId = null)
    {
        s.EventSequence++;
        var e = new ShipmentEvent
        {
            Id = Guid.CreateVersion7(), TenantId = s.TenantId, BranchId = s.BranchId, ClientId = s.ClientId, ShipmentId = s.Id,
            Sequence = s.EventSequence, EventType = type, OccurredAt = occurredAt, RecordedAt = Now, ActorId = rc.MembershipId,
            PayloadJson = JsonSerializer.Serialize(new StoredPayload(summary, changes), Store),
            PublicJson = published is null ? null : JsonSerializer.Serialize(published, Store), SourceId = sourceId,
        };
        db.Add(e);
        return e;
    }

    public PickupEvent AppendPickupEvent(Pickup p, string type, DateTimeOffset occurredAt, string summary,
        IReadOnlyList<FieldChangeView>? changes = null, PublicData? published = null, Guid? sourceId = null)
    {
        p.EventSequence++;
        var e = new PickupEvent
        {
            Id = Guid.CreateVersion7(), TenantId = p.TenantId, BranchId = p.BranchId, ClientId = p.ClientId, PickupId = p.Id,
            Sequence = p.EventSequence, EventType = type, OccurredAt = occurredAt, RecordedAt = Now, ActorId = rc.MembershipId,
            PayloadJson = JsonSerializer.Serialize(new StoredPayload(summary, changes), Store),
            PublicJson = published is null ? null : JsonSerializer.Serialize(published, Store), SourceId = sourceId,
        };
        db.Add(e);
        return e;
    }

    public static EventView ToEventView(Guid id, long sequence, string type, DateTimeOffset occurredAt, DateTimeOffset recordedAt,
        Guid? actorId, Guid? sourceId, string payloadJson)
    {
        var p = JsonSerializer.Deserialize<StoredPayload>(payloadJson, Store) ?? new StoredPayload(type, null);
        return new EventView(id, sequence, type, occurredAt, recordedAt, actorId, sourceId, p.Summary, p.Changes is { Count: > 0 } ? p.Changes : null);
    }

    public static ClientEventView ToClientEventView(string type, DateTimeOffset occurredAt, string publicJson)
    {
        var p = JsonSerializer.Deserialize<PublicData>(publicJson, Store) ?? new PublicData(type);
        return new ClientEventView(type, occurredAt, p.Municipality, p.Label, p.Detail, p.Action);
    }

    /// <summary>Data/hora local da operação para textos de evento.</summary>
    public static string Local(DateTimeOffset at, string timezone = "America/Sao_Paulo")
    {
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(timezone, out var z) ? z : TimeZoneInfo.Utc;
        return TimeZoneInfo.ConvertTime(at, zone).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
    }
}

/// <summary>Leitura de If-Match no controller: 428 se ausente; formato inválido vira versão impossível (→ 412 no serviço).</summary>
public static class IfMatch
{
    public static long Read(HttpRequest req)
    {
        var h = req.Headers.IfMatch.ToString().Trim();
        if (string.IsNullOrEmpty(h)) throw Errors.PreconditionRequired();
        if (h.Length >= 4 && h.StartsWith("\"v", StringComparison.Ordinal) && h.EndsWith('"') &&
            long.TryParse(h[2..^1], NumberStyles.None, CultureInfo.InvariantCulture, out var v)) return v;
        return -1;
    }
}
