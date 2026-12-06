using LogiFlow.Api.Infrastructure;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Operacao;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LogiFlow.Api.Modules.Indicadores;

/// <summary>
/// PK-11 · M20: medição de SLA (pausas, prazo efetivo, risco e alertas) estendendo o relógio do PK-04, painéis e
/// relatórios sobre as projeções operacionais (coletas, execução do PK-09, custódia, romaneios) e exportação CSV/XLSX
/// pelos jobs e arquivos do M23. Relatórios financeiros dependem do leitor do PK-10 (<see cref="IFinancialReportReader"/>).
/// </summary>
public static class IndicadoresModule
{
    public static void Add(IServiceCollection services, LogiFlowOptions options)
    {
        services.AddScoped<SlaCalendars>();
        services.AddScoped<ISlaClockExtension, SlaClockExtension>();
        services.AddScoped<SlaService>();
        services.AddScoped<ReportSource>();
        services.AddScoped<ReportService>();
        services.AddScoped<DashboardService>();
        services.TryAddScoped<IFinancialReportReader, ClosedFinancialReportReader>(); // ramo fechado até o PK-10
        services.AddSingleton<IJobHandler, ReportExportJob>();
        services.AddSingleton<SlaAlertSweeper>();
        if (options.WorkersEnabled) services.AddHostedService<SlaAlertHost>();
    }
}
