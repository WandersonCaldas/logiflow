using System.Globalization;
using LogiFlow.Api.Modules.Financeiro;

namespace LogiFlow.Api.Modules.Indicadores;

/// <summary>
/// Adaptador dos relatórios financeiros do PK-10 (<see cref="IFinancialReports"/>, contrato estável em
/// Modules/Financeiro/Contracts.cs) para o catálogo do PK-11. O PK-10 aplica a semântica e o escopo financeiros (RLS,
/// filiais do vínculo, só faturas emitidas do próprio cliente no portal) e o corte por competência (datas sem fuso,
/// [from, to)); o PK-11 valida grants e filtros da família, pagina, exporta (CSV/XLSX, limite de 100 mil linhas) e
/// omite as colunas internas no portal do cliente. Ordem fixa do contrato: billing por periodFrom/número; commissions
/// por competência/id (a tela aceita só a ordem padrão e não tem busca textual).
/// </summary>
public sealed class FinancialReportAdapter(IFinancialReports reports)
{
    public async Task<(IReadOnlyList<ReportRecord> Rows, long Total)> SliceAsync(ReportCriteria c, int offset, int limit, CancellationToken ct)
    {
        var f = c.Filter;
        if (c.Type.Key == "billing")
        {
            var s = await reports.BillingAsync(new BillingReportFilter(c.From, c.To, f.Status, c.Client ? null : f.BranchId, c.Client ? null : f.ClientId),
                offset, limit, c.Client, ct);
            return (s.Rows.Select(r => new ReportRecord
            {
                Id = r.Id, At = Start(r.PeriodFrom), Number = r.Number, PeriodFrom = r.PeriodFrom, PeriodTo = r.PeriodTo, DueDate = r.DueDate,
                BilledTotal = Dec(r.BilledTotal), Balance = Dec(r.Balance), Status = r.Status, BranchId = r.BranchId ?? Guid.Empty, ClientId = r.ClientId ?? Guid.Empty,
            }).ToList(), s.Total);
        }
        var cs = await reports.CommissionsAsync(new CommissionReportFilter(c.From, c.To, f.Status, f.BranchId, f.CourierId), offset, limit, ct);
        return (cs.Rows.Select(r => new ReportRecord
        {
            Id = r.Id, At = Start(r.Competence), Competence = r.Competence, CourierId = r.CourierId, EventType = r.EventType, Base = Dec(r.Base),
            Amount = Dec(r.Amount), Status = r.Status, SettlementId = r.SettlementId, BranchId = r.BranchId,
        }).ToList(), cs.Total);
    }

    public async Task<long> CountAsync(ReportCriteria c, CancellationToken ct) => (await SliceAsync(c, 0, 1, ct)).Total;

    private static DateTimeOffset Start(DateOnly d) => new(d.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    private static decimal? Dec(string? v) => decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null;
}
