using System.Net;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LogiFlow.Tests.Integration.Notificacoes;

/// <summary>RF-23-02, RN-23-02, TE-23-02, NT-06 e NT-23 para jobs: lease, retomada, retentativas, cancelamento e resultado.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class JobTests(TestEnvironment env)
{
    private readonly M23Host _h = M23Host.For(env);

    private Task<Api.Infrastructure.Data.Job> JobAsync(Guid id) => env.QueryAsync(db => db.Jobs.AsNoTracking().SingleAsync(j => j.Id == id));

    [Fact]
    public async Task Job_runs_with_progress_result_download_notification_and_correlation_NT_23()
    {
        var t = await env.Data.TenantAsync();
        var u = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        var correlation = Guid.NewGuid().ToString();
        var id = await _h.EnqueueAsync(t, u.Membership, "OP", new ReportPayload(Items: 3), [t.BranchA], branchId: t.BranchA,
            correlationId: correlation);

        using var api = await _h.SignInAsync(u.Email);
        var list = await api.GetJsonAsync("/api/v1/admin/processamentos?status=queued");
        Assert.Equal(id.ToString(), (string?)list["items"]![0]!["id"]);
        Assert.Equal(HttpStatusCode.Conflict, (await api.GetAsync($"/api/v1/admin/processamentos/{id}/resultado")).StatusCode);

        await _h.Cycle.DrainAsync();

        var detail = await api.GetJsonAsync($"/api/v1/admin/processamentos/{id}?pageSize=25&sort=itemKey");
        Assert.Equal("completed", (string?)detail["status"]);
        Assert.Equal(3, (int)detail["progress"]!);
        Assert.Equal(3, (int)detail["total"]!);
        Assert.True((bool)detail["resultAvailable"]!);
        Assert.Equal(3, (int)detail["items"]!["total"]!);
        Assert.Equal("done", (string?)detail["items"]!["items"]![0]!["status"]);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.GetAsync("/api/v1/admin/processamentos?status=desconhecido")).StatusCode);

        var res = await api.GetAsync($"/api/v1/admin/processamentos/{id}/resultado");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("text/csv", res.Content.Headers.ContentType!.MediaType);
        Assert.Equal("attachment", res.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Contains("no-store", res.Headers.CacheControl!.ToString());
        Assert.Contains("private", res.Headers.CacheControl!.ToString());
        Assert.Equal("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("codigo;total\nA1;10\n", await res.Content.ReadAsStringAsync());

        // Aviso de término ao solicitante (RN-23-01) com link ao job.
        var notes = await api.GetJsonAsync("/api/v1/admin/notificacoes?category=job");
        Assert.Equal(1, (int)notes["total"]!);
        Assert.Equal(id.ToString(), (string?)notes["items"]![0]!["resourceId"]);
        Assert.Contains("concluído", (string?)notes["items"]![0]!["body"]);

        // NT-23: comando (auditoria) → job → evento de término com o mesmo correlationId.
        Assert.Equal(correlation, (await JobAsync(id)).CorrelationId);
        Assert.Equal(correlation, await env.QueryAsync(db => db.Audit
            .Where(a => a.ResourceId == id && a.Action == "job.enqueue").Select(a => a.CorrelationId).SingleAsync()));
        Assert.Equal(correlation, await env.QueryAsync(db => db.Outbox
            .Where(o => o.AggregateId == id && o.EventType == JobEvents.Finished).Select(o => o.CorrelationId).SingleAsync()));
        Assert.True(await env.QueryAsync(db => db.Audit.AnyAsync(a => a.ResourceId == id && a.Action == "job.result.download")));
    }

    [Fact]
    public async Task NT_06_interrupted_job_resumes_from_persisted_items_and_concurrent_workers_execute_each_item_once()
    {
        var t = await env.Data.TenantAsync();
        var u = await env.Data.UserAsync(t, "OP", [t.BranchA]);

        // Interrupção após o primeiro item: retentativa em 1 min retoma sem repetir o efeito do item persistido.
        var crash = await _h.EnqueueAsync(t, u.Membership, "OP", new ReportPayload(Items: 3, CrashAfterFirst: true), [t.BranchA]);
        await _h.Service<JobRunner>().RunOnceAsync();
        var j = await JobAsync(crash);
        Assert.Equal("queued", j.Status);
        Assert.Equal(1, j.Progress);
        Assert.True(Math.Abs((j.AvailableAt - (env.Clock.GetUtcNow() + TimeSpan.FromMinutes(1))).TotalMilliseconds) < 1);
        await _h.Service<JobRunner>().RunOnceAsync();
        Assert.Equal("queued", (await JobAsync(crash)).Status); // ainda aguardando o backoff
        await env.MakeDueAsync("sys.job", "available_at", crash);
        await _h.Cycle.DrainAsync();
        j = await JobAsync(crash);
        Assert.Equal("completed", j.Status);
        Assert.Equal(2, j.Attempts);
        Assert.Equal(3, j.Progress);
        foreach (var k in new[] { "k1", "k2", "k3" }) Assert.Equal(1, ReportJobHandler.Effects[$"{crash}:{k}"]);

        // Concorrência: vários workers disputando a fila; cada job e item executa uma única vez.
        var ids = new List<Guid>();
        for (var i = 0; i < 5; i++) ids.Add(await _h.EnqueueAsync(t, u.Membership, "OP", new ReportPayload(Items: 4, Result: false), [t.BranchA]));
        var runner = _h.Service<JobRunner>();
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => runner.RunOnceAsync(limit: 2))));
        await _h.Cycle.DrainAsync();
        foreach (var id in ids)
        {
            var job = await JobAsync(id);
            Assert.Equal("completed", job.Status);
            Assert.Equal(1, job.Attempts);
            for (var i = 1; i <= 4; i++) Assert.Equal(1, ReportJobHandler.Effects[$"{id}:k{i}"]);
            Assert.Equal(4, await env.QueryAsync(db => db.JobItems.CountAsync(x => x.JobId == id)));
        }
    }

    [Fact]
    public async Task RN_23_02_partial_item_failure_retry_exhaustion_and_cancellation()
    {
        var t = await env.Data.TenantAsync();
        var u = await env.Data.UserAsync(t, "OP", [t.BranchA]);

        var partial = await _h.EnqueueAsync(t, u.Membership, "OP", new ReportPayload(Items: 3, FailItem: "k2"), [t.BranchA]);
        await _h.Cycle.DrainAsync();
        Assert.Equal("partial", (await JobAsync(partial)).Status);
        using var api = await _h.SignInAsync(u.Email);
        var detail = await api.GetJsonAsync($"/api/v1/admin/processamentos/{partial}?sort=itemKey");
        Assert.Equal("REGRA_VIOLADA", (string?)detail["items"]!["items"]![1]!["code"]);

        var failing = await _h.EnqueueAsync(t, u.Membership, "OP", new ReportPayload(AlwaysThrow: true), [t.BranchA]);
        await _h.Service<JobRunner>().RunOnceAsync();
        foreach (var wait in new[] { 1, 5, 15, 60, 180 })
        {
            var queued = await JobAsync(failing);
            Assert.Equal("queued", queued.Status);
            Assert.True(Math.Abs((queued.AvailableAt - (env.Clock.GetUtcNow() + TimeSpan.FromMinutes(wait))).TotalMilliseconds) < 1);
            await env.MakeDueAsync("sys.job", "available_at", failing);
            await _h.Service<JobRunner>().RunOnceAsync();
        }
        var failed = await JobAsync(failing);
        Assert.Equal("failed", failed.Status);
        Assert.Equal(6, failed.Attempts);
        Assert.Equal("ERRO_INTERNO", failed.FailureCode);

        // Cancelamento previsto pelo módulo dono: enfileirado → cancelado; worker não executa; terminal → 409.
        var cancel = await _h.EnqueueAsync(t, u.Membership, "OP", new ReportPayload(), [t.BranchA]);
        var v = (await JobAsync(cancel)).Version;
        var r = await _h.AsMemberAsync(t, u.Membership, "OP", sp => sp.GetRequiredService<JobService>().CancelAsync(cancel, v), [t.BranchA]);
        Assert.Equal("canceled", r.Status);
        await _h.Cycle.DrainAsync();
        Assert.Equal(0, await env.QueryAsync(db => db.JobItems.CountAsync(x => x.JobId == cancel)));
        var v2 = (await JobAsync(cancel)).Version;
        var ex = await Assert.ThrowsAsync<Api.Infrastructure.Http.ProblemException>(() =>
            _h.AsMemberAsync(t, u.Membership, "OP", sp => sp.GetRequiredService<JobService>().CancelAsync(cancel, v2), [t.BranchA]));
        Assert.Equal(409, ex.Status);
    }

    [Fact]
    public async Task TE_23_02_revoked_grant_blocks_result_download_and_consumption_and_expired_result_returns_410()
    {
        var t = await env.Data.TenantAsync();
        var u = await env.Data.UserAsync(t, "OS", [t.BranchA]);
        var peer = await env.Data.UserAsync(t, "OS", [t.BranchA]);
        var id = await _h.EnqueueAsync(t, u.Membership, "OS", new ReportPayload(), [t.BranchA], branchId: t.BranchA);
        await _h.Cycle.DrainAsync();

        using var api = await _h.SignInAsync(u.Email);
        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync($"/api/v1/admin/processamentos/{id}/resultado")).StatusCode);

        // Outro membro do mesmo tenant/filial não vê o job (progresso por membro).
        using var other = await _h.SignInAsync(peer.Email);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/v1/admin/processamentos/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/v1/admin/processamentos/{id}/resultado")).StatusCode);
        Assert.Equal(0, (int)(await other.GetJsonAsync("/api/v1/admin/processamentos"))["total"]!);

        // Grant da finalidade revogado após gerar o job: download negado.
        await env.RevokeCapabilityAsync(t.Roles["OS"], "indicadores.export");
        Assert.Equal(HttpStatusCode.Forbidden, (await api.GetAsync($"/api/v1/admin/processamentos/{id}/resultado")).StatusCode);

        // Consumo reconfere grants: job enfileirado antes da revogação falha sem executar itens.
        await env.GrantCapabilityAsync(t.Roles["OS"], "indicadores.export");
        var pending = await _h.EnqueueAsync(t, u.Membership, "OS", new ReportPayload(), [t.BranchA]);
        await env.RevokeCapabilityAsync(t.Roles["OS"], "indicadores.export");
        await _h.Cycle.DrainAsync();
        var pj = await JobAsync(pending);
        Assert.Equal("failed", pj.Status);
        Assert.Equal("SEM_PERMISSAO", pj.FailureCode);
        Assert.Equal(0, await env.QueryAsync(db => db.JobItems.CountAsync(x => x.JobId == pending)));
        await env.GrantCapabilityAsync(t.Roles["OS"], "indicadores.export");

        // Vínculo inativo: sessão deixa de valer.
        await env.ExecAsync("UPDATE iam.membership SET active = false, auth_revision = auth_revision + 1 WHERE id = {0}", u.Membership);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetAsync($"/api/v1/admin/processamentos/{id}/resultado")).StatusCode);
        await env.ExecAsync("UPDATE iam.membership SET active = true WHERE id = {0}", u.Membership);

        // TTL: após expirar, 410 para quem tem visibilidade.
        using var again = await _h.SignInAsync(u.Email);
        await env.MakeDueAsync("sys.job", "expires_at", id);
        Assert.Equal(HttpStatusCode.Gone, (await again.GetAsync($"/api/v1/admin/processamentos/{id}/resultado")).StatusCode);
        await _h.Service<JobRunner>().ExpireAsync();
        Assert.Equal("expired", (await JobAsync(id)).Status);
        Assert.Equal(HttpStatusCode.Gone, (await again.GetAsync($"/api/v1/admin/processamentos/{id}/resultado")).StatusCode);
    }

    [Fact]
    public async Task Client_portal_lists_only_own_jobs_without_internal_references()
    {
        var t = await env.Data.TenantAsync();
        var c1 = await env.Data.UserAsync(t, "CA", clientId: t.Client1);
        var c2 = await env.Data.UserAsync(t, "CA", clientId: t.Client2);
        var admin = await env.Data.UserAsync(t, "OS", allBranches: true);
        var id = await _h.EnqueueAsync(t, c1.Membership, "CA", new ReportPayload(), clientId: t.Client1);
        await _h.Cycle.DrainAsync();

        using var api1 = await _h.SignInAsync(c1.Email);
        var list = await api1.GetJsonAsync("/api/v1/cliente/processamentos");
        Assert.Equal(1, (int)list["total"]!);
        Assert.Null(list["items"]![0]!["sourceId"]);
        var detail = await api1.GetJsonAsync($"/api/v1/cliente/processamentos/{id}");
        Assert.Equal("completed", (string?)detail["status"]);
        Assert.Null(detail["resultResourceId"]);
        Assert.Equal(HttpStatusCode.OK, (await api1.GetAsync($"/api/v1/cliente/processamentos/{id}/resultado")).StatusCode);

        using var api2 = await _h.SignInAsync(c2.Email);
        Assert.Equal(0, (int)(await api2.GetJsonAsync("/api/v1/cliente/processamentos"))["total"]!);
        Assert.Equal(HttpStatusCode.NotFound, (await api2.GetAsync($"/api/v1/cliente/processamentos/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api2.GetAsync($"/api/v1/cliente/processamentos/{id}/resultado")).StatusCode);

        using var apiAdmin = await _h.SignInAsync(admin.Email);
        Assert.Equal(HttpStatusCode.NotFound, (await apiAdmin.GetAsync($"/api/v1/admin/processamentos/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api1.GetAsync("/api/v1/admin/processamentos")).StatusCode);
    }
}
