using LogiFlow.Api.Infrastructure.Http;

namespace LogiFlow.Api.Modules.Indicadores;

// =====================================================================================================================
// Contrato de leitura financeira do PK-11 para o PK-10 (relatorios.md · billing e commissions).
//
// O PK-10 registra uma implementação de IFinancialReportReader que devolve IQueryable<ReportRecord> sobre as próprias
// projeções (faturas emitidas e lançamentos de comissão), já no escopo RLS da unidade de trabalho corrente:
//   billing     → Id = fatura, At = início da competência (período inicial), Number, PeriodFrom, PeriodTo, DueDate,
//                 BilledTotal, Balance, Status (InvoiceStatus), BranchId, ClientId. No portal do cliente só faturas
//                 emitidas/publicadas do próprio cliente (CA/CF · faturamento.read-client).
//   commissions → Id = lançamento, At = competência, Competence, CourierId, EventType, Base, Amount, Status
//                 (CommissionStatus), SettlementId, BranchId. Somente administrativo (comissoes.read).
// Recorte de datas, filtros (status/branchId/clientId/courierId), paginação, exportação CSV/XLSX, limite de 100 mil
// linhas e mascaramento ficam no PK-11 (ReportSource): o leitor só aplica a semântica financeira de cada linha.
// Enquanto o PK-10 não registrar o leitor, o ramo produtivo fica fechado (ClosedFinancialReportReader → 422).
// =====================================================================================================================

/// <summary>Critério já validado pelo PK-11 (datas locais convertidas por filial pelo chamador).</summary>
public sealed record FinancialCriteria(bool ClientPortal, Guid? ClientId, Guid? BranchId, string? Status, Guid? CourierId);

public interface IFinancialReportReader
{
    /// <summary>Leitor ativo (false enquanto o PK-10 não estiver integrado).</summary>
    bool Available { get; }

    /// <summary>Faturas (billing) visíveis no escopo corrente; o PK-11 aplica recorte por <c>At</c> e filial.</summary>
    IQueryable<ReportRecord> Invoices(FinancialCriteria criteria);

    /// <summary>Lançamentos de comissão (commissions) visíveis no escopo corrente.</summary>
    IQueryable<ReportRecord> Commissions(FinancialCriteria criteria);
}

/// <summary>Ramo produtivo fechado até o PK-10: relatórios financeiros indisponíveis, sem dados nem estimativas.</summary>
public sealed class ClosedFinancialReportReader : IFinancialReportReader
{
    public bool Available => false;

    public IQueryable<ReportRecord> Invoices(FinancialCriteria criteria) => throw Unavailable();

    public IQueryable<ReportRecord> Commissions(FinancialCriteria criteria) => throw Unavailable();

    public static ProblemException Unavailable() =>
        Errors.Rule("Relatórios financeiros ficam disponíveis quando o módulo de faturamento e comissões estiver ativo.");
}
