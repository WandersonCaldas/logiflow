using LogiFlow.Api.Modules.Notificacoes.Jobs;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LogiFlow.Api.Modules.Importacoes;

/// <summary>
/// PK-06 · M08 importação, validação e lotes nos dois portais. Usa jobs e arquivos do M23 (quarentena ClamAV,
/// progresso, retomada) e cria coletas/encomendas pelos comandos de domínio do PK-04 (IShipmentCommands, PickupService).
/// </summary>
public static class ImportacoesModule
{
    public static void Add(IServiceCollection services)
    {
        services.AddScoped<ImportService>();
        services.TryAddSingleton<IImportFaultInjector, NoImportFaults>();
        services.AddSingleton<IJobHandler, ImportValidateJob>();
        services.AddSingleton<IJobHandler, ImportApplyJob>();
    }

    /// <summary>M24: retenção de 30 dias (D04) e contatos nas linhas importadas.</summary>
    public static void AddPrivacyExtensions(IServiceCollection services)
    {
        services.AddSingleton<Auditoria.Retention.IRetentionPolicy, ImportRetention>();
        services.AddSingleton<Auditoria.Privacy.IPersonalDataSource, ImportRowContactSource>();
    }
}
