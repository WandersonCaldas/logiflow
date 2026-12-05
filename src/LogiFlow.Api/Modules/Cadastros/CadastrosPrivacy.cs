using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Auditoria.Privacy;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Cadastros;

/// <summary>
/// M24 × M04 · contatos de cobrança do cliente (org.client: e-mail de cobrança, documento e endereço de cobrança).
/// O titular é localizado no tenant do caso (e no cliente, quando informado) pelo e-mail de cobrança ou pelo
/// documento (somente dígitos). Restrição marca <c>ContactRestricted</c> (consumidores não usam o contato). A
/// anonimização remove e-mail e documento e substitui logradouro/número do endereço de cobrança, preservando código,
/// chaves, CEP/UF/município (granularidade regional para faturamento já emitido).
/// </summary>
public sealed class ClientContactSource : IPersonalDataSource
{
    public string Category => "clientes.contato-cobranca";
    public string Label => "Contato e documento de cobrança do cliente";
    public string Module => "M04";
    public PersonalDataSupport Supports => PersonalDataSupport.Extract | PersonalDataSupport.Restrict | PersonalDataSupport.Anonymize;

    private static async Task<List<Organizacao.Data.Client>> FindAsync(AppDbContext db, PrivacySubject s, CancellationToken ct)
    {
        var key = s.Normalized;
        if (key.Length == 0) return [];
        var q = db.Clients.Where(c => c.TenantId == s.TenantId);
        if (s.ClientId is { } id) q = q.Where(c => c.Id == id);
        var candidates = s.Reference.Contains('@')
            ? await q.Where(c => c.BillingEmail != null && c.BillingEmail.ToLower() == key).ToListAsync(ct)
            : await q.Where(c => c.TaxId != null).ToListAsync(ct);
        return s.Reference.Contains('@') ? candidates
            : candidates.Where(c => new string(c.TaxId!.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant() == key).ToList();
    }

    public async Task<IReadOnlyList<PersonalDataItem>> ExtractAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
    {
        var items = new List<PersonalDataItem>();
        foreach (var c in await FindAsync(db, subject, ct))
        {
            items.Add(new("cliente", $"{c.Code} · {c.Name}"));
            items.Add(new("emailCobranca", c.BillingEmail));
            items.Add(new("documento", c.TaxId));
            if (c.BillingAddress is { } a)
                items.Add(new("enderecoCobranca", $"{a.Street}, {a.Number}{(a.Complement is null ? "" : " " + a.Complement)} · {a.District} · {a.Municipality}/{a.Uf} · {a.Cep}"));
            items.Add(new("usoRestrito", c.ContactRestricted ? "sim" : "não"));
        }
        return items;
    }

    public async Task<int> RestrictAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
    {
        var found = await FindAsync(db, subject, ct);
        foreach (var c in found) c.ContactRestricted = true;
        await db.SaveChangesAsync(ct);
        return found.Count;
    }

    public async Task<int> AnonymizeAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
    {
        var found = await FindAsync(db, subject, ct);
        foreach (var c in found)
        {
            c.ContactRestricted = true;
            c.BillingEmail = null;
            c.TaxId = null;
            if (c.BillingAddress is { } a)
            {
                c.BillingAddress = new Address
                {
                    Cep = a.Cep, Uf = a.Uf, Municipality = a.Municipality, IbgeCode = a.IbgeCode, Street = "Anonimizado", Number = "s/n",
                    District = "Anonimizado",
                };
            }
        }
        await db.SaveChangesAsync(ct);
        return found.Count;
    }
}

/// <summary>
/// M24 × M04 · destinatários da agenda (org.recipient e endereços). Localizado no tenant/cliente do caso pelo e-mail ou
/// pelo telefone (somente dígitos, com DDI). Restrição inativa o destinatário e bloqueia a reativação pela agenda.
/// Anonimização substitui nome, contatos, referência e logradouros (mantendo CEP/UF/município) e preserva as chaves
/// usadas por encomendas já emitidas (que guardam snapshot próprio).
/// </summary>
public sealed class RecipientSource : IPersonalDataSource
{
    public string Category => "clientes.destinatario";
    public string Label => "Destinatários e endereços da agenda";
    public string Module => "M04";
    public PersonalDataSupport Supports => PersonalDataSupport.Extract | PersonalDataSupport.Restrict | PersonalDataSupport.Anonymize;

    private static async Task<List<Recipient>> FindAsync(AppDbContext db, PrivacySubject s, CancellationToken ct)
    {
        var key = s.Normalized;
        if (key.Length == 0) return [];
        var q = db.Recipients.Where(r => r.TenantId == s.TenantId);
        if (s.ClientId is { } id) q = q.Where(r => r.ClientId == id);
        if (s.Reference.Contains('@')) return await q.Where(r => r.Email != null && r.Email.ToLower() == key).ToListAsync(ct);
        // Telefone E.164 armazenado como "+<dígitos>"; a referência normalizada tem só dígitos.
        var phone = "+" + key;
        return key.All(char.IsAsciiDigit) ? await q.Where(r => r.Phone == phone).ToListAsync(ct) : [];
    }

    public async Task<IReadOnlyList<PersonalDataItem>> ExtractAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
    {
        var found = await FindAsync(db, subject, ct);
        var ids = found.Select(r => r.Id).ToList();
        var addresses = await db.RecipientAddresses.Where(a => a.TenantId == subject.TenantId && ids.Contains(a.RecipientId)).ToListAsync(ct);
        var items = new List<PersonalDataItem>();
        foreach (var r in found)
        {
            items.Add(new("nome", r.Name));
            items.Add(new("email", r.Email));
            items.Add(new("telefone", r.Phone));
            items.Add(new("referencia", r.ExternalRef));
            foreach (var a in addresses.Where(a => a.RecipientId == r.Id))
                items.Add(new("endereco", $"{a.Label}: {a.Address.Street}, {a.Address.Number} · {a.Address.District} · {a.Address.Municipality}/{a.Address.Uf} · {a.Address.Cep}"));
        }
        return items;
    }

    public async Task<int> RestrictAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
    {
        var found = await FindAsync(db, subject, ct);
        foreach (var r in found)
        {
            r.ContactRestricted = true;
            r.Active = false;
        }
        await db.SaveChangesAsync(ct);
        return found.Count;
    }

    public async Task<int> AnonymizeAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
    {
        var found = await FindAsync(db, subject, ct);
        var ids = found.Select(r => r.Id).ToList();
        var addresses = await db.RecipientAddresses.Where(a => a.TenantId == subject.TenantId && ids.Contains(a.RecipientId)).ToListAsync(ct);
        foreach (var r in found)
        {
            r.ContactRestricted = true;
            r.Active = false;
            r.Name = "Destinatário anonimizado";
            r.Email = null;
            r.Phone = null;
            r.ExternalRef = null;
        }
        foreach (var a in addresses)
        {
            a.Active = false;
            a.Label = "Anonimizado";
            a.Address = new Address
            {
                Cep = a.Address.Cep, Uf = a.Address.Uf, Municipality = a.Address.Municipality, IbgeCode = a.Address.IbgeCode,
                Street = "Anonimizado", Number = "s/n", District = "Anonimizado",
            };
        }
        await db.SaveChangesAsync(ct);
        return found.Count;
    }
}
