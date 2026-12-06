using System.Globalization;
using System.Linq.Expressions;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Operacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Custodia;

/// <summary>
/// M12 · conciliação física (EP-12-05, EP-12-07, EP-12-08, RN-12-02). A sessão compara esperado e lido, separa
/// ausente, excedente, duplicado e avariado, bloqueia os volumes em disputa e só se encerra quando cada divergência tem
/// tratativa de supervisor (manter bloqueado, liberar, aceitar a contagem ou perda pelo M19).
/// </summary>
public sealed class ReconciliationService(CustodyKit ck, CustodyLedger ledger, TransferService transfers, IEnumerable<ICustodyLossSink> losses) // ICustodyLossSink: PK-09
{
    private OpsKit Kit => ck.Ops;
    private AppDbContext Db => ck.Db;

    public static readonly IReadOnlyDictionary<string, Expression<Func<Reconciliation, object>>> Sort =
        new Dictionary<string, Expression<Func<Reconciliation, object>>>
        {
            ["createdAt"] = r => r.CreatedAt, ["occurredAt"] = r => r.OccurredAt, ["status"] = r => r.Status,
        };

    // ================================================================== leitura

    /// <summary>EP-12-07.</summary>
    public async Task<Page<ReconciliationView>> ListAsync(PageQuery page, Guid? depotId, string? status, CancellationToken ct)
    {
        page.Validate(Sort.Keys.ToList());
        if (status is not null && !ReconciliationStates.All.Contains(status)) throw Errors.Field("/status", "invalido", "Status desconhecido.");
        var tenant = ck.Tenant;
        var query = Db.Set<Reconciliation>().AsNoTracking().Where(r => r.TenantId == tenant);
        if (depotId is { } d) query = query.Where(r => r.DepotId == d);
        if (status is not null) query = query.Where(r => r.Status == status);
        var result = await query.ToPageAsync(page, Sort, r => r.Id, r => r, ct: ct);
        var ids = result.Items.Select(r => r.Id).ToList();
        var items = await Db.Set<ReconciliationItem>().AsNoTracking().Where(i => i.TenantId == tenant && ids.Contains(i.ReconciliationId)).ToListAsync(ct);
        return new Page<ReconciliationView>(result.Items.Select(r => ToView(r, items.Where(i => i.ReconciliationId == r.Id))).ToList(), result.PageNumber,
            result.PageSize, result.Total);
    }

