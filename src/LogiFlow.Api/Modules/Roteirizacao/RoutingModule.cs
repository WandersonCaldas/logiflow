using LogiFlow.Api.Modules.Notificacoes.Jobs;

namespace LogiFlow.Api.Modules.Roteirizacao;

/// <summary>
/// PK-08 · M14 (planejamento, frota reservada e roteirização) e M15 (romaneios). Completa a reserva de frota do PK-04
/// (<c>ops.route_reservation</c> ganha FK para <c>ops.route</c>), implementa os probes de frota do PK-03 e publica os
/// contratos de liberação (PK-07) e execução (PK-09) em <c>Contracts.cs</c>.
/// </summary>
public static class RoutingModule
{
    public static void Add(IServiceCollection services)
    {
        services.AddScoped<RoutePlanner>();
        services.AddScoped<RouteService>();
        services.AddScoped<ManifestService>();
        services.AddScoped<IManifestRelease>(sp => sp.GetRequiredService<ManifestService>());
        services.AddScoped<IRouteExecution>(sp => sp.GetRequiredService<ManifestService>());
        services.AddScoped<OptimizationService>();
        services.AddScoped<RoutingProbes>();
        services.AddScoped<Cadastros.IFleetDependencyProbe>(sp => sp.GetRequiredService<RoutingProbes>());
        services.AddScoped<Cadastros.IRouteConflictProbe>(sp => sp.GetRequiredService<RoutingProbes>());
        services.AddSingleton<IJobHandler, OptimizationJob>();
        services.AddSingleton<IJobHandler, ManifestFileJob>();
        services.AddSingleton<IJobHandler, ManifestPrintJob>();
    }

    /// <summary>M24: contato e endereço congelados nas revisões de romaneio.</summary>
    public static void AddPrivacyExtensions(IServiceCollection services) =>
        services.AddSingleton<Auditoria.Privacy.IPersonalDataSource, RoutingPrivacy>();
}
