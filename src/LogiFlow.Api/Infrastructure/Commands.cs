using LogiFlow.Api.Infrastructure.Data;

namespace LogiFlow.Api.Infrastructure;

/// <summary>
/// Comandos operacionais executados no container (`docker compose run --rm migrate &lt;comando&gt;`).
/// Usam credencial de migração segregada; nunca disponíveis por HTTP.
/// </summary>
public static class Commands
{
    private static readonly Dictionary<string, Func<string[], IConfiguration, LogiFlowOptions, ILogger, Task<int>>> Registry = new()
    {
        ["migrate"] = async (_, _, o, log) => { await Database.MigrateAsync(o, log); return 0; },
    };

    /// <summary>Módulos registram comandos adicionais (ex.: provisionamento de tenant, seed de demonstração).</summary>
    public static void Register(string name, Func<string[], IConfiguration, LogiFlowOptions, ILogger, Task<int>> run) =>
        Registry[name] = run;

    public static bool IsCommand(string arg)
    {
        Modules.ModuleRegistry.RegisterCommands();
        return Registry.ContainsKey(arg);
    }

    public static async Task<int> RunAsync(string[] args, IConfiguration config, LogiFlowOptions options)
    {
        using var factory = LoggerFactory.Create(b => b.AddSimpleConsole(o => o.SingleLine = true));
        var log = factory.CreateLogger("logiflow." + args[0]);
        try
        {
            return await Registry[args[0]](args[1..], config, options, log);
        }
        catch (Exception ex)
        {
            log.LogError("Falha no comando {Command}: {Message}", args[0], ex.Message);
            return 1;
        }
    }
}
