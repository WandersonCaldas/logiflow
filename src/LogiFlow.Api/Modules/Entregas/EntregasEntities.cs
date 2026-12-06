using LogiFlow.Api.Infrastructure.Data;

namespace LogiFlow.Api.Modules.Entregas;

// PK-09 · entidades de M16 (entregas e tentativas), M17 (ocorrências e correções de endereço), M18 (comprovantes) e M19
// (reentregas, devoluções e perdas). Configuração EF em EntregasModel; RLS e grants em Sql/security.sql (bloco PK-09).
// Recebedor e anexos do comprovante são dado pessoal (M24): fonte em EntregasPrivacy e retenção das imagens (D04).

/// <summary>
/// ops.delivery_attempt — escopo T/B/C. Tentativa por encomenda e janela efetivamente tentada (RN-16-02): sucesso,
/// insucesso ou reversão (compensação de um resultado anterior, <see cref="ReversesId"/>). Número sequencial por
/// encomenda (UQ shipment + attemptNo). Linha imutável após gravada, salvo a marca de compensação.
/// </summary>
public sealed class DeliveryAttempt : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid ShipmentId { get; set; }
    /// <summary>Parada do romaneio em execução (PK-08); nulo na entrega direta autorizada.</summary>
    public Guid? StopId { get; set; }
    public Guid? ManifestId { get; set; }
    public Guid CourierId { get; set; }
    public int AttemptNo { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    /// <summary>success, failure ou reversal.</summary>
    public string Outcome { get; set; } = AttemptOutcomes.Success;
    public string? ReasonCode { get; set; }
    public int? ReasonRevision { get; set; }
    public string? Notes { get; set; }
    public Guid? ProofId { get; set; }
    public List<Guid> EvidenceIds { get; set; } = [];
    public Guid? ReversesId { get; set; }
    /// <summary>Entrega direta (fora de romaneio) por supervisor, com transferência registrada no mesmo comando.</summary>
    public bool Direct { get; set; }
    public string? DirectReason { get; set; }
    public Guid? DirectDepotId { get; set; }
    /// <summary>Ocorrência aberta ou atualizada pelo insucesso.</summary>
    public Guid? IncidentId { get; set; }
    /// <summary>Tratativa reversa (reentrega) atendida por esta tentativa.</summary>
    public Guid? ReverseCaseId { get; set; }
}

