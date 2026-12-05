using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using LogiFlow.Api.Infrastructure.Http;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace LogiFlow.Api.Modules.Acesso;

// ------------------------------------------------------------------ entradas

/// <summary>EP-02-10. branchIds obrigatório: array explícito ou null para grant global explicitamente concedido.</summary>
public sealed record AdminInviteRequest(
    [Required, EmailAddress, MaxLength(254)] string Email,
    [Required] Guid? RoleId,
    [ValidateNever] JsonElement BranchIds,
    [Required, RegularExpression("^(manual|smtp)$", ErrorMessage = "Use manual ou smtp.")] string Delivery);

/// <summary>EP-02-17.</summary>
public sealed record TeamInviteRequest(
    [Required, EmailAddress, MaxLength(254)] string Email,
    [Required] Guid? RoleId,
    [Required, RegularExpression("^(manual|smtp)$", ErrorMessage = "Use manual ou smtp.")] string Delivery);

/// <summary>EP-02-34.</summary>
public sealed record ClientAccessInviteRequest(
    [Required, EmailAddress, MaxLength(254)] string Email,
    [Required, RegularExpression("^(manual|smtp)$", ErrorMessage = "Use manual ou smtp.")] string Delivery);

/// <summary>EP-02-11 (PATCH parcial): campo omitido preserva; branchIds null concede alcance global.</summary>
public sealed record MembershipPatch([ValidateNever] JsonElement RoleId, [ValidateNever] JsonElement BranchIds, [ValidateNever] JsonElement Active);

/// <summary>EP-02-18 (PATCH parcial).</summary>
public sealed record TeamMembershipPatch([ValidateNever] JsonElement RoleId, [ValidateNever] JsonElement Active);

/// <summary>EP-02-14.</summary>
public sealed record RoleInput(
    [Required, MinLength(1), MaxLength(200)] string Name,
    [Required, MaxLength(300)] string[] Permissions,
    [Required] bool? Active);

/// <summary>EP-02-19. Código no corpo; bearer quando a conta já existe.</summary>
public sealed record AcceptInviteRequest(
    [Required, MinLength(10), MaxLength(64)] string Code,
    [MaxLength(200)] string? Name,
    [MaxLength(128)] string? Password);

/// <summary>EP-02-20.</summary>
public sealed record ResetRequest([Required, EmailAddress, MaxLength(254)] string Email);

/// <summary>EP-02-21.</summary>
public sealed record ResetApply(
    [Required, MinLength(10), MaxLength(64)] string Code,
    [Required, MaxLength(128)] string NewPassword);

/// <summary>EP-02-22.</summary>
public sealed record ChangePasswordRequest(
    [Required, MaxLength(128)] string CurrentPassword,
    [Required, MaxLength(128)] string NewPassword);

/// <summary>EP-02-23.</summary>
public sealed record MfaSetupRequest([Required, MaxLength(128)] string Password);

/// <summary>EP-02-24.</summary>
public sealed record MfaEnableRequest([Required, MinLength(6), MaxLength(32)] string Code);

/// <summary>EP-02-25.</summary>
public sealed record MfaDisableRequest([Required, MaxLength(128)] string Password, [Required, MinLength(6), MaxLength(32)] string Code);

// ------------------------------------------------------------------ projeções (docs/fundacao/projecoes.md)

/// <summary>MembershipView: V + accountId, name, email, roleId, roleName, branchIds?, active. Sem filial no cliente.</summary>
public sealed record MembershipView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    Guid AccountId, string Name, string Email, Guid RoleId, string RoleName, IReadOnlyList<Guid>? BranchIds, bool Active);

/// <summary>RoleView: V + role{name, realm, permissions, active, builtIn}.</summary>
public sealed record RoleView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    string Name, string Realm, IReadOnlyList<string> Permissions, bool Active, bool BuiltIn);

/// <summary>InvitationView: I + email, roleId, status, expiresAt, manualCode? (só na criação manual inédita).</summary>
public sealed record InvitationView(Guid Id, string Email, Guid RoleId, string Status, DateTimeOffset ExpiresAt, string? ManualCode = null);

/// <summary>Resposta de EP-02-26/27.</summary>
public sealed record ManualResetView(string Code, DateTimeOffset ExpiresAt);

/// <summary>Resposta de EP-02-23.</summary>
public sealed record MfaSetupView(string ProvisioningUri, DateTimeOffset ExpiresAt);

/// <summary>Resposta de EP-02-24.</summary>
public sealed record MfaEnableView(IReadOnlyList<string> RecoveryCodes);

/// <summary>Leitura de campos de PATCH que distingue omissão (Undefined), limpeza (Null) e valor.</summary>
public static class PatchFields
{
    public static bool Present(JsonElement e) => e.ValueKind != JsonValueKind.Undefined;

    public static Guid RequiredGuid(JsonElement e, string field)
    {
        if (e.ValueKind == JsonValueKind.String && Guid.TryParse(e.GetString(), out var g)) return g;
        throw Errors.Field(field, "invalido", "Informe um identificador válido.");
    }

    public static bool RequiredBool(JsonElement e, string field)
    {
        if (e.ValueKind is JsonValueKind.True or JsonValueKind.False) return e.GetBoolean();
        throw Errors.Field(field, "invalido", "Informe verdadeiro ou falso.");
    }

    /// <summary>Lista de filiais: null = grant global; array de UUIDs sem repetição, 1–200 itens.</summary>
    public static List<Guid>? Branches(JsonElement e, string field)
    {
        if (e.ValueKind == JsonValueKind.Null) return null;
        if (e.ValueKind != JsonValueKind.Array)
            throw Errors.Field(field, "invalido", "Informe as filiais do vínculo ou null para alcance global.");
        var list = new List<Guid>();
        var i = 0;
        foreach (var item in e.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || !Guid.TryParse(item.GetString(), out var g))
                throw Errors.Field($"{field}/{i}", "invalido", "Identificador de filial inválido.");
            if (list.Contains(g)) throw Errors.Field($"{field}/{i}", "duplicado", "Filial repetida.");
            list.Add(g);
            i++;
        }
        if (list.Count is 0 or > 200)
            throw Errors.Field(field, "invalido", "Informe ao menos uma filial (ou null para alcance global).");
        return list;
    }
}
