using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Notificacoes;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Operacao;
using Microsoft.AspNetCore.Mvc;

namespace LogiFlow.Api.Modules.Entregas;

/// <summary>M16–M19 · portal administrativo (EP-16-01..07, EP-17-01..04/07/09/10, EP-18-01..07/10, EP-19-01..05/09..14).</summary>
[ApiController]
[Route("api/v1/admin")]
[Produces("application/json")]
public sealed class EntregasAdminController(
    DeliveryService deliveries, IncidentService incidents, ProofService proofs, ReverseService reverses, OpsCommands once, JobService jobs,
    IOperationalSettings settings, TimeProvider clock) : ControllerBase
{
    private T Tag<T>(T view, long version)
    {
        ETags.Set(Response, version);
        return view;
    }

    private async Task<IActionResult> EnqueueBulkAsync(string action, string kind, BulkInput input, IReadOnlyDictionary<string, string> actions,
        CancellationToken ct)
    {
        var payload = await Bulk.ValidateAsync(input, actions, settings, clock, ct);
        var (id, _) = await once.OnceAsync(action, payload, async () => (await jobs.EnqueueAsync(kind, payload, total: payload.Items.Count, ct: ct)).Id, ct);
        var view = await jobs.DetailAsync(id, new PageQuery(), ct);
        return Accepted($"/api/v1/admin/processamentos/{id}", new JobRef(id, view.Job.Status));
    }

    // ------------------------------------------------------------------------------------------- M16 · entregas

    /// <summary>EP-16-01.</summary>
    [HttpGet("entregas")]
    [Capability("entregas.read")]
    [AllowedQuery("branchId", "clientId", "from", "to", "courierId", "status")]
    public Task<Page<DeliveryView>> ListDeliveries([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] Guid? clientId,
        [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, [FromQuery] Guid? courierId, [FromQuery] string? status, CancellationToken ct) =>
        deliveries.ListAsync(page, branchId, clientId, from, to, courierId, status, ct);

    /// <summary>EP-16-02.</summary>
    [HttpGet("entregas/{id:guid}")]
    [Capability("entregas.read")]
    public async Task<DeliveryDetail> GetDelivery(Guid id, CancellationToken ct)
    {
        var d = await deliveries.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-16-03 · If-Match da encomenda e Idempotency-Key.</summary>
    [HttpPost("entregas/{id:guid}/concluir")]
    [Capability("entregas.finish")]
    public async Task<DeliveryDetail> Finish(Guid id, [FromBody] DeliveryFinishInput input, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        await once.OnceAsync("entregas.finish", new { id, version, input }, async () => (await deliveries.FinishAsync(id, version, input, ct)).Id, ct);
        var d = await deliveries.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-16-04 · Bulk&lt;concluir/insucesso&gt; → 202 JobRef.</summary>
    [HttpPost("entregas/lotes")]
    [Capability("entregas.batch")]
    [ProducesResponseType<JobRef>(StatusCodes.Status202Accepted)]
    public Task<IActionResult> DeliveryBatch([FromBody] BulkInput input, CancellationToken ct) =>
        EnqueueBulkAsync("entregas.batch", DeliveryBatchJob.KindName, input, DeliveryBatchJob.Actions, ct);

    /// <summary>EP-16-05 · tentativa sem sucesso (If-Match da encomenda).</summary>
    [HttpPost("entregas/{id:guid}/tentativas")]
    [Capability("entregas.fail")]
    [ProducesResponseType<AttemptView>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Fail(Guid id, [FromBody] DeliveryFailInput input, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        var (attemptId, _) = await once.OnceAsync("entregas.fail", new { id, version, input }, async () => (await deliveries.FailAsync(id, version, input, ct)).Id, ct);
        var view = await deliveries.AttemptViewAsync(attemptId, ct);
        return Created($"/api/v1/admin/entregas/{id}/tentativas", view);
    }

    /// <summary>EP-16-06.</summary>
    [HttpGet("entregas/{id:guid}/tentativas")]
    [Capability("entregas.read")]
    public Task<Page<AttemptView>> Attempts(Guid id, [FromQuery] PageQuery page, CancellationToken ct) => deliveries.AttemptsAsync(id, page, ct);

    /// <summary>EP-16-07 · compensação pelo supervisor (If-Match da encomenda).</summary>
    [HttpPost("entregas/{id:guid}/tentativas/{attemptId:guid}/compensar")]
    [Capability("entregas.reverse")]
    public async Task<AttemptView> Compensate(Guid id, Guid attemptId, [FromBody] CompensateInput input, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        var (reversalId, _) = await once.OnceAsync("entregas.reverse", new { id, attemptId, version, input },
            async () => (await deliveries.CompensateAsync(id, attemptId, version, input, ct)).Id, ct);
        return await deliveries.AttemptViewAsync(reversalId, ct);
    }

    // ------------------------------------------------------------------------------------------- M17 · ocorrências

    /// <summary>EP-17-01.</summary>
    [HttpGet("ocorrencias")]
    [Capability("ocorrencias.read")]
    [AllowedQuery("branchId", "clientId", "status", "reasonCode", "assigneeId")]
    public Task<Page<IncidentView>> ListIncidents([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] Guid? clientId,
        [FromQuery] string? status, [FromQuery] string? reasonCode, [FromQuery] Guid? assigneeId, CancellationToken ct) =>
        incidents.ListAsync(page, branchId, clientId, status, reasonCode, assigneeId, ct);

    /// <summary>EP-17-02.</summary>
    [HttpGet("ocorrencias/{id:guid}")]
    [Capability("ocorrencias.read")]
    public async Task<IncidentDetail> GetIncident(Guid id, CancellationToken ct)
    {
        var d = await incidents.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-17-03.</summary>
    [HttpPost("ocorrencias")]
    [Capability("ocorrencias.open")]
    [ProducesResponseType<IncidentView>(StatusCodes.Status201Created)]
    public async Task<IActionResult> OpenIncident([FromBody] IncidentOpenInput input, CancellationToken ct)
    {
        var (id, _) = await once.OnceAsync("ocorrencias.open", input, async () => (await incidents.OpenAsync(input, ct)).Id, ct);
        var d = await incidents.DetailAsync(id, ct);
        ETags.Set(Response, d.Version);
        return Created($"/api/v1/admin/ocorrencias/{id}", new IncidentView(d.Id, d.Version, d.CreatedAt, d.UpdatedAt, d.BranchId, d.ClientId, d.ShipmentId,
            d.ReasonCode, d.AssigneeId, d.OccurredAt, d.Severity, d.Status, d.PublicMessage, d.ReasonLabel, d.PublishedAt, d.VolumeIds, d.TrackingCode));
    }

    /// <summary>EP-17-04 · If-Match da ocorrência.</summary>
    [HttpPost("ocorrencias/{id:guid}/acoes")]
    [Capability("ocorrencias.manage")]
    public async Task<IncidentDetail> IncidentAction(Guid id, [FromBody] IncidentActionInput input, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        await once.OnceAsync("ocorrencias.manage", new { id, version, input }, async () => (await incidents.ActionAsync(id, version, input, ct)).Id, ct);
        var d = await incidents.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-17-10 · Bulk&lt;assign/resolve&gt; → 202 JobRef.</summary>
    [HttpPost("ocorrencias/lotes")]
    [Capability("ocorrencias.manage")]
    [ProducesResponseType<JobRef>(StatusCodes.Status202Accepted)]
    public Task<IActionResult> IncidentBatch([FromBody] BulkInput input, CancellationToken ct) =>
        EnqueueBulkAsync("ocorrencias.batch", IncidentBatchJob.KindName, input, IncidentBatchJob.Actions, ct);

    /// <summary>EP-17-07.</summary>
    [HttpPost("encomendas/{id:guid}/correcoes-de-endereco")]
    [Capability("ocorrencias.request")]
    [ProducesResponseType<CorrectionView>(StatusCodes.Status201Created)]
    public async Task<IActionResult> RequestCorrection(Guid id, [FromBody] CorrectionInput input, CancellationToken ct)
    {
        var (cid, _) = await once.OnceAsync("ocorrencias.request", new { id, input }, async () => (await incidents.RequestCorrectionAsync(id, input, ct)).Id, ct);
        var view = await incidents.CorrectionViewAsync(cid, ct);
        ETags.Set(Response, view.Version);
        return Created($"/api/v1/admin/correcoes-de-endereco/{cid}", view);
    }

    /// <summary>EP-17-09 · If-Match da correção.</summary>
    [HttpPost("correcoes-de-endereco/{id:guid}/decidir")]
    [Capability("ocorrencias.decide")]
    public async Task<CorrectionView> DecideCorrection(Guid id, [FromBody] CorrectionDecisionInput input, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        await once.OnceAsync("ocorrencias.decide", new { id, version, input }, async () => (await incidents.DecideCorrectionAsync(id, version, input, ct)).Id, ct);
        var view = await incidents.CorrectionViewAsync(id, ct);
        return Tag(view, view.Version);
    }

    // ------------------------------------------------------------------------------------------- M18 · comprovantes

    /// <summary>EP-18-01.</summary>
    [HttpGet("comprovantes")]
    [Capability("comprovantes.read")]
    [AllowedQuery("shipmentId", "clientId", "status", "from", "to")]
    public Task<Page<ProofView>> ListProofs([FromQuery] PageQuery page, [FromQuery] Guid? shipmentId, [FromQuery] Guid? clientId,
        [FromQuery] string? status, [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, CancellationToken ct) =>
        proofs.ListAsync(page, shipmentId, clientId, status, from, to, ct);

    /// <summary>EP-18-02.</summary>
    [HttpGet("comprovantes/{id:guid}")]
    [Capability("comprovantes.read")]
    public async Task<ProofView> GetProof(Guid id, CancellationToken ct)
    {
        var v = await proofs.ViewAsync(id, ct);
        return Tag(v, v.Version);
    }

    /// <summary>EP-18-03.</summary>
    [HttpPost("comprovantes")]
    [Capability("comprovantes.create")]
    [ProducesResponseType<ProofView>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateProof([FromBody] ProofCreateInput input, CancellationToken ct)
    {
        var (id, _) = await once.OnceAsync("comprovantes.create", input, async () => (await proofs.CreateAsync(input, ct)).Id, ct);
        var v = await proofs.ViewAsync(id, ct);
        ETags.Set(Response, v.Version);
        return Created($"/api/v1/admin/comprovantes/{id}", v);
    }

    private async Task<ProofView> ProofCommandAsync(string action, Guid id, object input, Func<long, Task<Proof>> run, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        await once.OnceAsync(action, new { id, version, input }, async () => (await run(version)).Id, ct);
        var v = await proofs.ViewAsync(id, ct);
        return Tag(v, v.Version);
    }

    /// <summary>EP-18-04.</summary>
    [HttpPost("comprovantes/{id:guid}/validar")]
    [Capability("comprovantes.validate")]
    public Task<ProofView> ValidateProof(Guid id, CancellationToken ct) =>
        ProofCommandAsync("comprovantes.validate", id, new { }, v => proofs.ValidateAsync(id, v, ct), ct);

    /// <summary>EP-18-05.</summary>
    [HttpPost("comprovantes/{id:guid}/invalidar")]
    [Capability("comprovantes.invalidate")]
    public Task<ProofView> InvalidateProof(Guid id, [FromBody] ExecutionReasonInput input, CancellationToken ct) =>
        ProofCommandAsync("comprovantes.invalidate", id, input, v => proofs.InvalidateAsync(id, v, input, ct), ct);

    /// <summary>EP-18-06.</summary>
    [HttpPost("comprovantes/{id:guid}/publicar")]
    [Capability("comprovantes.publish")]
    public Task<ProofView> PublishProof(Guid id, CancellationToken ct) =>
        ProofCommandAsync("comprovantes.publish", id, new { }, v => proofs.PublishAsync(id, v, ct), ct);

    /// <summary>EP-18-10 · substituição coordenada (mesma transação).</summary>
    [HttpPost("comprovantes/{id:guid}/substituir")]
    [Capability("comprovantes.invalidate")]
    public Task<ProofView> ReplaceProof(Guid id, [FromBody] ProofReplaceInput input, CancellationToken ct) =>
        ProofCommandAsync("comprovantes.replace", id, input, v => proofs.ReplaceAsync(id, v, input, ct), ct);

    /// <summary>EP-18-07 · PDF interno (auditado).</summary>
    [HttpGet("comprovantes/{id:guid}/arquivo")]
    [Capability("comprovantes.download")]
    [Produces("application/pdf", "application/problem+json")]
    [ProducesResponseType<FileContentResult>(StatusCodes.Status200OK, "application/pdf")]
    public async Task<IActionResult> ProofPdf(Guid id, CancellationToken ct)
    {
        var (pdf, name) = await proofs.PdfAsync(id, false, ct);
        Response.Headers.CacheControl = "no-store";
        return File(pdf, "application/pdf", name);
    }

    // ------------------------------------------------------------------------------------------- M19 · reversa

    /// <summary>EP-19-01.</summary>
    [HttpGet("reversa")]
    [Capability("reversa.read")]
    [AllowedQuery("branchId", "clientId", "status", "kind", "shipmentId")]
    public Task<Page<ReverseView>> ListReverse([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] Guid? clientId,
        [FromQuery] string? status, [FromQuery] string? kind, [FromQuery] Guid? shipmentId, CancellationToken ct) =>
        reverses.ListAsync(page, branchId, clientId, status, kind, ct, shipmentId);

    /// <summary>EP-19-02.</summary>
    [HttpGet("reversa/{id:guid}")]
    [Capability("reversa.read")]
    public async Task<ReverseDetail> GetReverse(Guid id, CancellationToken ct)
    {
        var d = await reverses.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    private async Task<IActionResult> CreateReverseAsync(string action, object input, Func<Task<ReverseCase>> run, CancellationToken ct)
    {
        var (id, _) = await once.OnceAsync(action, input, async () => (await run()).Id, ct);
        var v = await reverses.ViewAsync(id, ct);
        ETags.Set(Response, v.Version);
        return Created($"/api/v1/admin/reversa/{id}", v);
    }

    private async Task<ReverseView> ReverseCommandAsync(string action, Guid id, object input, Func<long, Task<ReverseCase>> run, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        await once.OnceAsync(action, new { id, version, input }, async () => (await run(version)).Id, ct);
        var v = await reverses.ViewAsync(id, ct);
        return Tag(v, v.Version);
    }

    /// <summary>EP-19-03.</summary>
    [HttpPost("reentregas")]
    [Capability("reversa.request")]
    [ProducesResponseType<ReverseView>(StatusCodes.Status201Created)]
    public Task<IActionResult> RequestRedelivery([FromBody] RedeliveryInput input, CancellationToken ct) =>
        CreateReverseAsync("reversa.request", input, () => reverses.RequestRedeliveryAsync(input, ct), ct);

    /// <summary>EP-19-04.</summary>
    [HttpPost("reversa/{id:guid}/decidir")]
    [Capability("reversa.decide")]
    public Task<ReverseView> DecideReverse(Guid id, [FromBody] ReverseDecisionInput input, CancellationToken ct) =>
        ReverseCommandAsync("reversa.decide", id, input, v => reverses.DecideAsync(id, v, input, ct), ct);

    /// <summary>EP-19-05.</summary>
    [HttpPost("reentregas/{id:guid}/programar")]
    [Capability("reversa.schedule")]
    public Task<ReverseView> ScheduleRedelivery(Guid id, [FromBody] ScheduleInput input, CancellationToken ct) =>
        ReverseCommandAsync("reversa.schedule", id, input, v => reverses.ScheduleAsync(id, v, input, ct), ct);

    /// <summary>EP-19-09.</summary>
    [HttpPost("devolucoes")]
    [Capability("reversa.request-return")]
    [ProducesResponseType<ReverseView>(StatusCodes.Status201Created)]
    public Task<IActionResult> RequestReturn([FromBody] ReturnRequestInput input, CancellationToken ct) =>
        CreateReverseAsync("reversa.request-return", input, () => reverses.RequestReturnAsync(input, ct), ct);

    /// <summary>EP-19-10.</summary>
    [HttpPost("devolucoes/{id:guid}/confirmar")]
    [Capability("reversa.confirm-return")]
    public Task<ReverseView> ConfirmReturn(Guid id, [FromBody] ReturnConfirmInput input, CancellationToken ct) =>
        ReverseCommandAsync("reversa.confirm-return", id, input, v => reverses.ConfirmReturnAsync(id, v, input, ct), ct);

    /// <summary>EP-19-11.</summary>
    [HttpPost("reversa/{id:guid}/registrar-perda")]
    [Capability("reversa.record-loss")]
    public Task<ReverseView> RecordLoss(Guid id, [FromBody] LossInput input, CancellationToken ct) =>
        ReverseCommandAsync("reversa.record-loss", id, input, v => reverses.RecordLossAsync(id, v, input, ct), ct);

    /// <summary>EP-19-12.</summary>
    [HttpPost("reversa/{id:guid}/cancelar")]
    [Capability("reversa.cancel")]
    public Task<ReverseView> CancelReverse(Guid id, [FromBody] ExecutionReasonInput input, CancellationToken ct) =>
        ReverseCommandAsync("reversa.cancel", id, input, v => reverses.CancelAsync(id, v, input, ct), ct);

    /// <summary>EP-19-13.</summary>
    [HttpPost("perdas")]
    [Capability("reversa.record-loss")]
    [ProducesResponseType<ReverseView>(StatusCodes.Status201Created)]
    public Task<IActionResult> CreateLoss([FromBody] LossCreateInput input, CancellationToken ct) =>
        CreateReverseAsync("reversa.create-loss", input, () => reverses.CreateLossAsync(input, ct), ct);

    /// <summary>EP-19-14.</summary>
    [HttpPost("devolucoes/{id:guid}/compensar")]
    [Capability("reversa.compensate-return")]
    public Task<ReverseView> CompensateReturn(Guid id, [FromBody] CompensateInput input, CancellationToken ct) =>
        ReverseCommandAsync("reversa.compensate-return", id, input, v => reverses.CompensateReturnAsync(id, v, input, ct), ct);
}

/// <summary>M17–M19 · portal do cliente (EP-17-05/06/08/11, EP-18-08/09, EP-19-06..08).</summary>
[ApiController]
[Route("api/v1/cliente")]
[Produces("application/json")]
public sealed class EntregasClienteController(IncidentService incidents, ProofService proofs, ReverseService reverses, OpsCommands once) : ControllerBase
{
    /// <summary>EP-17-05.</summary>
    [HttpGet("ocorrencias")]
    [Capability("ocorrencias.read-client")]
    [AllowedQuery("status", "from", "to", "needsAction")]
    public Task<Page<ClientIncidentView>> ListIncidents([FromQuery] PageQuery page, [FromQuery] string? status, [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to, [FromQuery] bool? needsAction, CancellationToken ct) =>
        incidents.ListClientAsync(page, status, from, to, needsAction, ct);

    /// <summary>EP-17-06.</summary>
    [HttpGet("ocorrencias/{id:guid}")]
    [Capability("ocorrencias.read-client")]
    public async Task<ClientIncidentView> GetIncident(Guid id, CancellationToken ct)
    {
        var v = await incidents.ClientViewAsync(id, ct);
        ETags.Set(Response, v.Version);
        return v;
    }

    /// <summary>EP-17-08.</summary>
    [HttpPost("encomendas/{id:guid}/correcoes-de-endereco")]
    [Capability("ocorrencias.request-client")]
    [ProducesResponseType<ClientCorrectionView>(StatusCodes.Status201Created)]
    public async Task<IActionResult> RequestCorrection(Guid id, [FromBody] CorrectionInput input, CancellationToken ct)
    {
        var (cid, _) = await once.OnceAsync("ocorrencias.request-client", new { id, input }, async () => (await incidents.RequestCorrectionAsync(id, input, ct)).Id, ct);
        var view = await incidents.ClientCorrectionViewAsync(cid, ct);
        ETags.Set(Response, view.Version);
        return Created($"/api/v1/cliente/encomendas/{id}/correcoes-de-endereco", view);
    }

    /// <summary>EP-17-11.</summary>
    [HttpGet("encomendas/{id:guid}/correcoes-de-endereco")]
    [Capability("ocorrencias.read-corrections")]
    public Task<Page<ClientCorrectionView>> ListCorrections(Guid id, [FromQuery] PageQuery page, CancellationToken ct) =>
        incidents.ListClientCorrectionsAsync(id, page, ct);

    /// <summary>EP-18-08.</summary>
    [HttpGet("comprovantes")]
    [Capability("comprovantes.read-client")]
    [AllowedQuery("shipmentId", "kind", "from", "to")]
    public Task<Page<ClientProofView>> ListProofs([FromQuery] PageQuery page, [FromQuery] Guid? shipmentId, [FromQuery] string? kind,
        [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, CancellationToken ct) => proofs.ListClientAsync(page, shipmentId, kind, from, to, ct);

    /// <summary>EP-18-09 · PDF do cliente (somente publicado; outro cliente/invalidado → 404).</summary>
    [HttpGet("comprovantes/{id:guid}/arquivo")]
    [Capability("comprovantes.download-client")]
    [Produces("application/pdf", "application/problem+json")]
    [ProducesResponseType<FileContentResult>(StatusCodes.Status200OK, "application/pdf")]
    public async Task<IActionResult> ProofPdf(Guid id, CancellationToken ct)
    {
        var (pdf, name) = await proofs.PdfAsync(id, true, ct);
        Response.Headers.CacheControl = "no-store";
        return File(pdf, "application/pdf", name);
    }

    /// <summary>EP-19-06.</summary>
    [HttpGet("reversa")]
    [Capability("reversa.read-client")]
    [AllowedQuery("status", "kind", "from", "to")]
    public Task<Page<ClientReverseView>> ListReverse([FromQuery] PageQuery page, [FromQuery] string? status, [FromQuery] string? kind,
        [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, CancellationToken ct) => reverses.ListClientAsync(page, status, kind, from, to, ct);

    /// <summary>EP-19-07.</summary>
    [HttpGet("reversa/{id:guid}")]
    [Capability("reversa.read-client")]
    public async Task<ClientReverseView> GetReverse(Guid id, CancellationToken ct)
    {
        var v = await reverses.ClientViewAsync(id, ct);
        ETags.Set(Response, v.Version);
        return v;
    }

    /// <summary>EP-19-08.</summary>
    [HttpPost("reentregas")]
    [Capability("reversa.request-client")]
    [ProducesResponseType<ClientReverseView>(StatusCodes.Status201Created)]
    public async Task<IActionResult> RequestRedelivery([FromBody] RedeliveryInput input, CancellationToken ct)
    {
        var (id, _) = await once.OnceAsync("reversa.request-client", input, async () => (await reverses.RequestRedeliveryAsync(input, ct)).Id, ct);
        var v = await reverses.ClientViewAsync(id, ct);
        ETags.Set(Response, v.Version);
        return Created($"/api/v1/cliente/reversa/{id}", v);
    }
}
