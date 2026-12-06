using System.Net;
using LogiFlow.Api.Modules.Importacoes;
using LogiFlow.Tests.Integration.Acesso;
using LogiFlow.Tests.Integration.Entregas;
using LogiFlow.Tests.Integration.Financeiro;
using LogiFlow.Tests.Integration.Importacoes;
using LogiFlow.Tests.Integration.Infrastructure;
using LogiFlow.Tests.Integration.Operacao;
using LogiFlow.Tests.Integration.Roteirizacao;
using Microsoft.EntityFrameworkCore;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;

namespace LogiFlow.Tests.Integration.Auditoria;

/// <summary>
/// Cenário integrado do PK-12 (dados 100% fictícios): um titular cujo e-mail aparece no contato de cobrança do cliente 1,
/// no destinatário da agenda, numa encomenda aceita e numa coleta, numa linha importada, num romaneio fechado, num
/// comprovante validado e numa fatura emitida (com PDF). Usado pelos testes de titular e de cobertura de auditoria.
/// </summary>
public sealed record M24World(OpsScenario S, Guid Recipient, Guid Shipment, Guid Pickup, Guid ImportBatch, Guid Manifest, Guid Proof, Guid Invoice,
    Signed Fi)
{
    public const string Email = "titular.ponta@exemplo.test";
    public const string Phone = "+5511977778888";
    public const string Cpf = "52998224725";

    /// <summary>Monta o titular em todos os módulos pelas APIs reais (Arrange direto só para o contato de cobrança e a custódia).</summary>
    public static async Task<M24World> BuildAsync(TestEnvironment env)
    {
        var s = await ScenarioAsync(env);
        var t = s.T;
        // PK-03 · contato de cobrança do cliente 1 (pessoa física fictícia) e gatilho de cobrança no aceite (PK-10).
        await env.Data.ExecuteAsync(async db =>
        {
            var c = await db.Clients.SingleAsync(x => x.TenantId == t.TenantId && x.Id == t.Client1);
            c.BillingEmail = Email;
            c.TaxId = Cpf;
            c.BillingTrigger = "accept";
        });
        // PK-03 · destinatário da agenda.
        var recipient = Guid.NewGuid();
        var address = Guid.NewGuid();
        await CreateAsync(s.Os.Api, $"/api/v1/admin/destinatarios/{recipient}", new
        {
            clientId = t.Client1, name = "Titular Ponta", externalRef = "TIT-1", phone = Phone, email = Email,
            addresses = new[] { Entry(address) }, defaultAddressId = address, active = true,
        });
        // PK-04 · encomenda (destinatário) aceita e coleta (contato de origem).
        var shipment = Id(await AcceptAsync(s.Os.Api, Id(await CreateShipmentAsync(s.Os.Api,
            ShipmentBody(s.Service, "TIT-ENC-1", 1, clientId: t.Client1, branchId: t.BranchA, destEmail: Email)))));
        var pickup = Id(await (await s.Os.Api.PostAsync("/api/v1/admin/coletas", new
        {
            @ref = "TIT-COL-1", origin = Contact("Titular Ponta", email: Email, phone: Phone), window = Window(env), serviceId = s.Service,
            expectedVolumes = 1, notes = "Portão lateral", clientId = t.Client1, branchId = t.BranchA,
        })).JsonAsync(HttpStatusCode.Created));
        // PK-06 · linha importada (validada, não aplicada) com o e-mail do titular.
        var import = ImportHost.For(env);
        var op = await AccessHelpers.SignedAsync(env, t, "OP", [t.BranchA]);
        var row = ImportacoesKit.ShipmentRow("TIT-IMP-1", 1);
        row["email"] = Email;
        var batch = await ImportacoesKit.StartAsync(op.Api, "admin", ImportacoesKit.BuildCsv(ImportKinds.Shipments, [row]), "titular.csv",
            ImportacoesKit.Csv, ImportKinds.Shipments, t.Client1, t.BranchA);
        await import.DrainAsync();
        // PK-08 · rota publicada e romaneio fechado com a encomenda.
        var (courier, vehicle) = await FleetAsync(env, s.Os.Api, t.BranchA);
        var r = new RouteScenario(s, courier, vehicle, [shipment], env.Clock.GetUtcNow().AddDays(1));
        var (_, manifest) = await RoteirizacaoTestKit.PublishedWithManifestAsync(r);
        await RoteirizacaoTestKit.PostVersionedAsync(s.Os.Api, $"/api/v1/admin/romaneios/{Id(manifest)}/fechar", new { }, manifest);
        // PK-09 · volume com o entregador e comprovante validado.
        var volumes = (await s.Os.Api.GetJsonAsync($"/api/v1/admin/entregas/{shipment}"))["volumes"]!.AsArray()
            .Select(v => Guid.Parse((string)v!["id"]!)).ToList();
        var d = new DeliveryScenario(s, courier, vehicle, shipment, volumes);
        await EntregasTestKit.ToCourierAsync(env, d, volumes);
        var proof = Id(await EntregasTestKit.ValidProofAsync(env, d));
        // PK-10 · fatura emitida com o frete da encomenda (PDF renderizado pelo job).
        var fi = await AccessHelpers.SignedAsync(env, t, "FI", allBranches: true);
        var f = new FinScenario(s, fi, fi, FinanceiroTestKit.Today(env));
        await FinanceiroTestKit.SyncAsync(fi.Api, t.Client1);
        var charges = (await FinanceiroTestKit.ChargesAsync(fi.Api, t.Client1, "eligible"))
            .Where(c => (string?)c["shipmentId"] == shipment.ToString()).Select(Id).ToList();
        Assert.Single(charges);
        var invoice = Id(await FinanceiroTestKit.IssueAsync(fi.Api, await FinanceiroTestKit.DraftAsync(fi.Api, FinanceiroTestKit.DraftBody(f, charges))));
        await RunJobsAsync(env);
        return new M24World(s, recipient, shipment, pickup, batch, Id(manifest), proof, invoice, fi);
    }

}
