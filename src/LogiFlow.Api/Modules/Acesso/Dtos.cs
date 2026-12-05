using System.ComponentModel.DataAnnotations;

namespace LogiFlow.Api.Modules.Acesso;

public sealed record LoginRequest(
    [Required, MaxLength(254)] string Email,
    [Required, MaxLength(128)] string Password,
    [MaxLength(32)] string? MfaCode);

public sealed record SelectContextRequest([Required] Guid MembershipId, Guid? BranchId);

public sealed record ReasonRequest([Required, MinLength(1), MaxLength(1000)] string Reason);

public sealed record BranchRefView(Guid Id, string Name);

/// <summary>Context (docs/fundacao/projecoes.md).</summary>
public sealed record ContextView(
    Guid MembershipId, Guid TenantId, string TenantName, string Portal, Guid? ClientId, string? ClientName,
    Guid? SelectedBranchId, IReadOnlyList<BranchRefView> Branches, bool AllBranches);

/// <summary>AuthResult: refresh somente em cookie.</summary>
public sealed record AuthResult(string Stage, string? AccessToken = null, string? TokenType = null, int? ExpiresIn = null,
    ContextView? Context = null);

public sealed record SessionUserView(Guid Id, string Name, string Email);

public sealed record SessionItemView(Guid Id, DateTimeOffset LastSeenAt, DateTimeOffset ExpiresAt, bool Current);

/// <summary>SessionView.</summary>
public sealed record SessionView(ContextView? Context, SessionUserView User, string Stage, IReadOnlyList<string> Permissions,
    bool MfaEnabled, IReadOnlyList<SessionItemView> Sessions);
