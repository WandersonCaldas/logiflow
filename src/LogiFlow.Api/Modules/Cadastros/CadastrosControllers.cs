using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc;

namespace LogiFlow.Api.Modules.Cadastros;

/// <summary>Resposta de PUT: 201 + Location na criação, 200 na alteração; ETag da versão em ambos.</summary>
internal static class PutResult
{
    public static IActionResult Of<T>(ControllerBase c, Saved<T> r, long version, string location)
    {
        ETags.Set(c.Response, version);
        return r.Created ? c.Created(location, r.View) : c.Ok(r.View);
    }

    public static T Tagged<T>(ControllerBase c, T view, long version)
    {
        ETags.Set(c.Response, version);
        return view;
    }
}

/// <summary>M04 · clientes e destinatários no portal administrativo (EP-04-01 a EP-04-06).</summary>
[ApiController]
[Route("api/v1/admin")]
[Produces("application/json")]
public sealed class ClientesAdminController(ClientesService svc) : ControllerBase
{
    [HttpGet("clientes")]
    [Capability("clientes.read")]
    [AllowedQuery("branchId", "active")]
    public Task<Page<ClientView>> Clients([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] bool? active,
        CancellationToken ct) => svc.ListClientsAsync(page, branchId, active, ct);

    [HttpGet("clientes/{id:guid}")]
    [Capability("clientes.read")]
    public async Task<ClientView> Client(Guid id, CancellationToken ct)
    {
        var v = await svc.GetClientAsync(id, ct);
        return PutResult.Tagged(this, v, v.Version);
    }

    /// <summary>EP-04-03 · cria (If-None-Match: *) ou altera (If-Match), inclusive portal e ativação.</summary>
    [HttpPut("clientes/{id:guid}")]
    [Capability("clientes.manage")]
    public async Task<IActionResult> PutClient(Guid id, [FromBody] ClientInput input, CancellationToken ct)
    {
        var r = await svc.PutClientAsync(id, input, ct);
        return PutResult.Of(this, r, r.View.Version, $"/api/v1/admin/clientes/{id}");
    }

    [HttpGet("destinatarios")]
    [Capability("clientes.read-recipients")]
    [AllowedQuery("clientId", "active")]
    public Task<Page<RecipientView>> Recipients([FromQuery] PageQuery page, [FromQuery] Guid? clientId, [FromQuery] bool? active,
        CancellationToken ct) => svc.ListRecipientsAsync(page, clientId, active, clientPortal: false, ct);

    [HttpGet("destinatarios/{id:guid}")]
    [Capability("clientes.read-recipients")]
    public async Task<RecipientView> Recipient(Guid id, CancellationToken ct)
    {
        var v = await svc.GetRecipientAsync(id, clientPortal: false, ct);
        return PutResult.Tagged(this, v, v.Version);
    }

    [HttpPut("destinatarios/{id:guid}")]
    [Capability("clientes.manage-recipients")]
    public async Task<IActionResult> PutRecipient(Guid id, [FromBody] RecipientInput input, CancellationToken ct)
    {
        var r = await svc.PutRecipientAsync(id, input, ct);
        return PutResult.Of(this, r, r.View.Version, $"/api/v1/admin/destinatarios/{id}");
    }
}

/// <summary>M04 · catálogo de destinatários no portal do cliente (EP-04-07 a EP-04-09).</summary>
[ApiController]
[Route("api/v1/cliente")]
[Produces("application/json")]
public sealed class ClientesPortalController(ClientesService svc, ServicosService servicos) : ControllerBase
{
    [HttpGet("destinatarios")]
    [Capability("clientes.read-book")]
    [AllowedQuery("active")]
    public Task<Page<RecipientView>> Recipients([FromQuery] PageQuery page, [FromQuery] bool? active, CancellationToken ct) =>
        svc.ListRecipientsAsync(page, null, active, clientPortal: true, ct);

