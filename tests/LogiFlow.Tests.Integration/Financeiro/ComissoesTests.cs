using System.Net;
using System.Text.Json.Nodes;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Entregas;
using LogiFlow.Api.Modules.Financeiro;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;
using static LogiFlow.Tests.Integration.Financeiro.FinanceiroTestKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;

namespace LogiFlow.Tests.Integration.Financeiro;

/// <summary>M22 · políticas, lançamentos, simulação, acertos e compensações (TE-22-01, TE-22-02, RN-22-01..03, NT-06).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class ComissoesTests(TestEnvironment env)
{
    private async Task<JsonNode> PolicyAsync(FinScenario f, object body) =>
        await CreateAsync(f.Fi.Api, $"/api/v1/admin/politicas-comissao/{Guid.NewGuid()}", body);

    /// <summary>Entregas reais (PK-09) de N encomendas pelo mesmo entregador; devolve (entregador, encomendas).</summary>
    private async Task<(Guid Courier, List<Guid> Shipments)> DeliveriesAsync(FinScenario f, int count, string suffix)
    {
        var (courier, _) = await FleetAsync(env, f.S.Os.Api, f.T.BranchA, suffix);
        var ships = new List<Guid>();
        for (var i = 0; i < count; i++)
        {
            var sid = Id(await AcceptedShipmentAsync(f.S, $"COM-{suffix}-{i}"));
            await AttemptAsync(env, f.T, sid, courier, success: true, env.Clock.GetUtcNow());
            ships.Add(sid);
        }
        await SyncAsync(f.Fi.Api, f.T.Client1);
        return (courier, ships);
    }

    private static async Task<List<JsonNode>> CommissionsAsync(ApiClient api, Guid courier, string? status = null) =>
        (await api.GetJsonAsync($"/api/v1/admin/comissoes?courierId={courier}&pageSize=100" + (status is null ? "" : $"&status={status}")))["items"]!
        .AsArray().Select(x => x!).ToList();

    private static object SettlementBody(FinScenario f, Guid courier, IEnumerable<Guid> ids) => new
    {
        branchId = f.T.BranchA, courierId = courier, period = Period(f.Today.AddDays(-5), f.Today.AddDays(5)), commissionIds = ids.ToArray(),
    };

    /// <summary>TE-22-01 · R$ 3 por entrega (fixo) e 10% de base R$ 50 (simulação); replay do evento não duplica; sem política → pendência.</summary>
    [Fact]
    public async Task TE_22_01_fixed_and_percentage_policies_explain_and_replay_does_not_duplicate()
    {
        var f = await SetupAsync(env);
        // Sem política: pendência de configuração (valor zero, não pagável).
        var (courier, ships) = await DeliveriesAsync(f, 1, "5");
        var pending = (await CommissionsAsync(f.Fi.Api, courier)).Single();
        Assert.Equal("pending", (string?)pending["status"]);
        Assert.Equal("0.00", (string?)pending["amount"]);

        var now = env.Clock.GetUtcNow();
        // Vigência retroativa é recusada; a política vale a partir de agora (sem recalcular eventos anteriores).
        await f.Fi.Api.PutAsync($"/api/v1/admin/politicas-comissao/{Guid.NewGuid()}",
            PolicyBody(null, null, "delivery", "fixed", "3.00", null, now.AddDays(-1)), createOnly: true).AssertStatusAsync(HttpStatusCode.BadRequest);
        var policy = await PolicyAsync(f, PolicyBody(null, null, "delivery", "fixed", "3.00", null, now.AddSeconds(1)));
        Assert.Equal(1, (int)policy["revision"]!);
        Assert.Equal("scheduled", (string?)policy["situation"]);
        env.Clock.Advance(TimeSpan.FromSeconds(2));
        now = env.Clock.GetUtcNow();
        await SyncAsync(f.Fi.Api, f.T.Client1);
        Assert.Equal("pending", (string?)(await CommissionsAsync(f.Fi.Api, courier)).Single()["status"]);

        // Nova entrega do mesmo entregador sob a política: R$ 3,00 com fórmula explicada.
        var second = Id(await AcceptedShipmentAsync(f.S, "COM-5-x"));
        await AttemptAsync(env, f.T, second, courier, success: true, now);
        await SyncAsync(f.Fi.Api, f.T.Client1);
        var row = (await CommissionsAsync(f.Fi.Api, courier, "eligible")).Single();
        Assert.Equal("3.00", (string?)row["amount"]);
        Assert.Equal(second.ToString(), (string?)row["shipmentId"]);
        Assert.Contains("Fixo R$ 3.00", (string?)row["formula"]);
        // Replay: sincronizações repetidas não duplicam nem recalculam.
        await SyncAsync(f.Fi.Api, f.T.Client1);
        await SyncAsync(f.Fi.Api, f.T.Client1);
        Assert.Equal(2, (await CommissionsAsync(f.Fi.Api, courier)).Count);
        _ = ships;

        var quote = await (await f.Fi.Api.PostAsync("/api/v1/admin/comissoes/simular",
            new { courierId = courier, branchId = f.T.BranchA, eventType = "delivery", occurredAt = now, @base = "50.00", unitCount = 1 }, idempotent: false))
            .JsonAsync(HttpStatusCode.OK);
        Assert.Equal("3.00", (string?)quote["amount"]);
        // Entregador exato com 10% vence a regra geral.
        await PolicyAsync(f, PolicyBody(f.T.BranchA, courier, "delivery", "percentage", null, "10", now.AddSeconds(1)));
        env.Clock.Advance(TimeSpan.FromSeconds(2));
        quote = await (await f.Fi.Api.PostAsync("/api/v1/admin/comissoes/simular",
            new { courierId = courier, branchId = f.T.BranchA, eventType = "delivery", occurredAt = env.Clock.GetUtcNow(), @base = "50.00", unitCount = 1 },
            idempotent: false)).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("5.00", (string?)quote["amount"]);
        Assert.Equal("percentage", (string?)quote["mode"]);
        var none = await (await f.Fi.Api.PostAsync("/api/v1/admin/comissoes/simular",
            new { courierId = courier, branchId = f.T.BranchA, eventType = "attempt", occurredAt = env.Clock.GetUtcNow(), @base = "50.00", unitCount = 1 },
            idempotent: false)).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("no-policy", (string?)none["pendingReason"]);
    }

    /// <summary>Política versionada: sem sobreposição, sem retroatividade, nova versão encerra a anterior; escopo e capacidades.</summary>
    [Fact]
    public async Task Policy_versions_overlap_retroactivity_scope_and_capabilities()
    {
        var f = await SetupAsync(env);
        var now = env.Clock.GetUtcNow();
        var v1 = await PolicyAsync(f, PolicyBody(f.T.BranchA, null, "pickup", "fixed", "2.00", null, now.AddMinutes(10)));
        await f.Fi.Api.PutAsync($"/api/v1/admin/politicas-comissao/{Guid.NewGuid()}",
            PolicyBody(f.T.BranchA, null, "pickup", "fixed", "2.00", null, now.AddHours(-1)), createOnly: true).AssertStatusAsync(HttpStatusCode.BadRequest);
        await f.Fi.Api.PutAsync($"/api/v1/admin/politicas-comissao/{Guid.NewGuid()}",
            PolicyBody(f.T.BranchA, null, "pickup", "fixed", "2.00", "5", now.AddMinutes(10)), createOnly: true).AssertStatusAsync(HttpStatusCode.BadRequest);
        await f.Fi.Api.PutAsync($"/api/v1/admin/politicas-comissao/{Guid.NewGuid()}",
            PolicyBody(f.T.BranchA, null, "pickup", "percentage", null, "101", now.AddMinutes(10)), createOnly: true).AssertStatusAsync(HttpStatusCode.BadRequest);
        // Versão nova posterior encerra a aberta anterior no seu início.
        var v2 = await PolicyAsync(f, PolicyBody(f.T.BranchA, null, "pickup", "percentage", null, "7.5", now.AddDays(1)));
        Assert.Equal(2, (int)v2["revision"]!);
        var closed = await f.Fi.Api.GetJsonAsync($"/api/v1/admin/politicas-comissao/{Id(v1)}");
        Assert.NotNull(closed["until"]);
        // Sobreposição explícita na mesma chave → 409.
        await f.Fi.Api.PutAsync($"/api/v1/admin/politicas-comissao/{Guid.NewGuid()}",
            PolicyBody(f.T.BranchA, null, "pickup", "fixed", "1.00", null, now.AddMinutes(20), now.AddHours(30)), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.Conflict, "DEPENDENCIA_ATIVA");
        // Versão futura e sem uso é editável (If-Match); chave não muda.
        var edited = await (await f.Fi.Api.PutAsync($"/api/v1/admin/politicas-comissao/{Id(v2)}",
            PolicyBody(f.T.BranchA, null, "pickup", "percentage", null, "8", now.AddDays(1)), ifMatch: Tag(v2))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("8", (string?)edited["pct"]);
        await f.Fi.Api.PutAsync($"/api/v1/admin/politicas-comissao/{Id(v2)}",
            PolicyBody(f.T.BranchB, null, "pickup", "percentage", null, "8", now.AddDays(1)), ifMatch: Tag(edited)).AssertStatusAsync(HttpStatusCode.Conflict);
        await f.Fi.Api.PutAsync($"/api/v1/admin/politicas-comissao/{Id(v2)}",
            PolicyBody(f.T.BranchA, null, "pickup", "percentage", null, "9", now.AddDays(1)), ifMatch: Tag(v2)).AssertStatusAsync(HttpStatusCode.PreconditionFailed);

        var list = await f.Fi.Api.GetJsonAsync("/api/v1/admin/politicas-comissao?eventType=pickup");
        Assert.Equal(2, list["items"]!.AsArray().Count);
        // Filial restrita: não cria política geral e não vê a da outra filial.
        var fiB = await SignedAsync(env, f.T, "FI", branches: [f.T.BranchB]);
        await fiB.Api.PutAsync($"/api/v1/admin/politicas-comissao/{Guid.NewGuid()}",
            PolicyBody(null, null, "delivery", "fixed", "1.00", null, now.AddMinutes(5)), createOnly: true).AssertStatusAsync(HttpStatusCode.Forbidden);
        Assert.Empty((await fiB.Api.GetJsonAsync("/api/v1/admin/politicas-comissao"))["items"]!.AsArray());
        await fiB.Api.GetAsync($"/api/v1/admin/politicas-comissao/{Id(v1)}").AssertStatusAsync(HttpStatusCode.NotFound);
        var au = await SignedAsync(env, f.T, "AU", allBranches: true);
        Assert.Equal(2, (await au.Api.GetJsonAsync("/api/v1/admin/politicas-comissao"))["items"]!.AsArray().Count);
        await au.Api.PutAsync($"/api/v1/admin/politicas-comissao/{Guid.NewGuid()}",
            PolicyBody(null, null, "delivery", "fixed", "1.00", null, now.AddMinutes(5)), createOnly: true).AssertStatusAsync(HttpStatusCode.Forbidden);
        var op = await SignedAsync(env, f.T, "OP", branches: [f.T.BranchA]);
        await op.Api.GetAsync("/api/v1/admin/comissoes").AssertStatusAsync(HttpStatusCode.Forbidden);
        await op.Api.GetAsync("/api/v1/admin/acertos").AssertStatusAsync(HttpStatusCode.Forbidden);
    }

    /// <summary>
    /// TE-22-02: o mesmo evento não entra em dois lotes simultâneos; fechar → aprovar (outra pessoa) → pagar com
    /// referência única. Reversão de comissão paga gera ajuste no próximo acerto, mantém o pagamento original e total
    /// negativo vira saldo transportado. Compensações cumulativas não excedem a origem.
    /// </summary>
    [Fact]
    public async Task TE_22_02_settlement_lifecycle_concurrency_compensation_and_balance_carry()
    {
        var f = await SetupAsync(env);
        await PolicyAsync(f, PolicyBody(null, null, "delivery", "fixed", "3.00", null, env.Clock.GetUtcNow().AddSeconds(1)));
        env.Clock.Advance(TimeSpan.FromSeconds(2));
        var (courier, _) = await DeliveriesAsync(f, 2, "6");
        var eligible = await CommissionsAsync(f.Fi.Api, courier, "eligible");
        Assert.Equal(2, eligible.Count);
        var ids = eligible.Select(Id).ToList();

        // Lotes simultâneos com o mesmo evento: um vence.
        var r = await Task.WhenAll(
            f.Fi.Api.PostAsync("/api/v1/admin/acertos", SettlementBody(f, courier, ids)),
            f.Fi2.Api.PostAsync("/api/v1/admin/acertos", new
            {
                branchId = f.T.BranchA, courierId = courier, period = Period(f.Today.AddDays(-4), f.Today.AddDays(5)), commissionIds = new[] { ids[0] },
            }));
        Assert.Single(r, x => x.StatusCode == HttpStatusCode.Created);
        Assert.Single(r, x => x.StatusCode is (HttpStatusCode)422 or HttpStatusCode.Conflict);
        var draft = JsonNode.Parse(await r.Single(x => x.StatusCode == HttpStatusCode.Created).Content.ReadAsStringAsync())!;
        if (draft["items"]!.AsArray().Count == 1)
        {
            await (await f.Fi.Api.PostAsync($"/api/v1/admin/acertos/{Id(draft)}/descartar-rascunho", new { reason = "Refazer com todos os itens" },
                ifMatch: Tag(draft))).JsonAsync(HttpStatusCode.OK);
            draft = await (await f.Fi.Api.PostAsync("/api/v1/admin/acertos", SettlementBody(f, courier, ids))).JsonAsync(HttpStatusCode.Created);
        }
        Assert.Equal("6.00", (string?)draft["total"]);
        var sid = Id(draft);

        var closed = await (await f.Fi.Api.PostAsync($"/api/v1/admin/acertos/{sid}/fechar", null, ifMatch: Tag(draft))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("closed", (string?)closed["status"]);
        Assert.All(closed["items"]!.AsArray(), i => Assert.Equal("committed", (string?)i!["status"]));
        await f.Fi.Api.PostAsync($"/api/v1/admin/acertos/{sid}/aprovar", new { reason = "Aprovação própria" }, ifMatch: Tag(closed))
            .AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        var approved = await (await f.Fi2.Api.PostAsync($"/api/v1/admin/acertos/{sid}/aprovar", new { reason = "Conferido" }, ifMatch: Tag(closed)))
            .JsonAsync(HttpStatusCode.OK);
        Assert.Equal("approved", (string?)approved["status"]);
        var payBody = new { paidAt = env.Clock.GetUtcNow(), method = "pix", externalRef = "ACERTO-FICT-1" };
        var key = Guid.NewGuid();
        var paid = await (await f.Fi.Api.PostAsync($"/api/v1/admin/acertos/{sid}/pagar", payBody, key: key, ifMatch: Tag(approved))).JsonAsync(HttpStatusCode.OK);
        var replay = await (await f.Fi.Api.PostAsync($"/api/v1/admin/acertos/{sid}/pagar", payBody, key: key, ifMatch: Tag(approved))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("paid", (string?)paid["status"]);
        Assert.Equal((long)paid["version"]!, (long)replay["version"]!);
        Assert.All(paid["items"]!.AsArray(), i => Assert.Equal("paid", (string?)i!["status"]));

        // Compensação de comissão paga: lançamento separado, pagamento original intacto.
        var comp = await (await f.Fi.Api.PostAsync($"/api/v1/admin/comissoes/{ids[0]}/compensar", new { amount = "3.00", reason = "Entrega compensada (M16)" }))
            .JsonAsync(HttpStatusCode.OK);
        Assert.Equal("compensation", (string?)comp["eventType"]);
        Assert.Equal("-3.00", (string?)comp["amount"]);
        Assert.Equal("eligible", (string?)comp["status"]);
        await f.Fi.Api.PostAsync($"/api/v1/admin/comissoes/{ids[0]}/compensar", new { amount = "0.01", reason = "Além do valor de origem" })
            .AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        Assert.Equal("paid", (string?)(await f.Fi.Api.GetJsonAsync($"/api/v1/admin/acertos/{sid}"))["status"]);

        // Próximo acerto só com a compensação: total negativo → saldo transportado.
        var next = await (await f.Fi.Api.PostAsync("/api/v1/admin/acertos", SettlementBody(f, courier, [Id(comp)]))).JsonAsync(HttpStatusCode.Created);
        Assert.Equal("-3.00", (string?)next["total"]);
        next = await (await f.Fi.Api.PostAsync($"/api/v1/admin/acertos/{Id(next)}/fechar", null, ifMatch: Tag(next))).JsonAsync(HttpStatusCode.OK);
        next = await (await f.Fi2.Api.PostAsync($"/api/v1/admin/acertos/{Id(next)}/aprovar", new { reason = "Saldo a compensar" }, ifMatch: Tag(next)))
            .JsonAsync(HttpStatusCode.OK);
        Assert.Equal("balance-carried", (string?)next["status"]);
        var carry = Guid.Parse((string)next["carryCommissionId"]!);
        var carried = (await CommissionsAsync(f.Fi.Api, courier, "eligible")).Single(c => Id(c) == carry);
        Assert.Equal("balance-carry", (string?)carried["eventType"]);
        Assert.Equal("-3.00", (string?)carried["amount"]);

        await using var db = env.MigratorDb();
        Assert.Equal(1, await db.Settlements.CountAsync(s => s.TenantId == f.T.TenantId && s.ExternalRef == "ACERTO-FICT-1"));
        Assert.True(await db.SecurityEvents.AnyAsync(e => e.EventType == "comissoes-dual-control" && e.Outcome == "denied"));
        Assert.Equal(2, await db.Audit.CountAsync(a => a.TenantId == f.T.TenantId && a.Action == "comissoes.approve" && a.Outcome == "success"));
        Assert.Equal(1, await db.Audit.CountAsync(a => a.TenantId == f.T.TenantId && a.Action == "comissoes.pay"));
    }

    /// <summary>
    /// Integração real com o PK-09: desfecho compensado reverte comissão elegível (retirando do rascunho) e a guarda
    /// financeira aponta comissão já comprometida antes da compensação (RN-16-03).
    /// </summary>
    [Fact]
    public async Task Compensated_outcome_reverses_unpaid_commission_and_guard_reports_committed_ones()
    {
        var f = await SetupAsync(env);
        await PolicyAsync(f, PolicyBody(null, null, "delivery", "fixed", "4.00", null, env.Clock.GetUtcNow().AddSeconds(1)));
        env.Clock.Advance(TimeSpan.FromSeconds(2));
        var (courier, ships) = await DeliveriesAsync(f, 2, "7");
        var rows = await CommissionsAsync(f.Fi.Api, courier, "eligible");
        var draft = await (await f.Fi.Api.PostAsync("/api/v1/admin/acertos", SettlementBody(f, courier, rows.Select(Id)))).JsonAsync(HttpStatusCode.Created);
        Assert.Equal("8.00", (string?)draft["total"]);

        // Compensação do desfecho da 1ª encomenda (volumes inativos) → comissão revertida e retirada do rascunho.
        await using (var db0 = env.MigratorDb())
        {
            var attempt = await db0.DeliveryAttempts.SingleAsync(a => a.TenantId == f.T.TenantId && a.ShipmentId == ships[0]);
            await CompensateAttemptAsync(env, f.T, attempt.Id);
        }
        await SyncAsync(f.Fi.Api, f.T.Client1);
        var detail = await f.Fi.Api.GetJsonAsync($"/api/v1/admin/acertos/{Id(draft)}");
        Assert.Equal("4.00", (string?)detail["total"]);
        Assert.Single(detail["items"]!.AsArray());
        Assert.Contains(await CommissionsAsync(f.Fi.Api, courier, "reversed"), c => (string?)c["shipmentId"] == ships[0].ToString());

        // Fechado: a guarda financeira do PK-09 aponta a comissão comprometida da 2ª encomenda.
        await (await f.Fi.Api.PostAsync($"/api/v1/admin/acertos/{Id(draft)}/fechar", null, ifMatch: Tag(detail))).JsonAsync(HttpStatusCode.OK);
        await using var scope = env.Factory.Services.CreateAsyncScope();
        var rc = scope.ServiceProvider.GetRequiredService<RequestContext>();
        rc.TenantId = f.T.TenantId;
        rc.Portal = "system";
        rc.AllBranches = true;
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var guard = scope.ServiceProvider.GetRequiredService<IExecutionFinancialGuard>();
        Assert.IsType<ExecutionFinancialGuard>(guard);
        var volumes = await db.InScopeAsync(ScopeValues.System(f.T.TenantId),
            () => db.Volumes.Where(v => v.ShipmentId == ships[1]).Select(v => v.Id).ToListAsync());
        var blockers = await db.InScopeAsync(ScopeValues.System(f.T.TenantId), () => guard.BlockersAsync(ships[1], volumes, default));
        Assert.Contains(blockers, b => b.Kind == "commission");
    }
}
