using System.ComponentModel.DataAnnotations;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Notificacoes;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Api.Modules.Organizacao;

namespace LogiFlow.Api.Modules.Entregas;

// Contratos HTTP do PK-09 (docs/modulos/16..19; tipos em tipos.md; projeções em projecoes.md). Acréscimos às projeções
// normativas (somente acréscimos): `attemptLimit`, `activeStop` e `openIncidents` em DeliveryDetail (painel de posse);
// `direct`, `evidenceIds`, `compensated` em AttemptView; `reasonLabel`, `publishedAt`, `volumeIds` em IncidentView;
// `trackingCode` em ProofView/ClientProofView/ReverseView; `attemptId`/`caseId` em ProofView; `extraCharge`,
// `channel`, `sourceAttemptId`, `lossVolumeIds` em ReverseDetail.

// ---------------------------------------------------------------------------------------------- entradas

/// <summary>EP-16-03 · resultado de sucesso (entrega total ou parcial).</summary>
public sealed record DeliveryFinishInput(
    [Required] List<Guid>? VolumeIds,
    [Required] Guid? CourierId,
    Guid? StopId,
    [Required] DateTimeOffset? OccurredAt,
    Guid? ProofId,
    [MaxLength(1000)] string? DirectReason,
    Guid? DirectDepotId);

/// <summary>EP-16-05 · tentativa sem sucesso.</summary>
public sealed record DeliveryFailInput(
    [Required] List<Guid>? VolumeIds,
    [Required] Guid? CourierId,
    Guid? StopId,
    [Required] DateTimeOffset? OccurredAt,
    [Required, MaxLength(40)] string ReasonCode,
    List<Guid>? EvidenceIds,
    [MaxLength(1000)] string? Notes);

/// <summary>EP-16-07 e EP-19-14 · compensação com evidência e motivo.</summary>
public sealed record CompensateInput(
    [Required] List<Guid>? VolumeIds,
    [Required] DateTimeOffset? OccurredAt,
    [Required] Guid? EvidenceId,
    [Required, MaxLength(1000)] string Reason);

/// <summary>EP-17-03.</summary>
public sealed record IncidentOpenInput(
    [Required] Guid? ShipmentId,
    [Required] List<Guid>? VolumeIds,
    [Required, MaxLength(40)] string ReasonCode,
    [Required] DateTimeOffset? OccurredAt,
    [MaxLength(1000)] string? Notes,
    List<Guid>? EvidenceIds);

/// <summary>EP-17-04 · action assign/publish/resolve/reopen/await-client.</summary>
public sealed record IncidentActionInput(
    [Required, MaxLength(20)] string Action,
    Guid? AssigneeId,
    [MaxLength(1000)] string? PublicMessage,
    [MaxLength(1000)] string? Note,
    [MaxLength(1000)] string? Resolution,
    [MaxLength(1000)] string? Reason);

/// <summary>EP-17-07 e EP-17-08.</summary>
public sealed record CorrectionInput([Required] AddressInput Address, [Required, MaxLength(1000)] string Reason);

/// <summary>EP-17-09.</summary>
public sealed record CorrectionDecisionInput(
    [Required, MaxLength(20)] string Decision,
    [Required, MaxLength(1000)] string Reason,
    bool? RepriceAcknowledged,
    CoverageExceptionInput? Exception);

/// <summary>EP-18-03.</summary>
public sealed record ProofCreateInput(
    [Required] Guid? ShipmentId,
    [Required, MaxLength(20)] string Kind,
    [Required, MaxLength(200)] string ReceiverName,
    [Required, MaxLength(200)] string Relation,
    [Required, MaxLength(20)] string Method,
    [Required] List<Guid>? FileIds,
    [Required] DateTimeOffset? OccurredAt,
    [MaxLength(1000)] string? InternalNotes);

/// <summary>EP-18-05 e EP-19-12.</summary>
public sealed record ExecutionReasonInput([Required, MaxLength(1000)] string Reason);

/// <summary>EP-18-10.</summary>
public sealed record ProofReplaceInput([Required] Guid? NewProofId, [Required, MaxLength(1000)] string Reason);

/// <summary>EP-19-03 e EP-19-08.</summary>
public sealed record RedeliveryInput(
    [Required] Guid? ShipmentId,
    [Required] List<Guid>? VolumeIds,
    [Required, MaxLength(1000)] string Reason,
    WindowInput? Window);

