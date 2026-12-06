using System.ComponentModel.DataAnnotations;
using LogiFlow.Api.Modules.Operacao;

namespace LogiFlow.Api.Modules.Custodia;

// Contratos HTTP do PK-07 (docs/modulos/12-custodia.md e 13-expedicao.md; projeções em docs/fundacao/projecoes.md).
// Acréscimos às projeções normativas (somente acréscimos): `blockReason` e `shipmentTrackingCode` em CustodyView;
// `unknownCount` e `items[].decision/evidenceId` em ReconciliationView; `damagedCodes?` na entrada de EP-12-05 (avaria
// separada, como em EP-13-04); `manifestNumber`, `manifestRevision`, `courierId`, `vehicleId` em DispatchView;
// `responsibleId`, `fileReady` e `discrepancies` em TransferView/TransferDetail. Leituras auxiliares: contadores por
// estado (TL-12-01), detalhe da conciliação (TL-12-04, ETag para EP-12-08) e depósitos de destino (TL-13-04 /novo).

// ---------------------------------------------------------------------------------------------- entradas

/// <summary>EP-12-02. condition: ok ou damaged.</summary>
public sealed record ReceiveInput([Required] Guid? DepotId, Guid? SourceMovementId, [Required] DateTimeOffset? OccurredAt, [Required, MaxLength(10)] string Condition);

/// <summary>EP-12-03.</summary>
public sealed record SortInput([Required] Guid? DepotId, [Required, MaxLength(60)] string SortingLabel, [Required] DateTimeOffset? OccurredAt);

/// <summary>EP-12-05.</summary>
public sealed record ReconciliationInput(
    [Required] Guid? DepotId, [Required] List<Guid>? ExpectedVolumeIds, [Required] List<string>? ScannedCodes, [Required] DateTimeOffset? OccurredAt,
    List<string>? DamagedCodes);

/// <summary>ReconciliationResolution (tipos.md).</summary>
public sealed record ResolutionInput(Guid? ItemId, Guid? VolumeId, [Required, MaxLength(20)] string Decision, Guid? EvidenceId, [Required, MaxLength(500)] string Note);

/// <summary>EP-12-08.</summary>
public sealed record ResolveInput([Required] List<ResolutionInput>? Items, [Required, MaxLength(1000)] string Reason);

/// <summary>EP-12-09.</summary>
public sealed record CompensateInput([Required] Guid? MovementId, [Required] DateTimeOffset? OccurredAt, [Required] Guid? EvidenceId, [Required, MaxLength(1000)] string Reason);

/// <summary>EP-13-03. depotId omitido: depósito de início da rota do romaneio.</summary>
public sealed record DispatchOpenInput([Required] Guid? ManifestId, Guid? DepotId);

/// <summary>EP-13-04.</summary>
public sealed record DispatchCheckInput([Required] List<string>? ScannedCodes, List<string>? DamagedCodes);

/// <summary>EP-13-05.</summary>
public sealed record DispatchReleaseInput([Required] DateTimeOffset? OccurredAt);

/// <summary>EP-13-10.</summary>
public sealed record TransferCreateInput([Required] Guid? FromDepotId, [Required] Guid? ToDepotId, [Required] Guid? ResponsibleId, [Required] List<Guid>? VolumeIds);

/// <summary>EP-13-11.</summary>
public sealed record TransferShipInput([Required] List<string>? ScannedCodes, [Required] DateTimeOffset? OccurredAt);

/// <summary>EP-13-12.</summary>
public sealed record TransferReceiveInput([Required] List<string>? ScannedCodes, [Required] DateTimeOffset? OccurredAt, List<ResolutionInput>? Discrepancies);

/// <summary>EP-13-07 / EP-13-13.</summary>
public sealed record ReasonInput([Required, MaxLength(1000)] string Reason);

// ---------------------------------------------------------------------------------------------- respostas

