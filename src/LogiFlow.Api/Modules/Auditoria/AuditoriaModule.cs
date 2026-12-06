using LogiFlow.Api.Infrastructure;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Auditoria.Privacy;
using LogiFlow.Api.Modules.Auditoria.Retention;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Organizacao.Provisioning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace LogiFlow.Api.Modules.Auditoria;

/// <summary>M24 · trilha, privacidade, retenção legal e expurgo (PK-12).</summary>
public static class AuditoriaModule
{
    public const string RetentionCommand = "retention-run";

    public static void Add(IServiceCollection services)
    {
        services.AddScoped<AuditTrailService>();
        services.AddScoped<PrivacyService>();
        services.AddScoped<PrivacyInventory>();
        services.AddScoped<LegalHoldService>(); // PK-12 fechamento · retenção legal de empresa/categoria
        services.TryAddSingleton<PrivacyProtector>();
        services.AddSingleton<IJobHandler, AuditExportJob>();
        services.AddSingleton<IJobHandler, PrivacyExtractJob>();
        ModuleRegistry.AddPrivacyExtensions(services);
    }

    /// <summary>Fontes de dados pessoais e políticas de retenção próprias deste pacote (fundação, M02 e M23).</summary>
    public static void AddOwnExtensions(IServiceCollection services)
    {
        services.AddOptions<RetentionOptions>().BindConfiguration(RetentionOptions.Section);
        services.TryAddSingleton<RetentionRunner>();
        services.AddSingleton<IPersonalDataSource, MemberAccountSource>();
        services.AddSingleton<IRetentionPolicy, JobResultRetention>();
        services.AddSingleton<IRetentionPolicy, OrphanFileRetention>();
        services.AddSingleton<IRetentionPolicy, IdempotencyRetention>();
        services.AddSingleton<IRetentionPolicy, AuditTrailRetention>(); // PK-12 fechamento · trilha sem expurgo (D04)
    }

