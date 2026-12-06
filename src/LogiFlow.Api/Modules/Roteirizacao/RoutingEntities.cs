using LogiFlow.Api.Infrastructure.Data;

namespace LogiFlow.Api.Modules.Roteirizacao;

// PK-08 · entidades de M14 (planejamento e roteirização) e M15 (romaneios). Configuração EF em RoutingModel; RLS e
// grants em Sql/security.sql (bloco PK-08). A reserva de frota reutiliza ops.route_reservation do PK-04 (contrato
// IFleetReservations), acrescentando a FK para ops.route. O snapshot do romaneio guarda nome e endereço de entrega do
// destinatário e o nome do entregador (fonte de dados pessoais M24 em RoutingPrivacy); não guarda telefone nem e-mail.

/// <summary>RouteStatus (tipos.md).</summary>
public static class RouteStates
{
    public const string Draft = "draft";
    public const string Published = "published";
    public const string Executing = "executing";
    public const string Completed = "completed";
    public const string Canceled = "canceled";

    public static readonly IReadOnlyList<string> All = [Draft, Published, Executing, Completed, Canceled];
}

/// <summary>ManifestStatus (tipos.md).</summary>
public static class ManifestStates
{
    public const string Draft = "draft";
    public const string Closed = "closed";
    public const string Executing = "executing";
    public const string Finished = "finished";
    public const string Canceled = "canceled";

    public static readonly IReadOnlyList<string> All = [Draft, Closed, Executing, Finished, Canceled];

    /// <summary>Romaneio ativo da rota (UQ parcial): rascunho, fechado ou em execução.</summary>
    public static bool Active(string s) => s is Draft or Closed or Executing;
}

/// <summary>Tipo de parada (ops.stop.kind).</summary>
public static class StopKinds
{
    public const string Pickup = "pickup";
    public const string Delivery = "delivery";
    public const string Return = "return";

    public static readonly IReadOnlyList<string> All = [Pickup, Delivery, Return];
}

/// <summary>Desfecho da parada (ops.stop.status).</summary>
public static class StopStates
{
    public const string Planned = "planned";
    public const string Executed = "executed";
    public const string Failed = "failed";

    public static readonly IReadOnlyList<string> All = [Planned, Executed, Failed];
}

/// <summary>Intervalo semiaberto [start, end) armazenado em JSON (pausas da jornada).</summary>
public sealed class RouteBreak
{
    public DateTimeOffset StartAt { get; set; }
    public DateTimeOffset EndAt { get; set; }
}

