using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Auditoria.Privacy;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Roteirizacao;

/// <summary>
/// M24 × M15 · contato (nome) e endereço de coleta/entrega congelados no snapshot das revisões de romaneio. O snapshot
/// não guarda telefone nem e-mail em claro: cada parada leva só chaves derivadas (SHA-256 de tenant + e-mail minúsculo ou
/// telefone E.164) para localizar o titular mesmo depois que a fonte do pedido (PK-04) já tiver anonimizado o próprio
/// registro. A anonimização troca nome e logradouro do snapshot por marcadores e preserva CEP/UF/município, códigos de
/// volume e IDs. PDFs já gerados são documentos operacionais imutáveis (retenção do arquivo segue a política de arquivos).
/// </summary>
public sealed class RoutingPrivacy : IPersonalDataSource
{
    public string Category => "roteirizacao.romaneio-contato";
    public string Label => "Contatos e endereços nos romaneios";
    public string Module => "M15";
    public PersonalDataSupport Supports => PersonalDataSupport.Extract | PersonalDataSupport.Anonymize;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Hash(Guid tenantId, string key) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(tenantId.ToString("N") + ":" + key)))[..32].ToLowerInvariant();

    /// <summary>Chaves derivadas do contato do pedido (e-mail minúsculo e telefone E.164).</summary>
    public static IReadOnlyList<string>? Keys(Guid tenantId, string? email, string? phone)
    {
        var keys = new List<string>();
        if (!string.IsNullOrWhiteSpace(email)) keys.Add(Hash(tenantId, email.Trim().ToLowerInvariant()));
        if (!string.IsNullOrWhiteSpace(phone)) keys.Add(Hash(tenantId, phone.Trim()));
        return keys.Count == 0 ? null : keys;
    }

    private static string? SubjectKey(PrivacySubject s)
    {
        var key = s.Normalized;
        if (key.Length == 0) return null;
        if (s.Reference.Contains('@')) return Hash(s.TenantId, key);
        return key.All(char.IsAsciiDigit) ? Hash(s.TenantId, "+" + key) : null;
    }

    private static async Task<List<(ManifestRevision Rev, ManifestSnapshot Snap, List<int> Stops)>> FindAsync(AppDbContext db, PrivacySubject s,
        CancellationToken ct)
    {
        if (SubjectKey(s) is not { } hash) return [];
        var pattern = "%" + hash + "%";
        var rows = await db.Set<ManifestRevision>()
            .FromSqlInterpolated($"SELECT * FROM ops.manifest_revision WHERE tenant_id = {s.TenantId} AND snapshot_json::text LIKE {pattern}")
            .OrderBy(x => x.ClosedAt).Take(5000).ToListAsync(ct);
        var result = new List<(ManifestRevision, ManifestSnapshot, List<int>)>();
        foreach (var r in rows)
        {
            var snap = JsonSerializer.Deserialize<ManifestSnapshot>(r.SnapshotJson, Json)!;
            var idx = snap.Stops.Select((st, i) => (st, i))
                .Where(x => x.st.ContactKeys?.Contains(hash) == true && (s.ClientId is null || x.st.ClientId == s.ClientId)).Select(x => x.i).ToList();
            if (idx.Count > 0) result.Add((r, snap, idx));
        }
        return result;
    }

    public async Task<IReadOnlyList<PersonalDataItem>> ExtractAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
    {
        var items = new List<PersonalDataItem>();
        foreach (var (_, snap, stops) in await FindAsync(db, subject, ct))
        {
            items.Add(new("romaneio", $"{snap.Number} · revisão {snap.Revision}"));
            foreach (var i in stops)
            {
                items.Add(new("contato", snap.Stops[i].ContactName));
                items.Add(new("endereco", snap.Stops[i].AddressLine));
            }
        }
        return items;
    }

    public Task<int> RestrictAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct) => Task.FromResult(0);

    public async Task<int> AnonymizeAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
    {
        var found = await FindAsync(db, subject, ct);
        foreach (var (rev, snap, idx) in found)
        {
            var stops = snap.Stops.ToList();
            foreach (var i in idx)
            {
                var st = stops[i];
                var regional = st.AddressLine is null ? null : string.Join(" · ", st.AddressLine.Split(" · ").Skip(2));
                stops[i] = st with { ContactName = "Contato anonimizado", AddressLine = string.IsNullOrEmpty(regional) ? "Endereço anonimizado" : regional, ContactKeys = null };
            }
            rev.SnapshotJson = JsonSerializer.Serialize(snap with { Stops = stops }, Json);
        }
        await db.SaveChangesAsync(ct);
        return found.Count;
    }
}
