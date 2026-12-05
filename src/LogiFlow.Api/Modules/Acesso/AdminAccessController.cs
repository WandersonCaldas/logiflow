using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc;

namespace LogiFlow.Api.Modules.Acesso;

/// <summary>Acessos no portal administrativo — EP-02-08..14, 26, 28, 30, 33..35.</summary>
[ApiController]
[Route("api/v1/admin")]
[Produces("application/json")]
public sealed class AdminAccessController(MembersService members, RolesService roles, InvitationService invitations,
    CredentialService credentials) : ControllerBase
{
    /// <summary>EP-02-08 · acesso.read · TA, AU.</summary>
    [HttpGet("usuarios")]
    [Capability("acesso.read")]
    [AllowedQuery("status", "roleId", "branchId")]
    public Task<Page<MembershipView>> ListMembers([FromQuery] PageQuery q, [FromQuery] string? status, [FromQuery] Guid? roleId,
        [FromQuery] Guid? branchId, CancellationToken ct) =>
        members.ListInternalAsync(q, status, roleId, branchId, ct);

    /// <summary>EP-02-09 · acesso.read · TA, AU.</summary>
    [HttpGet("usuarios/{id:guid}")]
    [Capability("acesso.read")]
    public async Task<MembershipView> GetMember(Guid id, CancellationToken ct)
    {
        var view = await members.GetInternalAsync(id, ct);
        ETags.Set(Response, view.Version);
        return view;
    }

    /// <summary>EP-02-11 · acesso.manage · TA. If-Match obrigatório.</summary>
    [HttpPatch("usuarios/{id:guid}")]
    [Capability("acesso.manage")]
    public async Task<MembershipView> PatchMember(Guid id, [FromBody] MembershipPatch body, CancellationToken ct)
    {
        var view = await members.PatchInternalAsync(id, body, Request, ct);
        ETags.Set(Response, view.Version);
        return view;
    }

    /// <summary>EP-02-26 · acesso.manual-reset · TA. Código exibido uma vez; trilha sem o código.</summary>
    [HttpPost("usuarios/{id:guid}/recuperacao")]
    [Capability("acesso.manual-reset")]
    public Task<ManualResetView> ManualReset(Guid id, [FromBody] ReasonRequest body, CancellationToken ct) =>
        credentials.ManualResetInternalAsync(id, body.Reason, ct);

    /// <summary>EP-02-10 · acesso.invite · TA. Idempotency-Key obrigatório.</summary>
    [HttpPost("convites")]
    [Capability("acesso.invite")]
    public Task<InvitationView> Invite([FromBody] AdminInviteRequest body, CancellationToken ct) =>
        invitations.InviteInternalAsync(body, ct);

    /// <summary>EP-02-30 · acesso.invite · TA.</summary>
    [HttpGet("convites")]
    [Capability("acesso.invite")]
    [AllowedQuery("status")]
    public Task<Page<InvitationView>> ListInvites([FromQuery] PageQuery q, [FromQuery] string? status, CancellationToken ct) =>
        invitations.ListInternalAsync(q, status, ct);

    /// <summary>EP-02-28 · acesso.invite · TA.</summary>
    [HttpPost("convites/{id:guid}/revogar")]
    [Capability("acesso.invite")]
    public async Task<IActionResult> RevokeInvite(Guid id, [FromBody] ReasonRequest body, CancellationToken ct)
    {
        await invitations.RevokeInternalAsync(id, body.Reason, ct);
        return NoContent();
    }

    /// <summary>EP-02-12 · acesso.read-roles · TA, AU.</summary>
    [HttpGet("perfis")]
    [Capability("acesso.read-roles")]
    [AllowedQuery]
    public Task<Page<RoleView>> ListRoles([FromQuery] PageQuery q, CancellationToken ct) => roles.ListAsync(q, ct);

    /// <summary>EP-02-13 · acesso.read-roles · TA, AU.</summary>
    [HttpGet("perfis/{id:guid}")]
    [Capability("acesso.read-roles")]
    public async Task<RoleView> GetRole(Guid id, CancellationToken ct)
    {
        var role = await roles.GetAsync(id, ct);
        ETags.Set(Response, role.Version);
        return RolesService.ToView(role);
    }

    /// <summary>EP-02-14 · acesso.manage-roles · TA. Cria com If-None-Match: * (UUID proposto) ou altera com If-Match.</summary>
    [HttpPut("perfis/{id:guid}")]
    [Capability("acesso.manage-roles")]
    public async Task<IActionResult> PutRole(Guid id, [FromBody] RoleInput body, CancellationToken ct)
    {
        var (view, created) = await roles.PutAsync(id, body, Request, ct);
        ETags.Set(Response, view.Version);
        return created ? Created($"/api/v1/admin/perfis/{view.Id}", view) : Ok(view);
    }

    /// <summary>EP-02-33 · acesso.provision-client · TA.</summary>
    [HttpGet("clientes/{id:guid}/convites-de-acesso")]
    [Capability("acesso.provision-client")]
    [AllowedQuery]
    public Task<Page<InvitationView>> ListClientAccess(Guid id, [FromQuery] PageQuery q, CancellationToken ct) =>
        invitations.ListClientAccessAsync(id, q, ct);

    /// <summary>EP-02-34 · acesso.provision-client · TA. 201 InvitationView.</summary>
    [HttpPost("clientes/{id:guid}/convites-de-acesso")]
    [Capability("acesso.provision-client")]
    public async Task<IActionResult> ProvisionClient(Guid id, [FromBody] ClientAccessInviteRequest body, CancellationToken ct)
    {
        var view = await invitations.ProvisionClientAdminAsync(id, body, ct);
        return StatusCode(StatusCodes.Status201Created, view);
    }

    /// <summary>EP-02-35 · acesso.provision-client · TA.</summary>
    [HttpPost("clientes/{id:guid}/convites-de-acesso/{inviteId:guid}/revogar")]
    [Capability("acesso.provision-client")]
    public async Task<IActionResult> RevokeClientAccess(Guid id, Guid inviteId, [FromBody] ReasonRequest body, CancellationToken ct)
    {
        await invitations.RevokeClientAccessAsync(id, inviteId, body.Reason, ct);
        return NoContent();
    }
}

