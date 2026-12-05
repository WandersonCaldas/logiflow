using LogiFlow.Api.Infrastructure;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Notificacoes.Outbox;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LogiFlow.Api.Modules.Notificacoes;

public static class NotificacoesModule
{
    public static void Add(IServiceCollection services, LogiFlowOptions options)
    {
        // Outbox e notificações
        services.AddScoped<OutboxPublisher>();
        services.TryAddSingleton<IEmailSender, DisabledEmailSender>();
        services.AddSingleton<IEventConsumer, NotificationFanout>();
        services.AddSingleton<OutboxDispatcher>();
        services.AddSingleton<DeliverySender>();
        services.AddScoped<NotificationService>();

        // Jobs (handlers IJobHandler são registrados pelos módulos donos)
        services.AddScoped<JobService>();
        services.AddSingleton<JobRunner>();

        // Arquivos
        services.AddSingleton<ObjectStorage>();
        services.TryAddSingleton<IMalwareScanner, ClamAvScanner>();
        services.AddScoped<FileService>();
        services.AddSingleton<ScanWorker>();

        // Ciclo determinístico (testes) e BackgroundService (somente com LogiFlow:WorkersEnabled, conferido na partida).
        services.AddSingleton<WorkerCycle>();
        if (options.WorkersEnabled) services.AddHostedService<WorkerHost>();
    }
}