/// <summary>EP-19-04.</summary>
public sealed record ReverseDecisionInput(
    [Required, MaxLength(20)] string Decision,
    [Required, MaxLength(1000)] string Reason,
    WindowInput? Window,
    [MaxLength(20)] string? ExtraCharge,
    int? AttemptsGranted);

/// <summary>EP-19-05.</summary>
public sealed record ScheduleInput([Required] WindowInput Window);

/// <summary>EP-19-09.</summary>
public sealed record ReturnRequestInput(
    [Required] Guid? ShipmentId,
    [Required] List<Guid>? VolumeIds,
    [Required] ContactAddressInput Destination,
    [Required, MaxLength(1000)] string Reason);

/// <summary>EP-19-10.</summary>
public sealed record ReturnConfirmInput([Required] List<Guid>? VolumeIds, [Required] Guid? ProofId, [Required] DateTimeOffset? OccurredAt);

/// <summary>EP-19-11 · stage propose/approve.</summary>
public sealed record LossInput(
    [Required] List<Guid>? VolumeIds,
    [Required] Guid? EvidenceId,
    [Required, MaxLength(1000)] string Reason,
    [Required, MaxLength(20)] string Stage);

/// <summary>EP-19-13 · proposta de perda em tratativa própria.</summary>
public sealed record LossCreateInput(
    [Required] Guid? ShipmentId,
    [Required] List<Guid>? VolumeIds,
    [Required] Guid? EvidenceId,
    [Required, MaxLength(1000)] string Reason);

// ---------------------------------------------------------------------------------------------- respostas

/// <summary>Parada em execução que alcança a encomenda (romaneio, entregador e volumes designados).</summary>
public sealed record ActiveStopView(Guid StopId, Guid ManifestId, string ManifestNumber, int Ordinal, Guid CourierId, WindowView Window,
    IReadOnlyList<Guid> VolumeIds, string Status);

/// <summary>DeliveryView: ShipmentView + attempts, manifestId?, courierId?, stopId?.</summary>
public sealed record DeliveryView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid ClientId, string Ref, string TrackingCode,
    Guid ServiceId, WindowView? Window, DateTimeOffset? AcceptedAt, DateTimeOffset? DueAt, string TrackingState, string DestinationCity,
    VolumeCounts Counts, IReadOnlyList<string> Flags, int Attempts, Guid? ManifestId, Guid? CourierId, Guid? StopId);

/// <summary>DeliveryDetail: DeliveryView + volumes, requiredProofKinds, directAllowed (+ attemptLimit, activeStop, openIncidents).</summary>
public sealed record DeliveryDetail(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid ClientId, string Ref, string TrackingCode,
    Guid ServiceId, WindowView? Window, DateTimeOffset? AcceptedAt, DateTimeOffset? DueAt, string TrackingState, string DestinationCity,
    VolumeCounts Counts, IReadOnlyList<string> Flags, int Attempts, Guid? ManifestId, Guid? CourierId, Guid? StopId,
    IReadOnlyList<VolumeView> Volumes, IReadOnlyList<string> RequiredProofKinds, bool DirectAllowed, int AttemptLimit, ActiveStopView? ActiveStop,
    int OpenIncidents, string DestinationName, string DestinationLine);

/// <summary>AttemptView: I + delivery_attempt{...} + volumeIds.</summary>
public sealed record AttemptView(
    Guid Id, Guid ShipmentId, Guid? StopId, Guid CourierId, int AttemptNo, DateTimeOffset OccurredAt, string Outcome, string? ReasonCode,
    string? Notes, Guid? ProofId, Guid? ReversesId, IReadOnlyList<Guid> VolumeIds, bool Direct, IReadOnlyList<Guid> EvidenceIds,
    IReadOnlyList<Guid> CompensatedVolumeIds, Guid? ActorId, DateTimeOffset RecordedAt);

/// <summary>IncidentView: V + B + C + incident{shipmentId,reasonCode,assigneeId,occurredAt,severity,status,publicMessage}.</summary>
public sealed record IncidentView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid ClientId, Guid ShipmentId, string ReasonCode,
    Guid? AssigneeId, DateTimeOffset OccurredAt, int Severity, string Status, string? PublicMessage, string ReasonLabel, DateTimeOffset? PublishedAt,
    IReadOnlyList<Guid> VolumeIds, string TrackingCode);

