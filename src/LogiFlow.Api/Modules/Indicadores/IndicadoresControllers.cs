using System.Text.Json.Nodes;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Notificacoes;
using LogiFlow.Api.Modules.Operacao;
using Microsoft.AspNetCore.Mvc;

namespace LogiFlow.Api.Modules.Indicadores;

/// <summary>M20 · portal administrativo (EP-20-01, EP-20-05..07, EP-20-09/10). Políticas (EP-20-02..04) no PK-03.</summary>
[ApiController]
[Route("api/v1/admin")]
[Produces("application/json")]
public sealed class IndicadoresAdminController(SlaService sla, DashboardService dashboards, ReportService reports, OpsCommands once) : ControllerBase
{
    /// <summary>EP-20-01 · Page&lt;SlaView&gt;; sem from/to lista todos os relógios do escopo (acompanhamento corrente).</summary>
    [HttpGet("sla")]
    [Capability("indicadores.read-sla")]
    [AllowedQuery("branchId", "serviceId", "status", "from", "to")]
    public Task<Page<SlaView>> List([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] Guid? serviceId, [FromQuery] string? status,
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) => sla.ListAsync(page, branchId, serviceId, status, from, to, ct);

    /// <summary>EP-20-05 · If-Match do relógio e Idempotency-Key.</summary>
    [HttpPost("sla/{id:guid}/pausar")]
    [Capability("indicadores.pause")]
    public async Task<SlaView> Pause(Guid id, [FromBody] SlaPauseInput input, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        await once.OnceAsync("indicadores.pause", new { id, version, input }, () => sla.PauseAsync(id, version, input, ct), ct);
        var v = await sla.GetAsync(id, ct);
        ETags.Set(Response, v.Version);
        return v;
    }

    /// <summary>EP-20-06 · If-Match do relógio e Idempotency-Key.</summary>
    [HttpPost("sla/{id:guid}/retomar")]
    [Capability("indicadores.pause")]
    public async Task<SlaView> Resume(Guid id, [FromBody] SlaResumeInput input, CancellationToken ct)
    {
        var version = IfMatch.Read(Request);
        await once.OnceAsync("indicadores.resume", new { id, version, input }, () => sla.ResumeAsync(id, version, input, ct), ct);
        var v = await sla.GetAsync(id, ct);
        ETags.Set(Response, v.Version);
        return v;
    }

    /// <summary>EP-20-07 · Dashboard.</summary>
    [HttpGet("painel")]
    [Capability("indicadores.read-dashboard")]
    [AllowedQuery("from", "to", "branchId", "serviceId")]
    public Task<Dashboard> Dashboard([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid? branchId, [FromQuery] Guid? serviceId,
        CancellationToken ct) => dashboards.AdminAsync(from, to, branchId, serviceId, ct);

    /// <summary>EP-20-09 · Page&lt;ReportRow&gt; (relatorios.md); filtros fora da família do tipo → 400.</summary>
    [HttpGet("relatorios/{type}")]
    [Capability("indicadores.read-report")]
    [AllowedQuery("from", "to", "branchId", "clientId", "serviceId", "status", "courierId", "dateBasis", "kind")]
    public Task<Page<JsonObject>> Report(string type, [FromQuery] PageQuery page, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to,
        [FromQuery] Guid? branchId, [FromQuery] Guid? clientId, [FromQuery] Guid? serviceId, [FromQuery] string? status, [FromQuery] Guid? courierId,
        [FromQuery] string? dateBasis, [FromQuery] string? kind, CancellationToken ct) =>
        reports.PageAsync(type, page, new ReportFilter(from, to, branchId, clientId, serviceId, status, courierId, dateBasis, kind), ct);

    /// <summary>EP-20-10 · 202 JobRef (Idempotency-Key); download pelo M23 (EP-23-09) com grants relidos.</summary>
    [HttpPost("relatorios/{type}/exportacoes")]
    [Capability("indicadores.export")]
    [ProducesResponseType<JobRef>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Export(string type, [FromBody] ExportInput input, CancellationToken ct)
    {
        var (id, _) = await once.OnceAsync("indicadores.export", new { type, input }, async () => (await reports.EnqueueAsync(type, input, ct)).Id, ct);
        return Accepted($"/api/v1/admin/processamentos/{id}", new JobRef(id, "queued"));
    }
}

/// <summary>M20 · portal do cliente (EP-20-08, EP-20-11/12): somente dados do próprio cliente, sem campos internos.</summary>
[ApiController]
[Route("api/v1/cliente")]
[Produces("application/json")]
public sealed class IndicadoresClienteController(DashboardService dashboards, ReportService reports, OpsCommands once) : ControllerBase
{
    /// <summary>EP-20-08 · ClientDashboard.</summary>
    [HttpGet("painel")]
    [Capability("indicadores.read-client-dashboard")]
    [AllowedQuery("from", "to", "serviceId")]
    public Task<ClientDashboard> Dashboard([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid? serviceId, CancellationToken ct) =>
        dashboards.ClientAsync(from, to, serviceId, ct);

    /// <summary>EP-20-11 · Page&lt;ClientReportRow&gt;.</summary>
    [HttpGet("relatorios/{type}")]
    [Capability("indicadores.read-client-report")]
    [AllowedQuery("from", "to", "serviceId", "status", "dateBasis", "kind")]
    public Task<Page<JsonObject>> Report(string type, [FromQuery] PageQuery page, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to,
        [FromQuery] Guid? serviceId, [FromQuery] string? status, [FromQuery] string? dateBasis, [FromQuery] string? kind, CancellationToken ct) =>
        reports.PageAsync(type, page, new ReportFilter(from, to, ServiceId: serviceId, Status: status, DateBasis: dateBasis, Kind: kind), ct);

    /// <summary>EP-20-12 · 202 JobRef; histórico e download pelo M23 (EP-23-10..12).</summary>
    [HttpPost("relatorios/{type}/exportacoes")]
    [Capability("indicadores.export-client")]
    [ProducesResponseType<JobRef>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Export(string type, [FromBody] ExportInput input, CancellationToken ct)
    {
        var (id, _) = await once.OnceAsync("indicadores.export-client", new { type, input }, async () => (await reports.EnqueueAsync(type, input, ct)).Id, ct);
        return Accepted($"/api/v1/cliente/processamentos/{id}", new JobRef(id, "queued"));
    }
}