    [HttpGet("destinatarios/{id:guid}")]
    [Capability("clientes.read-book")]
    public async Task<RecipientView> Recipient(Guid id, CancellationToken ct)
    {
        var v = await svc.GetRecipientAsync(id, clientPortal: true, ct);
        return PutResult.Tagged(this, v, v.Version);
    }

    [HttpPut("destinatarios/{id:guid}")]
    [Capability("clientes.manage-book")]
    public async Task<IActionResult> PutRecipient(Guid id, [FromBody] BookRecipientInput input, CancellationToken ct)
    {
        var r = await svc.PutBookRecipientAsync(id, input, ct);
        return PutResult.Of(this, r, r.View.Version, $"/api/v1/cliente/destinatarios/{id}");
    }

    /// <summary>EP-06-09 · serviços vigentes disponíveis ao cliente.</summary>
    [HttpGet("servicos")]
    [Capability("servicos.read-client")]
    [AllowedQuery("kind")]
    public Task<Page<ClientServiceView>> Services([FromQuery] PageQuery page, [FromQuery] string? kind, CancellationToken ct) =>
        servicos.ListClientServicesAsync(page, kind, ct);

    /// <summary>EP-06-05 · ensaio de cobertura (sem mutação; não exige Idempotency-Key).</summary>
    [HttpPost("elegibilidade")]
    [Capability("servicos.check-client")]
    public Task<EligibilityView> Eligibility([FromBody] ClientEligibilityInput input, CancellationToken ct) =>
        servicos.CheckClientAsync(input, ct);
}

/// <summary>M05 · entregadores, disponibilidade e veículos (EP-05-01 a EP-05-08).</summary>
[ApiController]
[Route("api/v1/admin")]
[Produces("application/json")]
public sealed class FrotaController(FrotaService svc) : ControllerBase
{
    [HttpGet("entregadores")]
    [Capability("frota.read")]
    [AllowedQuery("branchId", "active")]
    public Task<Page<CourierView>> Couriers([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] bool? active,
        CancellationToken ct) => svc.ListCouriersAsync(page, branchId, active, ct);

    [HttpGet("entregadores/{id:guid}")]
    [Capability("frota.read")]
    public async Task<CourierView> Courier(Guid id, CancellationToken ct)
    {
        var v = await svc.GetCourierAsync(id, ct);
        return PutResult.Tagged(this, v, v.Version);
    }

    [HttpPut("entregadores/{id:guid}")]
    [Capability("frota.manage")]
    public async Task<IActionResult> PutCourier(Guid id, [FromBody] CourierInput input, CancellationToken ct)
    {
        var r = await svc.PutCourierAsync(id, input, ct);
        return PutResult.Of(this, r, r.View.Version, $"/api/v1/admin/entregadores/{id}");
    }

