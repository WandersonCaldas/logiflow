using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Organizacao;

namespace LogiFlow.Api.Modules.Operacao;

// Contratos HTTP do PK-04 (docs/modulos/09..11; tipos em docs/fundacao/tipos.md; projeções em projecoes.md).
// Acréscimos às projeções normativas (somente acréscimos): `pickupId` em ShipmentDetail (coleta ativa vinculada);
// `shipmentState` e `shipmentTrackingCode` em VolumeView na leitura por código (estação de leitura exibe o status);
// `reason?` no aceite da coleta (motivo do preço explícito, D07); `volumeId`/`fileReady`/`issuedAt`/`reason` em
// DocumentView; `collectedVolumes`/`discrepancyReason`/`failureReasonCode` em PickupDetail.

// ---------------------------------------------------------------------------------------------- entradas

/// <summary>ContactAddress (tipos.md): nome ≤ 200, telefone E.164 e e-mail opcionais.</summary>
public sealed record ContactAddressInput(
    [Required, MaxLength(200)] string Name,
    [MaxLength(20)] string? Phone,
    [MaxLength(254)] string? Email,
    [Required] AddressInput Address);

/// <summary>PickupInput (tipos.md); no administrativo acrescenta clientId e branchId.</summary>
public sealed record PickupInput(
    [Required, MaxLength(100)] string Ref,
    [Required] ContactAddressInput Origin,
    [Required] WindowInput Window,
    [Required] Guid? ServiceId,
    [Required] int? ExpectedVolumes,
    [MaxLength(1000)] string? Notes);

/// <summary>EP-09-03 · PickupInput + clientId, branchId.</summary>
public sealed record AdminPickupInput(
    [Required, MaxLength(100)] string Ref,
    [Required] ContactAddressInput Origin,
    [Required] WindowInput Window,
    [Required] Guid? ServiceId,
    [Required] int? ExpectedVolumes,
    [MaxLength(1000)] string? Notes,
    [Required] Guid? ClientId,
    [Required] Guid? BranchId);

/// <summary>CoverageException (tipos.md): motivo e prazo explícito ≥ aceite.</summary>
public sealed record CoverageExceptionInput([Required, MaxLength(1000)] string Reason, [Required] DateTimeOffset? DueAt);

/// <summary>EP-09-04 · aceite/agendamento da coleta.</summary>
public sealed record PickupAcceptInput(
    [Required] WindowInput Window,
    CoverageExceptionInput? Exception,
    [MaxLength(20)] string? ExplicitPrice,
    [MaxLength(1000)] string? Reason);

/// <summary>EP-09-05.</summary>
public sealed record RescheduleInput([Required] WindowInput Window, [Required, MaxLength(1000)] string Reason);

/// <summary>EP-09-06, EP-09-14, EP-10-06, EP-10-13.</summary>
public sealed record CancelInput([Required, MaxLength(1000)] string Reason);

/// <summary>EP-09-07.</summary>
public sealed record AssignInput([Required] Guid? CourierId, [Required] Guid? VehicleId, [Required] WindowInput Window);

/// <summary>EP-09-08 · recolhimento com volumes identificados.</summary>
public sealed record CollectInput(
    [Required] List<Guid>? ShipmentIds,
    [Required] List<Guid>? VolumeIds,
    [Required] DateTimeOffset? OccurredAt,
    [MaxLength(1000)] string? DiscrepancyReason);

/// <summary>EP-09-09 · insucesso com motivo do catálogo (categoria pickup).</summary>
public sealed record FailInput([Required, MaxLength(40)] string ReasonCode, [Required] DateTimeOffset? OccurredAt, [MaxLength(1000)] string? Notes);

/// <summary>ShipmentInput (tipos.md).</summary>
public sealed record ShipmentInput(
    [Required, MaxLength(100)] string Ref,
    [Required] ContactAddressInput Origin,
    [Required] ContactAddressInput Destination,
    Guid? RecipientId,
    [Required] Guid? ServiceId,
    [Required] List<VolumeInput>? Volumes,
    WindowInput? Window,
    [MaxLength(1000)] string? Notes,
    List<string>? ExtraCodes);

