using System.Security.Cryptography;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Notificacoes.Files;

/// <summary>Dono de arquivo declarado por módulo (proof, incident...): confere existência, versão e escopo.</summary>
public interface IFileOwnerResolver
{
    string OwnerType { get; }
    /// <summary>Retorna filial/cliente do dono quando visível e vinculável pelo ator corrente; null caso contrário.</summary>
    Task<(Guid? BranchId, Guid? ClientId)?> ResolveAsync(Guid ownerId, string purpose, CancellationToken ct);
}

/// <summary>
/// Upload em quarentena, metadados e download autenticado por streaming (RN-23-03). Leitura de arquivo sem dono é
/// restrita ao autor e ao contexto; com dono, exige a capacidade da finalidade. RLS aplica tenant/filial/cliente.
/// </summary>
public sealed class FileService(
    AppDbContext db, RequestContext rc, ObjectStorage storage, Idempotency idempotency, AuditWriter audit,
    IEnumerable<IFileOwnerResolver> owners, TimeProvider clock)
{
    private static readonly HashSet<string> FormFields = ["file", "purpose", "branchId", "clientId", "ownerType", "ownerId"];

    public sealed record Upload(FileView View, bool Replayed);

    /// <summary>EP-23-13: valida, grava em quarentena e registra metadado pendente (202).</summary>
    public async Task<Upload> UploadAsync(HttpRequest req, CancellationToken ct)
    {
        if (!req.HasFormContentType) throw FileInspector.Unsupported("Envie o arquivo como multipart/form-data.");
        IFormCollection form;
        try
        {
            form = await req.ReadFormAsync(new FormOptions { MultipartBodyLengthLimit = FileInspector.MaxUpload, ValueCountLimit = 16 }, ct);
        }
        catch (InvalidDataException)
        {
            throw FileInspector.TooLarge(FileInspector.MaxUpload);
        }

        var unknown = form.Keys.Concat(form.Files.Select(f => f.Name)).Where(k => !FormFields.Contains(k)).Distinct().ToList();
        if (unknown.Count > 0)
            throw Errors.Invalid("Campo não suportado.", [.. unknown.Select(k => new FieldError("/" + k, "desconhecido", "Campo não suportado."))]);
        if (form.Files.Count != 1 || form.Files[0].Name != "file")
            throw Errors.Field("/file", "obrigatorio", "Envie exatamente um arquivo no campo file.");
        var file = form.Files[0];

        var purposeKey = Single(form, "purpose");
        if (purposeKey is null || !FilePurposes.Admin.TryGetValue(purposeKey, out var purpose))
            throw Errors.Field("/purpose", "invalido", "Finalidade inválida.");
        var branchId = OptionalGuid(form, "branchId");
        var clientId = OptionalGuid(form, "clientId");
        var ownerType = Single(form, "ownerType");
        var ownerId = OptionalGuid(form, "ownerId");
        if ((ownerType is null) != (ownerId is null))
            throw Errors.Field("/ownerId", "invalido", "Informe ownerType e ownerId juntos.");

        if (ownerType is not null)
        {
            var resolver = owners.FirstOrDefault(o => o.OwnerType == ownerType)
                           ?? throw Errors.Field("/ownerType", "invalido", "Tipo de dono não suportado.");
            var scope = await resolver.ResolveAsync(ownerId!.Value, purpose.Key, ct) ?? throw Errors.NotFound();
            branchId ??= scope.BranchId;
            clientId ??= scope.ClientId;
            if (branchId != scope.BranchId || clientId != scope.ClientId)
                throw Errors.Field("/branchId", "invalido", "Filial e cliente devem ser os do registro dono.");
        }

        if (branchId is { } b)
        {
            if (!rc.BranchInScope(b)) throw Errors.NotFound();
        }
        else if (!(rc.AllBranches && rc.SelectedBranchId is null))
        {
            if (rc.BranchIds.Count != 1) throw Errors.Field("/branchId", "obrigatorio", "Informe a filial do arquivo.");
            branchId = rc.BranchIds[0];
        }
        if (clientId is { } c && !await db.Clients.AnyAsync(x => x.TenantId == rc.TenantId && x.Id == c, ct))
            throw Errors.NotFound();

        if (file.Length > FileInspector.MaxUpload) throw FileInspector.TooLarge(FileInspector.MaxUpload);
        await using var tmp = TempFiles.Create();
        string sha;
        await using (var src = file.OpenReadStream())
            sha = await CopyBoundedAsync(src, tmp, FileInspector.MaxUpload, ct);
        var spec = FileInspector.Inspect(tmp, file.FileName ?? "", file.ContentType, purpose.Kinds);
        var safeName = FileInspector.SafeName(file.FileName ?? "", spec);

        var canonical = new { purpose = purpose.Key, branchId, clientId, ownerType, ownerId, sha, size = tmp.Length, safeName };
        var (result, replayed) = await idempotency.RunAsync("notificacoes.upload", canonical, async () =>
        {
            var id = Guid.CreateVersion7();
            var now = clock.GetUtcNow();
            var tenant = rc.RequireTenant();
            var key = storage.KeyFor(tenant, id, now);
            await storage.PutAsync(storage.Quarantine, key, tmp, spec.Mime, ct);
            var asset = new FileAsset
            {
                Id = id, TenantId = tenant, BranchId = branchId, ClientId = clientId, UploaderId = rc.RequireMembership(),
                Purpose = purpose.Key, OwnerType = ownerType, OwnerId = ownerId, ObjectKey = key, Sha256 = sha,
                SizeBytes = tmp.Length, Mime = spec.Mime, SafeName = safeName, State = "quarantined",
                CorrelationId = rc.CorrelationId,
            };
            db.Files.Add(asset);
            audit.Record("file.upload", "file_asset", id,
                [new FieldChange("purpose", null, purpose.Key), new FieldChange("mime", null, spec.Mime),
                 new FieldChange("sizeBytes", null, tmp.Length.ToString())],
                branchId: branchId, clientId: clientId);
            await db.SaveChangesAsync(ct);
            return new Idempotency.Replay(id.ToString(), 202);
        }, ct);

        var fileId = Guid.Parse(result.ResultRef!);
        var stored = await Readable().AsNoTracking().SingleOrDefaultAsync(f => f.Id == fileId, ct) ?? throw Errors.NotFound();
        return new Upload(View(stored), replayed);
    }

    /// <summary>Arquivos legíveis pelo ator corrente (RLS cuida de tenant/filial/cliente).</summary>
    private IQueryable<FileAsset> Readable()
    {
        var tenant = rc.RequireTenant();
        var me = rc.RequireMembership();
        var purposes = FilePurposes.Admin.Values.Where(p => rc.Has(p.ReadCapability)).Select(p => p.Key).ToList();
        return db.Files.Where(f => f.TenantId == tenant && f.Purpose != FilePurposes.JobResult &&
                                   (f.UploaderId == me || (f.OwnerId != null && purposes.Contains(f.Purpose))));
    }

    /// <summary>EP-23-14.</summary>
    public async Task<FileAsset> GetAsync(Guid id, CancellationToken ct) =>
        await Readable().AsNoTracking().SingleOrDefaultAsync(f => f.Id == id, ct) ?? throw Errors.NotFound();

    /// <summary>EP-23-15: somente limpo; quarentena → 409, expirado → 410. Download auditado.</summary>
    public async Task<FileAsset> AuthorizeDownloadAsync(Guid id, CancellationToken ct)
    {
        var f = await GetAsync(id, ct);
        EnsureServable(f);
        audit.Record("file.download", "file_asset", f.Id, branchId: f.BranchId, clientId: f.ClientId);
        await db.SaveChangesAsync(ct);
        return f;
    }

    public static void EnsureServable(FileAsset f)
    {
        switch (f.State)
        {
            case "clean": return;
            case "quarantined": throw new ProblemException(409, "ARQUIVO_PENDENTE", "O arquivo ainda está em verificação.");
            case "expired": throw Errors.Expired("O arquivo expirou.");
            case "rejected": throw Errors.State("O arquivo foi rejeitado na verificação de segurança.");
            default: throw Errors.NotFound();
        }
    }

    /// <summary>Abre o objeto limpo para streaming (bucket conforme a finalidade).</summary>
    public async Task<Stream> OpenAsync(FileAsset f, HttpResponse res, CancellationToken ct)
    {
        var bucket = f.Purpose == FilePurposes.JobResult ? storage.Artifacts : storage.Files;
        var obj = await storage.OpenAsync(bucket, f.ObjectKey, ct);
        res.RegisterForDispose(obj);
        return obj.ResponseStream;
    }

    /// <summary>
    /// Vinculação pelo módulo dono: só arquivo limpo, do próprio autor e ainda sem dono (temporário), com conferência
    /// de versão. Retorna o arquivo vinculado.
    /// </summary>
    public async Task<FileAsset> LinkAsync(Guid fileId, long expectedVersion, string ownerType, Guid ownerId, CancellationToken ct)
    {
        var me = rc.RequireMembership();
        var tenant = rc.RequireTenant();
        var f = await db.Files.SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == fileId && x.UploaderId == me, ct)
                ?? throw Errors.NotFound();
        if (f.Version != expectedVersion) throw Errors.StaleVersion(f.Version);
        if (f.OwnerId is not null && (f.OwnerType != ownerType || f.OwnerId != ownerId))
            throw Errors.State("O arquivo já está vinculado a outro registro.");
        EnsureServable(f);
        f.OwnerType = ownerType;
        f.OwnerId = ownerId;
        audit.Record("file.link", "file_asset", f.Id, [new FieldChange("owner", null, $"{ownerType}:{ownerId}")],
            branchId: f.BranchId, clientId: f.ClientId);
        await db.SaveChangesAsync(ct);
        return f;
    }

    /// <summary>Resultado de job: bucket de artefatos, arquivo limpo (gerado pelo servidor), dono = job.</summary>
    public async Task<Guid> StoreJobResultAsync(JobContext ctx, JobRunner.Requester requester, Stream content, string fileName,
        string mime, CancellationToken ct)
    {
        await using var tmp = TempFiles.Create();
        var sha = await CopyBoundedAsync(content, tmp, long.MaxValue, ct);
        var id = Guid.CreateVersion7();
        var key = storage.KeyFor(ctx.TenantId, id, clock.GetUtcNow());
        await storage.PutAsync(storage.Artifacts, key, tmp, mime, ct);
        var ext = Path.GetExtension(fileName).TrimStart('.');
        var spec = new FileInspector.Spec(FileKind.Csv, mime, ext.Length is > 0 and <= 10 ? ext : "bin", long.MaxValue, []);
        var size = tmp.Length;
        await ctx.InRequesterScopeAsync<bool>(async (sdb, _) =>
        {
            sdb.Files.Add(new FileAsset
            {
                Id = id, TenantId = ctx.TenantId, BranchId = ctx.BranchId, ClientId = ctx.ClientId,
                UploaderId = requester.Grant.MembershipId, Purpose = FilePurposes.JobResult, OwnerType = "job", OwnerId = ctx.JobId,
                ObjectKey = key, Sha256 = sha, SizeBytes = size, Mime = mime, SafeName = FileInspector.SafeName(fileName, spec),
                State = "clean", CorrelationId = ctx.CorrelationId,
            });
            await sdb.SaveChangesAsync(ct);
            return true;
        }, ct);
        return id;
    }

    public static FileView View(FileAsset f) => new(f.Id, f.Version, f.CreatedAt, f.UpdatedAt, f.Purpose, f.Sha256, f.SizeBytes, f.Mime,
        f.SafeName, f.State, f.ExpiresAt);

    /// <summary>Copia com limite rígido (413) calculando SHA-256.</summary>
    public static async Task<string> CopyBoundedAsync(Stream src, Stream dst, long max, CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buf = new byte[81920];
        long total = 0;
        int n;
        while ((n = await src.ReadAsync(buf, ct)) > 0)
        {
            total += n;
            if (total > max) throw FileInspector.TooLarge(max);
            hash.AppendData(buf, 0, n);
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
        }
        await dst.FlushAsync(ct);
        dst.Position = 0;
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static string? Single(IFormCollection form, string key)
    {
        if (!form.TryGetValue(key, out var v) || v.Count == 0) return null;
        if (v.Count > 1) throw Errors.Field("/" + key, "invalido", "Informe um único valor.");
        var s = v[0]?.Trim();
        if (string.IsNullOrEmpty(s)) return null;
        if (s.Length > 60) throw Errors.Field("/" + key, "invalido", "Valor muito longo.");
        return s;
    }

    private static Guid? OptionalGuid(IFormCollection form, string key)
    {
        var s = Single(form, key);
        if (s is null) return null;
        return Guid.TryParse(s, out var g) ? g : throw Errors.Field("/" + key, "invalido", "Identificador inválido.");
    }
}
