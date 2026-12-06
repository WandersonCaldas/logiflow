using System.Net;
using Amazon.S3;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Auditoria;
using LogiFlow.Api.Modules.Auditoria.Privacy;
using LogiFlow.Api.Modules.Auditoria.Retention;
using LogiFlow.Api.Modules.Notificacoes;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Tests.Integration.Acesso;
using LogiFlow.Tests.Integration.Infrastructure;
using LogiFlow.Tests.Integration.Notificacoes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using static LogiFlow.Tests.Integration.Auditoria.M24Kit;

namespace LogiFlow.Tests.Integration.Auditoria;

/// <summary>
/// PK-12 (fechamento) · RN-24-03/RNF-16: retenção legal da empresa toda ou por cliente/categoria (endpoint, autorização,
/// isolamento, concorrência e trilha) e retenção agendada com a credencial de runtime (idempotente por dia, simulação,
/// legal hold, trilha e exclusão mútua entre instâncias).
/// </summary>
[Collection(IntegrationCollection.Name)]
public sealed class RetencaoLegalAgendadaTests(TestEnvironment env)
{
    private const string Holds = "/api/v1/admin/privacidade/retencoes-legais";
    private const string Category = "arquivos.resultado-job";
    private static readonly TimeZoneInfo Sp = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
    private readonly M23Host _h = M23Host.For(env);
    private ObjectStorage Storage => _h.Service<ObjectStorage>();

    private static string Tag(System.Text.Json.Nodes.JsonNode n) => $"\"v{(long)n["version"]!}\"";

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

    private Task<string> FileStateAsync(Guid id) => env.DbAsync(db => db.Files.Where(f => f.Id == id).Select(f => f.State).SingleAsync());

    // ------------------------------------------------------------------ retenção legal (endpoint)

    [Fact]
    public async Task Company_and_category_holds_are_created_audited_listed_and_released()
    {
        var t = await env.Data.TenantAsync();
        var pp = await AccessHelpers.SignedAsync(env, t, "PP", allBranches: true);

        var company = await (await pp.Api.PostAsync(Holds, new { reason = "Litígio fictício (CPF 123.456.789-09)" })).JsonAsync(HttpStatusCode.Created);
        Assert.Equal("company", (string?)company["scope"]);
        Assert.Null(company["category"]?.GetValue<string>());
        Assert.True((bool)company["active"]!);
        Assert.DoesNotContain("123.456.789-09", (string?)company["reason"]); // motivo mascarado na projeção
        var byCategory = await (await pp.Api.PostAsync(Holds, new { clientId = t.Client1, category = Category, reason = "Auditoria fiscal fictícia" }))
            .JsonAsync(HttpStatusCode.Created);
        Assert.Equal("client", (string?)byCategory["scope"]);
        Assert.Equal(Category, (string?)byCategory["category"]);

        // Validação: categoria desconhecida, cliente de outro tenant, motivo vazio e escopo duplicado.
        await pp.Api.PostAsync(Holds, new { category = "nao.existe", reason = "x" }).AssertStatusAsync(HttpStatusCode.BadRequest);
        var other = await env.Data.TenantAsync();
        await pp.Api.PostAsync(Holds, new { clientId = other.Client1, reason = "x" }).AssertStatusAsync(HttpStatusCode.BadRequest);
        await pp.Api.PostAsync(Holds, new { reason = "" }).AssertStatusAsync(HttpStatusCode.BadRequest);
        await pp.Api.PostAsync(Holds, new { reason = "Outro litígio" }).AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");

        // Replay idempotente da criação.
        var key = Guid.NewGuid();
        var first = await (await pp.Api.PostAsync(Holds, new { clientId = t.Client2, reason = "Replay fictício" }, key: key)).JsonAsync(HttpStatusCode.Created);
        var replay = await (await pp.Api.PostAsync(Holds, new { clientId = t.Client2, reason = "Replay fictício" }, key: key)).JsonAsync(HttpStatusCode.Created);
        Assert.Equal((string?)first["id"], (string?)replay["id"]);

        var list = await pp.Api.GetJsonAsync($"{Holds}?active=true");
        Assert.Equal(3, (long)list["total"]!);
        Assert.Equal(1, (long)(await pp.Api.GetJsonAsync($"{Holds}?category={Category}"))["total"]!);
        Assert.Equal(1, (long)(await pp.Api.GetJsonAsync($"{Holds}?clientId={t.Client1}"))["total"]!);
        await pp.Api.GetAsync($"{Holds}?status=x").AssertStatusAsync(HttpStatusCode.BadRequest);
        Assert.Equal(3, (int)(await pp.Api.GetJsonAsync("/api/v1/admin/privacidade/inventario"))["activeLegalHolds"]!);

        // Liberação: If-Match obrigatório, versão divergente, concorrência entre dois responsáveis e liberação repetida.
        var id = (string)company["id"]!;
        await pp.Api.PostAsync($"{Holds}/{id}/liberar", new { reason = "Encerrado" }).AssertStatusAsync(HttpStatusCode.PreconditionRequired);
        await pp.Api.PostAsync($"{Holds}/{id}/liberar", new { reason = "Encerrado" }, ifMatch: "\"v9\"")
            .AssertStatusAsync(HttpStatusCode.PreconditionFailed, "VERSAO_DESATUALIZADA");
        var pp2 = await AccessHelpers.SignedAsync(env, t, "PP", allBranches: true);
        var results = await Task.WhenAll(
            pp.Api.PostAsync($"{Holds}/{id}/liberar", new { reason = "Encerrado A" }, ifMatch: Tag(company)),
            pp2.Api.PostAsync($"{Holds}/{id}/liberar", new { reason = "Encerrado B" }, ifMatch: Tag(company)));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, r => r.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict);
        var released = await pp.Api.GetJsonAsync($"{Holds}?active=false");
        Assert.Equal(1, (long)released["total"]!);
        var view = released["items"]![0]!;
        Assert.NotNull((string?)view["releasedAt"]);
        await pp.Api.PostAsync($"{Holds}/{id}/liberar", new { reason = "De novo" }, ifMatch: Tag(view)).AssertStatusAsync(HttpStatusCode.Conflict);

