using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Auditoria.Privacy;
using LogiFlow.Api.Modules.Auditoria.Retention;
using LogiFlow.Api.Modules.Notificacoes.Files;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Importacoes;

/// <summary>
/// M24 × M08 · retenção dos lotes de importação (D04: 30 dias). Efeito: remove o arquivo de origem (objeto e estado
/// "removed"), descarta o conteúdo normalizado e os valores seguros das linhas e marca o lote como expurgado. Lote,
/// contadores, resultados e IDs operacionais permanecem; a desduplicação vive no domínio (referência do pedido).
/// </summary>
public sealed class ImportRetention(ObjectStorage storage) : IRetentionPolicy
{
    public string Category => "importacoes.lote";
    public string Label => "Planilhas importadas e prévias de importação";
    public string Module => "M08";
    public int DefaultDays => 30;
    public string Effect => "Remove o arquivo enviado e o conteúdo das linhas, preservando contadores, resultados e vínculos operacionais.";

    public async Task<IReadOnlyList<RetentionCandidate>> DueAsync(AppDbContext db, Guid tenantId, DateTimeOffset now, DateTimeOffset cutoff, int limit,
        CancellationToken ct) =>
        await db.ImportBatches.AsNoTracking()
            .Where(b => b.TenantId == tenantId && b.PurgedAt == null && b.CreatedAt < cutoff &&
                        b.Status != ImportStatuses.Validating && b.Status != ImportStatuses.Applying)
            .OrderBy(b => b.CreatedAt).Take(limit)
            .Select(b => new RetentionCandidate(b.Id, b.ClientId, b.BranchId)).ToListAsync(ct);

    public async Task PurgeAsync(AppDbContext db, Guid tenantId, RetentionCandidate candidate, CancellationToken ct)
    {
        var b = await db.ImportBatches.SingleAsync(x => x.TenantId == tenantId && x.Id == candidate.Id, ct);
        var f = await db.Files.SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Id == b.FileId, ct);
        if (f is not null && f.State is "clean" or "quarantined")
        {
            await storage.DeleteAsync(f.State == "clean" ? storage.Files : storage.Quarantine, f.ObjectKey, ct);
            f.State = "removed";
        }
        await ImportPrivacy.ScrubAsync(db, db.ImportRows.Where(r => r.TenantId == tenantId && r.BatchId == b.Id), ct);
        b.PurgedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
    }
}

internal static class ImportPrivacy
{
    /// <summary>Descarta conteúdo normalizado e valores seguros dos erros (mensagens e códigos permanecem).</summary>
    public static async Task<int> ScrubAsync(AppDbContext db, IQueryable<ImportRow> rows, CancellationToken ct)
    {
        var n = 0;
        while (true)
        {
            var chunk = await rows.Where(r => r.NormalizedJson != null).OrderBy(r => r.Line).Take(500).ToListAsync(ct);
            if (chunk.Count == 0) break;
            foreach (var r in chunk)
            {
                r.NormalizedJson = null;
                r.ErrorsJson = ImportRules.ErrorsJson(ImportRules.ReadErrors(r.ErrorsJson).Select(e => e with { Value = null }));
            }
            await db.SaveChangesAsync(ct);
            n += chunk.Count;
        }
        return n;
    }
}

/// <summary>
/// M24 × M08 · contatos presentes nas linhas importadas (remetente, destinatário, ponto de coleta) enquanto o conteúdo
/// não é expurgado. Localizado no tenant/cliente do caso pelo e-mail ou telefone. Anonimização descarta o conteúdo
/// normalizado e os valores seguros das linhas encontradas (chaves, resultados e vínculos permanecem).
/// </summary>
public sealed class ImportRowContactSource : IPersonalDataSource
{
    public string Category => "importacoes.linha-contato";
    public string Label => "Contatos em planilhas importadas";
    public string Module => "M08";
    public PersonalDataSupport Supports => PersonalDataSupport.Extract | PersonalDataSupport.Anonymize;

    private static IQueryable<ImportRow> Find(AppDbContext db, PrivacySubject s)
    {
        var key = s.Reference.Contains('@') ? s.Normalized : s.Normalized.All(char.IsAsciiDigit) && s.Normalized.Length > 0 ? s.Normalized : null;
        if (key is null) return db.ImportRows.Where(_ => false);
        var pattern = "%" + key.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
        var q = db.ImportRows.FromSqlInterpolated(
            $"SELECT * FROM io.import_row WHERE tenant_id = {s.TenantId} AND normalized IS NOT NULL AND normalized::text ILIKE {pattern}");
        if (s.ClientId is { } c) q = q.Where(r => r.ClientId == c);
        return q;
    }

    public async Task<IReadOnlyList<PersonalDataItem>> ExtractAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
    {
        var rows = await Find(db, subject).AsNoTracking().OrderBy(r => r.CreatedAt).Take(5000)
            .Select(r => new { r.BatchId, r.Line, r.Reference, r.NormalizedJson }).ToListAsync(ct);
        var items = new List<PersonalDataItem>();
        foreach (var r in rows)
        {
            items.Add(new("linhaImportada", $"lote {r.BatchId} · linha {r.Line} · {r.Reference}"));
            items.Add(new("conteudoLinha", r.NormalizedJson));
        }
        return items;
    }

    public Task<int> RestrictAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct) => Task.FromResult(0);

    public Task<int> AnonymizeAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct) => ImportPrivacy.ScrubAsync(db, Find(db, subject), ct);
}
