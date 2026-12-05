using System.ComponentModel.DataAnnotations;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Organizacao;

namespace LogiFlow.Api.Modules.Cadastros;

// Contratos HTTP do PK-03 (docs/modulos/04, 05, 06, 25 e 20 · política de SLA; projeções em docs/fundacao/projecoes.md).
// Campos adicionais às projeções normativas (somente acréscimos): `revision` e `status` nas entidades versionadas,
// `branchIds` em CalendarView e `changes`/`upcoming` em SettingsVersion.

// ------------------------------------------------------------------ M04 · clientes e agenda

/// <summary>EP-04-03 · criação (If-None-Match: *) ou atualização (If-Match) de cliente.</summary>
public sealed record ClientInput(
    [Required, MaxLength(40)] string Code,
    [Required, MaxLength(200)] string Name,
    [MaxLength(20)] string? TaxId,
    [MaxLength(254)] string? BillingEmail,
    [Required] AddressInput BillingAddress,
    [Required] List<Guid>? BranchIds,
    [Required] Guid? DefaultBranchId,
    [Required] bool? Active,
    [MaxLength(20)] string? BillingTrigger,
    [Required] bool? PortalEnabled,
    [MaxLength(1000)] string? Reason);

/// <summary>ClientView: V + client{code,name,taxId,billingEmail,billingAddress,defaultBranchId,billingTrigger,portalEnabled,active} + branchIds.</summary>
public sealed record ClientView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    string Code, string Name, string? TaxId, string? BillingEmail, AddressView? BillingAddress, Guid? DefaultBranchId,
    string? BillingTrigger, bool PortalEnabled, bool Active, IReadOnlyList<Guid> BranchIds);

/// <summary>AddressEntry (tipos.md): ID atribuído no cliente ao adicionar uma linha.</summary>
public sealed record AddressEntryInput(
    [Required] Guid? Id,
    [Required, MaxLength(200)] string Label,
    [Required] AddressInput Address,
    [Required] bool? Active);

public sealed record AddressEntryView(Guid Id, string Label, AddressView Address, bool Active);

/// <summary>EP-04-06 · destinatário no administrativo (clientId explícito).</summary>
public sealed record RecipientInput(
    [Required] Guid? ClientId,
    [Required, MaxLength(200)] string Name,
    [MaxLength(40)] string? ExternalRef,
    [MaxLength(20)] string? Phone,
    [MaxLength(254)] string? Email,
    [Required] List<AddressEntryInput>? Addresses,
    [Required] Guid? DefaultAddressId,
    [Required] bool? Active);

/// <summary>EP-04-09 · destinatário na agenda do próprio cliente (cliente do vínculo).</summary>
public sealed record BookRecipientInput(
    [Required, MaxLength(200)] string Name,
    [MaxLength(40)] string? ExternalRef,
    [MaxLength(20)] string? Phone,
    [MaxLength(254)] string? Email,
    [Required] List<AddressEntryInput>? Addresses,
    [Required] Guid? DefaultAddressId,
    [Required] bool? Active);

/// <summary>RecipientView: V + recipient{name,externalRef,phone,email,defaultAddressId,active} + addresses; C só internamente.</summary>
public sealed record RecipientView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid? ClientId,
    string Name, string? ExternalRef, string? Phone, string? Email, Guid DefaultAddressId, bool Active,
    IReadOnlyList<AddressEntryView> Addresses);

// ------------------------------------------------------------------ M05 · frota

/// <summary>EP-05-03.</summary>
public sealed record CourierInput(
    [Required, MaxLength(40)] string Code,
    [Required, MaxLength(200)] string Name,
    [Required, MaxLength(20)] string Phone,
    [Required] List<Guid>? BranchIds,
    [Required] bool? Active,
    [MaxLength(1000)] string? Reason);

/// <summary>CourierView: V + courier{code,name,phone,branchIds,active}; telefone só com acesso operacional.</summary>
public sealed record CourierView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    string Code, string Name, string? Phone, IReadOnlyList<Guid> BranchIds, bool Active);

/// <summary>EP-05-08. kg dec3, cubicM dec6 em texto.</summary>
public sealed record VehicleInput(
    [Required] Guid? BranchId,
    [Required, MaxLength(40)] string Code,
    [Required, MaxLength(20)] string Kind,
    [MaxLength(10)] string? Plate,
    [Required, MaxLength(20)] string Kg,
    [Required, MaxLength(20)] string CubicM,
    [Required] int? Packages,
    [Required] bool? Active,
    [MaxLength(1000)] string? Reason);

public sealed record VehicleView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId,
    string Code, string Kind, string? Plate, string Kg, string CubicM, int Packages, bool Active);

