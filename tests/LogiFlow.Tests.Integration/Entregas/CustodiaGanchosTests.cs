using System.Net;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;
using static LogiFlow.Tests.Integration.Custodia.CustodiaTestKit;
using static LogiFlow.Tests.Integration.Entregas.EntregasTestKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;
using static LogiFlow.Tests.Integration.Roteirizacao.RoteirizacaoTestKit;

namespace LogiFlow.Tests.Integration.Entregas;

/// <summary>
/// Integração PK-07 × PK-09: avaria no recebimento abre ocorrência de custódia (ICustodyIncidentSink) e a tratativa
/// resolve-loss da conciliação vira proposta de perda no M19 (ICustodyLossSink); a aprovação por outro supervisor baixa o
/// volume bloqueado para Lost e libera o bloqueio.
/// </summary>
[Collection(IntegrationCollection.Name)]
public sealed class CustodiaGanchosTests(TestEnvironment env)
{
    private const string Base = "/api/v1/admin/custodia";

    [Fact]
    public async Task Damage_on_receipt_opens_incident_and_reconciliation_loss_needs_second_approver()
    {
        var s = await ScenarioAsync(env);
        var t = s.T;
        await ReasonsAsync(s.Os.Api);
        var vols = await VolumesAsync(s, $"GAN-{Guid.NewGuid():N}"[..12], 2);
        var at = env.Clock.GetUtcNow().AddMinutes(-90);

        // Avaria no recebimento → ocorrência AVARIA aberta para o volume, no mesmo commit do bloqueio.
        await ReceivedAsync(s.Os.Api, vols[0].Id, t.DepotA, at, "damaged");
        await ReceivedAsync(s.Os.Api, vols[1].Id, t.DepotA, at);
        await using (var db = env.MigratorDb())
        {
            var incident = await db.Incidents.SingleAsync(i => i.ShipmentId == vols[0].ShipmentId);
            Assert.Equal("AVARIA", incident.ReasonCode);
            Assert.Equal("custody", incident.Category);
            Assert.Equal([vols[0].Id], incident.VolumeIds);
        }

        // Conciliação: segundo volume faltante → bloqueado; resolve-loss com evidência abre a proposta de perda.
        var created = await (await s.Os.Api.PostAsync($"{Base}/conciliacoes", new
        {
            depotId = t.DepotA, expectedVolumeIds = new[] { vols[1].Id }, scannedCodes = Array.Empty<string>(), damagedCodes = Array.Empty<string>(),
            occurredAt = at.AddMinutes(10),
        })).JsonAsync(HttpStatusCode.Created);
        var item = (string)created["items"]!.AsArray().First(i => (string?)i!["result"] == "missing")!["id"]!;
        var evidence = await EvidenceAsync(env, t, s.Os.Membership, t.BranchA);
        var resolved = await (await s.Os.Api.PostAsync($"{Base}/conciliacoes/{Id(created)}/resolver",
            new { items = new[] { new { itemId = item, decision = "resolve-loss", note = "Não localizado", evidenceId = evidence } }, reason = "Perda" },
            ifMatch: Tag(created))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("resolved", (string?)resolved["status"]);
        Assert.True((bool)(await VolumeAsync(s.Os.Api, vols[1].Id))["blocked"]!);

        var cases = await s.Os.Api.GetJsonAsync($"/api/v1/admin/reversa?shipmentId={vols[1].ShipmentId}&kind=loss");
        Assert.Equal(1, (long)cases["total"]!);
        var proposed = await s.Os.Api.GetJsonAsync($"/api/v1/admin/reversa/{(string)cases["items"]![0]!["id"]!}");
        Assert.Equal([vols[1].Id.ToString()], proposed["lossVolumeIds"]!.AsArray().Select(x => (string?)x));
        var approve = new { volumeIds = new[] { vols[1].Id }, evidenceId = evidence, reason = "Extravio confirmado", stage = "approve" };
        // Quem propôs não aprova.
        await s.Os.Api.PostAsync($"/api/v1/admin/reversa/{Id(proposed)}/registrar-perda", approve, ifMatch: Tag(proposed))
            .AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        var os2 = await SignedAsync(env, t, "OS", allBranches: true);
        var lost = await PostVersionedAsync(os2.Api, $"/api/v1/admin/reversa/{Id(proposed)}/registrar-perda", approve, proposed);
        Assert.Equal("completed", (string?)lost["status"]);
        var view = await VolumeAsync(s.Os.Api, vols[1].Id);
        Assert.Equal("lost", (string?)view["state"]);
        Assert.False((bool)view["blocked"]!);
    }
}
