using System.Globalization;
using System.Linq.Expressions;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Api.Modules.Organizacao.Data;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Custodia;

/// <summary>
/// Ponto de extensão do PK-09 (M17 ocorrências): recebimento com avaria abre ocorrência na mesma transação do bloqueio.
/// Sem implementação registrada o ramo fica fechado (o volume é bloqueado e o evento registrado; a ocorrência nasce no
/// PK-09). Não confirma a transação.
/// </summary>
public interface ICustodyIncidentSink
{
    Task DamagedOnReceiptAsync(Guid volumeId, Guid shipmentId, Guid movementId, Guid depotId, DateTimeOffset occurredAt, CancellationToken ct);
}

/// <summary>
/// PK-09 · ponto de extensão do M19 (perdas): a tratativa resolve-loss da conciliação abre a proposta de baixa por perda
/// na mesma transação, com a evidência do item; o volume continua bloqueado até a aprovação por outro supervisor no M19,
/// que move a posse para Lost e libera o bloqueio. Não confirma a transação. Devolve o id da tratativa reversa.
/// </summary>
public interface ICustodyLossSink
{
    Task<Guid> ProposeLossAsync(Guid volumeId, Guid reconciliationId, Guid evidenceId, string reason, CancellationToken ct);
}

/// <summary>Apoio comum do PK-07: depósito no alcance, ocorrido pela política, evidência e projeções.</summary>
public sealed class CustodyKit(OpsKit kit, IOperationalSettings settings)
{
    public OpsKit Ops => kit;
    public AppDbContext Db => kit.Db;
    public Guid Tenant => kit.Tenant;

    /// <summary>Depósito ativo visível; fora do alcance de comando → 403.</summary>
    public async Task<Depot> DepotAsync(Guid? depotId, string field = "/depotId", bool requireActive = true, CancellationToken ct = default)
    {
        if (depotId is not { } id) throw Errors.Field(field, "obrigatorio", "Informe o depósito.");
        var tenant = Tenant;
        var depot = await Db.Depots.SingleOrDefaultAsync(d => d.TenantId == tenant && d.Id == id, ct)
                    ?? throw Errors.Field(field, "inexistente", "Depósito inexistente.");
        if (!kit.InScope(depot.BranchId)) throw Errors.Forbidden("O depósito está fora do seu alcance.");
        if (requireActive && !depot.Active) throw Errors.Rule("O depósito está inativo.");
        return depot;
    }

    /// <summary>Marca o primeiro uso operacional do depósito (RN-03-03: a filial não muda depois).</summary>
    public void Use(Depot depot, DateTimeOffset at) => depot.FirstUsedAt ??= at;

    public async Task<DateTimeOffset> OccurredAtAsync(DateTimeOffset? at, CancellationToken ct, string field = "/occurredAt")
    {
        var now = kit.Now;
        var s = await settings.ResolveAsync(now, ct);
        return CustodiaRules.OccurredAt(at, now, s.MaxBackdateHours, field);
    }

