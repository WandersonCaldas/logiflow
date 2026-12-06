using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Auditoria.Privacy;
using LogiFlow.Api.Modules.Notificacoes;
using Microsoft.AspNetCore.Mvc;

namespace LogiFlow.Api.Modules.Auditoria;

/// <summary>M24 · trilha de auditoria (EP-24-01..03).</summary>
[ApiController]
[Route("api/v1/admin/auditoria")]
[Produces("application/json")]
public sealed class AuditoriaController(AuditTrailService trail) : ControllerBase
{
    /// <summary>EP-24-01 · trilha no escopo do contexto (padrão: últimos 30 dias; máximo 366).</summary>
    [HttpGet]
    [Capability("auditoria.read")]
    [AllowedQuery("branchId", "actorId", "action", "entity", "from", "to", "correlationId")]
    public Task<Page<AuditView>> List([FromQuery] PageQuery page, [FromQuery] string? branchId, [FromQuery] string? actorId,
        [FromQuery] string? action, [FromQuery] string? entity, [FromQuery] string? from, [FromQuery] string? to,
        [FromQuery] string? correlationId, CancellationToken ct) =>
        trail.ListAsync(page, branchId, actorId, action, entity, from, to, correlationId, ct);

    /// <summary>EP-24-02 · entrada com diff mascarado.</summary>
    [HttpGet("{id:guid}")]
    [Capability("auditoria.read")]
    public Task<AuditView> Get(Guid id, CancellationToken ct) => trail.GetAsync(id, ct);

    /// <summary>EP-24-03 · exportação assíncrona (Idempotency-Key); resultado em /admin/processamentos/{id}/resultado.</summary>
    [HttpPost("exportacoes")]
    [Capability("auditoria.export")]
    [ProducesResponseType<JobRef>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Export([FromBody] AuditExportRequest req, CancellationToken ct)
    {
        var job = await trail.ExportAsync(req, ct);
        return Accepted($"/api/v1/admin/processamentos/{job.Id}", job);
    }
}

/// <summary>M24 · solicitações de titulares e retenção legal (EP-24-04..07) e inventário de tratamento.</summary>
[ApiController]
[Route("api/v1/admin/privacidade")]
[Produces("application/json")]
public sealed class PrivacidadeController(PrivacyService privacy, PrivacyInventory inventory, LegalHoldService holds) : ControllerBase
{
    /// <summary>EP-24-04 · casos do tenant (filtro `legalHold` para impedimento).</summary>
    [HttpGet("solicitacoes")]
    [Capability("auditoria.read-privacy")]
    [AllowedQuery("clientId", "type", "status", "from", "to", "legalHold")]
    public Task<Page<PrivacyView>> List([FromQuery] PageQuery page, [FromQuery] string? clientId, [FromQuery] string? type,
        [FromQuery] string? status, [FromQuery] string? from, [FromQuery] string? to, [FromQuery] bool? legalHold, CancellationToken ct) =>
        privacy.ListAsync(page, clientId, type, status, from, to, legalHold, ct);

    /// <summary>EP-24-05 · tratativa com linha do tempo (leitura registrada na trilha).</summary>
    [HttpGet("solicitacoes/{id:guid}")]
    [Capability("auditoria.read-privacy")]
    public async Task<PrivacyDetail> Get(Guid id, CancellationToken ct)
    {
        var d = await privacy.DetailAsync(id, ct);
        ETags.Set(Response, d.Version);
        return d;
    }

    /// <summary>EP-24-06 · registra caso recebido nos canais do controlador.</summary>
    [HttpPost("solicitacoes")]
    [Capability("auditoria.create-privacy")]
    [ProducesResponseType<PrivacyView>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] PrivacyCreateRequest req, CancellationToken ct)
    {
        var v = await privacy.CreateAsync(req, ct);
        ETags.Set(Response, v.Version);
        return Created($"/api/v1/admin/privacidade/solicitacoes/{v.Id}", v);
    }

    /// <summary>EP-24-07 · verify/hold/release-hold/propose/approve/reject/execute/respond (If-Match + Idempotency-Key).</summary>
    [HttpPost("solicitacoes/{id:guid}/acoes")]
    [Capability("auditoria.act-privacy")]
    public async Task<PrivacyView> Act(Guid id, [FromBody] PrivacyActionRequest req, CancellationToken ct)
    {
        var v = await privacy.ActAsync(id, req, Request, ct);
        ETags.Set(Response, v.Version);
        return v;
    }

    /// <summary>Inventário de tratamento (RNF-16): fontes, políticas de retenção e última execução. Somente leitura.</summary>
    [HttpGet("inventario")]
    [Capability("auditoria.read-privacy")]
    public Task<PrivacyInventoryView> Inventory(CancellationToken ct) => inventory.GetAsync(ct);

    // PK-12 (fechamento) · retenção legal da empresa toda, por cliente e/ou por categoria (acréscimo de contrato).

    /// <summary>Retenções legais do tenant (inclui as originadas em casos, somente leitura aqui).</summary>
    [HttpGet("retencoes-legais")]
    [Capability("auditoria.read-privacy")]
    [AllowedQuery("active", "clientId", "category")]
    public Task<Page<LegalHoldView>> ListHolds([FromQuery] PageQuery page, [FromQuery] bool? active, [FromQuery] string? clientId,
        [FromQuery] string? category, CancellationToken ct) => holds.ListAsync(page, active, clientId, category, ct);

    /// <summary>Aplica retenção legal de empresa ou cliente, para todas as categorias ou uma (Idempotency-Key). Impede descarte.</summary>
    [HttpPost("retencoes-legais")]
    [Capability("auditoria.act-privacy")]
    [ProducesResponseType<LegalHoldView>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateHold([FromBody] LegalHoldCreateRequest req, CancellationToken ct)
    {
        var v = await holds.CreateAsync(req, ct);
        ETags.Set(Response, v.Version);
        return Created($"/api/v1/admin/privacidade/retencoes-legais/{v.Id}", v);
    }

    /// <summary>Libera retenção legal de empresa ou cliente (If-Match + Idempotency-Key); a de caso é liberada na tratativa.</summary>
    [HttpPost("retencoes-legais/{id:guid}/liberar")]
    [Capability("auditoria.act-privacy")]
    public async Task<LegalHoldView> ReleaseHold(Guid id, [FromBody] LegalHoldReleaseRequest req, CancellationToken ct)
    {
        var v = await holds.ReleaseAsync(id, req, Request, ct);
        ETags.Set(Response, v.Version);
        return v;
    }
}
