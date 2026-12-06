using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Auditoria.Privacy;
using LogiFlow.Api.Modules.Auditoria.Retention;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Api.Modules.Roteirizacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Entregas;

/// <summary>
/// M24 × M17/M18/M19 · dados pessoais da execução: recebedor e relação no comprovante, endereço anterior/proposto nas
/// correções e contato de destino da devolução. Comprovante e correção guardam só chaves derivadas do contato do
/// destinatário (mesmo hash do PK-08), para localizar o titular depois que o pedido (PK-04) já tiver sido anonimizado.
/// A anonimização troca nome e logradouro por marcadores e preserva hash dos anexos, revisão, CEP/UF/município e IDs.
/// </summary>
public sealed class EntregasPrivacy : IPersonalDataSource
{
    public string Category => "comprovantes.prova";
    public string Label => "Comprovantes, correções de endereço e destinos de devolução";
    public string Module => "M18";
    public PersonalDataSupport Supports => PersonalDataSupport.Extract | PersonalDataSupport.Anonymize;

    public static List<string> Keys(Guid tenantId, string? email, string? phone) => RoutingPrivacy.Keys(tenantId, email, phone)?.ToList() ?? [];

    private static string? SubjectKey(PrivacySubject s)
    {
        var key = s.Normalized;
        if (key.Length == 0) return null;
        if (s.Reference.Contains('@')) return RoutingPrivacy.Hash(s.TenantId, key);
        return key.All(char.IsAsciiDigit) ? RoutingPrivacy.Hash(s.TenantId, "+" + key) : null;
    }

    private static async Task<(List<Proof> Proofs, List<AddressCorrection> Corrections, List<ReverseCase> Returns)> FindAsync(AppDbContext db,
        PrivacySubject s, CancellationToken ct)
    {
        var hash = SubjectKey(s);
        if (hash is null) return ([], [], []);
        var proofs = db.Set<Proof>().Where(p => p.TenantId == s.TenantId && p.ContactKeys.Contains(hash));
        var corrections = db.Set<AddressCorrection>().Where(c => c.TenantId == s.TenantId && c.ContactKeys.Contains(hash));
        var email = s.Reference.Contains('@') ? s.Normalized : null;
        var phone = email is null ? "+" + s.Normalized : null;
        var returns = db.Set<ReverseCase>().Where(c => c.TenantId == s.TenantId && c.DestinationName != null &&
                                                       ((email != null && c.DestinationEmail != null && c.DestinationEmail.ToLower() == email) ||
                                                        (phone != null && c.DestinationPhone == phone)));
        if (s.ClientId is { } client)
        {
            proofs = proofs.Where(p => p.ClientId == client);
            corrections = corrections.Where(c => c.ClientId == client);
            returns = returns.Where(c => c.ClientId == client);
        }
        return (await proofs.OrderBy(p => p.CreatedAt).Take(5000).ToListAsync(ct), await corrections.OrderBy(c => c.CreatedAt).Take(5000).ToListAsync(ct),
            await returns.OrderBy(c => c.CreatedAt).Take(5000).ToListAsync(ct));
    }

    public async Task<IReadOnlyList<PersonalDataItem>> ExtractAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
    {
        var (proofs, corrections, returns) = await FindAsync(db, subject, ct);
        var items = new List<PersonalDataItem>();
        foreach (var p in proofs)
        {
            items.Add(new("comprovante", $"{(p.Kind == ProofKinds.Return ? "devolução" : "entrega")} · revisão {p.Revision} · {p.OccurredAt:yyyy-MM-dd}"));
            items.Add(new("recebedor", p.ReceiverName));
            items.Add(new("relacao", p.Relation));
        }
        foreach (var c in corrections)
        {
            items.Add(new("endereco-anterior", Line(c.OldAddress)));
            items.Add(new("endereco-proposto", Line(c.ProposedAddress)));
        }
        foreach (var r in returns)
        {
            items.Add(new("destino-devolucao", r.DestinationName));
            if (r.DestinationAddress is { } a) items.Add(new("endereco-devolucao", Line(a)));
        }
        return items;
    }