    /// <summary>Evidência de custódia: arquivo limpo da finalidade custody, enviado pelo ator ou já do mesmo dono.</summary>
    public async Task<FileAsset> EvidenceAsync(Guid? evidenceId, string ownerType, Guid? ownerId, string field, CancellationToken ct)
    {
        if (evidenceId is not { } id) throw Errors.Field(field, "obrigatorio", "Anexe a evidência.");
        var tenant = Tenant;
        var me = kit.Rc.RequireMembership();
        var f = await Db.Files.SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct)
                ?? throw Errors.Field(field, "inexistente", "Evidência inexistente.");
        if (f.Purpose != "custody") throw Errors.Field(field, "invalido", "Envie a evidência com a finalidade de custódia.");
        if (f.OwnerId is not null && (f.OwnerType != ownerType || ownerId is null || f.OwnerId != ownerId))
            throw Errors.State("A evidência já está vinculada a outro registro.");
        if (f.OwnerId is null && f.UploaderId != me) throw Errors.Field(field, "invalido", "Use uma evidência enviada por você.");
        FileService.EnsureServable(f);
        return f;
    }

    public void Link(FileAsset f, string ownerType, Guid ownerId)
    {
        if (f.OwnerId == ownerId && f.OwnerType == ownerType) return;
        f.OwnerType = ownerType;
        f.OwnerId = ownerId;
        kit.Audit.Record("file.link", "file_asset", f.Id, [new FieldChange("owner", null, $"{ownerType}:{ownerId}")], branchId: f.BranchId,
            clientId: f.ClientId);
    }

    /// <summary>Bloqueia o volume em disputa (RN-12-02) e registra no livro da encomenda.</summary>
    public async Task BlockAsync(Volume v, string reason, Guid sourceId, DateTimeOffset at, string summary, CancellationToken ct)
    {
        if (v.Blocked) return;
        v.Blocked = true;
        v.BlockReason = reason;
        v.BlockSourceId = sourceId;
        var tenant = Tenant;
        var s = await Db.Set<Shipment>().SingleAsync(x => x.TenantId == tenant && x.Id == v.ShipmentId, ct);
        kit.AppendShipmentEvent(s, "custody.blocked", at, $"Volume {v.Ordinal} ({v.Code}) bloqueado: {summary}.",
            [new FieldChangeView("blocked", "false", "true"), new FieldChangeView("blockReason", null, reason)], sourceId: sourceId);
        kit.Audit.Record("custodia.block", "volume", v.Id, [new FieldChange("blocked", "false", "true"), new FieldChange("blockReason", null, reason)],
            summary, branchId: v.HolderBranchId ?? v.BranchId, clientId: v.ClientId);
    }

    /// <summary>Libera o bloqueio (tratativa ou compensação do movimento que bloqueou).</summary>
    public async Task UnblockAsync(Volume v, Guid sourceId, DateTimeOffset at, string summary, string? reason, CancellationToken ct)
    {
        if (!v.Blocked) return;
        var before = v.BlockReason;
        v.Blocked = false;
        v.BlockReason = null;
        v.BlockSourceId = null;
        var tenant = Tenant;
        var s = await Db.Set<Shipment>().SingleAsync(x => x.TenantId == tenant && x.Id == v.ShipmentId, ct);
        kit.AppendShipmentEvent(s, "custody.unblocked", at, $"Volume {v.Ordinal} ({v.Code}) liberado: {summary}.",
            [new FieldChangeView("blocked", "true", "false"), new FieldChangeView("blockReason", before, null)], sourceId: sourceId);
        kit.Audit.Record("custodia.unblock", "volume", v.Id, [new FieldChange("blocked", "true", "false"), new FieldChange("blockReason", before, null)],
            reason, branchId: v.HolderBranchId ?? v.BranchId, clientId: v.ClientId);
    }

    public static HolderView Holder(string kind, Guid? id, Guid? branchId, string? label) => new(kind, id, branchId, label);

    public static readonly Expression<Func<Movement, MovementView>> MovementProjection = m => new MovementView(
        m.Id, m.VolumeId, new HolderView(m.FromKind, m.FromId, m.FromBranchId, m.FromLabel), new HolderView(m.ToKind, m.ToId, m.ToBranchId, m.ToLabel),
        m.Action, m.OccurredAt, m.RecordedAt, m.ActorId, m.Sequence, m.SourceType, m.SourceId, m.ReversesId, m.Reason, m.EvidenceId, false);

    public async Task<MovementView> MovementAsync(Guid movementId, CancellationToken ct)
    {
        var tenant = Tenant;
        var view = await Db.Set<Movement>().AsNoTracking().Where(m => m.TenantId == tenant && m.Id == movementId).Select(MovementProjection)
                       .SingleOrDefaultAsync(ct) ?? throw Errors.NotFound();
        var reversed = await Db.Set<Movement>().AnyAsync(m => m.TenantId == tenant && m.ReversesId == movementId, ct);
        return view with { Reversed = reversed };
    }
}

