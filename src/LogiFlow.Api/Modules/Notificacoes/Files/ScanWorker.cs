using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Notificacoes.Outbox;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LogiFlow.Api.Modules.Notificacoes.Files;

/// <summary>
/// Pipeline de quarentena (RN-23-03): lease por arquivo, varredura INSTREAM, reprocessamento de imagem (sem EXIF),
/// promoção ao bucket limpo e mudança de estado com comparação de versão. Sem chamadas de rede dentro de transação.
/// Scanner indisponível mantém a quarentena com espera 1/5/15/60/180 min.
/// </summary>
public sealed class ScanWorker(
    NpgsqlDataSource ds, IServiceScopeFactory scopes, ObjectStorage storage, IMalwareScanner scanner, TimeProvider clock,
    ILogger<ScanWorker> log)
{
    public const int LeaseSeconds = 300;
    public const string Actor = "worker.arquivos";

    public async Task<int> RunOnceAsync(int limit = 10, CancellationToken ct = default)
    {
        var leased = await Leasing.LeaseAsync(ds, "io.fn_lease_scans", limit, LeaseSeconds, clock.GetUtcNow(), ct);
        foreach (var f in leased) await ProcessAsync(f.Id, f.TenantId, ct);
        return leased.Count;
    }

    private async Task ProcessAsync(Guid id, Guid tenantId, CancellationToken ct)
    {
        FileAsset? f;
        await using (var s = scopes.CreateAsyncScope())
        {
            var db = s.ServiceProvider.GetRequiredService<AppDbContext>();
            f = await db.InScopeAsync(ScopeValues.System(tenantId),
                () => db.Files.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId, ct), ct);
        }
        if (f is null || f.State != "quarantined") return;
        using var _ = log.BeginScope(new Dictionary<string, object?> { ["correlationId"] = f.CorrelationId, ["fileId"] = f.Id });

        FileStream content;
        try
        {
            content = await storage.DownloadToTempAsync(storage.Quarantine, f.ObjectKey, ct);
        }
        catch (Amazon.S3.AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            await CompleteAsync(f, "rejected", "objeto-ausente", null, ct);
            return;
        }

        await using (content)
        {
            var verdict = await scanner.ScanAsync(content, ct);
            switch (verdict.Verdict)
            {
                case ScanVerdict.Unavailable:
                    await PostponeAsync(f, ct);
                    return;
                case ScanVerdict.Infected:
                    log.LogWarning("Arquivo rejeitado pelo scanner");
                    await CompleteAsync(f, "rejected", "malware", null, ct);
                    await TryDeleteAsync(storage.Quarantine, f.ObjectKey, ct);
                    return;
            }

            Stream promoted = content;
            MemoryStream? reencoded = null;
            var kind = FileInspector.Specs.Values.FirstOrDefault(s => s.Mime == f.Mime)?.Kind;
            if (kind is FileKind.Jpeg or FileKind.Png)
            {
                reencoded = ImageSanitizer.Reencode(content, kind.Value);
                if (reencoded is null)
                {
                    await CompleteAsync(f, "rejected", "imagem-invalida", null, ct);
                    await TryDeleteAsync(storage.Quarantine, f.ObjectKey, ct);
                    return;
                }
                promoted = reencoded;
            }
            await using (reencoded)
            {
                promoted.Position = 0;
                await using var hashed = TempFiles.Create();
                var sha = await FileService.CopyBoundedAsync(promoted, hashed, long.MaxValue, ct);
                await storage.PutAsync(storage.Files, f.ObjectKey, hashed, f.Mime, ct);
                await CompleteAsync(f, "clean", null, (sha, hashed.Length), ct);
            }
        }
        await TryDeleteAsync(storage.Quarantine, f.ObjectKey, ct);
    }

    private async Task PostponeAsync(FileAsset snapshot, CancellationToken ct)
    {
        await using var s = scopes.CreateAsyncScope();
        var db = s.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.InScopeAsync(ScopeValues.System(snapshot.TenantId), async () =>
        {
            var f = await db.Files.SingleAsync(x => x.Id == snapshot.Id && x.TenantId == snapshot.TenantId, ct);
            if (f.State != "quarantined") return;
            f.ScanAttempts++;
            f.ScanAfter = clock.GetUtcNow() + (Backoff.After(f.ScanAttempts) ?? Backoff.Delays[^1]);
            await db.SaveChangesAsync(ct);
        }, ct);
    }

    /// <summary>Transição com comparação de versão (token de concorrência), auditoria e evento na outbox.</summary>
    private async Task CompleteAsync(FileAsset snapshot, string state, string? reason, (string Sha, long Size)? content,
        CancellationToken ct)
    {
        await using var s = scopes.CreateAsyncScope();
        var sp = s.ServiceProvider;
        var rc = sp.GetRequiredService<RequestContext>();
        rc.TenantId = snapshot.TenantId;
        rc.CorrelationId = snapshot.CorrelationId;
        var db = sp.GetRequiredService<AppDbContext>();
        try
        {
            await db.InScopeAsync(ScopeValues.System(snapshot.TenantId), async () =>
            {
                var f = await db.Files.SingleAsync(x => x.Id == snapshot.Id && x.TenantId == snapshot.TenantId, ct);
                if (f.State != "quarantined" || f.Version != snapshot.Version) return;
                f.State = state;
                f.RejectReason = reason;
                f.ScanAfter = null;
                if (content is { } c)
                {
                    f.Sha256 = c.Sha;
                    f.SizeBytes = c.Size;
                }
                sp.GetRequiredService<AuditWriter>().Record(state == "clean" ? "file.clean" : "file.reject", "file_asset", f.Id,
                    [new FieldChange("state", "quarantined", state)], reason: reason, branchId: f.BranchId, clientId: f.ClientId,
                    serviceActor: Actor);
                sp.GetRequiredService<OutboxPublisher>().Publish(new DomainEvent(
                    state == "clean" ? "arquivo.liberado" : "arquivo.rejeitado", "file_asset", f.Id, f.BranchId, f.ClientId,
                    new Dictionary<string, string> { ["purpose"] = f.Purpose }, f.UploaderId));
                await db.SaveChangesAsync(ct);
            }, ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            log.LogInformation("Arquivo já processado por outro worker");
        }
    }

    private async Task TryDeleteAsync(string bucket, string key, CancellationToken ct)
    {
        try
        {
            await storage.DeleteAsync(bucket, key, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning("Falha ao remover objeto da quarentena: {Error}", ex.GetType().Name);
        }
    }
}
