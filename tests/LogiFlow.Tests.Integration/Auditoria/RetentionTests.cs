using System.Net;
using Amazon.S3;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Auditoria;
using LogiFlow.Api.Modules.Auditoria.Retention;
using LogiFlow.Api.Modules.Notificacoes;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Tests.Integration.Acesso;
using LogiFlow.Tests.Integration.Infrastructure;
using LogiFlow.Tests.Integration.Notificacoes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using static LogiFlow.Tests.Integration.Auditoria.M24Kit;

namespace LogiFlow.Tests.Integration.Auditoria;

/// <summary>
/// RNF-16 · NT-16: expurgo fictício por política (arquivo, banco e projeção) que não rompe chaves, retenção legal que
/// impede o descarte, trilha do expurgo e rotina operacional com segredo de bootstrap e simulação.
/// </summary>
[Collection(IntegrationCollection.Name)]
public sealed class RetentionTests(TestEnvironment env)
{
    private readonly M23Host _h = M23Host.For(env);
    private ObjectStorage Storage => _h.Service<ObjectStorage>();
    private RetentionRunner Runner => _h.Service<RetentionRunner>();

    private async Task<bool> ObjectExistsAsync(string key)
    {
        try
        {
            using var obj = await Storage.OpenAsync(Storage.Artifacts, key, CancellationToken.None);
            return true;
        }
        catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    /// <summary>Arquivo de resultado fictício já expirado, do cliente informado, com objeto real no MinIO.</summary>
    private async Task<FileAsset> ExpiredResultAsync(TenantSeed t, Guid uploader, Guid? clientId)
    {
        var id = Guid.CreateVersion7();
        var key = Storage.KeyFor(t.TenantId, id, env.Clock.GetUtcNow());
        using (var ms = new MemoryStream("conteudo;ficticio\n"u8.ToArray()))
            await Storage.PutAsync(Storage.Artifacts, key, ms, "text/csv", CancellationToken.None);
        var f = new FileAsset
        {
            Id = id, TenantId = t.TenantId, ClientId = clientId, UploaderId = uploader, Purpose = FilePurposes.JobResult, OwnerType = "job",
            ObjectKey = key, Sha256 = new string('0', 64), SizeBytes = 18, Mime = "text/csv", SafeName = "resultado.csv", State = "expired",
        };
        await env.Data.ExecuteAsync(db => { db.Files.Add(f); return Task.CompletedTask; });
        return f;
    }

    [Fact]
    public async Task Purge_removes_expired_results_keeps_keys_and_respects_legal_hold()
    {
        var t = await env.Data.TenantAsync();
        var au = await AccessHelpers.SignedAsync(env, t, "AU", allBranches: true);
        var pp = await AccessHelpers.SignedAsync(env, t, "PP", allBranches: true);

        // 1) Exportação real (job + objeto) cujo resultado vence pelo TTL do job.
        var now = env.Clock.GetUtcNow();
        var jobRef = await (await au.Api.PostAsync("/api/v1/admin/auditoria/exportacoes",
            new { filters = new { from = now.AddDays(-1), to = now.AddMinutes(1) } })).JsonAsync(HttpStatusCode.Accepted);
        var jobId = Guid.Parse((string)jobRef["id"]!);
        await _h.Cycle.DrainAsync();
        var job = await env.DbAsync(db => db.Jobs.AsNoTracking().SingleAsync(j => j.Id == jobId));
        Assert.Equal("completed", job.Status);
        var exportFile = await env.DbAsync(db => db.Files.AsNoTracking().SingleAsync(f => f.Id == job.ResultFileId));
        Assert.True(await ObjectExistsAsync(exportFile.ObjectKey));
        await env.MakeDueAsync("sys.job", "expires_at", jobId);
        await _h.Cycle.DrainAsync(); // expira job e arquivo

        // 2) Resultado de cliente sob retenção legal (caso de privacidade do cliente 1).
        var held = await ExpiredResultAsync(t, au.Membership, t.Client1);
        var caseId = (string)(await pp.Api.CreateCaseAsync(NewCase("elimination", "cliente.titular@exemplo.test", t.Client1)))["id"]!;
        await pp.Api.ActOkAsync(caseId, "hold");

        // 3) Replay de idempotência vencido e vigente.
        var expiredKey = Guid.NewGuid();
        var liveKey = Guid.NewGuid();
        await env.Data.ExecuteAsync(db =>
        {
            foreach (var (k, exp) in new[] { (expiredKey, now.AddHours(-1)), (liveKey, now.AddHours(10)) })
                db.Idempotency.Add(new IdempotencyRecord
                {
                    Id = Guid.CreateVersion7(), TenantId = t.TenantId, ActorId = au.Membership, Action = "teste.retencao", Key = k,
                    RequestHash = new string('a', 64), ResultCode = 200, CreatedAt = now.AddDays(-4), ExpiresAt = exp,
                });
            return Task.CompletedTask;
        });

        var outcomes = await Runner.RunAsync(() => env.MigratorDb(), t.TenantId);
        var results = outcomes.Single(o => o.Category == "arquivos.resultado-job");
        Assert.Equal(1, results.Purged);
        Assert.Equal(1, results.Held);
        Assert.Equal(1, outcomes.Single(o => o.Category == "sys.idempotencia").Purged);

        // Arquivo: objeto removido; banco: linha e chave do job preservadas; projeção: resultado indisponível (410).
        Assert.False(await ObjectExistsAsync(exportFile.ObjectKey));
        Assert.Equal("removed", await env.DbAsync(db => db.Files.Where(f => f.Id == exportFile.Id).Select(f => f.State).SingleAsync()));
        var after = await env.DbAsync(db => db.Jobs.AsNoTracking().SingleAsync(j => j.Id == jobId));
        Assert.Equal(exportFile.Id, after.ResultFileId);
        Assert.Equal("expired", after.Status);
        var view = await au.Api.GetJsonAsync($"/api/v1/admin/processamentos/{jobId}");
        Assert.False((bool)view["resultAvailable"]!);
        await au.Api.GetAsync($"/api/v1/admin/processamentos/{jobId}/resultado").AssertStatusAsync(HttpStatusCode.Gone, "RESULTADO_EXPIRADO");

        // Retenção legal: nada descartado.
        Assert.True(await ObjectExistsAsync(held.ObjectKey));
        Assert.Equal("expired", await env.DbAsync(db => db.Files.Where(f => f.Id == held.Id).Select(f => f.State).SingleAsync()));
        var keys = await env.DbAsync(db => db.Idempotency.Where(i => i.TenantId == t.TenantId && i.Action == "teste.retencao")
            .Select(i => i.Key).ToListAsync());
        Assert.Equal([liveKey], keys);

        // Trilha do expurgo: ator de serviço, contagens e sem conteúdo.
        var trail = await env.AuditOfAsync(t.TenantId, RetentionRunner.AuditAction);
        var fileRun = trail.Single(a => a.ChangesJson.Contains("arquivos.resultado-job"));
        Assert.Equal(RetentionRunner.ServiceActor, fileRun.ServiceActor);
        Assert.Contains("\"purged\"", fileRun.ChangesJson);
        Assert.DoesNotContain(exportFile.ObjectKey, fileRun.ChangesJson);

        // Liberada a retenção, o próximo ciclo expurga.
        await pp.Api.ActOkAsync(caseId, "release-hold");
        var second = await Runner.RunAsync(() => env.MigratorDb(), t.TenantId);
        Assert.Equal(1, second.Single(o => o.Category == "arquivos.resultado-job").Purged);
        Assert.False(await ObjectExistsAsync(held.ObjectKey));

        // Inventário observável (RNF-16).
        var inv = await pp.Api.GetJsonAsync("/api/v1/admin/privacidade/inventario");
        Assert.Contains(inv["sources"]!.AsArray(), s => (string?)s!["category"] == "iam.membro");
        var pol = inv["retention"]!.AsArray().Single(p => (string?)p!["category"] == "arquivos.resultado-job")!;
        Assert.Equal(7, (int)pol["retentionDays"]!);
        Assert.Equal(1, (int)pol["lastPurged"]!);
        Assert.Equal(0, (int)inv["activeLegalHolds"]!);
        await au.Api.GetAsync("/api/v1/admin/privacidade/inventario").AssertStatusAsync(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Company_wide_hold_blocks_category_and_other_tenants_are_untouched()
    {
        var a = await env.Data.TenantAsync();
        var b = await env.Data.TenantAsync();
        var ua = await env.Data.UserAsync(a, "OP", [a.BranchA]);
        var ub = await env.Data.UserAsync(b, "OP", [b.BranchA]);
        var fa = await ExpiredResultAsync(a, ua.Membership, null);
        var fb = await ExpiredResultAsync(b, ub.Membership, null);
        await env.Data.ExecuteAsync(db =>
        {
            db.LegalHolds.Add(new Api.Modules.Auditoria.Data.LegalHold
            {
                TenantId = a.TenantId, Category = "arquivos.resultado-job", Reason = "Litígio fictício", PlacedBy = ua.Membership,
                PlacedAt = env.Clock.GetUtcNow(),
            });
            return Task.CompletedTask;
        });
        var outcomes = await Runner.RunAsync(() => env.MigratorDb(), a.TenantId);
        Assert.Equal(1, outcomes.Single(o => o.Category == "arquivos.resultado-job").Held);
        Assert.True(await ObjectExistsAsync(fa.ObjectKey));
        Assert.True(await ObjectExistsAsync(fb.ObjectKey)); // outro tenant fora da execução
        Assert.Equal("expired", await env.DbAsync(db => db.Files.Where(f => f.Id == fb.Id).Select(f => f.State).SingleAsync()));
    }

    [Fact]
    public async Task Command_requires_bootstrap_secret_and_dry_run_changes_nothing()
    {
        var t = await env.Data.TenantAsync();
        var u = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        var f = await ExpiredResultAsync(t, u.Membership, null);
        var config = new ConfigurationBuilder().Build();

        var denied = await AuditoriaModule.RunRetentionAsync(["--tenant", t.Slug], config, env.Options, NullLogger.Instance,
            new StringWriter(), new StringReader(""), env.Clock, Storage);
        Assert.Equal(3, denied);

        var secret = env.Options.Secrets.PathOf("bootstrap_secret");
        var output = new StringWriter();
        var code = await AuditoriaModule.RunRetentionAsync(["--secret-file", secret, "--tenant", t.Slug, "--dry-run"], config, env.Options,
            NullLogger.Instance, output, new StringReader(""), env.Clock, Storage);
        Assert.Equal(0, code);
        Assert.Contains("arquivos.resultado-job: candidatos=1 expurgados=1 retidos=0 (simulação)", output.ToString());
        Assert.True(await ObjectExistsAsync(f.ObjectKey));
        Assert.Equal("expired", await env.DbAsync(db => db.Files.Where(x => x.Id == f.Id).Select(x => x.State).SingleAsync()));
        var run = (await env.AuditOfAsync(t.TenantId, RetentionRunner.AuditAction)).Single(x => x.ChangesJson.Contains("arquivos.resultado-job"));
        Assert.Contains("\"dryRun\"", run.ChangesJson);
        Assert.Contains("Simulação", run.Reason);

        Assert.Equal(4, await AuditoriaModule.RunRetentionAsync(["--secret-file", secret, "--tenant", "inexistente"], config, env.Options,
            NullLogger.Instance, new StringWriter(), new StringReader(""), env.Clock, Storage));

        Assert.Equal(0, await AuditoriaModule.RunRetentionAsync(["--secret-file", secret, "--tenant", t.Slug], config, env.Options,
            NullLogger.Instance, new StringWriter(), new StringReader(""), env.Clock, Storage));
        Assert.False(await ObjectExistsAsync(f.ObjectKey));
    }
}
