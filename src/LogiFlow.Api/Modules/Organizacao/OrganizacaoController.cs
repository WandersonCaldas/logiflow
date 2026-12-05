using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc;

namespace LogiFlow.Api.Modules.Organizacao;

/// <summary>M03 · empresa, filiais e depósitos (EP-03-01 a EP-03-07).</summary>
[ApiController]
[Route("api/v1/admin")]
[Produces("application/json")]
public sealed class OrganizacaoController(OrganizacaoService org) : ControllerBase
{
    /// <summary>EP-03-01 · dados da empresa do contexto.</summary>
    [HttpGet("empresa")]
    [Capability("organizacao.read")]
    public Task<TenantView> Tenant(CancellationToken ct) => org.TenantAsync(ct);

    /// <summary>EP-03-02 · filiais no alcance do vínculo.</summary>
    [HttpGet("filiais")]
    [Capability("organizacao.read-branches")]
    [AllowedQuery("uf", "active")]
    public Task<Page<BranchView>> Branches([FromQuery] PageQuery page, [FromQuery] string? uf, [FromQuery] bool? active,
        CancellationToken ct) => org.ListBranchesAsync(page, uf, active, ct);

    /// <summary>EP-03-03 · detalhe da filial (ETag da versão).</summary>
    [HttpGet("filiais/{id:guid}")]
    [Capability("organizacao.read-branches")]
    public async Task<BranchView> Branch(Guid id, CancellationToken ct)
    {
        var view = OrganizacaoService.ToView(await org.FindBranchAsync(id, ct));
        ETags.Set(Response, view.Version);
        return view;
    }

    /// <summary>EP-03-04 · cria (If-None-Match: *) ou altera (If-Match) filial, inclusive ativar/inativar.</summary>
    [HttpPut("filiais/{id:guid}")]
    [Capability("organizacao.manage-branches")]
    public async Task<IActionResult> PutBranch(Guid id, [FromBody] BranchInput input, CancellationToken ct)
    {
        var r = await org.PutBranchAsync(id, input, ct);
        ETags.Set(Response, r.View.Version);
        return r.Created ? Created($"/api/v1/admin/filiais/{id}", r.View) : Ok(r.View);
    }

    /// <summary>EP-03-05 · depósitos no alcance do vínculo.</summary>
    [HttpGet("depositos")]
    [Capability("organizacao.read-depots")]
    [AllowedQuery("branchId", "active")]
    public Task<Page<DepotView>> Depots([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] bool? active,
        CancellationToken ct) => org.ListDepotsAsync(page, branchId, active, ct);

    /// <summary>EP-03-06 · detalhe do depósito (ETag da versão).</summary>
    [HttpGet("depositos/{id:guid}")]
    [Capability("organizacao.read-depots")]
    public async Task<DepotView> Depot(Guid id, CancellationToken ct)
    {
        var view = OrganizacaoService.ToView(await org.FindDepotAsync(id, ct));
        ETags.Set(Response, view.Version);
        return view;
    }

    /// <summary>EP-03-07 · cria (If-None-Match: *) ou altera (If-Match) depósito, inclusive ativar/inativar.</summary>
    [HttpPut("depositos/{id:guid}")]
    [Capability("organizacao.manage-depots")]
    public async Task<IActionResult> PutDepot(Guid id, [FromBody] DepotInput input, CancellationToken ct)
    {
        var r = await org.PutDepotAsync(id, input, ct);
        ETags.Set(Response, r.View.Version);
        return r.Created ? Created($"/api/v1/admin/depositos/{id}", r.View) : Ok(r.View);
    }
}
