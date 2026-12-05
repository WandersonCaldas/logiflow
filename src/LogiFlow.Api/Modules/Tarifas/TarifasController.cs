using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Cadastros;
using Microsoft.AspNetCore.Mvc;

namespace LogiFlow.Api.Modules.Tarifas;

/// <summary>M07 · tabelas de preço, simulação e ajustes (EP-07-01 a EP-07-06).</summary>
[ApiController]
[Route("api/v1/admin")]
[Produces("application/json")]
public sealed class TarifasController(TarifasService tarifas, PricingService pricing) : ControllerBase
{
    /// <summary>EP-07-01.</summary>
    [HttpGet("tarifas")]
    [Capability("tarifas.read")]
    [AllowedQuery("serviceId", "clientId", "branchId", "status")]
    public Task<Page<TariffView>> List([FromQuery] PageQuery page, [FromQuery] Guid? serviceId, [FromQuery] Guid? clientId,
        [FromQuery] Guid? branchId, [FromQuery] string? status, CancellationToken ct) =>
        tarifas.ListAsync(page, serviceId, clientId, branchId, status, ct);

    /// <summary>EP-07-02.</summary>
    [HttpGet("tarifas/{id:guid}")]
    [Capability("tarifas.read")]
    public async Task<TariffView> Get(Guid id, CancellationToken ct)
    {
        var v = await tarifas.GetAsync(id, ct);
        ETags.Set(Response, v.Version);
        return v;
    }

    /// <summary>EP-07-03 · cria rascunho (If-None-Match: *) ou altera rascunho (If-Match).</summary>
    [HttpPut("tarifas/{id:guid}")]
    [Capability("tarifas.edit")]
    public async Task<IActionResult> Put(Guid id, [FromBody] TariffInput input, CancellationToken ct)
    {
        var r = await tarifas.PutAsync(id, input, ct);
        ETags.Set(Response, r.View.Version);
        return r.Created ? Created($"/api/v1/admin/tarifas/{id}", r.View) : Ok(r.View);
    }

    /// <summary>EP-07-04 · publica (aprova) o rascunho. If-Match e Idempotency-Key.</summary>
    [HttpPost("tarifas/{id:guid}/publicar")]
    [Capability("tarifas.publish")]
    public async Task<TariffView> Publish(Guid id, [FromBody] PublishInput input, CancellationToken ct)
    {
        var v = await tarifas.PublishAsync(id, input, ct);
        ETags.Set(Response, v.Version);
        return v;
    }

    /// <summary>EP-07-05 · simulação com registro da cotação (válida por 15 min). Idempotency-Key.</summary>
    [HttpPost("cotacoes")]
    [Capability("tarifas.quote")]
    public async Task<IActionResult> Quote([FromBody] QuoteInput input, CancellationToken ct)
    {
        var v = await pricing.QuoteAsync(input, ct);
        return StatusCode(StatusCodes.Status201Created, v);
    }

    /// <summary>EP-07-06 · ajuste justificado do preço capturado. If-Match da encomenda e Idempotency-Key.</summary>
    [HttpPost("encomendas/{id:guid}/ajustes-de-preco")]
    [Capability("tarifas.adjust")]
    public async Task<IActionResult> Adjust(Guid id, [FromBody] AdjustmentInput input, CancellationToken ct)
    {
        var (view, _) = await pricing.AdjustAsync(id, input, ct);
        return StatusCode(StatusCodes.Status201Created, view);
    }

    /// <summary>Leitura de apoio do TL-07-02 (aditiva): preço capturado, ajustes e total corrente da encomenda; ETag da encomenda.</summary>
    [HttpGet("encomendas/{id:guid}/preco")]
    [Capability("tarifas.adjust")]
    public async Task<ShipmentPriceView> ShipmentPrice(Guid id, CancellationToken ct)
    {
        var v = await pricing.GetShipmentPriceAsync(id, ct);
        ETags.Set(Response, v.ShipmentVersion);
        return v;
    }
}
