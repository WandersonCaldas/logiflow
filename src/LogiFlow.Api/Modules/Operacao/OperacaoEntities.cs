using LogiFlow.Api.Infrastructure.Data;

namespace LogiFlow.Api.Modules.Operacao;

// PK-04 · entidades de M09 (coletas), M10 (encomendas e rastreamento), M11 (documentos), o núcleo mínimo de custódia (M12)
// e de reserva de frota (M14) e o relógio inicial de SLA (M20). Configuração EF em OperacaoModel; RLS e grants em
// Sql/security.sql (bloco PK-04). Contatos (nome/telefone/e-mail) são snapshots do pedido e fonte de dados pessoais (M24).

/// <summary>
/// ops.shipment — escopo T/B/C. Pedido do cliente com origem/destino congelados (snapshots), volumes numerados e livro
/// de eventos próprio (<see cref="EventSequence"/>). Filial comercial e cliente são imutáveis (RN-10-04).
/// </summary>
public sealed class Shipment : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public string Ref { get; set; } = "";
    /// <summary>Referência normalizada (maiúsculas, sem espaços duplicados): única por cliente inclusive após cancelamento.</summary>
    public string RefNorm { get; set; } = "";
    /// <summary>Código de rastreio opaco, global e aleatório (sem PII).</summary>
    public string TrackingCode { get; set; } = "";
    /// <summary>Versão do serviço (@org.service_version). No aceite passa a ser a versão vigente do código (snapshot).</summary>
    public Guid ServiceId { get; set; }
    public string OriginName { get; set; } = "";
    public string? OriginPhone { get; set; }
    public string? OriginEmail { get; set; }
    public Address OriginAddress { get; set; } = new();
    public string DestinationName { get; set; } = "";
    public string? DestinationPhone { get; set; }
    public string? DestinationEmail { get; set; }
    public Address DestinationAddress { get; set; } = new();
    public Guid? RecipientId { get; set; }
    public DateTimeOffset? WindowStart { get; set; }
    public DateTimeOffset? WindowEnd { get; set; }
    public string? Notes { get; set; }
    public List<string> ExtraCodes { get; set; } = [];
    public Guid? AreaId { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public DateTimeOffset? DueAt { get; set; }
    /// <summary>ShipmentStatus projetado (RN-10-03).</summary>
    public string TrackingState { get; set; } = ShipmentStates.Requested;
    /// <summary>Último número de evento do pedido (sequência monotônica do livro).</summary>
    public long EventSequence { get; set; }
    /// <summary>Canal de criação: admin, client ou import (PK-06).</summary>
    public string Channel { get; set; } = "admin";
    public DateTimeOffset? CanceledAt { get; set; }
    public string? CancelReason { get; set; }
    /// <summary>FK para billing.quote_snapshot (preço congelado no aceite, PK-05).</summary>
    public Guid? PriceSnapshotId { get; set; }
    /// <summary>Exceção de cobertura aprovada por supervisor (CoverageException).</summary>
    public string? ExceptionReason { get; set; }
    public DateTimeOffset? ExceptionDueAt { get; set; }
    public Guid? ExceptionApprovedBy { get; set; }
    /// <summary>Hash canônico do conteúdo criado/alterado: repetição idempotente pela referência (importação, PK-06).</summary>
    public string InputHash { get; set; } = "";
}

/// <summary>ops.volume — escopo T/B/C. Código opaco e imutável; posição de posse projetada a partir de ops.movement.</summary>
public sealed class Volume : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid ShipmentId { get; set; }
    public int Ordinal { get; set; }
    public string Code { get; set; } = "";
    public decimal WeightKg { get; set; }
    public decimal LengthCm { get; set; }
    public decimal WidthCm { get; set; }
    public decimal HeightCm { get; set; }
    /// <summary>VolumeStatus.</summary>
    public string State { get; set; } = VolumeStates.NoCustody;
    /// <summary>FK composta ao movimento do próprio volume.</summary>
    public Guid? CurrentMovementId { get; set; }
    /// <summary>Holder corrente (projeção do último movimento): kind, id e filial; sem PII.</summary>
    public string HolderKind { get; set; } = HolderKinds.None;
    public Guid? HolderId { get; set; }
    public Guid? HolderBranchId { get; set; }
    public DateTimeOffset? LastMovementAt { get; set; }

    // ---- PK-07 · custódia completa (M12): posição interna, bloqueio de disputa e projeção da posição.
    /// <summary>Posição interna no depósito (triagem); limpa quando o volume deixa o depósito.</summary>
    public string? SortingLabel { get; set; }
    /// <summary>Volume em disputa (avaria, excedente, ausência ou divergência): não se move até tratar (RN-12-02).</summary>
    public bool Blocked { get; set; }
    /// <summary>damaged, unexpected, missing, duplicate ou transfer (motivo estável do bloqueio).</summary>
    public string? BlockReason { get; set; }
    /// <summary>Operação que bloqueou (movimento de recebimento, conciliação ou transferência).</summary>
    public Guid? BlockSourceId { get; set; }
}

