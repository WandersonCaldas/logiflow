using LogiFlow.Api.Infrastructure;
using LogiFlow.Api.Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace LogiFlow.Tests.Integration.Infrastructure;

/// <summary>
/// Ambiente de integração real: banco PostgreSQL exclusivo por execução (migrations + políticas do produto),
/// MinIO com prefixo exclusivo e API em processo com o papel runtime (RLS ativo). Executar via
/// `docker compose -f compose.yaml -f compose.dev.yaml --profile test run --rm test`.
/// </summary>
public sealed class TestEnvironment : IAsyncLifetime
{
    public string DatabaseName { get; } = $"lf_test_{Guid.NewGuid():N}"[..24];
    public string KeyPrefix { get; } = $"test/{Guid.NewGuid():N}/";
    public LogiFlowOptions Options { get; private set; } = null!;
    public ApiFactory Factory { get; private set; } = null!;
    public TestData Data { get; private set; } = null!;
    public FakeClock Clock { get; } = new(DateTimeOffset.UtcNow);
    private NpgsqlDataSource? _migrator;

    public async Task InitializeAsync()
    {
        Options = new LogiFlowOptions();
        new ConfigurationBuilder().AddEnvironmentVariables().Build().GetSection(LogiFlowOptions.Section).Bind(Options);
        var admin = Database.BuildDataSource(Options, migrator: true);
        await using (var cmd = admin.CreateCommand($"CREATE DATABASE \"{DatabaseName}\""))
            await cmd.ExecuteNonQueryAsync();
        await admin.DisposeAsync();

        Options.Database.Name = DatabaseName;
        Options.Storage.KeyPrefix = KeyPrefix;
        await Database.MigrateAsync(Options, NullLogger.Instance);

        _migrator = Database.BuildDataSource(Options, migrator: true);
        Data = new TestData(_migrator, Clock);
        Factory = new ApiFactory(this);
    }

    /// <summary>DbContext com papel migrator (BYPASSRLS) — somente para preparar e conferir dados de teste.</summary>
    public AppDbContext MigratorDb()
    {
        var b = new DbContextOptionsBuilder<AppDbContext>();
        Database.Configure(b, _migrator!);
        return new AppDbContext(b.Options, Clock);
    }

    /// <summary>Conexão com o papel runtime (sem BYPASSRLS) para testes diretos de RLS (NT-01).</summary>
    public NpgsqlDataSource RuntimeSource() => Database.BuildDataSource(Options, migrator: false);

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        if (_migrator is not null) await _migrator.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        var o = new LogiFlowOptions { Database = { Host = Options.Database.Host, Name = "logiflow" }, Secrets = Options.Secrets };
        await using var admin = Database.BuildDataSource(o, migrator: true);
        await using var cmd = admin.CreateCommand($"DROP DATABASE IF EXISTS \"{DatabaseName}\" WITH (FORCE)");
        await cmd.ExecuteNonQueryAsync();
    }
}

public sealed class ApiFactory(TestEnvironment env) : WebApplicationFactory<Program>
{
    public const string Origin = "https://localhost";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        // Mesma validação de DI do ambiente Development: escopo consumido por singleton derruba a suíte, não só a pilha.
        builder.UseDefaultServiceProvider(o => { o.ValidateScopes = true; o.ValidateOnBuild = true; });
        builder.UseSetting("LogiFlow:Database:Name", env.DatabaseName);
        builder.UseSetting("LogiFlow:Storage:KeyPrefix", env.KeyPrefix);
        builder.UseSetting("LogiFlow:Auth:DisableRateLimits", "true");
        builder.UseSetting("LogiFlow:Auth:EnforceMfa", "true");
        builder.UseSetting("LogiFlow:WorkersEnabled", "false");
        builder.UseSetting("LogiFlow:PublicOrigin", Origin);
        builder.ConfigureServices(s =>
        {
            s.AddSingleton<TimeProvider>(env.Clock);
        });
    }

    /// <summary>Cliente HTTPS com cookies (Secure) e Origin do domínio público.</summary>
    public ApiClient NewClient()
    {
        var cookies = new System.Net.CookieContainer();
        var http = CreateDefaultClient(new Uri(Origin), new Microsoft.AspNetCore.Mvc.Testing.Handlers.CookieContainerHandler(cookies));
        return new ApiClient(http, cookies);
    }
}

/// <summary>Relógio controlável (expiração, validade, retenção).</summary>
public sealed class FakeClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}

[CollectionDefinition(Name)]
public sealed class IntegrationCollection : ICollectionFixture<TestEnvironment>
{
    public const string Name = "integration";
}
