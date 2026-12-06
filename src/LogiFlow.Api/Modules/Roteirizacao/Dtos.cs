using System.ComponentModel.DataAnnotations;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Operacao;

namespace LogiFlow.Api.Modules.Roteirizacao;

// Contratos HTTP do PK-08 (docs/modulos/14..15; tipos em docs/fundacao/tipos.md; projeções em projecoes.md).
// Acréscimos às projeções normativas (somente acréscimos):
//  - RouteView: `date` (data local da jornada) e `manifestId` (romaneio ativo, para "abrir romaneio").
//  - RouteDetail.stops: `label` (referência da coleta, rastreio + cidade da encomenda ou código do depósito),
//    `coordinates`, `kmEstimate` e `travelEstimated` (estimativa identificada na interface, RN-14-03).
//  - RouteDetail: `returnTravelEstimated`, `returnKmEstimate`, picos de carga, `estimate` (fator viário, velocidade e
//    versão do motor usados) e `statusReason` (motivo da última despublicação/arquivamento).
//  - OptimizationView: `date`, `durationMs`; rotas com `applied`; paradas com `eta`.
//  - ManifestView: `date`. ManifestDetail: `releasedAt`, `cancelReason`, paradas com `stopId`/`label`/`eta`, volumes
//    com código e posse (abas Conferência e Retorno), totais e desfecho fixado no encerramento.
// Regras de entrada: StopInput.volumeIds vazio numa entrega significa "todos os volumes não finalizados da encomenda";
// coleta e retorno não levam volumes. Coordenadas omitidas são copiadas do endereço do alvo, quando houver.

// ---------------------------------------------------------------------------------------------- entradas

public sealed record CoordinatesInput([Required] decimal? Lat, [Required] decimal? Lng);

/// <summary>StopInput (tipos.md): paradas numeradas pela ordem do array; duração não negativa.</summary>
public sealed record StopInput(
    [Required] Guid? Id,
    [Required, MaxLength(20)] string Kind,
    [Required] Guid? TargetId,
    List<Guid>? VolumeIds,
    [Required] WindowInput Window,
    CoordinatesInput? Coordinates,
    int? TravelMinutes,
    [Required] int? ServiceMinutes);

/// <summary>EP-14-03 · plano manual completo (criação com If-None-Match: * ou alteração com If-Match).</summary>
public sealed record RouteInput(
    [Required] Guid? BranchId,
    [Required] Guid? StartDepotId,
    [Required] Guid? EndDepotId,
    [Required] Guid? CourierId,
    [Required] Guid? VehicleId,
    [Required] WindowInput Window,
    List<WindowInput>? Breaks,
    int? ReturnTravelMinutes,
    [Required] List<StopInput>? Stops);

/// <summary>EP-14-06, EP-14-10, EP-15-06.</summary>
public sealed record RouteReasonInput([Required, MaxLength(1000)] string Reason);

/// <summary>ResourceInput (tipos.md).</summary>
public sealed record ResourceInput(
    [Required] Guid? CourierId,
    [Required] Guid? VehicleId,
    [Required] Guid? StartDepotId,
    [Required] Guid? EndDepotId,
    [Required] WindowInput Window,
    List<WindowInput>? Breaks,
    int? ReturnTravelMinutes);

/// <summary>EP-14-07.</summary>
public sealed record OptimizationInput(
    [Required] Guid? BranchId,
    [Required] DateOnly? Date,
    [Required] List<StopInput>? CandidateStops,
    [Required] List<ResourceInput>? Resources);

/// <summary>EP-14-09.</summary>
public sealed record ApplyProposalInput([Required] List<Guid>? ProposalRouteIds);

/// <summary>EP-15-03.</summary>
public sealed record ManifestCreateInput([Required] Guid? RouteId);

/// <summary>EP-15-08.</summary>
public sealed record ManifestFinishInput([Required] DateTimeOffset? OccurredAt, [MaxLength(1000)] string? Notes);

/// <summary>Payload do item de lote "imprimir" (EP-15-07): revisão opcional (padrão: a última fechada).</summary>
public sealed record ManifestPrintPayload(int? Revision);

// ---------------------------------------------------------------------------------------------- respostas

public sealed record CoordinatesView(decimal Lat, decimal Lng);

/// <summary>RouteView: V + B + route{startDepotId,endDepotId,courierId,vehicleId,window,status} + stopsCount, volumeCount, totalMinutes.</summary>
public sealed record RouteView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid StartDepotId, Guid EndDepotId,
    Guid CourierId, Guid VehicleId, WindowView Window, string Status, int StopsCount, int VolumeCount, int TotalMinutes, DateOnly Date,
    Guid? ManifestId);

