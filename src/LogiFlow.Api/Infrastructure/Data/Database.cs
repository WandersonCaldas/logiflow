using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Acesso.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LogiFlow.Api.Infrastructure.Data;

public static class Database
{
    public static NpgsqlDataSource BuildDataSource(LogiFlowOptions o, bool migrator)
    {
        var db = o.Database;
        var csb = new NpgsqlConnectionStringBuilder
        {
            Host = db.Host,
            Port = db.Port,
            Database = db.Name,
            Username = migrator ? db.MigratorUser : db.RuntimeUser,
            Password = o.Secrets.Read(migrator ? "db_migrator_password" : "db_runtime_password"),
            MaxPoolSize = db.MaxPoolSize,
            // Sem estado de sessão persistente entre usos do pool.
            NoResetOnClose = false,
            ApplicationName = migrator ? "logiflow-migrate" : "logiflow-api",
            CommandTimeout = 30,
        };
        var b = new NpgsqlDataSourceBuilder(csb.ConnectionString);
        b.EnableDynamicJson();
        return b.Build();
    }

    public static void Configure(DbContextOptionsBuilder b, NpgsqlDataSource ds) =>
        b.UseNpgsql(ds, n => n.MigrationsHistoryTable("__EFMigrationsHistory", "public"))
         .UseSnakeCaseNamingConvention();

    /// <summary>
    /// Aplica migrations e a camada de segurança (RLS, rotinas, grants) com o papel migrator, e sincroniza
    /// os perfis-base versionados. Idempotente.
    /// </summary>
    public static async Task MigrateAsync(LogiFlowOptions o, ILogger log, CancellationToken ct = default)
    {
        await using var ds = BuildDataSource(o, migrator: true);
        var opts = new DbContextOptionsBuilder<AppDbContext>();
        Configure(opts, ds);
        await using var db = new AppDbContext(opts.Options, TimeProvider.System);

        await using (var lockConn = await ds.OpenConnectionAsync(ct))
        {
            await using var lockCmd = new NpgsqlCommand("SELECT pg_advisory_lock(727001)", lockConn);
            await lockCmd.ExecuteNonQueryAsync(ct);
            try
            {
                await db.Database.MigrateAsync(ct);
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                var sql = await ReadSecuritySqlAsync();
                await db.Database.ExecuteSqlRawAsync(sql, ct);
                await SyncBaseRolesAsync(db, ct);
                await tx.CommitAsync(ct);
                log.LogInformation("Migrations e políticas de segurança aplicadas");
            }
            finally
            {
                await using var unlock = new NpgsqlCommand("SELECT pg_advisory_unlock(727001)", lockConn);
                await unlock.ExecuteNonQueryAsync(ct);
            }
        }
    }

    private static async Task<string> ReadSecuritySqlAsync()
    {
        var asm = typeof(Database).Assembly;
        var name = asm.GetManifestResourceNames().Single(n => n.EndsWith("security.sql", StringComparison.Ordinal));
        await using var s = asm.GetManifestResourceStream(name)!;
        using var r = new StreamReader(s);
        // Parâmetros {0} do EF não são usados: escapar chaves literais.
        return (await r.ReadToEndAsync()).Replace("{", "{{").Replace("}", "}}");
    }

    /// <summary>Atualiza as capacidades dos perfis-base (builtIn) para a versão corrente do modelo.</summary>
    private static async Task SyncBaseRolesAsync(AppDbContext db, CancellationToken ct)
    {
        var roles = await db.Roles.Where(r => r.BuiltIn && r.TemplateVersion < BaseRoleTemplates.Version).ToListAsync(ct);
        foreach (var r in roles)
        {
            r.Permissions = [.. CapabilityCatalog.ForBaseRole(r.BaseCode!)];
            r.TemplateVersion = BaseRoleTemplates.Version;
        }
        await db.SaveChangesAsync(ct);
    }
}