    private static string Line(Address a) => $"{a.Street}, {a.Number} · {a.District} · {a.Municipality}/{a.Uf} · CEP {a.Cep}";

    private static void Regional(Address a)
    {
        a.Street = "Endereço anonimizado";
        a.Number = "s/n";
        a.Complement = null;
        a.District = "—";
        a.Lat = null;
        a.Lng = null;
    }

    public Task<int> RestrictAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct) => Task.FromResult(0);

    public async Task<int> AnonymizeAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
    {
        var (proofs, corrections, returns) = await FindAsync(db, subject, ct);
        foreach (var p in proofs)
        {
            p.ReceiverName = "Recebedor anonimizado";
            p.Relation = "—";
            p.InternalNotes = null;
            p.ContactKeys = [];
        }
        foreach (var c in corrections)
        {
            c.OldAddress = Copy(c.OldAddress);
            c.ProposedAddress = Copy(c.ProposedAddress);
            c.ContactKeys = [];
        }
        foreach (var r in returns)
        {
            r.DestinationName = "Contato anonimizado";
            r.DestinationPhone = null;
            r.DestinationEmail = null;
            if (r.DestinationAddress is { } a) r.DestinationAddress = Copy(a);
        }
        await db.SaveChangesAsync(ct);
        return proofs.Count + corrections.Count + returns.Count;
    }

    /// <summary>Cópia regional (nova instância para o EF detectar a alteração do JSON).</summary>
    private static Address Copy(Address a)
    {
        var n = new Address { Cep = a.Cep, Uf = a.Uf, Municipality = a.Municipality, IbgeCode = a.IbgeCode };
        Regional(n);
        return n;
    }
}

/// <summary>
/// M24 × M18 · imagens e documentos do comprovante (D04: anexos em 90 dias). Remove o objeto do armazenamento e marca o
/// arquivo como removido; o comprovante preserva metadados mínimos (hash, tipo, tamanho, horário, revisão) e passa a
/// indicar arquivo indisponível (RN-18-03).
/// </summary>
public sealed class ProofFileRetention(ObjectStorage storage, TimeProvider clock) : IRetentionPolicy
{
    public string Category => "comprovantes.imagens";
    public string Label => "Imagens e documentos de comprovantes";
    public string Module => "M18";
    public int DefaultDays => 90;
    public string Effect => "Remove os anexos do comprovante e marca-os indisponíveis, preservando hash, revisão e metadados mínimos.";

    public async Task<IReadOnlyList<RetentionCandidate>> DueAsync(AppDbContext db, Guid tenantId, DateTimeOffset now, DateTimeOffset cutoff, int limit,
        CancellationToken ct) =>
        await db.Set<Proof>().AsNoTracking()
            .Where(p => p.TenantId == tenantId && p.FilesRemovedAt == null && p.OccurredAt < cutoff &&
                        db.Set<ProofFile>().Any(f => f.TenantId == tenantId && f.ProofId == p.Id))
            .OrderBy(p => p.OccurredAt).Take(limit)
            .Select(p => new RetentionCandidate(p.Id, p.ClientId, p.BranchId)).ToListAsync(ct);

    public async Task PurgeAsync(AppDbContext db, Guid tenantId, RetentionCandidate candidate, CancellationToken ct)
    {
        var p = await db.Set<Proof>().SingleAsync(x => x.TenantId == tenantId && x.Id == candidate.Id, ct);
        var ids = await db.Set<ProofFile>().Where(f => f.TenantId == tenantId && f.ProofId == p.Id).Select(f => f.FileId).ToListAsync(ct);
        var files = await db.Files.Where(f => f.TenantId == tenantId && ids.Contains(f.Id)).ToListAsync(ct);
        foreach (var f in files.Where(f => f.State != "removed"))
        {
            await storage.DeleteAsync(f.State == "clean" ? storage.Files : storage.Quarantine, f.ObjectKey, ct);
            f.State = "removed";
        }
        p.FilesRemovedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
    }
}