/// <summary>EP-10-03 · ShipmentInput + clientId, branchId.</summary>
public sealed record AdminShipmentInput(
    [Required, MaxLength(100)] string Ref,
    [Required] ContactAddressInput Origin,
    [Required] ContactAddressInput Destination,
    Guid? RecipientId,
    [Required] Guid? ServiceId,
    [Required] List<VolumeInput>? Volumes,
    WindowInput? Window,
    [MaxLength(1000)] string? Notes,
    List<string>? ExtraCodes,
    [Required] Guid? ClientId,
    [Required] Guid? BranchId)
{
    public ShipmentInput Base => new(Ref, Origin, Destination, RecipientId, ServiceId, Volumes, Window, Notes, ExtraCodes);
}

/// <summary>EP-10-05 · aceite com preço (cotação, preço explícito) e exceção de cobertura.</summary>
public sealed record ShipmentAcceptInput(
    Guid? QuoteId,
    [MaxLength(20)] string? ExplicitPrice,
    CoverageExceptionInput? Exception,
    [MaxLength(1000)] string? Reason);

/// <summary>EP-11-02 · emissão de minuta/etiqueta.</summary>
public sealed record DocumentIssueInput(
    [Required, MaxLength(20)] string Kind,
    [Required, MaxLength(20)] string Format,
    List<Guid>? VolumeIds,
    [MaxLength(1000)] string? Reason);

/// <summary>Item de lote (api.md): itemKey, id, version, action e payload do comando correspondente.</summary>
public sealed record BulkItem(
    [Required] Guid? ItemKey,
    [Required] Guid? Id,
    [Required] long? Version,
    [Required, MaxLength(40)] string Action,
    JsonElement? Payload);

public sealed record BulkInput([Required] List<BulkItem>? Items);

// ---------------------------------------------------------------------------------------------- respostas

public sealed record WindowView(DateTimeOffset StartAt, DateTimeOffset EndAt);

public sealed record ContactAddressView(string Name, string? Phone, string? Email, AddressView Address);

public sealed record CoverageExceptionView(string Reason, DateTimeOffset DueAt);

/// <summary>Holder (tipos.md), sem PII.</summary>
public sealed record HolderView(string Kind, Guid? Id, Guid? BranchId, string? LocationLabel);

/// <summary>FieldChange (projecoes.md).</summary>
public sealed record FieldChangeView(string Field, string? Before, string? After);

/// <summary>EventView: I + shipment_event{sequence,eventType,occurredAt,recordedAt,actorId,sourceId} + summary, changes?.</summary>
public sealed record EventView(
    Guid Id, long Sequence, string EventType, DateTimeOffset OccurredAt, DateTimeOffset RecordedAt, Guid? ActorId, Guid? SourceId,
    string Summary, IReadOnlyList<FieldChangeView>? Changes);

/// <summary>ClientEventView / ClientEventData (projeção publicada).</summary>
public sealed record ClientEventView(string EventType, DateTimeOffset OccurredAt, string? Municipality, string Label, string? Detail, string? Action);

/// <summary>PickupView: V + B + C + pickup{ref,serviceId,window,expectedVolumes,courierId,status,collectedAt} + originCity.</summary>
public sealed record PickupView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid ClientId, string Ref, Guid ServiceId,
    WindowView Window, int ExpectedVolumes, Guid? CourierId, string Status, DateTimeOffset? CollectedAt, string OriginCity);

/// <summary>PickupDetail: PickupView + pickup{origin,notes,vehicleId,exception} + shipmentIds, timeline.</summary>
public sealed record PickupDetail(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid ClientId, string Ref, Guid ServiceId,
    WindowView Window, int ExpectedVolumes, Guid? CourierId, string Status, DateTimeOffset? CollectedAt, string OriginCity,
    ContactAddressView Origin, string? Notes, Guid? VehicleId, CoverageExceptionView? Exception, IReadOnlyList<Guid> ShipmentIds,
    IReadOnlyList<EventView> Timeline, int? CollectedVolumes, string? DiscrepancyReason, string? FailureReasonCode);

