using System.Net;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Indicadores;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Tests.Integration.Auditoria;
using LogiFlow.Tests.Integration.Infrastructure;
using LogiFlow.Tests.Integration.Notificacoes;
using LogiFlow.Tests.Integration.Organizacao;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Indicadores.IndicadoresKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;

namespace LogiFlow.Tests.Integration.Indicadores;

/// <summary>
/// Leitor financeiro de contrato (simula o PK-10 sobre uma tabela já existente, no escopo RLS da unidade de trabalho):
/// o PK-11 aplica recorte, filtros, escopo de cliente/filial, colunas, paginação e exportação.
/// </summary>
public sealed class ContractFinancialReader(AppDbContext db) : IFinancialReportReader
{
    public bool Available => true;

    public IQueryable<ReportRecord> Invoices(FinancialCriteria criteria) => db.Pickups.AsNoTracking().Select(p => new ReportRecord
    {
        Id = p.Id, At = p.WindowStart, Number = p.Ref, BilledTotal = 120.5m, Balance = 20m, Status = "issued", BranchId = p.BranchId, ClientId = p.ClientId,
    });

    public IQueryable<ReportRecord> Commissions(FinancialCriteria criteria) => db.Pickups.AsNoTracking().Select(p => new ReportRecord
    {
        Id = p.Id, At = p.WindowStart, CourierId = p.CourierId, EventType = "delivery", Base = 100m, Amount = 5m, Status = "eligible", BranchId = p.BranchId,
    });
}

/// <summary>Contrato IFinancialReportReader (PK-10 → PK-11): ramo fechado em produção, leitor registrado habilita billing/commissions.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class FinanceiroContratoTests(TestEnvironment env)
{
    [Fact]
    public async Task Registered_financial_reader_feeds_reports_and_exports_with_pk11_scope()
    {
        var s = await ScenarioAsync(env);
        await PickupAsync(s.Os.Api, env, s, "FAT-0001");
        await PickupAsync(s.Os.Api, env, s, "FAT-0002", clientId: s.T.Client2, branchId: s.T.BranchB);
        await env.GrantCapabilityAsync(s.T.Roles["OS"], "faturamento.read");
        await env.GrantCapabilityAsync(s.T.Roles["OS"], "comissoes.read");
        await using var factory = env.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(x => x.AddScoped<IFinancialReportReader, ContractFinancialReader>()));
        var range = Range(env);

        // Administrativo: filial no escopo corta as linhas; colunas v1 na ordem do catálogo.
        var (_, _, email) = await env.Data.UserAsync(s.T, "OS", [s.T.BranchA]);
        var os = OrgTestKit.NewClient(factory);
        await os.SignInAsync(email);
        var billing = await os.GetJsonAsync($"{Reports}/billing?{range}");
        var row = billing["items"]!.AsArray().Single()!.AsObject();
        Assert.Equal("FAT-0001", (string?)row["number"]);
        Assert.Equal("issued", (string?)row["status"]);
        Assert.Equal(s.T.BranchA.ToString(), (string?)row["branchId"]);
        Assert.Equal(0, (long)(await os.GetJsonAsync($"{Reports}/billing?{range}&status=paid"))["total"]!);
        await os.GetAsync($"{Reports}/billing?status=pago").AssertStatusAsync(HttpStatusCode.BadRequest);
        await os.GetAsync($"{Reports}/billing?courierId={Guid.NewGuid()}").AssertStatusAsync(HttpStatusCode.BadRequest);
        Assert.Equal("eligible", (string?)(await os.GetJsonAsync($"{Reports}/commissions?{range}"))["items"]![0]!["status"]);

        var res = await os.PostAsync($"{Reports}/billing/exportacoes", new { format = "csv", filters = RangeBody(env) });
        var jobId = (string)(await res.JsonAsync(HttpStatusCode.Accepted))["id"]!;
        for (var i = 0; i < 3 && await factory.Services.GetRequiredService<JobRunner>().RunOnceAsync() > 0; i++) { }
        var csv = await os.DownloadTextAsync($"/api/v1/admin/processamentos/{jobId}/resultado");
        var lines = csv.TrimStart('﻿').Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToList();
        Assert.Equal("type;id;" + string.Join(';', ReportCatalog.Types["billing"].Columns.Select(c => c.Name)), lines[0]);
        Assert.Equal(2, lines.Count);
        Assert.Contains("FAT-0001", lines[1]);

        // Cliente financeiro: só as próprias faturas, sem colunas internas; comissões não existem no portal.
        var (_, _, cfEmail) = await env.Data.UserAsync(s.T, "CF", clientId: s.T.Client2);
        var cf = OrgTestKit.NewClient(factory);
        await cf.SignInAsync(cfEmail);
        var own = (await cf.GetJsonAsync($"{ClientReports}/billing?{range}"))["items"]!.AsArray().Single()!.AsObject();
        Assert.Equal("FAT-0002", (string?)own["number"]);
        Assert.False(own.ContainsKey("branchId"));
        await cf.GetAsync($"{ClientReports}/commissions").AssertStatusAsync(HttpStatusCode.NotFound);

        // Na fábrica padrão o ramo segue fechado.
        await s.Os.Api.GetAsync($"{Reports}/billing").AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
    }
}
