using System.Net;
using LogiFlow.Api.Modules.Financeiro;
using LogiFlow.Api.Modules.Indicadores;
using LogiFlow.Tests.Integration.Auditoria;
using LogiFlow.Tests.Integration.Infrastructure;
using LogiFlow.Tests.Integration.Notificacoes;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Indicadores.IndicadoresKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;

namespace LogiFlow.Tests.Integration.Indicadores;

/// <summary>
/// Relatórios billing e commissions sobre IFinancialReports (PK-10): escopo de filial e cliente, filtros da família,
/// colunas v1, ordem fixa do contrato e exportação pelo M23.
/// </summary>
[Collection(IntegrationCollection.Name)]
public sealed class RelatoriosFinanceirosTests(TestEnvironment env)
{
    [Fact]
    public async Task Billing_and_commissions_come_from_pk10_with_pk11_scope_and_export()
    {
        var s = await ScenarioAsync(env);
        var (courier, _) = await FleetAsync(env, s.Os.Api, s.T.BranchA);
        var today = Today(env);
        var now = env.Clock.GetUtcNow();
        Invoice Inv(Guid branch, Guid client, string? number, string status) => new()
        {
            Id = Guid.CreateVersion7(), TenantId = s.T.TenantId, BranchId = branch, ClientId = client, Number = number, PeriodFrom = today.AddDays(-1),
            PeriodTo = today.AddDays(1), DueDate = today.AddDays(10), IssuedAt = number is null ? null : now, SnapshotJson = number is null ? null : "{}",
            Status = status, BilledTotal = 120.5m, Balance = 20m,
        };
        await env.Data.ExecuteAsync(db =>
        {
            db.Invoices.AddRange(Inv(s.T.BranchA, s.T.Client1, "FAT-0001", InvoiceStates.Issued), Inv(s.T.BranchA, s.T.Client1, null, InvoiceStates.Draft),
                Inv(s.T.BranchB, s.T.Client2, "FAT-0002", InvoiceStates.Issued));
            db.Commissions.Add(new Commission
            {
                Id = Guid.CreateVersion7(), TenantId = s.T.TenantId, BranchId = s.T.BranchA, CourierId = courier, SourceId = Guid.NewGuid(),
                SourceUnitId = Guid.NewGuid(), EventType = "delivery", Base = 100m, Amount = 5m, Competence = today, OccurredAt = now,
                Status = CommissionStates.Eligible, Formula = "valor fixo fictício",
            });
            return Task.CompletedTask;
        });
        await env.GrantCapabilityAsync(s.T.Roles["OS"], "faturamento.read");
        await env.GrantCapabilityAsync(s.T.Roles["OS"], "comissoes.read");
        var range = Range(env);

        // Administrativo com alcance da filial A: rascunho e emitida da filial A; a fatura da filial B fica fora.
        var os = await SignedAsync(env, s.T, "OS", [s.T.BranchA]);
        var billing = await os.Api.GetJsonAsync($"{Reports}/billing?{range}");
        Assert.Equal(2, (long)billing["total"]!);
        var issued = billing["items"]!.AsArray().Single(r => (string?)r!["number"] == "FAT-0001")!.AsObject();
        Assert.Equal("120.50", (string?)issued["billedTotal"]);
        Assert.Equal("20.00", (string?)issued["balance"]);
        Assert.Equal(s.T.BranchA.ToString(), (string?)issued["branchId"]);
        Assert.Equal(1, (long)(await os.Api.GetJsonAsync($"{Reports}/billing?{range}&status=issued"))["total"]!);
        await os.Api.GetAsync($"{Reports}/billing?status=pago").AssertStatusAsync(HttpStatusCode.BadRequest);
        await os.Api.GetAsync($"{Reports}/billing?courierId={courier}").AssertStatusAsync(HttpStatusCode.BadRequest);
        await os.Api.GetAsync($"{Reports}/billing?sort=-periodFrom").AssertStatusAsync(HttpStatusCode.BadRequest);
        await os.Api.GetAsync($"{Reports}/billing?q=FAT").AssertStatusAsync(HttpStatusCode.BadRequest);
        await os.Api.GetAsync($"{Reports}/billing?branchId={s.T.BranchB}").AssertStatusAsync(HttpStatusCode.BadRequest);

        var commission = (await os.Api.GetJsonAsync($"{Reports}/commissions?{range}"))["items"]!.AsArray().Single()!;
        Assert.Equal("5.00", (string?)commission["amount"]);
        Assert.Equal(courier.ToString(), (string?)commission["courierId"]);
        Assert.Equal("eligible", (string?)commission["status"]);

        // Exportação CSV pelo M23 com o mesmo recorte.
        var res = await os.Api.PostAsync($"{Reports}/billing/exportacoes", new { format = "csv", filters = RangeBody(env) });
        var jobId = (string)(await res.JsonAsync(HttpStatusCode.Accepted))["id"]!;
        await RunJobsAsync(env);
        var csv = await os.Api.DownloadTextAsync($"/api/v1/admin/processamentos/{jobId}/resultado");
        var lines = csv.TrimStart('﻿').Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToList();
        Assert.Equal("type;id;" + string.Join(';', ReportCatalog.Types["billing"].Columns.Select(c => c.Name)), lines[0]);
        Assert.Equal(3, lines.Count);
        Assert.Contains(lines, l => l.Contains(";FAT-0001;", StringComparison.Ordinal) && l.Contains(";120.50;", StringComparison.Ordinal));

        // Cliente financeiro: só faturas emitidas do próprio cliente, sem colunas internas; comissões não existem no portal.
        var cf = await SignedAsync(env, s.T, "CF", clientId: s.T.Client1);
        var own = (await cf.Api.GetJsonAsync($"{ClientReports}/billing?{range}"))["items"]!.AsArray().Single()!.AsObject();
        Assert.Equal("FAT-0001", (string?)own["number"]);
        Assert.False(own.ContainsKey("branchId"));
        Assert.False(own.ContainsKey("clientId"));
        await cf.Api.GetAsync($"{ClientReports}/commissions").AssertStatusAsync(HttpStatusCode.NotFound);
    }
}
