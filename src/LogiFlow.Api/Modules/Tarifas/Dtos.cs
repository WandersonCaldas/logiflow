using System.ComponentModel.DataAnnotations;
using LogiFlow.Api.Modules.Cadastros;

namespace LogiFlow.Api.Modules.Tarifas;

// Contratos HTTP do PK-05 (docs/modulos/07-tarifas.md; projeções em docs/fundacao/projecoes.md). Dinheiro e decimais em
// string com ponto. Acréscimos às projeções normativas (somente acréscimos): `serviceCode`, `revision`, `situation`,
// `publishedAt` e `publishReason` em TariffView; `volumetricKg`, `tariff`, `band` e `availableExtras` em QuoteView;
// `reason` e `createdBy` em ChargeView; leitura de apoio ShipmentPriceView (GET .../preco).

/// <summary>TariffBand (tipos.md).</summary>
public sealed record TariffBandInput(
    [Required, MaxLength(20)] string FromKg,
    [MaxLength(20)] string? ToKg,
    [Required, MaxLength(20)] string Base,
    [Required, MaxLength(20)] string Minimum,
    [Required, MaxLength(20)] string AllowanceKg,
    [Required, MaxLength(20)] string RatePerKg);

/// <summary>TariffExtra (tipos.md).</summary>
public sealed record TariffExtraInput(
    [Required, MaxLength(40)] string Code,
    [Required, MaxLength(200)] string Label,
    [Required, MaxLength(20)] string Amount);

/// <summary>EP-07-03 · cria rascunho (If-None-Match: *) ou altera rascunho (If-Match).</summary>
public sealed record TariffInput(
    [Required, MaxLength(200)] string Name,
    [Required] Guid? ServiceId,
    Guid? BranchId,
    Guid? ClientId,
    Guid? AreaId,
    [Required] DateTimeOffset? From,
    DateTimeOffset? Until,
    [Required, MaxLength(20)] string VolumetricFactor,
    [Required] List<TariffBandInput>? Bands,
    [Required] List<TariffExtraInput>? Extras);

public sealed record TariffBandView(string FromKg, string? ToKg, string Base, string Minimum, string AllowanceKg, string RatePerKg);

public sealed record TariffExtraView(string Code, string Label, string Amount);

/// <summary>TariffView: V + tariff{name,serviceId,branchId,clientId,areaId,from,until,volumetricFactor,bands,extras,status}.</summary>
/// <param name="Situation">draft, scheduled, current ou expired (computada pela vigência).</param>
public sealed record TariffView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    string Name, Guid ServiceId, string ServiceCode, Guid? BranchId, Guid? ClientId, Guid? AreaId, DateTimeOffset From,
    DateTimeOffset? Until, string VolumetricFactor, IReadOnlyList<TariffBandView> Bands, IReadOnlyList<TariffExtraView> Extras,
    string Status, int Revision, string Situation, DateTimeOffset? PublishedAt, string? PublishReason);

/// <summary>EP-07-04 · confirmação de publicação (aprovação) com motivo.</summary>
public sealed record PublishInput([Required, MaxLength(1000)] string Reason);

/// <summary>EP-07-05 · simulação/cotação administrativa.</summary>
public sealed record QuoteInput(
    [Required] Guid? ServiceId,
    [Required] Guid? ClientId,
    [Required] Guid? BranchId,
    Guid? AreaId,
    [Required] List<VolumeInput>? Volumes,
    List<string>? ExtraCodes);

public sealed record MoneyPartView(string Kind, string Label, string Amount, string? Code);

public sealed record AppliedTariffView(
    Guid Id, string Name, int Revision, string ServiceCode, Guid? BranchId, Guid? ClientId, Guid? AreaId, DateTimeOffset From,
    DateTimeOffset? Until, string VolumetricFactor);

public sealed record AppliedBandView(int Index, string FromKg, string? ToKg, string Base, string Minimum, string AllowanceKg, string RatePerKg);

/// <summary>QuoteView (projecoes.md) + composição detalhada (faixa e vigência) para o simulador.</summary>
public sealed record QuoteView(
    Guid Id, Guid TariffId, IReadOnlyList<MoneyPartView> Parts, string ActualKg, string BillableKg, string CubicM, string Total,
    DateTimeOffset ExpiresAt, string VolumetricKg, AppliedTariffView Tariff, AppliedBandView Band, IReadOnlyList<TariffExtraView> AvailableExtras);

/// <summary>EP-07-06 · ajuste justificado (delta em BRL, positivo ou negativo).</summary>
public sealed record AdjustmentInput([Required, MaxLength(20)] string Delta, [Required, MaxLength(1000)] string Reason);

/// <summary>ChargeView: V + B + C + charge{shipmentId,pickupId,sourceId,kind,amount,competence,status,previousId}.</summary>
public sealed record ChargeView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid ClientId,
    Guid? ShipmentId, Guid? PickupId, Guid SourceId, string Kind, string Amount, string Competence, string Status, Guid? PreviousId,
    string Reason, Guid? CreatedBy);

/// <summary>Snapshot do preço aceito (RN-07-03).</summary>
public sealed record PriceSnapshotView(
    Guid Id, Guid ShipmentId, Guid BranchId, Guid ClientId, Guid ServiceId, string ServiceCode, Guid? TariffId, int? TariffRevision,
    Guid? QuoteId, IReadOnlyList<MoneyPartView> Parts, string ActualKg, string BillableKg, string CubicM, string Total,
    DateTimeOffset AcceptedAt, string? ExplicitReason);

/// <summary>Leitura de apoio do TL-07-02 (ajuste por encomenda): snapshot, ajustes e total corrente.</summary>
public sealed record ShipmentPriceView(
    Guid ShipmentId, long ShipmentVersion, bool Invoiced, PriceSnapshotView Snapshot, IReadOnlyList<ChargeView> Adjustments, string CurrentTotal);
