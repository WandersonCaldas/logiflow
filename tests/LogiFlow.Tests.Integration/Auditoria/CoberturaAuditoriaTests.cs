using System.Net;
using LogiFlow.Tests.Integration.Acesso;
using LogiFlow.Tests.Integration.Financeiro;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static LogiFlow.Tests.Integration.Auditoria.M24Kit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;

namespace LogiFlow.Tests.Integration.Auditoria;

/// <summary>
/// PK-12 (fechamento) · TE-24-01 / RNF-07: inventário dos comandos críticos de todos os módulos integrados. Cada comando,
/// executado pelas APIs reais, deixa trilha com ação, recurso, ator (ou ator de serviço) e correlação; alterar perfil,
/// emitir fatura e baixar comprovante levam o X-Correlation-Id da requisição até a trilha.
/// </summary>
[Collection(IntegrationCollection.Name)]
public sealed class CoberturaAuditoriaTests(TestEnvironment env)
{
    private sealed record Expected(string Module, string Action, Guid? ResourceId, string? CorrelationId = null);

    [Fact]
    public async Task TE_24_01_critical_commands_of_all_modules_leave_correlated_trail()
    {
        // Correlação explícita (UUID, como o frontend envia) por comando.
        var correlations = new Dictionary<string, string>();
        string C(string label) => correlations.TryGetValue(label, out var v) ? v : correlations[label] = Guid.NewGuid().ToString();
        var w = await M24World.BuildAsync(env);
        var t = w.S.T;
        var expected = new List<Expected>
        {
            new("M04", "clientes.recipient.create", w.Recipient),
            new("M10", "encomendas.create", w.Shipment),
            new("M10", "encomendas.accept", w.Shipment),
            new("M09", "coletas.create", w.Pickup),
            new("M08", "importacoes.validate", w.ImportBatch),
            new("M07", "tarifas.tariff.publish", w.S.Tariff),
            new("M14", "roteirizacao.publish", null),
            new("M15", "romaneios.create", w.Manifest),
            new("M15", "romaneios.close", w.Manifest),
            new("M18", "comprovantes.create", w.Proof),
            new("M18", "comprovantes.validate", w.Proof),
            new("M21", "faturamento.create", w.Invoice),
            new("M21", "faturamento.issue", w.Invoice),
            new("M05", "frota.courier.create", null),
            new("M05", "frota.vehicle.create", null),
        };

        // M02 · alterar perfil (TE-24-01) com correlação explícita.
        var ta = await AccessHelpers.SignedAsync(env, t, "TA", allBranches: true);
        var role = Guid.NewGuid();
        var body = new { name = "Conferente fictício", permissions = new[] { "acesso.read", "organizacao.read-branches" }, active = true };
        (await ta.Api.SendCorrelatedAsync(HttpMethod.Put, $"/api/v1/admin/perfis/{role}", body, C("cov-perfil-criar"), createOnly: true))
            .EnsureSuccessStatusCode();
        (await ta.Api.SendCorrelatedAsync(HttpMethod.Put, $"/api/v1/admin/perfis/{role}", body with { permissions = new[] { "acesso.read" } },
            C("cov-perfil-alterar"), ifMatch: "\"v1\"")).EnsureSuccessStatusCode();
        expected.Add(new("M02", "acesso.perfil.criar", role, C("cov-perfil-criar")));
        expected.Add(new("M02", "acesso.perfil.reduzir", role, C("cov-perfil-alterar")));

        // M21 · emitir fatura (TE-24-01) com correlação explícita, e baixar o PDF original.
        var shipment = Id(await AcceptedShipmentAsync(w.S, "COV-ENC-1", 1));
        await FinanceiroTestKit.SyncAsync(w.Fi.Api, t.Client1);
        var charge = (await FinanceiroTestKit.ChargesAsync(w.Fi.Api, t.Client1, "eligible")).Single(c => (string?)c["shipmentId"] == shipment.ToString());
        var draft = await FinanceiroTestKit.DraftAsync(w.Fi.Api, FinanceiroTestKit.DraftBody(new FinScenario(w.S, w.Fi, w.Fi, FinanceiroTestKit.Today(env)), [Id(charge)]));
        (await w.Fi.Api.SendCorrelatedAsync(HttpMethod.Post, $"/api/v1/admin/faturas/{Id(draft)}/emitir", null, C("cov-fatura-emitir"),
            ifMatch: $"\"v{(long)draft["version"]!}\"")).EnsureSuccessStatusCode();
        expected.Add(new("M21", "faturamento.issue", Id(draft), C("cov-fatura-emitir")));
        await RunJobsAsync(env);
        (await w.Fi.Api.SendCorrelatedAsync(HttpMethod.Get, $"/api/v1/admin/faturas/{w.Invoice}/arquivo", null, C("cov-fatura-baixar")))
            .EnsureSuccessStatusCode();
        expected.Add(new("M21", "faturamento.download", w.Invoice, C("cov-fatura-baixar")));

        // M18 · baixar comprovante (TE-24-01) e M15 · baixar romaneio.
        (await w.S.Os.Api.SendCorrelatedAsync(HttpMethod.Get, $"/api/v1/admin/comprovantes/{w.Proof}/arquivo", null, C("cov-comprovante-baixar")))
            .EnsureSuccessStatusCode();
        expected.Add(new("M18", "comprovantes.download", w.Proof, C("cov-comprovante-baixar")));
        (await w.S.Os.Api.SendCorrelatedAsync(HttpMethod.Get, $"/api/v1/admin/romaneios/{w.Manifest}/arquivo", null, C("cov-romaneio-baixar")))
            .EnsureSuccessStatusCode();
        expected.Add(new("M15", "romaneios.download", w.Manifest, C("cov-romaneio-baixar")));

        // M24 · exportar trilha, registrar caso e aplicar retenção legal.
        var au = await AccessHelpers.SignedAsync(env, t, "AU", allBranches: true);
        var now = env.Clock.GetUtcNow();
        (await au.Api.SendCorrelatedAsync(HttpMethod.Post, "/api/v1/admin/auditoria/exportacoes",
            new { filters = new { from = now.AddDays(-1), to = now.AddMinutes(1) } }, C("cov-auditoria-exportar"))).EnsureSuccessStatusCode();
        expected.Add(new("M24", "auditoria.exportar", null, C("cov-auditoria-exportar")));
        var pp = await AccessHelpers.SignedAsync(env, t, "PP", allBranches: true);
        var caseRes = await pp.Api.SendCorrelatedAsync(HttpMethod.Post, Cases, NewCase("access", "cobertura@exemplo.test"), C("cov-caso-registrar"));
        var caseId = Guid.Parse((string)(await caseRes.JsonAsync(HttpStatusCode.Created))["id"]!);
        expected.Add(new("M24", "privacidade.caso.registrar", caseId, C("cov-caso-registrar")));
        var holdRes = await pp.Api.SendCorrelatedAsync(HttpMethod.Post, "/api/v1/admin/privacidade/retencoes-legais",
            new { reason = "Litígio fictício" }, C("cov-retencao-legal"));
        var holdId = Guid.Parse((string)(await holdRes.JsonAsync(HttpStatusCode.Created))["id"]!);
        expected.Add(new("M24", "privacidade.retencao-legal.aplicar", holdId, C("cov-retencao-legal")));

        // Inventário: cada comando crítico tem trilha completa no tenant (nenhuma lacuna).
        var trail = await env.DbAsync(db => db.Audit.AsNoTracking().Where(a => a.TenantId == t.TenantId).ToListAsync());
        var missing = new List<string>();
        foreach (var e in expected)
        {
            var match = trail.Where(a => a.Action == e.Action && (e.ResourceId is null || a.ResourceId == e.ResourceId) &&
                                         (e.CorrelationId is null || a.CorrelationId == e.CorrelationId)).ToList();
            if (match.Count == 0) { missing.Add($"{e.Module} {e.Action}"); continue; }
            Assert.All(match, a =>
            {
                Assert.Equal("success", a.Outcome);
                Assert.True(a.ActorId is not null || a.ServiceActor is not null, $"Trilha sem ator: {a.Action}");
                Assert.False(string.IsNullOrEmpty(a.CorrelationId), $"Trilha sem correlação: {a.Action}");
                Assert.False(string.IsNullOrEmpty(a.ResourceType), $"Trilha sem recurso: {a.Action}");
            });
        }
        Assert.True(missing.Count == 0, "Comandos críticos sem trilha: " + string.Join(", ", missing));

        // A trilha não guarda o contato do titular em claro (diffs mascarados).
        Assert.All(trail, a => Assert.DoesNotContain(M24World.Email, a.ChangesJson, StringComparison.OrdinalIgnoreCase));
    }
}
