using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Notificacoes;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Notificacoes.Outbox;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LogiFlow.Tests.Integration.Notificacoes;

/// <summary>
/// Host de teste do M23: mesma API/banco do ambiente, com handlers de job fictícios, consumidor que falha e canal
/// SMTP falso controlável. Workers desligados; cada ciclo é executado de forma determinística por <see cref="Cycle"/>.
/// </summary>
public sealed class M23Host
{
    private static readonly ConcurrentDictionary<TestEnvironment, M23Host> Hosts = new();

    public TestEnvironment Env { get; }
    public WebApplicationFactory<Program> Factory { get; }
    public FakeEmailSender Email { get; } = new();

    private M23Host(TestEnvironment env, Action<IWebHostBuilder>? extra = null)
    {
        Env = env;
        Factory = env.Factory.WithWebHostBuilder(b =>
        {
            b.ConfigureTestServices(s =>
            {
                s.AddSingleton<IJobHandler, ReportJobHandler>();
                s.AddSingleton<IEventConsumer, FailingConsumer>();
                s.AddSingleton<TransactionalMessage>();
                s.AddSingleton<IEventConsumer>(sp => sp.GetRequiredService<TransactionalMessage>());
                s.AddSingleton<IExternalMessageComposer>(sp => sp.GetRequiredService<TransactionalMessage>());
                s.AddSingleton<IEmailSender>(Email);
            });
            extra?.Invoke(b);
        });
    }

    public static M23Host For(TestEnvironment env) => Hosts.GetOrAdd(env, e => new M23Host(e));

    /// <summary>Host derivado com configuração adicional (ex.: scanner indisponível).</summary>
    public static M23Host With(TestEnvironment env, Action<IWebHostBuilder> extra) => new(env, extra);

    public ApiClient NewClient()
    {
        var cookies = new CookieContainer();
        var http = Factory.CreateDefaultClient(new Uri(ApiFactory.Origin), new CookieContainerHandler(cookies));
        return new ApiClient(http, cookies);
    }

    public async Task<ApiClient> SignInAsync(string email)
    {
        var api = NewClient();
        await api.SignInAsync(email);
        return api;
    }

    public WorkerCycle Cycle => Factory.Services.GetRequiredService<WorkerCycle>();
    public T Service<T>() where T : notnull => Factory.Services.GetRequiredService<T>();

    /// <summary>Simula o comando de um módulo dono: escopo do membro, transação, efeito e commit.</summary>
    public async Task<T> AsMemberAsync<T>(TenantSeed t, Guid membershipId, string roleCode, Func<IServiceProvider, Task<T>> work,
        Guid[]? branches = null, bool allBranches = false, Guid? clientId = null, string? correlationId = null)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var rc = sp.GetRequiredService<RequestContext>();
        rc.TenantId = t.TenantId;
        rc.MembershipId = membershipId;
        rc.AccountId = Guid.NewGuid();
        rc.SessionId = Guid.NewGuid();
        rc.Stage = "ready";
        rc.ClientId = clientId;
        rc.Portal = clientId is null ? "admin" : "client";
        rc.AllBranches = allBranches;
        rc.BranchIds = branches ?? [];
        rc.Permissions = CapabilityCatalog.ForBaseRole(roleCode).ToHashSet(StringComparer.Ordinal);
        rc.CorrelationId = correlationId ?? Guid.NewGuid().ToString();
        var db = sp.GetRequiredService<AppDbContext>();
        return await db.InScopeAsync(SessionResolver.Scope(rc), async () =>
        {
            var r = await work(sp);
            await db.SaveChangesAsync();
            return r;
        });
    }

    /// <summary>Publica um evento na outbox como o módulo dono faria na transação do comando.</summary>
    public async Task<Guid> PublishAsync(Guid tenantId, DomainEvent e, string? correlationId = null)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var rc = sp.GetRequiredService<RequestContext>();
        rc.TenantId = tenantId;
        rc.CorrelationId = correlationId ?? Guid.NewGuid().ToString();
        var db = sp.GetRequiredService<AppDbContext>();
        return await db.InScopeAsync(ScopeValues.System(tenantId), async () =>
        {
            var msg = sp.GetRequiredService<OutboxPublisher>().Publish(e);
            await db.SaveChangesAsync();
            return msg.Id;
        });
    }

    public async Task<Guid> EnqueueAsync(TenantSeed t, Guid membershipId, string roleCode, ReportPayload payload,
        Guid[]? branches = null, Guid? clientId = null, Guid? branchId = null, string? correlationId = null)
    {
        var r = await AsMemberAsync(t, membershipId, roleCode,
            sp => sp.GetRequiredService<JobService>().EnqueueAsync(ReportJobHandler.KindName, payload, branchId, clientId),
            branches, clientId: clientId, correlationId: correlationId);
        return r.Id;
    }
}

public sealed record ReportPayload(int Items = 3, string? FailItem = null, bool CrashAfterFirst = false, bool AlwaysThrow = false,
    bool Result = true);

/// <summary>Job fictício de relatório: itens independentes, falha de item, interrupção simulada e arquivo de resultado.</summary>
public sealed class ReportJobHandler : IJobHandler
{
    public const string KindName = "teste.relatorio";
    /// <summary>Execuções de efeito por job/item (deve ser exatamente 1).</summary>
    public static readonly ConcurrentDictionary<string, int> Effects = new();

