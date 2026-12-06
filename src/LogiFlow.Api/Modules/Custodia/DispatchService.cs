using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Api.Modules.Roteirizacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Custodia;

/// <summary>Volume esperado fixado na abertura da expedição (revisão do romaneio).</summary>
public sealed record DispatchExpected(Guid VolumeId, Guid ShipmentId, Guid ClientId, string Code);

/// <summary>
/// M13 · expedição de entrega (EP-13-01..07, RN-13-01/02). Romaneio fechado autoriza a abertura; conferência exata e
/// elegibilidade dos volumes antes da liberação; a liberação muda a posse depósito → entregador de todos os volumes e
/// ativa romaneio e rota numa única transação. Uma expedição não cancelada por romaneio.
/// </summary>
public sealed class DispatchService(CustodyKit ck, CustodyLedger ledger, IManifestRelease manifests, TransferService transfers)
{
    private OpsKit Kit => ck.Ops;
    private AppDbContext Db => ck.Db;

    public static readonly IReadOnlyDictionary<string, Expression<Func<Dispatch, object>>> Sort = new Dictionary<string, Expression<Func<Dispatch, object>>>
    {
        ["createdAt"] = d => d.CreatedAt, ["status"] = d => d.Status, ["releasedAt"] = d => d.ReleasedAt!, ["manifestNumber"] = d => d.ManifestNumber,
    };

    // ================================================================== leitura

    /// <summary>EP-13-01.</summary>
    public async Task<Page<DispatchView>> ListAsync(PageQuery page, Guid? branchId, Guid? depotId, string? status, DateTimeOffset? from, DateTimeOffset? to,
        CancellationToken ct)
    {
        var q = page.Validate(Sort.Keys.ToList());
        if (status is not null && !DispatchStates.All.Contains(status)) throw Errors.Field("/status", "invalido", "Status desconhecido.");
        var tenant = ck.Tenant;
        var query = Db.Set<Dispatch>().AsNoTracking().Where(d => d.TenantId == tenant);
        if (branchId is { } b) query = query.Where(d => d.BranchId == b);
        if (depotId is { } dp) query = query.Where(d => d.DepotId == dp);
        if (status is not null) query = query.Where(d => d.Status == status);
        if (from is { } f) query = query.Where(d => d.CreatedAt >= f);
        if (to is { } u) query = query.Where(d => d.CreatedAt < u);
        if (q is not null)
        {
            var upper = q.Trim().ToUpperInvariant();
            query = query.Where(d => d.ManifestNumber.Contains(upper));
        }
        return await query.ToPageAsync(page, Sort, d => d.Id, d => new DispatchView(d.Id, d.Version, d.CreatedAt, d.UpdatedAt, d.BranchId, d.ManifestId,
            d.DepotId, d.Status, d.ReleasedAt, d.ExpectedCount, d.ScannedVolumeIds.Count, d.ManifestNumber, d.ManifestRevision, d.CourierId, d.VehicleId), ct: ct);
    }

