using System.Net;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;

namespace LogiFlow.Tests.Integration.Cadastros;

/// <summary>M25 · política da empresa, calendários e motivos (EP-25-01..08, TE-25-01) e M20 · política de SLA (EP-20-02..04).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class ConfiguracoesTests(TestEnvironment env)
{
    private static object Settings(int bulkLimit = 500, bool allowException = false, string travelFactor = "1.30") => new
    {
        allowCoverageException = allowException, redeliveryRequestHours = 48, maxExtraAttempts = 1, maxBackdateHours = 72,
        billingTrigger = "completion", bulkLimit, travelFactor, travelSpeedKmh = "22.00", defaultStopMinutes = 8,
    };

    private static object Reason(string code, string category = "sla", bool active = true, string label = "Aguardando cliente") => new
    {
        code, category, severity = 2, label, publicLabel = "Aguardando você", requiresEvidence = false, blocksProgress = true, active,
        reason = "Cadastro fictício",
    };

    private async Task<T> AsSystemAsync<T>(TenantSeed t, Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = env.Factory.Services.CreateAsyncScope();
        var rc = scope.ServiceProvider.GetRequiredService<RequestContext>();
        rc.TenantId = t.TenantId;
        rc.Portal = "system";
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.InScopeAsync(ScopeValues.System(t.TenantId), () => work(scope.ServiceProvider));
    }

    /// <summary>EP-25-01/02: versão nova com idempotência, limites e diff; próxima versão prevista; só TA publica.</summary>
    [Fact]
    public async Task Settings_versions_are_idempotent_bounded_and_audited()
    {
        var t = await env.Data.TenantAsync();
        var ta = await SignedAsync(env, t, "TA", allBranches: true);
        const string url = "/api/v1/admin/configuracoes/operacao/versoes";
        var now = env.Clock.GetUtcNow();

        await ta.Api.GetAsync("/api/v1/admin/configuracoes/operacao").AssertStatusAsync(HttpStatusCode.NotFound);
        await ta.Api.PostAsync(url, new { settings = Settings(), effectiveAt = now, reason = "Inicial" }, idempotent: false)
            .AssertStatusAsync((HttpStatusCode)428);
        await ta.Api.PostAsync(url, new { settings = Settings(bulkLimit: 501), effectiveAt = now, reason = "Inicial" })
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        await ta.Api.PostAsync(url, new { settings = Settings(travelFactor: "1.234"), effectiveAt = now, reason = "Inicial" })
            .AssertStatusAsync(HttpStatusCode.BadRequest);

        var key = Guid.NewGuid();
        var body = new { settings = Settings(), effectiveAt = now, reason = "Política inicial fictícia" };
        var first = await (await ta.Api.PostAsync(url, body, key: key)).JsonAsync(HttpStatusCode.Created);
        var replay = await (await ta.Api.PostAsync(url, body, key: key)).JsonAsync(HttpStatusCode.Created);
        Assert.Equal((string?)first["id"], (string?)replay["id"]);
        await ta.Api.PostAsync(url, new { settings = Settings(bulkLimit: 100), effectiveAt = now, reason = "Outro" }, key: key)
            .AssertStatusAsync(HttpStatusCode.Conflict, "CHAVE_REUTILIZADA");

        var next = await (await ta.Api.PostAsync(url, new { settings = Settings(allowException: true), effectiveAt = now.AddDays(1), reason = "Exceção liberada" }))
            .JsonAsync(HttpStatusCode.Created);
        Assert.Equal(2, (int)next["revision"]!);
        Assert.Contains(next["changes"]!.AsArray(), c => (string?)c!["field"] == "allowCoverageException" && (string?)c["after"] == "true");
        // Vigência anterior à última → 400.
        await ta.Api.PostAsync(url, new { settings = Settings(), effectiveAt = now.AddHours(1), reason = "Fora de ordem" })
            .AssertStatusAsync(HttpStatusCode.BadRequest);

        var current = await ta.Api.GetJsonAsync("/api/v1/admin/configuracoes/operacao");
        Assert.Equal(1, (int)current["revision"]!);
        Assert.Equal(2, (int)current["upcoming"]!["revision"]!);
        Assert.False((bool)current["settings"]!["allowCoverageException"]!);

        var os = await SignedAsync(env, t, "OS", allBranches: true);
        Assert.Equal(1, (int)(await os.Api.GetJsonAsync("/api/v1/admin/configuracoes/operacao"))["revision"]!);
        await os.Api.PostAsync(url, new { settings = Settings(), effectiveAt = now.AddDays(2), reason = "x" }).AssertStatusAsync(HttpStatusCode.Forbidden);

        var snapshot = await AsSystemAsync(t, sp => sp.GetRequiredService<IOperationalSettings>().ResolveAsync(now.AddDays(2), default));
        Assert.True(snapshot.AllowCoverageException);
        Assert.Equal(1.30m, snapshot.TravelFactor);

        await using var db = env.MigratorDb();
        Assert.Equal(2, await db.Audit.AsNoTracking().CountAsync(a => a.TenantId == t.TenantId && a.Action == "configuracoes.settings.publish"));
    }

    /// <summary>TE-25-01: alterar horário cria versão que vale para novas operações; o instante anterior mantém o calendário antigo.</summary>
    [Fact]
    public async Task TE_25_01_calendar_change_creates_version_and_affects_only_new_operations()
    {
        var t = await env.Data.TenantAsync();
        var os = await SignedAsync(env, t, "OS", allBranches: true);
        var now = env.Clock.GetUtcNow();
        var policyId = Guid.NewGuid();
        await CreateAsync(os.Api, $"/api/v1/admin/politicas-sla/{policyId}", Policy(t.CalendarId, now, minutes: 120, alert: 60));

        var original = await os.Api.GetJsonAsync($"/api/v1/admin/calendarios/{t.CalendarId}");
        Assert.Equal("current", (string?)original["status"]);
        Assert.Equal(2, original["branchIds"]!.AsArray().Count);

        // Mesmo código, nova versão daqui a uma hora: abre às 10h.
        var at = now.AddHours(1);
        var v2 = Guid.NewGuid();
        var created = await CreateAsync(os.Api, $"/api/v1/admin/calendarios/{v2}", Calendar("PADRAO", at, opens: "10:00"));
        Assert.Equal(2, (int)created["revision"]!);
        Assert.Equal("scheduled", (string?)created["status"]);
        Assert.Equal(2, created["branchIds"]!.AsArray().Count);
        // Versão vigente é imutável; nova versão sem janela é rejeitada para calendário usado por SLA útil.
        await os.Api.PutAsync($"/api/v1/admin/calendarios/{t.CalendarId}", Calendar("PADRAO", now.AddDays(1)), ifMatch: Tag(original))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");
        var empty = new { code = "PADRAO", name = "Sem expediente", effectiveAt = now.AddDays(2), reason = "x", holidays = Array.Empty<DateOnly>(), weekdays = Array.Empty<object>() };
        await os.Api.PutAsync($"/api/v1/admin/calendarios/{Guid.NewGuid()}", empty, createOnly: true).AssertStatusAsync((HttpStatusCode)422);
        // Janela invertida → 400 por campo.
        var invalid = await os.Api.PutAsync($"/api/v1/admin/calendarios/{Guid.NewGuid()}", Calendar("OUTRO", now, opens: "19:00"), createOnly: true);
        Assert.Equal("/weekdays/0/windows/0/closesAt", (string?)(await invalid.JsonAsync(HttpStatusCode.BadRequest))["errors"]![0]!["field"]);

        // Prazo de 120 min úteis a partir de uma segunda às 08h (fuso da filial): antes da versão 2 → 10h; depois → 12h.
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
        var localNow = TimeZoneInfo.ConvertTime(now, zone);
        var monday = localNow.Date.AddDays(((int)DayOfWeek.Monday - (int)localNow.DayOfWeek + 7) % 7 + 7);
        var start = new DateTimeOffset(monday.AddHours(8), zone.GetUtcOffset(monday));
        var (before, after) = await AsSystemAsync(t, async sp =>
        {
            var catalog = sp.GetRequiredService<ISlaPolicyCatalog>();
            var old = await catalog.ResolveAsync(policyId, now, default);
            var fresh = await catalog.ResolveAsync(policyId, at, default);
            return (old!.DueAt(start, zone), fresh!.DueAt(start, zone));
        });
        Assert.Equal(start.AddHours(2), before);
        Assert.Equal(start.AddHours(4), after);
    }

    /// <summary>TE-25-01 (motivos): publicação versiona e preserva histórico; inativo não é selecionável em nova política.</summary>
    [Fact]
    public async Task Reasons_keep_history_and_inactive_reason_is_not_selectable()
    {
        var t = await env.Data.TenantAsync();
        var os = await SignedAsync(env, t, "OS", allBranches: true);
        var now = env.Clock.GetUtcNow();
        var id = Guid.NewGuid();
        var r = await CreateAsync(os.Api, $"/api/v1/admin/motivos/{id}", Reason("AGUARDA-CLIENTE"));
        Assert.Equal(1, (int)r["revision"]!);
        await os.Api.PutAsync($"/api/v1/admin/motivos/{Guid.NewGuid()}", Reason("AGUARDA-CLIENTE"), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.Conflict, "REFERENCIA_DUPLICADA");
        await os.Api.PutAsync($"/api/v1/admin/motivos/{Guid.NewGuid()}", Reason("X1", category: "outra"), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);

        var p = await CreateAsync(os.Api, $"/api/v1/admin/politicas-sla/{Guid.NewGuid()}", Policy(t.CalendarId, now, code: "COM-PAUSA", pause: ["AGUARDA-CLIENTE"]));
        Assert.Equal(["AGUARDA-CLIENTE"], p["pauseCodes"]!.AsArray().Select(x => (string?)x));

        var renamed = await (await os.Api.PutAsync($"/api/v1/admin/motivos/{id}", Reason("AGUARDA-CLIENTE", label: "Aguardando retorno"), ifMatch: Tag(r)))
            .JsonAsync(HttpStatusCode.OK);
        Assert.Equal(2, (int)renamed["revision"]!);
        await os.Api.PutAsync($"/api/v1/admin/motivos/{id}", Reason("OUTRO-CODIGO"), ifMatch: Tag(renamed)).AssertStatusAsync(HttpStatusCode.BadRequest);
        var inactive = await (await os.Api.PutAsync($"/api/v1/admin/motivos/{id}", Reason("AGUARDA-CLIENTE", active: false, label: "Aguardando retorno"),
            ifMatch: Tag(renamed))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal(3, (int)inactive["revision"]!);

        await os.Api.PutAsync($"/api/v1/admin/politicas-sla/{Guid.NewGuid()}", Policy(t.CalendarId, now, code: "NOVA", pause: ["AGUARDA-CLIENTE"]), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        Assert.Equal(1, (long)(await os.Api.GetJsonAsync("/api/v1/admin/motivos?category=sla&active=false"))["total"]!);
        var resolved = await AsSystemAsync(t, sp => sp.GetRequiredService<IReasonCatalog>().ResolveAsync("AGUARDA-CLIENTE", default));
        Assert.False(resolved!.Active);
        Assert.Equal(3, resolved.Revision);

        await using var db = env.MigratorDb();
        var history = await db.ReasonHistory.AsNoTracking().Where(h => h.ReasonId == id).OrderBy(h => h.Revision).ToListAsync();
        Assert.Equal([1, 2, 3], history.Select(h => h.Revision));
        Assert.Equal("Aguardando cliente", history[0].Label);
        Assert.Contains("configuracoes.reason.deactivate",
            await db.Audit.AsNoTracking().Where(a => a.ResourceId == id).Select(a => a.Action).ToListAsync());
    }

    /// <summary>EP-20-04: validações da política de SLA e escopo de tenant.</summary>
    [Fact]
    public async Task Sla_policy_validation_and_isolation()
    {
        var t = await env.Data.TenantAsync();
        var other = await env.Data.TenantAsync();
        var os = await SignedAsync(env, t, "OS", allBranches: true);
        var now = env.Clock.GetUtcNow();
        await os.Api.PutAsync($"/api/v1/admin/politicas-sla/{Guid.NewGuid()}", Policy(t.CalendarId, now, minutes: 60, alert: 60), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        await os.Api.PutAsync($"/api/v1/admin/politicas-sla/{Guid.NewGuid()}", Policy(t.CalendarId, now, mode: "lunar"), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        await os.Api.PutAsync($"/api/v1/admin/politicas-sla/{Guid.NewGuid()}", Policy(other.CalendarId, now), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        await os.Api.PutAsync($"/api/v1/admin/politicas-sla/{Guid.NewGuid()}", Policy(t.CalendarId, now, pause: ["INEXISTENTE"]), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        var id = Guid.NewGuid();
        var p = await CreateAsync(os.Api, $"/api/v1/admin/politicas-sla/{id}", Policy(t.CalendarId, now, mode: "elapsed", minutes: 1440, alert: 60));
        Assert.Equal("current", (string?)p["status"]);

        var osB = await SignedAsync(env, other, "OS", allBranches: true);
        await osB.Api.GetAsync($"/api/v1/admin/politicas-sla/{id}").AssertStatusAsync(HttpStatusCode.NotFound);
        Assert.Equal(0, (long)(await osB.Api.GetJsonAsync("/api/v1/admin/politicas-sla"))["total"]!);
        var op = await SignedAsync(env, t, "OP", [t.BranchA]);
        await op.Api.GetAsync("/api/v1/admin/politicas-sla").AssertStatusAsync(HttpStatusCode.Forbidden);
        Assert.Equal(1, (long)(await os.Api.GetJsonAsync("/api/v1/admin/calendarios"))["total"]!);
    }
}
