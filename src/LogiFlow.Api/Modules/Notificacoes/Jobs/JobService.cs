using System.Linq.Expressions;
using System.Text.Json;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Notificacoes.Jobs;

/// <summary>
/// Fila de jobs do solicitante (RF-23-02): enfileiramento pelo módulo dono na transação do comando, cancelamento e
/// consultas por membro (progresso e paginação por membro; sem supervisão ampla automática).
/// </summary>
public sealed class JobService(AppDbContext db, RequestContext rc, IEnumerable<IJobHandler> handlers, AuditWriter audit,
    TimeProvider clock)
{
    public static readonly string[] Statuses = ["queued", "running", "completed", "partial", "failed", "canceled", "expired"];

    /// <summary>Enfileira na transação corrente (com escopo da requisição). Confere a capacidade do tipo no portal.</summary>
    public async Task<JobRef> EnqueueAsync(string kind, object payload, Guid? branchId = null, Guid? clientId = null,
        Guid? sourceId = null, int total = 0, CancellationToken ct = default)
    {
        var handler = handlers.FirstOrDefault(h => h.Kind == kind)
                      ?? throw new InvalidOperationException($"Tipo de job não registrado: {kind}");
        var cap = rc.Portal == "client" ? handler.ClientCapability : handler.AdminCapability;
        if (cap is null || !rc.Has(cap)) throw Errors.Forbidden();
        if (rc.Portal == "client") clientId = rc.RequireClient();
        else if (branchId is { } b && !rc.BranchInScope(b)) throw Errors.NotFound();

        var now = clock.GetUtcNow();
        var snapshot = new JobScopeSnapshot(rc.RequireMembership(), rc.Portal!, rc.ClientId,
            rc.AllBranches && rc.SelectedBranchId is null, rc.SelectedBranchId, rc.BranchIds);
        var job = new Job
        {
            TenantId = rc.RequireTenant(), BranchId = branchId, ClientId = clientId, RequesterId = rc.RequireMembership(),
            Kind = kind, ScopeSnapshotJson = JsonSerializer.Serialize(snapshot, JsonDefaults.Web),
            PayloadJson = JsonSerializer.Serialize(payload, JsonDefaults.Web), Status = "queued", Total = total,
            AvailableAt = now, SourceId = sourceId, CorrelationId = rc.CorrelationId,
        };
        job.Id = Guid.CreateVersion7();
        db.Jobs.Add(job);
        audit.Record("job.enqueue", "job", job.Id, [new FieldChange("kind", null, kind)], branchId: branchId, clientId: clientId);
        await db.SaveChangesAsync(ct);
        return new JobRef(job.Id, job.Status);
    }

    /// <summary>
    /// Cancelamento pelo solicitante, para tipos em que o módulo dono o prevê: enfileirado → cancelado; em execução →
    /// cancelado (o handler para entre itens e itens confirmados permanecem). Terminal → 409.
    /// </summary>
    public async Task<JobRef> CancelAsync(Guid id, long expectedVersion, CancellationToken ct = default)
    {
        var job = await Mine().SingleOrDefaultAsync(j => j.Id == id, ct) ?? throw Errors.NotFound();
        if (job.Version != expectedVersion) throw Errors.StaleVersion(job.Version);
        if (job.Status is not ("queued" or "running")) throw Errors.State("O processamento não pode mais ser cancelado.");
        var before = job.Status;
        job.Status = "canceled";
        job.LeaseUntil = null;
        job.ExpiresAt = clock.GetUtcNow() + TimeSpan.FromDays(7);
        audit.Record("job.cancel", "job", job.Id, [new FieldChange("status", before, "canceled")], branchId: job.BranchId,
            clientId: job.ClientId);
        await db.SaveChangesAsync(ct);
        return new JobRef(job.Id, job.Status);
    }

    private IQueryable<Job> Mine()
    {
        var tenant = rc.RequireTenant();
        var me = rc.RequireMembership();
        var q = db.Jobs.Where(j => j.TenantId == tenant && j.RequesterId == me);
        if (rc.Portal == "client")
        {
            var client = rc.RequireClient();
            q = q.Where(j => j.ClientId == client);
        }
        return q;
    }

    private static readonly Dictionary<string, Expression<Func<Job, object>>> Sort = new()
    {
        ["createdAt"] = j => j.CreatedAt, ["kind"] = j => j.Kind, ["status"] = j => j.Status, ["progress"] = j => j.Progress,
    };

    private static readonly Dictionary<string, Expression<Func<JobItem, object>>> ItemSort = new()
    {
        ["itemKey"] = i => i.ItemKey, ["status"] = i => i.State, ["createdAt"] = i => i.CreatedAt,
    };

    private IQueryable<Job> Filtered(PageQuery q, string? kind, string? status)
    {
        var search = q.Validate(Sort.Keys);
        if (status is not null && !Statuses.Contains(status)) throw Errors.Field("/status", "invalido", "Situação desconhecida.");
        if (kind is not null && (kind.Length is < 1 or > 60)) throw Errors.Field("/kind", "invalido", "Tipo inválido.");
        var query = Mine().AsNoTracking();
        if (kind is not null) query = query.Where(j => j.Kind == kind);
        if (status is not null) query = query.Where(j => j.Status == status);
        if (search is not null) query = query.Where(j => EF.Functions.ILike(j.Kind, "%" + search + "%"));
        return query;
    }

    public Task<Page<JobView>> ListAsync(PageQuery q, string? kind, string? status, CancellationToken ct) =>
        Filtered(q, kind, status).ToPageAsync(q, Sort, j => j.Id, j => new JobView(j.Id, j.Version, j.CreatedAt, j.UpdatedAt, j.Kind,
            j.Status, j.Progress, j.Total, j.ExpiresAt, j.SourceId,
            j.ResultFileId != null && (j.Status == "completed" || j.Status == "partial")), ct: ct);

    public Task<Page<ClientJobView>> ListClientAsync(PageQuery q, string? kind, string? status, CancellationToken ct) =>
        Filtered(q, kind, status).ToPageAsync(q, Sort, j => j.Id, j => new ClientJobView(j.Id, j.Version, j.CreatedAt, j.UpdatedAt,
            j.Kind, j.Status, j.Progress, j.Total, j.ExpiresAt,
            j.ResultFileId != null && (j.Status == "completed" || j.Status == "partial")), ct: ct);

    public async Task<(Job Job, Page<JobItemView> Items)> DetailAsync(Guid id, PageQuery q, CancellationToken ct)
    {
        q.Validate(ItemSort.Keys);
        var job = await Mine().AsNoTracking().SingleOrDefaultAsync(j => j.Id == id, ct) ?? throw Errors.NotFound();
        var tenant = job.TenantId;
        var items = await db.JobItems.AsNoTracking().Where(i => i.TenantId == tenant && i.JobId == id)
            .ToPageAsync(q, ItemSort, i => i.Id, i => new JobItemView(i.ItemKey, i.State, i.FailedCode, i.ResultResourceId), ct: ct);
        return (job, items);
    }

    public static bool ResultAvailable(Job j) => j.ResultFileId != null && j.Status is "completed" or "partial";

    /// <summary>
    /// Resultado do job: somente o solicitante, com a capacidade do tipo ainda vigente e dentro do alcance (RLS);
    /// pendente → 409, expirado → 410.
    /// </summary>
    public async Task<FileAsset> ResultFileAsync(Guid id, CancellationToken ct)
    {
        var job = await Mine().AsNoTracking().SingleOrDefaultAsync(j => j.Id == id, ct) ?? throw Errors.NotFound();
        var handler = handlers.FirstOrDefault(h => h.Kind == job.Kind);
        var cap = handler is null ? null : rc.Portal == "client" ? handler.ClientCapability : handler.AdminCapability;
        if (cap is null || !rc.Has(cap)) throw Errors.Forbidden();
        if (!handler!.CanDownload(job.PayloadJson, rc)) throw Errors.Forbidden(); // PK-11
        var now = clock.GetUtcNow();
        if (job.Status == "expired" || (job.ExpiresAt is { } exp && exp <= now && job.ResultFileId is not null))
            throw Errors.Expired("O resultado expirou. Solicite novo processamento.");
        if (job.Status is "queued" or "running")
            throw new ProblemException(409, "ARQUIVO_PENDENTE", "O resultado ainda está em processamento.");
        if (job.ResultFileId is null || job.Status is not ("completed" or "partial")) throw Errors.NotFound();
        var tenant = job.TenantId;
        var file = await db.Files.AsNoTracking().SingleOrDefaultAsync(f => f.TenantId == tenant && f.Id == job.ResultFileId, ct)
                   ?? throw Errors.NotFound();
        if (file.State == "expired") throw Errors.Expired("O resultado expirou. Solicite novo processamento.");
        if (file.State != "clean") throw Errors.NotFound();
        audit.Record("job.result.download", "job", job.Id, branchId: job.BranchId, clientId: job.ClientId);
        await db.SaveChangesAsync(ct);
        return file;
    }
}