/// <summary>ClientPickupView: V + pickup{ref,serviceId,window,expectedVolumes,status,collectedAt} + originCity.</summary>
public sealed record ClientPickupView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string Ref, Guid ServiceId, WindowView Window,
    int ExpectedVolumes, string Status, DateTimeOffset? CollectedAt, string OriginCity);

/// <summary>ClientPickupDetail: ClientPickupView + origin, notes?, timeline publicada.</summary>
public sealed record ClientPickupDetail(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string Ref, Guid ServiceId, WindowView Window,
    int ExpectedVolumes, string Status, DateTimeOffset? CollectedAt, string OriginCity, ContactAddressView Origin, string? Notes,
    IReadOnlyList<ClientEventView> Timeline);

/// <summary>VolumeView: V + B + C + volume{shipmentId,ordinal,code,weightKg,lengthCm,widthCm,heightCm,state} + holder.</summary>
public sealed record VolumeView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid ClientId, Guid ShipmentId, int Ordinal,
    string Code, string WeightKg, string LengthCm, string WidthCm, string HeightCm, string State, HolderView Holder,
    string? ShipmentState = null, string? ShipmentTrackingCode = null, int? ShipmentVolumes = null);

/// <summary>ShipmentView: V + B + C + shipment{ref,trackingCode,serviceId,window,acceptedAt,dueAt,trackingState} + destinationCity, counts, flags.</summary>
public sealed record ShipmentView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid ClientId, string Ref, string TrackingCode,
    Guid ServiceId, WindowView? Window, DateTimeOffset? AcceptedAt, DateTimeOffset? DueAt, string TrackingState, string DestinationCity,
    VolumeCounts Counts, IReadOnlyList<string> Flags);

/// <summary>ShipmentDetail: ShipmentView + shipment{origin,destination,recipientId,notes,extraCodes,areaId} + volumes.</summary>
public sealed record ShipmentDetail(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid ClientId, string Ref, string TrackingCode,
    Guid ServiceId, WindowView? Window, DateTimeOffset? AcceptedAt, DateTimeOffset? DueAt, string TrackingState, string DestinationCity,
    VolumeCounts Counts, IReadOnlyList<string> Flags, ContactAddressView Origin, ContactAddressView Destination, Guid? RecipientId,
    string? Notes, IReadOnlyList<string> ExtraCodes, Guid? AreaId, IReadOnlyList<VolumeView> Volumes, Guid? PickupId);

/// <summary>ClientShipmentView: V + shipment{...} + destinationCity, counts, flags (sem filial/cliente).</summary>
public sealed record ClientShipmentView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string Ref, string TrackingCode, Guid ServiceId,
    WindowView? Window, DateTimeOffset? AcceptedAt, DateTimeOffset? DueAt, string TrackingState, string DestinationCity, VolumeCounts Counts,
    IReadOnlyList<string> Flags);

/// <summary>Destino resumido do cliente (sem telefone/e-mail do destinatário).</summary>
public sealed record ClientDestinationView(string Municipality, string Uf, string Cep, string Street, string Number, string District, string? Complement);

public sealed record ClientVolumeView(int Ordinal, string State);

/// <summary>ClientShipmentDetail: ClientShipmentView + destination, volumes{ordinal,state}, eligibleActions.</summary>
public sealed record ClientShipmentDetail(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string Ref, string TrackingCode, Guid ServiceId,
    WindowView? Window, DateTimeOffset? AcceptedAt, DateTimeOffset? DueAt, string TrackingState, string DestinationCity, VolumeCounts Counts,
    IReadOnlyList<string> Flags, ClientDestinationView Destination, IReadOnlyList<ClientVolumeView> Volumes, IReadOnlyList<string> EligibleActions);

/// <summary>DocumentView: V + operational_document{shipmentId,volumeId,kind,format,number,revision,status,templateVersion} + apoio.</summary>
public sealed record DocumentView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid ShipmentId, Guid? VolumeId, string Kind, string Format,
    string Number, int Revision, string Status, string TemplateVersion, bool FileReady, DateTimeOffset? IssuedAt, string? Reason, Guid? CreatedBy);
