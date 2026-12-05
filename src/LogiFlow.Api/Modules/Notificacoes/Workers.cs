using LogiFlow.Api.Infrastructure;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Notificacoes.Outbox;
using Microsoft.Extensions.Options;

namespace LogiFlow.Api.Modules.Notificacoes;

/// <summary>
/// Um ciclo determinístico de todos os workers do M23 (outbox, entregas, jobs, quarentena, expiração). Usado pelo
/// BackgroundService e diretamente pelos testes (WorkersEnabled=false).
/// </summary>
public sealed class WorkerCycle(OutboxDispatcher outbox, DeliverySender deliveries, JobRunner jobs, ScanWorker scans)
{
    public sealed record Result(int Scans, int Jobs, int Events, int Deliveries, int Expired)
    {
        public int Total => Scans + Jobs + Events + Deliveries + Expired;
    }

    public async Task<Result> RunOnceAsync(CancellationToken ct = default)
    {
        var s = await scans.RunOnceAsync(ct: ct);
        var j = await jobs.RunOnceAsync(ct: ct);
        var x = await jobs.ExpireAsync(ct: ct);
        // Eventos gerados por varredura/jobs neste ciclo são despachados em seguida.
        var e = await outbox.RunOnceAsync(ct: ct);
        var d = await deliveries.RunOnceAsync(ct: ct);
        return new Result(s, j, e, d, x);
    }

    /// <summary>Repete ciclos até não haver trabalho disponível (limite de segurança).</summary>
    public async Task<int> DrainAsync(int maxCycles = 20, CancellationToken ct = default)
    {
        var total = 0;
        for (var i = 0; i < maxCycles; i++)
        {
            var r = await RunOnceAsync(ct);
            total += r.Total;
            if (r.Total == 0) break;
        }
        return total;
    }
}

/// <summary>Worker no mesmo processo (BackgroundService), ativo só com LogiFlow:WorkersEnabled; desligamento cooperativo.</summary>
public sealed class WorkerHost(WorkerCycle cycle, IOptions<LogiFlowOptions> options, ILogger<WorkerHost> log) : BackgroundService
{
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.WorkersEnabled) return;
        log.LogInformation("Workers do M23 iniciados");
        while (!stoppingToken.IsCancellationRequested)
        {
            var busy = false;
            try
            {
                busy = (await cycle.RunOnceAsync(stoppingToken)).Total > 0;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Falha no ciclo de workers");
            }
            if (!busy)
            {
                try { await Task.Delay(Idle, stoppingToken); }
                catch (OperationCanceledException) { break; }
            }
        }
    }
}
