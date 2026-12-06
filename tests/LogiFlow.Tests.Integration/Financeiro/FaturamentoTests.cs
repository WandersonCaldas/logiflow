using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LogiFlow.Api.Modules.Financeiro;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;
using static LogiFlow.Tests.Integration.Financeiro.FinanceiroTestKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;

namespace LogiFlow.Tests.Integration.Financeiro;

/// <summary>M21 · encargos, faturas, livro e área do cliente (TE-21-01..03, NT-06, NT-19, RN-21-01..03, D03, D07).</summary>
[Collection(IntegrationCollection.Name)]
public sealed partial class FaturamentoTests(TestEnvironment env)
{
    [GeneratedRegex(@"^FAT-CTR-\d{4}-\d{6}$")]
    private static partial Regex NumberFormat();

    /// <summary>
    /// TE-21-01: duas emissões concorrentes não faturam a mesma cobrança; o mesmo encargo não entra em dois rascunhos;
    /// total = itens = snapshot; número e PDF estáveis; encomenda passa a constar como faturada (PK-04/PK-05).
    /// </summary>
    [Fact]
    public async Task TE_21_01_concurrent_issue_and_drafts_do_not_bill_twice_and_number_and_pdf_are_stable()
    {
        var f = await SetupAsync(env);
        var s1 = Id(await AcceptedShipmentAsync(f.S, "FAT-A1"));
        var s2 = Id(await AcceptedShipmentAsync(f.S, "FAT-A2"));
        var sync = await SyncAsync(f.Fi.Api, f.T.Client1);
        Assert.True((int)sync["created"]! >= 2);
        // Sincronizar de novo não duplica (chave tipo+origem).
        Assert.Equal(0, (int)(await SyncAsync(f.Fi.Api, f.T.Client1))["created"]!);
        var charges = await ChargesAsync(f.Fi.Api, f.T.Client1, "eligible", "freight");
        Assert.Equal(2, charges.Count);
        Assert.All(charges, c => Assert.Equal(f.Today.ToString("yyyy-MM-dd"), (string?)c["competence"]));
        Assert.Equal((await SnapshotTotalAsync(env, f.T.TenantId, s1)).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
            (string?)charges.Single(c => (string?)c["shipmentId"] == s1.ToString())["amount"]);
        var ids = charges.Select(Id).ToList();

        // Rascunhos concorrentes com o mesmo encargo: um vence, o outro recebe regra/estado (sem duplicar).
        var a = f.Fi.Api.PostAsync("/api/v1/admin/faturas", DraftBody(f, ids));
        var b = f.Fi2.Api.PostAsync("/api/v1/admin/faturas", DraftBody(f, [ids[0]], fromDays: -4));
        var results = await Task.WhenAll(a, b);
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Single(results, r => r.StatusCode is (HttpStatusCode)422 or HttpStatusCode.Conflict);
        var draft = JsonNode.Parse(await results.Single(r => r.StatusCode == HttpStatusCode.Created).Content.ReadAsStringAsync())!;
        var winnerItems = draft["items"]!.AsArray().Count;
        Assert.Equal("draft", (string?)draft["status"]);
        Assert.Null(draft["number"]?.GetValue<string>());
        if (winnerItems == 1)
        {
            // O rascunho vencedor só tinha o primeiro encargo: inclui o segundo por PATCH (If-Match).
            draft = await (await f.Fi.Api.PatchAsync($"/api/v1/admin/faturas/{Id(draft)}", new { chargeIds = ids }, ifMatch: Tag(draft))).JsonAsync(HttpStatusCode.OK);
        }
        Assert.Equal(2, draft["items"]!.AsArray().Count);

        // Emissões concorrentes com o mesmo If-Match: uma emite, a outra recebe 412/409; número único.
        var e1 = f.Fi.Api.PostAsync($"/api/v1/admin/faturas/{Id(draft)}/emitir", null, ifMatch: Tag(draft));
        var e2 = f.Fi2.Api.PostAsync($"/api/v1/admin/faturas/{Id(draft)}/emitir", null, ifMatch: Tag(draft));
        var issued = await Task.WhenAll(e1, e2);
        Assert.Single(issued, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(issued, r => r.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict);
        var invoice = await InvoiceAsync(f.Fi.Api, Id(draft));
        var number = (string)invoice["number"]!;
        Assert.Matches(NumberFormat(), number);
        Assert.Equal("issued", (string?)invoice["status"]);
        var itemsTotal = invoice["items"]!.AsArray().Sum(i => decimal.Parse((string)i!["amount"]!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(itemsTotal, decimal.Parse((string)invoice["billedTotal"]!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal((string?)invoice["billedTotal"], (string?)invoice["balance"]);
        Assert.False((bool)invoice["pdfAvailable"]!);
        await f.Fi.Api.GetAsync($"/api/v1/admin/faturas/{Id(draft)}/arquivo").AssertStatusAsync(HttpStatusCode.Conflict, "ARQUIVO_PENDENTE");

        // Emitida não aceita edição nem nova emissão; encargos faturados não entram em outro rascunho.
        await f.Fi.Api.PatchAsync($"/api/v1/admin/faturas/{Id(draft)}", new { dueDate = f.Today.AddDays(20).ToString("yyyy-MM-dd") }, ifMatch: Tag(invoice))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");
        await f.Fi.Api.PostAsync($"/api/v1/admin/faturas/{Id(draft)}/emitir", null, ifMatch: Tag(invoice)).AssertStatusAsync(HttpStatusCode.Conflict);
        await f.Fi.Api.PostAsync("/api/v1/admin/faturas", DraftBody(f, ids, fromDays: -3)).AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        Assert.All(await ChargesAsync(f.Fi.Api, f.T.Client1, type: "freight"), c => Assert.Equal("invoiced", (string?)c["status"]));

        // PDF original (job): disponível, estável entre downloads e com o número no snapshot.
        await RunJobsAsync(env);
        invoice = await InvoiceAsync(f.Fi.Api, Id(draft));
        Assert.True((bool)invoice["pdfAvailable"]!);
        Assert.Equal(number, (string?)invoice["number"]);
        var pdf1 = await (await f.Fi.Api.GetAsync($"/api/v1/admin/faturas/{Id(draft)}/arquivo")).Content.ReadAsByteArrayAsync();
        var pdf2 = await (await f.Fi.Api.GetAsync($"/api/v1/admin/faturas/{Id(draft)}/arquivo")).Content.ReadAsByteArrayAsync();
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(pdf1, 0, 4));
        Assert.Equal(pdf1, pdf2);

        await using var db = env.MigratorDb();
        var stored = await db.Invoices.SingleAsync(i => i.TenantId == f.T.TenantId && i.Id == Id(draft));
        Assert.Contains(number, stored.SnapshotJson);
        Assert.Equal(1, await db.Invoices.CountAsync(i => i.TenantId == f.T.TenantId && i.Number == number));
        Assert.Equal(2, await db.InvoiceItems.CountAsync(i => i.TenantId == f.T.TenantId && i.InvoiceId == stored.Id));
        Assert.Equal(1, await db.Audit.CountAsync(x => x.TenantId == f.T.TenantId && x.Action == "faturamento.issue" && x.ResourceId == stored.Id));
        Assert.Equal(1, await db.Outbox.CountAsync(o => o.TenantId == f.T.TenantId && o.AggregateId == stored.Id && o.EventType == "fatura.emitida"));
        Assert.Equal(2, await db.Charges.CountAsync(c => c.TenantId == f.T.TenantId && c.Kind == ChargeKinds.Freight && c.InvoiceId == stored.Id));
        Assert.NotEqual(s1, s2);
    }

    /// <summary>
    /// TE-21-02: fatura de R$ 100, recebimento de R$ 40 deixa saldo R$ 60; estorno de R$ 40 (proposto e aprovado por
    /// outra pessoa) restaura R$ 100 e preserva a baixa original. Aprovação pelo proponente falha (422, trilha negada).
    /// NT-06: replay da baixa com a mesma chave não duplica; referência externa repetida é recusada.
    /// </summary>
    [Fact]
    public async Task TE_21_02_payment_reversal_with_dual_control_restores_balance_and_keeps_original()
    {
        var f = await SetupAsync(env);
        var shipment = Id(await AcceptedShipmentAsync(f.S, "FAT-B1"));
        var total = await SnapshotTotalAsync(env, f.T.TenantId, shipment);
        await AdjustPriceAsync(f.S.Os.Api, shipment, (100m - total).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture))
            .AssertStatusAsync(HttpStatusCode.Created);
        await SyncAsync(f.Fi.Api, f.T.Client1);
        var charges = await ChargesAsync(f.Fi.Api, f.T.Client1, "eligible");
        Assert.Equal(2, charges.Count); // frete + ajuste do PK-05
        var draft = await DraftAsync(f.Fi.Api, DraftBody(f, charges.Select(Id)));
        Assert.Equal("100.00", (string?)draft["billedTotal"]);
        var invoice = await IssueAsync(f.Fi.Api, draft);
        var id = Id(invoice);
        await using (var db0 = env.MigratorDb())
            Assert.Equal("billed", (await db0.PriceAdjustments.SingleAsync(a => a.TenantId == f.T.TenantId && a.ShipmentId == shipment)).Status);

        var key = Guid.NewGuid();
        var receipt = new { amount = "40.00", paidAt = env.Clock.GetUtcNow(), method = "pix", externalRef = "PIX-FICT-0001" };
        var payment = await (await f.Fi.Api.PostAsync($"/api/v1/admin/faturas/{id}/recebimentos", receipt, key: key)).JsonAsync(HttpStatusCode.Created);
        var replay = await (await f.Fi.Api.PostAsync($"/api/v1/admin/faturas/{id}/recebimentos", receipt, key: key)).JsonAsync(HttpStatusCode.Created);
        Assert.Equal(Id(payment), Id(replay));
        await f.Fi.Api.PostAsync($"/api/v1/admin/faturas/{id}/recebimentos", receipt).AssertStatusAsync(HttpStatusCode.Conflict, "REFERENCIA_DUPLICADA");
        await f.Fi.Api.PostAsync($"/api/v1/admin/faturas/{id}/recebimentos", receipt with { amount = "60.01", externalRef = "PIX-FICT-0002" })
            .AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        invoice = await InvoiceAsync(f.Fi.Api, id);
        Assert.Equal("60.00", (string?)invoice["balance"]);
        Assert.Equal("partially-paid", (string?)invoice["status"]);

        // Estorno: proposta (dupla decisão); o proponente não aprova.
        var proposal = await (await f.Fi.Api.PostAsync($"/api/v1/admin/faturas/{id}/recebimentos/{Id(payment)}/estornos",
            new { amount = "40.00", reason = "Pagamento devolvido pelo banco fictício" })).JsonAsync(HttpStatusCode.Created);
        Assert.Equal("proposed", (string?)proposal["status"]);
        await f.Fi.Api.PostAsync($"/api/v1/admin/faturas/{id}/recebimentos/{Id(payment)}/estornos", new { amount = "0.01", reason = "Excede o recebimento" })
            .AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        await f.Fi.Api.PostAsync($"/api/v1/admin/faturas/{id}/ajustes/{Id(proposal)}/decidir", new { decision = "approve", reason = "Aprovação própria" })
            .AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        Assert.Equal("60.00", (string?)(await InvoiceAsync(f.Fi.Api, id))["balance"]);
        invoice = await (await f.Fi2.Api.PostAsync($"/api/v1/admin/faturas/{id}/ajustes/{Id(proposal)}/decidir",
            new { decision = "approve", reason = "Conferido com o extrato fictício" })).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("100.00", (string?)invoice["balance"]);
        Assert.Equal("issued", (string?)invoice["status"]);
        var ledger = invoice["ledger"]!.AsArray();
        Assert.Contains(ledger, e => (string?)e!["kind"] == "payment" && (string?)e["amount"] == "40.00" && (string?)e["status"] == "approved");
        var reversal = ledger.Single(e => (string?)e!["kind"] == "payment-reversal")!;
        Assert.Equal(Id(payment).ToString(), (string?)reversal["previousId"]);
        Assert.Matches(@"/A01$", (string)reversal["documentRef"]!);
        await f.Fi2.Api.PostAsync($"/api/v1/admin/faturas/{id}/ajustes/{Id(proposal)}/decidir", new { decision = "reject", reason = "Já decidida antes" })
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");

        await using var db = env.MigratorDb();
        Assert.Equal(1, await db.Ledger.CountAsync(e => e.TenantId == f.T.TenantId && e.InvoiceId == id && e.Kind == LedgerKinds.Payment));
        Assert.True(await db.SecurityEvents.AnyAsync(e => e.EventType == "faturamento-dual-control" && e.Outcome == "denied"));
        Assert.Equal(1, await db.Audit.CountAsync(a => a.TenantId == f.T.TenantId && a.Action == "faturamento.approve-adjust" && a.Outcome == "success"));
    }

    /// <summary>Crédito, débito e cancelamento formal (TL-21-03): cancelar exige crédito integral e recebimentos estornados.</summary>
    [Fact]
    public async Task Cancel_requires_full_credit_and_reversed_payments_and_credit_cannot_go_negative()
    {
        var f = await SetupAsync(env);
        var (invoice, _) = await IssuedInvoiceAsync(f);
        var id = Id(invoice);
        var total = (string)invoice["billedTotal"]!;
        var cancel = await f.Fi.Api.PostAsync($"/api/v1/admin/faturas/{id}/ajustes", new { kind = "cancel", reason = "Cobrança indevida fictícia" });
        var problem = await cancel.JsonAsync(HttpStatusCode.Conflict);
        Assert.Equal("DEPENDENCIA_ATIVA", (string?)problem["code"]);
        await f.Fi.Api.PostAsync($"/api/v1/admin/faturas/{id}/ajustes", new { kind = "credit", amount = "9999.00", reason = "Crédito acima do saldo" })
            .AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        var credit = await (await f.Fi.Api.PostAsync($"/api/v1/admin/faturas/{id}/ajustes", new { kind = "credit", amount = total, reason = "Crédito integral fictício" }))
            .JsonAsync(HttpStatusCode.Created);
        await (await f.Fi2.Api.PostAsync($"/api/v1/admin/faturas/{id}/ajustes/{Id(credit)}/decidir", new { decision = "approve", reason = "Crédito conferido" }))
            .JsonAsync(HttpStatusCode.OK);
        var detail = await InvoiceAsync(f.Fi.Api, id);
        Assert.Equal("0.00", (string?)detail["balance"]);
        Assert.Equal("paid", (string?)detail["status"]);
        var marker = await (await f.Fi.Api.PostAsync($"/api/v1/admin/faturas/{id}/ajustes", new { kind = "cancel", reason = "Cobrança indevida fictícia" }))
            .JsonAsync(HttpStatusCode.Created);
        Assert.Equal("0.00", (string?)marker["amount"]);
        detail = await (await f.Fi2.Api.PostAsync($"/api/v1/admin/faturas/{id}/ajustes/{Id(marker)}/decidir", new { decision = "approve", reason = "Cancelamento conferido" }))
            .JsonAsync(HttpStatusCode.OK);
        Assert.Equal("canceled", (string?)detail["status"]);
        Assert.Equal(total, (string?)detail["billedTotal"]); // emitida nunca tem itens/total substituídos
        await f.Fi.Api.PostAsync($"/api/v1/admin/faturas/{id}/recebimentos",
            new { amount = "1.00", paidAt = env.Clock.GetUtcNow(), method = "pix", externalRef = "PIX-FICT-9" }).AssertStatusAsync(HttpStatusCode.Conflict);
    }

    /// <summary>Rascunho: vencimento no passado bloqueia emissão; descarte libera os encargos (EP-21-16/17).</summary>
    [Fact]
    public async Task Draft_patch_discard_and_due_date_rules()
    {
        var f = await SetupAsync(env);
        Id(await AcceptedShipmentAsync(f.S, "FAT-D1"));
        await SyncAsync(f.Fi.Api, f.T.Client1);
        var ids = (await ChargesAsync(f.Fi.Api, f.T.Client1, "eligible")).Select(Id).ToList();
        await f.Fi.Api.PostAsync("/api/v1/admin/faturas", DraftBody(f, [])).AssertStatusAsync(HttpStatusCode.BadRequest);
        await f.Fi.Api.PostAsync("/api/v1/admin/faturas", DraftBody(f, ids, fromDays: 1, toDays: 5)).AssertStatusAsync((HttpStatusCode)422);
        var draft = await DraftAsync(f.Fi.Api, DraftBody(f, ids, dueDays: 0));
        await f.Fi.Api.PostAsync("/api/v1/admin/faturas", DraftBody(f, ids, dueDays: 0)).AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        await f.Fi.Api.PatchAsync($"/api/v1/admin/faturas/{Id(draft)}", new { dueDate = f.Today.AddDays(3).ToString("yyyy-MM-dd") })
            .AssertStatusAsync(HttpStatusCode.PreconditionRequired);
        await f.Fi.Api.PatchAsync($"/api/v1/admin/faturas/{Id(draft)}", new { dueDate = f.Today.AddDays(3).ToString("yyyy-MM-dd") }, ifMatch: "\"v99\"")
            .AssertStatusAsync(HttpStatusCode.PreconditionFailed);
        // Vencimento anterior à emissão (relógio avança 2 dias) → 422.
        env.Clock.Advance(TimeSpan.FromDays(2));
        try
        {
            await f.Fi.Api.PostAsync($"/api/v1/admin/faturas/{Id(draft)}/emitir", null, ifMatch: Tag(draft)).AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        }
        finally
        {
            env.Clock.Advance(TimeSpan.FromDays(-2));
        }
        var discarded = await (await f.Fi.Api.PostAsync($"/api/v1/admin/faturas/{Id(draft)}/descartar-rascunho", new { reason = "Período errado" },
            ifMatch: Tag(draft))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("canceled", (string?)discarded["status"]);
        Assert.Empty(discarded["items"]!.AsArray());
        Assert.All(await ChargesAsync(f.Fi.Api, f.T.Client1), c => Assert.Null(c["invoiceId"]?.GetValue<string>()));
        await DraftAsync(f.Fi.Api, DraftBody(f, ids));
    }

    /// <summary>
    /// D03: no modo completion o frete fica pendente até o desfecho real do PK-09; entrega torna elegível com
    /// competência do desfecho; compensação (M16) devolve à pendência.
    /// </summary>
    [Fact]
    public async Task Completion_mode_freight_follows_real_delivery_outcomes()
    {
        var f = await SetupAsync(env, trigger: "completion");
        var shipment = Id(await AcceptedShipmentAsync(f.S, "FAT-C1"));
        await SyncAsync(f.Fi.Api, f.T.Client1);
        var freight = (await ChargesAsync(f.Fi.Api, f.T.Client1, type: "freight")).Single();
        Assert.Equal("pending", (string?)freight["status"]);
        Assert.Equal("awaiting-outcome", (string?)freight["pendingReason"]);
        var (courier, _) = await FleetAsync(env, f.S.Os.Api, f.T.BranchA, "9");
        await AttemptAsync(env, f.T, shipment, courier, success: false, env.Clock.GetUtcNow(), attemptNo: 1);
        await SyncAsync(f.Fi.Api, f.T.Client1);
        Assert.Equal("outcome-not-billable", (string?)(await ChargesAsync(f.Fi.Api, f.T.Client1, type: "freight")).Single()["pendingReason"]);
        var delivered = await AttemptAsync(env, f.T, shipment, courier, success: true, env.Clock.GetUtcNow().AddMinutes(30), attemptNo: 2);
        await SyncAsync(f.Fi.Api, f.T.Client1);
        freight = (await ChargesAsync(f.Fi.Api, f.T.Client1, type: "freight")).Single();
        Assert.Equal("eligible", (string?)freight["status"]);
        await CompensateAttemptAsync(env, f.T, delivered);
        await SyncAsync(f.Fi.Api, f.T.Client1);
        Assert.Equal("pending", (string?)(await ChargesAsync(f.Fi.Api, f.T.Client1, type: "freight")).Single()["status"]);
    }

    /// <summary>
    /// D07 · PK-05 → PK-10: ajuste de preço de encomenda faturada vira encargo + proposta de débito na fatura; replay
    /// devolve o mesmo encargo; aprovação por outra pessoa fatura o ajuste e altera o saldo sem tocar a emissão.
    /// </summary>
    [Fact]
    public async Task Invoiced_price_adjustment_becomes_dual_control_ledger_proposal()
    {
        var f = await SetupAsync(env);
        var (invoice, shipments) = await IssuedInvoiceAsync(f);
        var id = Id(invoice);
        var total = decimal.Parse((string)invoice["billedTotal"]!, System.Globalization.CultureInfo.InvariantCulture);
        var key = Guid.NewGuid();
        var charge = await (await AdjustPriceAsync(f.S.Os.Api, shipments[0], "5.00", key)).JsonAsync(HttpStatusCode.Created);
        Assert.Equal("pending", (string?)charge["status"]);
        Assert.Equal("5.00", (string?)charge["amount"]);
        var replay = await (await AdjustPriceAsync(f.S.Os.Api, shipments[0], "5.00", key)).JsonAsync(HttpStatusCode.Created);
        Assert.Equal(Id(charge), Id(replay));
        var detail = await InvoiceAsync(f.Fi.Api, id);
        var pending = detail["pending"]!.AsArray().Single()!;
        Assert.Equal("debit", (string?)pending["kind"]);
        Assert.Equal(Id(charge).ToString(), (string?)pending["chargeId"]);
        Assert.Equal((string?)invoice["billedTotal"], (string?)detail["balance"]);
        detail = await (await f.Fi.Api.PostAsync($"/api/v1/admin/faturas/{id}/ajustes/{Id(pending)}/decidir",
            new { decision = "approve", reason = "Débito conferido" })).JsonAsync(HttpStatusCode.OK);
        Assert.Equal((total + 5m).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), (string?)detail["balance"]);
        Assert.Equal((string?)invoice["billedTotal"], (string?)detail["billedTotal"]);
        var adj = (await ChargesAsync(f.Fi.Api, f.T.Client1, type: "adjustment")).Single();
        Assert.Equal("invoiced", (string?)adj["status"]);
    }

    /// <summary>
    /// TE-21-03: perfil financeiro do cliente vê só faturas emitidas e lançamentos aprovados do próprio cliente e baixa
    /// o PDF; outro cliente não vê; perfil operacional sem grant não abre as rotas nem baixa o PDF.
    /// </summary>
    [Fact]
    public async Task TE_21_03_client_sees_only_own_published_invoices_and_approved_entries()
    {
        var f = await SetupAsync(env);
        var (invoice, _) = await IssuedInvoiceAsync(f);
        var id = Id(invoice);
        await RunJobsAsync(env);
        Id(await AcceptedShipmentAsync(f.S, "FAT-E2"));
        await SyncAsync(f.Fi.Api, f.T.Client1);
        var draft = await DraftAsync(f.Fi.Api, DraftBody(f, (await ChargesAsync(f.Fi.Api, f.T.Client1, "eligible")).Select(Id), fromDays: -6));
        await (await f.Fi.Api.PostAsync($"/api/v1/admin/faturas/{id}/recebimentos",
            new { amount = "1.00", paidAt = env.Clock.GetUtcNow(), method = "boleto", externalRef = "BOL-FICT-1" })).JsonAsync(HttpStatusCode.Created);
        await (await f.Fi.Api.PostAsync($"/api/v1/admin/faturas/{id}/ajustes", new { kind = "credit", amount = "1.00", reason = "Proposta não aprovada" }))
            .JsonAsync(HttpStatusCode.Created);

        var cf = await SignedAsync(env, f.T, "CF", clientId: f.T.Client1);
        var list = await cf.Api.GetJsonAsync("/api/v1/cliente/faturas");
        Assert.Equal(id.ToString(), (string?)list["items"]!.AsArray().Single()!["id"]);
        await cf.Api.GetAsync($"/api/v1/cliente/faturas/{Id(draft)}").AssertStatusAsync(HttpStatusCode.NotFound);
        var detail = await cf.Api.GetJsonAsync($"/api/v1/cliente/faturas/{id}");
        Assert.Single(detail["ledger"]!.AsArray());
        Assert.Equal("payment", (string?)detail["ledger"]![0]!["kind"]);
        Assert.NotEmpty(detail["items"]!.AsArray());
        var statement = await cf.Api.GetJsonAsync("/api/v1/cliente/extrato");
        Assert.Equal(2, statement["items"]!.AsArray().Count);
        var pdf = await cf.Api.GetAsync($"/api/v1/cliente/faturas/{id}/arquivo");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(await pdf.Content.ReadAsByteArrayAsync(), 0, 4));
        // Campos internos não vazam para o portal do cliente.
        Assert.Null(detail["branchId"]);
        Assert.Null(detail["ledger"]![0]!["externalRef"]);

        var other = await SignedAsync(env, f.T, "CF", clientId: f.T.Client2);
        Assert.Empty((await other.Api.GetJsonAsync("/api/v1/cliente/faturas"))["items"]!.AsArray());
        await other.Api.GetAsync($"/api/v1/cliente/faturas/{id}").AssertStatusAsync(HttpStatusCode.NotFound);
        await other.Api.GetAsync($"/api/v1/cliente/faturas/{id}/arquivo").AssertStatusAsync(HttpStatusCode.NotFound);

        var op = await SignedAsync(env, f.T, "OP", branches: [f.T.BranchA]);
        await op.Api.GetAsync("/api/v1/admin/faturas").AssertStatusAsync(HttpStatusCode.Forbidden);
        await op.Api.GetAsync($"/api/v1/admin/faturas/{id}/arquivo").AssertStatusAsync(HttpStatusCode.Forbidden);
        await op.Api.GetAsync("/api/v1/admin/encargos").AssertStatusAsync(HttpStatusCode.Forbidden);
        var ca = await SignedAsync(env, f.T, "CA", clientId: f.T.Client1);
        Assert.Single((await ca.Api.GetJsonAsync("/api/v1/cliente/faturas"))["items"]!.AsArray());
    }

    /// <summary>Isolamento de filial e empresa; auditor só lê; contas a receber por cliente/filial (EP-21-11).</summary>
    [Fact]
    public async Task Branch_and_tenant_isolation_auditor_read_only_and_receivables()
    {
        var f = await SetupAsync(env);
        var (invoice, _) = await IssuedInvoiceAsync(f);
        var id = Id(invoice);
        var fiB = await SignedAsync(env, f.T, "FI", branches: [f.T.BranchB]);
        await fiB.Api.GetAsync($"/api/v1/admin/faturas/{id}").AssertStatusAsync(HttpStatusCode.NotFound);
        Assert.Empty((await fiB.Api.GetJsonAsync("/api/v1/admin/faturas"))["items"]!.AsArray());
        Assert.Empty((await fiB.Api.GetJsonAsync("/api/v1/admin/encargos"))["items"]!.AsArray());
        await fiB.Api.PostAsync($"/api/v1/admin/faturas/{id}/recebimentos",
            new { amount = "1.00", paidAt = env.Clock.GetUtcNow(), method = "pix", externalRef = "PIX-B" }).AssertStatusAsync(HttpStatusCode.NotFound);

        var other = await env.Data.TenantAsync();
        var foreign = await SignedAsync(env, other, "FI", allBranches: true);
        await foreign.Api.GetAsync($"/api/v1/admin/faturas/{id}").AssertStatusAsync(HttpStatusCode.NotFound);

        var au = await SignedAsync(env, f.T, "AU", allBranches: true);
        Assert.Single((await au.Api.GetJsonAsync("/api/v1/admin/faturas"))["items"]!.AsArray());
        await au.Api.PostAsync("/api/v1/admin/faturas", DraftBody(f, [Guid.NewGuid()])).AssertStatusAsync(HttpStatusCode.Forbidden);
        await au.Api.PostAsync($"/api/v1/admin/faturas/{id}/recebimentos",
            new { amount = "1.00", paidAt = env.Clock.GetUtcNow(), method = "pix", externalRef = "PIX-AU" }).AssertStatusAsync(HttpStatusCode.Forbidden);

        var receivables = await f.Fi.Api.GetJsonAsync("/api/v1/admin/recebiveis");
        var row = receivables["items"]!.AsArray().Single()!;
        Assert.Equal(f.T.Client1.ToString(), (string?)row["clientId"]);
        Assert.Equal((string?)invoice["billedTotal"], (string?)row["openAmount"]);
        Assert.Equal("0.00", (string?)row["overdueAmount"]);
        await f.Fi.Api.GetAsync("/api/v1/admin/faturas?status=bogus").AssertStatusAsync(HttpStatusCode.BadRequest);
        await f.Fi.Api.GetAsync("/api/v1/admin/faturas?foo=1").AssertStatusAsync(HttpStatusCode.BadRequest);
        Assert.Single((await f.Fi.Api.GetJsonAsync($"/api/v1/admin/faturas?status=issued&clientId={f.T.Client1}"))["items"]!.AsArray());
    }
}