/// <summary>Equipe do cliente — EP-02-15..18, 27, 29, 31, 32.</summary>
[ApiController]
[Route("api/v1/cliente/equipe")]
[Produces("application/json")]
public sealed class ClientTeamController(MembersService members, RolesService roles, InvitationService invitations,
    CredentialService credentials) : ControllerBase
{
    /// <summary>EP-02-15 · acesso.read-team · CA.</summary>
    [HttpGet("")]
    [Capability("acesso.read-team")]
    [AllowedQuery("status")]
    public Task<Page<MembershipView>> List([FromQuery] PageQuery q, [FromQuery] string? status, CancellationToken ct) =>
        members.ListTeamAsync(q, status, ct);

    /// <summary>EP-02-16 · acesso.read-team · CA.</summary>
    [HttpGet("{id:guid}")]
    [Capability("acesso.read-team")]
    public async Task<MembershipView> Get(Guid id, CancellationToken ct)
    {
        var view = await members.GetTeamAsync(id, ct);
        ETags.Set(Response, view.Version);
        return view;
    }

    /// <summary>EP-02-18 · acesso.manage-team · CA. If-Match obrigatório.</summary>
    [HttpPatch("{id:guid}")]
    [Capability("acesso.manage-team")]
    public async Task<MembershipView> Patch(Guid id, [FromBody] TeamMembershipPatch body, CancellationToken ct)
    {
        var view = await members.PatchTeamAsync(id, body, Request, ct);
        ETags.Set(Response, view.Version);
        return view;
    }

    /// <summary>EP-02-27 · acesso.manual-reset-team · CA.</summary>
    [HttpPost("{id:guid}/recuperacao")]
    [Capability("acesso.manual-reset-team")]
    public Task<ManualResetView> ManualReset(Guid id, [FromBody] ReasonRequest body, CancellationToken ct) =>
        credentials.ManualResetTeamAsync(id, body.Reason, ct);

    /// <summary>EP-02-17 · acesso.invite-team · CA.</summary>
    [HttpPost("convites")]
    [Capability("acesso.invite-team")]
    public Task<InvitationView> Invite([FromBody] TeamInviteRequest body, CancellationToken ct) =>
        invitations.InviteTeamAsync(body, ct);

    /// <summary>EP-02-31 · acesso.invite-team · CA.</summary>
    [HttpGet("convites")]
    [Capability("acesso.invite-team")]
    [AllowedQuery("status")]
    public Task<Page<InvitationView>> ListInvites([FromQuery] PageQuery q, [FromQuery] string? status, CancellationToken ct) =>
        invitations.ListTeamAsync(q, status, ct);

    /// <summary>EP-02-29 · acesso.invite-team · CA.</summary>
    [HttpPost("convites/{id:guid}/revogar")]
    [Capability("acesso.invite-team")]
    public async Task<IActionResult> RevokeInvite(Guid id, [FromBody] ReasonRequest body, CancellationToken ct)
    {
        await invitations.RevokeTeamAsync(id, body.Reason, ct);
        return NoContent();
    }

    /// <summary>EP-02-32 · acesso.read-team · CA.</summary>
    [HttpGet("perfis")]
    [Capability("acesso.read-team")]
    public Task<IReadOnlyList<RoleView>> Roles(CancellationToken ct) => roles.ClientTemplatesAsync(ct);
}