/// <summary>CustodyView: VolumeView + lastMovementAt?, blocked, depotId?, sortingLabel? (+ blockReason?, shipmentTrackingCode?).</summary>
public sealed record CustodyView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid ClientId, Guid ShipmentId, int Ordinal,
    string Code, string WeightKg, string LengthCm, string WidthCm, string HeightCm, string State, HolderView Holder,
    DateTimeOffset? LastMovementAt, bool Blocked, Guid? DepotId, string? SortingLabel, string? BlockReason, string? ShipmentTrackingCode);

/// <summary>Contadores da posição (TL-12-01): volumes por estado e bloqueados no recorte.</summary>
public sealed record CustodyCounters(IReadOnlyDictionary<string, int> States, int Blocked);

/// <summary>MovementView: I + movement{volumeId,fromHolder,toHolder,action,occurredAt,recordedAt,actorId,sequence,sourceType,sourceId,reversesId,reason,evidenceId}.</summary>
public sealed record MovementView(
    Guid Id, Guid VolumeId, HolderView FromHolder, HolderView ToHolder, string Action, DateTimeOffset OccurredAt, DateTimeOffset RecordedAt,
    Guid? ActorId, long Sequence, string SourceType, Guid? SourceId, Guid? ReversesId, string? Reason, Guid? EvidenceId, bool Reversed);

public sealed record ReconciliationItemView(Guid Id, Guid? VolumeId, string? ScannedCode, string Result, string? Resolution, string? Decision, Guid? EvidenceId);

/// <summary>ReconciliationView: V + B + reconciliation{depotId,status,occurredAt,actorId,reason} + items.</summary>
public sealed record ReconciliationView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid DepotId, string Status, DateTimeOffset OccurredAt,
    Guid ActorId, string? Reason, IReadOnlyList<ReconciliationItemView> Items, int UnknownCount);

/// <summary>DispatchView: V + B + dispatch{manifestId,depotId,status,releasedAt} + expected, checked.</summary>
public sealed record DispatchView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid ManifestId, Guid DepotId, string Status,
    DateTimeOffset? ReleasedAt, int Expected, int Checked, string ManifestNumber, int ManifestRevision, Guid CourierId, Guid VehicleId);

public sealed record DispatchItemView(Guid VolumeId, string Code, string Status);

/// <summary>DispatchDetail: DispatchView + items, discrepancies.</summary>
public sealed record DispatchDetail(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid ManifestId, Guid DepotId, string Status,
    DateTimeOffset? ReleasedAt, int Expected, int Checked, string ManifestNumber, int ManifestRevision, Guid CourierId, Guid VehicleId,
    IReadOnlyList<DispatchItemView> Items, IReadOnlyList<Discrepancy> Discrepancies, string? Reason);

/// <summary>TransferView: V + transfer{fromBranchId,toBranchId,fromDepotId,toDepotId,status,sentAt,closedAt,number} + expected, sent, received.</summary>
public sealed record TransferView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid FromBranchId, Guid ToBranchId, Guid FromDepotId, Guid ToDepotId,
    string Status, DateTimeOffset? SentAt, DateTimeOffset? ClosedAt, string Number, int Expected, int Sent, int Received);

public sealed record TransferItemView(Guid VolumeId, string Code, string Status, DateTimeOffset? ReceivedAt, string? Resolution);

/// <summary>TransferDetail: TransferView + transfer{responsibleId,reason} + items (+ fileReady, discrepancies).</summary>
public sealed record TransferDetail(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid FromBranchId, Guid ToBranchId, Guid FromDepotId, Guid ToDepotId,
    string Status, DateTimeOffset? SentAt, DateTimeOffset? ClosedAt, string Number, int Expected, int Sent, int Received, Guid ResponsibleId,
    string? Reason, IReadOnlyList<TransferItemView> Items, bool FileReady, IReadOnlyList<Discrepancy> Discrepancies);

/// <summary>Depósito ativo de qualquer filial da empresa, para escolher o destino da transferência (somente código e nome).</summary>
public sealed record TransferDepotView(Guid DepotId, string DepotCode, string DepotName, Guid BranchId, string BranchCode, string BranchName);
