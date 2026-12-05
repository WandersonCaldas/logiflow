using System.Net;
using LogiFlow.Api.Modules.Notificacoes.Outbox;
using LogiFlow.Tests.Integration.Infrastructure;
using Npgsql;

namespace LogiFlow.Tests.Integration.Notificacoes;

/// <summary>NT-01 para M23: tenant A não vê notificação, job, arquivo, outbox ou entrega de B (API e SQL com runtime).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class IsolationTests(TestEnvironment env)
{
    private readonly M23Host _h = M23Host.For(env);

    [Fact]
    public async Task NT_01_tenant_A_never_sees_notifications_jobs_or_files_of_tenant_B()
    {
        var a = await env.Data.TenantAsync();
        var b = await env.Data.TenantAsync();
        var ua = await env.Data.UserAsync(a, "OS", allBranches: true);
        var ub = await env.Data.UserAsync(b, "OS", allBranches: true);

        using var apiB = await _h.SignInAsync(ub.Email);
        var upload = await FileTests.UploadAsync(apiB, FileSamples.Pdf(), "b.pdf", "application/pdf");
        Assert.Equal(HttpStatusCode.Accepted, upload.StatusCode);
        var fileB = (string)(await System.Net.Http.Json.HttpContentJsonExtensions.ReadFromJsonAsync<System.Text.Json.Nodes.JsonNode>(upload.Content))!["id"]!;
        var jobB = await _h.EnqueueAsync(b, ub.Membership, "OS", new ReportPayload(), allBranchesFor(b));
        await _h.PublishAsync(b.TenantId, new DomainEvent("ocorrencia.publicada", "incident", Guid.NewGuid(), b.BranchA, null,
            new Dictionary<string, string> { ["ref"] = "OC-B" }));
        await _h.Cycle.DrainAsync();
        Assert.Equal(1, (int)(await apiB.GetJsonAsync("/api/v1/admin/notificacoes?category=incident"))["total"]!);

        using var apiA = await _h.SignInAsync(ua.Email);
        Assert.Equal(0, (int)(await apiA.GetJsonAsync("/api/v1/admin/notificacoes"))["total"]!);
        Assert.Equal(0, (int)(await apiA.GetJsonAsync("/api/v1/admin/processamentos"))["total"]!);
        foreach (var url in new[]
                 {
                     $"/api/v1/admin/processamentos/{jobB}", $"/api/v1/admin/processamentos/{jobB}/resultado",
                     $"/api/v1/admin/arquivos/{fileB}", $"/api/v1/admin/arquivos/{fileB}/conteudo",
                 })
            Assert.Equal(HttpStatusCode.NotFound, (await apiA.GetAsync(url)).StatusCode);

        // SQL com papel runtime: sem contexto nada; com contexto de A (inclusive sistema) nenhuma linha de B.
        await using var ds = env.RuntimeSource();
        await using var conn = await ds.OpenConnectionAsync();
        var tables = new[] { "sys.notification", "sys.notification_delivery", "sys.notification_preference", "sys.job",
            "sys.job_item", "sys.outbox", "sys.event_receipt", "io.file_asset" };
        await using (var tx = await conn.BeginTransactionAsync())
        {
            foreach (var table in tables) Assert.Equal(0, await CountAsync(conn, tx, $"SELECT count(*) FROM {table}"));
        }
        foreach (var portal in new[] { "admin", "system" })
        {
            await using var tx = await conn.BeginTransactionAsync();
            await using (var set = new NpgsqlCommand(
                             "SELECT set_config('app.tenant_id', $1, true), set_config('app.portal', $2, true), " +
                             "set_config('app.all_branches', '1', true), set_config('app.membership_id', $3, true)", conn, tx))
            {
                set.Parameters.AddWithValue(a.TenantId.ToString());
                set.Parameters.AddWithValue(portal);
                set.Parameters.AddWithValue(ua.Membership.ToString());
                await set.ExecuteNonQueryAsync();
            }
            foreach (var table in tables)
                Assert.Equal(0, await CountAsync(conn, tx, $"SELECT count(*) FROM {table} WHERE tenant_id = '{b.TenantId}'"));
        }
    }

    private static Guid[] allBranchesFor(TenantSeed t) => [t.BranchA, t.BranchB];

    private static async Task<long> CountAsync(NpgsqlConnection c, NpgsqlTransaction tx, string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, c, tx);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }
}