/// <summary>
/// ops.attempt_volume — escopo T/B/C. IDs exatos dos volumes da tentativa, movimento de posse gerado (sucesso) e
/// compensação única por resultado e volume (<see cref="ReversesAttemptVolumeId"/>). <see cref="Active"/> = resultado
/// vigente (falso depois de compensado e nas linhas de reversão). Uma execução por volume e parada.
/// </summary>
public sealed class AttemptVolume
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid AttemptId { get; set; }
    public Guid ShipmentId { get; set; }
    public Guid VolumeId { get; set; }
    public Guid? StopId { get; set; }
    public string Outcome { get; set; } = AttemptOutcomes.Success;
    public Guid? MovementId { get; set; }
    public Guid? ReversesAttemptVolumeId { get; set; }
    public bool Active { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// ops.incident — escopo T/B/C. Ocorrência com motivo do catálogo (snapshot de rótulo, severidade e categoria), uma
/// ativa por causa lógica e conjunto canônico de volumes (<see cref="VolumeKey"/>). Publicação é marca independente da
/// fase; eventos sucessivos ficam no livro da encomenda (sourceId = incidente).
/// </summary>
public sealed class Incident : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid ShipmentId { get; set; }
    public string ReasonCode { get; set; } = "";
    public int ReasonRevision { get; set; }
    public string Category { get; set; } = "";
    public string Label { get; set; } = "";
    public string? PublicLabel { get; set; }
    public List<Guid> VolumeIds { get; set; } = [];
    /// <summary>IDs ordenados e concatenados (UQ parcial da ocorrência ativa).</summary>
    public string VolumeKey { get; set; } = "";
    public Guid? AssigneeId { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public int Severity { get; set; }
    /// <summary>IncidentStatus.</summary>
    public string Status { get; set; } = IncidentStates.Open;
    public string? PublicMessage { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    /// <summary>Última nota interna (o histórico fica no livro da encomenda).</summary>
    public string? Notes { get; set; }
    public List<Guid> EvidenceIds { get; set; } = [];
    public string? Resolution { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public Guid? SourceAttemptId { get; set; }
}

/// <summary>
/// ops.address_correction — escopo T/B/C. Correção congela endereço anterior e proposto (RN-17-03); uma pendente por
/// encomenda; decisões preservadas. Ajuste financeiro em documento próprio (PK-10).
/// </summary>
public sealed class AddressCorrection : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid ShipmentId { get; set; }
    public Guid IncidentId { get; set; }
    public Address OldAddress { get; set; } = new();
    public Address ProposedAddress { get; set; } = new();
    /// <summary>pending, approved ou rejected.</summary>
    public string Status { get; set; } = CorrectionStates.Pending;
    public Guid RequesterId { get; set; }
    /// <summary>admin ou client.</summary>
    public string Channel { get; set; } = "admin";
    public Guid? ApproverId { get; set; }
    public string Reason { get; set; } = "";
    public string? DecisionReason { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public bool RepriceAcknowledged { get; set; }
    /// <summary>Chaves derivadas do contato do destinatário (M24).</summary>
    public List<string> ContactKeys { get; set; } = [];
}

/// <summary>
/// ops.proof — escopo T/B/C. Comprovante versionado por encomenda e tipo (revision), sem sobrescrever (RN-18-02):
/// rascunho → validado → vinculado (tentativa de sucesso ou devolução) → publicado; invalidado por motivo, compensação
/// ou substituição coordenada. Documento de identidade completo não é coletado.
/// </summary>
public sealed class Proof : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid ShipmentId { get; set; }
    /// <summary>delivery ou return.</summary>
    public string Kind { get; set; } = ProofKinds.Delivery;
    public int Revision { get; set; }
    public string ReceiverName { get; set; } = "";
    public string Relation { get; set; } = "";
    /// <summary>manual, photo, signature ou document.</summary>
    public string Method { get; set; } = ProofMethods.Manual;
    public DateTimeOffset OccurredAt { get; set; }
    public string? InternalNotes { get; set; }
    /// <summary>ProofStatus.</summary>
    public string Status { get; set; } = ProofStates.Draft;
    public DateTimeOffset? ValidatedAt { get; set; }
    public Guid? ValidatedBy { get; set; }
    public DateTimeOffset? LinkedAt { get; set; }
    /// <summary>Tentativa de sucesso vinculada (M16).</summary>
    public Guid? AttemptId { get; set; }
    /// <summary>Tratativa de devolução vinculada (M19).</summary>
    public Guid? CaseId { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public DateTimeOffset? InvalidatedAt { get; set; }
    public string? InvalidationReason { get; set; }
    public Guid? SupersedesId { get; set; }
    public Guid? SupersededById { get; set; }
    /// <summary>Arquivos removidos por retenção ou anonimização (metadados mínimos preservados).</summary>
    public DateTimeOffset? FilesRemovedAt { get; set; }
    /// <summary>Chaves derivadas do contato do destinatário (M24), para localizar o titular após anonimização do pedido.</summary>
    public List<string> ContactKeys { get; set; } = [];
}

/// <summary>ops.proof_file — escopo T/B/C. Arquivo do M23 (finalidade proof) vinculado; hash e horário retidos (RN-18-01).</summary>
public sealed class ProofFile
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid ProofId { get; set; }
    public Guid FileId { get; set; }
    /// <summary>photo, signature ou document.</summary>
    public string AttachmentKind { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long SizeBytes { get; set; }
    public string Mime { get; set; } = "";
    public DateTimeOffset FileCreatedAt { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
}

/// <summary>
/// ops.reverse_case — escopo T/B/C. Tratativa reversa: reentrega (mesma encomenda, mesmos volumes pendentes), devolução
/// ao remetente/destino autorizado ou perda (proposta + aprovação por outro supervisor). Cobrança e ampliação de
/// tentativas decididas pela supervisão; efeito financeiro publicado para o PK-10 (sem faturar aqui).
/// </summary>
public sealed class ReverseCase : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid ShipmentId { get; set; }
    /// <summary>redelivery, return ou loss.</summary>
    public string Kind { get; set; } = ReverseKinds.Redelivery;
    /// <summary>ReverseStatus.</summary>
    public string Status { get; set; } = ReverseStates.Requested;
    public DateTimeOffset? WindowStart { get; set; }
    public DateTimeOffset? WindowEnd { get; set; }
    public string? DestinationName { get; set; }
    public string? DestinationPhone { get; set; }
    public string? DestinationEmail { get; set; }
    public Address? DestinationAddress { get; set; }
    public string Reason { get; set; } = "";
    /// <summary>admin ou client.</summary>
    public string Channel { get; set; } = "admin";
    public Guid RequestedBy { get; set; }
    /// <summary>Evento anterior (tentativa sem sucesso) ao qual a reentrega se vincula.</summary>
    public Guid? SourceAttemptId { get; set; }
    public string? DecisionReason { get; set; }
    public Guid? DecisionBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public decimal? ExtraCharge { get; set; }
    /// <summary>Lançamento financeiro (PK-10); nulo até o consumo do evento.</summary>
    public Guid? ChargeId { get; set; }
    public int? AttemptsGranted { get; set; }
    public Guid? LossProposedBy { get; set; }
    public DateTimeOffset? LossProposedAt { get; set; }
    public string? LossReason { get; set; }
    public List<Guid> LossVolumeIds { get; set; } = [];
    public Guid? EvidenceId { get; set; }
    public Guid? LossApprovedBy { get; set; }
    public DateTimeOffset? CanceledAt { get; set; }
    public string? CancelReason { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

/// <summary>
/// ops.reverse_volume — escopo T/B/C. Volume da tratativa; uma tratativa ativa por volume (UQ parcial). Estado
/// pending/scheduled/delivered/returned/lost/released; comprovante e movimento do desfecho.
/// </summary>
public sealed class ReverseVolume
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid CaseId { get; set; }
    public Guid ShipmentId { get; set; }
    public Guid VolumeId { get; set; }
    public bool Active { get; set; } = true;
    public string State { get; set; } = ReverseVolumeStates.Pending;
    public DateTimeOffset? ResolvedAt { get; set; }
    public Guid? ProofId { get; set; }
    public Guid? MovementId { get; set; }
}
