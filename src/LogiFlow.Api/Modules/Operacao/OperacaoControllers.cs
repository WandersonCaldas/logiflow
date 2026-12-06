using System.Text.Json;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Notificacoes;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Operacao.Documentos;
using Microsoft.AspNetCore.Mvc;

namespace LogiFlow.Api.Modules.Operacao;

/// <summary>Execução única por Idempotency-Key com recarga reautorizada do recurso na repetição.</summary>
public sealed class OpsCommands(Idempotency idempotency)
{
    public async Task<(Guid Id, bool Replayed)> OnceAsync(string action, object canonical, Func<Task<Guid>> run, CancellationToken ct)
    {
        var (r, replayed) = await idempotency.RunAsync(action, canonical, async () =>
        {
            var id = await run();
            return new Idempotency.Replay(id.ToString(), 200);
        }, ct);
        return (Guid.Parse(r.ResultRef!), replayed);
    }
}

/// <summary>M09/M10/M11 · portal administrativo (EP-09-01..10, EP-10-01..08, EP-11-01..05).</summary>
[ApiController]
[Route("api/v1/admin")]
[Produces("application/json")]
public sealed class OperacaoAdminController(
    PickupService pickups, ShipmentService shipments, DocumentService documents, OpsCommands once, JobService jobs,
    IOperationalSettings settings, TimeProvider clock) : ControllerBase
{
    private T Tag<T>(T view, long version)
    {
        ETags.Set(Response, version);
        return view;
    }

    // ------------------------------------------------------------------------------------------- coletas

    /// <summary>EP-09-01.</summary>
    [HttpGet("coletas")]
    [Capability("coletas.read")]
    [AllowedQuery("branchId", "clientId", "status", "from", "to", "courierId")]
    public Task<Page<PickupView>> ListPickups([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] Guid? clientId,
        [FromQuery] string? status, [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, [FromQuery] Guid? courierId,
        CancellationToken ct) =>
        pickups.ListAsync(page, branchId, clientId, status, from, to, courierId, ct);

    /// <summary>EP-09-02.</summary>
    [HttpGet("coletas/{id:guid}")]
    [Capability("coletas.read")]
    public async Task<PickupDetail> GetPickup(Guid id, CancellationToken ct)
    {
        var d = await pickups.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-09-03 · Idempotency-Key.</summary>
    [HttpPost("coletas")]
    [Capability("coletas.create")]
    [ProducesResponseType<PickupView>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreatePickup([FromBody] AdminPickupInput input, CancellationToken ct)
    {
        var (id, _) = await once.OnceAsync("coletas.create", input, async () => (await pickups.CreateAdminAsync(input, ct)).Id, ct);
        var view = await pickups.ViewAsync(id, ct);
        ETags.Set(Response, view.Version);
        return Created($"/api/v1/admin/coletas/{id}", view);
    }

    private async Task<PickupView> PickupCommandAsync(string action, Guid id, object input, Func<long, Task<Pickup>> run, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        await once.OnceAsync(action, new { id, version, input }, async () => (await run(version)).Id, ct);
        var view = await pickups.ViewAsync(id, ct);
        return Tag(view, view.Version);
    }

    /// <summary>EP-09-04 · If-Match e Idempotency-Key.</summary>
    [HttpPost("coletas/{id:guid}/aceitar")]
    [Capability("coletas.schedule")]
    public Task<PickupView> AcceptPickup(Guid id, [FromBody] PickupAcceptInput input, CancellationToken ct) =>
        PickupCommandAsync("coletas.schedule", id, input, v => pickups.AcceptAsync(id, v, input, ct), ct);

    /// <summary>EP-09-05.</summary>
    [HttpPost("coletas/{id:guid}/reagendar")]
    [Capability("coletas.schedule")]
    public Task<PickupView> ReschedulePickup(Guid id, [FromBody] RescheduleInput input, CancellationToken ct) =>
        PickupCommandAsync("coletas.reschedule", id, input, v => pickups.RescheduleAsync(id, v, input, ct), ct);

    /// <summary>EP-09-06.</summary>
    [HttpPost("coletas/{id:guid}/cancelar")]
    [Capability("coletas.cancel")]
    public Task<PickupView> CancelPickup(Guid id, [FromBody] CancelInput input, CancellationToken ct) =>
        PickupCommandAsync("coletas.cancel", id, input, v => pickups.CancelAsync(id, v, input, ct), ct);

    /// <summary>EP-09-07.</summary>
    [HttpPost("coletas/{id:guid}/atribuir")]
    [Capability("coletas.execute")]
    public Task<PickupView> AssignPickup(Guid id, [FromBody] AssignInput input, CancellationToken ct) =>
        PickupCommandAsync("coletas.assign", id, input, v => pickups.AssignAsync(id, v, input, ct), ct);

    /// <summary>EP-09-08.</summary>
    [HttpPost("coletas/{id:guid}/recolher")]
    [Capability("coletas.execute")]
    public async Task<PickupDetail> CollectPickup(Guid id, [FromBody] CollectInput input, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        await once.OnceAsync("coletas.collect", new { id, version, input }, async () => (await pickups.CollectAsync(id, version, input, ct)).Id, ct);
        var d = await pickups.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-09-09.</summary>
    [HttpPost("coletas/{id:guid}/insucesso")]
    [Capability("coletas.execute")]
    public async Task<PickupDetail> FailPickup(Guid id, [FromBody] FailInput input, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        await once.OnceAsync("coletas.fail", new { id, version, input }, async () => (await pickups.FailAsync(id, version, input, ct)).Id, ct);
        var d = await pickups.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    private async Task<IActionResult> EnqueueBulkAsync(string action, string kind, BulkInput input, IReadOnlyDictionary<string, string> actions,
        CancellationToken ct)
    {
        var payload = await Bulk.ValidateAsync(input, actions, settings, clock, ct);
        var (id, _) = await once.OnceAsync(action, payload, async () =>
            (await jobs.EnqueueAsync(kind, payload, total: payload.Items.Count, ct: ct)).Id, ct);
        var view = await jobs.DetailAsync(id, new PageQuery(), ct);
        return Accepted($"/api/v1/admin/processamentos/{id}", new JobRef(id, view.Job.Status));
    }

    /// <summary>EP-09-10 · Bulk&lt;atribuir/cancelar/recolher/insucesso&gt; → 202 JobRef.</summary>
    [HttpPost("coletas/lotes")]
    [Capability("coletas.batch")]
    [ProducesResponseType<JobRef>(StatusCodes.Status202Accepted)]
    public Task<IActionResult> PickupBatch([FromBody] BulkInput input, CancellationToken ct) =>
        EnqueueBulkAsync("coletas.batch", PickupBatchJob.KindName, input, Bulk.PickupActions, ct);

    // ------------------------------------------------------------------------------------------- encomendas

    /// <summary>EP-10-01.</summary>
    [HttpGet("encomendas")]
    [Capability("encomendas.read")]
    [AllowedQuery("branchId", "clientId", "serviceId", "status", "from", "to")]
    public Task<Page<ShipmentView>> ListShipments([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] Guid? clientId,
        [FromQuery] Guid? serviceId, [FromQuery] string? status, [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to,
        CancellationToken ct) =>
        shipments.ListAsync(page, branchId, clientId, serviceId, status, from, to, ct);

    /// <summary>EP-10-02.</summary>
    [HttpGet("encomendas/{id:guid}")]
    [Capability("encomendas.read")]
    public async Task<ShipmentDetail> GetShipment(Guid id, CancellationToken ct)
    {
        var d = await shipments.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-10-03 · Idempotency-Key; referência repetida com o mesmo conteúdo devolve o pedido existente.</summary>
    [HttpPost("encomendas")]
    [Capability("encomendas.create")]
    [ProducesResponseType<ShipmentView>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateShipment([FromBody] AdminShipmentInput input, CancellationToken ct)
    {
        var (id, _) = await once.OnceAsync("encomendas.create", input, async () => (await shipments.CreateAdminAsync(input, ct)).Id, ct);
        var view = await shipments.AdminViewAsync(id, ct);
        ETags.Set(Response, view.Version);
        return Created($"/api/v1/admin/encomendas/{id}", view);
    }

    /// <summary>EP-10-04 · ShipmentInput parcial (ao menos um campo), somente antes do aceite. If-Match.</summary>
    [HttpPatch("encomendas/{id:guid}")]
    [Capability("encomendas.edit")]
    [Consumes("application/json")]
    public async Task<ShipmentDetail> PatchShipment(Guid id, [FromBody] JsonElement input, CancellationToken ct)
    {
        var d = await shipments.PatchAsync(id, IfMatch.Read(Request), input, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-10-05 · If-Match e Idempotency-Key.</summary>
    [HttpPost("encomendas/{id:guid}/aceitar")]
    [Capability("encomendas.accept")]
    public async Task<ShipmentDetail> AcceptShipment(Guid id, [FromBody] ShipmentAcceptInput input, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        await once.OnceAsync("encomendas.accept", new { id, version, input }, async () => (await shipments.AcceptAsync(id, version, input, ct)).Id, ct);
        var d = await shipments.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-10-06.</summary>
    [HttpPost("encomendas/{id:guid}/cancelar")]
    [Capability("encomendas.cancel")]
    public async Task<ShipmentView> CancelShipment(Guid id, [FromBody] CancelInput input, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        await once.OnceAsync("encomendas.cancel", new { id, version, input }, async () => (await shipments.CancelAsync(id, version, input, ct)).Id, ct);
        var v = await shipments.AdminViewAsync(id, ct);
        return Tag(v, v.Version);
    }

    /// <summary>EP-10-07 · Bulk&lt;aceitar/cancelar&gt; → 202 JobRef.</summary>
    [HttpPost("encomendas/lotes")]
    [Capability("encomendas.batch")]
    [ProducesResponseType<JobRef>(StatusCodes.Status202Accepted)]
    public Task<IActionResult> ShipmentBatch([FromBody] BulkInput input, CancellationToken ct) =>
        EnqueueBulkAsync("encomendas.batch", ShipmentBatchJob.KindName, input, Bulk.ShipmentActions, ct);

    /// <summary>EP-10-08.</summary>
    [HttpGet("encomendas/{id:guid}/eventos")]
    [Capability("encomendas.read")]
    [AllowedQuery]
    public Task<Page<EventView>> ShipmentEvents(Guid id, [FromQuery] PageQuery page, CancellationToken ct) =>
        shipments.EventsAsync(id, page, ct);

    // ------------------------------------------------------------------------------------------- documentos

    /// <summary>EP-11-01.</summary>
    [HttpGet("documentos")]
    [Capability("minutas-etiquetas.read")]
    [AllowedQuery("shipmentId", "kind", "status")]
    public Task<Page<DocumentView>> ListDocuments([FromQuery] PageQuery page, [FromQuery] Guid? shipmentId, [FromQuery] string? kind,
        [FromQuery] string? status, CancellationToken ct) =>
        documents.ListAsync(page, shipmentId, kind, status, ct);

    /// <summary>EP-11-02 · emissão/reimpressão assíncrona (Idempotency-Key) → 202 JobRef.</summary>
    [HttpPost("encomendas/{id:guid}/documentos")]
    [Capability("minutas-etiquetas.issue")]
    [ProducesResponseType<JobRef>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> IssueDocuments(Guid id, [FromBody] DocumentIssueInput input, CancellationToken ct)
    {
        var (jobId, _) = await once.OnceAsync("minutas-etiquetas.issue", new { id, input }, async () =>
        {
            var prepared = await documents.PrepareAsync(id, null, input, ct);
            var payload = new DocumentJobPayload(prepared.ShipmentId, prepared.Render, prepared.Reprint);
            return (await jobs.EnqueueAsync(DocumentIssueJob.KindName, payload, prepared.BranchId, sourceId: prepared.ShipmentId,
                total: prepared.Render.Count + prepared.Reprint.Count, ct: ct)).Id;
        }, ct);
        var job = await jobs.DetailAsync(jobId, new PageQuery(), ct);
        return Accepted($"/api/v1/admin/processamentos/{jobId}", new JobRef(jobId, job.Job.Status));
    }

    /// <summary>EP-11-03 · PDF (anexo, sem cache). Pendente → 409 ARQUIVO_PENDENTE.</summary>
    [HttpGet("documentos/{id:guid}/arquivo")]
    [Capability("minutas-etiquetas.download")]
    [Produces("application/pdf", "application/problem+json")]
    public async Task<IActionResult> DownloadDocument(Guid id, CancellationToken ct)
    {
        var (_, file) = await documents.AuthorizeDownloadAsync(id, ct);
        var stream = await documents.OpenAsync(file, Response, ct);
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.ContentLength = file.SizeBytes;
        return new FileStreamResult(stream, "application/pdf") { FileDownloadName = file.SafeName, EnableRangeProcessing = false };
    }

    /// <summary>EP-11-04 · Bulk&lt;emitir, kind, format, volumeIds?&gt; → 202 JobRef.</summary>
    [HttpPost("documentos/lotes")]
    [Capability("minutas-etiquetas.batch")]
    [ProducesResponseType<JobRef>(StatusCodes.Status202Accepted)]
    public Task<IActionResult> DocumentBatch([FromBody] BulkInput input, CancellationToken ct) =>
        EnqueueBulkAsync("minutas-etiquetas.batch", DocumentBatchJob.KindName, input, Bulk.DocumentActions, ct);

    /// <summary>EP-11-05 · leitura por código (teclado ou QR).</summary>
    [HttpGet("volumes/por-codigo/{code}")]
    [Capability("minutas-etiquetas.scan")]
    public async Task<VolumeView> Scan(string code, CancellationToken ct)
    {
        var v = await documents.ScanAsync(code, ct);
        return Tag(v, v.Version);
    }
}

/// <summary>M09/M10 · portal do cliente (EP-09-11..14, EP-10-09..13). Cliente e filial inferidos no servidor.</summary>
[ApiController]
[Route("api/v1/cliente")]
[Produces("application/json")]
public sealed class OperacaoClienteController(PickupService pickups, ShipmentService shipments, OpsCommands once) : ControllerBase
{
    /// <summary>EP-09-11.</summary>
    [HttpGet("coletas")]
    [Capability("coletas.read-client")]
    [AllowedQuery("from", "to", "status")]
    public Task<Page<ClientPickupView>> ListPickups([FromQuery] PageQuery page, [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to,
        [FromQuery] string? status, CancellationToken ct) =>
        pickups.ListClientAsync(page, status, from, to, ct);

    /// <summary>EP-09-12.</summary>
    [HttpGet("coletas/{id:guid}")]
    [Capability("coletas.read-client")]
    public async Task<ClientPickupDetail> GetPickup(Guid id, CancellationToken ct)
    {
        var d = await pickups.ClientDetailAsync(id, ct);
        ETags.Set(Response, d.Version);
        return d;
    }

    /// <summary>EP-09-13 · Idempotency-Key.</summary>
    [HttpPost("coletas")]
    [Capability("coletas.create-client")]
    [ProducesResponseType<ClientPickupView>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreatePickup([FromBody] PickupInput input, CancellationToken ct)
    {
        var (id, _) = await once.OnceAsync("coletas.create-client", input, async () => (await pickups.CreateClientAsync(input, ct)).Id, ct);
        var view = await pickups.ClientViewAsync(id, ct);
        ETags.Set(Response, view.Version);
        return Created($"/api/v1/cliente/coletas/{id}", view);
    }

    /// <summary>EP-09-14 · somente antes do agendamento. If-Match e Idempotency-Key.</summary>
    [HttpPost("coletas/{id:guid}/cancelar")]
    [Capability("coletas.cancel-client")]
    public async Task<ClientPickupView> CancelPickup(Guid id, [FromBody] CancelInput input, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        await once.OnceAsync("coletas.cancel-client", new { id, version, input }, async () => (await pickups.CancelAsync(id, version, input, ct)).Id, ct);
        var view = await pickups.ClientViewAsync(id, ct);
        ETags.Set(Response, view.Version);
        return view;
    }

    /// <summary>EP-10-09.</summary>
    [HttpGet("encomendas")]
    [Capability("encomendas.read-client")]
    [AllowedQuery("status", "from", "to")]
    public Task<Page<ClientShipmentView>> ListShipments([FromQuery] PageQuery page, [FromQuery] string? status, [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to, CancellationToken ct) =>
        shipments.ListClientAsync(page, status, from, to, ct);

    /// <summary>EP-10-10 · Idempotency-Key.</summary>
    [HttpPost("encomendas")]
    [Capability("encomendas.create-client")]
    [ProducesResponseType<ClientShipmentView>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateShipment([FromBody] ShipmentInput input, CancellationToken ct)
    {
        var (id, _) = await once.OnceAsync("encomendas.create-client", input, async () => (await shipments.CreateClientAsync(input, ct)).Id, ct);
        var view = await shipments.ClientViewAsync(id, ct);
        ETags.Set(Response, view.Version);
        return Created($"/api/v1/cliente/encomendas/{id}", view);
    }

    /// <summary>EP-10-11.</summary>
    [HttpGet("encomendas/{id:guid}")]
    [Capability("encomendas.read-client")]
    public async Task<ClientShipmentDetail> GetShipment(Guid id, CancellationToken ct)
    {
        var d = await shipments.ClientDetailAsync(id, ct);
        ETags.Set(Response, d.Version);
        return d;
    }

    /// <summary>EP-10-12.</summary>
    [HttpGet("encomendas/{id:guid}/eventos")]
    [Capability("encomendas.read-client")]
    [AllowedQuery]
    public Task<Page<ClientEventView>> ShipmentEvents(Guid id, [FromQuery] PageQuery page, CancellationToken ct) =>
        shipments.ClientEventsAsync(id, page, ct);

    /// <summary>EP-10-13 · somente pedido solicitado. If-Match e Idempotency-Key.</summary>
    [HttpPost("encomendas/{id:guid}/cancelar")]
    [Capability("encomendas.cancel-client")]
    public async Task<ClientShipmentView> CancelShipment(Guid id, [FromBody] CancelInput input, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        await once.OnceAsync("encomendas.cancel-client", new { id, version, input }, async () => (await shipments.CancelAsync(id, version, input, ct)).Id, ct);
        var view = await shipments.ClientViewAsync(id, ct);
        ETags.Set(Response, view.Version);
        return view;
    }
}
