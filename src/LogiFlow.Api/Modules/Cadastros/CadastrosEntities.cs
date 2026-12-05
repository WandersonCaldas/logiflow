using LogiFlow.Api.Infrastructure.Data;

namespace LogiFlow.Api.Modules.Cadastros;

// PK-03 · entidades de M04 (agenda), M05 (frota), M06 (cobertura e serviços), M25 (motivos) e M20 (política de SLA).
// Configuração EF em CadastrosModel; RLS e grants em Sql/security.sql (bloco PK-03).

/// <summary>org.recipient — escopo T/C. Destinatário da agenda de um cliente (RN-04-02).</summary>
public sealed class Recipient : TenantEntity
{
    public Guid ClientId { get; set; }
    public string Name { get; set; } = "";
    public string? ExternalRef { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    /// <summary>FK diferível (tenant, client, recipient, address) para org.recipient_address.</summary>
    public Guid DefaultAddressId { get; set; }
    public bool Active { get; set; } = true;
    /// <summary>Restrição LGPD (M24): destinatário inativo e não reativável pela agenda até a revisão do caso.</summary>
    public bool ContactRestricted { get; set; }
}

/// <summary>org.recipient_address — escopo T/C. Nunca excluído: inativado quando substituído ou desativado.</summary>
public sealed class RecipientAddress : TenantEntity
{
    public Guid ClientId { get; set; }
    public Guid RecipientId { get; set; }
    public string Label { get; set; } = "";
    public Address Address { get; set; } = new();
    public bool Active { get; set; } = true;
}

/// <summary>org.courier — escopo T/B por vínculo (org.courier_branch). Pessoa sem credencial de entrega (RN-05-01).</summary>
public sealed class Courier : TenantEntity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Phone { get; set; } = "";
    public bool Active { get; set; } = true;
}

/// <summary>org.courier_branch — filiais habilitadas do entregador (junção com FKs compostas).</summary>
public sealed class CourierBranch
{
    public Guid TenantId { get; set; }
    public Guid CourierId { get; set; }
    public Guid BranchId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>org.vehicle — escopo T/B. Capacidades positivas de kg, m³ e volumes (RN-05-03).</summary>
public sealed class Vehicle : TenantEntity
{
    public Guid BranchId { get; set; }
    public string Code { get; set; } = "";
    public string Kind { get; set; } = "";
    public string? Plate { get; set; }
    public decimal Kg { get; set; }
    public decimal CubicM { get; set; }
    public int Packages { get; set; }
    public bool Active { get; set; } = true;
}

/// <summary>org.availability — escopo T/B. Janela disponível ou bloqueio de exatamente um recurso (RN-05-02).</summary>
public sealed class Availability : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid? CourierId { get; set; }
    public Guid? VehicleId { get; set; }
    public DateTimeOffset StartAt { get; set; }
    public DateTimeOffset EndAt { get; set; }
    /// <summary>available/blocked.</summary>
    public string Kind { get; set; } = "available";
    public string? Reason { get; set; }
    public bool Active { get; set; } = true;
}

/// <summary>org.area — escopo T/B. Faixa de CEP inclusiva por filial e município/UF (RN-06-01).</summary>
public sealed class Area : TenantEntity
{
    public Guid BranchId { get; set; }
    public string Uf { get; set; } = "";
    public string Municipality { get; set; } = "";
    public string FirstCep { get; set; } = "";
    public string LastCep { get; set; } = "";
    public bool Active { get; set; } = true;
}

/// <summary>
/// org.service_version — escopo T. Uma linha por versão publicada do serviço (RN-06-03). Versão vigente, prevista,
/// substituída ou encerrada é computada por <see cref="EffectiveAt"/>; linha vigente ou passada é imutável.
/// </summary>
public sealed class ServiceVersion : TenantEntity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Número da versão por código (campo `version` de org.service_version no dicionário).</summary>
    public int Revision { get; set; }
    /// <summary>pickup/delivery/both.</summary>
    public string Kind { get; set; } = "";
    public decimal MaxVolumeKg { get; set; }
    public decimal MaxShipmentKg { get; set; }
    public decimal MaxCubicM { get; set; }
    public int MaxVolumes { get; set; }
    public bool ContactRequired { get; set; }
    public List<string> ProofKinds { get; set; } = [];
    public int MaxAttempts { get; set; }
    public Guid SlaPolicyId { get; set; }
    public DateTimeOffset EffectiveAt { get; set; }
    public bool Active { get; set; } = true;
}

/// <summary>
/// cfg.reason — escopo T. Estado corrente do motivo por código estável; cada publicação incrementa
/// <see cref="Revision"/> e grava a fotografia em cfg.reason_history (RN-25-02).
/// </summary>
public sealed class Reason : TenantEntity
{
    public string Code { get; set; } = "";
    public int Revision { get; set; } = 1;
    /// <summary>delivery/pickup/return/sla/custody.</summary>
    public string Category { get; set; } = "";
    public int Severity { get; set; }
    public string Label { get; set; } = "";
    public string? PublicLabel { get; set; }
    public bool RequiresEvidence { get; set; }
    public bool BlocksProgress { get; set; }
    public bool Active { get; set; } = true;
}

/// <summary>cfg.reason_history — fotografia append-only de cada versão publicada do motivo.</summary>
public sealed class ReasonHistory
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid ReasonId { get; set; }
    public string Code { get; set; } = "";
    public int Revision { get; set; }
    public string Category { get; set; } = "";
    public int Severity { get; set; }
    public string Label { get; set; } = "";
    public string? PublicLabel { get; set; }
    public bool RequiresEvidence { get; set; }
    public bool BlocksProgress { get; set; }
    public bool Active { get; set; }
    public string ChangeReason { get; set; } = "";
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// sla.policy — escopo T. Uma linha por versão (M20, persistida e administrada no PK-03). O calendário é referenciado
/// por versão; a resolução no início do relógio usa a versão vigente do mesmo código (RN-20-01).
/// </summary>
public sealed class SlaPolicy : TenantEntity
{
    public string Code { get; set; } = "";
    public int Revision { get; set; }
    public Guid CalendarId { get; set; }
    public int Minutes { get; set; }
    /// <summary>business/elapsed.</summary>
    public string Mode { get; set; } = "business";
    public int AlertMinutes { get; set; }
    public List<string> PauseCodes { get; set; } = [];
    public DateTimeOffset EffectiveAt { get; set; }
}
