using System.Net;
using LogiFlow.Api.Modules.Indicadores;
using LogiFlow.Tests.Integration.Auditoria;
using LogiFlow.Tests.Integration.Infrastructure;
using LogiFlow.Tests.Integration.Notificacoes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;
using static LogiFlow.Tests.Integration.Entregas.EntregasTestKit;
using static LogiFlow.Tests.Integration.Indicadores.IndicadoresKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;

namespace LogiFlow.Tests.Integration.Indicadores;

/// <summary>M20 · acompanhamento, pausa e retomada de SLA (EP-20-01, EP-20-05/06, TE-20-01) e alerta de risco (M23).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class SlaTests(TestEnvironment env)
{
    /// <summary>
    /// TE-20-01: pausa autorizada por supervisor com motivo da política; a retomada desloca só o prazo efetivo (minutos
    /// elegíveis congelados) e preserva o original. Concorrência (428/412), motivo inválido (400), estado (409), escopo e auditoria.
    /// </summary>
    [Fact]
    public async Task TE_20_01_pause_and_resume_shift_effective_due_and_keep_original()
    {
        var s = await ScenarioAsync(env);
        await PausablePolicyAsync(env, s);
        var shipment = Id(await AcceptedShipmentAsync(s, "SLA-PAUSA-1"));
        var os = s.Os.Api;
        var clock = await ClockOfAsync(os, shipment);
        var id = (string)clock["id"]!;
        var original = (DateTimeOffset)clock["originalDueAt"]!;
        Assert.Equal("active", (string?)clock["status"]);
        Assert.Equal("delivery", (string?)clock["kind"]);
        Assert.Equal(original, (DateTimeOffset)clock["effectiveDueAt"]!);
        Assert.Equal(((DateTimeOffset)clock["startsAt"]!).AddMinutes(480), original);
        var pause = new { reasonCode = "CLIENTE", reason = "Cliente pediu reagendamento fictício" };

        // Operador lê, mas não pausa (indicadores.pause é de supervisão).
        var op = await SignedAsync(env, s.T, "OP", [s.T.BranchA]);
        Assert.Single((await op.Api.GetJsonAsync($"{Sla}?status=active"))["items"]!.AsArray());
        await op.Api.PostAsync($"{Sla}/{id}/pausar", pause, ifMatch: Tag(clock)).AssertStatusAsync(HttpStatusCode.Forbidden);
        // Concorrência e validação.
        await os.PostAsync($"{Sla}/{id}/pausar", pause).AssertStatusAsync(HttpStatusCode.PreconditionRequired);
        await os.PostAsync($"{Sla}/{id}/pausar", pause, ifMatch: "\"v999\"").AssertStatusAsync(HttpStatusCode.PreconditionFailed);
        await os.PostAsync($"{Sla}/{id}/pausar", new { reasonCode = "AUSENTE", reason = "Motivo fora da política" }, ifMatch: Tag(clock))
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        await os.PostAsync($"{Sla}/{id}/pausar", new { reasonCode = "CLIENTE", reason = "x" }, ifMatch: Tag(clock))
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        // Isolamento: operador de outra filial e outro tenant não enxergam o relógio.
        var opB = await SignedAsync(env, s.T, "OP", [s.T.BranchB]);
        Assert.Empty((await opB.Api.GetJsonAsync(Sla))["items"]!.AsArray());
        var other = await ScenarioAsync(env);
        await other.Os.Api.PostAsync($"{Sla}/{id}/pausar", pause, ifMatch: Tag(clock)).AssertStatusAsync(HttpStatusCode.NotFound);

        var paused = await (await os.PostAsync($"{Sla}/{id}/pausar", pause, ifMatch: Tag(clock))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("paused", (string?)paused["status"]);
        Assert.Equal("Aguardando cliente", (string?)paused["pauseReason"]);
        Assert.Equal(original, (DateTimeOffset)paused["effectiveDueAt"]!);
        await os.PostAsync($"{Sla}/{id}/pausar", pause, ifMatch: Tag(paused)).AssertStatusAsync(HttpStatusCode.Conflict);
        Assert.Single((await os.GetJsonAsync($"{Sla}?status=paused"))["items"]!.AsArray());

        // 90 minutos de pausa (início recuado no Arrange; o relógio do teste é compartilhado).
        await env.ExecAsync("UPDATE sla.pause SET starts_at = starts_at - interval '90 minutes' WHERE clock_id = {0}", Guid.Parse(id));
        await os.PostAsync($"{Sla}/{id}/retomar", new { reason = "Cliente respondeu" }).AssertStatusAsync(HttpStatusCode.PreconditionRequired);
        var resumed = await (await os.PostAsync($"{Sla}/{id}/retomar", new { reason = "Cliente respondeu" }, ifMatch: Tag(paused))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("active", (string?)resumed["status"]);
        Assert.Equal(original, (DateTimeOffset)resumed["originalDueAt"]!);
        Assert.Equal(original.AddMinutes(90), (DateTimeOffset)resumed["effectiveDueAt"]!);
        Assert.Equal(90, (int)resumed["pausedMinutes"]!);
        await os.PostAsync($"{Sla}/{id}/retomar", new { reason = "De novo" }, ifMatch: Tag(resumed)).AssertStatusAsync(HttpStatusCode.Conflict);

        var row = await env.QueryAsync(db => db.Set<SlaPause>().SingleAsync(p => p.ClockId == Guid.Parse(id)));
        Assert.Equal(90, row.FrozenMinutes);
        Assert.Equal(s.Os.Membership, row.ActorId);
        Assert.Equal("Cliente respondeu", row.ResumeReason);
        var audit = await env.AuditOfAsync(s.T.TenantId, "indicadores.");
        Assert.Contains(audit, a => a.Action == "indicadores.pause" && a.ResourceId == Guid.Parse(id) && a.ActorId == s.Os.Membership);
        Assert.Contains(audit, a => a.Action == "indicadores.resume" && a.ResourceId == Guid.Parse(id));
        Assert.Contains(audit, a => a.Action == "indicadores.sla.prazo" && a.ResourceId == Guid.Parse(id));
        var ledger = await env.QueryAsync(db => db.ShipmentEvents.Where(e => e.ShipmentId == shipment).Select(e => e.EventType).ToListAsync());
        Assert.Contains("sla-paused", ledger);
        Assert.Contains("sla-resumed", ledger);
    }

    /// <summary>A conclusão da entrega encerra a pausa aberta e grava o prazo efetivo no mesmo commit (prazo nunca fica pausado).</summary>
    [Fact]
    public async Task Delivery_completion_closes_open_pause()
    {
        var d = await DeliveryScenarioAsync(env);
        await PausablePolicyAsync(env, d.S);
        var clock = await ClockOfAsync(d.Os, d.Shipment);
        var id = Guid.Parse((string)clock["id"]!);
        await (await d.Os.PostAsync($"{Sla}/{id}/pausar", new { reasonCode = "CLIENTE", reason = "Aguardando retorno fictício" }, ifMatch: Tag(clock)))
            .JsonAsync(HttpStatusCode.OK);
        await env.ExecAsync("UPDATE sla.pause SET starts_at = starts_at - interval '60 minutes' WHERE clock_id = {0}", id);

        var proof = await ValidProofAsync(env, d);
        await FinishAsync(d.Os, d, FinishBody(d, d.Volumes, Id(proof), env.Clock.GetUtcNow().AddMinutes(-5)));

        var c = await env.QueryAsync(db => db.SlaClocks.SingleAsync(x => x.Id == id));
        var p = await env.QueryAsync(db => db.Set<SlaPause>().SingleAsync(x => x.ClockId == id));
        Assert.Equal("completed", c.Status);
        Assert.NotNull(p.EndsAt);
        Assert.True(p.FrozenMinutes > 0);
        Assert.Equal(p.FrozenMinutes, c.PausedMinutes);
        Assert.True(c.EffectiveDueAt > c.OriginalDueAt);
        await d.Os.PostAsync($"{Sla}/{id}/retomar", new { reason = "Tarde demais" }, ifMatch: $"\"v{c.Version}\"").AssertStatusAsync(HttpStatusCode.Conflict);
    }

    /// <summary>Alerta de risco: um evento sla.risco por prazo efetivo (deduplicado), projeção "em risco" na lista.</summary>
    [Fact]
    public async Task Risk_alert_is_published_once_per_effective_due()
    {
        var s = await ScenarioAsync(env);
        await PausablePolicyAsync(env, s);
        var shipment = Id(await AcceptedShipmentAsync(s, "SLA-RISCO-1"));
        var clock = await ClockOfAsync(s.Os.Api, shipment);
        var id = Guid.Parse((string)clock["id"]!);
        await env.ExecAsync("UPDATE sla.clock SET risk_at = {0} WHERE id = {1}", env.Clock.GetUtcNow().AddMinutes(-1), id);

        var sweeper = env.Factory.Services.GetRequiredService<SlaAlertSweeper>();
        Assert.True(await sweeper.RunOnceAsync() >= 1);
        await sweeper.RunOnceAsync();
        var events = await OutboxPayloadsAsync(env, SlaAlertSweeper.EventType, shipment);
        Assert.Single(events);
        Assert.Contains(id.ToString(), events[0]);
        Assert.NotNull(await env.QueryAsync(db => db.SlaClocks.Where(x => x.Id == id).Select(x => x.AlertedAt).SingleAsync()));
        var atRisk = await s.Os.Api.GetJsonAsync($"{Sla}?status=at-risk");
        Assert.Equal(id.ToString(), (string?)atRisk["items"]!.AsArray().Single()!["id"]);
        Assert.Equal("at-risk", (string?)atRisk["items"]![0]!["status"]);
        // Filtro inválido e filial fora do alcance → 400.
        await s.Os.Api.GetAsync($"{Sla}?status=quase").AssertStatusAsync(HttpStatusCode.BadRequest);
        var op = await SignedAsync(env, s.T, "OP", [s.T.BranchA]);
        await op.Api.GetAsync($"{Sla}?branchId={s.T.BranchB}").AssertStatusAsync(HttpStatusCode.BadRequest);
    }
}