/// <summary>
/// M12 · posição de custódia, recebimento, triagem, extrato e compensação (EP-12-01..04, EP-12-06, EP-12-09). Cada
/// comando trava o volume, confere a versão (If-Match) e grava movimento, projeção, evento, auditoria e outbox juntos
/// pelo livro de custódia.
/// </summary>
public sealed class CustodyService(CustodyKit ck, CustodyLedger ledger, TransferService transfers, IEnumerable<ICustodyIncidentSink> incidents)
{
    private OpsKit Kit => ck.Ops;
    private AppDbContext Db => ck.Db;

    /// <summary>Ações que constituem recebimento físico no depósito (leitura repetida devolve o corrente).</summary>
    private static readonly string[] ReceiveActions = ["depot-receive", "transfer-receive", "reconciliation-accept"];

    private static readonly string[] DefaultStates = [VolumeStates.AtDepot, VolumeStates.WithCourier, VolumeStates.InTransfer];

    public static readonly IReadOnlyDictionary<string, Expression<Func<Volume, object>>> Sort = new Dictionary<string, Expression<Func<Volume, object>>>
    {
        ["createdAt"] = v => v.CreatedAt, ["lastMovementAt"] = v => v.LastMovementAt!, ["code"] = v => v.Code, ["state"] = v => v.State,
    };

    private static readonly IReadOnlyDictionary<string, Expression<Func<Movement, object>>> MovementSort =
        new Dictionary<string, Expression<Func<Movement, object>>> { ["occurredAt"] = m => m.OccurredAt, ["sequence"] = m => m.Sequence };

    // ================================================================== leitura

    private IQueryable<Volume> Position(Guid? branchId, Guid? depotId, Guid? holderId, Guid? clientId, bool? blocked, string? q)
    {
        var tenant = ck.Tenant;
        var query = Db.Set<Volume>().AsNoTracking().Where(v => v.TenantId == tenant);
        if (branchId is { } b) query = query.Where(v => v.HolderBranchId == b);
        if (depotId is { } d) query = query.Where(v => v.HolderKind == HolderKinds.Depot && v.HolderId == d);
        if (holderId is { } h) query = query.Where(v => v.HolderId == h);
        if (clientId is { } c) query = query.Where(v => v.ClientId == c);
        if (blocked is { } bl) query = query.Where(v => v.Blocked == bl);
        if (q is not null)
        {
            var code = q.Trim().ToUpperInvariant();
            query = query.Where(v => v.Code.StartsWith(code));
        }
        return query;
    }

    /// <summary>EP-12-01. Sem filtro de estado: volumes sob posse operacional (depósito, entregador e transferência).</summary>
    public async Task<Page<CustodyView>> ListAsync(PageQuery page, Guid? branchId, Guid? depotId, Guid? holderId, string? state, Guid? clientId,
        bool? blocked, CancellationToken ct)
    {
        var q = page.Validate(Sort.Keys.ToList());
        if (state is not null && !VolumeStates.All.Contains(state)) throw Errors.Field("/state", "invalido", "Estado de volume inválido.");
        var query = Position(branchId, depotId, holderId, clientId, blocked, q);
        query = state is null ? query.Where(v => DefaultStates.Contains(v.State)) : query.Where(v => v.State == state);
        var tenant = ck.Tenant;
        var shipments = Db.Set<Shipment>().AsNoTracking();
        return await query.ToPageAsync(page, Sort, v => v.Id, v => new CustodyView(
            v.Id, v.Version, v.CreatedAt, v.UpdatedAt, v.BranchId, v.ClientId, v.ShipmentId, v.Ordinal, v.Code, OpsKit.Dec(v.WeightKg),
            OpsKit.Dec(v.LengthCm), OpsKit.Dec(v.WidthCm), OpsKit.Dec(v.HeightCm), v.State,
            new HolderView(v.HolderKind, v.HolderId, v.HolderBranchId, v.SortingLabel), v.LastMovementAt, v.Blocked,
            v.HolderKind == HolderKinds.Depot ? v.HolderId : null, v.SortingLabel, v.BlockReason,
            shipments.Where(s => s.TenantId == tenant && s.Id == v.ShipmentId).Select(s => s.TrackingCode).FirstOrDefault()), "-lastMovementAt", ct);
    }

