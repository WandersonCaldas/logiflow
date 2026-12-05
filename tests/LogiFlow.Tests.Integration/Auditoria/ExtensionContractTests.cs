using System.Collections.Concurrent;
using System.Net;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Auditoria.Privacy;
using LogiFlow.Api.Modules.Auditoria.Retention;
using LogiFlow.Tests.Integration.Acesso;
using LogiFlow.Tests.Integration.Infrastructure;
using LogiFlow.Tests.Integration.Organizacao;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Auditoria.M24Kit;

namespace LogiFlow.Tests.Integration.Auditoria;

/// <summary>
/// Contrato dos pontos de extensão do M24 para módulos donos de dados pessoais (ex.: clientes e destinatários do PK-03):
/// <see cref="IPersonalDataSource"/> e <see cref="IRetentionPolicy"/> registrados no DI são acionados pelo executor com
/// tenant, cliente e referência normalizada do caso; falha de uma fonte desfaz a execução; políticas externas seguem
/// prazo configurado, retenção legal por cliente e aparecem no inventário.
/// </summary>
[Collection(IntegrationCollection.Name)]
public sealed class ExtensionContractTests(TestEnvironment env)
{
    public sealed class FakeSource : IPersonalDataSource
    {
        public ConcurrentQueue<(string Op, PrivacySubject Subject)> Calls { get; } = new();
        public bool FailAnonymize { get; set; }
        public string Category => "teste.contrato";
        public string Label => "Fonte fictícia de contrato";
        public string Module => "M04";
        public PersonalDataSupport Supports => PersonalDataSupport.Extract | PersonalDataSupport.Restrict | PersonalDataSupport.Anonymize;

        public Task<IReadOnlyList<PersonalDataItem>> ExtractAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
        {
            Calls.Enqueue(("extract", subject));
            return Task.FromResult<IReadOnlyList<PersonalDataItem>>([new("contato", "fictício")]);
        }

        public Task<int> RestrictAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
        {
            Calls.Enqueue(("restrict", subject));
            return Task.FromResult(2);
        }

        public Task<int> AnonymizeAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
        {
            Calls.Enqueue(("anonymize", subject));
            if (FailAnonymize) throw new InvalidOperationException("fonte indisponível");
            return Task.FromResult(3);
        }
    }

    public sealed class FakePolicy : IRetentionPolicy
    {
        public ConcurrentBag<Guid> Purged { get; } = [];
        public ConcurrentBag<DateTimeOffset> Cutoffs { get; } = [];
        public List<RetentionCandidate> Candidates { get; } = [];
        public string Category => "teste.contrato";
        public string Label => "Política fictícia de contrato";
        public string Module => "M04";
        public int DefaultDays => 365;
        public string Effect => "Anonimiza contatos fictícios.";

        public Task<IReadOnlyList<RetentionCandidate>> DueAsync(AppDbContext db, Guid tenantId, DateTimeOffset now, DateTimeOffset cutoff, int limit,
            CancellationToken ct)
        {
            Cutoffs.Add(cutoff);
            return Task.FromResult<IReadOnlyList<RetentionCandidate>>(Candidates.Take(limit).ToList());
        }

        public Task PurgeAsync(AppDbContext db, Guid tenantId, RetentionCandidate candidate, CancellationToken ct)
        {
            Purged.Add(candidate.Id);
            return Task.CompletedTask;
        }
    }

