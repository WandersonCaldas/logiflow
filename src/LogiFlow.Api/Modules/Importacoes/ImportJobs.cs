using System.Text.Json;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Notificacoes.Outbox;
using LogiFlow.Api.Modules.Operacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Importacoes;

public sealed record ImportJobPayload(Guid BatchId);

/// <summary>Falha transitória do processamento (job retentado pelo M23 com espera 1/5/15/60/180 min).</summary>
public sealed class ImportTransientException(string message) : Exception(message);

/// <summary>
/// Ponto de teste (TE-08-02): chamado após cada grupo confirmado na aplicação. O padrão não faz nada; testes injetam
/// uma interrupção do worker entre grupos.
/// </summary>
public interface IImportFaultInjector
{
    Task AfterGroupAsync(Guid batchId, int processed, CancellationToken ct);
}

public sealed class NoImportFaults : IImportFaultInjector
{
    public Task AfterGroupAsync(Guid batchId, int processed, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>Apoio comum dos jobs do M08: lote, progresso com renovação de lease e criação pelos comandos do PK-04.</summary>
internal static class ImportJobKit
{
    public const int Chunk = 100;
    public const int InsertChunk = 500;

    public static ImportJobPayload Payload(JobContext ctx) =>
        JsonSerializer.Deserialize<ImportJobPayload>(ctx.PayloadJson, JsonDefaults.Web) ?? throw new InvalidOperationException("payload inválido");

    /// <summary>Última tentativa do M23 (sem nova espera): o handler encerra o lote em vez de propagar a falha.</summary>
    public static bool LastAttempt(JobContext ctx) => ctx.Attempt > Backoff.Delays.Length;

    /// <summary>Progresso do job e renovação do lease (hora do banco) para lotes longos (RNF-09).</summary>
    public static Task ProgressAsync(AppDbContext db, JobContext ctx, int progress, int total, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"""
            UPDATE sys.job SET progress = {progress}, total = {total}, lease_until = now() + interval '300 seconds'
            WHERE tenant_id = {ctx.TenantId} AND id = {ctx.JobId} AND status = 'running'
            """, ct);

    public static Task<ImportBatch?> BatchAsync(AppDbContext db, JobContext ctx, Guid id, CancellationToken ct) =>
        db.ImportBatches.SingleOrDefaultAsync(b => b.TenantId == ctx.TenantId && b.Id == id, ct);

    /// <summary>Versão vigente e ativa do código de serviço (cache por execução).</summary>
    public static async Task<Guid?> ServiceAsync(IServiceProvider sp, Dictionary<string, Guid?> cache, string? code, DateTimeOffset now, CancellationToken ct)
    {
        if (code is null) return null;
        if (cache.TryGetValue(code, out var id)) return id;
        var s = await sp.GetRequiredService<IServiceCatalog>().ResolveAsync(code, now, ct);
        return cache[code] = s is { Active: true } ? s.Id : null;
    }

    public static ProblemException UnknownService() => new(422, "REGRA_VIOLADA", "Serviço inexistente ou sem versão vigente ativa.",
        [new FieldError("/serviceId", "inexistente", "Código de serviço inexistente ou indisponível.")]);

    /// <summary>
    /// Cria o objeto operacional do grupo pelos comandos de domínio do PK-04 (mesmas regras dos formulários). Encomenda
    /// já existente com a mesma referência é duplicata (o replay legítimo do mesmo lote/linha já está marcado como
    /// aplicado e não chega aqui).
    /// </summary>
    public static async Task<Guid> CreateAsync(IServiceProvider sp, ImportBatch b, IReadOnlyList<ParsedRow> group, Dictionary<string, Guid?> services,
        DateTimeOffset now, CancellationToken ct)
    {
        var serviceId = await ServiceAsync(sp, services, group[0].Get("servico"), now, ct) ?? throw UnknownService();
        if (b.Kind == ImportKinds.Shipments)
        {
            var created = await sp.GetRequiredService<IShipmentCommands>()
                .CreateAsync(new ShipmentDraft(b.ClientId, b.BranchId, ImportRules.Shipment(group, serviceId), "import"), ct);
            if (created.Replayed) throw Errors.Duplicate("Já existe pedido com esta referência para o cliente.");
            return created.Id;
        }
        var pickup = await sp.GetRequiredService<PickupService>().CreateAsync(b.ClientId, b.BranchId, ImportRules.Pickup(group[0], serviceId), "import", ct);
        return pickup.Id;
    }

    public static ImportRow ToEntity(ImportBatch b, ParsedRow r) => new()
    {
        Id = Guid.CreateVersion7(), TenantId = b.TenantId, BranchId = b.BranchId, ClientId = b.ClientId, BatchId = b.Id, Line = r.Line,
        GroupKey = ImportRules.Clip(r.GroupKey, 100), Reference = r.Reference is null ? null : ImportRules.Clip(r.Reference, 100),
        VolumeIndex = r.VolumeIndex, NormalizedJson = ImportRules.ValuesJson(r.Values), ErrorsJson = ImportRules.ErrorsJson(r.Errors),
        Result = r.Valid ? RowResults.Valid : RowResults.Invalid,
    };
}

/// <summary>
/// M08 · validação (prévia) em segundo plano: lê o arquivo limpo, normaliza e agrupa as linhas e revalida cada grupo
/// pelos comandos do PK-04 dentro de um savepoint desfeito (RN-08-02: a prévia não grava objetos operacionais).
/// </summary>
public sealed class ImportValidateJob(ObjectStorage storage, TimeProvider clock) : IJobHandler
{
    public const string KindName = "importacoes.validar";
    public string Kind => KindName;
    public string Label => "Validação de planilha";
    public string? AdminCapability => "importacoes.start";
    public string? ClientCapability => "importacoes.start-client";
    public TimeSpan ResultTtl => TimeSpan.FromDays(30);

    private sealed record Prep(ImportBatch Batch, string ObjectKey);

    public async Task ExecuteAsync(JobContext ctx, CancellationToken ct)
    {
        var p = ImportJobKit.Payload(ctx);
        var last = ImportJobKit.LastAttempt(ctx);
        var prep = await ctx.InRequesterScopeAsync<Prep?>(async (db, sp) =>
        {
            var b = await ImportJobKit.BatchAsync(db, ctx, p.BatchId, ct);
            if (b is null || b.Status is not (ImportStatuses.Received or ImportStatuses.Validating)) return null;
            var f = await db.Files.AsNoTracking().SingleAsync(x => x.TenantId == ctx.TenantId && x.Id == b.FileId, ct);
            if (f.State == "quarantined")
            {
                if (!last) throw new ImportTransientException("Arquivo ainda em verificação.");
                await FinishAsync(db, sp, b, ImportStatuses.Failed, "ARQUIVO_PENDENTE", ct);
                return null;
            }
            if (f.State != "clean")
            {
                await FinishAsync(db, sp, b, ImportStatuses.Failed, "ARQUIVO_REJEITADO", ct);
                return null;
            }
            b.Status = ImportStatuses.Validating;
            await db.SaveChangesAsync(ct);
            return new Prep(b, f.ObjectKey);
        }, ct);
        if (prep is null) return;
        try
        {
            await ValidateAsync(ctx, prep, ct);
        }
        catch (Exception ex) when (last && ex is not OperationCanceledException)
        {
            await ctx.InRequesterScopeAsync(async (db, sp) =>
            {
                var b = await ImportJobKit.BatchAsync(db, ctx, p.BatchId, ct);
                if (b is not null && b.Status == ImportStatuses.Validating) await FinishAsync(db, sp, b, ImportStatuses.Failed, ImportRules.TransientCode, ct);
                return true;
            }, ct);
        }
    }

    private async Task ValidateAsync(JobContext ctx, Prep prep, CancellationToken ct)
    {
        var b = prep.Batch;
        var rows = new List<ParsedRow>();
        string? fatal = null;
        await using (var content = await storage.DownloadToTempAsync(storage.Files, prep.ObjectKey, ct))
        {
            try
            {
                using var sheet = SheetReader.Open(content, b.Format, b.Kind);
                var header = ImportRules.CheckHeader(sheet.Header, b.Kind);
                if (header.Count > 0)
                {
                    fatal = "MODELO_INVALIDO";
                    rows.Add(HeaderRow(header));
                }
                else
                {
                    var map = ImportRules.HeaderMap(sheet.Header);
                    foreach (var r in sheet.Rows())
                    {
                        if (rows.Count >= ImportTemplates.MaxRows) { fatal = "LOTE_GRANDE"; break; }
                        rows.Add(ImportRules.ParseRow(r, b.Kind, map, sheet.Header.Count));
                    }
                }
            }
            catch (SheetFormatException e)
            {
                fatal = e.Code;
                rows = [HeaderRow([new ImportFieldError(e.Field, e.FieldCode, e.Message, e.Line ?? 1)])];
            }
        }
        if (fatal == "LOTE_GRANDE") rows = [HeaderRow([new ImportFieldError("/file", "limite", $"Envie até {ImportTemplates.MaxRows} linhas por arquivo.", 1)])];

        var total = rows.Count;
        var done = 0;
        if (fatal is null)
        {
            var groups = ImportRules.Group(rows, b.Kind);
            done = rows.Count(r => !r.Valid);
            var services = new Dictionary<string, Guid?>(StringComparer.Ordinal);
            var pending = groups.Where(g => g.All(r => r.Valid)).ToList();
            await ctx.InRequesterScopeAsync(async (db, _) => { await ImportJobKit.ProgressAsync(db, ctx, done, total, ct); return true; }, ct);
            foreach (var chunk in pending.Chunk(ImportJobKit.Chunk))
            {
                await ctx.InRequesterScopeAsync(async (db, sp) =>
                {
                    var tx = db.Database.CurrentTransaction!;
                    foreach (var g in chunk)
                    {
                        await tx.CreateSavepointAsync("import_preview", ct);
                        try
                        {
                            await ImportJobKit.CreateAsync(sp, b, g, services, clock.GetUtcNow(), ct);
                        }
                        catch (ProblemException pe)
                        {
                            foreach (var (line, errors) in ImportRules.FromProblem(pe, b.Kind, g))
                                g.First(r => r.Line == line).Errors.AddRange(errors);
                        }
                        // Prévia: nenhum objeto operacional, evento, auditoria ou outbox sobrevive. Outras exceções
                        // propagam sem tocar no savepoint: a transação inteira é desfeita e o job retenta.
                        await tx.RollbackToSavepointAsync("import_preview", ct);
                        db.ChangeTracker.Clear();
                        done += g.Count;
                    }
                    await ImportJobKit.ProgressAsync(db, ctx, done, total, ct);
                    return true;
                }, ct);
            }
        }

        // Persistência idempotente das linhas (retentativa refaz do zero) e conclusão da prévia.
        await ctx.InRequesterScopeAsync(async (db, _) =>
        {
            await db.ImportRows.Where(r => r.TenantId == b.TenantId && r.BatchId == b.Id).ExecuteDeleteAsync(ct);
            return true;
        }, ct);
        foreach (var chunk in rows.Chunk(ImportJobKit.InsertChunk))
        {
            await ctx.InRequesterScopeAsync(async (db, _) =>
            {
                db.ImportRows.AddRange(chunk.Select(r => ImportJobKit.ToEntity(b, r)));
                await db.SaveChangesAsync(ct);
                return true;
            }, ct);
        }
        await ctx.InRequesterScopeAsync(async (db, sp) =>
        {
            var batch = await ImportJobKit.BatchAsync(db, ctx, b.Id, ct);
            if (batch is null || batch.Status != ImportStatuses.Validating) return true;
            var valid = fatal is null ? rows.Count(r => r.Valid) : 0;
            batch.Total = fatal is null ? rows.Count : batch.Total;
            batch.Valid = valid;
            batch.ValidatedAt = clock.GetUtcNow();
            await ImportJobKit.ProgressAsync(db, ctx, total, total, ct);
            await FinishAsync(db, sp, batch, valid > 0 ? ImportStatuses.Ready : ImportStatuses.Invalid,
                fatal ?? (valid > 0 ? null : "ENTRADA_INVALIDA"), ct);
            return true;
        }, ct);
    }

    private static ParsedRow HeaderRow(IEnumerable<ImportFieldError> errors)
    {
        var r = new ParsedRow { Line = 1, GroupKey = "" };
        r.Errors.AddRange(errors);
        return r;
    }

    private static async Task FinishAsync(AppDbContext db, IServiceProvider sp, ImportBatch b, string status, string? code, CancellationToken ct)
    {
        var before = b.Status;
        b.Status = status;
        b.FailureCode = code;
        sp.GetRequiredService<AuditWriter>().Record("importacoes.validate", "import_batch", b.Id,
            [new FieldChange("status", before, status), new FieldChange("valid", null, b.Valid.ToString()), new FieldChange("total", null, b.Total.ToString())],
            reason: code, branchId: b.BranchId, clientId: b.ClientId);
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>
/// M08 · aplicação: um item de job (M23) por grupo, em transação própria, criando o objeto pelo comando do PK-04 e
/// marcando as linhas no mesmo commit (RN-08-03: transacional e idempotente; retomada pula grupos já confirmados).
/// Erro de dados recusa o grupo (resultado parcial); falha transitória é retentada e, esgotada, fica retentável.
/// </summary>
public sealed class ImportApplyJob(IImportFaultInjector faults, TimeProvider clock) : IJobHandler
{
    public const string KindName = "importacoes.aplicar";
    public string Kind => KindName;
    public string Label => "Aplicação de planilha";
    public string? AdminCapability => "importacoes.apply";
    public string? ClientCapability => "importacoes.apply-client";
    public TimeSpan ResultTtl => TimeSpan.FromDays(30);

    public async Task ExecuteAsync(JobContext ctx, CancellationToken ct)
    {
        var p = ImportJobKit.Payload(ctx);
        var keys = await ctx.InRequesterScopeAsync<List<string>?>(async (db, _) =>
        {
            var b = await ImportJobKit.BatchAsync(db, ctx, p.BatchId, ct);
            if (b is null || b.Status != ImportStatuses.Applying) return null;
            return await db.ImportRows.Where(r => r.TenantId == ctx.TenantId && r.BatchId == b.Id && r.Result == RowResults.Valid)
                .GroupBy(r => r.GroupKey).Select(g => new { g.Key, Line = g.Min(r => r.Line) }).OrderBy(g => g.Line).Select(g => g.Key).ToListAsync(ct);
        }, ct);
        if (keys is null) return;

        var services = new Dictionary<string, Guid?>(StringComparer.Ordinal);
        var processed = 0;
        try
        {
            await faults.AfterGroupAsync(p.BatchId, processed, ct);
            foreach (var key in keys)
            {
                if (await ctx.IsCanceledAsync(ct)) break;
                await ctx.RunItemAsync(key, (db, sp) => ApplyGroupAsync(ctx, db, sp, p.BatchId, key, services, ct), ct);
                processed++;
                await faults.AfterGroupAsync(p.BatchId, processed, ct);
            }
        }
        catch (Exception ex) when (ImportJobKit.LastAttempt(ctx) && ex is not OperationCanceledException)
        {
            // Esgotadas as retentativas automáticas: grupos pendentes ficam como falha transitória (retentável).
        }
        await FinalizeAsync(ctx, p.BatchId, ct);
    }

    private async Task<ItemResult> ApplyGroupAsync(JobContext ctx, AppDbContext db, IServiceProvider sp, Guid batchId, string key,
        Dictionary<string, Guid?> services, CancellationToken ct)
    {
        var b = await ImportJobKit.BatchAsync(db, ctx, batchId, ct) ?? throw new InvalidOperationException("lote ausente");
        if (b.Status != ImportStatuses.Applying) return ItemResult.Failed("ESTADO_INVALIDO");
        var rows = await Rows(db, b, key).ToListAsync(ct);
        if (rows.Count == 0) return ItemResult.Done();
        var group = rows.Select(r => ImportRules.FromStored(r.Line, r.Reference, r.VolumeIndex, r.GroupKey, r.NormalizedJson)).ToList();
        var tx = db.Database.CurrentTransaction!;
        await tx.CreateSavepointAsync("import_group", ct);
        try
        {
            var id = await ImportJobKit.CreateAsync(sp, b, group, services, clock.GetUtcNow(), ct);
            foreach (var r in rows)
            {
                r.Result = RowResults.Applied;
                r.CreatedId = id;
                r.FailureCode = null;
                r.ErrorsJson = "[]";
            }
            b.Applied += rows.Count;
            await db.SaveChangesAsync(ct);
            return ItemResult.Done(id);
        }
        catch (ProblemException pe)
        {
            await tx.RollbackToSavepointAsync("import_group", ct);
            db.ChangeTracker.Clear();
            b = await ImportJobKit.BatchAsync(db, ctx, batchId, ct) ?? throw new InvalidOperationException("lote ausente");
            rows = await Rows(db, b, key).ToListAsync(ct);
            var errors = ImportRules.FromProblem(pe, b.Kind, group);
            foreach (var r in rows)
            {
                r.Result = RowResults.Failed;
                r.FailureCode = pe.Code;
                r.ErrorsJson = ImportRules.ErrorsJson(errors.GetValueOrDefault(r.Line) ?? []);
            }
            b.Failed += rows.Count;
            await db.SaveChangesAsync(ct);
            return ItemResult.Failed(pe.Code);
        }
    }

    private static IQueryable<ImportRow> Rows(AppDbContext db, ImportBatch b, string key) =>
        db.ImportRows.Where(r => r.TenantId == b.TenantId && r.BatchId == b.Id && r.GroupKey == key && r.Result == RowResults.Valid).OrderBy(r => r.Line);

    /// <summary>Conclusão: concluído, parcial (grupos recusados, ignorados ou retentáveis) ou falhou (nenhum aplicado).</summary>
    private static Task FinalizeAsync(JobContext ctx, Guid batchId, CancellationToken ct) => ctx.InRequesterScopeAsync(async (db, sp) =>
    {
        var b = await ImportJobKit.BatchAsync(db, ctx, batchId, ct);
        if (b is null || b.Status != ImportStatuses.Applying) return true;
        var tenant = ctx.TenantId;
        // Pendentes (interrupção esgotada ou cancelamento): falha transitória, retentável.
        var transientErrors = ImportRules.ErrorsJson([new ImportFieldError("/linha", "erro-transitorio", "Falha temporária ao aplicar; use Retentar.")]);
        await db.ImportRows.Where(r => r.TenantId == tenant && r.BatchId == b.Id && r.Result == RowResults.Valid)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Result, RowResults.Failed).SetProperty(r => r.FailureCode, ImportRules.TransientCode)
                .SetProperty(r => r.ErrorsJson, transientErrors), ct);
        var counts = await db.ImportRows.Where(r => r.TenantId == tenant && r.BatchId == b.Id).GroupBy(r => r.Result)
            .Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        int N(string k) => counts.Where(c => c.Key == k).Sum(c => c.N);
        var transient = await db.ImportRows.AnyAsync(r => r.TenantId == tenant && r.BatchId == b.Id && r.FailureCode == ImportRules.TransientCode, ct);
        b.Applied = N(RowResults.Applied);
        b.Failed = N(RowResults.Failed);
        var rest = b.Failed + N(RowResults.Skipped) + N(RowResults.Invalid);
        var status = b.Applied == 0 ? ImportStatuses.Failed : rest > 0 ? ImportStatuses.Partial : ImportStatuses.Completed;
        b.Status = status;
        b.FailureCode = transient ? ImportRules.TransientCode : status == ImportStatuses.Failed ? "ITENS_FALHARAM" : null;
        b.FinishedAt = sp.GetRequiredService<TimeProvider>().GetUtcNow();
        sp.GetRequiredService<AuditWriter>().Record("importacoes.apply.finish", "import_batch", b.Id,
            [new FieldChange("status", ImportStatuses.Applying, status), new FieldChange("applied", null, b.Applied.ToString()),
             new FieldChange("failed", null, b.Failed.ToString())], branchId: b.BranchId, clientId: b.ClientId);
        await db.SaveChangesAsync(ct);
        return true;
    }, ct);
}