    public static void RegisterCommands()
    {
        Commands.Register(RetentionCommand, (args, config, o, log) => RunRetentionAsync(args, config, o, log, Console.Out, Console.In));
        Commands.Register(ScheduleCommand, async (args, config, o, log) => // PK-12 fechamento
        {
            // Parada cooperativa do contêiner (SIGTERM/SIGINT): encerra a espera; categoria em curso é desfeita e retomada depois.
            using var stop = new CancellationTokenSource();
            using var term = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGTERM,
                c => { c.Cancel = true; stop.Cancel(); });
            using var intr = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGINT,
                c => { c.Cancel = true; stop.Cancel(); });
            return await RunScheduleAsync(args, config, o, log, Console.Out, ct: stop.Token);
        });
    }

    // ------------------------------------------------------------------ PK-12 (fechamento) · retenção agendada

    public const string ScheduleCommand = "retention-schedule";

    /// <summary>Contêiner de serviços mínimo da retenção (políticas dos módulos, armazenamento e relógio).</summary>
    private static ServiceProvider RetentionServices(IConfiguration config, LogiFlowOptions o, TimeProvider? clock, ObjectStorage? storage)
    {
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddSimpleConsole(c => c.SingleLine = true));
        services.AddSingleton(config);
        services.AddSingleton(clock ?? TimeProvider.System);
        services.AddSingleton(Options.Create(o));
        if (storage is not null) services.AddSingleton(storage);
        else services.AddSingleton<ObjectStorage>();
        ModuleRegistry.AddPrivacyExtensions(services);
        services.AddSingleton<ScheduledRetention>();
        services.AddOptions<RetentionScheduleOptions>().BindConfiguration(RetentionScheduleOptions.Section);
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Retenção diária (serviço Compose <c>retention</c>): <c>retention-schedule [--once] [--dry-run]</c>. Usa a credencial
    /// de runtime (sem DDL, sem alterar a trilha; RLS FORCE) no escopo de sistema de cada empresa, sem segredo de
    /// bootstrap nem papel de migração. Faz uma passada de recuperação na partida (idempotente: só empresas sem execução
    /// no dia) e depois uma por dia na hora local configurada. Imprime apenas contagens.
    /// </summary>
    public static async Task<int> RunScheduleAsync(string[] args, IConfiguration config, LogiFlowOptions o, ILogger log, TextWriter stdout,
        TimeProvider? clock = null, ObjectStorage? storage = null, Func<TimeSpan, CancellationToken, Task>? delay = null,
        Guid? onlyTenant = null, CancellationToken ct = default)
    {
        Dictionary<string, string> a;
        try { a = OrgCommands.Parse(args); }
        catch (ProvisioningException ex) { log.LogError("{Message}", ex.Message); return 2; }
        await using var sp = RetentionServices(config, o, clock, storage);
        var opts = sp.GetRequiredService<IOptions<RetentionScheduleOptions>>().Value;
        TimeZoneInfo zone;
        try
        {
            zone = opts.Zone();
            ScheduledRetention.NextRun(DateTimeOffset.UnixEpoch, opts.Hora, zone);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentOutOfRangeException)
        {
            log.LogError("Agendamento de retenção inválido: confira hora (0–23) e fuso horário.");
            return 2;
        }
        var dry = a.ContainsKey("dry-run") || opts.Simulacao;
        var once = a.ContainsKey("once");
        delay ??= Task.Delay;
        var now = sp.GetRequiredService<TimeProvider>();
        await using var ds = Database.BuildDataSource(o, migrator: false);
        AppDbContext Db()
        {
            var b = new DbContextOptionsBuilder<AppDbContext>();
            Database.Configure(b, ds);
            return new AppDbContext(b.Options, now);
        }
        var scheduler = sp.GetRequiredService<ScheduledRetention>();
        log.LogInformation("Retenção agendada: diária às {Hour}h ({Zone}), simulação={DryRun}", opts.Hora, opts.FusoHorario, dry);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var results = await scheduler.RunPassAsync(ds, Db, dry, zone, onlyTenant, ct);
                await stdout.WriteLineAsync($"retencao: empresas={results.Count(r => r.Ran)} expurgados={results.Sum(r => r.Purged)} " +
                                            $"retidos={results.Sum(r => r.Held)} falhas={results.Count(r => r.Skipped == "falha")}{(dry ? " (simulação)" : "")}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError("Passada de retenção falhou: {Error}", ex.GetType().Name);
                if (once) return 1;
            }
            if (once) return 0;
            var wait = ScheduledRetention.NextRun(now.GetUtcNow(), opts.Hora, zone) - now.GetUtcNow();
            try { await delay(wait < TimeSpan.Zero ? TimeSpan.Zero : wait, ct); }
            catch (OperationCanceledException) { break; }
        }
        return 0;
    }

    /// <summary>
    /// Rotina operacional de retenção (credencial de migração segregada + segredo de bootstrap):
    /// <c>docker compose ... run --rm --no-deps migrate retention-run --secret-file /run/secrets/logiflow/bootstrap_secret
    /// [--tenant slug] [--dry-run]</c>. Imprime apenas contagens por categoria.
    /// </summary>
    public static async Task<int> RunRetentionAsync(string[] args, IConfiguration config, LogiFlowOptions o, ILogger log, TextWriter stdout,
        TextReader stdin, TimeProvider? clock = null, ObjectStorage? storage = null)
    {
        Dictionary<string, string> a;
        try { a = OrgCommands.Parse(args); }
        catch (ProvisioningException ex) { log.LogError("{Message}", ex.Message); return 2; }
        if (!OrgCommands.Authorized(a, o, stdin))
        {
            log.LogError("Rotina de retenção recusada: segredo de bootstrap ausente ou inválido.");
            return 3;
        }

        await using var sp = RetentionServices(config, o, clock, storage);

        await using var ds = Database.BuildDataSource(o, migrator: true);
        var now = sp.GetRequiredService<TimeProvider>();
        AppDbContext Db()
        {
            var b = new DbContextOptionsBuilder<AppDbContext>();
            Database.Configure(b, ds);
            return new AppDbContext(b.Options, now);
        }

        Guid? tenant = null;
        if (a.TryGetValue("tenant", out var slug))
        {
            await using var db = Db();
            tenant = await db.Tenants.AsNoTracking().Where(t => t.Slug == slug).Select(t => (Guid?)t.Id).SingleOrDefaultAsync();
            if (tenant is null) { log.LogError("Empresa não encontrada."); return 4; }
        }
        var dry = a.ContainsKey("dry-run");
        var outcomes = await sp.GetRequiredService<RetentionRunner>().RunAsync(Db, tenant, dry);
        foreach (var g in outcomes.GroupBy(x => x.Category))
            await stdout.WriteLineAsync($"{g.Key}: candidatos={g.Sum(x => x.Candidates)} expurgados={g.Sum(x => x.Purged)} retidos={g.Sum(x => x.Held)}{(dry ? " (simulação)" : "")}");
        return 0;
    }
}