    /// <summary>Contadores por estado (TL-12-01) no mesmo recorte de filial/depósito/portador/cliente.</summary>
    public async Task<CustodyCounters> CountersAsync(Guid? branchId, Guid? depotId, Guid? holderId, Guid? clientId, CancellationToken ct)
    {
        var query = Position(branchId, depotId, holderId, clientId, null, null);
        var states = await query.GroupBy(v => v.State).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var blocked = await query.CountAsync(v => v.Blocked && v.State != VolumeStates.Delivered && v.State != VolumeStates.Returned && v.State != VolumeStates.Lost, ct);
        return new CustodyCounters(VolumeStates.All.ToDictionary(s => s, s => states.SingleOrDefault(x => x.Key == s)?.Count ?? 0), blocked);
    }

    /// <summary>EP-12-06. Extrato do volume visível (movimentos de terceiros fora do escopo são filtrados pela RLS).</summary>
    public async Task<Page<MovementView>> MovementsAsync(Guid volumeId, PageQuery page, CancellationToken ct)
    {
        page.Validate(MovementSort.Keys.ToList());
        var tenant = ck.Tenant;
        if (!await Db.Set<Volume>().AnyAsync(v => v.TenantId == tenant && v.Id == volumeId, ct)) throw Errors.NotFound();
        var query = Db.Set<Movement>().AsNoTracking().Where(m => m.TenantId == tenant && m.VolumeId == volumeId);
        var result = await query.ToPageAsync(page, MovementSort, m => m.Id, CustodyKit.MovementProjection, "-sequence", ct);
        var ids = result.Items.Select(i => i.Id).ToList();
        var reversed = await Db.Set<Movement>().Where(m => m.TenantId == tenant && m.ReversesId != null && ids.Contains(m.ReversesId.Value))
            .Select(m => m.ReversesId!.Value).ToListAsync(ct);
        return result with { Items = result.Items.Select(i => i with { Reversed = reversed.Contains(i.Id) }).ToList() };
    }