    [HttpGet("disponibilidades")]
    [Capability("frota.read-availability")]
    [AllowedQuery("branchId", "from", "to", "resourceId")]
    public Task<Page<AvailabilityView>> Availability([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to, [FromQuery] Guid? resourceId, CancellationToken ct) =>
        svc.ListAvailabilityAsync(page, branchId, from, to, resourceId, ct);

    /// <summary>Detalhe com ETag (apoio ao EP-05-05; aditivo ao contrato).</summary>
    [HttpGet("disponibilidades/{id:guid}")]
    [Capability("frota.read-availability")]
    public async Task<AvailabilityView> AvailabilityItem(Guid id, CancellationToken ct)
    {
        var v = await svc.GetAvailabilityAsync(id, ct);
        return PutResult.Tagged(this, v, v.Version);
    }

    [HttpPut("disponibilidades/{id:guid}")]
    [Capability("frota.manage-availability")]
    public async Task<IActionResult> PutAvailability(Guid id, [FromBody] AvailabilityInput input, CancellationToken ct)
    {
        var r = await svc.PutAvailabilityAsync(id, input, ct);
        return PutResult.Of(this, r, r.View.Version, $"/api/v1/admin/disponibilidades/{id}");
    }

    [HttpGet("veiculos")]
    [Capability("frota.read-vehicles")]
    [AllowedQuery("branchId", "kind", "active")]
    public Task<Page<VehicleView>> Vehicles([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] string? kind,
        [FromQuery] bool? active, CancellationToken ct) => svc.ListVehiclesAsync(page, branchId, kind, active, ct);

    [HttpGet("veiculos/{id:guid}")]
    [Capability("frota.read-vehicles")]
    public async Task<VehicleView> Vehicle(Guid id, CancellationToken ct)
    {
        var v = await svc.GetVehicleAsync(id, ct);
        return PutResult.Tagged(this, v, v.Version);
    }

    [HttpPut("veiculos/{id:guid}")]
    [Capability("frota.manage-vehicles")]
    public async Task<IActionResult> PutVehicle(Guid id, [FromBody] VehicleInput input, CancellationToken ct)
    {
        var r = await svc.PutVehicleAsync(id, input, ct);
        return PutResult.Of(this, r, r.View.Version, $"/api/v1/admin/veiculos/{id}");
    }
}

/// <summary>M06 · áreas, serviços e elegibilidade (EP-06-01 a EP-06-04, EP-06-06 a EP-06-08).</summary>
[ApiController]
[Route("api/v1/admin")]
[Produces("application/json")]
public sealed class ServicosController(ServicosService svc) : ControllerBase
{
    [HttpGet("areas")]
    [Capability("servicos.read-areas")]
    [AllowedQuery("branchId", "uf", "municipality", "active")]
    public Task<Page<AreaView>> Areas([FromQuery] PageQuery page, [FromQuery] Guid? branchId, [FromQuery] string? uf,
        [FromQuery] string? municipality, [FromQuery] bool? active, CancellationToken ct) =>
        svc.ListAreasAsync(page, branchId, uf, municipality, active, ct);

    [HttpGet("areas/{id:guid}")]
    [Capability("servicos.read-areas")]
    public async Task<AreaView> Area(Guid id, CancellationToken ct)
    {
        var v = await svc.GetAreaAsync(id, ct);
        return PutResult.Tagged(this, v, v.Version);
    }

    [HttpPut("areas/{id:guid}")]
    [Capability("servicos.manage-areas")]
    public async Task<IActionResult> PutArea(Guid id, [FromBody] AreaInput input, CancellationToken ct)
    {
        var r = await svc.PutAreaAsync(id, input, ct);
        return PutResult.Of(this, r, r.View.Version, $"/api/v1/admin/areas/{id}");
    }

    /// <summary>EP-06-04 · ensaio de cobertura (sem mutação; não exige Idempotency-Key).</summary>
    [HttpPost("elegibilidade")]
    [Capability("servicos.check")]
    public Task<EligibilityView> Eligibility([FromBody] AdminEligibilityInput input, CancellationToken ct) =>
        svc.CheckAdminAsync(input, ct);

    [HttpGet("servicos")]
    [Capability("servicos.read")]
    [AllowedQuery("active", "kind")]
    public Task<Page<ServiceView>> Services([FromQuery] PageQuery page, [FromQuery] bool? active, [FromQuery] string? kind,
        CancellationToken ct) => svc.ListServicesAsync(page, active, kind, ct);

    [HttpGet("servicos/{id:guid}")]
    [Capability("servicos.read")]
    public async Task<ServiceView> Service(Guid id, CancellationToken ct)
    {
        var v = await svc.GetServiceAsync(id, ct);
        return PutResult.Tagged(this, v, v.Version);
    }

    /// <summary>EP-06-08 · publica versão (If-None-Match: *) ou ajusta a última versão prevista (If-Match).</summary>
    [HttpPut("servicos/{id:guid}")]
    [Capability("servicos.manage")]
    public async Task<IActionResult> PutService(Guid id, [FromBody] ServiceInput input, CancellationToken ct)
    {
        var r = await svc.PutServiceAsync(id, input, ct);
        return PutResult.Of(this, r, r.View.Version, $"/api/v1/admin/servicos/{id}");
    }
}

/// <summary>M25 · política da empresa, calendários e motivos (EP-25-01 a EP-25-08) e M20 · política de SLA (EP-20-02 a EP-20-04).</summary>
[ApiController]
[Route("api/v1/admin")]
[Produces("application/json")]
public sealed class ConfiguracoesController(ConfiguracoesService svc) : ControllerBase
{
    [HttpGet("configuracoes/operacao")]
    [Capability("configuracoes.read")]
    public async Task<SettingsVersionView> Settings(CancellationToken ct)
    {
        var v = await svc.CurrentSettingsAsync(ct);
        return PutResult.Tagged(this, v, v.Version);
    }