    /// <summary>EP-13-02.</summary>
    public async Task<DispatchDetail> DetailAsync(Guid id, CancellationToken ct)
    {
        var tenant = ck.Tenant;
        var d = await Db.Set<Dispatch>().AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct) ?? throw Errors.NotFound();
        return ToDetail(d);
    }

    public static DispatchView ToView(Dispatch d) => new(d.Id, d.Version, d.CreatedAt, d.UpdatedAt, d.BranchId, d.ManifestId, d.DepotId, d.Status, d.ReleasedAt,
        d.ExpectedCount, d.ScannedVolumeIds.Count, d.ManifestNumber, d.ManifestRevision, d.CourierId, d.VehicleId);

    public static DispatchDetail ToDetail(Dispatch d)
    {
        var expected = Expected(d);
        var discrepancies = JsonSerializer.Deserialize<List<Discrepancy>>(d.DiscrepancyJson, JsonDefaults.Web) ?? [];
        var ineligible = discrepancies.Where(x => x.Reason == "ineligible" && x.Code is not null).Select(x => x.Code!).ToHashSet(StringComparer.Ordinal);
        var items = expected.Select(e => new DispatchItemView(e.VolumeId, e.Code,
            ineligible.Contains(e.Code) ? "ineligible"
            : d.DamagedVolumeIds.Contains(e.VolumeId) ? ScanResults.Damaged
            : d.ScannedVolumeIds.Contains(e.VolumeId) ? "checked" : "pending")).ToList();
        return new DispatchDetail(d.Id, d.Version, d.CreatedAt, d.UpdatedAt, d.BranchId, d.ManifestId, d.DepotId, d.Status, d.ReleasedAt, d.ExpectedCount,
            d.ScannedVolumeIds.Count, d.ManifestNumber, d.ManifestRevision, d.CourierId, d.VehicleId, items, discrepancies, d.Reason);
    }

    private static List<DispatchExpected> Expected(Dispatch d) => JsonSerializer.Deserialize<List<DispatchExpected>>(d.ExpectedJson, JsonDefaults.Web) ?? [];

    // ================================================================== comandos

    /// <summary>EP-13-03. Romaneio fechado, depósito de início da rota (padrão quando omitido) e nenhuma outra expedição não cancelada.</summary>
    public async Task<Guid> OpenAsync(DispatchOpenInput input, CancellationToken ct, long? expectedManifestVersion = null)
    {
        if (input.ManifestId is not { } manifestId) throw Errors.Field("/manifestId", "obrigatorio", "Informe o romaneio.");
        var snap = await manifests.GetForDispatchAsync(manifestId, ct);
        // Sem depósito informado: o de início da rota (a fila de expedição só conhece o romaneio).
        var depot = await ck.DepotAsync(input.DepotId ?? snap.StartDepotId, ct: ct);
        if (expectedManifestVersion is { } mv) OpsKit.RequireVersion(snap.Version, mv);
        if (!Kit.InScope(snap.BranchId)) throw Errors.NotFound();
        if (snap.StartDepotId != depot.Id) throw Errors.Field("/depotId", "invalido", "A expedição sai do depósito de início da rota do romaneio.");
        await Kit.LockAsync("manifest-dispatch:" + manifestId, ct);
        var tenant = ck.Tenant;
        if (await Db.Set<Dispatch>().AnyAsync(d => d.TenantId == tenant && d.ManifestId == manifestId && d.Status != DispatchStates.Canceled, ct))
            throw Errors.State("Já existe expedição aberta para este romaneio.");
        var expected = snap.Volumes.GroupBy(v => v.VolumeId).Select(g => g.First())
            .Select(v => new DispatchExpected(v.VolumeId, v.ShipmentId, v.ClientId, v.Code)).OrderBy(v => v.Code, StringComparer.Ordinal).ToList();
        var d = new Dispatch
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = depot.BranchId, ManifestId = manifestId, ManifestNumber = snap.Number,
            ManifestRevision = snap.Revision, RouteId = snap.RouteId, DepotId = depot.Id, CourierId = snap.CourierId, VehicleId = snap.VehicleId,
            Status = DispatchStates.Open, ExpectedJson = JsonSerializer.Serialize(expected, JsonDefaults.Web), ExpectedCount = expected.Count,
        };
        Db.Add(d);
        Kit.Audit.Record("expedicao.open", "dispatch", d.Id,
        [
            new FieldChange("manifestId", null, manifestId.ToString()), new FieldChange("revision", null, snap.Revision.ToString(CultureInfo.InvariantCulture)),
            new FieldChange("expected", null, expected.Count.ToString(CultureInfo.InvariantCulture)),
        ], branchId: d.BranchId);
        await transfers.SaveAsync(ct);
        return d.Id;
    }

    private async Task<Dispatch> LockedAsync(Guid id, CancellationToken ct)
    {
        await Kit.LockAsync("dispatch:" + id, ct);
        var tenant = ck.Tenant;
        return await Db.Set<Dispatch>().SingleOrDefaultAsync(d => d.TenantId == tenant && d.Id == id, ct) ?? throw Errors.NotFound();
    }

    /// <summary>Volumes esperados fora do depósito de saída, bloqueados ou de encomenda cancelada.</summary>
    private async Task<List<DispatchExpected>> IneligibleAsync(Dispatch d, IReadOnlyList<DispatchExpected> expected, CancellationToken ct)
    {
        var tenant = ck.Tenant;
        var ids = expected.Select(e => e.VolumeId).ToList();
        var volumes = await (from v in Db.Set<Volume>().AsNoTracking()
                             join s in Db.Set<Shipment>().AsNoTracking() on new { v.TenantId, Id = v.ShipmentId } equals new { s.TenantId, s.Id }
                             where v.TenantId == tenant && ids.Contains(v.Id)
                             select new { v.Id, v.HolderKind, v.HolderId, v.Blocked, s.CanceledAt }).ToDictionaryAsync(x => x.Id, ct);
        return expected.Where(e => !volumes.TryGetValue(e.VolumeId, out var v) || v.HolderKind != HolderKinds.Depot || v.HolderId != d.DepotId || v.Blocked ||
                                   v.CanceledAt is not null).ToList();
    }

    /// <summary>
    /// EP-13-04 · RN-13-02. Nova leitura substitui a anterior; ausente, excedente, avariado e duplicado separados;
    /// somente volumes reconhecidos são retidos e desconhecidos viram contagem. Exata e elegível → conferida.
    /// </summary>
    public async Task<Guid> CheckAsync(Guid id, long expectedVersion, DispatchCheckInput input, CancellationToken ct)
    {
        var d = await LockedAsync(id, ct);
        OpsKit.RequireVersion(d.Version, expectedVersion);
        if (!CustodiaRules.CanCheck(d.Status)) throw Errors.State("A expedição não está aberta para conferência.");
        var scans = input.ScannedCodes ?? [];
        var damaged = input.DamagedCodes ?? [];
        if (scans.Count + damaged.Count > CustodiaRules.MaxScans) throw Errors.Field("/scannedCodes", "limite", $"Use até {CustodiaRules.MaxScans} leituras.");
        var expected = Expected(d);
        var cmp = CustodiaRules.Compare(expected.Select(e => new ExpectedVolume(e.VolumeId, e.Code)).ToList(), scans, damaged);
        var ineligible = await IneligibleAsync(d, expected, ct);

        var tenant = ck.Tenant;
        var unknownCodes = cmp.Unexpected.Concat(cmp.Duplicates.Select(x => x.Code)).Distinct().ToList();
        var recognized = (await Db.Set<Volume>().AsNoTracking().Where(v => v.TenantId == tenant && unknownCodes.Contains(v.Code)).Select(v => v.Code)
            .ToListAsync(ct)).Concat(expected.Select(e => e.Code)).ToHashSet(StringComparer.Ordinal);
        var discrepancies = new List<Discrepancy>();
        discrepancies.AddRange(cmp.Expected.Where(e => e.Result == ScanResults.Missing).Select(e => new Discrepancy(e.Volume.Code, ScanResults.Missing, 1)));
        discrepancies.AddRange(cmp.Expected.Where(e => e.Result == ScanResults.Damaged).Select(e => new Discrepancy(e.Volume.Code, ScanResults.Damaged, 1)));
        discrepancies.AddRange(ineligible.Select(e => new Discrepancy(e.Code, "ineligible", 1)));
        discrepancies.AddRange(cmp.Unexpected.Where(recognized.Contains).Select(c => new Discrepancy(c, ScanResults.Unexpected, 1)));
        var unknown = cmp.Unexpected.Count(c => !recognized.Contains(c));
        if (unknown > 0) discrepancies.Add(new Discrepancy(null, ScanResults.Unexpected, unknown));
        discrepancies.AddRange(cmp.Duplicates.Select(x => new Discrepancy(recognized.Contains(x.Code) ? x.Code : null, ScanResults.Duplicate, x.Extra)));
        if (cmp.Invalid > 0) discrepancies.Add(new Discrepancy(null, "invalid", cmp.Invalid));

        var before = d.Status;
        d.ScannedVolumeIds = cmp.Expected.Where(e => e.Result is ScanResults.Ok or ScanResults.Damaged).Select(e => e.Volume.VolumeId).ToList();
        d.DamagedVolumeIds = cmp.Expected.Where(e => e.Result == ScanResults.Damaged).Select(e => e.Volume.VolumeId).ToList();
        d.DiscrepancyJson = JsonSerializer.Serialize(discrepancies, JsonDefaults.Web);
        d.Status = cmp.Exact && ineligible.Count == 0 ? DispatchStates.Checked : DispatchStates.Open;
        d.CheckedAt = Kit.Now;
        Kit.Audit.Record("expedicao.check", "dispatch", d.Id,
        [
            new FieldChange("status", before, d.Status), new FieldChange("checked", null, d.ScannedVolumeIds.Count.ToString(CultureInfo.InvariantCulture)),
            new FieldChange("discrepancies", null, discrepancies.Sum(x => x.Count).ToString(CultureInfo.InvariantCulture)),
        ], branchId: d.BranchId);
        await transfers.SaveAsync(ct);
        return d.Id;
    }

    /// <summary>
    /// EP-13-05 · RN-13-01. Conferência exata vigente, volumes elegíveis e romaneio na mesma revisão: posse depósito →
    /// entregador de todos os volumes e ativação do romaneio/rota no mesmo commit (qualquer falha desfaz tudo).
    /// </summary>
    public async Task<Guid> ReleaseAsync(Guid id, long expectedVersion, DispatchReleaseInput input, CancellationToken ct)
    {
        var d = await LockedAsync(id, ct);
        OpsKit.RequireVersion(d.Version, expectedVersion);
        if (d.Status == DispatchStates.Open)
            throw new ProblemException(422, "CONFERENCIA_DIVERGENTE", "A conferência tem divergências ou ainda não foi feita. Confira novamente antes de liberar.");
        if (d.Status != DispatchStates.Checked) throw Errors.State("A expedição não pode ser liberada neste estado.");
        var at = await ck.OccurredAtAsync(input.OccurredAt, ct);
        var expected = Expected(d);
        var ineligible = await IneligibleAsync(d, expected, ct);
        if (ineligible.Count > 0)
            throw new ProblemException(422, "CONFERENCIA_DIVERGENTE", "Há volumes que deixaram de ser elegíveis desde a conferência. Confira novamente.",
                ineligible.Select(e => new FieldError("/scannedCodes", "inelegivel", $"Volume {e.Code} fora do depósito ou bloqueado.")).ToList());
        var snap = await manifests.GetForDispatchAsync(d.ManifestId, ct);
        if (snap.Revision != d.ManifestRevision)
            throw Errors.State("O romaneio foi reaberto ou regenerado desde a abertura. Cancele esta expedição e abra outra.");
        if (expected.Count > 0)
        {
            await ledger.MoveAsync(new CustodyMove(expected.Select(e => e.VolumeId).ToList(), new HolderRef(HolderKinds.Courier, d.CourierId, d.BranchId),
                "dispatch-release", at, "dispatch", d.Id), ct);
        }
        await manifests.ActivateAsync(d.ManifestId, d.ManifestRevision, at, d.Id, ct);
        d.Status = DispatchStates.Released;
        d.ReleasedAt = at;
        Kit.Audit.Record("expedicao.release", "dispatch", d.Id,
            [new FieldChange("status", DispatchStates.Checked, DispatchStates.Released), new FieldChange("volumes", null, expected.Count.ToString(CultureInfo.InvariantCulture))],
            branchId: d.BranchId);
        await transfers.SaveAsync(ct);
        return d.Id;
    }

    /// <summary>EP-13-07. Cancela a abertura (aberta ou conferida) com motivo; não move posse.</summary>
    public async Task<Guid> CancelAsync(Guid id, long expectedVersion, ReasonInput input, CancellationToken ct)
    {
        var reason = Organizacao.OrgValidation.Text("/reason", input.Reason, 1000);
        var d = await LockedAsync(id, ct);
        OpsKit.RequireVersion(d.Version, expectedVersion);
        if (!CustodiaRules.CanCancelDispatch(d.Status)) throw Errors.State("Somente expedição aberta ou conferida pode ser cancelada.");
        Cancel(Kit, d, reason);
        await transfers.SaveAsync(ct);
        return d.Id;
    }

    internal static void Cancel(OpsKit kit, Dispatch d, string reason)
    {
        var before = d.Status;
        d.Status = DispatchStates.Canceled;
        d.CanceledAt = kit.Now;
        d.Reason = reason.Length > 1000 ? reason[..1000] : reason;
        kit.Audit.Record("expedicao.cancel", "dispatch", d.Id, [new FieldChange("status", before, DispatchStates.Canceled)], d.Reason, branchId: d.BranchId);
    }
}

/// <summary>
/// IManifestDispatchHooks (PK-08): reabertura/despublicação do romaneio cancela as expedições abertas ou conferidas.
/// Classe própria (sem depender de IManifestRelease) para não formar ciclo com o ManifestService. Não confirma a transação.
/// </summary>
public sealed class DispatchManifestHooks(CustodyKit ck, TransferService transfers) : IManifestDispatchHooks
{
    private AppDbContext Db => ck.Db;

    public async Task<int> InvalidateOpenAsync(Guid manifestId, string reason, CancellationToken ct)
    {
        var tenant = ck.Tenant;
        var open = await Db.Set<Dispatch>()
            .Where(d => d.TenantId == tenant && d.ManifestId == manifestId && (d.Status == DispatchStates.Open || d.Status == DispatchStates.Checked)).ToListAsync(ct);
        foreach (var d in open) DispatchService.Cancel(ck.Ops, d, "Romaneio invalidado: " + reason);
        if (open.Count > 0) await transfers.SaveAsync(ct);
        return open.Count;
    }
}
