namespace LogiFlow.Api.Infrastructure.Data;

/// <summary>sys.idempotency — replay de comandos (TTL ≥ 72 h, sem payload secreto).</summary>
public sealed class IdempotencyRecord
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid? BranchId { get; set; }
    public Guid? ClientId { get; set; }
    public Guid ActorId { get; set; }
    public string Action { get; set; } = "";
    public Guid Key { get; set; }
    public string RequestHash { get; set; } = "";
    public string? ResultRef { get; set; }
    public int ResultCode { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}

/// <summary>sys.business_sequence — numeração por tenant, filial, tipo e ano local.</summary>
public sealed class BusinessSequence
{
    public Guid TenantId { get; set; }
    public Guid BranchId { get; set; }
    public string DocumentKind { get; set; } = "";
    public int Year { get; set; }
    public long LastValue { get; set; }
}

/// <summary>sys.security_event — eventos de segurança sem segredos; acesso restrito.</summary>
public sealed class SecurityEvent
{
    public Guid Id { get; set; }
    public string EventType { get; set; } = "";
    public string? AccountKey { get; set; }
    public string? CorrelationId { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public string Outcome { get; set; } = "";
}

/// <summary>sys.event_receipt — consumo único por consumidor e evento.</summary>
public sealed class EventReceipt
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid? BranchId { get; set; }
    public Guid? ClientId { get; set; }
    public string Consumer { get; set; } = "";
    public Guid EventId { get; set; }
    public DateTimeOffset ProcessedAt { get; set; }
}

/// <summary>sys.outbox — eventos transacionais com snapshot mínimo.</summary>
public sealed class OutboxMessage
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid? BranchId { get; set; }
    public Guid? ClientId { get; set; }
    public string EventType { get; set; } = "";
    public string AggregateType { get; set; } = "";
    public Guid AggregateId { get; set; }
    public string PayloadJson { get; set; } = "{}";
    public DateTimeOffset OccurredAt { get; set; }
    /// <summary>pending, processing, done, failed.</summary>
    public string State { get; set; } = "pending";
    public int Retries { get; set; }
    public DateTimeOffset AvailableAt { get; set; }
    public DateTimeOffset? LeaseUntil { get; set; }
    public string? CorrelationId { get; set; }
    public string? LastError { get; set; }
}

/// <summary>sys.job — processamento assíncrono com lease e progresso.</summary>
public sealed class Job : TenantEntity
{
    public Guid? BranchId { get; set; }
    public Guid? ClientId { get; set; }
    public Guid RequesterId { get; set; }
    public string Kind { get; set; } = "";
    public string ScopeSnapshotJson { get; set; } = "{}";
    public string PayloadJson { get; set; } = "{}";
    /// <summary>JobStatus: queued, running, completed, partial, failed, canceled, expired.</summary>
    public string Status { get; set; } = "queued";
    public int Progress { get; set; }
    public int Total { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? LeaseUntil { get; set; }
    public DateTimeOffset AvailableAt { get; set; }
    public Guid? ResultFileId { get; set; }
    public Guid? ResultResourceId { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public Guid? SourceId { get; set; }
    public string? FailureCode { get; set; }
    public string? CorrelationId { get; set; }
}

/// <summary>sys.job_item — resultado por item.</summary>
public sealed class JobItem
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid? BranchId { get; set; }
    public Guid? ClientId { get; set; }
    public Guid JobId { get; set; }
    public string ItemKey { get; set; } = "";
    public string State { get; set; } = "pending";
    public string? ResultJson { get; set; }
    public string? FailedCode { get; set; }
    public Guid? ResultResourceId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>sys.notification — aviso interno por membro e evento.</summary>
public sealed class Notification
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid? BranchId { get; set; }
    public Guid? ClientId { get; set; }
    public Guid MemberId { get; set; }
    public Guid EventId { get; set; }
    public string Category { get; set; } = "";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string? ResourceType { get; set; }
    public Guid? ResourceId { get; set; }
    public DateTimeOffset DeliveredAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
}

/// <summary>sys.notification_preference — canais opcionais por membro.</summary>
public sealed class NotificationPreference : TenantEntity
{
    public Guid? ClientId { get; set; }
    public Guid MemberId { get; set; }
    public List<string> EmailEvents { get; set; } = [];
}

/// <summary>sys.notification_delivery — registro único por evento, canal e destinatário.</summary>
public sealed class NotificationDelivery
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid? BranchId { get; set; }
    public Guid? ClientId { get; set; }
    public Guid EventId { get; set; }
    public string RecipientKey { get; set; } = "";
    /// <summary>internal ou smtp.</summary>
    public string Channel { get; set; } = "internal";
    /// <summary>pending, sent, indeterminate, failed, review.</summary>
    public string State { get; set; } = "pending";
    public int AttemptCount { get; set; }
    public DateTimeOffset? RetryAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>io.file_asset — binário em MinIO com quarentena.</summary>
public sealed class FileAsset : TenantEntity
{
    public Guid? BranchId { get; set; }
    public Guid? ClientId { get; set; }
    public Guid UploaderId { get; set; }
    public string Purpose { get; set; } = "";
    public string? OwnerType { get; set; }
    public Guid? OwnerId { get; set; }
    public string ObjectKey { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long SizeBytes { get; set; }
    public string Mime { get; set; } = "";
    public string SafeName { get; set; } = "";
    /// <summary>FileStatus: quarantined, clean, rejected, expired, removed.</summary>
    public string State { get; set; } = "quarantined";
    public string? RejectReason { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    /// <summary>Correlação do comando de upload (RNF-23), propagada ao evento de varredura.</summary>
    public string? CorrelationId { get; set; }
    /// <summary>Tentativas de varredura sem resposta do scanner (backoff).</summary>
    public int ScanAttempts { get; set; }
    /// <summary>Lease/espera da próxima varredura (io.fn_lease_scans).</summary>
    public DateTimeOffset? ScanAfter { get; set; }
}

/// <summary>audit.entry — trilha append-only (runtime só INSERT/SELECT).</summary>
public sealed class AuditEntry
{
    public Guid Id { get; set; }
    public Guid? TenantId { get; set; }
    public Guid? BranchId { get; set; }
    public Guid? ClientId { get; set; }
    public Guid? ActorId { get; set; }
    public Guid? ActorAccountId { get; set; }
    public string? ServiceActor { get; set; }
    public string ResourceType { get; set; } = "";
    public Guid? ResourceId { get; set; }
    public string Action { get; set; } = "";
    /// <summary>success, denied, failed.</summary>
    public string Outcome { get; set; } = "success";
    public DateTimeOffset OccurredAt { get; set; }
    public string? CorrelationId { get; set; }
    public string? RequestId { get; set; }
    public string ChangesJson { get; set; } = "[]";
    public string? Reason { get; set; }
}
