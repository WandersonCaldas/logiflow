using System.Net;
using System.Text.Json.Nodes;
using LogiFlow.Api.Modules.Auditoria.Privacy;
using LogiFlow.Api.Modules.Auditoria.Retention;
using LogiFlow.Tests.Integration.Acesso;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Auditoria.M24Kit;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;

namespace LogiFlow.Tests.Integration.Auditoria;

/// <summary>
/// PK-12 (fechamento) · titular fictício de ponta a ponta com todos os módulos integrados (PK-03, PK-04, PK-06, PK-08,
/// PK-09 e PK-10): o mesmo e-mail aparece no contato de cobrança do cliente, no destinatário da agenda, na encomenda e na
/// coleta, numa linha importada, no romaneio fechado, no comprovante e na fatura emitida. Valida o extrato de todas as
/// fontes registradas, o bloqueio, a eliminação sob retenção legal da empresa (endpoint próprio) com dupla validação, a
/// preservação de chaves/linhas e dos PDFs emitidos, e o inventário completo (fontes e políticas).
/// </summary>
[Collection(IntegrationCollection.Name)]
public sealed class TitularPontaAPontaTests(TestEnvironment env)
{
    private const string Email = M24World.Email;
    private const string Cpf = M24World.Cpf;
    private const string Holds = "/api/v1/admin/privacidade/retencoes-legais";

    private static string[] AllSources(IServiceProvider sp) =>
        sp.GetServices<IPersonalDataSource>().Select(x => x.Category).Order(StringComparer.Ordinal).ToArray();

    private async Task<JsonNode> ExtractAsync(ApiClient pp, Guid tenant, string type = "access")
    {
        var id = (string)(await pp.CreateCaseAsync(NewCase(type, Email)))["id"]!;
        await pp.ActOkAsync(id, "verify", evidenceRef: "ATD-TIT-" + type);
        await pp.ActOkAsync(id, "propose", resolution: "Fornecer extrato de todas as fontes");
        await pp.ActOkAsync(id, "approve");
        await pp.ActOkAsync(id, "execute");
        var job = await env.DbAsync(db => db.Jobs.Where(j => j.TenantId == tenant && j.Kind == PrivacyExtractJob.KindName && j.SourceId == Guid.Parse(id))
            .Select(j => j.Id).SingleAsync());
        await RunJobsAsync(env);
        return JsonNode.Parse(await pp.DownloadTextAsync($"/api/v1/admin/processamentos/{job}/resultado"))!;
    }

    private static Dictionary<string, JsonArray> Sections(JsonNode extract) => extract["categories"]!.AsArray()
        .ToDictionary(c => (string)c!["category"]!, c => c!["items"]!.AsArray());

    private async Task<Dictionary<string, long>> CountsAsync(M24World w) => await env.DbAsync(async db => new Dictionary<string, long>
    {
        ["client"] = await db.Clients.LongCountAsync(c => c.Id == w.S.T.Client1),
        ["recipient"] = await db.Recipients.LongCountAsync(x => x.Id == w.Recipient),
        ["recipientAddress"] = await db.RecipientAddresses.LongCountAsync(x => x.RecipientId == w.Recipient),
        ["shipment"] = await db.Shipments.LongCountAsync(x => x.Id == w.Shipment),
        ["volume"] = await db.Volumes.LongCountAsync(x => x.ShipmentId == w.Shipment),
        ["pickup"] = await db.Pickups.LongCountAsync(x => x.Id == w.Pickup),
        ["importRow"] = await db.ImportRows.LongCountAsync(x => x.BatchId == w.ImportBatch),
        ["manifestRevision"] = await db.ManifestRevisions.LongCountAsync(x => x.ManifestId == w.Manifest),
        ["proof"] = await db.Proofs.LongCountAsync(x => x.Id == w.Proof),
        ["invoiceItem"] = await db.InvoiceItems.LongCountAsync(x => x.InvoiceId == w.Invoice),
    });

