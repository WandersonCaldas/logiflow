namespace LogiFlow.Api.Modules.Entregas;

// =====================================================================================================================
// Contratos congelados do PK-09 para os pacotes seguintes. Leituras rodam no escopo RLS da unidade de trabalho corrente
// (requisição ou rotina de sistema do tenant); eventos são gravados na outbox (M23) no mesmo commit do efeito.
//
//  - PK-10 (financeiro): os efeitos financeiros de entrega, reentrega, devolução e perda são do PK-10. O PK-09 não fatura:
//    publica os eventos estáveis de ExecutionEvents (payload v1 abaixo, sem PII) e consulta IExecutionFinancialGuard
//    antes de compensar entrega/devolução (RN-16-03: efeito já faturado/baixado exige fluxo do M21/M22 antes). Sem
//    implementação registrada o ramo fica fechado (nenhum bloqueio financeiro). ReverseCase.ChargeId fica nulo até o
//    PK-10 registrar o lançamento correspondente.
//  - PK-11 (indicadores): IExecutionReader devolve as projeções de execução congeladas (ExecutionAttempt e
//    ExecutionShipmentOutcome) com tentativas, desfechos e horários; os mesmos fatos chegam por evento.
//
// Eventos (aggregateType/aggregateId, data — todos os valores são texto; datas ISO 8601 UTC):
//   execucao.tentativa   delivery_attempt/attemptId — shipmentId, trackingCode, attemptNo, outcome (success|failure|
//                        reversal), occurredAt, courierId, stopId?, manifestId?, reasonCode?, volumes, reversesId?, direct
//   execucao.encerramento shipment/shipmentId — outcome (delivered|returned|lost|mixed), onTimeEligible (true só para
//                        entrega integral), closedAt, delivered, returned, lost, dueAt
//   execucao.reversa     reverse_case/caseId — kind (redelivery|return|loss), status, decision?, extraCharge? (money),
//                        attemptsGranted?, windowStart?, windowEnd?, volumes
//   execucao.devolucao   reverse_case/caseId — action (confirmed|compensated), volumes, occurredAt, proofId?
//   execucao.perda       reverse_case/caseId — stage (proposed|approved), volumes, occurredAt
// =====================================================================================================================

/// <summary>Tipos de evento estáveis da execução (outbox).</summary>
public static class ExecutionEvents
{
    public const string Attempt = "execucao.tentativa";
    public const string ShipmentClosed = "execucao.encerramento";
    public const string Reverse = "execucao.reversa";
    public const string Return = "execucao.devolucao";
    public const string Loss = "execucao.perda";
}

/// <summary>Dependência financeira que impede compensar o desfecho (fatura emitida, comissão paga...).</summary>
public sealed record FinancialBlocker(string Kind, Guid? Id, string Label);

/// <summary>Ponto de extensão do PK-10: efeitos financeiros reconciliados que exigem ajuste antes da compensação.</summary>
public interface IExecutionFinancialGuard
{
    Task<IReadOnlyList<FinancialBlocker>> BlockersAsync(Guid shipmentId, IReadOnlyCollection<Guid> volumeIds, CancellationToken ct);
}

/// <summary>Ramo fechado até o PK-10: nenhuma dependência financeira reportada.</summary>
public sealed class NoFinancialGuard : IExecutionFinancialGuard
{
    public Task<IReadOnlyList<FinancialBlocker>> BlockersAsync(Guid shipmentId, IReadOnlyCollection<Guid> volumeIds, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<FinancialBlocker>>([]);
}

/// <summary>Tentativa (projeção congelada para o PK-11). Compensated = algum volume compensado depois.</summary>
public sealed record ExecutionAttempt(
    Guid AttemptId, Guid ShipmentId, Guid BranchId, Guid ClientId, int AttemptNo, string Outcome, DateTimeOffset OccurredAt, DateTimeOffset RecordedAt,
    Guid CourierId, Guid? StopId, Guid? ManifestId, string? ReasonCode, int Volumes, bool Direct, Guid? ReversesId, bool Compensated);

/// <summary>
/// Desfecho da encomenda (projeção congelada para o PK-11): contagens por estado dos volumes, tentativas vigentes,
/// primeiro e último horário de tentativa, horário de encerramento (todos terminais) e elegibilidade à pontualidade.
/// </summary>
public sealed record ExecutionShipmentOutcome(
    Guid ShipmentId, Guid BranchId, Guid ClientId, string TrackingState, int Volumes, int Delivered, int Returned, int Lost, int Pending,
    int Attempts, int FailedAttempts, DateTimeOffset? FirstAttemptAt, DateTimeOffset? LastAttemptAt, DateTimeOffset? DueAt, DateTimeOffset? ClosedAt,
    string? Outcome, bool OnTimeEligible, bool? OnTime);

public interface IExecutionReader
{
    /// <summary>Tentativas com ocorrido em [from, to), opcionalmente por filial (até 5.000 linhas por chamada).</summary>
    Task<IReadOnlyList<ExecutionAttempt>> AttemptsAsync(DateTimeOffset from, DateTimeOffset to, Guid? branchId, CancellationToken ct);

    /// <summary>Desfecho por encomenda (somente as visíveis no escopo).</summary>
    Task<IReadOnlyList<ExecutionShipmentOutcome>> OutcomesAsync(IReadOnlyCollection<Guid> shipmentIds, CancellationToken ct);
}
