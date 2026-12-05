using System.Security.Cryptography;
using System.Text;
using LogiFlow.Api.Infrastructure;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Organizacao.Provisioning;

/// <summary>
/// Comandos de container de M03. Executar no container da aplicação, por exemplo:
/// <c>docker compose -f compose.yaml -f compose.dev.yaml run --rm --no-deps migrate provision-tenant
/// --secret-file /run/secrets/logiflow/bootstrap_secret --slug exemplo --legal-name "..." ...</c>
/// O código do convite do primeiro TA é impresso uma única vez no stdout, nunca em log estruturado.
/// </summary>
public static class OrgCommands
{
    public const string Provision = "provision-tenant";
    public const string Seed = "seed-demo";

    public static void Register()
    {
        Commands.Register(Provision, (args, _, o, log) => ProvisionAsync(args, o, log, Console.Out, Console.In));
        Commands.Register(Seed, (args, config, o, log) => DemoSeed.RunAsync(args, config, o, log, Console.Out));
    }

    /// <summary>Lê argumentos no formato <c>--nome valor</c> (flags sem valor recebem "true").</summary>
    public static Dictionary<string, string> Parse(string[] args)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
                throw new ProvisioningException($"Argumento inesperado na posição {i + 1}.");
            var name = args[i][2..];
            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) d[name] = args[++i];
            else d[name] = "true";
        }
        return d;
    }

    internal static AppDbContext MigratorDb(Npgsql.NpgsqlDataSource ds, TimeProvider clock)
    {
        var b = new DbContextOptionsBuilder<AppDbContext>();
        Database.Configure(b, ds);
        return new AppDbContext(b.Options, clock);
    }

    /// <summary>
    /// Autorização da rotina: o operador apresenta o segredo de bootstrap (arquivo ou stdin), comparado em tempo
    /// constante com o arquivo de segredo da instalação.
    /// </summary>
    public static bool Authorized(IReadOnlyDictionary<string, string> a, LogiFlowOptions o, TextReader stdin)
    {
        string presented;
        if (a.TryGetValue("secret-file", out var path))
        {
            if (!File.Exists(path)) return false;
            presented = File.ReadAllText(path).Trim();
        }
        else if (a.ContainsKey("secret-stdin"))
        {
            presented = (stdin.ReadLine() ?? "").Trim();
        }
        else
        {
            return false;
        }
        string expected;
        try { expected = o.Secrets.Read("bootstrap_secret"); }
        catch (InvalidOperationException) { return false; }
        if (expected.Length == 0 || presented.Length == 0) return false;
        return CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(presented)), SHA256.HashData(Encoding.UTF8.GetBytes(expected)));
    }

    /// <summary>RN-03-01 · provisiona tenant. Saída: referências e, só na criação, o código do convite.</summary>
    public static async Task<int> ProvisionAsync(string[] args, LogiFlowOptions o, ILogger log, TextWriter stdout, TextReader stdin,
        TimeProvider? clock = null, Func<Task>? beforeCommit = null)
    {
        clock ??= TimeProvider.System;
        var a = Parse(args);
        await using var ds = Database.BuildDataSource(o, migrator: true);

        if (!Authorized(a, o, stdin))
        {
            await using var sdb = MigratorDb(ds, clock);
            sdb.SecurityEvents.Add(new SecurityEvent
            {
                Id = Guid.CreateVersion7(), EventType = "bootstrap", Outcome = "denied", OccurredAt = clock.GetUtcNow(),
            });
            await sdb.SaveChangesAsync();
            log.LogWarning("Provisionamento negado: segredo de bootstrap ausente ou inválido");
            return 3;
        }

        string Arg(string name, string? fallback = null) =>
            a.TryGetValue(name, out var v) ? v : fallback ?? throw new ProvisioningException($"Informe --{name}.");

        var request = new ProvisionRequest(
            Slug: Arg("slug"), LegalName: Arg("legal-name"), DisplayName: Arg("display-name", a.GetValueOrDefault("legal-name")),
            TaxId: a.GetValueOrDefault("tax-id"), Locale: Arg("locale", "pt-BR"), AdminEmail: Arg("admin-email"),
            BranchCode: Arg("branch-code"), BranchName: Arg("branch-name"), Timezone: Arg("timezone", "America/Sao_Paulo"),
            BranchAddress: new Address
            {
                Cep = Arg("cep"), Uf = Arg("uf"), Municipality = Arg("municipality"), Street = Arg("street"),
                Number = Arg("number"), District = Arg("district"), Complement = a.GetValueOrDefault("complement"),
                IbgeCode = a.GetValueOrDefault("ibge-code"),
            },
            DepotCode: Arg("depot-code", "PRINCIPAL"), DepotName: Arg("depot-name", "Depósito principal"),
            SortingLabel: Arg("sorting-label", "Triagem"));

        ProvisionResult r;
        try
        {
            await using var db = MigratorDb(ds, clock);
            r = await TenantProvisioner.ProvisionAsync(db, request, clock, issueInvite: true, beforeCommit);
        }
        catch (ProblemException pe)
        {
            var field = pe.Errors is { Count: > 0 } e ? $" ({e[0].Field}: {e[0].Message})" : "";
            throw new ProvisioningException(pe.Message + field);
        }

        await stdout.WriteLineAsync($"tenantId={r.TenantId}");
        await stdout.WriteLineAsync($"branchId={r.BranchId}");
        await stdout.WriteLineAsync($"depotId={r.DepotId}");
        await stdout.WriteLineAsync($"inviteId={r.InviteId}");
        if (r.InviteCode is not null)
        {
            await stdout.WriteLineAsync($"inviteCode={r.InviteCode}");
            await stdout.WriteLineAsync(
                $"# Código de uso único do primeiro administrador, válido por {TenantProvisioner.InviteTtl.TotalHours:0} h. " +
                "Exibido somente agora: repasse por canal verificado.");
        }
        else
        {
            await stdout.WriteLineAsync("# Tenant já provisionado com o mesmo pedido; o convite não é exibido novamente.");
        }
        await stdout.FlushAsync();
        log.LogInformation("Tenant {TenantId} {Outcome}", r.TenantId, r.Created ? "provisionado" : "já existente");
        return 0;
    }
}
