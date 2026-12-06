namespace LogiFlow.Api.Modules.Roteirizacao;

// =====================================================================================================================
// Contratos congelados do PK-08 para os pacotes seguintes. Todos rodam na transação e no escopo RLS da unidade de
// trabalho corrente; nenhum método confirma a transação (o comando dono faz o commit junto com o próprio efeito).
//
//  - IManifestRelease (PK-07 expedição): RN-15-02/RN-13-01. O romaneio FECHADO é o autorizador da conferência. A
//    expedição lê o snapshot da revisão corrente (volumes esperados, entregador, veículo e depósito de início) e, na
//    liberação, chama ActivateAsync na MESMA transação em que move a posse depósito → entregador de todos os volumes.
//    ActivateAsync confere estado (closed) e revisão (a conferida precisa ser a corrente; reabertura invalida) e muda
//    romaneio → executing e rota → executing. Romaneio só com coletas tem Volumes vazio (carga inicial zero validada).
//    Reabertura (EP-15-06) e despublicação (EP-14-06) chamam IManifestDispatchHooks.InvalidateOpenAsync antes de mudar o
//    estado: o PK-07 registra a implementação e cancela as expedições abertas do romaneio. Sem implementação registrada
//    o ramo fica fechado (nenhuma expedição existe).
//  - IRouteExecution (PK-09 entregas): projeções da execução (romaneio em execução, paradas, volumes e a parada ativa de
//    uma encomenda, para DeliveryView.manifestId/courierId/stopId) e o registro do desfecho da parada. O encerramento
//    (EP-15-08) exige desfecho em todas as paradas; enquanto o PK-09 não registra desfechos, o encerramento deriva o da
//    coleta (collected → executed, failed → failed) e o da entrega pela posse dos volumes (todos entregues → executed;
//    nenhum com o entregador e algum não entregue → failed). Retorno ao depósito é executado no encerramento.
// =====================================================================================================================

/// <summary>Volume esperado na conferência de saída.</summary>
public sealed record ManifestDispatchVolume(Guid VolumeId, Guid ShipmentId, Guid ClientId, string Code, Guid StopId, int StopOrdinal);

/// <summary>Snapshot do romaneio fechado para a expedição (PK-07).</summary>
public sealed record ManifestDispatchSnapshot(
    Guid ManifestId, string Number, int Revision, long Version, string Status, Guid RouteId, Guid BranchId, Guid StartDepotId, Guid EndDepotId,
    Guid CourierId, Guid VehicleId, DateTimeOffset WindowStart, DateTimeOffset WindowEnd, IReadOnlyList<ManifestDispatchVolume> Volumes,
    bool PickupOnly);

public interface IManifestRelease
{
    /// <summary>Romaneio fechado visível no escopo (404 fora dele; 409 ESTADO_INVALIDO se não estiver fechado).</summary>
    Task<ManifestDispatchSnapshot> GetForDispatchAsync(Guid manifestId, CancellationToken ct);

    /// <summary>
    /// Liberação (M13 ativa o romaneio na saída): closed + revisão corrente → executing; rota → executing. Revisão
    /// diferente → 409 ESTADO_INVALIDO (romaneio reaberto/regenerado). Grava auditoria; não confirma a transação.
    /// </summary>
    Task ActivateAsync(Guid manifestId, int revision, DateTimeOffset occurredAt, Guid? dispatchId, CancellationToken ct);
}

/// <summary>Ponto de extensão do PK-07: invalida expedições abertas do romaneio (reabertura/despublicação).</summary>
public interface IManifestDispatchHooks
{
    Task<int> InvalidateOpenAsync(Guid manifestId, string reason, CancellationToken ct);
}

/// <summary>Parada em execução (PK-09).</summary>
public sealed record ExecutionStop(
    Guid StopId, Guid RouteId, Guid ManifestId, int Ordinal, string Kind, Guid TargetId, string Status, DateTimeOffset WindowStart,
    DateTimeOffset WindowEnd, DateTimeOffset Eta, IReadOnlyList<Guid> VolumeIds);

/// <summary>Romaneio com suas paradas (PK-09).</summary>
public sealed record ExecutionManifest(
    Guid ManifestId, string Number, int Revision, string Status, Guid RouteId, Guid BranchId, Guid CourierId, Guid VehicleId,
    IReadOnlyList<ExecutionStop> Stops);

public interface IRouteExecution
{
    /// <summary>Romaneio (qualquer estado) visível no escopo, ou null.</summary>
    Task<ExecutionManifest?> ForManifestAsync(Guid manifestId, CancellationToken ct);

    /// <summary>Parada de entrega da encomenda num romaneio em execução (DeliveryView), ou null.</summary>
    Task<ExecutionStop?> ActiveStopForShipmentAsync(Guid shipmentId, CancellationToken ct);

    /// <summary>
    /// Registra o desfecho (executed/failed) de uma parada de romaneio em execução; repetir o mesmo desfecho é idempotente,
    /// trocar o desfecho → 409 ESTADO_INVALIDO. Não confirma a transação.
    /// </summary>
    Task RecordStopOutcomeAsync(Guid stopId, string outcome, DateTimeOffset occurredAt, CancellationToken ct);
}
