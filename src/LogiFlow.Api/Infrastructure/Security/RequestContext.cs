namespace LogiFlow.Api.Infrastructure.Security;

/// <summary>Contexto resolvido no servidor a partir de sessão e vínculo ativos (nunca de cabeçalhos do cliente).</summary>
public sealed class RequestContext
{
    public Guid? AccountId { get; set; }
    public Guid? SessionId { get; set; }
    public Guid? FamilyId { get; set; }
    /// <summary>mfa-required, mfa-enroll, context-required, ready.</summary>
    public string? Stage { get; set; }
    public Guid? MembershipId { get; set; }
    public Guid? TenantId { get; set; }
    public string? TenantName { get; set; }
    public Guid? ClientId { get; set; }
    public string? ClientName { get; set; }
    /// <summary>admin ou client.</summary>
    public string? Portal { get; set; }
    public Guid? SelectedBranchId { get; set; }
    public bool AllBranches { get; set; }
    /// <summary>Filiais efetivas da sessão (seleção restringe o vínculo).</summary>
    public IReadOnlyList<Guid> BranchIds { get; set; } = [];
    /// <summary>Filiais do vínculo (antes da seleção).</summary>
    public IReadOnlyList<Guid> MembershipBranchIds { get; set; } = [];
    public Guid? RoleId { get; set; }
    public string? RoleCode { get; set; }
    public IReadOnlySet<string> Permissions { get; set; } = new HashSet<string>();
    public string? CorrelationId { get; set; }
    public string? RequestId { get; set; }

    public bool IsAuthenticated => AccountId is not null && SessionId is not null;
    public bool IsReady => IsAuthenticated && Stage == "ready" && MembershipId is not null && TenantId is not null;
    public bool Has(string capability) => Permissions.Contains(capability);

    public Guid RequireTenant() => TenantId ?? throw new InvalidOperationException("Contexto sem tenant.");
    public Guid RequireMembership() => MembershipId ?? throw new InvalidOperationException("Contexto sem vínculo.");
    public Guid RequireAccount() => AccountId ?? throw new InvalidOperationException("Contexto sem conta.");
    public Guid RequireClient() => ClientId ?? throw new InvalidOperationException("Contexto sem cliente.");

    /// <summary>Verifica se a filial está no alcance efetivo da sessão (filtro validado, não fonte de autorização).</summary>
    public bool BranchInScope(Guid branchId) => Portal == "admin" && (AllBranches && SelectedBranchId is null || BranchIds.Contains(branchId));
}

/// <summary>Endpoint público (PU): sem sessão; protegido por limite, intenção e validações próprias.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class PublicEndpointAttribute : Attribute;

/// <summary>Capacidade exigida (`modulo.operacao`). O portal é deduzido do prefixo da rota (/admin, /cliente).</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class CapabilityAttribute(string key) : Attribute
{
    public string Key { get; } = key;
}

/// <summary>Endpoint de sessão (SE) acessível nas etapas indicadas, além de ready.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class SessionStagesAttribute(params string[] stages) : Attribute
{
    public IReadOnlySet<string> Stages { get; } = new HashSet<string>(stages.Append("ready"));
}
