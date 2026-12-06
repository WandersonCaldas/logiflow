namespace LogiFlow.Api.Infrastructure.Security;

/// <summary>Entrada da matriz: portal (admin/cliente/conta/publica), chave `modulo.operacao` e perfis-base.</summary>
public sealed record CapabilityEntry(string Portal, string Key, string[] Roles);

public static partial class CapabilityCatalog
{
    public static readonly string[] AdminRoles = ["TA", "OS", "OP", "PL", "FI", "AU", "PP"];
    public static readonly string[] ClientRoles = ["CA", "CO", "CF", "CL"];

    /// <summary>Capacidades sensíveis: exigem capacidade equivalente do delegante e MFA em produção.</summary>
    public static readonly HashSet<string> Sensitive = new(StringComparer.Ordinal)
    {
        "acesso.manage", "acesso.manage-roles", "acesso.invite", "acesso.manual-reset", "acesso.provision-client",
    };

    private static readonly Lazy<HashSet<string>> AdminKeys = new(() =>
        Entries.Where(e => e.Portal == "admin").Select(e => e.Key).ToHashSet(StringComparer.Ordinal));

    private static readonly Lazy<HashSet<string>> ClientKeys = new(() =>
        Entries.Where(e => e.Portal == "cliente").Select(e => e.Key).ToHashSet(StringComparer.Ordinal));

    public static bool IsAdminCapability(string key) => AdminKeys.Value.Contains(key);
    public static bool IsClientCapability(string key) => ClientKeys.Value.Contains(key);

    /// <summary>Capacidades do perfil-base (modelo versionado). Somente capacidades de portal.</summary>
    public static string[] ForBaseRole(string code)
    {
        var portal = ClientRoles.Contains(code) ? "cliente" : "admin";
        return Entries.Where(e => e.Portal == portal && e.Roles.Contains(code))
            .Select(e => e.Key).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToArray();
    }
}

/// <summary>Modelos versionados de perfis-base criados no provisionamento de cada tenant.</summary>
public static class BaseRoleTemplates
{
    /// <summary>Incrementar ao mudar a matriz; o migrate sincroniza perfis builtIn existentes.</summary>
    public const int Version = 2;

    public static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>
    {
        ["TA"] = "Administrador da empresa",
        ["OS"] = "Supervisor da operação",
        ["OP"] = "Operador logístico",
        ["PL"] = "Planejador",
        ["FI"] = "Financeiro interno",
        ["AU"] = "Auditor",
        ["PP"] = "Responsável por privacidade",
        ["CA"] = "Administrador do cliente",
        ["CO"] = "Operador do cliente",
        ["CF"] = "Financeiro do cliente",
        ["CL"] = "Leitor do cliente",
    };

    /// <summary>Perfis que exigem TOTP em produção (RN-02-04).</summary>
    public static readonly HashSet<string> RequireMfa = ["TA", "PP", "AU", "FI"];
}
