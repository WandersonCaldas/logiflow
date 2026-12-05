using LogiFlow.Api.Infrastructure.Data;

namespace LogiFlow.Api.Modules.Organizacao.Data;

/// <summary>org.tenant — registro global restrito (M03).</summary>
public sealed class Tenant : Entity
{
    public string Slug { get; set; } = "";
    public string LegalName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string? TaxId { get; set; }
    public string Locale { get; set; } = "pt-BR";
    public bool Active { get; set; } = true;
}

/// <summary>org.branch — escopo T/B próprio (branch_id = id).</summary>
public sealed class Branch : TenantEntity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Timezone { get; set; } = "America/Sao_Paulo";
    public Address Address { get; set; } = new();
    public Guid CalendarId { get; set; }
    public bool Active { get; set; } = true;
}

/// <summary>org.depot — escopo T/B.</summary>
public sealed class Depot : TenantEntity
{
    public Guid BranchId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Address Address { get; set; } = new();
    public string SortingLabel { get; set; } = "";
    public bool Active { get; set; } = true;
    /// <summary>Primeiro uso operacional; após uso a filial do depósito não muda (RN-03-03).</summary>
    public DateTimeOffset? FirstUsedAt { get; set; }
}

/// <summary>org.client — schema mínimo do PK-01 (contrato de habilitação para IAM). PK-03 completa M04.</summary>
public sealed class Client : TenantEntity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? TaxId { get; set; }
    public Guid? DefaultBranchId { get; set; }
    public bool PortalEnabled { get; set; }
    public bool Active { get; set; } = true;

    // PK-03 (M04): cobrança e condição própria (RN-04-01). Opcionais no banco para registros anteriores ao PK-03;
    // o contrato EP-04-03 exige endereço de cobrança em toda gravação nova.
    public string? BillingEmail { get; set; }
    public Address? BillingAddress { get; set; }
    /// <summary>accept/completion; nulo herda a condição da empresa (cfg.settings_version).</summary>
    public string? BillingTrigger { get; set; }
    /// <summary>PK-03 (M24): uso do contato de cobrança bloqueado por solicitação do titular (restrição LGPD).</summary>
    public bool ContactRestricted { get; set; }
}

/// <summary>org.client_branch — filiais que atendem o cliente (junção com FKs).</summary>
public sealed class ClientBranch
{
    public Guid TenantId { get; set; }
    public Guid ClientId { get; set; }
    public Guid BranchId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>cfg.calendar — versão mínima de calendário para filiais (M25 completa no PK-03).</summary>
public sealed class Calendar : TenantEntity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public List<DayWindows> Weekdays { get; set; } = [];
    public List<DateOnly> Holidays { get; set; } = [];
    public DateTimeOffset EffectiveAt { get; set; }
    public string? Reason { get; set; }
    /// <summary>PK-03 (M25): número da versão do calendário por código (1, 2, …), imutável após vigente.</summary>
    public int Revision { get; set; } = 1;
}

public sealed class DayWindows
{
    public int Weekday { get; set; }
    public List<TimeWindow> Windows { get; set; } = [];
}

public sealed class TimeWindow
{
    public string OpensAt { get; set; } = "08:00";
    public string ClosesAt { get; set; } = "18:00";
}

/// <summary>cfg.settings_version — parâmetros operacionais versionados (defaults de M25 no provisionamento).</summary>
public sealed class SettingsVersion : TenantEntity
{
    public string SettingsJson { get; set; } = "{}";
    public DateTimeOffset EffectiveAt { get; set; }
    public string Reason { get; set; } = "";
    /// <summary>PK-03 (M25): número sequencial da versão da política da empresa.</summary>
    public int Revision { get; set; } = 1;
}