/// <summary>ops.shipment_event — escopo T/B/C, append-only. Ordem por occurredAt e desempate pela sequência do pedido.</summary>
public sealed class ShipmentEvent
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid ShipmentId { get; set; }
    public long Sequence { get; set; }
    public string EventType { get; set; } = "";
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public Guid? ActorId { get; set; }
    /// <summary>Resumo interno (summary + changes), sem PII em claro.</summary>
    public string PayloadJson { get; set; } = "{}";
    /// <summary>ClientEventData publicado ao cliente (null = evento interno).</summary>
    public string? PublicJson { get; set; }
    public Guid? SourceId { get; set; }
    /// <summary>Correção referencia o evento original.</summary>
    public Guid? CorrectsId { get; set; }
}

/// <summary>ops.volume_branch_access — escopo T/B/C. Manejo concedido pela transação de movimento (RN-10-04).</summary>
public sealed class VolumeBranchAccess
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid VolumeId { get; set; }
    public Guid ShipmentId { get; set; }
    public bool ActiveHandling { get; set; }
    public DateTimeOffset FirstAt { get; set; }
    public DateTimeOffset LastAt { get; set; }
}

/// <summary>
/// ops.movement — escopo T/B/C, append-only. Núcleo mínimo da custódia (M12): uma linha por transferência lógica de
/// posse de um volume, com holder de origem/destino materializado, sequência por volume e origem (sourceType/sourceId).
/// O PK-07 completa recebimento, triagem, conferência e estorno sobre esta mesma tabela.
/// </summary>
public sealed class Movement
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    /// <summary>Filial onde o movimento ocorreu (destino da posse; ou origem quando o destino não tem filial).</summary>
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid VolumeId { get; set; }
    public Guid ShipmentId { get; set; }
    public long Sequence { get; set; }
    public string FromKind { get; set; } = HolderKinds.None;
    public Guid? FromId { get; set; }
    public Guid? FromBranchId { get; set; }
    public string ToKind { get; set; } = HolderKinds.None;
    public Guid? ToId { get; set; }
    public Guid? ToBranchId { get; set; }
    public string Action { get; set; } = "";
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public Guid? ActorId { get; set; }
    public string SourceType { get; set; } = "";
    public Guid? SourceId { get; set; }
    public Guid? ReversesId { get; set; }
    public string? Reason { get; set; }
    public Guid? EvidenceId { get; set; }
    // ---- PK-07 · Holder.locationLabel de origem e destino (posição interna de triagem; sem PII).
    public string? FromLabel { get; set; }
    public string? ToLabel { get; set; }
}

/// <summary>ops.pickup — escopo T/B/C. Solicitação de coleta (M09).</summary>
public sealed class Pickup : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public string Ref { get; set; } = "";
    public string RefNorm { get; set; } = "";
    public Guid ServiceId { get; set; }
    public string OriginName { get; set; } = "";
    public string? OriginPhone { get; set; }
    public string? OriginEmail { get; set; }
    public Address OriginAddress { get; set; } = new();
    public DateTimeOffset WindowStart { get; set; }
    public DateTimeOffset WindowEnd { get; set; }
    public int ExpectedVolumes { get; set; }
    public string? Notes { get; set; }
    public Guid? CourierId { get; set; }
    public Guid? VehicleId { get; set; }
    /// <summary>PickupStatus.</summary>
    public string Status { get; set; } = PickupStates.Requested;
    public string Channel { get; set; } = "admin";
    public DateTimeOffset? AcceptedAt { get; set; }
    public DateTimeOffset? CollectedAt { get; set; }
    public int? CollectedVolumes { get; set; }
    public string? DiscrepancyReason { get; set; }
    public string? FailureReasonCode { get; set; }
    public DateTimeOffset? FailedAt { get; set; }
    public DateTimeOffset? CanceledAt { get; set; }
    public string? CancelReason { get; set; }
    public string? ExceptionReason { get; set; }
    public DateTimeOffset? ExceptionDueAt { get; set; }
    public Guid? ExceptionApprovedBy { get; set; }
    /// <summary>MoneyPart[] somente quando a coleta tem cobrança própria (avulsa ou explícita).</summary>
    public string? ChargeJson { get; set; }
    /// <summary>Origem do preço no aceite: included, tariff ou explicit.</summary>
    public string? PriceSource { get; set; }
    public Guid? TariffId { get; set; }
    public int? TariffRevision { get; set; }
    public long EventSequence { get; set; }
}

