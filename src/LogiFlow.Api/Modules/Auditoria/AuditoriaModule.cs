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
    }

    public static void RegisterCommands() =>
        Commands.Register(RetentionCommand, (args, config, o, log) => RunRetentionAsync(args, config, o, log, Console.Out, Console.In));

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

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(config);
        services.AddSingleton(clock ?? TimeProvider.System);
        services.AddSingleton(Options.Create(o));
        if (storage is not null) services.AddSingleton(storage);
        else services.AddSingleton<ObjectStorage>();
        ModuleRegistry.AddPrivacyExtensions(services);
        await using var sp = services.BuildServiceProvider();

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
