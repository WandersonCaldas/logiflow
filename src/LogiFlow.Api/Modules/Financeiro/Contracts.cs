using LogiFlow.Api.Infrastructure.Data;

namespace LogiFlow.Api.Modules.Financeiro;

// =====================================================================================================================
// Contratos estáveis do PK-10 para os pacotes vizinhos.
//
//  - PK-09 (integrado): os desfechos de M16/M19 chegam pelos eventos "execucao.*" (consumidor de outbox
//    "faturamento.sincronizacao") e são lidos das tabelas de execução por ExecutionOutcomeFeed (IDeliveryOutcomeFeed,
//    mantido como costura testável). D03: no modo "completion" o frete fica elegível no primeiro desfecho faturável
//    (entrega ou devolução confirmada). Cobranças extras de reentrega/devolução (M19) nascem da decisão do caso de
//    reversa (ReverseCase.ExtraCharge) e preenchem ReverseCase.ChargeId. O PK-09 consulta IExecutionFinancialGuard
//    (implementado aqui por ExecutionFinancialGuard) antes de compensar desfechos com efeitos já conciliados.
//  - IFinancialReports (PK-10 implementa, PK-11 consome): linhas dos relatórios "billing" e "commissions"
//    (docs/operacao/relatorios.md) com as colunas, o corte e os filtros normativos. Contrato estável.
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

/// <summary>Dependência financeira que impede compensar um desfecho sem o fluxo de M21/M22 antes (409 DEPENDENCIA_ATIVA).</summary>
public sealed record FinancialDependency(string Type, Guid Id, string Label, string Amount);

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