/// <summary>Conta: convite, senha e MFA — EP-02-19..25.</summary>
[ApiController]
[Route("api/v1/auth")]
[Produces("application/json")]
public sealed class AccountController(InvitationService invitations, CredentialService credentials) : ControllerBase
{
    /// <summary>EP-02-19 · acesso.accept · PU. Código no corpo; bearer quando a conta já existe.</summary>
    [HttpPost("convites/aceitar")]
    [PublicEndpoint]
    public async Task<IActionResult> Accept([FromBody] AcceptInviteRequest body, CancellationToken ct)
    {
        await invitations.AcceptAsync(HttpContext, body, ct);
        return NoContent();
    }

    /// <summary>EP-02-20 · acesso.request-reset · PU. Sempre 202 sem corpo.</summary>
    [HttpPost("senhas/solicitar")]
    [PublicEndpoint]
    public async Task<IActionResult> RequestReset([FromBody] ResetRequest body, CancellationToken ct)
    {
        await credentials.RequestResetAsync(HttpContext, body, ct);
        return Accepted();
    }

    /// <summary>EP-02-21 · acesso.reset · PU.</summary>
    [HttpPost("senhas/redefinir")]
    [PublicEndpoint]
    public async Task<IActionResult> Reset([FromBody] ResetApply body, CancellationToken ct)
    {
        await credentials.ResetAsync(HttpContext, body, ct);
        return NoContent();
    }

    /// <summary>EP-02-22 · acesso.change-password · SE.</summary>
    [HttpPost("senhas/alterar")]
    [SessionStages("context-required")]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest body, CancellationToken ct)
    {
        await credentials.ChangePasswordAsync(HttpContext, body, ct);
        return NoContent();
    }

    /// <summary>EP-02-23 · acesso.mfa-setup · SE (inclui etapa mfa-enroll).</summary>
    [HttpPost("mfa/preparar")]
    [SessionStages("mfa-enroll", "context-required")]
    public Task<MfaSetupView> MfaSetup([FromBody] MfaSetupRequest body, CancellationToken ct) =>
        credentials.MfaSetupAsync(HttpContext, body, ct);

    /// <summary>EP-02-24 · acesso.mfa-enable · SE (inclui etapa mfa-enroll).</summary>
    [HttpPost("mfa/ativar")]
    [SessionStages("mfa-enroll", "context-required")]
    public Task<MfaEnableView> MfaEnable([FromBody] MfaEnableRequest body, CancellationToken ct) =>
        credentials.MfaEnableAsync(HttpContext, body, ct);

    /// <summary>EP-02-25 · acesso.mfa-disable · SE.</summary>
    [HttpPost("mfa/desativar")]
    [SessionStages("context-required")]
    public async Task<IActionResult> MfaDisable([FromBody] MfaDisableRequest body, CancellationToken ct)
    {
        await credentials.MfaDisableAsync(HttpContext, body, ct);
        return NoContent();
    }
}