/// <summary>EP-05-05. Exatamente um recurso; bloqueio exige motivo.</summary>
public sealed record AvailabilityInput(
    Guid? CourierId,
    Guid? VehicleId,
    [Required] Guid? BranchId,
    [Required] DateTimeOffset? StartAt,
    [Required] DateTimeOffset? EndAt,
    [Required, MaxLength(20)] string Kind,
    [MaxLength(1000)] string? Reason,
    [Required] bool? Active);

public sealed record AvailabilityView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId,
    Guid? CourierId, Guid? VehicleId, DateTimeOffset StartAt, DateTimeOffset EndAt, string Kind, string? Reason, bool Active);

// ------------------------------------------------------------------ M06 · cobertura, serviços e elegibilidade

/// <summary>EP-06-03.</summary>
public sealed record AreaInput(
    [Required] Guid? BranchId,
    [Required, MaxLength(2)] string Uf,
    [Required, MaxLength(200)] string Municipality,
    [Required, MaxLength(8)] string FirstCep,
    [Required, MaxLength(8)] string LastCep,
    [Required] bool? Active);

public sealed record AreaView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId,
    string Uf, string Municipality, string FirstCep, string LastCep, bool Active);

/// <summary>EP-06-08 · publicação de versão (If-None-Match: *) ou ajuste de versão prevista (If-Match).</summary>
public sealed record ServiceInput(
    [Required, MaxLength(40)] string Code,
    [Required, MaxLength(200)] string Name,
    [Required, MaxLength(20)] string Kind,
    [Required, MaxLength(20)] string MaxVolumeKg,
    [Required, MaxLength(20)] string MaxShipmentKg,
    [Required, MaxLength(20)] string MaxCubicM,
    [Required] int? MaxVolumes,
    [Required] bool? ContactRequired,
    [Required] List<string>? ProofKinds,
    [Required] int? MaxAttempts,
    [Required] Guid? SlaPolicyId,
    [Required] DateTimeOffset? EffectiveAt,
    [Required] bool? Active);

/// <summary>ServiceView: V + service_version{…} + revision (versão por código) + status (scheduled/current/superseded/ended).</summary>
public sealed record ServiceView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    string Code, string Name, int Revision, string Kind, string MaxVolumeKg, string MaxShipmentKg, string MaxCubicM,
    int MaxVolumes, bool ContactRequired, IReadOnlyList<string> ProofKinds, int MaxAttempts, Guid SlaPolicyId,
    DateTimeOffset EffectiveAt, bool Active, string Status);

/// <summary>ClientServiceView: I + service_version{code,name,kind,limites,contactRequired,proofKinds}.</summary>
public sealed record ClientServiceView(
    Guid Id, string Code, string Name, string Kind, string MaxVolumeKg, string MaxShipmentKg, string MaxCubicM,
    int MaxVolumes, bool ContactRequired, IReadOnlyList<string> ProofKinds);

/// <summary>VolumeInput (tipos.md).</summary>
public sealed record VolumeInput(
    [Required] int? Ordinal,
    [Required, MaxLength(20)] string WeightKg,
    [Required, MaxLength(20)] string LengthCm,
    [Required, MaxLength(20)] string WidthCm,
    [Required, MaxLength(20)] string HeightCm);

/// <summary>Window (tipos.md): intervalo semiaberto.</summary>
public sealed record WindowInput([Required] DateTimeOffset? StartAt, [Required] DateTimeOffset? EndAt);

/// <summary>EP-06-04 · consulta administrativa (sem mutação).</summary>
public sealed record AdminEligibilityInput(
    [Required] Guid? ClientId,
    [Required] Guid? BranchId,
    [Required] AddressInput Address,
    [Required] Guid? ServiceId,
    List<VolumeInput>? Volumes,
    int? ExpectedVolumes,
    [Required, MaxLength(20)] string Operation,
    WindowInput? Window);

/// <summary>EP-06-05 · consulta no portal do cliente (cliente do vínculo, filiais vinculadas).</summary>
public sealed record ClientEligibilityInput(
    [Required] AddressInput Address,
    [Required] Guid? ServiceId,
    List<VolumeInput>? Volumes,
    int? ExpectedVolumes,
    [Required, MaxLength(20)] string Operation,
    WindowInput? Window);

public sealed record NamedRef(Guid Id, string Name);

/// <summary>EligibilityView: eligible, areaId?, code?, fields, alternatives; no cliente sem área interna nem exceção.</summary>
public sealed record EligibilityView(
    bool Eligible, Guid? AreaId, string? Code, IReadOnlyList<FieldError> Fields, IReadOnlyList<NamedRef> Alternatives);