    private (WebApplicationFactory<Program> Factory, FakeSource Source, FakePolicy Policy) Host()
    {
        var source = new FakeSource();
        var policy = new FakePolicy();
        var f = env.Factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("LogiFlow:Retencao:Dias:teste.contrato", "30");
            b.ConfigureTestServices(s =>
            {
                s.AddSingleton<IPersonalDataSource>(source);
                s.AddSingleton<IRetentionPolicy>(policy);
            });
        });
        return (f, source, policy);
    }

    [Fact]
    public async Task Registered_source_receives_case_scope_and_failure_rolls_back_execution()
    {
        var (f, source, _) = Host();
        await using var _f = f;
        var t = await env.Data.TenantAsync();
        using var pp1 = await OrgTestKit.SignInWithTotpAsync(env, t, "PP", allBranches: true, factory: f);
        using var pp2 = await OrgTestKit.SignInWithTotpAsync(env, t, "PP", allBranches: true, factory: f);

        // Bloqueio: dispara Restrict com tenant, cliente e referência normalizada.
        var block = (string)(await pp1.CreateCaseAsync(NewCase("block", " Contato.Cliente@Exemplo.Test ", t.Client2)))["id"]!;
        await pp1.ActOkAsync(block, "verify", evidenceRef: "ATD-C1");
        await pp1.ActOkAsync(block, "propose", resolution: "Restringir");
        await pp1.ActOkAsync(block, "approve");
        Assert.Empty(source.Calls); // nada antes da execução
        await pp1.ActOkAsync(block, "execute");
        var (op, subject) = Assert.Single(source.Calls);
        Assert.Equal("restrict", op);
        Assert.Equal(t.TenantId, subject.TenantId);
        Assert.Equal(t.Client2, subject.ClientId);
        Assert.Equal(Guid.Parse(block), subject.CaseId);
        Assert.Equal("contato.cliente@exemplo.test", subject.Normalized);
        var exec = (await env.AuditOfAsync(t.TenantId, "privacidade.caso.execute")).Single();
        Assert.Contains("restricted:teste.contrato", exec.ChangesJson);

        // Eliminação com fonte em falha: 500 sem efeito parcial (caso continua deferido, sem trilha de execução).
        source.FailAnonymize = true;
        var elim = (string)(await pp1.CreateCaseAsync(NewCase("elimination", "contato.cliente@exemplo.test", t.Client2)))["id"]!;
        await pp1.ActOkAsync(elim, "verify", evidenceRef: "ATD-C2");
        await pp1.ActOkAsync(elim, "propose", resolution: "Anonimizar");
        await pp2.ActOkAsync(elim, "approve");
        await pp2.ActAsync(elim, "execute").AssertStatusAsync(HttpStatusCode.InternalServerError, "ERRO_INTERNO");
        Assert.Equal("approved", (string?)(await pp2.GetJsonAsync($"{Cases}/{elim}"))["status"]);
        Assert.Single(await env.AuditOfAsync(t.TenantId, "privacidade.caso.execute"));

        source.FailAnonymize = false;
        await pp2.ActOkAsync(elim, "execute");
        Assert.Contains(source.Calls, c => c.Op == "anonymize" && c.Subject.CaseId == Guid.Parse(elim));
    }

    [Fact]
    public async Task Registered_policy_uses_configured_days_client_hold_and_shows_in_inventory()
    {
        var (f, _, policy) = Host();
        await using var _f = f;
        var t = await env.Data.TenantAsync();
        using var pp = await OrgTestKit.SignInWithTotpAsync(env, t, "PP", allBranches: true, factory: f);
        var heldId = Guid.NewGuid();
        var freeId = Guid.NewGuid();
        policy.Candidates.Add(new RetentionCandidate(heldId, t.Client1, null));
        policy.Candidates.Add(new RetentionCandidate(freeId, t.Client2, null));
        var caseId = (string)(await pp.CreateCaseAsync(NewCase("access", "c1@exemplo.test", t.Client1)))["id"]!;
        await pp.ActOkAsync(caseId, "hold");

        var outcome = (await f.Services.GetRequiredService<RetentionRunner>().RunAsync(() => env.MigratorDb(), t.TenantId))
            .Single(o => o.Category == "teste.contrato");
        Assert.Equal(env.Clock.GetUtcNow().AddDays(-30), Assert.Single(policy.Cutoffs));
        Assert.Equal([freeId], policy.Purged.ToArray());
        Assert.Equal(1, outcome.Held);

        var inv = await pp.GetJsonAsync("/api/v1/admin/privacidade/inventario");
        Assert.Contains(inv["sources"]!.AsArray(), s => (string?)s!["category"] == "teste.contrato" && (string?)s["module"] == "M04");
        var p = inv["retention"]!.AsArray().Single(x => (string?)x!["category"] == "teste.contrato")!;
        Assert.Equal(30, (int)p["retentionDays"]!);
        Assert.Equal(1, (int)p["lastHeld"]!);
        Assert.Equal(1, (int)inv["activeLegalHolds"]!);
    }
}
