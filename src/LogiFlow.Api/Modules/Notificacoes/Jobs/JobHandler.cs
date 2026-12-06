using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Notificacoes.Jobs;

/// <summary>
/// Tipo de job registrado pelo módulo dono. Grants são conferidos no enfileiramento, no consumo, na retomada e no
/// download do resultado (capacidade do portal do solicitante).
/// </summary>
public interface IJobHandler
{
    string Kind { get; }
    /// <summary>Rótulo exibido em avisos (sem detalhes técnicos).</summary>
    string Label => Kind;
    /// <summary>Capacidade exigida do solicitante administrativo (null: tipo indisponível no portal).</summary>
    string? AdminCapability { get; }
    /// <summary>Capacidade exigida do solicitante cliente (null: tipo indisponível no portal).</summary>
    string? ClientCapability { get; }
    /// <summary>TTL do resultado conforme finalidade.</summary>
    TimeSpan ResultTtl { get; }
    /// <summary>Notifica o solicitante ao terminar (RN-23-01 · jobs concluídos).</summary>
    bool Notify => true;

    Task ExecuteAsync(JobContext context, CancellationToken ct);

    // ---- PK-11 · grants originais da finalidade reconferidos no download (RN-20-04)
    /// <summary>Conferência adicional do módulo dono no download do resultado (ex.: grant do tipo de relatório e alcance do filtro).</summary>
    bool CanDownload(string payloadJson, RequestContext rc) => true;
    // ---- fim PK-11
}

/// <summary>Resultado de um item: efeito e registro no mesmo commit.</summary>
public sealed record ItemResult(string Status, string? Code = null, Guid? ResultResourceId = null, string? ResultJson = null)
{
    public static ItemResult Done(Guid? resourceId = null, string? json = null) => new("done", null, resourceId, json);
    public static ItemResult Failed(string code) => new("failed", code);
}

/// <summary>Snapshot do contexto do solicitante no enfileiramento.</summary>
public sealed record JobScopeSnapshot(Guid MembershipId, string Portal, Guid? ClientId, bool AllBranches, Guid? SelectedBranchId,
    IReadOnlyList<Guid> BranchIds);

/// <summary>
/// Contexto de execução: cada item roda numa transação própria, no escopo RLS do solicitante (grants relidos),
/// com recibo do item e progresso no mesmo commit do efeito. Retomada pula itens já registrados.
/// </summary>
public sealed class JobContext
{
    private readonly IServiceScopeFactory _scopes;
    private readonly JobRunner.Requester _requester;
    private readonly TimeProvider _clock;

    internal JobContext(IServiceScopeFactory scopes, JobRunner.Requester requester, Job job, TimeProvider clock)
    {
        _scopes = scopes;
        _requester = requester;
        _clock = clock;
        JobId = job.Id;
        TenantId = job.TenantId;
        Kind = job.Kind;
        PayloadJson = job.PayloadJson;
        Attempt = job.Attempts;
        CorrelationId = job.CorrelationId;
        BranchId = job.BranchId;
        ClientId = job.ClientId;
    }

    public Guid JobId { get; }
    public Guid TenantId { get; }
    public string Kind { get; }
    public string PayloadJson { get; }
    public int Attempt { get; }
    public string? CorrelationId { get; }
    public Guid? BranchId { get; }
    public Guid? ClientId { get; }
    public Guid? ResultResourceId { get; set; }
    public Guid? ResultFileId { get; internal set; }

    /// <summary>Executa trabalho com escopo do solicitante numa transação (RequestContext preenchido para auditoria).</summary>
    public async Task<T> InRequesterScopeAsync<T>(Func<AppDbContext, IServiceProvider, Task<T>> work, CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        _requester.Fill(sp.GetRequiredService<RequestContext>(), CorrelationId);
        var db = sp.GetRequiredService<AppDbContext>();
        return await db.InScopeAsync(_requester.Scope, () => work(db, sp), ct);
    }

    public Task SetTotalAsync(int total, CancellationToken ct) => InRequesterScopeAsync<bool>(async (db, _) =>
    {
        var job = await db.Jobs.SingleAsync(j => j.Id == JobId && j.TenantId == TenantId, ct);
        job.Total = total;
        await db.SaveChangesAsync(ct);
        return true;
    }, ct);

    /// <summary>Cancelamento solicitado: o handler deve parar entre itens.</summary>
    public Task<bool> IsCanceledAsync(CancellationToken ct) => InRequesterScopeAsync(async (db, _) =>
        await db.Jobs.AsNoTracking().Where(j => j.Id == JobId && j.TenantId == TenantId)
            .Select(j => j.Status).SingleAsync(ct) == "canceled", ct);

    /// <summary>
    /// Processa um item uma única vez (UQ job+itemKey). ProblemException vira falha do item com código; outras
    /// exceções propagam (falha transitória → retentativa do job, que retoma a partir dos itens persistidos).
    /// </summary>
    public async Task<bool> RunItemAsync(string itemKey, Func<AppDbContext, IServiceProvider, Task<ItemResult>> work, CancellationToken ct)
    {
        try
        {
            return await InRequesterScopeAsync(async (db, sp) =>
            {
                var exists = await db.JobItems.AnyAsync(i => i.TenantId == TenantId && i.JobId == JobId && i.ItemKey == itemKey, ct);
                if (exists) return false;
                var result = await work(db, sp);
                await RecordAsync(db, itemKey, result, ct);
                return true;
            }, ct);
        }
        catch (Infrastructure.Http.ProblemException pe)
        {
            return await InRequesterScopeAsync(async (db, _) =>
            {
                var exists = await db.JobItems.AnyAsync(i => i.TenantId == TenantId && i.JobId == JobId && i.ItemKey == itemKey, ct);
                if (exists) return false;
                await RecordAsync(db, itemKey, ItemResult.Failed(pe.Code), ct);
                return true;
            }, ct);
        }
    }

    private async Task RecordAsync(AppDbContext db, string itemKey, ItemResult result, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        db.JobItems.Add(new JobItem
        {
            Id = Guid.CreateVersion7(), TenantId = TenantId, BranchId = BranchId, ClientId = ClientId, JobId = JobId,
            ItemKey = itemKey, State = result.Status, FailedCode = result.Code, ResultResourceId = result.ResultResourceId,
            ResultJson = result.ResultJson, CreatedAt = now, UpdatedAt = now,
        });
        var job = await db.Jobs.SingleAsync(j => j.Id == JobId && j.TenantId == TenantId, ct);
        job.Progress++;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Grava o arquivo de resultado no bucket de artefatos e o vincula ao job (download só pelo solicitante).</summary>
    public async Task<Guid> SaveResultAsync(Stream content, string fileName, string mime, CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var files = scope.ServiceProvider.GetRequiredService<Files.FileService>();
        ResultFileId = await files.StoreJobResultAsync(this, _requester, content, fileName, mime, ct);
        return ResultFileId.Value;
    }

    internal JobRunner.Requester Requester => _requester;
}
