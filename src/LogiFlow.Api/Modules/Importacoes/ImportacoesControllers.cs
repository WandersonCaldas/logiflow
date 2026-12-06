using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Operacao;
using Microsoft.AspNetCore.Mvc;

namespace LogiFlow.Api.Modules.Importacoes;

internal static class ImportHttp
{
    public static IActionResult File(ControllerBase c, byte[] content, string mime, string name)
    {
        c.Response.Headers.CacheControl = "private, no-store";
        c.Response.Headers.XContentTypeOptions = "nosniff";
        return new FileContentResult(content, mime) { FileDownloadName = name };
    }
}

/// <summary>M08 · portal administrativo (EP-08-01 a EP-08-07).</summary>
[ApiController]
[Route("api/v1/admin/importacoes")]
[Produces("application/json")]
public sealed class ImportacoesAdminController(ImportService imports) : ControllerBase
{
    /// <summary>EP-08-01.</summary>
    [HttpGet]
    [Capability("importacoes.read")]
    [AllowedQuery("branchId", "clientId", "kind", "status", "from", "to")]
    public Task<Page<ImportView>> List([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] Guid? clientId, [FromQuery] string? kind,
        [FromQuery] string? status, [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, CancellationToken ct) =>
        imports.ListAsync(page, branchId, clientId, kind, status, from, to, ct);

    /// <summary>EP-08-03 · kind shipments/pickups, format csv/xlsx.</summary>
    [HttpGet("modelo")]
    [Capability("importacoes.download-model")]
    [AllowedQuery("kind", "format")]
    public IActionResult Model([FromQuery] string? kind, [FromQuery] string? format)
    {
        var (content, mime, name) = ImportService.Template(kind, format);
        return ImportHttp.File(this, content, mime, name);
    }

    /// <summary>EP-08-02 · Q aplicado às linhas; result.</summary>
    [HttpGet("{id:guid}")]
    [Capability("importacoes.read")]
    [AllowedQuery("result")]
    public async Task<ImportDetail> Get(Guid id, [FromQuery] PageQuery page, [FromQuery] string? result, CancellationToken ct)
    {
        var d = await imports.DetailAsync(id, page, result, ct);
        ETags.Set(Response, d.Version);
        return d;
    }

    /// <summary>EP-08-04 · multipart file, kind, clientId, branchId · Idempotency-Key → 202 JobRef.</summary>
    [HttpPost]
    [Capability("importacoes.start")]
    [Consumes("multipart/form-data")]
    [ProducesResponseType<ImportJobRef>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Start(CancellationToken ct)
    {
        var r = await imports.StartAsync(Request, ct);
        return Accepted($"/api/v1/admin/importacoes/{r.ImportId}", r);
    }

    /// <summary>EP-08-05 · CSV de erros.</summary>
    [HttpGet("{id:guid}/erros")]
    [Capability("importacoes.read")]
    public async Task<IActionResult> ErrorsCsv(Guid id, CancellationToken ct)
    {
        var (content, name) = await imports.ErrorsCsvAsync(id, ct);
        return ImportHttp.File(this, content, "text/csv; charset=utf-8", name);
    }

    /// <summary>EP-08-06 · If-Match e Idempotency-Key → 202 JobRef.</summary>
    [HttpPost("{id:guid}/confirmar")]
    [Capability("importacoes.apply")]
    [ProducesResponseType<ImportJobRef>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Confirm(Guid id, [FromBody] ImportConfirmInput input, CancellationToken ct)
    {
        var r = await imports.ConfirmAsync(id, IfMatch.Read(Request), input, ct);
        return Accepted($"/api/v1/admin/importacoes/{id}", r);
    }

    /// <summary>EP-08-07 · If-Match e Idempotency-Key → 202 JobRef.</summary>
    [HttpPost("{id:guid}/retentar")]
    [Capability("importacoes.apply")]
    [ProducesResponseType<ImportJobRef>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Retry(Guid id, CancellationToken ct)
    {
        var r = await imports.RetryAsync(id, IfMatch.Read(Request), ct);
        return Accepted($"/api/v1/admin/importacoes/{id}", r);
    }
}

/// <summary>M08 · portal do cliente (EP-08-08 a EP-08-14): somente lotes enviados pelo próprio cliente.</summary>
[ApiController]
[Route("api/v1/cliente/importacoes")]
[Produces("application/json")]
public sealed class ImportacoesClientController(ImportService imports) : ControllerBase
{
    /// <summary>EP-08-08.</summary>
    [HttpGet]
    [Capability("importacoes.read-client")]
    [AllowedQuery("kind", "status", "from", "to")]
    public Task<Page<ClientImportView>> List([FromQuery] PageQuery page, [FromQuery] string? kind, [FromQuery] string? status,
        [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, CancellationToken ct) =>
        imports.ListClientAsync(page, kind, status, from, to, ct);

    /// <summary>EP-08-10.</summary>
    [HttpGet("modelo")]
    [Capability("importacoes.download-client-model")]
    [AllowedQuery("kind", "format")]
    public IActionResult Model([FromQuery] string? kind, [FromQuery] string? format)
    {
        var (content, mime, name) = ImportService.Template(kind, format);
        return ImportHttp.File(this, content, mime, name);
    }

    /// <summary>EP-08-09.</summary>
    [HttpGet("{id:guid}")]
    [Capability("importacoes.read-client")]
    [AllowedQuery("result")]
    public async Task<ClientImportDetail> Get(Guid id, [FromQuery] PageQuery page, [FromQuery] string? result, CancellationToken ct)
    {
        var d = await imports.ClientDetailAsync(id, page, result, ct);
        ETags.Set(Response, d.Version);
        return d;
    }

    /// <summary>EP-08-11 · multipart file, kind → 202 JobRef (filial padrão inferida).</summary>
    [HttpPost]
    [Capability("importacoes.start-client")]
    [Consumes("multipart/form-data")]
    [ProducesResponseType<ImportJobRef>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Start(CancellationToken ct)
    {
        var r = await imports.StartAsync(Request, ct);
        return Accepted($"/api/v1/cliente/importacoes/{r.ImportId}", r);
    }

    /// <summary>EP-08-12.</summary>
    [HttpGet("{id:guid}/erros")]
    [Capability("importacoes.read-client")]
    public async Task<IActionResult> ErrorsCsv(Guid id, CancellationToken ct)
    {
        var (content, name) = await imports.ErrorsCsvAsync(id, ct);
        return ImportHttp.File(this, content, "text/csv; charset=utf-8", name);
    }

    /// <summary>EP-08-13.</summary>
    [HttpPost("{id:guid}/confirmar")]
    [Capability("importacoes.apply-client")]
    [ProducesResponseType<ImportJobRef>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Confirm(Guid id, [FromBody] ImportConfirmInput input, CancellationToken ct)
    {
        var r = await imports.ConfirmAsync(id, IfMatch.Read(Request), input, ct);
        return Accepted($"/api/v1/cliente/importacoes/{id}", r);
    }

    /// <summary>EP-08-14.</summary>
    [HttpPost("{id:guid}/retentar")]
    [Capability("importacoes.apply-client")]
    [ProducesResponseType<ImportJobRef>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Retry(Guid id, CancellationToken ct)
    {
        var r = await imports.RetryAsync(id, IfMatch.Read(Request), ct);
        return Accepted($"/api/v1/cliente/importacoes/{id}", r);
    }
}
