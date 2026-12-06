using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Notificacoes;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Operacao;
using Microsoft.AspNetCore.Mvc;

namespace LogiFlow.Api.Modules.Custodia;

/// <summary>M12 · custódia (EP-12-01..09) e M13 · expedição e transferências (EP-13-01..14), portal administrativo.</summary>
[ApiController]
[Route("api/v1/admin")]
[Produces("application/json")]
public sealed class CustodiaAdminController(
    CustodyService custody, ReconciliationService reconciliations, TransferService transfers, DispatchService dispatches, CustodyKit ck,
    OpsCommands once, JobService jobs, IOperationalSettings settings, TimeProvider clock) : ControllerBase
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
        var (id, _) = await once.OnceAsync(action, payload, async () =>
            (await jobs.EnqueueAsync(kind, payload, total: payload.Items.Count, ct: ct)).Id, ct);
        var view = await jobs.DetailAsync(id, new PageQuery(), ct);
        return Accepted($"/api/v1/admin/processamentos/{id}", new JobRef(id, view.Job.Status));
    }

    // ------------------------------------------------------------------------------------------- custódia (M12)

    /// <summary>EP-12-01 · posição de custódia (+ filtro aditivo blocked).</summary>
    [HttpGet("custodia/volumes")]
    [Capability("custodia.read")]
    [AllowedQuery("branchId", "depotId", "holderId", "state", "clientId", "blocked")]
    public Task<Page<CustodyView>> ListVolumes([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] Guid? depotId,
        [FromQuery] Guid? holderId, [FromQuery] string? state, [FromQuery] Guid? clientId, [FromQuery] bool? blocked, CancellationToken ct) =>
        custody.ListAsync(page, branchId, depotId, holderId, state, clientId, blocked, ct);

    /// <summary>TL-12-01 · contadores por tipo de posse no mesmo recorte (leitura auxiliar).</summary>
    [HttpGet("custodia/volumes/contadores")]
    [Capability("custodia.read")]
    [AllowedQuery("branchId", "depotId", "holderId", "clientId")]
    public Task<CustodyCounters> Counters([FromQuery] Guid? branchId, [FromQuery] Guid? depotId, [FromQuery] Guid? holderId, [FromQuery] Guid? clientId,
        CancellationToken ct) =>
        custody.CountersAsync(branchId, depotId, holderId, clientId, ct);

    /// <summary>TL-12-03 · posição de um volume (ETag para os comandos do extrato).</summary>
    [HttpGet("custodia/volumes/{id:guid}")]
    [Capability("custodia.read")]
    public async Task<CustodyView> GetVolume(Guid id, CancellationToken ct)
    {
        var v = await custody.ViewAsync(id, ct);
        return Tag(v, v.Version);
    }

    private async Task<MovementView> VolumeCommandAsync(string action, Guid id, object input, Func<long, Task<Guid>> run, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        var (movementId, _) = await once.OnceAsync(action, new { id, version, input }, () => run(version), ct);
        var current = await custody.ViewAsync(id, ct);
        ETags.Set(Response, current.Version);
        return await ck.MovementAsync(movementId, ct);
    }

    /// <summary>EP-12-02 · If-Match (volume) e Idempotency-Key.</summary>
    [HttpPost("custodia/volumes/{id:guid}/receber")]
    [Capability("custodia.receive")]
    public Task<MovementView> Receive(Guid id, [FromBody] ReceiveInput input, CancellationToken ct) =>
        VolumeCommandAsync("custodia.receive", id, input, v => custody.ReceiveAsync(id, v, input, ct), ct);

    /// <summary>EP-12-03.</summary>
    [HttpPost("custodia/volumes/{id:guid}/triar")]
    [Capability("custodia.receive")]
    public Task<MovementView> SortVolume(Guid id, [FromBody] SortInput input, CancellationToken ct) =>
        VolumeCommandAsync("custodia.sort", id, input, v => custody.SortAsync(id, v, input, ct), ct);

    /// <summary>EP-12-04 · Bulk&lt;receber/triar&gt; → 202 JobRef.</summary>
    [HttpPost("custodia/lotes")]
    [Capability("custodia.batch")]
    [ProducesResponseType<JobRef>(StatusCodes.Status202Accepted)]
    public Task<IActionResult> CustodyBatch([FromBody] BulkInput input, CancellationToken ct) =>
        EnqueueBulkAsync("custodia.batch", CustodyBatchJob.KindName, input, CustodiaBulk.CustodyActions, ct);

    /// <summary>EP-12-05 · Idempotency-Key.</summary>
    [HttpPost("custodia/conciliacoes")]
    [Capability("custodia.reconcile")]
    [ProducesResponseType<ReconciliationView>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Reconcile([FromBody] ReconciliationInput input, CancellationToken ct)
    {
        var (id, _) = await once.OnceAsync("custodia.reconcile", input, () => reconciliations.CreateAsync(input, ct), ct);
        var view = await reconciliations.DetailAsync(id, ct);
        ETags.Set(Response, view.Version);
        return Created($"/api/v1/admin/custodia/conciliacoes/{id}", view);
    }

    /// <summary>EP-12-06.</summary>
    [HttpGet("custodia/volumes/{id:guid}/movimentos")]
    [Capability("custodia.read")]
    public Task<Page<MovementView>> Movements(Guid id, [FromQuery] PageQuery page, CancellationToken ct) => custody.MovementsAsync(id, page, ct);

    /// <summary>EP-12-07.</summary>
    [HttpGet("custodia/conciliacoes")]
    [Capability("custodia.read")]
    [AllowedQuery("depotId", "status")]
    public Task<Page<ReconciliationView>> ListReconciliations([FromQuery] PageQuery page, [FromQuery] Guid? depotId, [FromQuery] string? status,
        CancellationToken ct) =>
        reconciliations.ListAsync(page, depotId, status, ct);

    /// <summary>TL-12-04 · detalhe da sessão (ETag para EP-12-08).</summary>
    [HttpGet("custodia/conciliacoes/{id:guid}")]
    [Capability("custodia.read")]
    public async Task<ReconciliationView> GetReconciliation(Guid id, CancellationToken ct)
    {
        var view = await reconciliations.DetailAsync(id, ct);
        return Tag(view, view.Version);
    }

    /// <summary>EP-12-08 · If-Match (conciliação) e Idempotency-Key.</summary>
    [HttpPost("custodia/conciliacoes/{id:guid}/resolver")]
    [Capability("custodia.resolve")]
    public async Task<ReconciliationView> Resolve(Guid id, [FromBody] ResolveInput input, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        await once.OnceAsync("custodia.resolve", new { id, version, input }, () => reconciliations.ResolveAsync(id, version, input, ct), ct);
        var view = await reconciliations.DetailAsync(id, ct);
        return Tag(view, view.Version);
    }

    /// <summary>EP-12-09 · If-Match (volume) e Idempotency-Key.</summary>
    [HttpPost("custodia/volumes/{id:guid}/compensar")]
    [Capability("custodia.reverse")]
    public Task<MovementView> Compensate(Guid id, [FromBody] CompensateInput input, CancellationToken ct) =>
        VolumeCommandAsync("custodia.reverse", id, input, v => custody.CompensateAsync(id, v, input, ct), ct);

    // ------------------------------------------------------------------------------------------- expedição (M13)

    /// <summary>EP-13-01.</summary>
    [HttpGet("expedicoes")]
    [Capability("expedicao.read")]
    [AllowedQuery("branchId", "depotId", "status", "from", "to")]
    public Task<Page<DispatchView>> ListDispatches([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] Guid? depotId,
        [FromQuery] string? status, [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, CancellationToken ct) =>
        dispatches.ListAsync(page, branchId, depotId, status, from, to, ct);

    /// <summary>EP-13-02.</summary>
    [HttpGet("expedicoes/{id:guid}")]
    [Capability("expedicao.read")]
    public async Task<DispatchDetail> GetDispatch(Guid id, CancellationToken ct)
    {
        var d = await dispatches.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-13-03 · Idempotency-Key.</summary>
    [HttpPost("expedicoes")]
    [Capability("expedicao.open")]
    [ProducesResponseType<DispatchView>(StatusCodes.Status201Created)]
    public async Task<IActionResult> OpenDispatch([FromBody] DispatchOpenInput input, CancellationToken ct)
    {
        var (id, _) = await once.OnceAsync("expedicao.open", input, () => dispatches.OpenAsync(input, ct), ct);
        var d = await dispatches.DetailAsync(id, ct);
        ETags.Set(Response, d.Version);
        return Created($"/api/v1/admin/expedicoes/{id}", new DispatchView(d.Id, d.Version, d.CreatedAt, d.UpdatedAt, d.BranchId, d.ManifestId, d.DepotId,
            d.Status, d.ReleasedAt, d.Expected, d.Checked, d.ManifestNumber, d.ManifestRevision, d.CourierId, d.VehicleId));
    }

    private async Task<DispatchDetail> DispatchCommandAsync(string action, Guid id, object input, Func<long, Task<Guid>> run, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        await once.OnceAsync(action, new { id, version, input }, () => run(version), ct);
        var d = await dispatches.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-13-04 · If-Match e Idempotency-Key.</summary>
    [HttpPost("expedicoes/{id:guid}/conferir")]
    [Capability("expedicao.check")]
    public Task<DispatchDetail> CheckDispatch(Guid id, [FromBody] DispatchCheckInput input, CancellationToken ct) =>
        DispatchCommandAsync("expedicao.check", id, input, v => dispatches.CheckAsync(id, v, input, ct), ct);

    /// <summary>EP-13-05.</summary>
    [HttpPost("expedicoes/{id:guid}/liberar")]
    [Capability("expedicao.release")]
    public Task<DispatchDetail> ReleaseDispatch(Guid id, [FromBody] DispatchReleaseInput input, CancellationToken ct) =>
        DispatchCommandAsync("expedicao.release", id, input, v => dispatches.ReleaseAsync(id, v, input, ct), ct);

    /// <summary>EP-13-06 · Bulk&lt;abrir/liberar&gt; → 202 JobRef.</summary>
    [HttpPost("expedicoes/lotes")]
    [Capability("expedicao.batch")]
    [ProducesResponseType<JobRef>(StatusCodes.Status202Accepted)]
    public Task<IActionResult> DispatchBatch([FromBody] BulkInput input, CancellationToken ct) =>
        EnqueueBulkAsync("expedicao.batch", DispatchBatchJob.KindName, input, CustodiaBulk.DispatchActions, ct);

    /// <summary>EP-13-07.</summary>
    [HttpPost("expedicoes/{id:guid}/cancelar")]
    [Capability("expedicao.cancel")]
    public async Task<DispatchView> CancelDispatch(Guid id, [FromBody] ReasonInput input, CancellationToken ct)
    {
        var d = await DispatchCommandAsync("expedicao.cancel", id, input, v => dispatches.CancelAsync(id, v, input, ct), ct);
        return new DispatchView(d.Id, d.Version, d.CreatedAt, d.UpdatedAt, d.BranchId, d.ManifestId, d.DepotId, d.Status, d.ReleasedAt, d.Expected, d.Checked,
            d.ManifestNumber, d.ManifestRevision, d.CourierId, d.VehicleId);
    }

    // ------------------------------------------------------------------------------------------- transferências (M13)

    /// <summary>EP-13-08.</summary>
    [HttpGet("transferencias")]
    [Capability("expedicao.read-transfer")]
    [AllowedQuery("branchId", "status", "from", "to")]
    public Task<Page<TransferView>> ListTransfers([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] string? status,
        [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, CancellationToken ct) =>
        transfers.ListAsync(page, branchId, status, from, to, ct);

    /// <summary>TL-13-04 /novo · depósitos de destino (código e nome de todas as filiais ativas).</summary>
    [HttpGet("transferencias/depositos")]
    [Capability("expedicao.create-transfer")]
    public Task<IReadOnlyList<TransferDepotView>> TransferDepots(CancellationToken ct) => transfers.DepotsAsync(ct);

    /// <summary>EP-13-09.</summary>
    [HttpGet("transferencias/{id:guid}")]
    [Capability("expedicao.read-transfer")]
    public async Task<TransferDetail> GetTransfer(Guid id, CancellationToken ct)
    {
        var d = await transfers.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-13-10 · Idempotency-Key.</summary>
    [HttpPost("transferencias")]
    [Capability("expedicao.create-transfer")]
    [ProducesResponseType<TransferDetail>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateTransfer([FromBody] TransferCreateInput input, CancellationToken ct)
    {
        var (id, _) = await once.OnceAsync("expedicao.create-transfer", input, () => transfers.CreateAsync(input, ct), ct);
        var d = await transfers.DetailAsync(id, ct);
        ETags.Set(Response, d.Version);
        return Created($"/api/v1/admin/transferencias/{id}", d);
    }

    private async Task<TransferDetail> TransferCommandAsync(string action, Guid id, object input, Func<long, Task<Guid>> run, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        await once.OnceAsync(action, new { id, version, input }, () => run(version), ct);
        var d = await transfers.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-13-11 · If-Match e Idempotency-Key.</summary>
    [HttpPost("transferencias/{id:guid}/embarcar")]
    [Capability("expedicao.ship-transfer")]
    public Task<TransferDetail> ShipTransfer(Guid id, [FromBody] TransferShipInput input, CancellationToken ct) =>
        TransferCommandAsync("expedicao.ship-transfer", id, input, v => transfers.ShipAsync(id, v, input, ct), ct);

    /// <summary>EP-13-12 · resultado por volume e divergências da leitura (excedente/duplicado) na resposta.</summary>
    [HttpPost("transferencias/{id:guid}/receber")]
    [Capability("expedicao.receive-transfer")]
    public async Task<TransferDetail> ReceiveTransfer(Guid id, [FromBody] TransferReceiveInput input, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        IReadOnlyList<Discrepancy> receipt = [];
        await once.OnceAsync("expedicao.receive-transfer", new { id, version, input }, async () =>
        {
            var (tid, r) = await transfers.ReceiveAsync(id, version, input, ct);
            receipt = r;
            return tid;
        }, ct);
        var d = await transfers.DetailAsync(id, ct, receipt);
        return Tag(d, d.Version);
    }

    /// <summary>EP-13-13.</summary>
    [HttpPost("transferencias/{id:guid}/cancelar")]
    [Capability("expedicao.cancel-transfer")]
    public Task<TransferDetail> CancelTransfer(Guid id, [FromBody] ReasonInput input, CancellationToken ct) =>
        TransferCommandAsync("expedicao.cancel-transfer", id, input, v => transfers.CancelAsync(id, v, input, ct), ct);

    /// <summary>EP-13-14 · relação A4 (anexo, sem cache).</summary>
    [HttpGet("transferencias/{id:guid}/arquivo")]
    [Capability("expedicao.download-transfer")]
    [Produces("application/pdf", "application/problem+json")]
    public async Task<IActionResult> DownloadTransfer(Guid id, CancellationToken ct)
    {
        var (_, file) = await transfers.AuthorizeDownloadAsync(id, ct);
        var stream = await transfers.OpenAsync(file, Response, ct);
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.ContentLength = file.SizeBytes;
        return new FileStreamResult(stream, "application/pdf") { FileDownloadName = file.SafeName, EnableRangeProcessing = false };
    }
}