// ------------------------------------------------------------------ M25 · configurações

/// <summary>SettingsInput (tipos.md). Decimais em texto.</summary>
public sealed record SettingsInput(
    [Required] bool? AllowCoverageException,
    [Required] int? RedeliveryRequestHours,
    [Required] int? MaxExtraAttempts,
    [Required] int? MaxBackdateHours,
    [Required, MaxLength(20)] string BillingTrigger,
    [Required] int? BulkLimit,
    [Required, MaxLength(10)] string TravelFactor,
    [Required, MaxLength(10)] string TravelSpeedKmh,
    [Required] int? DefaultStopMinutes);

public sealed record SettingsView(
    bool AllowCoverageException, int RedeliveryRequestHours, int MaxExtraAttempts, int MaxBackdateHours,
    string BillingTrigger, int BulkLimit, string TravelFactor, string TravelSpeedKmh, int DefaultStopMinutes);

/// <summary>EP-25-02.</summary>
public sealed record SettingsVersionInput(
    [Required] SettingsInput Settings,
    [Required] DateTimeOffset? EffectiveAt,
    [Required, MaxLength(1000)] string Reason);

public sealed record SettingsChange(string Field, string? Before, string? After);

public sealed record UpcomingVersion(int Revision, DateTimeOffset EffectiveAt);

/// <summary>SettingsVersion: V + settings_version{settings,effectiveAt,reason} + revision, changes (diff da anterior), upcoming.</summary>
public sealed record SettingsVersionView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Revision,
    SettingsView Settings, DateTimeOffset EffectiveAt, string Reason, IReadOnlyList<SettingsChange> Changes,
    UpcomingVersion? Upcoming);

public sealed record TimeWindowDto([Required, MaxLength(5)] string OpensAt, [Required, MaxLength(5)] string ClosesAt);

/// <summary>DayWindows (tipos.md): weekday 1–7 (segunda a domingo).</summary>
public sealed record DayWindowsDto([Required] int? Weekday, [Required] List<TimeWindowDto>? Windows);

/// <summary>EP-25-05.</summary>
public sealed record CalendarInput(
    [Required, MaxLength(40)] string Code,
    [Required, MaxLength(200)] string Name,
    [Required] List<DayWindowsDto>? Weekdays,
    [Required] List<DateOnly>? Holidays,
    [Required] DateTimeOffset? EffectiveAt,
    [Required, MaxLength(1000)] string Reason);

/// <summary>CalendarView: V + calendar{code,name,weekdays,holidays,effectiveAt,reason} + revision, status, branchIds.</summary>
public sealed record CalendarView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    string Code, string Name, int Revision, IReadOnlyList<DayWindowsDto> Weekdays, IReadOnlyList<DateOnly> Holidays,
    DateTimeOffset EffectiveAt, string? Reason, string Status, IReadOnlyList<Guid> BranchIds);

/// <summary>EP-25-08.</summary>
public sealed record ReasonInput(
    [Required, MaxLength(40)] string Code,
    [Required, MaxLength(20)] string Category,
    [Required] int? Severity,
    [Required, MaxLength(200)] string Label,
    [MaxLength(200)] string? PublicLabel,
    [Required] bool? RequiresEvidence,
    [Required] bool? BlocksProgress,
    [Required] bool? Active,
    [Required, MaxLength(1000)] string Reason);

/// <summary>ReasonView: V + reason{code,category,severity,label,publicLabel,requiresEvidence,blocksProgress,active} + revision.</summary>
public sealed record ReasonView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string Code, int Revision,
    string Category, int Severity, string Label, string? PublicLabel, bool RequiresEvidence, bool BlocksProgress, bool Active);

// ------------------------------------------------------------------ M20 · política de SLA (persistência PK-03)

/// <summary>EP-20-04.</summary>
public sealed record SlaPolicyInput(
    [Required, MaxLength(40)] string Code,
    [Required] Guid? CalendarId,
    [Required] int? Minutes,
    [Required, MaxLength(20)] string Mode,
    [Required] int? AlertMinutes,
    [Required] List<string>? PauseCodes,
    [Required] DateTimeOffset? EffectiveAt);

/// <summary>SlaPolicyView: V + policy{code,calendarId,minutes,mode,alertMinutes,pauseCodes,effectiveAt} + revision, status.</summary>
public sealed record SlaPolicyView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string Code, int Revision, Guid CalendarId,
    int Minutes, string Mode, int AlertMinutes, IReadOnlyList<string> PauseCodes, DateTimeOffset EffectiveAt, string Status);