/// <summary>ops.pickup_shipment — escopo T/B/C. Vínculo coleta × encomenda; no máximo um ativo por encomenda.</summary>
public sealed class PickupShipment
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid PickupId { get; set; }
    public Guid ShipmentId { get; set; }
    public bool Active { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
}

/// <summary>ops.pickup_event — escopo T/B/C, append-only. Mesma forma do evento de encomenda (EventView).</summary>
public sealed class PickupEvent
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid PickupId { get; set; }
    public long Sequence { get; set; }
    public string EventType { get; set; } = "";
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public Guid? ActorId { get; set; }
    public string PayloadJson { get; set; } = "{}";
    public string? PublicJson { get; set; }
    public Guid? SourceId { get; set; }
}

/// <summary>
/// ops.route_reservation — escopo T/B (C para volume/coleta). Índice comum de reserva de frota (M14): intervalo
/// semiaberto por recurso, com exclusion constraint para courier/vehicle ativos e UQ parcial para volume/coleta ativa.
/// Exatamente um originador: rota (PK-08) ou coleta (atribuição manual do PK-04).
/// </summary>
public sealed class RouteReservation
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid BranchId { get; set; }
    public Guid? ClientId { get; set; }
    public Guid? RouteId { get; set; }
    public Guid? PickupId { get; set; }
    /// <summary>courier/vehicle/volume/pickup.</summary>
    public string ResourceKind { get; set; } = "";
    public Guid ResourceId { get; set; }
    public DateTimeOffset RangeStart { get; set; }
    public DateTimeOffset RangeEnd { get; set; }
    public bool Active { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
    public string? ReleaseReason { get; set; }
}

/// <summary>
/// sla.clock — escopo T/B/C. Relógio transacional iniciado no aceite (encomenda ou coleta), com a política e o calendário
/// vigentes fixados. Pausas e projeções (at-risk/overdue) ficam para o PK-11.
/// </summary>
public sealed class SlaClock : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid? ShipmentId { get; set; }
    public Guid? PickupId { get; set; }
    public Guid PolicyId { get; set; }
    public int PolicyRevision { get; set; }
    public Guid CalendarId { get; set; }
    public DateTimeOffset StartsAt { get; set; }
    public DateTimeOffset OriginalDueAt { get; set; }
    public DateTimeOffset EffectiveDueAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset? CanceledAt { get; set; }
    public string Timezone { get; set; } = "America/Sao_Paulo";
    /// <summary>active, completed, canceled (paused no PK-11).</summary>
    public string Status { get; set; } = "active";
    /// <summary>Origem do prazo: policy (política), window (janela da coleta) ou exception (exceção de cobertura).</summary>
    public string DueSource { get; set; } = "policy";
    // ---- PK-11 · pausas, alerta e medição (sla.pause e projeções at-risk/overdue)
    /// <summary>Instante a partir do qual o relógio ativo fica "em risco" (faltam até alertMinutes elegíveis para o prazo efetivo).</summary>
    public DateTimeOffset? RiskAt { get; set; }
    /// <summary>Alerta de risco já publicado para o prazo efetivo corrente (zerado quando o prazo efetivo muda).</summary>
    public DateTimeOffset? AlertedAt { get; set; }
    /// <summary>Minutos elegíveis congelados por pausas encerradas (prazo efetivo = original + congelado).</summary>
    public int PausedMinutes { get; set; }
    // ---- fim PK-11
}

/// <summary>
/// io.operational_document — escopo T/B/C. Minuta (por encomenda) ou etiqueta (por volume) versionada; PDF imutável com
/// hash em io.file_asset. Somente uma revisão ativa por documento lógico e formato.
/// </summary>
public sealed class OperationalDocument : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid ShipmentId { get; set; }
    public Guid? VolumeId { get; set; }
    public Guid? FileId { get; set; }
    /// <summary>waybill/label.</summary>
    public string Kind { get; set; } = "";
    /// <summary>a4/label100x150.</summary>
    public string Format { get; set; } = "";
    public string Number { get; set; } = "";
    public int Revision { get; set; }
    /// <summary>pending/active/superseded/canceled/failed.</summary>
    public string Status { get; set; } = "pending";
    public string TemplateVersion { get; set; } = "";
    public string? Reason { get; set; }
    public string? Sha256 { get; set; }
    public Guid? JobId { get; set; }
    public DateTimeOffset? IssuedAt { get; set; }
}
