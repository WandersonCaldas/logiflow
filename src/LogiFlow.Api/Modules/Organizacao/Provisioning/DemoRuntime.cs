using LogiFlow.Api.Infrastructure;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Notificacoes;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace LogiFlow.Api.Modules.Organizacao.Provisioning;

/// <summary>Relógio controlado da semente: permite narrar a operação dos últimos dias pelos serviços de domínio.</summary>
public sealed class DemoClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Relógio deslocado (vigências da configuração inicial antes da operação narrada).</summary>
public sealed class ShiftedClock(TimeProvider inner, TimeSpan offset) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => inner.GetUtcNow() + offset;
}

/// <summary>Vínculo real usado como ator dos comandos (os jobs releem os mesmos grants no banco).</summary>
public sealed record DemoActor(Guid AccountId, Guid MembershipId, Guid TenantId, string Portal, Guid? ClientId, IReadOnlySet<string> Permissions)
{
    public ScopeValues Scope => new()
    {
        AccountId = AccountId, MembershipId = MembershipId, TenantId = TenantId, ClientId = ClientId, Portal = Portal,
        AllBranches = Portal == "admin",
    };
}

/// <summary>
/// Composição da API (mesmo <c>AddLogiFlow</c>) sem host HTTP: cada comando roda num escopo próprio com contexto,
/// transação e RLS do papel runtime, como uma requisição; os workers do M23 são drenados no mesmo processo.
/// </summary>
public sealed class DemoRuntime : IAsyncDisposable
{
    private readonly ServiceProvider _sp;
    public DemoClock Clock { get; }

    public DemoRuntime(LogiFlowOptions o, DateTimeOffset now)
    {
        Clock = new DemoClock(now);
        var config = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(config);
        services.AddLogiFlow(config, o);
        services.AddSingleton<IOptions<LogiFlowOptions>>(Options.Create(o));
        services.AddSingleton<TimeProvider>(Clock);
        _sp = services.BuildServiceProvider();
    }

    public T Get<T>() where T : notnull => _sp.GetRequiredService<T>();

    /// <summary>Executa como o vínculo informado, em transação com o escopo de banco do contexto.</summary>
    public async Task<T> AsAsync<T>(DemoActor a, Func<IServiceProvider, Task<T>> work, Action<HttpRequest>? request = null)
    {
        await using var scope = _sp.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var rc = sp.GetRequiredService<RequestContext>();
        rc.AccountId = a.AccountId;
        rc.SessionId = Guid.Empty;
        rc.MembershipId = a.MembershipId;
        rc.TenantId = a.TenantId;
        rc.ClientId = a.ClientId;
        rc.Portal = a.Portal;
        rc.AllBranches = a.Portal == "admin";
        rc.Permissions = a.Permissions;
        rc.Stage = "ready";
        rc.CorrelationId = "seed-demo-" + Guid.NewGuid().ToString("N")[..12];
        var http = new DefaultHttpContext { RequestServices = sp };
        http.Request.Headers[Idempotency.Header] = Guid.NewGuid().ToString();
        request?.Invoke(http.Request);
        var accessor = sp.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = http;
        try
        {
            var db = sp.GetRequiredService<AppDbContext>();
            return await db.InScopeAsync(a.Scope, () => work(sp));
        }
        catch (ProblemException ex)
        {
            var fields = string.Join("; ", (ex.Errors ?? []).Select(f => $"{f.Field} {f.Code}: {f.Message}"));
            throw new InvalidOperationException($"Semente recusada pela regra ({ex.Code}): {ex.Message} {fields}".Trim(), ex);
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }

    public Task AsAsync(DemoActor a, Func<IServiceProvider, Task> work, Action<HttpRequest>? request = null) =>
        AsAsync(a, async sp => { await work(sp); return true; }, request);

    /// <summary>Cabeçalho de criação (PUT com If-None-Match: *) sem chave de idempotência.</summary>
    public static void CreateOnly(HttpRequest r)
    {
        r.Headers.Remove(Idempotency.Header);
        r.Headers.IfNoneMatch = "*";
    }

    /// <summary>Formulário multipart montado em memória (uploads do M23 e importações do M08).</summary>
    public static Action<HttpRequest> Form(byte[] content, string fileName, string mime, IDictionary<string, string> fields) => r =>
    {
        r.Method = "POST";
        r.ContentType = "multipart/form-data; boundary=seed-demo";
        var file = new FormFile(new MemoryStream(content), 0, content.Length, "file", fileName)
        {
            Headers = new HeaderDictionary(), ContentType = mime,
        };
        var form = new FormCollection(fields.ToDictionary(kv => kv.Key, kv => new StringValues(kv.Value)), new FormFileCollection { file });
        r.HttpContext.Features.Set<IFormFeature>(new FormFeature(form));
    };

    /// <summary>Versão corrente (concorrência otimista) lida no mesmo escopo do comando.</summary>
    public static Task<long> VersionAsync<T>(IServiceProvider sp, Guid id) where T : TenantEntity =>
        sp.GetRequiredService<AppDbContext>().Set<T>().AsNoTracking().Where(x => x.Id == id).Select(x => x.Version).SingleAsync();

    /// <summary>Drena varredura de arquivos, jobs, outbox e entregas de notificação no relógio corrente.</summary>
    public Task<int> DrainAsync() => Get<WorkerCycle>().DrainAsync(40);

    public ValueTask DisposeAsync() => _sp.DisposeAsync();
}