    /// <summary>EP-25-02 · publica nova versão (Idempotency-Key obrigatório).</summary>
    [HttpPost("configuracoes/operacao/versoes")]
    [Capability("configuracoes.manage")]
    public async Task<IActionResult> PublishSettings([FromBody] SettingsVersionInput input, CancellationToken ct)
    {
        var v = await svc.PublishSettingsAsync(input, ct);
        return Created("/api/v1/admin/configuracoes/operacao", v);
    }

    [HttpGet("calendarios")]
    [Capability("configuracoes.read-calendar")]
    [AllowedQuery]
    public Task<Page<CalendarView>> Calendars([FromQuery] PageQuery page, CancellationToken ct) => svc.ListCalendarsAsync(page, ct);

    [HttpGet("calendarios/{id:guid}")]
    [Capability("configuracoes.read-calendar")]
    public async Task<CalendarView> Calendar(Guid id, CancellationToken ct)
    {
        var v = await svc.GetCalendarAsync(id, ct);
        return PutResult.Tagged(this, v, v.Version);
    }

    [HttpPut("calendarios/{id:guid}")]
    [Capability("configuracoes.manage-calendar")]
    public async Task<IActionResult> PutCalendar(Guid id, [FromBody] CalendarInput input, CancellationToken ct)
    {
        var r = await svc.PutCalendarAsync(id, input, ct);
        return PutResult.Of(this, r, r.View.Version, $"/api/v1/admin/calendarios/{id}");
    }

    [HttpGet("motivos")]
    [Capability("configuracoes.read-reasons")]
    [AllowedQuery("category", "active")]
    public Task<Page<ReasonView>> Reasons([FromQuery] PageQuery page, [FromQuery] string? category, [FromQuery] bool? active,
        CancellationToken ct) => svc.ListReasonsAsync(page, category, active, ct);

    [HttpGet("motivos/{id:guid}")]
    [Capability("configuracoes.read-reasons")]
    public async Task<ReasonView> Reason(Guid id, CancellationToken ct)
    {
        var v = await svc.GetReasonAsync(id, ct);
        return PutResult.Tagged(this, v, v.Version);
    }

    [HttpPut("motivos/{id:guid}")]
    [Capability("configuracoes.manage-reasons")]
    public async Task<IActionResult> PutReason(Guid id, [FromBody] ReasonInput input, CancellationToken ct)
    {
        var r = await svc.PutReasonAsync(id, input, ct);
        return PutResult.Of(this, r, r.View.Version, $"/api/v1/admin/motivos/{id}");
    }

    [HttpGet("politicas-sla")]
    [Capability("indicadores.read-policy")]
    [AllowedQuery]
    public Task<Page<SlaPolicyView>> Policies([FromQuery] PageQuery page, CancellationToken ct) => svc.ListPoliciesAsync(page, ct);

    [HttpGet("politicas-sla/{id:guid}")]
    [Capability("indicadores.read-policy")]
    public async Task<SlaPolicyView> Policy(Guid id, CancellationToken ct)
    {
        var v = await svc.GetPolicyAsync(id, ct);
        return PutResult.Tagged(this, v, v.Version);
    }

    [HttpPut("politicas-sla/{id:guid}")]
    [Capability("indicadores.manage-policy")]
    public async Task<IActionResult> PutPolicy(Guid id, [FromBody] SlaPolicyInput input, CancellationToken ct)
    {
        var r = await svc.PutPolicyAsync(id, input, ct);
        return PutResult.Of(this, r, r.View.Version, $"/api/v1/admin/politicas-sla/{id}");
    }
}
