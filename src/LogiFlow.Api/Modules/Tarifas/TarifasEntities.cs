using LogiFlow.Api.Infrastructure.Data;

namespace LogiFlow.Api.Modules.Tarifas;

// PK-05 · entidades do M07 no schema billing. Configuração EF em TarifasModel; RLS e grants em Sql/security.sql (bloco PK-05).

/// <summary>
/// billing.tariff — escopo T/B?/C?. Uma linha por versão (rascunho ou publicada) na chave (código do serviço, filial,
/// cliente, área). Faixas e extras pertencem à versão (JSONB). Publicada é imutável, exceto o encerramento automático
/// da vigência aberta quando a versão seguinte da mesma chave é publicada.
/// </summary>
public sealed class Tariff : TenantEntity
{
    public string Name { get; set; } = "";
    /// <summary>Versão de serviço escolhida no editor (@org.service_version).</summary>
    public Guid ServiceId { get; set; }
    /// <summary>Código estável do serviço: a seleção no aceite usa o código, não a versão.</summary>
    public string ServiceCode { get; set; } = "";
    public Guid? BranchId { get; set; }
    public Guid? ClientId { get; set; }
    public Guid? AreaId { get; set; }
    public DateTimeOffset From { get; set; }
    public DateTimeOffset? Until { get; set; }
    public decimal VolumetricFactor { get; set; }
    public string BandsJson { get; set; } = "[]";
    public string ExtrasJson { get; set; } = "[]";
    /// <summary>Número da versão na chave (campo `version` do dicionário).</summary>
    public int Revision { get; set; }
    /// <summary>draft/published.</summary>
    public string Status { get; set; } = TariffStatus.Draft;
    public DateTimeOffset? PublishedAt { get; set; }
    public Guid? PublishedBy { get; set; }
    public string? PublishReason { get; set; }
}

/// <summary>billing.quote — escopo T/B/C. Cotação administrativa (transparência; não reserva preço). Expira em 15 min.</summary>
public sealed class Quote : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid? AreaId { get; set; }
    public Guid ServiceId { get; set; }
    public Guid TariffId { get; set; }
    public string RequestHash { get; set; } = "";
    public string InputJson { get; set; } = "{}";
    public string PartsJson { get; set; } = "[]";
    public decimal ActualKg { get; set; }
    public decimal BillableKg { get; set; }
    public decimal CubicM { get; set; }
    public decimal Total { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}

/// <summary>
/// billing.quote_snapshot — escopo T/B/C. Preço congelado no aceite (RN-07-03): versão, entradas, componentes e total.
/// Único por encomenda; sem atualização financeira ordinária (somente INSERT/SELECT no papel runtime). O PK-04 grava a
/// FK da encomenda para esta linha; ajustes posteriores são itens separados (billing.price_adjustment).
/// </summary>
public sealed class QuoteSnapshot : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid ShipmentId { get; set; }
    public Guid ServiceId { get; set; }
    public string ServiceCode { get; set; } = "";
    public Guid? TariffId { get; set; }
    public int? TariffRevision { get; set; }
    public Guid? QuoteId { get; set; }
    public string InputJson { get; set; } = "{}";
    public string PartsJson { get; set; } = "[]";
    public decimal ActualKg { get; set; }
    public decimal BillableKg { get; set; }
    public decimal CubicM { get; set; }
    public decimal Total { get; set; }
    public DateTimeOffset AcceptedAt { get; set; }
    /// <summary>Preço explícito autorizado (D07): motivo obrigatório; sem tarifa aplicada.</summary>
    public string? ExplicitReason { get; set; }
}

/// <summary>
/// billing.price_adjustment — escopo T/B/C. Ajuste justificado do preço capturado (EP-07-06), item separado com ator e
/// motivo. Estado pending até o faturamento (M21/PK-10) consumi-lo; o destino de ajustes faturados é do PK-10.
/// </summary>
public sealed class PriceAdjustment : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid ShipmentId { get; set; }
    public Guid SnapshotId { get; set; }
    public decimal Amount { get; set; }
    public string Reason { get; set; } = "";
    /// <summary>Competência AAAA-MM (fuso da operação).</summary>
    public string Competence { get; set; } = "";
    /// <summary>pending/billed/cancelled (transições do PK-10).</summary>
    public string Status { get; set; } = "pending";
    /// <summary>Chave de repetição durável (Idempotency-Key do comando): repetição não duplica encargo.</summary>
    public Guid RequestKey { get; set; }
}
