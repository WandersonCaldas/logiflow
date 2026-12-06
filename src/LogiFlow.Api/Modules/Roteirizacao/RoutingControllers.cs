using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Notificacoes;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Operacao;
using Microsoft.AspNetCore.Mvc;

namespace LogiFlow.Api.Modules.Roteirizacao;

/// <summary>M14 · planejamento e roteirização (EP-14-01..10).</summary>
[ApiController]
[Route("api/v1/admin")]
[Produces("application/json")]
public sealed class RoteirizacaoController(RouteService routes, OptimizationService optimizations, OpsCommands once) : ControllerBase
{
    private T Tag<T>(T view, long version)
    {
        ETags.Set(Response, version);
        return view;
    }

    /// <summary>EP-14-01.</summary>
    [HttpGet("rotas")]
    [Capability("roteirizacao.read")]
    [AllowedQuery("branchId", "date", "status", "courierId")]
    public Task<Page<RouteView>> List([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] DateOnly? date, [FromQuery] string? status,
        [FromQuery] Guid? courierId, CancellationToken ct) => routes.ListAsync(page, branchId, date, status, courierId, ct);

    /// <summary>EP-14-02.</summary>
    [HttpGet("rotas/{id:guid}")]
    [Capability("roteirizacao.read")]
    public async Task<RouteDetail> Get(Guid id, CancellationToken ct)
    {
        var d = await routes.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-14-03 · criação com If-None-Match: * ou alteração do rascunho com If-Match.</summary>
    [HttpPut("rotas/{id:guid}")]
    [Capability("roteirizacao.edit")]
    [ProducesResponseType<RouteDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<RouteDetail>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Put(Guid id, [FromBody] RouteInput input, CancellationToken ct)
    {
        var r = await routes.PutAsync(id, input, ct);
        ETags.Set(Response, r.View.Version);
        return r.Created ? Created($"/api/v1/admin/rotas/{id}", r.View) : Ok(r.View);
    }

    /// <summary>EP-14-04 · consulta sem mutação.</summary>
    [HttpPost("rotas/{id:guid}/validar")]
    [Capability("roteirizacao.validate")]
    public Task<RouteValidation> Validate(Guid id, CancellationToken ct) => routes.ValidateAsync(id, ct);

    private async Task<RouteDetail> CommandAsync(string action, Guid id, object input, Func<long, Task<Route>> run, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        await once.OnceAsync(action, new { id, version, input }, async () => (await run(version)).Id, ct);
        var d = await routes.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-14-05.</summary>
    [HttpPost("rotas/{id:guid}/publicar")]
    [Capability("roteirizacao.publish")]
    public Task<RouteDetail> Publish(Guid id, CancellationToken ct) =>
        CommandAsync("roteirizacao.publish", id, new { }, v => routes.PublishAsync(id, v, ct), ct);

    /// <summary>EP-14-06.</summary>
    [HttpPost("rotas/{id:guid}/despublicar")]
    [Capability("roteirizacao.unpublish")]
    public Task<RouteDetail> Unpublish(Guid id, [FromBody] RouteReasonInput input, CancellationToken ct) =>
        CommandAsync("roteirizacao.unpublish", id, input, v => routes.UnpublishAsync(id, v, input, ct), ct);

    /// <summary>EP-14-10.</summary>
    [HttpPost("rotas/{id:guid}/arquivar")]
    [Capability("roteirizacao.unpublish")]
    public Task<RouteDetail> Archive(Guid id, [FromBody] RouteReasonInput input, CancellationToken ct) =>
        CommandAsync("roteirizacao.archive", id, input, v => routes.ArchiveAsync(id, v, input, ct), ct);

    /// <summary>EP-14-07 · 202 JobRef; acompanhamento em /roteirizacoes/{id} (mesmo ID do job).</summary>
    [HttpPost("roteirizacoes")]
    [Capability("roteirizacao.optimize")]
    [ProducesResponseType<JobRef>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Optimize([FromBody] OptimizationInput input, CancellationToken ct)
    {
        var (id, _) = await once.OnceAsync("roteirizacao.optimize", input, async () => (await optimizations.RequestAsync(input, ct)).Id, ct);
        var view = await optimizations.ViewAsync(id, ct);
        return Accepted($"/api/v1/admin/roteirizacoes/{id}", new JobRef(id, view.State));
    }

    /// <summary>EP-14-08.</summary>
    [HttpGet("roteirizacoes/{id:guid}")]
    [Capability("roteirizacao.read-proposals")]
    public async Task<OptimizationView> GetOptimization(Guid id, CancellationToken ct)
    {
        var v = await optimizations.ViewAsync(id, ct);
        return Tag(v, v.Version);
    }

    /// <summary>EP-14-09 · If-Match da roteirização; 201 com os rascunhos criados.</summary>
    [HttpPost("roteirizacoes/{id:guid}/aplicar")]
    [Capability("roteirizacao.edit")]
    [ProducesResponseType<IReadOnlyList<RouteView>>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Apply(Guid id, [FromBody] ApplyProposalInput input, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        IReadOnlyList<Guid> created = [];
        await once.OnceAsync("roteirizacao.apply", new { id, version, input }, async () =>
        {
            created = await optimizations.ApplyAsync(id, version, input, ct);
            return id;
        }, ct);
        // Repetição idempotente: devolve os rascunhos já criados a partir desta roteirização.
        var views = await routes.ViewsAsync(created.Count > 0 ? created : await routes.IdsByOptimizationAsync(id, ct), ct);
        return StatusCode(StatusCodes.Status201Created, views);
    }
}

/// <summary>M15 · romaneios (EP-15-01..08).</summary>
[ApiController]
[Route("api/v1/admin")]
[Produces("application/json")]
public sealed class RomaneiosController(ManifestService manifests, OpsCommands once, JobService jobs, IOperationalSettings settings, TimeProvider clock)
    : ControllerBase
{
    private T Tag<T>(T view, long version)
    {
        ETags.Set(Response, version);
        return view;
    }

    /// <summary>EP-15-01.</summary>
    [HttpGet("romaneios")]
    [Capability("romaneios.read")]
    [AllowedQuery("branchId", "status", "from", "to")]
    public Task<Page<ManifestView>> List([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] string? status, [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to, CancellationToken ct) => manifests.ListAsync(page, branchId, status, from, to, ct);

    /// <summary>EP-15-02.</summary>
    [HttpGet("romaneios/{id:guid}")]
    [Capability("romaneios.read")]
    public async Task<ManifestDetail> Get(Guid id, CancellationToken ct)
    {
        var d = await manifests.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-15-03 · Idempotency-Key.</summary>
    [HttpPost("romaneios")]
    [Capability("romaneios.create")]
    [ProducesResponseType<ManifestView>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] ManifestCreateInput input, CancellationToken ct)
    {
        var (id, _) = await once.OnceAsync("romaneios.create", input, async () => (await manifests.CreateAsync(input, ct)).Id, ct);
        var view = await manifests.ViewAsync(id, ct);
        ETags.Set(Response, view.Version);
        return Created($"/api/v1/admin/romaneios/{id}", view);
    }

    private async Task<ManifestDetail> CommandAsync(string action, Guid id, object input, Func<long, Task<Guid>> run, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        await once.OnceAsync(action, new { id, version, input }, () => run(version), ct);
        var d = await manifests.DetailAsync(id, ct);
        return Tag(d, d.Version);
    }

    /// <summary>EP-15-04.</summary>
    [HttpPost("romaneios/{id:guid}/fechar")]
    [Capability("romaneios.close")]
    public Task<ManifestDetail> Close(Guid id, CancellationToken ct) =>
        CommandAsync("romaneios.close", id, new { }, async v => (await manifests.CloseAsync(id, v, ct)).Manifest.Id, ct);

    /// <summary>EP-15-05 · PDF privado (revisão informada ou última fechada); pendente → 409 ARQUIVO_PENDENTE.</summary>
    [HttpGet("romaneios/{id:guid}/arquivo")]
    [Capability("romaneios.download")]
    [AllowedQuery("revision")]
    [Produces("application/pdf", "application/problem+json")]
    public async Task<IActionResult> Download(Guid id, [FromQuery] int? revision, CancellationToken ct)
    {
        var file = await manifests.AuthorizeDownloadAsync(id, revision, ct);
        var stream = await manifests.OpenAsync(file, Response, ct);
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.ContentLength = file.SizeBytes;
        return new FileStreamResult(stream, "application/pdf") { FileDownloadName = file.SafeName, EnableRangeProcessing = false };
    }

    /// <summary>EP-15-06.</summary>
    [HttpPost("romaneios/{id:guid}/reabrir")]
    [Capability("romaneios.reopen")]
    public Task<ManifestDetail> Reopen(Guid id, [FromBody] RouteReasonInput input, CancellationToken ct) =>
        CommandAsync("romaneios.reopen", id, input, async v => (await manifests.ReopenAsync(id, v, input, ct)).Id, ct);

    /// <summary>EP-15-07 · Bulk&lt;imprimir, revision?&gt; → 202 JobRef; PDF único do lote no resultado do job.</summary>
    [HttpPost("romaneios/impressao")]
    [Capability("romaneios.download-batch")]
    [ProducesResponseType<JobRef>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Print([FromBody] BulkInput input, CancellationToken ct)
    {
        var payload = await Bulk.ValidateAsync(input, ManifestPrintJob.Actions, settings, clock, ct);
        var (id, _) = await once.OnceAsync("romaneios.download-batch", input, async () =>
            (await jobs.EnqueueAsync(ManifestPrintJob.KindName, payload, total: payload.Items.Count, ct: ct)).Id, ct);
        var view = await jobs.DetailAsync(id, new PageQuery(), ct);
        return Accepted($"/api/v1/admin/processamentos/{id}", new JobRef(id, view.Job.Status));
    }

    /// <summary>EP-15-08.</summary>
    [HttpPost("romaneios/{id:guid}/encerrar")]
    [Capability("romaneios.finish")]
    public Task<ManifestDetail> Finish(Guid id, [FromBody] ManifestFinishInput input, CancellationToken ct) =>
        CommandAsync("romaneios.finish", id, input, async v => (await manifests.FinishAsync(id, v, input, ct)).Id, ct);
}
