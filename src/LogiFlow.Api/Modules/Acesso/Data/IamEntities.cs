using LogiFlow.Api.Infrastructure.Data;

namespace LogiFlow.Api.Modules.Acesso.Data;

/// <summary>iam.user_account — identidade global restrita (acesso via contexto da própria conta ou rotinas dedicadas).</summary>
public sealed class UserAccount : Entity
{
    public string EmailNorm { get; set; } = "";
    public string Name { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    /// <summary>Segredo TOTP ativo, cifrado (Data Protection).</summary>
    public string? TotpSecret { get; set; }
    /// <summary>Segredo em preparação (antes da ativação), cifrado.</summary>
    public string? TotpPendingSecret { get; set; }
    public DateTimeOffset? TotpPendingExpiresAt { get; set; }
    /// <summary>Último passo TOTP aceito (anti-replay).</summary>
    public long? TotpLastStep { get; set; }
    public List<string> RecoveryHashes { get; set; } = [];
    public bool Active { get; set; } = true;
    public DateTimeOffset? PasswordChangedAt { get; set; }
}

/// <summary>iam.role — perfis-base (builtIn) e personalizados.</summary>
public sealed class Role : TenantEntity
{
    public Guid? ClientId { get; set; }
    public string Name { get; set; } = "";
    public string NameNorm { get; set; } = "";
    /// <summary>admin ou client.</summary>
    public string Realm { get; set; } = "admin";
    public List<string> Permissions { get; set; } = [];
    public bool Active { get; set; } = true;
    public bool BuiltIn { get; set; }
    /// <summary>Código do perfil-base (TA, OS, …, CA, CO, CF, CL) quando builtIn.</summary>
    public string? BaseCode { get; set; }
    public int TemplateVersion { get; set; }
}

/// <summary>iam.membership — vínculo da conta ao tenant (e cliente no realm client).</summary>
public sealed class Membership : TenantEntity
{
    public Guid AccountId { get; set; }
    public Guid RoleId { get; set; }
    public Guid? ClientId { get; set; }
    /// <summary>Alcance global de filiais, somente por grant explícito.</summary>
    public bool AllBranches { get; set; }
    public bool Active { get; set; } = true;
    /// <summary>Revisão de autorização; incrementa em qualquer redução de alcance (RN-02-02).</summary>
    public long AuthRevision { get; set; } = 1;
}

/// <summary>iam.membership_branch — filiais explícitas do vínculo.</summary>
public sealed class MembershipBranch
{
    public Guid TenantId { get; set; }
    public Guid MembershipId { get; set; }
    public Guid BranchId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>iam.session — sessão com refresh opaco rotativo por família.</summary>
public sealed class Session
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid? MembershipId { get; set; }
    public Guid? TenantId { get; set; }
    public Guid? BranchId { get; set; }
    public Guid FamilyId { get; set; }
    public string RefreshHash { get; set; } = "";
    /// <summary>Etapa: mfa-required, mfa-enroll, context-required, ready.</summary>
    public string Stage { get; set; } = "context-required";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? RotatedAt { get; set; }
    /// <summary>Expiração ociosa do refresh corrente.</summary>
    public DateTimeOffset ExpiresAt { get; set; }
    /// <summary>Expiração absoluta da família.</summary>
    public DateTimeOffset AbsoluteExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string? RevokeReason { get; set; }
    public long AuthRevision { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }
    /// <summary>Hash do refresh anterior (detecção de reuso na família).</summary>
    public string? PreviousRefreshHash { get; set; }
    public string? UserAgentLabel { get; set; }
}

/// <summary>iam.challenge — convite, redefinição e recuperação manual (token opaco com hash).</summary>
public sealed class Challenge
{
    public Guid Id { get; set; }
    /// <summary>invite, reset, mfa.</summary>
    public string Kind { get; set; } = "invite";
    public string TokenHash { get; set; } = "";
    public Guid? AccountId { get; set; }
    public Guid? TenantId { get; set; }
    public Guid? RoleId { get; set; }
    public Guid? ClientId { get; set; }
    public List<Guid> BranchIds { get; set; } = [];
    public bool AllBranches { get; set; }
    public string? EmailNorm { get; set; }
    public string? ProtectedPayload { get; set; }
    /// <summary>manual ou smtp.</summary>
    public string Delivery { get; set; } = "manual";
    public Guid? IssuedByMembershipId { get; set; }
    public Guid? IssuedByAccountId { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string? RevokeReason { get; set; }
}