        // Hold originado em caso só é liberado pela tratativa.
        var caseId = (string)(await pp.Api.CreateCaseAsync(NewCase("access", "hold.caso@exemplo.test")))["id"]!;
        await pp.Api.ActOkAsync(caseId, "hold");
        var caseHold = (await pp.Api.GetJsonAsync($"{Holds}?active=true&pageSize=100"))["items"]!.AsArray().Single(h => (string?)h!["scope"] == "case")!;
        Assert.Equal(caseId, (string?)caseHold["caseId"]);
        await pp.Api.PostAsync($"{Holds}/{caseHold["id"]}/liberar", new { reason = "x" }, ifMatch: Tag(caseHold))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");

        // Trilha: aplicar e liberar com escopo e categoria, motivo mascarado.
        var trail = await env.AuditOfAsync(t.TenantId, "privacidade.retencao-legal");
        Assert.Equal(3, trail.Count(a => a.Action == LegalHoldService.AuditPlace));
        var release = Assert.Single(trail, a => a.Action == LegalHoldService.AuditRelease);
        Assert.Equal(Guid.Parse(id), release.ResourceId);
        Assert.All(trail, a => Assert.DoesNotContain("123.456.789-09", a.Reason ?? ""));
    }

    [Fact]
    public async Task Holds_require_capability_and_are_isolated_by_tenant()
    {
        var a = await env.Data.TenantAsync();
        var b = await env.Data.TenantAsync();
        var pp = await AccessHelpers.SignedAsync(env, a, "PP", allBranches: true);
        var hold = await (await pp.Api.PostAsync(Holds, new { reason = "Litígio fictício" })).JsonAsync(HttpStatusCode.Created);
        foreach (var role in new[] { "TA", "AU", "OS", "FI" })
        {
            var other = await AccessHelpers.SignedAsync(env, a, role, allBranches: true);
            await other.Api.GetAsync(Holds).AssertStatusAsync(HttpStatusCode.Forbidden, "SEM_PERMISSAO");
            await other.Api.PostAsync(Holds, new { reason = "x" }).AssertStatusAsync(HttpStatusCode.Forbidden);
            await other.Api.PostAsync($"{Holds}/{hold["id"]}/liberar", new { reason = "x" }, ifMatch: Tag(hold)).AssertStatusAsync(HttpStatusCode.Forbidden);
        }
        var foreign = await AccessHelpers.SignedAsync(env, b, "PP", allBranches: true);
        Assert.Equal(0, (long)(await foreign.Api.GetJsonAsync(Holds))["total"]!);
        await foreign.Api.PostAsync($"{Holds}/{hold["id"]}/liberar", new { reason = "x" }, ifMatch: Tag(hold)).AssertStatusAsync(HttpStatusCode.NotFound);
        Assert.True(await env.DbAsync(db => db.LegalHolds.Where(h => h.Id == Guid.Parse((string)hold["id"]!)).Select(h => h.Active).SingleAsync()));
    }

    [Fact]
    public async Task Category_hold_blocks_only_its_category_and_company_hold_blocks_elimination()
    {
        var t = await env.Data.TenantAsync();
        var pp1 = await AccessHelpers.SignedAsync(env, t, "PP", allBranches: true);
        var pp2 = await AccessHelpers.SignedAsync(env, t, "PP", allBranches: true);
        var u = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        var expired = await ExpiredResultAsync(t, u.Membership, t.Client1);
        var runner = _h.Service<RetentionRunner>();

        // Hold de categoria (empresa): retém o resultado e não impede a eliminação de titular.
        var cat = await (await pp1.Api.PostAsync(Holds, new { category = Category, reason = "Perícia fictícia" })).JsonAsync(HttpStatusCode.Created);
        var outcome = (await runner.RunAsync(() => env.MigratorDb(), t.TenantId)).Single(o => o.Category == Category);
        Assert.Equal(1, outcome.Held);
        Assert.True(await ObjectExistsAsync(expired.ObjectKey));

        var titular = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        var elim = (string)(await pp1.Api.CreateCaseAsync(NewCase("elimination", titular.Email)))["id"]!;
        await pp1.Api.ActOkAsync(elim, "verify", evidenceRef: "ATD-H1");
        await pp1.Api.ActOkAsync(elim, "propose", resolution: "Anonimizar");
        await pp2.Api.ActOkAsync(elim, "approve");

        // Hold da empresa toda (sem categoria): bloqueia a eliminação.
        var all = await (await pp1.Api.PostAsync(Holds, new { reason = "Litígio fictício" })).JsonAsync(HttpStatusCode.Created);
        await pp2.Api.ActAsync(elim, "execute").AssertStatusAsync(HttpStatusCode.UnprocessableEntity, "REGRA_VIOLADA");
        Assert.True(await env.DbAsync(db => db.Memberships.Where(m => m.Id == titular.Membership).Select(m => m.Active).SingleAsync()));
        await (await pp1.Api.PostAsync($"{Holds}/{all["id"]}/liberar", new { reason = "Encerrado" }, ifMatch: Tag(all))).JsonAsync(HttpStatusCode.OK);
        await pp2.Api.ActOkAsync(elim, "execute");

        // Liberado o hold de categoria, o expurgo prossegue.
        await (await pp1.Api.PostAsync($"{Holds}/{cat["id"]}/liberar", new { reason = "Perícia concluída" }, ifMatch: Tag(cat))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal(1, (await runner.RunAsync(() => env.MigratorDb(), t.TenantId)).Single(o => o.Category == Category).Purged);
        Assert.False(await ObjectExistsAsync(expired.ObjectKey));
    }

    // ------------------------------------------------------------------ retenção agendada (credencial de runtime)

    private AppDbContext RuntimeDb(Npgsql.NpgsqlDataSource ds)
    {
        var b = new DbContextOptionsBuilder<AppDbContext>();
        Database.Configure(b, ds);
        return new AppDbContext(b.Options, env.Clock);
    }

    private ScheduledRetention Scheduler(TimeProvider? clock = null) =>
        new(_h.Service<RetentionRunner>(), clock ?? env.Clock, NullLogger<ScheduledRetention>.Instance);

    [Fact]
    public async Task Scheduled_pass_runs_as_runtime_once_per_day_respects_hold_and_supports_dry_run()
    {
        var t = await env.Data.TenantAsync();
        var pp = await AccessHelpers.SignedAsync(env, t, "PP", allBranches: true);
        var u = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        var free = await ExpiredResultAsync(t, u.Membership, null);
        var held = await ExpiredResultAsync(t, u.Membership, t.Client1);
        await using var ds = env.RuntimeSource();

        // Simulação: conta candidatos sem expurgar e grava a marca diária de simulação.
        var dry = Assert.Single(await Scheduler().RunPassAsync(ds, () => RuntimeDb(ds), true, Sp, t.TenantId));
        Assert.True(dry.Ran);
        Assert.Equal(2, dry.Purged);
        Assert.True(await ObjectExistsAsync(free.ObjectKey));
        Assert.Equal("expired", await FileStateAsync(free.Id));
        Assert.Empty(await Scheduler().RunPassAsync(ds, () => RuntimeDb(ds), true, Sp, t.TenantId)); // simulação também é diária

        // Execução real com retenção legal do cliente 1 (criada pelo endpoint): só o resultado livre é expurgado.
        await (await pp.Api.PostAsync(Holds, new { clientId = t.Client1, category = Category, reason = "Litígio fictício" })).JsonAsync(HttpStatusCode.Created);
        var real = Assert.Single(await Scheduler().RunPassAsync(ds, () => RuntimeDb(ds), false, Sp, t.TenantId));
        Assert.True(real.Ran);
        Assert.Equal(1, real.Purged);
        Assert.Equal(1, real.Held);
        Assert.False(await ObjectExistsAsync(free.ObjectKey));
        Assert.Equal("removed", await FileStateAsync(free.Id));
        Assert.True(await ObjectExistsAsync(held.ObjectKey));

        // Idempotente no mesmo dia local; no dia seguinte roda de novo (hold ainda ativo: continua retido).
        Assert.Empty(await Scheduler().RunPassAsync(ds, () => RuntimeDb(ds), false, Sp, t.TenantId));
        var tomorrow = new FakeClock(env.Clock.GetUtcNow().AddDays(1));
        var next = Assert.Single(await Scheduler(tomorrow).RunPassAsync(ds, () => RuntimeDb(ds), false, Sp, t.TenantId));
        Assert.Equal(1, next.Held);
        Assert.Equal(0, next.Purged);

        // Trilha: marcas diárias (simulação e reais) com ator de serviço e expurgo por categoria; runtime não altera a trilha.
        var marks = await env.AuditOfAsync(t.TenantId, ScheduledRetention.AuditAction);
        Assert.Equal(3, marks.Count);
        Assert.All(marks, m => Assert.Equal(RetentionRunner.ServiceActor, m.ServiceActor));
        Assert.Single(marks, m => m.Reason == "Simulação agendada de retenção");
        Assert.Contains(await env.AuditOfAsync(t.TenantId, RetentionRunner.AuditAction), a => a.ChangesJson.Contains(Category));
        await using (var db = RuntimeDb(ds))
        {
            var denied = await Assert.ThrowsAnyAsync<Exception>(() => db.InScopeAsync(ScopeValues.System(t.TenantId), () =>
                db.Database.ExecuteSqlRawAsync("DELETE FROM audit.entry WHERE tenant_id = {0}", t.TenantId)));
            Assert.Contains("permission denied", denied.ToString());
        }
    }

    [Fact]
    public async Task Concurrent_scheduled_passes_run_the_tenant_once()
    {
        var t = await env.Data.TenantAsync();
        var u = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        var f = await ExpiredResultAsync(t, u.Membership, null);
        await using var ds = env.RuntimeSource();
        var runs = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ =>
            Task.Run(() => Scheduler().RunPassAsync(ds, () => RuntimeDb(ds), false, Sp, t.TenantId))));
        Assert.Equal(1, runs.SelectMany(r => r).Count(r => r.Ran));
        Assert.Equal("removed", await FileStateAsync(f.Id));
        Assert.Single(await env.AuditOfAsync(t.TenantId, ScheduledRetention.AuditAction));
    }

    [Fact]
    public async Task Schedule_command_runs_once_with_runtime_credential_and_validates_configuration()
    {
        var t = await env.Data.TenantAsync();
        var u = await env.Data.UserAsync(t, "OP", [t.BranchA]);
        var f = await ExpiredResultAsync(t, u.Membership, null);
        var output = new StringWriter();
        var config = new ConfigurationBuilder().Build();
        var code = await AuditoriaModule.RunScheduleAsync(["--once", "--dry-run"], config, env.Options, NullLogger.Instance, output, env.Clock,
            Storage, onlyTenant: t.TenantId);
        Assert.Equal(0, code);
        Assert.Contains("retencao: empresas=1 expurgados=1 retidos=0 falhas=0 (simulação)", output.ToString());
        Assert.Equal("expired", await FileStateAsync(f.Id));

        // Laço diário: após a passada, espera até a próxima hora configurada (espera simulada, cancelada no segundo ciclo).
        var waits = new List<TimeSpan>();
        using var cts = new CancellationTokenSource();
        var loop = await AuditoriaModule.RunScheduleAsync([], config, env.Options, NullLogger.Instance, new StringWriter(), env.Clock, Storage,
            (wait, _) => { waits.Add(wait); cts.Cancel(); return Task.CompletedTask; }, t.TenantId, cts.Token);
        Assert.Equal(0, loop);
        var wait = Assert.Single(waits);
        Assert.InRange(wait, TimeSpan.Zero, TimeSpan.FromDays(1));
        Assert.Equal(ScheduledRetention.NextRun(env.Clock.GetUtcNow(), 3, Sp) - env.Clock.GetUtcNow(), wait);
        Assert.Equal("removed", await FileStateAsync(f.Id));

        var bad = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [RetentionScheduleOptions.Section + ":Hora"] = "25" }).Build();
        Assert.Equal(2, await AuditoriaModule.RunScheduleAsync(["--once"], bad, env.Options, NullLogger.Instance, new StringWriter(), env.Clock, Storage,
            onlyTenant: t.TenantId));
    }
}
