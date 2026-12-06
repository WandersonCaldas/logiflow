using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Api.Modules.Operacao;
using Microsoft.AspNetCore.Mvc;

namespace LogiFlow.Api.Modules.Financeiro;

/// <summary>M21 · faturamento e recebimentos (EP-21-01..11, 16, 17) e M22 · comissões e acertos (EP-22-01..13), portal administrativo.</summary>
[ApiController]
[Route("api/v1/admin")]
[Produces("application/json")]
public sealed class FinanceiroAdminController(InvoiceService invoices, CommissionService commissions, SettlementService settlements, OpsCommands once)
    : ControllerBase
{
    private T Tag<T>(T view, long version)
    {
        ETags.Set(Response, version);
        return view;
    }

    private async Task<IActionResult> PdfAsync(FileAsset file, CancellationToken ct)
    {
        var stream = await invoices.OpenAsync(file, Response, ct);
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.ContentLength = file.SizeBytes;
        return new FileStreamResult(stream, "application/pdf") { FileDownloadName = file.SafeName, EnableRangeProcessing = false };
    }

    // ------------------------------------------------------------------------------------------- encargos

    /// <summary>EP-21-01.</summary>
    [HttpGet("encargos")]
    [Capability("faturamento.read-charges")]
    [AllowedQuery("branchId", "clientId", "from", "to", "status", "type")]
    public Task<Page<BillingChargeView>> ListCharges([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] Guid? clientId,
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? status, [FromQuery] string? type, CancellationToken ct) =>
        invoices.ListChargesAsync(page, branchId, clientId, from, to, status, type, ct);

    /// <summary>TL-21-01 (aditivo) · reavalia encargos e comissões do recorte a partir das origens (idempotente por natureza).</summary>
    [HttpPost("encargos/sincronizar")]
    [Capability("faturamento.create")]
    public Task<ChargeSyncResult> SyncCharges([FromBody] ChargeSyncInput input, CancellationToken ct) => invoices.SyncAsync(input, ct);

    // ------------------------------------------------------------------------------------------- faturas

    /// <summary>EP-21-02 · status aceita também "overdue".</summary>
    [HttpGet("faturas")]
    [Capability("faturamento.read")]
    [AllowedQuery("branchId", "clientId", "from", "to", "status")]
    public Task<Page<InvoiceView>> ListInvoices([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] Guid? clientId,
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? status, CancellationToken ct) =>
        invoices.ListAsync(page, branchId, clientId, from, to, status, ct);

    /// <summary>EP-21-03.</summary>
    [HttpGet("faturas/{id:guid}")]
    [Capability("faturamento.read")]
    public async Task<InvoiceDetail> GetInvoice(Guid id, CancellationToken ct)
    {
        var d = await invoices.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-21-04 · Idempotency-Key.</summary>
    [HttpPost("faturas")]
    [Capability("faturamento.create")]
    [ProducesResponseType<InvoiceDetail>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateInvoice([FromBody] InvoiceCreateInput input, CancellationToken ct)
    {
        var (id, _) = await once.OnceAsync("faturamento.create", input, () => invoices.CreateDraftAsync(input, ct), ct);
        var d = await invoices.DetailAsync(id, ct);
        ETags.Set(Response, d.Version);
        return Created($"/api/v1/admin/faturas/{id}", d);
    }

    private async Task<InvoiceDetail> InvoiceCommandAsync(string action, Guid id, object? input, Func<long, Task<Guid>> run, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        await once.OnceAsync(action, new { id, version, input }, () => run(version), ct);
        var d = await invoices.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-21-16 · If-Match (PATCH idempotente pela pré-condição).</summary>
    [HttpPatch("faturas/{id:guid}")]
    [Capability("faturamento.create")]
    public async Task<InvoiceDetail> PatchInvoice(Guid id, [FromBody] InvoicePatchInput input, CancellationToken ct)
    {
        await invoices.PatchAsync(id, IfMatch.Read(Request), input, ct);
        var d = await invoices.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-21-17 · If-Match e Idempotency-Key.</summary>
    [HttpPost("faturas/{id:guid}/descartar-rascunho")]
    [Capability("faturamento.create")]
    public Task<InvoiceDetail> DiscardInvoice(Guid id, [FromBody] DiscardInput input, CancellationToken ct) =>
        InvoiceCommandAsync("faturamento.discard", id, input, v => invoices.DiscardAsync(id, v, input, ct), ct);

    /// <summary>EP-21-05 · If-Match e Idempotency-Key.</summary>
    [HttpPost("faturas/{id:guid}/emitir")]
    [Capability("faturamento.issue")]
    public Task<InvoiceDetail> IssueInvoice(Guid id, CancellationToken ct) =>
        InvoiceCommandAsync("faturamento.issue", id, null, v => invoices.IssueAsync(id, v, ct), ct);

    /// <summary>EP-21-06 · PDF original (anexo, sem cache); pendente → 409 ARQUIVO_PENDENTE.</summary>
    [HttpGet("faturas/{id:guid}/arquivo")]
    [Capability("faturamento.download")]
    [Produces("application/pdf", "application/problem+json")]
    public async Task<IActionResult> DownloadInvoice(Guid id, CancellationToken ct) =>
        await PdfAsync(await invoices.AuthorizeDownloadAsync(id, false, ct), ct);

    /// <summary>EP-21-07 · Idempotency-Key.</summary>
    [HttpPost("faturas/{id:guid}/recebimentos")]
    [Capability("faturamento.receive")]
    [ProducesResponseType<LedgerView>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Receive(Guid id, [FromBody] ReceiptInput input, CancellationToken ct)
    {
        var (entryId, _) = await once.OnceAsync("faturamento.receive", new { id, input }, () => invoices.ReceiveAsync(id, input, ct), ct);
        return Created($"/api/v1/admin/faturas/{id}", await invoices.LedgerViewAsync(entryId, ct));
    }

    /// <summary>EP-21-08 · Idempotency-Key.</summary>
    [HttpPost("faturas/{id:guid}/recebimentos/{entryId:guid}/estornos")]
    [Capability("faturamento.propose-adjust")]
    [ProducesResponseType<AdjustmentView>(StatusCodes.Status201Created)]
    public async Task<IActionResult> ProposeReversal(Guid id, Guid entryId, [FromBody] ReversalInput input, CancellationToken ct)
    {
        var (proposalId, _) = await once.OnceAsync("faturamento.propose-reversal", new { id, entryId, input },
            () => invoices.ProposeReversalAsync(id, entryId, input, ct), ct);
        return Created($"/api/v1/admin/faturas/{id}", await invoices.AdjustmentViewAsync(proposalId, ct));
    }

    /// <summary>EP-21-09 · Idempotency-Key.</summary>
    [HttpPost("faturas/{id:guid}/ajustes")]
    [Capability("faturamento.propose-adjust")]
    [ProducesResponseType<AdjustmentView>(StatusCodes.Status201Created)]
    public async Task<IActionResult> ProposeAdjustment(Guid id, [FromBody] AdjustmentProposalInput input, CancellationToken ct)
    {
        var (proposalId, _) = await once.OnceAsync("faturamento.propose-adjust", new { id, input }, () => invoices.ProposeAdjustmentAsync(id, input, ct), ct);
        return Created($"/api/v1/admin/faturas/{id}", await invoices.AdjustmentViewAsync(proposalId, ct));
    }

    /// <summary>EP-21-10 · Idempotency-Key; aprovação exige pessoa diferente do proponente.</summary>
    [HttpPost("faturas/{id:guid}/ajustes/{entryId:guid}/decidir")]
    [Capability("faturamento.approve-adjust")]
    public async Task<InvoiceDetail> Decide(Guid id, Guid entryId, [FromBody] DecisionInput input, CancellationToken ct)
    {
        await once.OnceAsync("faturamento.decide", new { id, entryId, input }, () => invoices.DecideAsync(id, entryId, input, ct), ct);
        var d = await invoices.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-21-11 · status overdue/current.</summary>
    [HttpGet("recebiveis")]
    [Capability("faturamento.read-receivables")]
    [AllowedQuery("branchId", "clientId", "from", "to", "status")]
    public Task<Page<ReceivableView>> Receivables([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] Guid? clientId,
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? status, CancellationToken ct) =>
        invoices.ReceivablesAsync(page, branchId, clientId, from, to, status, ct);

    // ------------------------------------------------------------------------------------------- políticas de comissão

    /// <summary>EP-22-01.</summary>
    [HttpGet("politicas-comissao")]
    [Capability("comissoes.read-policy")]
    [AllowedQuery("branchId", "courierId", "eventType")]
    public Task<Page<CommissionPolicyView>> ListPolicies([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] Guid? courierId,
        [FromQuery] string? eventType, CancellationToken ct) =>
        commissions.ListPoliciesAsync(page, branchId, courierId, eventType, ct);

    /// <summary>EP-22-02.</summary>
    [HttpGet("politicas-comissao/{id:guid}")]
    [Capability("comissoes.read-policy")]
    public async Task<CommissionPolicyView> GetPolicy(Guid id, CancellationToken ct)
    {
        var v = await commissions.GetPolicyAsync(id, ct);
        return Tag(v, v.Version);
    }

    /// <summary>EP-22-03 · cria versão (If-None-Match: *) ou altera (If-Match).</summary>
    [HttpPut("politicas-comissao/{id:guid}")]
    [Capability("comissoes.manage-policy")]
    public async Task<IActionResult> PutPolicy(Guid id, [FromBody] CommissionPolicyInput input, CancellationToken ct)
    {
        var r = await commissions.PutPolicyAsync(id, input, ct);
        ETags.Set(Response, r.View.Version);
        return r.Created ? Created($"/api/v1/admin/politicas-comissao/{id}", r.View) : Ok(r.View);
    }

    // ------------------------------------------------------------------------------------------- lançamentos

    /// <summary>EP-22-04 (+ filtro aditivo eventType).</summary>
    [HttpGet("comissoes")]
    [Capability("comissoes.read")]
    [AllowedQuery("branchId", "courierId", "from", "to", "status", "eventType")]
    public Task<Page<CommissionView>> ListCommissions([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] Guid? courierId,
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? status, [FromQuery] string? eventType, CancellationToken ct) =>
        commissions.ListAsync(page, branchId, courierId, from, to, status, eventType, ct);

    /// <summary>EP-22-05 · simulação sem gravar.</summary>
    [HttpPost("comissoes/simular")]
    [Capability("comissoes.simulate")]
    public Task<CommissionQuote> Simulate([FromBody] CommissionSimulationInput input, CancellationToken ct) => commissions.SimulateAsync(input, ct);

    /// <summary>EP-22-12 · Idempotency-Key; resposta é o lançamento compensatório.</summary>
    [HttpPost("comissoes/{id:guid}/compensar")]
    [Capability("comissoes.reverse")]
    public async Task<CommissionView> Compensate(Guid id, [FromBody] CompensationInput input, CancellationToken ct)
    {
        var (rowId, _) = await once.OnceAsync("comissoes.reverse", new { id, input }, () => commissions.CompensateAsync(id, input, ct), ct);
        var v = await commissions.GetAsync(rowId, ct);
        return Tag(v, v.Version);
    }

    // ------------------------------------------------------------------------------------------- acertos

    /// <summary>EP-22-06.</summary>
    [HttpGet("acertos")]
    [Capability("comissoes.read-lots")]
    [AllowedQuery("branchId", "courierId", "from", "to", "status")]
    public Task<Page<SettlementView>> ListSettlements([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] Guid? courierId,
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? status, CancellationToken ct) =>
        settlements.ListAsync(page, branchId, courierId, from, to, status, ct);

    /// <summary>EP-22-07.</summary>
    [HttpGet("acertos/{id:guid}")]
    [Capability("comissoes.read-lots")]
    public async Task<SettlementDetail> GetSettlement(Guid id, CancellationToken ct)
    {
        var d = await settlements.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-22-08 · Idempotency-Key.</summary>
    [HttpPost("acertos")]
    [Capability("comissoes.create")]
    [ProducesResponseType<SettlementDetail>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateSettlement([FromBody] SettlementCreateInput input, CancellationToken ct)
    {
        var (id, _) = await once.OnceAsync("comissoes.create", input, () => settlements.CreateAsync(input, ct), ct);
        var d = await settlements.DetailAsync(id, ct);
        ETags.Set(Response, d.Version);
        return Created($"/api/v1/admin/acertos/{id}", d);
    }

    private async Task<SettlementDetail> SettlementCommandAsync(string action, Guid id, object? input, Func<long, Task<Guid>> run, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        await once.OnceAsync(action, new { id, version, input }, () => run(version), ct);
        var d = await settlements.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-22-09 · If-Match e Idempotency-Key.</summary>
    [HttpPost("acertos/{id:guid}/fechar")]
    [Capability("comissoes.close")]
    public Task<SettlementDetail> CloseSettlement(Guid id, CancellationToken ct) =>
        SettlementCommandAsync("comissoes.close", id, null, v => settlements.CloseAsync(id, v, ct), ct);

    /// <summary>EP-22-10 · If-Match e Idempotency-Key; aprovador diferente de quem fechou.</summary>
    [HttpPost("acertos/{id:guid}/aprovar")]
    [Capability("comissoes.approve")]
    public Task<SettlementDetail> ApproveSettlement(Guid id, [FromBody] SettlementApproveInput input, CancellationToken ct) =>
        SettlementCommandAsync("comissoes.approve", id, input, v => settlements.ApproveAsync(id, v, input, ct), ct);

    /// <summary>EP-22-11 · If-Match e Idempotency-Key.</summary>
    [HttpPost("acertos/{id:guid}/pagar")]
    [Capability("comissoes.pay")]
    public Task<SettlementDetail> PaySettlement(Guid id, [FromBody] SettlementPayInput input, CancellationToken ct) =>
        SettlementCommandAsync("comissoes.pay", id, input, v => settlements.PayAsync(id, v, input, ct), ct);

    /// <summary>EP-22-13 · If-Match e Idempotency-Key.</summary>
    [HttpPost("acertos/{id:guid}/descartar-rascunho")]
    [Capability("comissoes.create")]
    public Task<SettlementDetail> DiscardSettlement(Guid id, [FromBody] DiscardInput input, CancellationToken ct) =>
        SettlementCommandAsync("comissoes.discard", id, input, v => settlements.DiscardAsync(id, v, input, ct), ct);
}

/// <summary>M21 · área financeira do cliente (EP-21-12..15). Cliente inferido no servidor; somente faturas publicadas.</summary>
[ApiController]
[Route("api/v1/cliente")]
[Produces("application/json")]
public sealed class FinanceiroClienteController(InvoiceService invoices) : ControllerBase
{
    /// <summary>EP-21-12.</summary>
    [HttpGet("faturas")]
    [Capability("faturamento.read-client")]
    [AllowedQuery("from", "to", "status")]
    public Task<Page<ClientInvoiceView>> List([FromQuery] PageQuery page, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? status,
        CancellationToken ct) =>
        invoices.ListClientAsync(page, from, to, status, ct);

    /// <summary>EP-21-13.</summary>
    [HttpGet("faturas/{id:guid}")]
    [Capability("faturamento.read-client")]
    public async Task<ClientInvoiceDetail> Get(Guid id, CancellationToken ct)
    {
        var d = await invoices.ClientDetailAsync(id, ct);
        ETags.Set(Response, d.Version);
        return d;
    }

    /// <summary>EP-21-14 · PDF original da fatura publicada.</summary>
    [HttpGet("faturas/{id:guid}/arquivo")]
    [Capability("faturamento.download-client")]
    [Produces("application/pdf", "application/problem+json")]
    public async Task<IActionResult> Download(Guid id, CancellationToken ct)
    {
        var file = await invoices.AuthorizeDownloadAsync(id, true, ct);
        var stream = await invoices.OpenAsync(file, Response, ct);
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.ContentLength = file.SizeBytes;
        return new FileStreamResult(stream, "application/pdf") { FileDownloadName = file.SafeName, EnableRangeProcessing = false };
    }

    /// <summary>EP-21-15.</summary>
    [HttpGet("extrato")]
    [Capability("faturamento.read-client")]
    [AllowedQuery("from", "to")]
    public Task<Page<ClientLedgerView>> Statement([FromQuery] PageQuery page, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) =>
        invoices.StatementAsync(page, from, to, ct);
}
