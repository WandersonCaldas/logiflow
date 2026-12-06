using LogiFlow.Api.Infrastructure.Data;

namespace LogiFlow.Api.Modules.Custodia;

// PK-07 · entidades de M12 (conciliação física) e M13 (expedição e transferências). Posse, movimentos e projeção do
// volume ficam em ops.volume/ops.movement (PK-04, completados aqui). Configuração EF em CustodiaModel; RLS e grants em
// Sql/security.sql (bloco PK-07). Nenhuma tabela guarda dado pessoal: custodiantes são referências (depósito,
// entregador, transferência) e responsáveis são vínculos (@iam.membership).

/// <summary>ops.reconciliation — escopo T/B. Sessão de conferência física de um depósito (esperado × lido).</summary>
public sealed class Reconciliation : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid DepotId { get; set; }
    /// <summary>open (há divergência sem tratativa) ou resolved.</summary>
    public string Status { get; set; } = ReconciliationStates.Open;
    public DateTimeOffset OccurredAt { get; set; }
    public Guid ActorId { get; set; }
    /// <summary>Motivo da tratativa (EP-12-08).</summary>
    public string? Reason { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    /// <summary>Quantidade de códigos lidos que não correspondem a volume visível (sem reter o código em log).</summary>
    public int UnknownCount { get; set; }
}

/// <summary>ops.reconciliation_item — escopo T/B (C quando há volume). Um resultado por volume/código e sua tratativa.</summary>
public sealed class ReconciliationItem
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid BranchId { get; set; }
    public Guid? ClientId { get; set; }
    public Guid ReconciliationId { get; set; }
    public Guid? VolumeId { get; set; }
    public string? ScannedCode { get; set; }
    /// <summary>ok, missing, unexpected, duplicate ou damaged.</summary>
    public string Result { get; set; } = "";
    /// <summary>Decisão da tratativa (ReconciliationResolution.decision) e nota.</summary>
    public string? Decision { get; set; }
    public string? Resolution { get; set; }
    public Guid? EvidenceId { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public Guid? ResolvedBy { get; set; }
}

/// <summary>
/// ops.dispatch — escopo T/B. Conferência de saída de um romaneio fechado (M13). O snapshot dos volumes esperados é
/// fixado na abertura (revisão do romaneio); leituras só retêm volumes reconhecidos e a contagem de desconhecidos.
/// </summary>
public sealed class Dispatch : TenantEntity
{
    public Guid BranchId { get; set; }
    /// <summary>@ops.manifest (FK acrescentada com o PK-08).</summary>
    public Guid ManifestId { get; set; }
    public string ManifestNumber { get; set; } = "";
    public int ManifestRevision { get; set; }
    public Guid RouteId { get; set; }
    public Guid DepotId { get; set; }
    public Guid CourierId { get; set; }
    public Guid VehicleId { get; set; }
    /// <summary>open, checked, released ou canceled.</summary>
    public string Status { get; set; } = DispatchStates.Open;
    /// <summary>Snapshot dos volumes esperados (DispatchExpected[] em JSON).</summary>
    public string ExpectedJson { get; set; } = "[]";
    public int ExpectedCount { get; set; }
    public List<Guid> ScannedVolumeIds { get; set; } = [];
    public List<Guid> DamagedVolumeIds { get; set; } = [];
    /// <summary>Divergências da última conferência ({code?, reason, count}[] em JSON).</summary>
    public string DiscrepancyJson { get; set; } = "[]";
    public DateTimeOffset? CheckedAt { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
    public DateTimeOffset? CanceledAt { get; set; }
    public string? Reason { get; set; }
}

/// <summary>ops.transfer — escopo T/B bilateral. Transferência de volumes entre depósitos de filiais (M13).</summary>
public sealed class Transfer : TenantEntity
{
    public Guid FromBranchId { get; set; }
    public Guid ToBranchId { get; set; }
    public Guid FromDepotId { get; set; }
    public Guid ToDepotId { get; set; }
    public Guid ResponsibleId { get; set; }
    /// <summary>TransferStatus.</summary>
    public string Status { get; set; } = TransferStates.Prepared;
    public DateTimeOffset? SentAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public DateTimeOffset? CanceledAt { get; set; }
    public string? Reason { get; set; }
    /// <summary>TRF-{filial origem}-{ano}-{seq}.</summary>
    public string Number { get; set; } = "";
    /// <summary>Relação A4 ancorada ao snapshot de embarque.</summary>
    public Guid? FileId { get; set; }
}

/// <summary>ops.transfer_volume — escopo T/B bilateral/C. Item da relação com reserva exclusiva enquanto ativo.</summary>
public sealed class TransferVolume
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid FromBranchId { get; set; }
    public Guid ToBranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid TransferId { get; set; }
    public Guid VolumeId { get; set; }
    public Guid ShipmentId { get; set; }
    /// <summary>Código opaco do volume (sem PII), para a ponta que ainda não tem manejo do volume.</summary>
    public string Code { get; set; } = "";
    /// <summary>planned, in-transit, received ou resolved.</summary>
    public string Status { get; set; } = TransferVolumeStates.Planned;
    /// <summary>Reserva exclusiva: verdadeiro enquanto a transferência está preparada/em trânsito e o item pendente.</summary>
    public bool Active { get; set; } = true;
    public DateTimeOffset? ShippedAt { get; set; }
    public DateTimeOffset? ReceivedAt { get; set; }
    public string? Resolution { get; set; }
    public Guid? ResolvedBy { get; set; }
}