    public async Task<CustodyView> ViewAsync(Guid volumeId, CancellationToken ct)
    {
        var tenant = ck.Tenant;
        var v = await Db.Set<Volume>().AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == volumeId, ct) ?? throw Errors.NotFound();
        var code = await Db.Set<Shipment>().AsNoTracking().Where(s => s.TenantId == tenant && s.Id == v.ShipmentId).Select(s => s.TrackingCode).FirstOrDefaultAsync(ct);
        return ToView(v, code);
    }

    public static CustodyView ToView(Volume v, string? trackingCode) => new(
        v.Id, v.Version, v.CreatedAt, v.UpdatedAt, v.BranchId, v.ClientId, v.ShipmentId, v.Ordinal, v.Code, OpsKit.Dec(v.WeightKg), OpsKit.Dec(v.LengthCm),
        OpsKit.Dec(v.WidthCm), OpsKit.Dec(v.HeightCm), v.State, new HolderView(v.HolderKind, v.HolderId, v.HolderBranchId, v.SortingLabel),
        v.LastMovementAt, v.Blocked, v.HolderKind == HolderKinds.Depot ? v.HolderId : null, v.SortingLabel, v.BlockReason, trackingCode);

    // ================================================================== comandos

    private async Task<Volume> LockedVolumeAsync(Guid volumeId, CancellationToken ct)
    {
        await Kit.LockAsync("volume:" + volumeId, ct);
        var tenant = ck.Tenant;
        return await Db.Set<Volume>().SingleOrDefaultAsync(v => v.TenantId == tenant && v.Id == volumeId, ct) ?? throw Errors.NotFound();
    }

    /// <summary>
    /// EP-12-02 · RN-12-01. Recebimento valida filial, encomenda aceita, origem esperada e identidade. Leitura repetida
    /// da mesma operação devolve o recebimento corrente (sem novo movimento). Volume inesperado entra bloqueado
    /// (pendência fora da expedição automática); avaria bloqueia e aciona a ocorrência na mesma transação.
    /// </summary>
    public async Task<Guid> ReceiveAsync(Guid volumeId, long expectedVersion, ReceiveInput input, CancellationToken ct)
    {
        var condition = input.Condition?.Trim().ToLowerInvariant();
        if (condition is not ("ok" or "damaged")) throw Errors.Field("/condition", "invalido", "Use ok ou damaged.");
        var depot = await ck.DepotAsync(input.DepotId, ct: ct);
        var tenant = ck.Tenant;
        // Ordem de locks transferência → volume (a mesma do recebimento pela transferência, EP-13-12).
        var transferId = await Db.Set<TransferVolume>().AsNoTracking()
            .Where(i => i.TenantId == tenant && i.VolumeId == volumeId && i.Active && i.Status == TransferVolumeStates.InTransit)
            .Select(i => (Guid?)i.TransferId).FirstOrDefaultAsync(ct);
        if (transferId is { } tid) await Kit.LockAsync("transfer:" + tid, ct);
        var v = await LockedVolumeAsync(volumeId, ct);

        if (v.HolderKind == HolderKinds.Depot && v.HolderId == depot.Id)
        {
            var current = await Db.Set<Movement>().AsNoTracking()
                .Where(m => m.TenantId == tenant && m.VolumeId == v.Id && m.ReversesId == null && ReceiveActions.Contains(m.Action))
                .OrderByDescending(m => m.Sequence).Select(m => new { m.Id, m.SourceId }).FirstOrDefaultAsync(ct);
            if (current is not null && (input.SourceMovementId is null || input.SourceMovementId == current.SourceId)) return current.Id;
            throw Errors.State("O volume já está neste depósito.");
        }
        OpsKit.RequireVersion(v.Version, expectedVersion);
        var at = await ck.OccurredAtAsync(input.OccurredAt, ct);
        var s = await Db.Set<Shipment>().AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == v.ShipmentId, ct) ?? throw Errors.NotFound();
        if (s.CanceledAt is not null || s.AcceptedAt is null)
            throw Errors.Rule("Somente volumes de encomenda aceita podem ser recebidos.");
        if (input.SourceMovementId is { } src && src != v.CurrentMovementId)
            throw Errors.State("A origem informada não corresponde ao último movimento do volume. Recarregue e leia novamente.");

        if (v.HolderKind == HolderKinds.Transfer)
            return await transfers.ReceiveAtDepotAsync(v, depot, at, condition == "damaged", ct);
        if (v.HolderKind == HolderKinds.Depot)
            throw Errors.State($"O volume {v.Code} está em outro depósito. Use uma transferência entre depósitos.");

        // Origem esperada: entrega do cliente na filial comercial ou retorno de entregador da filial do depósito.
        var expected = v.HolderKind switch
        {
            HolderKinds.None => s.BranchId == depot.BranchId,
            HolderKinds.Courier => v.HolderBranchId == depot.BranchId,
            _ => true,
        };
        var moved = await ledger.MoveAsync(new CustodyMove([v.Id], new HolderRef(HolderKinds.Depot, depot.Id, depot.BranchId), "depot-receive", at,
            "custody-receive", v.CurrentMovementId), ct);
        var movementId = moved[0].MovementId;
        ck.Use(depot, at);
        if (condition == "damaged")
        {
            await ck.BlockAsync(v, BlockReasons.Damaged, movementId, at, "avaria no recebimento", ct);
            foreach (var sink in incidents) await sink.DamagedOnReceiptAsync(v.Id, v.ShipmentId, movementId, depot.Id, at, ct);
        }
        else if (!expected)
        {
            await ck.BlockAsync(v, BlockReasons.Unexpected, movementId, at, "recebimento fora da origem esperada (pendência)", ct);
        }
        await Kit.SaveAsync(ct);
        return movementId;
    }

    /// <summary>EP-12-03. Triagem altera a posição interna e preserva o depósito; repetir a mesma posição não move.</summary>
    public async Task<Guid> SortAsync(Guid volumeId, long expectedVersion, SortInput input, CancellationToken ct)
    {
        var label = CustodiaRules.SortingLabel(input.SortingLabel);
        var depot = await ck.DepotAsync(input.DepotId, ct: ct);
        var v = await LockedVolumeAsync(volumeId, ct);
        if (v.HolderKind != HolderKinds.Depot || v.HolderId != depot.Id) throw Errors.State($"O volume {v.Code} não está neste depósito.");
        if (v.SortingLabel == label && v.CurrentMovementId is { } current) return current;
        OpsKit.RequireVersion(v.Version, expectedVersion);
        var at = await ck.OccurredAtAsync(input.OccurredAt, ct);
        var moved = await ledger.MoveAsync(new CustodyMove([v.Id], new HolderRef(HolderKinds.Depot, depot.Id, depot.BranchId, label), "depot-sort", at,
            "custody-sort", null), new CustodyMoveOptions(SameDepot: true), ct);
        return moved[0].MovementId;
    }

    /// <summary>
    /// EP-12-09 · RN-12-03. Compensação do último movimento com posse atual compatível, evidência e motivo; preserva o
    /// original e grava novo movimento que restaura o holder anterior. Movimento já sucedido, já estornado, compensação
    /// ou ação com efeito downstream → 409.
    /// </summary>
    public async Task<Guid> CompensateAsync(Guid volumeId, long expectedVersion, CompensateInput input, CancellationToken ct)
    {
        var reason = Organizacao.OrgValidation.Text("/reason", input.Reason, 1000);
        if (input.MovementId is not { } movementId) throw Errors.Field("/movementId", "obrigatorio", "Informe o movimento a compensar.");
        if (input.OccurredAt is not { } at) throw Errors.Field("/occurredAt", "obrigatorio", "Informe o horário da compensação.");
        if (at > Kit.Now + CustodiaRules.FutureSkew) throw Errors.Field("/occurredAt", "futuro", "O horário não pode estar no futuro.");
        var v = await LockedVolumeAsync(volumeId, ct);
        OpsKit.RequireVersion(v.Version, expectedVersion);
        var tenant = ck.Tenant;
        var original = await Db.Set<Movement>().AsNoTracking().SingleOrDefaultAsync(m => m.TenantId == tenant && m.VolumeId == v.Id && m.Id == movementId, ct)
                       ?? throw Errors.NotFound();
        if (original.ReversesId is not null) throw Errors.State("Um lançamento compensatório não pode ser estornado.");
        if (await Db.Set<Movement>().AnyAsync(m => m.TenantId == tenant && m.ReversesId == original.Id, ct))
            throw Errors.State("Este movimento já foi compensado.");
        if (v.CurrentMovementId != original.Id)
            throw Errors.State("Somente o último movimento do volume pode ser compensado; o movimento informado já foi sucedido.");
        if (!CustodiaRules.Reversible.Contains(original.Action))
            throw Errors.State("O movimento tem efeitos em outro módulo (coleta, transferência ou romaneio). Trate a reversão no módulo de origem primeiro.");
        if (v.HolderKind != original.ToKind || v.HolderId != original.ToId)
            throw Errors.State("A posse atual do volume não corresponde ao destino do movimento.");
        var evidence = await ck.EvidenceAsync(input.EvidenceId, "movement", null, "/evidenceId", ct);
        var moved = await ledger.MoveAsync(
            new CustodyMove([v.Id], new HolderRef(original.FromKind, original.FromId, original.FromBranchId, original.FromLabel), "compensation", at,
                "compensation", original.Id, reason, evidence.Id),
            new CustodyMoveOptions(ReversesId: original.Id, AllowBlocked: true), ct);
        var movementIdNew = moved[0].MovementId;
        ck.Link(evidence, "movement", movementIdNew);
        if (v.BlockSourceId == original.Id) await ck.UnblockAsync(v, movementIdNew, at, "movimento que gerou o bloqueio foi compensado", reason, ct);
        await Kit.SaveAsync(ct);
        return movementIdNew;
    }

    public static string Count(int n) => n.ToString(CultureInfo.InvariantCulture);
}
