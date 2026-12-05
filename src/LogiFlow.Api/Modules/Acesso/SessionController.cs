using LogiFlow.Api.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc;

namespace LogiFlow.Api.Modules.Acesso;

/// <summary>Conta e sessão — EP-02-01 a EP-02-07.</summary>
[ApiController]
[Route("api/v1/auth")]
[Produces("application/json")]
public sealed class SessionController(SessionService sessions) : ControllerBase
{
    /// <summary>EP-02-01 · acesso.login · PU. Exige par CSRF de intenção (cookie lf_csrf + X-CSRF-Token) e Origin.</summary>
    [HttpPost("login")]
    [PublicEndpoint]
    public Task<AuthResult> Login([FromBody] LoginRequest req, CancellationToken ct) =>
        sessions.LoginAsync(HttpContext, req, ct);

    /// <summary>EP-02-02 · acesso.contexts · SE.</summary>
    [HttpGet("contextos")]
    [SessionStages("context-required")]
    public Task<IReadOnlyList<ContextView>> Contexts(CancellationToken ct) => sessions.ContextsAsync(ct);

    /// <summary>EP-02-03 · acesso.select · SE. Emite novo par e invalida o contexto anterior.</summary>
    [HttpPost("contexto")]
    [SessionStages("context-required")]
    public Task<AuthResult> Select([FromBody] SelectContextRequest req, CancellationToken ct) =>
        sessions.SelectAsync(HttpContext, req, ct);

    /// <summary>EP-02-04 · acesso.session · SE.</summary>
    [HttpGet("sessao")]
    [SessionStages("context-required", "mfa-enroll")]
    public Task<SessionView> Session(CancellationToken ct) => sessions.SessionAsync(ct);

    /// <summary>EP-02-05 · acesso.refresh · PU. Cookie de refresh + CSRF vinculado à família.</summary>
    [HttpPost("refresh")]
    [PublicEndpoint]
    public Task<AuthResult> Refresh(CancellationToken ct) => sessions.RefreshAsync(HttpContext, ct);

    /// <summary>EP-02-06 · acesso.logout · SE. Revoga a família e limpa cookies.</summary>
    [HttpPost("logout")]
    [SessionStages("context-required", "mfa-enroll")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        await sessions.LogoutAsync(HttpContext, ct);
        return NoContent();
    }

    /// <summary>EP-02-07 · acesso.revoke-session · SE.</summary>
    [HttpPost("sessoes/{id:guid}/revogar")]
    [SessionStages("context-required", "mfa-enroll")]
    public async Task<IActionResult> Revoke(Guid id, [FromBody] ReasonRequest req, CancellationToken ct)
    {
        await sessions.RevokeSessionAsync(id, req.Reason, ct);
        return NoContent();
    }
}
