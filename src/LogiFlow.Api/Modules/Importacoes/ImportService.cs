using System.Linq.Expressions;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Notificacoes;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Operacao;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Importacoes;

/// <summary>
/// M08 · comandos e consultas dos dois portais (EP-08-01 a EP-08-14). Envio: arquivo inspecionado (assinatura, MIME,
/// limites, bomba de descompressão), cabeçalho e quantidade de linhas conferidos na hora, objeto gravado em quarentena
/// (varredura ClamAV do M23) e validação enfileirada no M23. Confirmação e retentativa enfileiram a aplicação.
/// </summary>
public sealed class ImportService(
    AppDbContext db, RequestContext rc, ObjectStorage storage, Idempotency idempotency, AuditWriter audit, JobService jobs,
    IClientCatalog clients, ShipmentService shipments, TimeProvider clock)
{
    public const string FilePurpose = "import";
    public const string OwnerType = "import_batch";
    private static readonly HashSet<string> AdminFields = ["file", "kind", "clientId", "branchId"];
    private static readonly HashSet<string> ClientFields = ["file", "kind"];
    private static readonly IReadOnlySet<FileKind> Allowed = new HashSet<FileKind> { FileKind.Csv, FileKind.Xlsx };

    private bool ClientPortal => rc.Portal == "client";
    private Guid Tenant => rc.RequireTenant();

    // ================================================================== EP-08-03 / EP-08-10 · modelo

    public static (byte[] Content, string Mime, string Name) Template(string? kind, string? format)
    {
        if (kind is null || !ImportKinds.All.Contains(kind)) throw Errors.Field("/kind", "invalido", "Use shipments ou pickups.");
        return format switch
        {
            "csv" => (ImportTemplates.Csv(kind), "text/csv; charset=utf-8", ImportTemplates.FileName(kind, "csv")),
            "xlsx" => (ImportTemplates.Xlsx(kind), FileInspector.Specs[FileKind.Xlsx].Mime, ImportTemplates.FileName(kind, "xlsx")),
            _ => throw Errors.Field("/format", "invalido", "Use csv ou xlsx."),
        };
    }

    // ================================================================== EP-08-04 / EP-08-11 · envio

    public async Task<ImportJobRef> StartAsync(HttpRequest req, CancellationToken ct)
    {
        // Chave de idempotência verificada antes de processar o upload (evita trabalho perdido).
        if (string.IsNullOrWhiteSpace(req.Headers[Idempotency.Header].ToString()))
            throw Errors.PreconditionRequired("Informe o cabeçalho Idempotency-Key.");
        if (!req.HasFormContentType) throw FileInspector.Unsupported("Envie o arquivo como multipart/form-data.");
        IFormCollection form;
        try
        {
            form = await req.ReadFormAsync(new FormOptions { MultipartBodyLengthLimit = FileInspector.MaxUpload, ValueCountLimit = 8 }, ct);
        }
        catch (InvalidDataException)
        {
            throw FileInspector.TooLarge(FileInspector.MaxUpload);
        }
        var allowed = ClientPortal ? ClientFields : AdminFields;
        var unknown = form.Keys.Concat(form.Files.Select(f => f.Name)).Where(k => !allowed.Contains(k)).Distinct().ToList();
        if (unknown.Count > 0)
            throw Errors.Invalid("Campo não suportado.", [.. unknown.Select(k => new FieldError("/" + k, "desconhecido", "Campo não suportado."))]);
        if (form.Files.Count != 1 || form.Files[0].Name != "file")
            throw Errors.Field("/file", "obrigatorio", "Envie exatamente um arquivo no campo file.");
        var file = form.Files[0];
        var kind = Single(form, "kind");
        if (kind is null || !ImportKinds.All.Contains(kind)) throw Errors.Field("/kind", "invalido", "Use shipments ou pickups.");

        Guid clientId, branchId;
        if (ClientPortal)
        {
            clientId = rc.RequireClient();
            branchId = await shipments.ClientBranchAsync(ct); // D14: filial padrão ativa inferida no servidor.
        }
        else
        {
            clientId = OptionalGuid(form, "clientId") ?? throw Errors.Field("/clientId", "obrigatorio", "Selecione o cliente.");
            branchId = OptionalGuid(form, "branchId") ?? throw Errors.Field("/branchId", "obrigatorio", "Selecione a filial.");
            if (!rc.BranchInScope(branchId)) throw Errors.NotFound();
            if (await clients.FindAsync(clientId, ct) is null) throw Errors.Field("/clientId", "inexistente", "Cliente inexistente.");
            if (!await clients.CanOrderAsync(clientId, branchId, ct))
                throw new ProblemException(422, "REGRA_VIOLADA", "O cliente não pode contratar nesta filial.",
                    [new FieldError("/branchId", "sem-vinculo", "Cliente inativo, filial inativa ou cliente sem associação com a filial.")]);
        }

        var max = FileInspector.Specs[FileKind.Csv].MaxBytes;
        if (file.Length > max) throw FileInspector.TooLarge(max);
        await using var tmp = TempFiles.Create();
        string sha;
        await using (var src = file.OpenReadStream())
            sha = await FileService.CopyBoundedAsync(src, tmp, max, ct);
        var spec = FileInspector.Inspect(tmp, file.FileName ?? "", file.ContentType, Allowed);
        var format = spec.Kind == FileKind.Xlsx ? "xlsx" : "csv";
        var rows = Precheck(tmp, format, kind);
        var safeName = FileInspector.SafeName(file.FileName ?? "", spec);

        var portal = rc.Portal!;
        var canonical = new { portal, kind, clientId, branchId, sha, size = tmp.Length, safeName };
        var (result, _) = await idempotency.RunAsync(ClientPortal ? "importacoes.start-client" : "importacoes.start", canonical, async () =>
        {
            var now = clock.GetUtcNow();
            var tenant = Tenant;
            var batchId = Guid.CreateVersion7();
            var fileId = Guid.CreateVersion7();
            var key = storage.KeyFor(tenant, fileId, now);
            tmp.Position = 0;
            await storage.PutAsync(storage.Quarantine, key, tmp, spec.Mime, ct);
            db.Files.Add(new FileAsset
            {
                Id = fileId, TenantId = tenant, BranchId = branchId, ClientId = clientId, UploaderId = rc.RequireMembership(), Purpose = FilePurpose,
                OwnerType = OwnerType, OwnerId = batchId, ObjectKey = key, Sha256 = sha, SizeBytes = tmp.Length, Mime = spec.Mime, SafeName = safeName,
                State = "quarantined", CorrelationId = rc.CorrelationId,
            });
            await db.SaveChangesAsync(ct);
            var batch = new ImportBatch
            {
                Id = batchId, TenantId = tenant, BranchId = branchId, ClientId = clientId, ActorId = rc.RequireMembership(), FileId = fileId, Kind = kind,
                Format = format, Channel = portal == "client" ? "client" : "admin", TemplateVersion = ImportTemplates.Version,
                Status = ImportStatuses.Received, Total = rows,
            };
            db.ImportBatches.Add(batch);
            audit.Record("file.upload", "file_asset", fileId,
                [new FieldChange("purpose", null, FilePurpose), new FieldChange("mime", null, spec.Mime), new FieldChange("sizeBytes", null, tmp.Length.ToString())],
                branchId: branchId, clientId: clientId);
            audit.Record(ClientPortal ? "importacoes.start-client" : "importacoes.start", "import_batch", batchId,
                [new FieldChange("kind", null, kind), new FieldChange("format", null, format), new FieldChange("rows", null, rows.ToString())],
                branchId: branchId, clientId: clientId);
            await db.SaveChangesAsync(ct);
            var job = await jobs.EnqueueAsync(ImportValidateJob.KindName, new ImportJobPayload(batchId), branchId, clientId, batchId, rows, ct);
            batch.JobId = job.Id;
            await db.SaveChangesAsync(ct);
            return new Idempotency.Replay(batchId.ToString(), 202);
        }, ct);
        return await RefAsync(Guid.Parse(result.ResultRef!), ct);
    }

    /// <summary>Conferência síncrona do modelo (cabeçalho exato, 1–10 mil linhas) antes de aceitar o arquivo.</summary>
    public static int Precheck(Stream content, string format, string kind)
    {
        try
        {
            using var sheet = SheetReader.Open(content, format, kind);
            var header = ImportRules.CheckHeader(sheet.Header, kind);
            if (header.Count > 0)
                throw new ProblemException(400, "MODELO_INVALIDO",
                    $"O cabeçalho não corresponde ao modelo {ImportTemplates.Version}. Baixe o modelo atual e reenvie.",
                    [.. header.Select(e => new FieldError(e.Field, e.Code, e.Message, e.Line))]);
            var count = 0;
            foreach (var _ in sheet.Rows())
                if (++count > ImportTemplates.MaxRows)
                    throw new ProblemException(413, "LOTE_GRANDE", $"Envie até {ImportTemplates.MaxRows} linhas por arquivo.");
            if (count == 0) throw Errors.Field("/file", "vazio", "O arquivo não tem linhas de dados.");
            return count;
        }
        catch (SheetFormatException e)
        {
            throw new ProblemException(e.Status, e.Code, e.Message, [new FieldError(e.Field, e.FieldCode, e.Message, e.Line)]);
        }
        finally
        {
            content.Position = 0;
        }
    }

    // ================================================================== consultas

    private IQueryable<ImportBatch> Batches()
    {
        var tenant = Tenant;
        var q = db.ImportBatches.Where(b => b.TenantId == tenant);
        if (ClientPortal)
        {
            var client = rc.RequireClient();
            q = q.Where(b => b.ClientId == client && b.Channel == "client");
        }
        return q;
    }

    private async Task<ImportBatch> LoadAsync(Guid id, bool track, CancellationToken ct)
    {
        var q = track ? Batches() : Batches().AsNoTracking();
        return await q.SingleOrDefaultAsync(b => b.Id == id, ct) ?? throw Errors.NotFound();
    }

    private static readonly Dictionary<string, Expression<Func<ImportBatch, object>>> Sort = new()
    {
        ["createdAt"] = b => b.CreatedAt, ["status"] = b => b.Status, ["kind"] = b => b.Kind, ["total"] = b => b.Total,
    };

    private static readonly Dictionary<string, Expression<Func<ImportRow, object>>> RowSort = new()
    {
        ["line"] = r => r.Line, ["result"] = r => r.Result, ["groupKey"] = r => r.GroupKey,
    };

    private IQueryable<ImportBatch> Filtered(PageQuery page, Guid? branchId, Guid? clientId, string? kind, string? status, DateTimeOffset? from,
        DateTimeOffset? to)
    {
        var search = page.Validate(Sort.Keys);
        if (kind is not null && !ImportKinds.All.Contains(kind)) throw Errors.Field("/kind", "invalido", "Use shipments ou pickups.");
        if (status is not null && !ImportStatuses.All.Contains(status)) throw Errors.Field("/status", "invalido", "Status desconhecido.");
        var q = Batches().AsNoTracking();
        if (branchId is { } b) q = q.Where(x => x.BranchId == b);
        if (clientId is { } c) q = q.Where(x => x.ClientId == c);
        if (kind is not null) q = q.Where(x => x.Kind == kind);
        if (status is not null) q = q.Where(x => x.Status == status);
        if (from is { } f) q = q.Where(x => x.CreatedAt >= f);
        if (to is { } t) q = q.Where(x => x.CreatedAt < t);
        if (search is not null)
        {
            var tenant = Tenant;
            var like = "%" + search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            q = q.Where(x => db.Files.Any(f => f.TenantId == tenant && f.Id == x.FileId && EF.Functions.ILike(f.SafeName, like)));
        }
        return q;
    }

    private sealed record Row(ImportBatch B, string FileName, string? ActorName, string? ClientName, string? BranchName);

    private IQueryable<Row> Project(IQueryable<ImportBatch> q, bool names)
    {
        var tenant = Tenant;
        return q.Select(b => new Row(b,
            db.Files.Where(f => f.TenantId == tenant && f.Id == b.FileId).Select(f => f.SafeName).FirstOrDefault() ?? "",
            names ? db.Memberships.Where(m => m.TenantId == tenant && m.Id == b.ActorId)
                .Join(db.Accounts, m => m.AccountId, a => a.Id, (m, a) => a.Name).FirstOrDefault() : null,
            names ? db.Clients.Where(c => c.TenantId == tenant && c.Id == b.ClientId).Select(c => c.Name).FirstOrDefault() : null,
            names ? db.Branches.Where(x => x.TenantId == tenant && x.Id == b.BranchId).Select(x => x.Name).FirstOrDefault() : null));
    }

    private static ImportView View(Row r) => new(r.B.Id, r.B.Version, r.B.CreatedAt, r.B.UpdatedAt, r.B.BranchId, r.B.ClientId, r.B.Kind, r.B.Status,
        r.B.Mode, r.B.Total, r.B.Valid, r.B.Applied, r.B.Failed, r.B.FailureCode, r.B.Format, r.FileName, r.B.TemplateVersion, r.B.Channel, r.B.JobId,
        r.B.ConfirmedAt, r.B.FinishedAt, r.B.ActorId, r.ActorName, r.ClientName, r.BranchName);

    private static ClientImportView ClientView(Row r) => new(r.B.Id, r.B.Version, r.B.CreatedAt, r.B.UpdatedAt, r.B.Kind, r.B.Status, r.B.Mode,
        r.B.Total, r.B.Valid, r.B.Applied, r.B.Failed, ImportSanitizer.Code(r.B.FailureCode), r.B.Format, r.FileName, r.B.TemplateVersion, r.B.JobId,
        r.B.ConfirmedAt, r.B.FinishedAt);

    private async Task<Page<Row>> PageAsync(IQueryable<ImportBatch> q, PageQuery page, bool names, CancellationToken ct)
    {
        var total = await q.LongCountAsync(ct);
        var sort = page.Sort ?? "-createdAt";
        var key = Sort[sort.TrimStart('-')];
        var ordered = (sort.StartsWith('-') ? q.OrderByDescending(key) : q.OrderBy(key)).ThenBy(b => b.Id);
        var items = await Project(ordered.Skip((page.EffectivePage - 1) * page.EffectiveSize).Take(page.EffectiveSize), names).ToListAsync(ct);
        return new Page<Row>(items, page.EffectivePage, page.EffectiveSize, total);
    }

    /// <summary>EP-08-01.</summary>
    public async Task<Page<ImportView>> ListAsync(PageQuery page, Guid? branchId, Guid? clientId, string? kind, string? status, DateTimeOffset? from,
        DateTimeOffset? to, CancellationToken ct)
    {
        var r = await PageAsync(Filtered(page, branchId, clientId, kind, status, from, to), page, true, ct);
        return new Page<ImportView>(r.Items.Select(View).ToList(), r.PageNumber, r.PageSize, r.Total);
    }

    /// <summary>EP-08-08.</summary>
    public async Task<Page<ClientImportView>> ListClientAsync(PageQuery page, string? kind, string? status, DateTimeOffset? from, DateTimeOffset? to,
        CancellationToken ct)
    {
        var r = await PageAsync(Filtered(page, null, null, kind, status, from, to), page, false, ct);
        return new Page<ClientImportView>(r.Items.Select(ClientView).ToList(), r.PageNumber, r.PageSize, r.Total);
    }

    private async Task<Row> RowAsync(Guid id, CancellationToken ct) =>
        await Project(Batches().AsNoTracking().Where(b => b.Id == id), !ClientPortal).SingleOrDefaultAsync(ct) ?? throw Errors.NotFound();

    public async Task<ImportView> ViewAsync(Guid id, CancellationToken ct) => View(await RowAsync(id, ct));

    public async Task<ClientImportView> ClientViewAsync(Guid id, CancellationToken ct) => ClientView(await RowAsync(id, ct));

    private async Task<(Page<ImportRowView> Rows, ImportCounts Counts, bool Retryable)> RowsAsync(Guid batchId, PageQuery page, string? result,
        CancellationToken ct)
    {
        var search = page.Validate(RowSort.Keys);
        if (result is not null && !RowResults.All.Contains(result)) throw Errors.Field("/result", "invalido", "Resultado desconhecido.");
        var tenant = Tenant;
        var all = db.ImportRows.AsNoTracking().Where(r => r.TenantId == tenant && r.BatchId == batchId);
        var counts = await all.GroupBy(r => r.Result).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        int N(string k) => counts.Where(c => c.Key == k).Sum(c => c.N);
        var retryable = await all.AnyAsync(r => r.Result == RowResults.Failed && r.FailureCode == ImportRules.TransientCode, ct);
        var q = all;
        if (result is not null) q = q.Where(r => r.Result == result);
        if (search is not null)
        {
            var norm = OperacaoRules.NormalizeRef(search);
            q = q.Where(r => r.GroupKey.Contains(norm));
        }
        var p = await q.ToPageAsync(page, RowSort, r => r.Id, r => r, defaultSort: "line", ct: ct);
        var client = ClientPortal;
        var items = p.Items.Select(r => new ImportRowView(r.Line, r.GroupKey, r.Reference, r.VolumeIndex, ImportRules.ReadErrors(r.ErrorsJson), r.Result,
            client ? ImportSanitizer.Code(r.FailureCode) : r.FailureCode, r.CreatedId)).ToList();
        return (new Page<ImportRowView>(items, p.PageNumber, p.PageSize, p.Total),
            new ImportCounts(N(RowResults.Valid), N(RowResults.Invalid), N(RowResults.Applied), N(RowResults.Skipped), N(RowResults.Failed)), retryable);
    }

    /// <summary>EP-08-02.</summary>
    public async Task<ImportDetail> DetailAsync(Guid id, PageQuery page, string? result, CancellationToken ct)
    {
        var view = await ViewAsync(id, ct);
        var (rows, counts, retryable) = await RowsAsync(id, page, result, ct);
        return ImportDetail.Of(view, rows, counts, retryable || TransientBatch(view.Status, view.FailureCode));
    }

    /// <summary>EP-08-09.</summary>
    public async Task<ClientImportDetail> ClientDetailAsync(Guid id, PageQuery page, string? result, CancellationToken ct)
    {
        var raw = await RowAsync(id, ct);
        var view = ClientView(raw);
        var (rows, counts, retryable) = await RowsAsync(id, page, result, ct);
        return ClientImportDetail.Of(view, rows, counts, retryable || TransientBatch(raw.B.Status, raw.B.FailureCode));
    }

    private static bool TransientBatch(string status, string? code) =>
        status == ImportStatuses.Failed && code is ImportRules.TransientCode or "ARQUIVO_PENDENTE";

    /// <summary>EP-08-05 / EP-08-12 · CSV de erros por campo (linhas inválidas, recusadas e com falha).</summary>
    public async Task<(byte[] Content, string Name)> ErrorsCsvAsync(Guid id, CancellationToken ct)
    {
        var batch = await LoadAsync(id, false, ct);
        var tenant = Tenant;
        using var ms = new MemoryStream();
        await using (var w = new StreamWriter(ms, ImportRules.Utf8Bom, 65536, leaveOpen: true))
        {
            await w.WriteAsync(ImportRules.CsvLine(["linha", "referencia", "volume", "campo", "valor", "codigo", "mensagem"]));
            var lastLine = 0;
            while (true)
            {
                var chunk = await db.ImportRows.AsNoTracking()
                    .Where(r => r.TenantId == tenant && r.BatchId == id && r.Line > lastLine && r.ErrorsJson != "[]")
                    .OrderBy(r => r.Line).Take(500).Select(r => new { r.Line, r.Reference, r.VolumeIndex, r.ErrorsJson, r.FailureCode }).ToListAsync(ct);
                if (chunk.Count == 0) break;
                foreach (var r in chunk)
                    foreach (var e in ImportRules.ReadErrors(r.ErrorsJson))
                        await w.WriteAsync(ImportRules.CsvLine([(e.Line ?? r.Line).ToString(), r.Reference, r.VolumeIndex?.ToString(), e.Field.TrimStart('/'),
                            e.Value, e.Code, e.Message]));
                lastLine = chunk[^1].Line;
            }
        }
        audit.Record(ClientPortal ? "importacoes.errors-client" : "importacoes.errors", "import_batch", batch.Id, branchId: batch.BranchId,
            clientId: batch.ClientId);
        await db.SaveChangesAsync(ct);
        return (ms.ToArray(), $"erros-importacao-{batch.CreatedAt:yyyyMMdd-HHmm}.csv");
    }

    // ================================================================== confirmação e retentativa

    /// <summary>EP-08-06 / EP-08-13 · congela o lote e enfileira a aplicação dos grupos válidos.</summary>
    public async Task<ImportJobRef> ConfirmAsync(Guid id, long version, ImportConfirmInput input, CancellationToken ct)
    {
        var mode = input.Mode?.Trim();
        if (mode is not ("all-valid" or "only-valid")) throw Errors.Field("/mode", "invalido", "Use all-valid ou only-valid.");
        var action = ClientPortal ? "importacoes.apply-client" : "importacoes.apply";
        await idempotency.RunAsync(action, new { id, version, mode }, async () =>
        {
            var b = await LoadAsync(id, true, ct);
            await LockAsync(b.Id, ct);
            await db.Entry(b).ReloadAsync(ct);
            if (b.Version != version) throw Errors.StaleVersion(b.Version);
            if (b.Status != ImportStatuses.Ready) throw Errors.State("O lote não está pronto para aplicação.");
            if (mode == "all-valid" && b.Valid != b.Total)
                throw Errors.State("Há linhas com erro. Aplique somente as válidas ou corrija o arquivo e envie de novo.");
            if (b.Valid == 0) throw Errors.State("Não há linhas válidas para aplicar.");
            var tenant = Tenant;
            if (mode == "only-valid")
                await db.ImportRows.Where(r => r.TenantId == tenant && r.BatchId == b.Id && r.Result == RowResults.Invalid)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.Result, RowResults.Skipped), ct);
            b.Mode = mode;
            b.Status = ImportStatuses.Applying;
            b.ConfirmedAt = clock.GetUtcNow();
            audit.Record(action, "import_batch", b.Id, [new FieldChange("status", ImportStatuses.Ready, ImportStatuses.Applying), new FieldChange("mode", null, mode)],
                branchId: b.BranchId, clientId: b.ClientId);
            await db.SaveChangesAsync(ct);
            var groups = await db.ImportRows.Where(r => r.TenantId == tenant && r.BatchId == b.Id && r.Result == RowResults.Valid)
                .Select(r => r.GroupKey).Distinct().CountAsync(ct);
            var job = await jobs.EnqueueAsync(ImportApplyJob.KindName, new ImportJobPayload(b.Id), b.BranchId, b.ClientId, b.Id, groups, ct);
            b.JobId = job.Id;
            await db.SaveChangesAsync(ct);
            return new Idempotency.Replay(b.Id.ToString(), 202);
        }, ct);
        return await RefAsync(id, ct);
    }

    /// <summary>
    /// EP-08-07 / EP-08-14 · somente falhas transitórias: linhas com ERRO_TRANSITORIO voltam a válidas e a aplicação é
    /// reenfileirada; validação interrompida por falha transitória é refeita. Erro de dados exige nova importação.
    /// </summary>
    public async Task<ImportJobRef> RetryAsync(Guid id, long version, CancellationToken ct)
    {
        var action = ClientPortal ? "importacoes.retry-client" : "importacoes.retry";
        await idempotency.RunAsync(action, new { id, version }, async () =>
        {
            var b = await LoadAsync(id, true, ct);
            await LockAsync(b.Id, ct);
            await db.Entry(b).ReloadAsync(ct);
            if (b.Version != version) throw Errors.StaleVersion(b.Version);
            var tenant = Tenant;
            var before = b.Status;
            JobRef job;
            if (b.Status == ImportStatuses.Failed && b.ValidatedAt is null && b.FailureCode is ImportRules.TransientCode or "ARQUIVO_PENDENTE")
            {
                b.Status = ImportStatuses.Received;
                b.FailureCode = null;
                await db.SaveChangesAsync(ct);
                job = await jobs.EnqueueAsync(ImportValidateJob.KindName, new ImportJobPayload(b.Id), b.BranchId, b.ClientId, b.Id, b.Total, ct);
            }
            else
            {
                if (b.Status is not (ImportStatuses.Partial or ImportStatuses.Failed))
                    throw Errors.State("Só é possível retentar lotes concluídos parcialmente ou com falha.");
                var reset = await db.ImportRows
                    .Where(r => r.TenantId == tenant && r.BatchId == b.Id && r.Result == RowResults.Failed && r.FailureCode == ImportRules.TransientCode)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.Result, RowResults.Valid).SetProperty(r => r.FailureCode, (string?)null)
                        .SetProperty(r => r.ErrorsJson, "[]"), ct);
                if (reset == 0) throw Errors.State("Não há falhas transitórias para retentar. Erros de dados exigem nova importação.");
                b.Status = ImportStatuses.Applying;
                b.FailureCode = null;
                b.FinishedAt = null;
                await db.SaveChangesAsync(ct);
                var groups = await db.ImportRows.Where(r => r.TenantId == tenant && r.BatchId == b.Id && r.Result == RowResults.Valid)
                    .Select(r => r.GroupKey).Distinct().CountAsync(ct);
                job = await jobs.EnqueueAsync(ImportApplyJob.KindName, new ImportJobPayload(b.Id), b.BranchId, b.ClientId, b.Id, groups, ct);
            }
            b.JobId = job.Id;
            audit.Record(action, "import_batch", b.Id, [new FieldChange("status", before, b.Status)], branchId: b.BranchId, clientId: b.ClientId);
            await db.SaveChangesAsync(ct);
            return new Idempotency.Replay(b.Id.ToString(), 202);
        }, ct);
        return await RefAsync(id, ct);
    }

    private Task LockAsync(Guid batchId, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({Tenant + ":import:" + batchId}, 0))", ct);

    private async Task<ImportJobRef> RefAsync(Guid batchId, CancellationToken ct)
    {
        var tenant = Tenant;
        var b = await Batches().AsNoTracking().Where(x => x.Id == batchId).Select(x => new { x.Id, x.JobId }).SingleOrDefaultAsync(ct)
                ?? throw Errors.NotFound();
        var status = b.JobId is { } j
            ? await db.Jobs.AsNoTracking().Where(x => x.TenantId == tenant && x.Id == j).Select(x => x.Status).SingleOrDefaultAsync(ct) ?? "queued"
            : "queued";
        return new ImportJobRef(b.JobId ?? b.Id, status, b.Id);
    }

    private static string? Single(IFormCollection form, string key)
    {
        if (!form.TryGetValue(key, out var v) || v.Count == 0) return null;
        if (v.Count > 1) throw Errors.Field("/" + key, "invalido", "Informe um único valor.");
        var s = v[0]?.Trim();
        return string.IsNullOrEmpty(s) ? null : s.Length > 60 ? throw Errors.Field("/" + key, "invalido", "Valor muito longo.") : s;
    }

    private static Guid? OptionalGuid(IFormCollection form, string key)
    {
        var s = Single(form, key);
        if (s is null) return null;
        return Guid.TryParse(s, out var g) ? g : throw Errors.Field("/" + key, "invalido", "Identificador inválido.");
    }
}

/// <summary>Códigos expostos ao portal do cliente (sem detalhes internos de processamento).</summary>
public static class ImportSanitizer
{
    private static readonly HashSet<string> Public =
    [
        "MODELO_INVALIDO", "ARQUIVO_REJEITADO", "ARQUIVO_PENDENTE", "LOTE_GRANDE", ImportRules.TransientCode, "REFERENCIA_DUPLICADA", "REGRA_VIOLADA",
        "ENTRADA_INVALIDA", "FORA_COBERTURA", "TARIFA_AUSENTE", "SEM_PERMISSAO",
    ];

    public static string? Code(string? code) => code is null ? null : Public.Contains(code) ? code : "ERRO_PROCESSAMENTO";
}