/// <summary>
/// ops.route — escopo T/B. Plano de uma filial/data com depósitos de início e término, entregador, veículo, jornada e
/// pausas. Rascunho editável; publicação reserva recursos e itens (ops.route_reservation). Totais e picos de carga são
/// recalculados a cada gravação pelo mesmo simulador da validação (estimativas identificadas na interface).
/// </summary>
public sealed class Route : TenantEntity
{
    public Guid BranchId { get; set; }
    /// <summary>Data local (fuso da filial) do início da jornada — filtro "date" da lista.</summary>
    public DateOnly ServiceDate { get; set; }
    public Guid StartDepotId { get; set; }
    public Guid EndDepotId { get; set; }
    public Guid CourierId { get; set; }
    public Guid VehicleId { get; set; }
    public DateTimeOffset WindowStart { get; set; }
    public DateTimeOffset WindowEnd { get; set; }
    public List<RouteBreak> Breaks { get; set; } = [];
    /// <summary>RouteStatus.</summary>
    public string Status { get; set; } = RouteStates.Draft;
    /// <summary>Retorno ao depósito informado manualmente (null = estimado por coordenadas).</summary>
    public int? ManualReturnMinutes { get; set; }
    /// <summary>Retorno efetivo (manual ou estimado) usado nos totais.</summary>
    public int ReturnTravelMinutes { get; set; }
    public decimal? ReturnKmEstimate { get; set; }
    public int TotalMinutes { get; set; }
    public int StopsCount { get; set; }
    public int VolumeCount { get; set; }
    public decimal PeakKg { get; set; }
    public decimal PeakCubicM { get; set; }
    public int PeakVolumes { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    /// <summary>Versão do motor/estimador que calculou os tempos (motor local determinístico).</summary>
    public string? EngineVersion { get; set; }
    /// <summary>Proposta aplicada que originou o rascunho (ops.optimization).</summary>
    public Guid? OptimizationId { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset? CanceledAt { get; set; }
    /// <summary>Motivo da última despublicação ou do arquivamento.</summary>
    public string? StatusReason { get; set; }
}

/// <summary>
/// ops.stop — escopo T/B com itens C. Parada numerada da rota; o alvo é materializado conforme o tipo (coleta,
/// encomenda ou depósito de retorno) com FK composta. Tempos: deslocamento manual (quando informado) ou estimado.
/// </summary>
public sealed class Stop
{
    /// <summary>Identificador estável da parada (StopInput.id).</summary>
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid BranchId { get; set; }
    /// <summary>Cliente da coleta/encomenda (null no retorno).</summary>
    public Guid? ClientId { get; set; }
    public Guid RouteId { get; set; }
    public int Ordinal { get; set; }
    public string Kind { get; set; } = StopKinds.Delivery;
    public Guid? PickupId { get; set; }
    public Guid? ShipmentId { get; set; }
    public Guid? DepotId { get; set; }
    public DateTimeOffset WindowStart { get; set; }
    public DateTimeOffset WindowEnd { get; set; }
    public decimal? Lat { get; set; }
    public decimal? Lng { get; set; }
    /// <summary>Deslocamento desde o ponto anterior informado manualmente (null = estimado).</summary>
    public int? ManualTravelMinutes { get; set; }
    public int TravelMinutes { get; set; }
    public decimal? KmEstimate { get; set; }
    public int ServiceMinutes { get; set; }
    public DateTimeOffset Eta { get; set; }
    public string Status { get; set; } = StopStates.Planned;
    public DateTimeOffset? OutcomeAt { get; set; }

    public Guid TargetId => PickupId ?? ShipmentId ?? DepotId ?? Guid.Empty;
}

/// <summary>ops.stop_volume — escopo T/B/C. Volumes de uma parada de entrega; no máximo uma vez por rota.</summary>
public sealed class StopVolume
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid RouteId { get; set; }
    public Guid StopId { get; set; }
    public Guid ShipmentId { get; set; }
    public Guid VolumeId { get; set; }
}

/// <summary>
/// ops.optimization — escopo T/B. Pedido de roteirização automática com snapshot versionado da entrada, impressão
/// digital dos dados usados (versões dos alvos e recursos) e a proposta calculada pelo job. Propostas não reservam nada.
/// O identificador é o mesmo do job do M23 (JobRef).
/// </summary>
public sealed class Optimization : TenantEntity
{
    public Guid BranchId { get; set; }
    public DateOnly ServiceDate { get; set; }
    public DateTimeOffset RequestedAt { get; set; }
    public string InputJson { get; set; } = "{}";
    public string FingerprintJson { get; set; } = "{}";
    public string PolicyVersion { get; set; } = "";
    public string EngineVersion { get; set; } = "";
    /// <summary>JobStatus.</summary>
    public string State { get; set; } = "queued";
    public string? ProposalJson { get; set; }
    public int? DurationMs { get; set; }
    /// <summary>IDs das rotas propostas já aplicadas (cada uma vira um rascunho uma única vez).</summary>
    public List<Guid> AppliedRouteIds { get; set; } = [];
}

/// <summary>
/// ops.manifest — escopo T/B. Romaneio da rota publicada (um ativo por rota), número por filial/ano e revisão corrente.
/// </summary>
public sealed class Manifest : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid RouteId { get; set; }
    public string Number { get; set; } = "";
    /// <summary>Revisão em preparo (rascunho) ou a última fechada.</summary>
    public int CurrentRevision { get; set; } = 1;
    public string Status { get; set; } = ManifestStates.Draft;
    public DateTimeOffset? ClosedAt { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
    public Guid? DispatchId { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public DateTimeOffset? CanceledAt { get; set; }
    public string? CancelReason { get; set; }
    public string? FinishNotes { get; set; }
    /// <summary>Totais fixados no encerramento (entregues, devolvidos, perdidos, em depósito).</summary>
    public string? TotalsJson { get; set; }
}

/// <summary>
/// ops.manifest_revision — escopo T/B. Revisão fechada e imutável: snapshot de recursos, paradas e volumes (sem valores
/// financeiros) e PDF privado gerado após o fechamento. Reabertura marca supersededAt e preserva o conteúdo.
/// </summary>
public sealed class ManifestRevision
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid BranchId { get; set; }
    public Guid ManifestId { get; set; }
    public int Revision { get; set; }
    public string SnapshotJson { get; set; } = "{}";
    public Guid? FileId { get; set; }
    public string? Sha256 { get; set; }
    public DateTimeOffset ClosedAt { get; set; }
    public Guid? ClosedBy { get; set; }
    public DateTimeOffset? SupersededAt { get; set; }
    public string? Reason { get; set; }
}
