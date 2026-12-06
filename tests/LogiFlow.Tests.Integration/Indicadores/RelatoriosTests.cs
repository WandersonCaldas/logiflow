using System.Diagnostics;
using System.Net;
using System.Text;
using LogiFlow.Api.Modules.Indicadores;
using LogiFlow.Tests.Integration.Auditoria;
using LogiFlow.Tests.Integration.Infrastructure;
using LogiFlow.Tests.Integration.Notificacoes;
using Microsoft.EntityFrameworkCore;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Entregas.EntregasTestKit;
using static LogiFlow.Tests.Integration.Indicadores.IndicadoresKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;

namespace LogiFlow.Tests.Integration.Indicadores;

/// <summary>M20 · painéis (EP-20-07/08), relatórios (EP-20-09/11) e exportações (EP-20-10/12, NT-09).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class RelatoriosTests(TestEnvironment env)
{
    /// <summary>
    /// TE-20-02: o indicador do painel e o relatório com o mesmo filtro contam o mesmo conjunto; denominador zero → valor
    /// nulo (sem divisão por zero). A URL de detalhamento leva aos mesmos filtros.
    /// </summary>
    [Fact]
    public async Task TE_20_02_dashboard_matches_report_and_zero_denominator_is_null()
    {
        var d = await DeliveryScenarioAsync(env);
        var range = Range(env);
        var empty = await d.Os.GetJsonAsync($"/api/v1/admin/painel?{range}");
        var zero = MetricOf(empty, "onTimeOriginal");
        Assert.Null(zero["value"]);
        Assert.Equal(0, (long)zero["denominator"]!);

        var proof = await ValidProofAsync(env, d);
        await FinishAsync(d.Os, d, FinishBody(d, d.Volumes, Id(proof), env.Clock.GetUtcNow().AddMinutes(-5)));

        var dash = await d.Os.GetJsonAsync($"/api/v1/admin/painel?{range}");
        var onTime = MetricOf(dash, "onTimeOriginal");
        var report = await d.Os.GetJsonAsync($"{Reports}/sla?{range}&status=completed&dateBasis=completed&kind=delivery");
        var rows = report["items"]!.AsArray();
        Assert.Equal((long)report["total"]!, (long)onTime["denominator"]!);
        Assert.Equal(rows.Count(r => (bool?)r!["onTimeOriginal"] == true), (long)onTime["numerator"]!);
        Assert.Equal(1m, (decimal)onTime["value"]!);
        Assert.Contains("type=sla", (string)onTime["detailUrl"]!);
        Assert.Contains("dateBasis=completed", (string)onTime["detailUrl"]!);
        var row = rows.Single()!;
        Assert.Equal(d.Shipment.ToString(), (string?)row["id"]);
        Assert.Equal("sla", (string?)row["type"]);
        Assert.Equal(d.T.BranchA.ToString(), (string?)row["branchId"]);

        // Entregas no período: a métrica conta o mesmo que o relatório de entregas com status delivered.
        var deliveries = await d.Os.GetJsonAsync($"{Reports}/deliveries?{range}&status=delivered");
        Assert.Equal((long)deliveries["total"]!, (long)MetricOf(dash, "firstAttempt")["denominator"]!);
        Assert.Equal(2, (int)deliveries["items"]![0]!["deliveredVolumes"]!);
        Assert.NotEmpty(dash["recent"]!.AsArray());

        // Filtros fora da família do tipo e consulta desconhecida → 400; tipo desconhecido → 404.
        await d.Os.GetAsync($"{Reports}/custody?courierId={d.Courier}").AssertStatusAsync(HttpStatusCode.BadRequest);
        await d.Os.GetAsync($"{Reports}/sla?dateBasis=ontem").AssertStatusAsync(HttpStatusCode.BadRequest);
        await d.Os.GetAsync($"{Reports}/sla?foo=1").AssertStatusAsync(HttpStatusCode.BadRequest);
        await d.Os.GetAsync($"{Reports}/estoque").AssertStatusAsync(HttpStatusCode.NotFound);
    }

    /// <summary>Recorte do cliente: só os próprios dados, sem filtros/colunas internos; custódia e comissões não existem no portal.</summary>
    [Fact]
    public async Task Client_reports_and_dashboard_only_show_own_data()
    {
        var s = await ScenarioAsync(env);
        await PickupAsync(s.Os.Api, env, s, "CLI1-COLETA");
        await PickupAsync(s.Os.Api, env, s, "CLI2-COLETA", clientId: s.T.Client2, branchId: s.T.BranchB);
        var co = await SignedAsync(env, s.T, "CO", clientId: s.T.Client1);
        var range = Range(env);

        var page = await co.Api.GetJsonAsync($"{ClientReports}/pickups?{range}");
        var row = page["items"]!.AsArray().Single()!.AsObject();
        Assert.Equal("CLI1-COLETA", (string?)row["ref"]);
        Assert.False(row.ContainsKey("branchId"));
        Assert.False(row.ContainsKey("clientId"));
        Assert.False(row.ContainsKey("courierId"));
        await co.Api.GetAsync($"{ClientReports}/pickups?branchId={s.T.BranchA}").AssertStatusAsync(HttpStatusCode.BadRequest);
        await co.Api.GetAsync($"{ClientReports}/custody").AssertStatusAsync(HttpStatusCode.NotFound);
        await co.Api.GetAsync($"{ClientReports}/commissions").AssertStatusAsync(HttpStatusCode.NotFound);
        await co.Api.PostAsync($"{ClientReports}/custody/exportacoes", new { format = "csv" }).AssertStatusAsync(HttpStatusCode.NotFound);

        var dash = await co.Api.GetJsonAsync($"/api/v1/cliente/painel?{range}");
        Assert.Equal(1m, (decimal)MetricOf(dash, "pickups")["value"]!);
        // Rotas administrativas indisponíveis para o portal do cliente.
        await co.Api.GetAsync($"{Reports}/pickups").AssertStatusAsync(HttpStatusCode.Forbidden);

        // Admin com escopo de filial: filtro de filial fora do alcance → 400; outro tenant não vê nada.
        var op = await SignedAsync(env, s.T, "OP", [s.T.BranchA]);
        await op.Api.GetAsync($"{Reports}/pickups?branchId={s.T.BranchB}").AssertStatusAsync(HttpStatusCode.BadRequest);
        var mine = (await op.Api.GetJsonAsync($"{Reports}/pickups?{range}"))["items"]!.AsArray();
        Assert.Equal("CLI1-COLETA", (string?)mine.Single()!["ref"]);
        var opB = await SignedAsync(env, s.T, "OP", [s.T.BranchB]);
        Assert.Equal("CLI2-COLETA", (string?)(await opB.Api.GetJsonAsync($"{Reports}/pickups?{range}"))["items"]!.AsArray().Single()!["ref"]);
        var other = await ScenarioAsync(env);
        Assert.Equal(0, (long)(await other.Os.Api.GetJsonAsync($"{Reports}/pickups?{range}"))["total"]!);
    }

    /// <summary>Grants do tipo de origem: FI sem coletas → 403; faturamento com o módulo financeiro fechado → 422; OP sem faturamento → 403.</summary>
    [Fact]
    public async Task Report_type_grants_and_closed_financial_branch()
    {
        var s = await ScenarioAsync(env);
        var fi = await SignedAsync(env, s.T, "FI", allBranches: true);
        await fi.Api.GetAsync($"{Reports}/pickups").AssertStatusAsync(HttpStatusCode.Forbidden);
        await fi.Api.GetAsync($"{Reports}/billing").AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        await fi.Api.PostAsync($"{Reports}/billing/exportacoes", new { format = "csv" }).AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        var op = await SignedAsync(env, s.T, "OP", [s.T.BranchA]);
        await op.Api.GetAsync($"{Reports}/billing").AssertStatusAsync(HttpStatusCode.Forbidden);
        await op.Api.GetAsync($"{Reports}/commissions").AssertStatusAsync(HttpStatusCode.Forbidden);
    }

    /// <summary>
    /// Exportação CSV/XLSX pelo M23: 202 + auditoria do pedido, colunas na ordem do catálogo, fórmula neutralizada,
    /// download relendo o grant do tipo e job cancelado por permissão revogada antes da execução.
    /// </summary>
    [Fact]
    public async Task Export_csv_and_xlsx_with_neutralization_and_grant_recheck()
    {
        var s = await ScenarioAsync(env);
        var pickup = await PickupAsync(s.Os.Api, env, s, "EXP-COLETA-1");
        await env.ExecAsync("UPDATE ops.pickup SET ref = '=HYPERLINK(1)' WHERE id = {0}", pickup);
        var os = s.Os.Api;
        var body = new { format = "csv", filters = RangeBody(env) };

        await os.PostAsync($"{Reports}/pickups/exportacoes", new { format = "pdf", filters = RangeBody(env) }).AssertStatusAsync(HttpStatusCode.BadRequest);
        var res = await os.PostAsync($"{Reports}/pickups/exportacoes", body);
        var job = await res.JsonAsync(HttpStatusCode.Accepted);
        var jobId = Guid.Parse((string)job["id"]!);
        Assert.Equal($"/api/v1/admin/processamentos/{jobId}", res.Headers.Location?.ToString());
        Assert.Contains(await env.AuditOfAsync(s.T.TenantId, "indicadores.exportar"), a => a.ResourceId == jobId && a.ActorId == s.Os.Membership);

        await RunJobsAsync(env);
        var detail = await JobAsync(os, jobId);
        Assert.Equal("completed", (string?)detail["status"]);
        Assert.Equal(ReportExportJob.KindName, (string?)detail["kind"]);
        var csv = await os.DownloadTextAsync($"/api/v1/admin/processamentos/{jobId}/resultado");
        var lines = csv.TrimStart('﻿').Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToList();
        Assert.Equal("type;id;" + string.Join(';', ReportCatalog.Types["pickups"].Columns.Select(c => c.Name)), lines[0]);
        Assert.Equal(2, lines.Count);
        Assert.StartsWith($"pickups;{pickup};'=HYPERLINK(1);", lines[1]);

        var xres = await os.PostAsync($"{Reports}/pickups/exportacoes", new { format = "xlsx", filters = RangeBody(env) });
        var xjob = Guid.Parse((string)(await xres.JsonAsync(HttpStatusCode.Accepted))["id"]!);
        await RunJobsAsync(env);
        var xlsx = await DownloadBytesAsync(os, $"/api/v1/admin/processamentos/{xjob}/resultado");
        Assert.Equal("PK", Encoding.ASCII.GetString(xlsx, 0, 2));

        // Job enfileirado e permissão revogada antes do consumo → falha sem arquivo.
        var pending = Guid.Parse((string)(await (await os.PostAsync($"{Reports}/pickups/exportacoes", body)).JsonAsync(HttpStatusCode.Accepted))["id"]!);
        await env.RevokeCapabilityAsync(s.T.Roles["OS"], "indicadores.export");
        await RunJobsAsync(env);
        Assert.Equal("failed", (string?)(await JobAsync(os, pending))["status"]);
        // Grant do tipo de origem revogado → download negado.
        await env.RevokeCapabilityAsync(s.T.Roles["OS"], "coletas.read");
        await os.GetAsync($"/api/v1/admin/processamentos/{jobId}/resultado").AssertStatusAsync(HttpStatusCode.Forbidden);
    }

    /// <summary>Exportação do portal do cliente: só as linhas do próprio cliente e sem colunas internas.</summary>
    [Fact]
    public async Task Client_export_only_contains_own_rows()
    {
        var s = await ScenarioAsync(env);
        await PickupAsync(s.Os.Api, env, s, "CLI1-EXP");
        await PickupAsync(s.Os.Api, env, s, "CLI2-EXP", clientId: s.T.Client2, branchId: s.T.BranchB);
        var co = await SignedAsync(env, s.T, "CO", clientId: s.T.Client1);
        await co.Api.PostAsync($"{ClientReports}/pickups/exportacoes", new { format = "csv", filters = new { branchId = s.T.BranchA } })
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        var res = await co.Api.PostAsync($"{ClientReports}/pickups/exportacoes", new { format = "csv", filters = RangeBody(env) });
        var jobId = (string)(await res.JsonAsync(HttpStatusCode.Accepted))["id"]!;
        Assert.Equal($"/api/v1/cliente/processamentos/{jobId}", res.Headers.Location?.ToString());
        await RunJobsAsync(env);
        var csv = await co.Api.DownloadTextAsync($"/api/v1/cliente/processamentos/{jobId}/resultado");
        var lines = csv.TrimStart('﻿').Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToList();
        Assert.Equal("type;id;" + string.Join(';', ReportCatalog.Types["pickups"].ColumnsFor(true).Select(c => c.Name)), lines[0]);
        Assert.Equal(2, lines.Count);
        Assert.Equal("CLI1-EXP", lines[1].Split(';')[2]);
        Assert.DoesNotContain("branchId", lines[0]);
    }

    /// <summary>
    /// NT-09: 100 mil linhas exportadas em CSV e XLSX em menos de 5 minutos (paginação por chave sem pular nem repetir
    /// linhas com o mesmo instante); 100.001 → 413 LOTE_GRANDE já no pedido.
    /// </summary>
    [Fact]
    public async Task NT_09_export_100k_rows_within_budget_and_reject_above_limit()
    {
        var s = await ScenarioAsync(env);
        var template = await PickupAsync(s.Os.Api, env, s, "NT-0");
        await CopyPickupsAsync(template, ReportCatalog.MaxExportRows - 1);
        var os = s.Os.Api;

        var watch = Stopwatch.StartNew();
        var jobId = (string)(await (await os.PostAsync($"{Reports}/pickups/exportacoes", new { format = "csv", filters = RangeBody(env) }))
            .JsonAsync(HttpStatusCode.Accepted))["id"]!;
        await RunJobsAsync(env);
        Assert.Equal("completed", (string?)(await JobAsync(os, Guid.Parse(jobId)))["status"]);
        var csv = await os.DownloadTextAsync($"/api/v1/admin/processamentos/{jobId}/resultado");
        watch.Stop();
        Assert.True(watch.Elapsed < TimeSpan.FromMinutes(5), $"CSV em {watch.Elapsed}");
        var lines = csv.TrimStart('﻿').Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(ReportCatalog.MaxExportRows + 1, lines.Length);
        Assert.Equal(ReportCatalog.MaxExportRows, lines.Skip(1).Select(l => l.Split(';')[1]).Distinct().Count());

        watch.Restart();
        var xjob = (string)(await (await os.PostAsync($"{Reports}/pickups/exportacoes", new { format = "xlsx", filters = RangeBody(env) }))
            .JsonAsync(HttpStatusCode.Accepted))["id"]!;
        await RunJobsAsync(env);
        var xlsx = await DownloadBytesAsync(os, $"/api/v1/admin/processamentos/{xjob}/resultado");
        watch.Stop();
        Assert.True(watch.Elapsed < TimeSpan.FromMinutes(5), $"XLSX em {watch.Elapsed}");
        Assert.Equal("PK", Encoding.ASCII.GetString(xlsx, 0, 2));

        await CopyPickupsAsync(template, 1, "NT-X");
        await os.PostAsync($"{Reports}/pickups/exportacoes", new { format = "csv", filters = RangeBody(env) })
            .AssertStatusAsync((HttpStatusCode)413, "LOTE_GRANDE");
    }

    /// <summary>Copia uma coleta (Arrange em massa via migrator) trocando id e referência.</summary>
    private async Task CopyPickupsAsync(Guid template, int count, string prefix = "NT-")
    {
        var cols = await env.QueryAsync(db => db.Database.SqlQueryRaw<string>(
            "SELECT column_name AS \"Value\" FROM information_schema.columns WHERE table_schema = 'ops' AND table_name = 'pickup' AND is_generated = 'NEVER' ORDER BY ordinal_position")
            .ToListAsync());
        string Expr(string c) => c switch
        {
            "id" => "gen_random_uuid()",
            "ref" or "ref_norm" => $"'{prefix}' || g",
            _ => c,
        };
        var list = string.Join(", ", cols);
        var select = string.Join(", ", cols.Select(Expr));
        await env.ExecAsync($"INSERT INTO ops.pickup ({list}) SELECT {select} FROM ops.pickup, generate_series(1, {count}) g WHERE id = {{0}}", template);
    }
}