    public string Kind => KindName;
    public string Label => "Relatório fictício";
    public string? AdminCapability => "indicadores.export";
    public string? ClientCapability => "indicadores.export-client";
    public TimeSpan ResultTtl => TimeSpan.FromDays(7);

    public async Task ExecuteAsync(JobContext ctx, CancellationToken ct)
    {
        var p = JsonSerializer.Deserialize<ReportPayload>(ctx.PayloadJson, JsonDefaults.Web)!;
        if (p.AlwaysThrow) throw new InvalidOperationException("falha simulada");
        await ctx.SetTotalAsync(p.Items, ct);
        for (var i = 1; i <= p.Items; i++)
        {
            if (await ctx.IsCanceledAsync(ct)) return;
            var key = $"k{i}";
            await ctx.RunItemAsync(key, (_, _) =>
            {
                Effects.AddOrUpdate($"{ctx.JobId}:{key}", 1, (_, v) => v + 1);
                if (key == p.FailItem) throw Errors.Rule("Item fictício inválido.");
                return Task.FromResult(ItemResult.Done());
            }, ct);
            if (p.CrashAfterFirst && ctx.Attempt == 1 && i == 1) throw new InvalidOperationException("interrupção simulada");
        }
        if (p.Result)
        {
            using var ms = new MemoryStream("codigo;total\nA1;10\n"u8.ToArray());
            await ctx.SaveResultAsync(ms, "relatorio.csv", "text/csv", ct);
        }
    }
}

/// <summary>Consumidor fictício que sempre falha (retentativas e fila de revisão da outbox).</summary>
public sealed class FailingConsumer : IEventConsumer
{
    public const string EventType = "teste.falha";
    public string Name => "teste-falha";
    public bool Handles(string eventType) => eventType == EventType;
    public Task ConsumeAsync(AppDbContext db, Api.Infrastructure.Data.OutboxMessage message, EventPayload payload, CancellationToken ct) =>
        throw new InvalidOperationException("consumidor indisponível");
}

/// <summary>
/// Módulo fictício com mensagem transacional (padrão do M02): consumidor grava a entrega SMTP com chave opaca e o
/// compositor monta o texto a partir de dado protegido, sem persistir o conteúdo.
/// </summary>
public sealed class TransactionalMessage(TimeProvider clock) : IEventConsumer, IExternalMessageComposer
{
    public const string EventType = "teste.mensagem";
    public string Name => "teste-mensagem";
    public bool Handles(string eventType) => eventType == EventType;

    public Task ConsumeAsync(AppDbContext db, Api.Infrastructure.Data.OutboxMessage message, EventPayload payload, CancellationToken ct)
    {
        db.NotificationDeliveries.Add(ExternalDelivery.Smtp(message, "x:" + message.AggregateId.ToString("N"), clock.GetUtcNow()));
        return Task.CompletedTask;
    }

    public Task<EmailMessage?> ComposeAsync(AppDbContext db, Api.Infrastructure.Data.OutboxMessage evt,
        Api.Infrastructure.Data.NotificationDelivery delivery, CancellationToken ct) =>
        Task.FromResult<EmailMessage?>(new EmailMessage("destino@exemplo.test", "Convite fictício", "codigo-ficticio-" + evt.AggregateId));
}

/// <summary>SMTP falso: disponibilidade e resultados controláveis; registra mensagens enviadas.</summary>
public sealed class FakeEmailSender : IEmailSender
{
    public bool Available { get; set; }
    public ConcurrentQueue<EmailOutcome> Outcomes { get; } = new();
    public ConcurrentBag<EmailMessage> Sent { get; } = [];
    public int Calls;

    public Task<EmailOutcome> SendAsync(EmailMessage message, CancellationToken ct)
    {
        Interlocked.Increment(ref Calls);
        var outcome = Outcomes.TryDequeue(out var o) ? o : EmailOutcome.Sent;
        if (outcome == EmailOutcome.Sent) Sent.Add(message);
        return Task.FromResult(outcome);
    }
}

public static class M23Db
{
    public static async Task<T> QueryAsync<T>(this TestEnvironment env, Func<AppDbContext, Task<T>> q)
    {
        await using var db = env.MigratorDb();
        return await q(db);
    }

    public static Task ExecAsync(this TestEnvironment env, string sql, params object[] args) =>
        env.Data.ExecuteAsync(db => db.Database.ExecuteSqlRawAsync(sql, args));

    /// <summary>
    /// Torna um registro devido agora (available_at/retry_at/expires_at no passado do relógio do teste), sem avançar o
    /// relógio compartilhado (tokens e sessões dos demais testes usam o mesmo relógio).
    /// </summary>
    public static Task MakeDueAsync(this TestEnvironment env, string table, string column, Guid id) =>
        env.ExecAsync($"UPDATE {table} SET {column} = {{0}} WHERE id = {{1}}", env.Clock.GetUtcNow().AddSeconds(-1), id);

    /// <summary>Remove uma capacidade do papel-base (grant revogado; efeito imediato na próxima requisição).</summary>
    public static Task RevokeCapabilityAsync(this TestEnvironment env, Guid roleId, string capability) =>
        env.ExecAsync("UPDATE iam.role SET permissions = array_remove(permissions, {0}) WHERE id = {1}", capability, roleId);

    public static Task GrantCapabilityAsync(this TestEnvironment env, Guid roleId, string capability) =>
        env.ExecAsync("UPDATE iam.role SET permissions = array_append(permissions, {0}) WHERE id = {1}", capability, roleId);
}
