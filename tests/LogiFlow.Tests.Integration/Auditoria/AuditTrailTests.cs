using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Auditoria;
using LogiFlow.Tests.Integration.Acesso;
using LogiFlow.Tests.Integration.Infrastructure;
using LogiFlow.Tests.Integration.Notificacoes;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LogiFlow.Tests.Integration.Auditoria;

/// <summary>M24 · RF-24-01, RN-24-01/02, TE-24-01, EP-24-01..03 e NT-07 (leitura, escopo, mascaramento e exportação).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class AuditTrailTests(TestEnvironment env)
{
    private const string Trail = "/api/v1/admin/auditoria";

    private static IEnumerable<JsonNode> Items(JsonNode page) => page["items"]!.AsArray().Select(i => i!);

    private Task SeedEntryAsync(Guid tenant, string action, Guid? branch = null, string changes = "[]", string? reason = null,
        string? correlation = null, DateTimeOffset? at = null) =>
        env.Data.ExecuteAsync(db =>
        {
            db.Audit.Add(new AuditEntry
            {
                Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = branch, ServiceActor = "teste", ResourceType = "teste.recurso",
                ResourceId = Guid.NewGuid(), Action = action, Outcome = "success", OccurredAt = at ?? env.Clock.GetUtcNow(),
                CorrelationId = correlation ?? Guid.NewGuid().ToString(), RequestId = "req-teste", ChangesJson = changes, Reason = reason,
            });
            return Task.CompletedTask;
        });

    /// <summary>TE-24-01: alterar perfil gera trilha correlacionada, legível por AU pela correlação, com ator e resultado.</summary>
    [Fact]
    public async Task Role_change_is_traceable_by_correlation_and_detail_is_masked()
    {
        var t = await env.Data.TenantAsync();
        var ta = await AccessHelpers.SignedAsync(env, t, "TA", allBranches: true);
        var corr = Guid.NewGuid().ToString();
        var roleId = Guid.NewGuid();
        var put = await ta.Api.SendCorrelatedAsync(HttpMethod.Put, $"/api/v1/admin/perfis/{roleId}",
            new { name = "Conferente fictício", permissions = new[] { "acesso.read" }, active = true }, corr, createOnly: true);
        await put.JsonAsync(HttpStatusCode.Created);

        var au = await AccessHelpers.SignedAsync(env, t, "AU", allBranches: true);
        var page = await au.Api.GetJsonAsync($"{Trail}?correlationId={corr}");
        var entry = Assert.Single(Items(page));
        Assert.Equal("acesso.perfil.criar", (string?)entry["action"]);
        Assert.Equal("iam.role", (string?)entry["resourceType"]);
        Assert.Equal(roleId.ToString(), (string?)entry["resourceId"]);
        Assert.Equal(ta.Membership.ToString(), (string?)entry["actorId"]);
        Assert.Equal("success", (string?)entry["outcome"]);
        Assert.False(string.IsNullOrEmpty((string?)entry["requestId"]));

        var detail = await au.Api.GetJsonAsync($"{Trail}/{entry["id"]}");
        Assert.Equal(corr, (string?)detail["correlationId"]);
        Assert.Contains(detail["changes"]!.AsArray(), c => (string?)c!["field"] == "permissions");

        // Filtros por ação (prefixo), entidade e ator.
        Assert.Contains(Items(await au.Api.GetJsonAsync($"{Trail}?action=acesso.perfil&entity=iam.role&actorId={ta.Membership}")),
            i => (string?)i["id"] == (string?)entry["id"]);
        Assert.Equal(0, (long)(await au.Api.GetJsonAsync($"{Trail}?correlationId={corr}&entity=branch"))["total"]!);
    }

    /// <summary>RN-24-01/02: diff e motivo mascarados; segredo nunca aparece.</summary>
    [Fact]
    public async Task Sensitive_values_are_masked_on_read()
    {
        var t = await env.Data.TenantAsync();
        var corr = Guid.NewGuid().ToString();
        await SeedEntryAsync(t.TenantId, "teste.mascara", changes: """
            [{"field":"email","before":null,"after":"fulana.titular@exemplo.test"},
             {"field":"password","before":"senha-ficticia-antiga","after":"senha-ficticia-nova"},
             {"field":"active","before":"true","after":"false"}]
            """, reason: "Pedido de fulana.titular@exemplo.test com CPF 123.456.789-01", correlation: corr);
        var au = await AccessHelpers.SignedAsync(env, t, "AU", allBranches: true);
        var raw = await (await au.Api.GetAsync($"{Trail}?correlationId={corr}")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("fulana.titular@", raw);
        Assert.DoesNotContain("senha-ficticia", raw);
        Assert.DoesNotContain("123.456.789-01", raw);
        var e = Items(JsonNode.Parse(raw)!).Single();
        var changes = e["changes"]!.AsArray();
        Assert.Equal("f***@exemplo.test", (string?)changes.Single(c => (string?)c!["field"] == "email")!["after"]);
        Assert.Equal("[protegido]", (string?)changes.Single(c => (string?)c!["field"] == "password")!["before"]);
        Assert.Equal("false", (string?)changes.Single(c => (string?)c!["field"] == "active")!["after"]);
    }

    /// <summary>NT-01/RN-24-02: tenant, filial do vínculo e capacidade específica; filtro fora do alcance devolve vazio.</summary>
    [Fact]
    public async Task Read_is_scoped_by_tenant_branch_and_capability()
    {
        var a = await env.Data.TenantAsync();
        var b = await env.Data.TenantAsync();
        var corr = Guid.NewGuid().ToString();
        await SeedEntryAsync(a.TenantId, "teste.escopo", a.BranchA, correlation: corr);
        await SeedEntryAsync(a.TenantId, "teste.escopo", a.BranchB, correlation: corr);
        await SeedEntryAsync(a.TenantId, "teste.escopo", null, correlation: corr);
        await SeedEntryAsync(b.TenantId, "teste.escopo", b.BranchA, correlation: corr);

        var global = await AccessHelpers.SignedAsync(env, a, "AU", allBranches: true);
        Assert.Equal(3, (long)(await global.Api.GetJsonAsync($"{Trail}?correlationId={corr}"))["total"]!);

        var local = await AccessHelpers.SignedAsync(env, a, "AU", [a.BranchA]);
        var page = await local.Api.GetJsonAsync($"{Trail}?correlationId={corr}");
        Assert.Equal(2, (long)page["total"]!); // filial A + nível empresa
        Assert.DoesNotContain(Items(page), i => (string?)i["id"] is null);
        Assert.Equal(0, (long)(await local.Api.GetJsonAsync($"{Trail}?correlationId={corr}&branchId={a.BranchB}"))["total"]!);
        var hiddenId = await env.DbAsync(db => db.Audit.Where(x => x.TenantId == a.TenantId && x.BranchId == a.BranchB && x.CorrelationId == corr)
            .Select(x => x.Id).SingleAsync());
        await local.Api.GetAsync($"{Trail}/{hiddenId}").AssertStatusAsync(HttpStatusCode.NotFound, "NAO_ENCONTRADO");

        var other = await AccessHelpers.SignedAsync(env, b, "AU", allBranches: true);
        Assert.Equal(1, (long)(await other.Api.GetJsonAsync($"{Trail}?correlationId={corr}"))["total"]!);
        await other.Api.GetAsync($"{Trail}/{hiddenId}").AssertStatusAsync(HttpStatusCode.NotFound);

        // Sem capacidade específica: OS e PP (privacidade) não leem a trilha; portal do cliente também não.
        var os = await AccessHelpers.SignedAsync(env, a, "OS", allBranches: true);
        await os.Api.GetAsync(Trail).AssertStatusAsync(HttpStatusCode.Forbidden, "SEM_PERMISSAO");
        var pp = await AccessHelpers.SignedAsync(env, a, "PP", allBranches: true);
        await pp.Api.GetAsync(Trail).AssertStatusAsync(HttpStatusCode.Forbidden);
        await pp.Api.PostAsync($"{Trail}/exportacoes", new { filters = new { from = "2026-01-01T00:00:00Z", to = "2026-01-02T00:00:00Z" } })
            .AssertStatusAsync(HttpStatusCode.Forbidden);
        var ca = await AccessHelpers.SignedAsync(env, a, "CA", clientId: a.Client1);
        await ca.Api.GetAsync(Trail).AssertStatusAsync(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Filters_are_validated()
    {
        var t = await env.Data.TenantAsync();
        var au = await AccessHelpers.SignedAsync(env, t, "AU", allBranches: true);
        await au.Api.GetAsync($"{Trail}?from=2025-01-01&to=2026-06-01").AssertStatusAsync(HttpStatusCode.BadRequest, "ENTRADA_INVALIDA");
        await au.Api.GetAsync($"{Trail}?from=2026-02-01&to=2026-01-01").AssertStatusAsync(HttpStatusCode.BadRequest);
        await au.Api.GetAsync($"{Trail}?from=01/02/2026").AssertStatusAsync(HttpStatusCode.BadRequest);
        await au.Api.GetAsync($"{Trail}?branchId=x").AssertStatusAsync(HttpStatusCode.BadRequest);
        await au.Api.GetAsync($"{Trail}?tenantId={t.TenantId}").AssertStatusAsync(HttpStatusCode.BadRequest);
        await au.Api.GetAsync($"{Trail}?sort=resourceId").AssertStatusAsync(HttpStatusCode.BadRequest);
        var ok = await au.Api.GetJsonAsync($"{Trail}?sort=-occurredAt&pageSize=50");
        Assert.Equal(50, (int)ok["pageSize"]!);
    }

    /// <summary>
    /// EP-24-03 · exportação por job: 202 JobRef, ato auditado, replay idempotente, CSV mascarado sem segredos nem outro
    /// tenant/filial, download só pelo solicitante.
    /// </summary>
    [Fact]
    public async Task Export_runs_as_job_with_masked_csv_scope_and_audit()
    {
        var a = await env.Data.TenantAsync();
        var b = await env.Data.TenantAsync();
        var corr = Guid.NewGuid().ToString();
        var at = env.Clock.GetUtcNow().AddMinutes(-5);
        await SeedEntryAsync(a.TenantId, "teste.exportar", a.BranchA, """[{"field":"email","after":"exportado@exemplo.test"},{"field":"token","after":"tok-ficticio-secreto"}]""",
            "=HIPERLINK(\"x\")", corr, at);
        await SeedEntryAsync(a.TenantId, "teste.exportar", a.BranchB, correlation: corr, at: at);
        await SeedEntryAsync(b.TenantId, "teste.exportar", b.BranchA, correlation: corr, at: at);

        var au = await AccessHelpers.SignedAsync(env, a, "AU", [a.BranchA]);
        var body = new { filters = new { from = at.AddMinutes(-1), to = at.AddMinutes(1), correlationId = corr } };
        var key = Guid.NewGuid();
        var res = await au.Api.PostAsync($"{Trail}/exportacoes", body, key: key);
        var jobRef = await res.JsonAsync(HttpStatusCode.Accepted);
        var jobId = (string)jobRef["id"]!;
        Assert.Equal("queued", (string?)jobRef["status"]);
        Assert.Equal($"/api/v1/admin/processamentos/{jobId}", res.Headers.Location?.ToString());
        var replay = await (await au.Api.PostAsync($"{Trail}/exportacoes", body, key: key)).JsonAsync(HttpStatusCode.Accepted);
        Assert.Equal(jobId, (string?)replay["id"]);
        await au.Api.PostAsync($"{Trail}/exportacoes", new { filters = new { from = at.AddMinutes(-2), to = at.AddMinutes(1) } }, key: key)
            .AssertStatusAsync(HttpStatusCode.Conflict, "CHAVE_REUTILIZADA");

        var exports = await env.AuditOfAsync(a.TenantId, "auditoria.exportar");
        Assert.Single(exports, x => x.ResourceId == Guid.Parse(jobId) && x.ActorId == au.Membership);

        await M23Host.For(env).Cycle.DrainAsync();
        var job = await au.Api.GetJsonAsync($"/api/v1/admin/processamentos/{jobId}");
        Assert.Equal("completed", (string?)job["status"]);
        Assert.Equal("auditoria.exportacao", (string?)job["kind"]);

        var csv = await au.Api.DownloadTextAsync($"/api/v1/admin/processamentos/{jobId}/resultado");
        var lines = csv.TrimStart('﻿').Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(string.Join(';', AuditExportJob.Header), lines[0].TrimEnd('\r'));
        Assert.Equal(2, lines.Length); // só a filial A do solicitante; B e outro tenant fora
        Assert.Contains("e***@exemplo.test", csv);
        Assert.Contains("[protegido]", csv);
        Assert.DoesNotContain("exportado@", csv);
        Assert.DoesNotContain("tok-ficticio-secreto", csv);
        Assert.Contains("\"'=HIPERLINK(\"\"x\"\")\"", csv);

        // Outro membro (mesmo com auditoria.export) não baixa o resultado alheio.
        var other = await AccessHelpers.SignedAsync(env, a, "AU", allBranches: true);
        await other.Api.GetAsync($"/api/v1/admin/processamentos/{jobId}/resultado").AssertStatusAsync(HttpStatusCode.NotFound);
        Assert.True(await env.DbAsync(db => db.Audit.AnyAsync(x => x.Action == "job.result.download" && x.ResourceId == Guid.Parse(jobId))));
    }

    [Fact]
    public async Task Export_validates_filter_and_branch_scope()
    {
        var t = await env.Data.TenantAsync();
        var au = await AccessHelpers.SignedAsync(env, t, "AU", [t.BranchA]);
        await au.Api.PostAsync($"{Trail}/exportacoes", new { filters = new { to = "2026-01-02T00:00:00Z" } })
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        await au.Api.PostAsync($"{Trail}/exportacoes", new { filters = new { from = "2025-01-01T00:00:00Z", to = "2026-06-02T00:00:00Z" } })
            .AssertStatusAsync(HttpStatusCode.BadRequest, "ENTRADA_INVALIDA");
        await au.Api.PostAsync($"{Trail}/exportacoes",
                new { filters = new { from = "2026-01-01T00:00:00Z", to = "2026-01-02T00:00:00Z", branchId = t.BranchB } })
            .AssertStatusAsync(HttpStatusCode.NotFound);
        await au.Api.PostAsync($"{Trail}/exportacoes", new { filters = new { from = "2026-01-01T00:00:00Z", to = "2026-01-02T00:00:00Z" } },
            idempotent: false).AssertStatusAsync(HttpStatusCode.PreconditionRequired);
        Assert.Empty(await env.DbAsync(db => db.Jobs.Where(j => j.TenantId == t.TenantId).ToListAsync()));
    }

    /// <summary>NT-07: o papel de runtime não altera nem apaga trilha, linha do tempo de privacidade ou retenções.</summary>
    [Fact]
    public async Task Runtime_cannot_rewrite_trail_timeline_or_delete_holds()
    {
        var t = await env.Data.TenantAsync();
        await SeedEntryAsync(t.TenantId, "teste.imutavel");
        await using var ds = env.RuntimeSource();
        await using var conn = await ds.OpenConnectionAsync();
        foreach (var sql in new[]
                 {
                     "DELETE FROM audit.entry", "UPDATE audit.privacy_action SET reason = 'x'", "DELETE FROM audit.privacy_action",
                     "DELETE FROM audit.privacy_case", "DELETE FROM audit.legal_hold",
                 })
        {
            await using var tx = await conn.BeginTransactionAsync();
            await using (var set = new NpgsqlCommand(
                $"SELECT set_config('app.tenant_id', '{t.TenantId}', true), set_config('app.portal', 'admin', true), set_config('app.all_branches', '1', true)",
                conn, tx))
                await set.ExecuteNonQueryAsync();
            await using var cmd = new NpgsqlCommand(sql, conn, tx);
            var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Equal("42501", ex.SqlState);
        }
        Assert.Single(await env.AuditOfAsync(t.TenantId, "teste.imutavel"));
    }
}
