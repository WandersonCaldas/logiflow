using System.ComponentModel.DataAnnotations;
using LogiFlow.Api.Infrastructure.Audit;

namespace LogiFlow.Api.Modules.Auditoria;

/// <summary>AuditView: I + entry{actorId,serviceActor,resourceType,resourceId,action,outcome,occurredAt,correlationId,requestId} + changes + reason (mascarados).</summary>
public sealed record AuditView(Guid Id, Guid? ActorId, string? ServiceActor, string ResourceType, Guid? ResourceId, string Action,
    string Outcome, DateTimeOffset OccurredAt, string? CorrelationId, string? RequestId, IReadOnlyList<FieldChange> Changes,
    string? Reason);

/// <summary>AuditFilter (EP-24-03): from/to obrigatórios (timestamp), demais opcionais.</summary>
public sealed record AuditFilter(
    [Required] DateTimeOffset? From,
    [Required] DateTimeOffset? To,
    Guid? BranchId,
    Guid? ActorId,
    [MaxLength(100)] string? Action,
    [MaxLength(60)] string? Entity,
    [MaxLength(100)] string? CorrelationId);

/// <summary>EP-24-03: corpo `filters:AuditFilter`.</summary>
public sealed record AuditExportRequest([Required] AuditFilter? Filters);

/// <summary>PrivacyView: V + privacy_case{clientId,caseType,receivedAt,dueDate,status,legalHold,reviewerId} + protocol.</summary>
public sealed record PrivacyView(Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid? ClientId,
    string CaseType, DateTimeOffset ReceivedAt, DateOnly DueDate, string Status, bool LegalHold, Guid? ReviewerId, string Protocol);

/// <summary>Evento da linha do tempo (sem referência bruta do titular nem evidência crua).</summary>
public sealed record PrivacyTimelineEntry(string Action, DateTimeOffset OccurredAt, string Reason, Guid ActorId);

/// <summary>
/// PrivacyDetail: PrivacyView + approverId + timeline. `subjectHint` é a referência do atendimento mascarada que a
/// interface exibe (projeções: "A interface exibe a referência do atendimento mascarada").
/// </summary>
public sealed record PrivacyDetail(Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid? ClientId,
    string CaseType, DateTimeOffset ReceivedAt, DateOnly DueDate, string Status, bool LegalHold, Guid? ReviewerId, string Protocol,
    Guid? ApproverId, IReadOnlyList<PrivacyTimelineEntry> Timeline, string SubjectHint);

/// <summary>EP-24-06.</summary>
public sealed record PrivacyCreateRequest(
    [Required, MaxLength(20)] string Type,
    Guid? ClientId,
    [Required, MinLength(3), MaxLength(200)] string SubjectRef,
    [Required, MinLength(2), MaxLength(60)] string Channel,
    [Required] DateOnly? DueDate,
    [Required, MinLength(1), MaxLength(1000)] string Reason);

/// <summary>EP-24-07.</summary>
public sealed record PrivacyActionRequest(
    [Required, MaxLength(20)] string Action,
    [Required, MinLength(1), MaxLength(1000)] string Reason,
    [MaxLength(200)] string? EvidenceRef,
    [MaxLength(1000)] string? Resolution);

/// <summary>Política de retenção registrada (observabilidade de RNF-16; somente leitura).</summary>
public sealed record RetentionPolicyView(string Category, string Label, string Module, int RetentionDays, string Effect,
    bool Active, DateTimeOffset? LastRunAt, int? LastPurged, int? LastHeld);

/// <summary>Fonte de dados pessoais registrada (inventário de tratamento; somente leitura).</summary>
public sealed record PersonalDataSourceView(string Category, string Label, string Module, IReadOnlyList<string> Supports);

/// <summary>Inventário de privacidade: fontes de dados pessoais, políticas de retenção e retenções legais ativas.</summary>
public sealed record PrivacyInventoryView(IReadOnlyList<PersonalDataSourceView> Sources, IReadOnlyList<RetentionPolicyView> Retention,
    int ActiveLegalHolds);

/// <summary>
/// Retenção legal (PK-12 · RN-24-03): escopo <c>company</c> (empresa toda), <c>client</c> ou <c>case</c> (originada em
/// solicitação de titular); categoria de retenção opcional (null = todas). Motivos mascarados.
/// </summary>
public sealed record LegalHoldView(Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string Scope, Guid? ClientId,
    Guid? CaseId, string? Category, string Reason, Guid PlacedBy, DateTimeOffset PlacedAt, bool Active, Guid? ReleasedBy,
    DateTimeOffset? ReleasedAt, string? ReleaseReason);

/// <summary>Aplicar retenção legal: sem cliente = empresa toda; sem categoria = todas as categorias de retenção.</summary>
public sealed record LegalHoldCreateRequest(
    Guid? ClientId,
    [MaxLength(80)] string? Category,
    [Required, MinLength(1), MaxLength(1000)] string Reason);

/// <summary>Liberar retenção legal (If-Match).</summary>
public sealed record LegalHoldReleaseRequest([Required, MinLength(1), MaxLength(1000)] string Reason);