    [Fact]
    public async Task Titular_across_all_modules_is_extracted_restricted_and_anonymized_without_breaking_keys()
    {
        var w = await M24World.BuildAsync(env);
        var t = w.S.T;
        var pp1 = await AccessHelpers.SignedAsync(env, t, "PP", allBranches: true);
        var pp2 = await AccessHelpers.SignedAsync(env, t, "PP", allBranches: true);
        var registered = AllSources(env.Factory.Services);

        // 1) Acesso/portabilidade: o extrato reúne todas as fontes registradas e cada fonte do titular traz dados.
        var extract = await ExtractAsync(pp1.Api, t.TenantId);
        var sections = Sections(extract);
        Assert.Equal(registered, sections.Keys.Order(StringComparer.Ordinal).ToArray());
        string[] expected =
        [
            "clientes.contato-cobranca", "clientes.destinatario", "operacao.encomenda-contato", "operacao.coleta-contato",
            "importacoes.linha-contato", "roteirizacao.romaneio-contato", "comprovantes.prova", "faturamento.fatura-cliente",
        ];
        foreach (var cat in expected) Assert.True(sections[cat].Count > 0, $"Fonte sem dados do titular no extrato: {cat}");
        Assert.Empty(sections["iam.membro"]); // titular sem conta de acesso no tenant
        Assert.Contains(sections["clientes.contato-cobranca"], i => (string?)i!["value"] == Email);
        Assert.Contains(sections["operacao.encomenda-contato"], i => ((string?)i!["value"] ?? "").Contains(Email));
        Assert.Contains(sections["comprovantes.prova"], i => (string?)i!["field"] == "recebedor");
        Assert.Contains(sections["faturamento.fatura-cliente"], i => (string?)i!["value"] == Cpf);
        Assert.Contains(extract["notices"]!.AsArray(), n => ((string?)n ?? "").Contains("preservados"));

        // 2) Bloqueio: alcança conta, contato de cobrança e agenda; demais fontes registradas como não aplicáveis.
        var block = (string)(await pp1.Api.CreateCaseAsync(NewCase("block", Email)))["id"]!;
        await pp1.Api.ActOkAsync(block, "verify", evidenceRef: "ATD-TIT-B");
        await pp1.Api.ActOkAsync(block, "propose", resolution: "Restringir o uso do contato");
        await pp1.Api.ActOkAsync(block, "approve");
        await pp1.Api.ActOkAsync(block, "execute");
        Assert.True(await env.DbAsync(db => db.Clients.Where(c => c.Id == t.Client1).Select(c => c.ContactRestricted).SingleAsync()));
        var rec = await env.DbAsync(db => db.Recipients.AsNoTracking().SingleAsync(x => x.Id == w.Recipient));
        Assert.True(rec.ContactRestricted);
        Assert.False(rec.Active);
        var blockTrail = (await env.AuditOfAsync(t.TenantId, "privacidade.caso.execute")).Single(a => a.ResourceId == Guid.Parse(block));
        Assert.Contains("restricted:clientes.contato-cobranca", blockTrail.ChangesJson);
        Assert.Contains("restricted:clientes.destinatario", blockTrail.ChangesJson);
        Assert.Contains("restrictNotApplicable", blockTrail.ChangesJson);
        Assert.DoesNotContain(Email, blockTrail.ChangesJson);
        // Sem descarte no bloqueio.
        Assert.Equal(Email, await env.DbAsync(db => db.Clients.Where(c => c.Id == t.Client1).Select(c => c.BillingEmail).SingleAsync()));

        // 3) Eliminação com dupla validação, bloqueada pela retenção legal da empresa (endpoint próprio).
        var before = await CountsAsync(w);
        var invoiceFileBefore = await env.DbAsync(db => db.Invoices.Where(i => i.Id == w.Invoice)
            .Join(db.Files, i => i.FileId, f => (Guid?)f.Id, (i, f) => new { f.Id, f.Sha256, f.State }).SingleAsync());
        var hold = await (await pp1.Api.PostAsync(Holds, new { reason = "Litígio fictício da empresa" })).JsonAsync(HttpStatusCode.Created);
        Assert.Equal("company", (string?)hold["scope"]);
        var elim = (string)(await pp1.Api.CreateCaseAsync(NewCase("elimination", Email)))["id"]!;
        await pp1.Api.ActOkAsync(elim, "verify", evidenceRef: "ATD-TIT-E");
        await pp1.Api.ActOkAsync(elim, "propose", resolution: "Anonimizar o titular em todas as fontes");
        await pp1.Api.ActAsync(elim, "approve").AssertStatusAsync(HttpStatusCode.UnprocessableEntity, "REGRA_VIOLADA");
        await pp2.Api.ActOkAsync(elim, "approve");
        await pp2.Api.ActAsync(elim, "execute").AssertStatusAsync(HttpStatusCode.UnprocessableEntity, "REGRA_VIOLADA");
        Assert.Equal(Email, await env.DbAsync(db => db.Shipments.Where(x => x.Id == w.Shipment).Select(x => x.DestinationEmail).SingleAsync()));
        await (await pp2.Api.PostAsync($"{Holds}/{Id(hold)}/liberar", new { reason = "Litígio encerrado" }, ifMatch: Tag(hold)))
            .JsonAsync(HttpStatusCode.OK);
        await pp2.Api.ActOkAsync(elim, "execute");

        // Chaves e linhas preservadas em todos os módulos.
        Assert.Equal(before, await CountsAsync(w));
        await using (var db = env.MigratorDb())
        {
            var client = await db.Clients.AsNoTracking().SingleAsync(c => c.Id == t.Client1);
            Assert.Null(client.BillingEmail);
            Assert.Null(client.TaxId);
            Assert.True(client.ContactRestricted);
            var r = await db.Recipients.AsNoTracking().SingleAsync(x => x.Id == w.Recipient);
            Assert.Equal("Destinatário anonimizado", r.Name);
            Assert.Null(r.Email);
            Assert.Null(r.Phone);
            var sh = await db.Shipments.AsNoTracking().SingleAsync(x => x.Id == w.Shipment);
            Assert.Null(sh.DestinationEmail);
            Assert.Null(sh.DestinationPhone);
            Assert.Equal("Destinatário anonimizado", sh.DestinationName);
            Assert.Equal(CoveredCep, sh.DestinationAddress.Cep);
            Assert.False(string.IsNullOrEmpty(sh.TrackingCode));
            var pk = await db.Pickups.AsNoTracking().SingleAsync(x => x.Id == w.Pickup);
            Assert.Null(pk.OriginEmail);
            Assert.Equal("Contato anonimizado", pk.OriginName);
            Assert.All(await db.ImportRows.AsNoTracking().Where(x => x.BatchId == w.ImportBatch).ToListAsync(), x => Assert.Null(x.NormalizedJson));
            var snap = (await db.ManifestRevisions.AsNoTracking().Where(x => x.ManifestId == w.Manifest).ToListAsync()).Select(x => x.SnapshotJson).ToList();
            Assert.All(snap, j => Assert.DoesNotContain("Destinatária Fictícia", j));
            Assert.Contains(snap, j => j.Contains("Contato anonimizado"));
            var proof = await db.Proofs.AsNoTracking().SingleAsync(x => x.Id == w.Proof);
            Assert.Equal("Recebedor anonimizado", proof.ReceiverName);
            Assert.Empty(proof.ContactKeys);
            var inv = await db.Invoices.AsNoTracking().SingleAsync(x => x.Id == w.Invoice);
            Assert.DoesNotContain(Cpf, inv.SnapshotJson);
            Assert.DoesNotContain("contactKeys", inv.SnapshotJson);
            Assert.Contains("[anonimizado]", inv.SnapshotJson);
            Assert.False(string.IsNullOrEmpty(inv.Number));
            // PDF original preservado (decisão provisória D18/D21), sem regravação.
            var file = await db.Files.AsNoTracking().SingleAsync(x => x.Id == invoiceFileBefore.Id);
            Assert.Equal(invoiceFileBefore.Sha256, file.Sha256);
            Assert.Equal(invoiceFileBefore.State, file.State);
            Assert.Equal(invoiceFileBefore.Id, inv.FileId);
        }
        var exec = (await env.AuditOfAsync(t.TenantId, "privacidade.caso.execute")).Single(a => a.ResourceId == Guid.Parse(elim));
        foreach (var cat in expected) Assert.Contains("anonymized:" + cat, exec.ChangesJson);
        Assert.Contains("documentos-emitidos-pdf", exec.ChangesJson);
        Assert.DoesNotContain(Email, exec.ChangesJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Cpf, exec.ChangesJson);
        var holdTrail = await env.AuditOfAsync(t.TenantId, "privacidade.retencao-legal");
        Assert.Equal([LegalHoldService.AuditPlace, LegalHoldService.AuditRelease], holdTrail.Select(a => a.Action).ToArray());

        // 4) Depois da eliminação, um novo extrato não encontra mais o titular em nenhuma fonte.
        var after = Sections(await ExtractAsync(pp1.Api, t.TenantId, "portability"));
        Assert.All(after, kv => Assert.True(kv.Value.Count == 0, $"Fonte ainda com dados após anonimização: {kv.Key}"));

        // 5) Inventário lista todas as fontes e políticas registradas (inclusive a trilha sem expurgo, D04).
        var inv2 = await pp1.Api.GetJsonAsync("/api/v1/admin/privacidade/inventario");
        Assert.Equal(registered, inv2["sources"]!.AsArray().Select(x => (string)x!["category"]!).Order(StringComparer.Ordinal).ToArray());
        var policies = env.Factory.Services.GetServices<IRetentionPolicy>().Select(p => p.Category).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(policies, inv2["retention"]!.AsArray().Select(x => (string)x!["category"]!).Order(StringComparer.Ordinal).ToArray());
        var trail = inv2["retention"]!.AsArray().Single(x => (string?)x!["category"] == "auditoria.trilha")!;
        Assert.False((bool)trail["active"]!);
        Assert.Equal(0, (int)inv2["activeLegalHolds"]!);
        Assert.Contains("importacoes.lote", policies);
        Assert.Contains("comprovantes.imagens", policies);
        Assert.Contains("faturamento.comprovante", policies);
    }
}
