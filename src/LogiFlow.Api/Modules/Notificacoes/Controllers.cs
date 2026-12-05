using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using Microsoft.AspNetCore.Mvc;

namespace LogiFlow.Api.Modules.Notificacoes;

/// <summary>Respostas de download: anexo, MIME correto, sem cache e sem sniffing (docs/fundacao/api.md).</summary>
internal static class Downloads
{
    public static async Task<IActionResult> StreamAsync(ControllerBase c, FileService files, FileAsset f, CancellationToken ct)
    {
        var stream = await files.OpenAsync(f, c.Response, ct);
        c.Response.Headers.CacheControl = "private, no-store";
        c.Response.Headers.XContentTypeOptions = "nosniff";
        c.Response.ContentLength = f.SizeBytes;
        return new FileStreamResult(stream, f.Mime) { FileDownloadName = f.SafeName, EnableRangeProcessing = false };
    }
}

/// <summary>M23 · portal administrativo: notificações, processamentos e arquivos.</summary>
[ApiController]
[Route("api/v1/admin")]
public sealed class AdminNotificacoesController(NotificationService notifications, JobService jobs, FileService files)
    : ControllerBase
{
    /// <summary>EP-23-01 · notificacoes.read.</summary>
    [HttpGet("notificacoes")]
    [Capability("notificacoes.read")]
    [AllowedQuery("unread", "category")]
    public Task<Page<NotificationView>> List([FromQuery] PageQuery q, [FromQuery] bool? unread, [FromQuery] string? category,
        CancellationToken ct) => notifications.ListAsync(q, unread, category, ct);

    /// <summary>EP-23-02 · notificacoes.mark.</summary>
    [HttpPost("notificacoes/ler")]
    [Capability("notificacoes.mark")]
    public async Task<IActionResult> Mark([FromBody] MarkReadRequest req, CancellationToken ct)
    {
        await notifications.MarkReadAsync(req, ct);
        return NoContent();
    }

    /// <summary>EP-23-03 · notificacoes.preferences.</summary>
    [HttpGet("notificacoes/preferencias")]
    [Capability("notificacoes.preferences")]
    public Task<PreferencesView> Preferences(CancellationToken ct) => notifications.GetPreferencesAsync(Response, ct);

    /// <summary>EP-23-16 · notificacoes.preferences.</summary>
    [HttpPut("notificacoes/preferencias")]
    [Capability("notificacoes.preferences")]
    public Task<PreferencesView> PutPreferences([FromBody] PreferencesRequest req, CancellationToken ct) =>
        notifications.PutPreferencesAsync(req, Request, Response, ct);

    /// <summary>EP-23-07 · notificacoes.read-jobs.</summary>
    [HttpGet("processamentos")]
    [Capability("notificacoes.read-jobs")]
    [AllowedQuery("kind", "status")]
    public Task<Page<JobView>> Jobs([FromQuery] PageQuery q, [FromQuery] string? kind, [FromQuery] string? status,
        CancellationToken ct) => jobs.ListAsync(q, kind, status, ct);

    /// <summary>EP-23-08 · notificacoes.read-jobs.</summary>
    [HttpGet("processamentos/{id:guid}")]
    [Capability("notificacoes.read-jobs")]
    [AllowedQuery]
    public async Task<JobDetail> Job(Guid id, [FromQuery] PageQuery q, CancellationToken ct)
    {
        var (j, items) = await jobs.DetailAsync(id, q, ct);
        ETags.Set(Response, j.Version);
        return new JobDetail(j.Id, j.Version, j.CreatedAt, j.UpdatedAt, j.Kind, j.Status, j.Progress, j.Total, j.ExpiresAt, j.SourceId,
            JobService.ResultAvailable(j), items, j.ResultResourceId);
    }

    /// <summary>EP-23-09 · notificacoes.download-jobs.</summary>
    [HttpGet("processamentos/{id:guid}/resultado")]
    [Capability("notificacoes.download-jobs")]
    public async Task<IActionResult> JobResult(Guid id, CancellationToken ct) =>
        await Downloads.StreamAsync(this, files, await jobs.ResultFileAsync(id, ct), ct);

    /// <summary>EP-23-13 · notificacoes.upload. multipart: file, purpose, branchId?, clientId?, ownerType?, ownerId?.</summary>
    [HttpPost("arquivos")]
    [Capability("notificacoes.upload")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(16 * 1024 * 1024)]
    [ProducesResponseType<FileView>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Upload(CancellationToken ct)
    {
        var up = await files.UploadAsync(Request, ct);
        ETags.Set(Response, up.View.Version);
        return Accepted($"/api/v1/admin/arquivos/{up.View.Id}", up.View);
    }

    /// <summary>EP-23-14 · notificacoes.read-file.</summary>
    [HttpGet("arquivos/{id:guid}")]
    [Capability("notificacoes.read-file")]
    public async Task<FileView> FileMeta(Guid id, CancellationToken ct)
    {
        var f = await files.GetAsync(id, ct);
        ETags.Set(Response, f.Version);
        return FileService.View(f);
    }

    /// <summary>EP-23-15 · notificacoes.read-file.</summary>
    [HttpGet("arquivos/{id:guid}/conteudo")]
    [Capability("notificacoes.read-file")]
    public async Task<IActionResult> FileContent(Guid id, CancellationToken ct) =>
        await Downloads.StreamAsync(this, files, await files.AuthorizeDownloadAsync(id, ct), ct);
}

/// <summary>M23 · portal do cliente: notificações e processamentos do próprio contexto.</summary>
[ApiController]
[Route("api/v1/cliente")]
public sealed class ClienteNotificacoesController(NotificationService notifications, JobService jobs, FileService files)
    : ControllerBase
{
    /// <summary>EP-23-04 · notificacoes.read-client.</summary>
    [HttpGet("notificacoes")]
    [Capability("notificacoes.read-client")]
    [AllowedQuery("unread", "category")]
    public Task<Page<NotificationView>> List([FromQuery] PageQuery q, [FromQuery] bool? unread, [FromQuery] string? category,
        CancellationToken ct) => notifications.ListAsync(q, unread, category, ct);

    /// <summary>EP-23-05 · notificacoes.mark-client.</summary>
    [HttpPost("notificacoes/ler")]
    [Capability("notificacoes.mark-client")]
    public async Task<IActionResult> Mark([FromBody] MarkReadRequest req, CancellationToken ct)
    {
        await notifications.MarkReadAsync(req, ct);
        return NoContent();
    }

    /// <summary>EP-23-06 · notificacoes.preferences-client.</summary>
    [HttpGet("notificacoes/preferencias")]
    [Capability("notificacoes.preferences-client")]
    public Task<PreferencesView> Preferences(CancellationToken ct) => notifications.GetPreferencesAsync(Response, ct);

    /// <summary>EP-23-17 · notificacoes.preferences-client.</summary>
    [HttpPut("notificacoes/preferencias")]
    [Capability("notificacoes.preferences-client")]
    public Task<PreferencesView> PutPreferences([FromBody] PreferencesRequest req, CancellationToken ct) =>
        notifications.PutPreferencesAsync(req, Request, Response, ct);

    /// <summary>EP-23-10 · notificacoes.read-client-jobs.</summary>
    [HttpGet("processamentos")]
    [Capability("notificacoes.read-client-jobs")]
    [AllowedQuery("kind", "status")]
    public Task<Page<ClientJobView>> Jobs([FromQuery] PageQuery q, [FromQuery] string? kind, [FromQuery] string? status,
        CancellationToken ct) => jobs.ListClientAsync(q, kind, status, ct);

    /// <summary>EP-23-11 · notificacoes.read-client-jobs.</summary>
    [HttpGet("processamentos/{id:guid}")]
    [Capability("notificacoes.read-client-jobs")]
    [AllowedQuery]
    public async Task<ClientJobDetail> Job(Guid id, [FromQuery] PageQuery q, CancellationToken ct)
    {
        var (j, items) = await jobs.DetailAsync(id, q, ct);
        ETags.Set(Response, j.Version);
        return new ClientJobDetail(j.Id, j.Version, j.CreatedAt, j.UpdatedAt, j.Kind, j.Status, j.Progress, j.Total, j.ExpiresAt,
            JobService.ResultAvailable(j), items);
    }

    /// <summary>EP-23-12 · notificacoes.download-client-jobs.</summary>
    [HttpGet("processamentos/{id:guid}/resultado")]
    [Capability("notificacoes.download-client-jobs")]
    public async Task<IActionResult> JobResult(Guid id, CancellationToken ct) =>
        await Downloads.StreamAsync(this, files, await jobs.ResultFileAsync(id, ct), ct);
}
