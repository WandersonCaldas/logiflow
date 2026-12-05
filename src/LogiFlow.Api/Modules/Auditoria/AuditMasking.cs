using System.Text.RegularExpressions;
using LogiFlow.Api.Infrastructure.Audit;

namespace LogiFlow.Api.Modules.Auditoria;

/// <summary>
/// Mascaramento da trilha na leitura e na exportação (RN-24-01/02, AuditView "mascarado"): segredos nunca aparecem,
/// dados pessoais aparecem só de forma parcial e e-mails/documentos embutidos em textos livres são ocultados.
/// A gravação continua responsabilidade do produtor (valores sensíveis devem chegar já mascarados ao AuditWriter);
/// esta camada é a defesa em profundidade da leitura.
/// </summary>
public static partial class AuditMasking
{
    public const string Protected = "[protegido]";

    /// <summary>Campos cujo valor nunca é exibido (credenciais, códigos e chaves).</summary>
    private static readonly string[] SecretMarkers =
    [
        "password", "senha", "secret", "segredo", "token", "hash", "otp", "totp", "mfa", "code", "codigo", "código",
        "key", "chave", "credential", "credencial", "subjectref", "evidence", "evidencia", "evidência", "notes", "notas",
        "recovery", "objectkey",
    ];

    /// <summary>Campos com dado pessoal: exibição parcial.</summary>
    private static readonly string[] PersonalMarkers =
    [
        "email", "e-mail", "mail", "phone", "telefone", "celular", "taxid", "cpf", "cnpj", "documento", "document",
        "address", "endereco", "endereço", "cep", "street", "logradouro", "contato", "contact", "ip", "useragent",
        "subject", "titular", "recipient", "destinatario", "destinatário", "name", "nome",
    ];

    /// <summary>Campos estruturais que contêm "name"/"code" mas não são dado pessoal nem segredo.</summary>
    private static readonly HashSet<string> Structural = new(StringComparer.OrdinalIgnoreCase)
    {
        "roleName", "roleId", "kind", "status", "purpose", "branchId", "clientId", "depotId", "calendarId", "inviteId",
        "slug", "safeName", "mime", "sha256", "category", "action", "field", "active", "permissions", "roles",
        "delivery", "timezone", "branchIds", "allBranches", "version", "failureCode", "reasonCode", "branchCode",
        "depotCode", "clientCode", "serviceCode", "code", "emailEvents", "mfaEnabled", "challengeId", "superseded",
        "owner", "state", "sizeBytes", "sortingLabel", "outcome",
    };

    /// <summary>
    /// Recursos organizacionais (estrutura da empresa e perfis): nome, endereço e código não são dado pessoal, então só
    /// a regra de segredo se aplica.
    /// </summary>
    private static readonly HashSet<string> Organizational = new(StringComparer.Ordinal)
    {
        "tenant", "branch", "depot", "iam.role", "calendar", "settings", "job", "file_asset",
    };

    public static bool IsSecretField(string field)
    {
        if (Structural.Contains(field)) return false;
        var f = field.ToLowerInvariant();
        return SecretMarkers.Any(m => f.Contains(m, StringComparison.Ordinal));
    }

    public static bool IsPersonalField(string field)
    {
        if (Structural.Contains(field)) return false;
        var f = field.ToLowerInvariant();
        return PersonalMarkers.Any(m => f.Contains(m, StringComparison.Ordinal));
    }

    public static FieldChange Mask(string resourceType, FieldChange c) =>
        new(c.Field, MaskValue(resourceType, c.Field, c.Before), MaskValue(resourceType, c.Field, c.After));

    public static IReadOnlyList<FieldChange> Mask(string resourceType, IEnumerable<FieldChange> changes) =>
        changes.Select(c => Mask(resourceType, c)).ToList();

    public static string? MaskValue(string resourceType, string field, string? value)
    {
        if (value is null) return null;
        if (IsSecretField(field)) return Protected;
        if (!Organizational.Contains(resourceType) && IsPersonalField(field)) return Partial(value);
        return MaskText(value);
    }

    /// <summary>Exibição parcial: e-mail como a***@dominio; demais valores mantêm só os 2 últimos caracteres.</summary>
    public static string Partial(string value)
    {
        var v = value.Trim();
        if (v.Length == 0) return v;
        var at = v.IndexOf('@');
        if (at > 0 && at < v.Length - 1) return $"{v[0]}***{v[at..]}";
        if (v.Length <= 4) return "***";
        return "***" + v[^2..];
    }

    /// <summary>Texto livre (motivo, valores não classificados): oculta e-mails, CPF/CNPJ e telefones embutidos.</summary>
    public static string MaskText(string text)
    {
        var t = EmailPattern().Replace(text, m => Partial(m.Value));
        t = DocumentPattern().Replace(t, "***");
        t = PhonePattern().Replace(t, "***");
        return t;
    }

    /// <summary>Dica de referência do titular para exibição (nunca a referência bruta).</summary>
    public static string Hint(string reference)
    {
        var v = reference.Trim();
        var partial = Partial(v);
        return partial.Length > 80 ? partial[..80] : partial;
    }

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}")]
    private static partial Regex EmailPattern();

    // CPF (11), CNPJ (14) com ou sem pontuação.
    [GeneratedRegex(@"\b\d{3}\.?\d{3}\.?\d{3}-?\d{2}\b|\b\d{2}\.?\d{3}\.?\d{3}/?\d{4}-?\d{2}\b")]
    private static partial Regex DocumentPattern();

    [GeneratedRegex(@"\(?\b\d{2}\)?\s?9?\d{4}-?\d{4}\b")]
    private static partial Regex PhonePattern();
}
