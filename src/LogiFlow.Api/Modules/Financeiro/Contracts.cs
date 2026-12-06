using LogiFlow.Api.Infrastructure.Data;

namespace LogiFlow.Api.Modules.Financeiro;

// =====================================================================================================================
// Contratos estáveis do PK-10 para os pacotes vizinhos.
//
//  - IDeliveryOutcomeFeed (PK-09 implementa): desfechos e eventos comissionáveis de entrega, tentativa, devolução e
//    perda de uma encomenda. Torna o frete elegível no modo "completion" (D03: frete elegível no desfecho) e gera as
//    comissões de entrega/tentativa/devolução. Ramo produtivo fechado até o PK-09: sem desfechos, o frete do modo
//    completion fica pendente ("awaiting-outcome") e só as comissões de coleta (PK-04) nascem.
//    O consumidor de outbox "faturamento.sincronizacao" reavalia a encomenda a cada evento "entrega.evento",
//    "devolucao.evento" ou "custodia.movimentada" — o PK-09 só precisa publicar um desses eventos com o agregado da
//    encomenda e expor os desfechos por este contrato.
//  - IBillingEffects (PK-10 implementa, PK-09 consome): efeitos financeiros de M16 (correção/compensação de desfecho)
//    e M19 (cobrança de reentrega/devolução, perda). Rodam na transação e no escopo RLS do chamador.
//  - IFinancialReports (PK-10 implementa, PK-11 consome): linhas dos relatórios "billing" e "commissions"
//    (docs/operacao/relatorios.md) com as colunas, o corte e os filtros normativos.
// =====================================================================================================================

/// <summary>Categoria do desfecho (PK-09). A política de comissão escolhe o evento; o faturamento usa <see cref="Billable"/>.</summary>
public static class OutcomeKinds
{
    public const string Delivered = "delivered";
    public const string Attempt = "attempt";
    public const string Returned = "returned";
    public const string Lost = "lost";
}

/// <summary>
/// Desfecho operacional de uma encomenda (PK-09). <paramref name="SourceId"/> é estável e único por evento (tentativa,
/// devolução confirmada, baixa por perda); repetir o mesmo desfecho não duplica encargos nem comissões.
/// <paramref name="Billable"/>: desfecho faturável parametrizado (entrega concluída ou devolução cobrável).
/// <paramref name="Compensated"/>: o evento foi corrigido/compensado (M16) — os efeitos ainda não faturados são
/// revertidos na próxima sincronização.
/// </summary>
public sealed record DeliveryOutcome(
    Guid SourceId, string Kind, Guid ShipmentId, Guid? CourierId, DateTimeOffset OccurredAt, IReadOnlyList<Guid> VolumeIds, bool Billable,
    bool Compensated = false);

public interface IDeliveryOutcomeFeed
{
    /// <summary>Desfechos da encomenda em ordem de ocorrência. Roda no escopo (RLS) e na transação do DbContext dado.</summary>
    Task<IReadOnlyList<DeliveryOutcome>> ForShipmentAsync(AppDbContext db, Guid tenantId, Guid shipmentId, CancellationToken ct);
}

/// <summary>Ramo fechado até o PK-09: nenhuma encomenda tem desfecho registrado.</summary>
public sealed class ClosedDeliveryOutcomeFeed : IDeliveryOutcomeFeed
{
    public Task<IReadOnlyList<DeliveryOutcome>> ForShipmentAsync(AppDbContext db, Guid tenantId, Guid shipmentId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<DeliveryOutcome>>([]);
}

/// <summary>Dependência financeira que impede compensar um desfecho sem o fluxo de M21/M22 antes (409 DEPENDENCIA_ATIVA).</summary>
public sealed record FinancialDependency(string Type, Guid Id, string Label, string Amount);

/// <summary>Cobrança extra decidida em M19 (reentrega ou devolução): eletiva na decisão, com motivo.</summary>
public sealed record ExtraChargeRequest(Guid ShipmentId, string Kind, Guid SourceId, decimal Amount, DateTimeOffset OccurredAt, string Reason);

public interface IBillingEffects
{
    /// <summary>
    /// M19: registra (ou devolve, se repetida) a cobrança de reentrega/devolução da decisão. Retorna o ID do encargo
    /// (campo chargeId de reverse_case). Valor zero não gera encargo (retorna null).
    /// </summary>
    Task<Guid?> RecordExtraChargeAsync(ExtraChargeRequest request, CancellationToken ct);

    /// <summary>
    /// M16/M19: dependências financeiras de compensar o desfecho <paramref name="outcomeSourceId"/> da encomenda —
    /// encargos já faturados sem crédito aprovado e comissões comprometidas/pagas sem compensação integral.
    /// </summary>
    Task<IReadOnlyList<FinancialDependency>> CompensationDependenciesAsync(Guid shipmentId, Guid outcomeSourceId, CancellationToken ct);

    /// <summary>
    /// M16/M19: reverte os efeitos financeiros ainda não faturados/pagos do desfecho (encargos pendentes/elegíveis e
    /// comissões pendentes/elegíveis, inclusive em rascunho). Com dependência conciliada → 409 DEPENDENCIA_ATIVA com a
    /// lista; nada é alterado. Idempotente.
    /// </summary>
    Task CompensateOutcomeAsync(Guid shipmentId, Guid outcomeSourceId, string reason, CancellationToken ct);
}

// ---------------------------------------------------------------------------------------------------- PK-11

/// <summary>Filtro do relatório "billing": corte pela competência inicial da fatura (periodFrom) em [From, To).</summary>
public sealed record BillingReportFilter(DateOnly From, DateOnly To, string? Status = null, Guid? BranchId = null, Guid? ClientId = null);

/// <summary>Linha "billing" (relatorios.md): number, periodFrom, periodTo, dueDate, billedTotal, balance, status, branchId, clientId.</summary>
public sealed record BillingReportRow(
    string Type, Guid Id, string Number, DateOnly PeriodFrom, DateOnly PeriodTo, DateOnly DueDate, string BilledTotal, string Balance, string Status,
    Guid? BranchId, Guid? ClientId);

/// <summary>Filtro do relatório "commissions": corte pela competência do lançamento em [From, To).</summary>
public sealed record CommissionReportFilter(DateOnly From, DateOnly To, string? Status = null, Guid? BranchId = null, Guid? CourierId = null);

/// <summary>Linha "commissions" (relatorios.md): competence, courierId, eventType, base, amount, status, settlementId?, branchId.</summary>
public sealed record CommissionReportRow(
    string Type, Guid Id, DateOnly Competence, Guid CourierId, string EventType, string Base, string Amount, string Status, Guid? SettlementId,
    Guid BranchId);

public sealed record ReportSlice<T>(IReadOnlyList<T> Rows, long Total);

public interface IFinancialReports
{
    /// <summary>
    /// Relatório "billing" no escopo corrente. No portal do cliente (<paramref name="clientPortal"/>): somente faturas
    /// emitidas/publicadas do próprio cliente e sem branchId/clientId. Ordem: periodFrom, número.
    /// </summary>
    Task<ReportSlice<BillingReportRow>> BillingAsync(BillingReportFilter filter, int offset, int limit, bool clientPortal, CancellationToken ct);

    /// <summary>Relatório "commissions" (somente administrativo, exige comissoes.read). Ordem: competência, ID.</summary>
    Task<ReportSlice<CommissionReportRow>> CommissionsAsync(CommissionReportFilter filter, int offset, int limit, CancellationToken ct);
}