public sealed record RouteStopView(
    Guid Id, int Ordinal, string Kind, Guid TargetId, IReadOnlyList<Guid> VolumeIds, WindowView Window, int TravelMinutes, int ServiceMinutes,
    DateTimeOffset Eta, string Status, string Label, CoordinatesView? Coordinates, string? KmEstimate, bool TravelEstimated);

/// <summary>Parâmetros da estimativa exibidos ao planejador (RN-14-03).</summary>
public sealed record EstimateView(string TravelFactor, string TravelSpeedKmh, string EngineVersion);

/// <summary>RouteDetail: RouteView + route{breaks,returnTravelMinutes,publishedAt,engineVersion} + stops.</summary>
public sealed record RouteDetail(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid StartDepotId, Guid EndDepotId,
    Guid CourierId, Guid VehicleId, WindowView Window, string Status, int StopsCount, int VolumeCount, int TotalMinutes, DateOnly Date,
    Guid? ManifestId, IReadOnlyList<WindowView> Breaks, int ReturnTravelMinutes, DateTimeOffset? PublishedAt, string? EngineVersion,
    IReadOnlyList<RouteStopView> Stops, bool ReturnTravelEstimated, string? ReturnKmEstimate, string PeakKg, string PeakCubicM, int PeakVolumes,
    EstimateView Estimate, string? StatusReason);

/// <summary>RouteValidation (projecoes.md).</summary>
public sealed record RouteValidation(bool Valid, IReadOnlyList<FieldError> Errors, int EstimatedMinutes, string PeakKg, string PeakCubicM, int PeakVolumes);

public sealed record ResourceView(
    Guid CourierId, Guid VehicleId, Guid StartDepotId, Guid EndDepotId, WindowView Window, IReadOnlyList<WindowView> Breaks, int? ReturnTravelMinutes);

public sealed record ProposalStopView(
    Guid Id, string Kind, Guid TargetId, IReadOnlyList<Guid> VolumeIds, WindowView Window, CoordinatesView? Coordinates, int? TravelMinutes,
    int ServiceMinutes, DateTimeOffset? Eta);

public sealed record ProposalRouteView(Guid Id, ResourceView Resource, IReadOnlyList<ProposalStopView> Stops, RouteValidation Validation, bool Applied);

public sealed record UnassignedView(Guid StopId, string Code, string Detail);

/// <summary>OptimizationView: V + B + optimization{requestedAt,policyVersion,engineVersion,state} + routes, unassigned.</summary>
public sealed record OptimizationView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, DateTimeOffset RequestedAt, string PolicyVersion,
    string EngineVersion, string State, IReadOnlyList<ProposalRouteView> Routes, IReadOnlyList<UnassignedView> Unassigned, DateOnly Date,
    int? DurationMs);

/// <summary>ManifestView: V + B + manifest{routeId,number,currentRevision,status,closedAt,finishedAt} + courierId, vehicleId, stopsCount, volumeCount.</summary>
public sealed record ManifestView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid RouteId, string Number, int CurrentRevision,
    string Status, DateTimeOffset? ClosedAt, DateTimeOffset? FinishedAt, Guid CourierId, Guid VehicleId, int StopsCount, int VolumeCount,
    DateOnly Date);

public sealed record ManifestStopView(
    int Ordinal, string Kind, Guid TargetId, string Status, WindowView Window, IReadOnlyList<Guid> VolumeIds, Guid StopId, string Label,
    DateTimeOffset Eta);

public sealed record ManifestRevisionView(int Revision, DateTimeOffset ClosedAt, DateTimeOffset? SupersededAt, bool FileReady, string? Reason);

public sealed record ManifestVolumeView(Guid Id, string Code, Guid ShipmentId, int StopOrdinal, string State, string HolderKind);

public sealed record ManifestTotalsView(string Kg, string CubicM, int Volumes, int Stops);

/// <summary>Desfecho fixado no encerramento (RN-15-03).</summary>
public sealed record ManifestOutcomeView(int Delivered, int Returned, int Lost, int AtDepot, int StopsExecuted, int StopsFailed);

/// <summary>ManifestDetail: ManifestView + stops, revisions, remainingVolumeIds.</summary>
public sealed record ManifestDetail(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid RouteId, string Number, int CurrentRevision,
    string Status, DateTimeOffset? ClosedAt, DateTimeOffset? FinishedAt, Guid CourierId, Guid VehicleId, int StopsCount, int VolumeCount,
    DateOnly Date, IReadOnlyList<ManifestStopView> Stops, IReadOnlyList<ManifestRevisionView> Revisions, IReadOnlyList<Guid> RemainingVolumeIds,
    IReadOnlyList<ManifestVolumeView> Volumes, ManifestTotalsView Totals, DateTimeOffset? ReleasedAt, string? CancelReason,
    ManifestOutcomeView? Outcome);
