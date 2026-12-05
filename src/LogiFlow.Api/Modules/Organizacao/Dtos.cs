using System.ComponentModel.DataAnnotations;

namespace LogiFlow.Api.Modules.Organizacao;

/// <summary>Address (docs/fundacao/tipos.md). Coordenadas dec6 em texto e sempre em par.</summary>
public sealed record AddressInput(
    [Required, RegularExpression("^[0-9]{8}$", ErrorMessage = "Informe o CEP com oito dígitos.")] string Cep,
    [Required, RegularExpression("^[A-Z]{2}$", ErrorMessage = "Informe a UF com duas letras maiúsculas.")] string Uf,
    [Required, MaxLength(200)] string Municipality,
    [MaxLength(7)] string? IbgeCode,
    [Required, MaxLength(200)] string Street,
    [Required, MaxLength(20)] string Number,
    [MaxLength(200)] string? Complement,
    [Required, MaxLength(200)] string District,
    [MaxLength(12)] string? Lat,
    [MaxLength(12)] string? Lng);

public sealed record AddressView(
    string Cep, string Uf, string Municipality, string? IbgeCode, string Street, string Number, string? Complement,
    string District, string? Lat, string? Lng);

/// <summary>EP-03-04 · entrada de criação (If-None-Match: *) ou atualização (If-Match) de filial.</summary>
public sealed record BranchInput(
    [Required, MaxLength(40)] string Code,
    [Required, MaxLength(200)] string Name,
    [Required, MaxLength(64)] string Timezone,
    [Required] AddressInput Address,
    [Required] Guid? CalendarId,
    [Required] bool? Active,
    [MaxLength(1000)] string? Reason);

/// <summary>EP-03-07 · entrada de criação ou atualização de depósito.</summary>
public sealed record DepotInput(
    [Required] Guid? BranchId,
    [Required, MaxLength(40)] string Code,
    [Required, MaxLength(200)] string Name,
    [Required] AddressInput Address,
    [Required, MaxLength(200)] string SortingLabel,
    [Required] bool? Active,
    [MaxLength(1000)] string? Reason);

/// <summary>TenantView: I + tenant{slug,legalName,displayName,active}; locale atende TL-03-01 (idioma).</summary>
public sealed record TenantView(Guid Id, string Slug, string LegalName, string DisplayName, bool Active, string Locale);

/// <summary>BranchView: V + branch{code,name,timezone,address,calendarId,active}.</summary>
public sealed record BranchView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    string Code, string Name, string Timezone, AddressView Address, Guid CalendarId, bool Active);

/// <summary>DepotView: V + B + depot{code,name,address,sortingLabel,active}.</summary>
public sealed record DepotView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId,
    string Code, string Name, AddressView Address, string SortingLabel, bool Active);

/// <summary>Dependência escopada devolvida em DEPENDENCIA_ATIVA (somente o que o ator pode ver).</summary>
public sealed record DependencyRef(string Type, Guid? Id, string? Label, int Count = 1);