/// <summary>CorrectionView: V + address_correction{...}.</summary>
public sealed record CorrectionView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid ShipmentId, Guid IncidentId, AddressView OldAddress,
    AddressView ProposedAddress, string Status, Guid RequesterId, Guid? ApproverId, string Reason, string? DecisionReason, DateTimeOffset? DecidedAt,
    string Channel);

/// <summary>IncidentDetail: IncidentView + incident{volumeIds,notes,evidenceIds,resolution} + timeline, pendingCorrection?.</summary>
public sealed record IncidentDetail(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid ClientId, Guid ShipmentId, string ReasonCode,
    Guid? AssigneeId, DateTimeOffset OccurredAt, int Severity, string Status, string? PublicMessage, string ReasonLabel, DateTimeOffset? PublishedAt,
    IReadOnlyList<Guid> VolumeIds, string TrackingCode, string? Notes, IReadOnlyList<Guid> EvidenceIds, string? Resolution,
    IReadOnlyList<EventView> Timeline, CorrectionView? PendingCorrection, IReadOnlyList<CorrectionView> Corrections, string? PublicLabel,
    string Category);

/// <summary>ClientIncidentView: só ocorrências publicadas, sem notas internas.</summary>
public sealed record ClientIncidentView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid ShipmentId, DateTimeOffset OccurredAt, string Status,
    string PublicReason, string PublicMessage, bool NeedsAction, IReadOnlyList<ClientEventView> Timeline, string TrackingCode, string ShipmentRef);

/// <summary>ClientCorrectionView: V + address_correction{shipmentId,proposedAddress,status,reason,decidedAt}.</summary>
public sealed record ClientCorrectionView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid ShipmentId, AddressView ProposedAddress, string Status,
    string Reason, DateTimeOffset? DecidedAt);

/// <summary>ProofView: V + proof{...} + files.</summary>
public sealed record ProofView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid ShipmentId, string Kind, int Revision, string ReceiverName,
    string Relation, string Method, DateTimeOffset OccurredAt, string? InternalNotes, string Status, DateTimeOffset? PublishedAt,
    string? InvalidationReason, IReadOnlyList<FileView> Files, Guid BranchId, Guid ClientId, string TrackingCode, Guid? AttemptId, Guid? CaseId,
    Guid? SupersedesId, Guid? SupersededById, bool FilesRemoved);

/// <summary>ClientProofView: V + proof{shipmentId,kind,revision,occurredAt,publishedAt} + pdfAvailable.</summary>
public sealed record ClientProofView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid ShipmentId, string Kind, int Revision, DateTimeOffset OccurredAt,
    DateTimeOffset? PublishedAt, bool PdfAvailable, string TrackingCode, string ShipmentRef);

public sealed record ReverseCounts(int Pending, int Resolved);

/// <summary>ReverseView: V + B + C + reverse_case{shipmentId,kind,status,window,reason,attemptsGranted} + counts.</summary>
public sealed record ReverseView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid ClientId, Guid ShipmentId, string Kind,
    string Status, WindowView? Window, string Reason, int? AttemptsGranted, ReverseCounts Counts, string TrackingCode);

public sealed record ReverseVolumeView(Guid VolumeId, string State, DateTimeOffset? ResolvedAt, Guid? ProofId, string Code, int Ordinal);

/// <summary>ReverseDetail: ReverseView + reverse_case{destination,decisionReason,decisionBy,lossProposedBy,evidenceId,chargeId} + volumes.</summary>
public sealed record ReverseDetail(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid ClientId, Guid ShipmentId, string Kind,
    string Status, WindowView? Window, string Reason, int? AttemptsGranted, ReverseCounts Counts, string TrackingCode,
    ContactAddressView? Destination, string? DecisionReason, Guid? DecisionBy, Guid? LossProposedBy, Guid? EvidenceId, Guid? ChargeId,
    IReadOnlyList<ReverseVolumeView> Volumes, string? ExtraCharge, string Channel, Guid? SourceAttemptId, IReadOnlyList<Guid> LossVolumeIds,
    string? LossReason, DateTimeOffset? DecidedAt, string? CancelReason, IReadOnlyList<EventView> Timeline);

/// <summary>ClientReverseView: V + reverse_case{shipmentId,kind,status,window} + publicReason, destinationCity?, counts, timeline.</summary>
public sealed record ClientReverseView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid ShipmentId, string Kind, string Status, WindowView? Window,
    string PublicReason, string? DestinationCity, ReverseCounts Counts, IReadOnlyList<ClientEventView> Timeline, string TrackingCode, string ShipmentRef);
