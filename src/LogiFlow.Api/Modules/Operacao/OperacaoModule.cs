using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Operacao.Documentos;

namespace LogiFlow.Api.Modules.Operacao;

/// <summary>
/// PK-04 · M09 (coletas), M10 (encomendas e rastreamento), M11 (minutas e etiquetas), núcleo mínimo de custódia (M12),
/// índice comum de reserva de frota (M14) e relógio inicial de SLA (M20). Contratos estáveis em <c>Contracts.cs</c>.
/// Substitui o ramo fechado do PK-05 (<see cref="Tarifas.IShipmentPricingProbe"/>) e registra o probe de dependências
/// de cliente × filial do PK-03.
/// </summary>
public static class OperacaoModule
{
    public static void Add(IServiceCollection services)
    {
        services.AddScoped<OpsKit>();
        services.AddScoped<OpsCommands>();
        services.AddScoped<CustodyLedger>();
        services.AddScoped<ICustodyLedger>(sp => sp.GetRequiredService<CustodyLedger>());
        services.AddScoped<IFleetReservations, FleetReservations>();
        services.AddScoped<ISlaClockService, SlaClockService>();
        services.AddScoped<ShipmentService>();
        services.AddScoped<IShipmentCommands>(sp => sp.GetRequiredService<ShipmentService>());
        services.AddScoped<PickupService>();
        services.AddScoped<DocumentService>();
        services.AddScoped<Tarifas.IShipmentPricingProbe, ShipmentPricingProbe>();
        services.AddScoped<Cadastros.IClientDependencyProbe, OpenOperationsProbe>();
        services.AddSingleton<IJobHandler, DocumentIssueJob>();
        services.AddSingleton<IJobHandler, DocumentBatchJob>();
        services.AddSingleton<IJobHandler, PickupBatchJob>();
        services.AddSingleton<IJobHandler, ShipmentBatchJob>();
    }

    /// <summary>M24: snapshots de contato de encomendas (remetente/destinatário) e coletas (origem).</summary>
    public static void AddPrivacyExtensions(IServiceCollection services)
    {
        services.AddSingleton<Auditoria.Privacy.IPersonalDataSource, ShipmentContactSource>();
        services.AddSingleton<Auditoria.Privacy.IPersonalDataSource, PickupContactSource>();
    }
}