    public async Task<ReconciliationView> DetailAsync(Guid id, CancellationToken ct)
    {
        var tenant = ck.Tenant;
        var r = await Db.Set<Reconciliation>().AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct) ?? throw Errors.NotFound();
        var items = await Db.Set<ReconciliationItem>().AsNoTracking().Where(i => i.TenantId == tenant && i.ReconciliationId == id).ToListAsync(ct);
        return ToView(r, items);
    }

    private static readonly string[] ResultOrder = [ScanResults.Missing, ScanResults.Damaged, ScanResults.Unexpected, ScanResults.Duplicate, ScanResults.Ok];

    public static ReconciliationView ToView(Reconciliation r, IEnumerable<ReconciliationItem> items) => new(
        r.Id, r.Version, r.CreatedAt, r.UpdatedAt, r.BranchId, r.DepotId, r.Status, r.OccurredAt, r.ActorId, r.Reason,
        items.OrderBy(i => Array.IndexOf(ResultOrder, i.Result)).ThenBy(i => i.ScannedCode).ThenBy(i => i.Id)
            .Select(i => new ReconciliationItemView(i.Id, i.VolumeId, i.ScannedCode, i.Result, i.Resolution, i.Decision, i.EvidenceId)).ToList(),
        r.UnknownCount);

    // ================================================================== abertura

    /// <summary>EP-12-05. Volumes em disputa (ausente, avariado, excedente reconhecido) ficam bloqueados até a tratativa.</summary>
    public async Task<Guid> CreateAsync(ReconciliationInput input, CancellationToken ct)
    {
        var depot = await ck.DepotAsync(input.DepotId, requireActive: false, ct: ct);
        var expectedIds = input.ExpectedVolumeIds ?? [];
        var scans = input.ScannedCodes ?? [];
        var damaged = input.DamagedCodes ?? [];
        if (expectedIds.Count > CustodiaRules.MaxVolumes) throw Errors.Field("/expectedVolumeIds", "limite", $"Use até {CustodiaRules.MaxVolumes} volumes esperados.");
        if (scans.Count + damaged.Count > CustodiaRules.MaxScans) throw Errors.Field("/scannedCodes", "limite", $"Use até {CustodiaRules.MaxScans} leituras.");
        if (expectedIds.Distinct().Count() != expectedIds.Count) throw Errors.Field("/expectedVolumeIds", "duplicado", "Volume esperado repetido.");
        if (expectedIds.Count == 0 && scans.Count == 0 && damaged.Count == 0)
            throw Errors.Field("/scannedCodes", "obrigatorio", "Informe a lista esperada ou ao menos uma leitura.");
        var at = await ck.OccurredAtAsync(input.OccurredAt, ct);
        var tenant = ck.Tenant;
        var expected = await Db.Set<Volume>().AsNoTracking().Where(v => v.TenantId == tenant && expectedIds.Contains(v.Id))
            .Select(v => new { v.Id, v.Code, v.ClientId }).ToListAsync(ct);
        if (expected.Count != expectedIds.Count) throw Errors.Field("/expectedVolumeIds", "inexistente", "Volume esperado inexistente ou fora do seu alcance.");

        var cmp = CustodiaRules.Compare(expected.Select(e => new ExpectedVolume(e.Id, e.Code)).ToList(), scans, damaged);
        var extraCodes = cmp.Unexpected.Concat(cmp.Duplicates.Select(d => d.Code)).Distinct().ToList();
        var known = await Db.Set<Volume>().AsNoTracking().Where(v => v.TenantId == tenant && extraCodes.Contains(v.Code))
            .Select(v => new { v.Id, v.Code, v.ClientId }).ToDictionaryAsync(v => v.Code, StringComparer.Ordinal, ct);
        foreach (var e in expected) known.TryAdd(e.Code, e);

        var r = new Reconciliation
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = depot.BranchId, DepotId = depot.Id, OccurredAt = at,
            ActorId = Kit.Rc.RequireMembership(), UnknownCount = cmp.Invalid,
        };
        Db.Add(r);
        var items = new List<ReconciliationItem>();
        ReconciliationItem Item(string result, Guid? volumeId, Guid? clientId, string? code) => new()
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = r.BranchId, ClientId = clientId, ReconciliationId = r.Id, VolumeId = volumeId,
            ScannedCode = code, Result = result,
        };
        foreach (var (v, result) in cmp.Expected)
        {
            var e = known[v.Code];
            items.Add(Item(result, e.Id, e.ClientId, result == ScanResults.Missing ? null : v.Code));
        }
        foreach (var code in cmp.Unexpected)
        {
            if (known.TryGetValue(code, out var e)) items.Add(Item(ScanResults.Unexpected, e.Id, e.ClientId, code));
            else
            {
                // Código desconhecido: retido somente na linha da sessão (nunca em log ou auditoria).
                items.Add(Item(ScanResults.Unexpected, null, null, code));
                r.UnknownCount++;
            }
        }
        foreach (var (code, _) in cmp.Duplicates)
        {
            var e = known.GetValueOrDefault(code);
            items.Add(Item(ScanResults.Duplicate, e?.Id, e?.ClientId, code));
        }
        Db.AddRange(items);

        // Bloqueio dos volumes em disputa (ordem estável de locks).
        var disputed = items.Where(i => i.VolumeId is not null && i.Result is ScanResults.Missing or ScanResults.Damaged or ScanResults.Unexpected)
            .GroupBy(i => i.VolumeId!.Value).OrderBy(g => g.Key).ToList();
        foreach (var g in disputed)
        {
            await Kit.LockAsync("volume:" + g.Key, ct);
            var v = await Db.Set<Volume>().SingleAsync(x => x.TenantId == tenant && x.Id == g.Key, ct);
            if (VolumeStates.Terminal(v.State)) continue;
            var result = g.First().Result;
            var reason = result switch { ScanResults.Missing => BlockReasons.Missing, ScanResults.Damaged => BlockReasons.Damaged, _ => BlockReasons.Unexpected };
            var label = result switch
            {
                ScanResults.Missing => "ausente na conciliação física", ScanResults.Damaged => "avariado na conciliação física",
                _ => "excedente na conciliação física",
            };
            await ck.BlockAsync(v, reason, r.Id, at, label, ct);
        }
        var divergent = items.Count(i => i.Result != ScanResults.Ok);
        if (divergent == 0)
        {
            r.Status = ReconciliationStates.Resolved;
            r.ResolvedAt = Kit.Now;
        }
        Kit.Audit.Record("custodia.reconcile", "reconciliation", r.Id,
        [
            new FieldChange("expected", null, expected.Count.ToString(CultureInfo.InvariantCulture)),
            new FieldChange("divergent", null, divergent.ToString(CultureInfo.InvariantCulture)),
            new FieldChange("unknown", null, r.UnknownCount.ToString(CultureInfo.InvariantCulture)),
        ], branchId: r.BranchId);
        await transfers.SaveAsync(ct);
        return r.Id;
    }

    // ================================================================== tratativa

    /// <summary>
    /// EP-12-08. Cada item divergente recebe uma decisão: keep-blocked (permanece bloqueado), release (libera o bloqueio
    /// sem mover a posse), accept-count (aceita a leitura: excedente reconhecido ganha posse do depósito; avariado e
    /// duplicado registrados) ou resolve-loss (perda exige autorização do M19). A sessão encerra quando todos os itens
    /// divergentes têm tratativa.
    /// </summary>
    public async Task<Guid> ResolveAsync(Guid id, long expectedVersion, ResolveInput input, CancellationToken ct)
    {
        var reason = Organizacao.OrgValidation.Text("/reason", input.Reason, 1000);
        var resolutions = input.Items ?? [];
        if (resolutions.Count == 0) throw Errors.Field("/items", "obrigatorio", "Informe ao menos uma tratativa.");
        if (resolutions.Count > CustodiaRules.MaxScans) throw Errors.Field("/items", "limite", "Tratativas demais em um único comando.");
        await Kit.LockAsync("reconciliation:" + id, ct);
        var tenant = ck.Tenant;
        var r = await Db.Set<Reconciliation>().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct) ?? throw Errors.NotFound();
        if (!Kit.InScope(r.BranchId)) throw Errors.NotFound();
        OpsKit.RequireVersion(r.Version, expectedVersion);
        if (r.Status != ReconciliationStates.Open) throw Errors.State("A conciliação já foi encerrada.");
        var items = await Db.Set<ReconciliationItem>().Where(i => i.TenantId == tenant && i.ReconciliationId == r.Id).ToListAsync(ct);
        var depot = await Db.Depots.SingleOrDefaultAsync(d => d.TenantId == tenant && d.Id == r.DepotId, ct) ?? throw Errors.NotFound();
        var now = Kit.Now;
        var me = Kit.Rc.RequireMembership();

        var plan = new List<(ReconciliationItem Item, ResolutionInput Input, string Note, string Field)>();
        for (var n = 0; n < resolutions.Count; n++)
        {
            var res = resolutions[n];
            var field = $"/items/{n}";
            var item = items.SingleOrDefault(i => (res.ItemId is { } iid && i.Id == iid) || (res.ItemId is null && res.VolumeId is { } vid && i.VolumeId == vid && i.Result != ScanResults.Ok))
                       ?? throw Errors.Field(field + "/itemId", "inexistente", "Item inexistente nesta conciliação.");
            if (item.Result == ScanResults.Ok) throw Errors.Field(field, "invalido", "O item conferiu e não exige tratativa.");
            if (item.ResolvedAt is not null) throw Errors.State("O item já recebeu tratativa.");
            if (plan.Any(p => p.Item == item)) throw Errors.Field(field, "duplicado", "Item tratado mais de uma vez.");
            if (!Decisions.All.Contains(res.Decision)) throw Errors.Field(field + "/decision", "invalido", "Decisão desconhecida.");
            // PK-09 · resolve-loss abre a proposta de perda no M19 (evidência obrigatória); a baixa sai na aprovação.
            if (res.Decision == Decisions.ResolveLoss && item.VolumeId is not null && !losses.Any())
                throw Errors.Rule("A baixa por perda exige a aprovação do M19 (devoluções e perdas), ainda indisponível. Mantenha o volume bloqueado.");
            if (res.Decision == Decisions.ResolveLoss && item.VolumeId is not null && res.EvidenceId is null && item.EvidenceId is null)
                throw Errors.Field(field + "/evidenceId", "obrigatorio", "A proposta de perda exige evidência.");
            if (!CustodiaRules.DecisionApplies(item.Result, res.Decision, item.VolumeId is not null))
                throw Errors.Field(field + "/decision", "nao-aplicavel", "Decisão não aplicável ao resultado do item.");
            plan.Add((item, res, Organizacao.OrgValidation.Text(field + "/note", res.Note, 500), field));
        }

        foreach (var (item, res, note, field) in plan.OrderBy(p => p.Item.VolumeId))
        {
            if (res.EvidenceId is not null)
            {
                var evidence = await ck.EvidenceAsync(res.EvidenceId, "reconciliation_item", item.Id, field + "/evidenceId", ct);
                ck.Link(evidence, "reconciliation_item", item.Id);
                item.EvidenceId = evidence.Id;
            }
            if (item.VolumeId is { } volumeId)
            {
                await Kit.LockAsync("volume:" + volumeId, ct);
                var v = await Db.Set<Volume>().SingleAsync(x => x.TenantId == tenant && x.Id == volumeId, ct);
                switch (res.Decision)
                {
                    case Decisions.Release:
                        await ck.UnblockAsync(v, r.Id, now, "tratativa de conciliação (liberado)", note, ct);
                        break;
                    case Decisions.AcceptCount:
                        if (item.Result == ScanResults.Unexpected && (v.HolderKind != HolderKinds.Depot || v.HolderId != depot.Id))
                        {
                            if (v.HolderKind is not (HolderKinds.None or HolderKinds.Courier))
                                throw Errors.State($"O volume {v.Code} está sob outra posse ({v.HolderKind}); receba-o pela operação correspondente.");
                            await ledger.MoveAsync(new CustodyMove([v.Id], new HolderRef(HolderKinds.Depot, depot.Id, depot.BranchId), "reconciliation-accept", now,
                                "reconciliation", r.Id, note), new CustodyMoveOptions(AllowBlocked: true), ct);
                            ck.Use(depot, now);
                        }
                        await ck.UnblockAsync(v, r.Id, now, "tratativa de conciliação (contagem aceita)", note, ct);
                        break;
                    case Decisions.ResolveLoss:
                        // PK-09 · proposta de perda no M19; o volume segue bloqueado até a aprovação por outro supervisor.
                        foreach (var sink in losses) await sink.ProposeLossAsync(v.Id, r.Id, item.EvidenceId!.Value, note, ct);
                        break;
                }
            }
            item.Decision = res.Decision;
            item.Resolution = note;
            item.ResolvedAt = now;
            item.ResolvedBy = me;
        }

        if (items.Where(i => i.Result != ScanResults.Ok).All(i => i.ResolvedAt is not null))
        {
            r.Status = ReconciliationStates.Resolved;
            r.ResolvedAt = now;
        }
        r.Reason = reason;
        Kit.Audit.Record("custodia.resolve", "reconciliation", r.Id,
        [
            new FieldChange("resolved", null, plan.Count.ToString(CultureInfo.InvariantCulture)), new FieldChange("status", ReconciliationStates.Open, r.Status),
            new FieldChange("decisions", null, string.Join(",", plan.Select(p => p.Input.Decision).Distinct().OrderBy(x => x))),
        ], reason, branchId: r.BranchId);
        await transfers.SaveAsync(ct);
        return r.Id;
    }
}
