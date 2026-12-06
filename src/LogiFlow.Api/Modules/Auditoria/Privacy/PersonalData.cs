using LogiFlow.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Auditoria.Privacy;

/// <summary>
/// Titular de uma solicitação, resolvido no servidor a partir do caso. <see cref="Reference"/> é a referência bruta
/// (decifrada só durante a execução); nunca vai para log, trilha ou resposta.
/// </summary>
public sealed record PrivacySubject(Guid TenantId, Guid? ClientId, Guid CaseId, string Reference)
{
    /// <summary>Referência normalizada para comparação (e-mail em minúsculas, documento só com dígitos).</summary>
    public string Normalized => Reference.Contains('@') ? Reference.Trim().ToLowerInvariant()
        : new string(Reference.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    public override string ToString() => $"PrivacySubject(case={CaseId})"; // nunca imprimir a referência
}

/// <summary>
/// Avisos padronizados da resposta ao titular (PK-12). Documentos operacionais já emitidos em PDF (minutas e etiquetas,
/// romaneios, comprovantes e faturas) são preservados como emitidos por decisão provisória (D18/D21): a anonimização
/// alcança cadastros, snapshots e índices, mas não reescreve o arquivo original, cuja retenção segue a política de
/// arquivos. Fontes de pedido já emitido não têm bloqueio próprio: a restrição de comunicação usa a do cliente e do
/// destinatário da agenda.
/// </summary>
public static class PrivacyNotices
{
    public const string IssuedDocuments =
        "Documentos já emitidos em PDF (minutas e etiquetas, romaneios, comprovantes e faturas) são preservados como emitidos, " +
        "por decisão provisória do controlador (D18/D21). A anonimização alcança cadastros, registros e snapshots, mas não reescreve " +
        "esses arquivos, que seguem a política de retenção de arquivos.";

    public const string RestrictionScope =
        "O bloqueio alcança a conta de acesso, o contato de cobrança do cliente e o destinatário da agenda. Pedidos já emitidos " +
        "seguem a execução; comunicações e avisos respeitam a restrição de contato.";
}

/// <summary>Item de extrato (acesso/portabilidade): categoria, campo e valor do próprio titular.</summary>
public sealed record PersonalDataItem(string Field, string? Value);

[Flags]
public enum PersonalDataSupport
{
    None = 0,
    /// <summary>Acesso e portabilidade (extrato).</summary>
    Extract = 1,
    /// <summary>Bloqueio: restringe o uso sem descartar.</summary>
    Restrict = 2,
    /// <summary>Eliminação por anonimização irreversível, preservando chaves de integridade.</summary>
    Anonymize = 4,
}

/// <summary>
/// Ponto de extensão do M24: cada módulo que guarda dados pessoais registra uma fonte (DI, <c>IPersonalDataSource</c>).
/// As operações rodam na transação do comando de privacidade (escopo RLS do responsável), devem localizar o titular
/// apenas no tenant (e cliente, quando informado) do caso, e nunca apagar linhas referenciadas: anonimizar campos de
/// contato, retirar o dado de índices/snapshots aplicáveis e manter chaves. O retorno é a quantidade de registros
/// afetados (registrada na trilha sem o conteúdo).
/// </summary>
public interface IPersonalDataSource
{
    /// <summary>Categoria estável do inventário de tratamento (ex.: <c>iam.membro</c>, <c>clientes.destinatario</c>).</summary>
    string Category { get; }
    string Label { get; }
    /// <summary>Módulo dono (ex.: M02, M04).</summary>
    string Module { get; }
    PersonalDataSupport Supports { get; }

    Task<IReadOnlyList<PersonalDataItem>> ExtractAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct);
    Task<int> RestrictAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct);
    Task<int> AnonymizeAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct);
}

/// <summary>
/// Fonte M02 · membro interno ou de cliente do tenant (conta + vínculos). O titular é localizado pelo e-mail da conta
/// entre os vínculos do tenant do caso (e do cliente, se informado). Bloqueio inativa os vínculos (revisão de
/// autorização incrementada encerra sessões). Anonimização: inativa os vínculos e, se a conta for exclusiva deste
/// tenant, anonimiza a identidade global por rotina estreita (iam.fn_anonymize_tenant_account); conta compartilhada
/// com outra empresa mantém a identidade global (dado de outro controlador).
/// </summary>
public sealed class MemberAccountSource : IPersonalDataSource
{
    public string Category => "iam.membro";
    public string Label => "Conta e vínculos de acesso";
    public string Module => "M02";
    public PersonalDataSupport Supports => PersonalDataSupport.Extract | PersonalDataSupport.Restrict | PersonalDataSupport.Anonymize;

    private sealed record Match(Guid MembershipId, Guid AccountId, string Name, string Email, string RoleName, bool Active,
        DateTimeOffset CreatedAt, Guid? ClientId);

    private static async Task<List<Match>> FindAsync(AppDbContext db, PrivacySubject s, CancellationToken ct)
    {
        if (!s.Reference.Contains('@')) return [];
        var email = s.Normalized;
        var members = db.Memberships.Where(m => m.TenantId == s.TenantId);
        if (s.ClientId is { } c) members = members.Where(m => m.ClientId == c);
        var q = from m in members
                join a in db.Accounts on m.AccountId equals a.Id
                join r in db.Roles on new { m.TenantId, m.RoleId } equals new { r.TenantId, RoleId = r.Id }
                where a.EmailNorm == email
                select new Match(m.Id, a.Id, a.Name, a.EmailNorm, r.Name, m.Active, m.CreatedAt, m.ClientId);
        return await q.ToListAsync(ct);
    }

    public async Task<IReadOnlyList<PersonalDataItem>> ExtractAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
    {
        var items = new List<PersonalDataItem>();
        foreach (var m in await FindAsync(db, subject, ct))
        {
            items.Add(new("nome", m.Name));
            items.Add(new("email", m.Email));
            items.Add(new("perfil", m.RoleName));
            items.Add(new("vinculoAtivo", m.Active ? "sim" : "não"));
            items.Add(new("vinculoDesde", m.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd")));
        }
        return items;
    }

    public async Task<int> RestrictAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
    {
        var ids = (await FindAsync(db, subject, ct)).Select(m => m.MembershipId).ToList();
        var members = await db.Memberships.Where(m => m.TenantId == subject.TenantId && ids.Contains(m.Id)).ToListAsync(ct);
        foreach (var m in members.Where(m => m.Active))
        {
            m.Active = false;
            m.AuthRevision++;
        }
        await db.SaveChangesAsync(ct);
        return members.Count;
    }

    public async Task<int> AnonymizeAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
    {
        var found = await FindAsync(db, subject, ct);
        var affected = await RestrictAsync(db, subject, ct);
        foreach (var account in found.Select(m => m.AccountId).Distinct())
        {
            var placeholder = $"anonimo-{account:N}@anonimizado.invalid";
            var done = await db.Database.SqlQuery<bool>(
                $"SELECT iam.fn_anonymize_tenant_account({account}, {placeholder}) AS \"Value\"").SingleAsync(ct);
            if (done) affected++;
        }
        return affected;
    }
}
