using System.Globalization;
using System.Linq.Expressions;
using System.Security.Cryptography;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Api.Modules.Notificacoes.Outbox;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Api.Modules.Organizacao.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LogiFlow.Api.Modules.Custodia;

/// <summary>Linha de ops.fn_transfer_depots (depósitos ativos da empresa; somente código e nome).</summary>
public sealed record TransferDepotRow(Guid DepotId, string DepotCode, string DepotName, Guid BranchId, string BranchCode, string BranchName);

/// <summary>
/// M13 · transferências entre depósitos (EP-13-08..14, RN-13-03). Escopo bilateral: a origem cria, embarca e cancela;
/// o destino recebe. Embarque move a posse depósito → transferência de todos os volumes no mesmo commit e concede o
/// manejo antecipado ao destino; a filial de execução só muda no recebimento. Faltante permanece em trânsito até a
/// chegada ou tratativa aprovada, sem baixa física implícita.
/// </summary>
public sealed class TransferService(CustodyKit ck, CustodyLedger ledger, ObjectStorage storage, OutboxPublisher outbox)
{
    public const string FilePurpose = "transfer-relation";

    private OpsKit Kit => ck.Ops;
    private AppDbContext Db => ck.Db;

    public static readonly IReadOnlyDictionary<string, Expression<Func<Transfer, object>>> Sort = new Dictionary<string, Expression<Func<Transfer, object>>>
    {
        ["createdAt"] = t => t.CreatedAt, ["number"] = t => t.Number, ["status"] = t => t.Status, ["sentAt"] = t => t.SentAt!,
    };

    // ================================================================== leitura

    /// <summary>EP-13-08. Filtro de filial em qualquer ponta; a RLS limita às transferências com uma ponta no alcance.</summary>
    public async Task<Page<TransferView>> ListAsync(PageQuery page, Guid? branchId, string? status, DateTimeOffset? from, DateTimeOffset? to,
        CancellationToken ct)
    {
        var q = page.Validate(Sort.Keys.ToList());
        if (status is not null && !TransferStates.All.Contains(status)) throw Errors.Field("/status", "invalido", "Status desconhecido.");
        var tenant = ck.Tenant;
        var query = Db.Set<Transfer>().AsNoTracking().Where(t => t.TenantId == tenant);
        if (branchId is { } b) query = query.Where(t => t.FromBranchId == b || t.ToBranchId == b);
        if (status is not null) query = query.Where(t => t.Status == status);
        if (from is { } f) query = query.Where(t => t.CreatedAt >= f);
        if (to is { } u) query = query.Where(t => t.CreatedAt < u);
        if (q is not null)
        {
            var upper = q.Trim().ToUpperInvariant();
            query = query.Where(t => t.Number.Contains(upper) ||
                                     Db.Set<TransferVolume>().Any(i => i.TenantId == t.TenantId && i.TransferId == t.Id && i.Code == upper));
        }
        var items = Db.Set<TransferVolume>().AsNoTracking();
        return await query.ToPageAsync(page, Sort, t => t.Id, t => new TransferView(
            t.Id, t.Version, t.CreatedAt, t.UpdatedAt, t.FromBranchId, t.ToBranchId, t.FromDepotId, t.ToDepotId, t.Status, t.SentAt, t.ClosedAt, t.Number,
            items.Count(i => i.TenantId == t.TenantId && i.TransferId == t.Id),
            items.Count(i => i.TenantId == t.TenantId && i.TransferId == t.Id && i.ShippedAt != null),
            items.Count(i => i.TenantId == t.TenantId && i.TransferId == t.Id && i.Status == TransferVolumeStates.Received)), ct: ct);
    }

    /// <summary>EP-13-09.</summary>
    public async Task<TransferDetail> DetailAsync(Guid id, CancellationToken ct, IReadOnlyList<Discrepancy>? receipt = null)
    {
        var tenant = ck.Tenant;
        var t = await Db.Set<Transfer>().AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct) ?? throw Errors.NotFound();
        var items = await Db.Set<TransferVolume>().AsNoTracking().Where(i => i.TenantId == tenant && i.TransferId == id).OrderBy(i => i.Code).ToListAsync(ct);
        var discrepancies = new List<Discrepancy>();
        var missing = items.Count(i => i.Status == TransferVolumeStates.InTransit);
        if (t.Status == TransferStates.Partial && missing > 0) discrepancies.Add(new Discrepancy(null, ScanResults.Missing, missing));
        var resolved = items.Count(i => i.Status == TransferVolumeStates.Resolved);
        if (resolved > 0) discrepancies.Add(new Discrepancy(null, "resolved", resolved));
        if (receipt is not null) discrepancies.AddRange(receipt);
        return new TransferDetail(t.Id, t.Version, t.CreatedAt, t.UpdatedAt, t.FromBranchId, t.ToBranchId, t.FromDepotId, t.ToDepotId, t.Status, t.SentAt,
            t.ClosedAt, t.Number, items.Count, items.Count(i => i.ShippedAt != null), items.Count(i => i.Status == TransferVolumeStates.Received),
            t.ResponsibleId, t.Reason, items.Select(i => new TransferItemView(i.VolumeId, i.Code, i.Status, i.ReceivedAt, i.Resolution)).ToList(),
            t.FileId is not null, discrepancies);
    }

    /// <summary>Depósitos ativos de todas as filiais (destino da transferência), por rotina estreita sem abrir org.depot.</summary>
    public async Task<IReadOnlyList<TransferDepotView>> DepotsAsync(CancellationToken ct) =>
        (await Db.Database.SqlQuery<TransferDepotRow>(
                $"SELECT depot_id, depot_code, depot_name, branch_id, branch_code, branch_name FROM ops.fn_transfer_depots()").ToListAsync(ct))
        .Select(r => new TransferDepotView(r.DepotId, r.DepotCode, r.DepotName, r.BranchId, r.BranchCode, r.BranchName)).ToList();

    // ================================================================== criação

    /// <summary>EP-13-10. Origem no alcance, destino distinto, responsável interno ativo e volumes no depósito de origem.</summary>
    public async Task<Guid> CreateAsync(TransferCreateInput input, CancellationToken ct)
    {
        var from = await ck.DepotAsync(input.FromDepotId, "/fromDepotId", ct: ct);
        if (input.ToDepotId is not { } toId) throw Errors.Field("/toDepotId", "obrigatorio", "Informe o depósito de destino.");
        if (toId == from.Id) throw Errors.Field("/toDepotId", "invalido", "O destino deve ser diferente da origem.");
        var to = (await DepotsAsync(ct)).SingleOrDefault(d => d.DepotId == toId)
                 ?? throw Errors.Field("/toDepotId", "inexistente", "Depósito de destino inexistente ou inativo.");
        if (input.ResponsibleId is not { } responsibleId) throw Errors.Field("/responsibleId", "obrigatorio", "Informe o responsável.");
        var tenant = ck.Tenant;
        if (!await Db.Memberships.AnyAsync(m => m.TenantId == tenant && m.Id == responsibleId && m.ClientId == null && m.Active, ct))
            throw Errors.Field("/responsibleId", "inexistente", "Responsável inexistente ou inativo.");
        var ids = input.VolumeIds ?? [];
        if (ids.Count == 0) throw Errors.Field("/volumeIds", "obrigatorio", "Selecione ao menos um volume.");
        if (ids.Count > CustodiaRules.MaxVolumes) throw Errors.Field("/volumeIds", "limite", $"Use até {CustodiaRules.MaxVolumes} volumes.");
        if (ids.Distinct().Count() != ids.Count) throw Errors.Field("/volumeIds", "duplicado", "Volume repetido na relação.");

        foreach (var id in ids.OrderBy(x => x)) await Kit.LockAsync("volume:" + id, ct);
        var volumes = await Db.Set<Volume>().AsNoTracking().Where(v => v.TenantId == tenant && ids.Contains(v.Id)).ToListAsync(ct);
        if (volumes.Count != ids.Count) throw Errors.Field("/volumeIds", "inexistente", "Volume inexistente ou fora do seu alcance.");
        var errors = new List<FieldError>();
        for (var i = 0; i < ids.Count; i++)
        {
            var v = volumes.Single(x => x.Id == ids[i]);
            if (v.HolderKind != HolderKinds.Depot || v.HolderId != from.Id)
                errors.Add(new FieldError($"/volumeIds/{i}", "fora-do-deposito", $"O volume {v.Code} não está no depósito de origem."));
            else if (v.Blocked) errors.Add(new FieldError($"/volumeIds/{i}", "bloqueado", $"O volume {v.Code} está bloqueado em disputa."));
        }
        if (errors.Count > 0) throw new ProblemException(422, "REGRA_VIOLADA", "Há volumes que não podem ser transferidos.", errors);
        await EnsureNotReservedAsync(ids, null, ct);

        var now = Kit.Now;
        var t = new Transfer
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, FromBranchId = from.BranchId, ToBranchId = to.BranchId, FromDepotId = from.Id, ToDepotId = to.DepotId,
            ResponsibleId = responsibleId, Status = TransferStates.Prepared, Number = await NextNumberAsync(from.BranchId, now, ct),
        };
        Db.Add(t);
        foreach (var v in volumes)
        {
            Db.Add(new TransferVolume
            {
                Id = Guid.CreateVersion7(), TenantId = tenant, FromBranchId = t.FromBranchId, ToBranchId = t.ToBranchId, ClientId = v.ClientId, TransferId = t.Id,
                VolumeId = v.Id, ShipmentId = v.ShipmentId, Code = v.Code,
            });
        }
        Kit.Audit.Record("expedicao.create-transfer", "transfer", t.Id,
        [
            new FieldChange("number", null, t.Number), new FieldChange("fromDepotId", null, t.FromDepotId.ToString()),
            new FieldChange("toDepotId", null, t.ToDepotId.ToString()), new FieldChange("volumes", null, volumes.Count.ToString(CultureInfo.InvariantCulture)),
        ], branchId: t.FromBranchId);
        await SaveAsync(ct);
        return t.Id;
    }

    /// <summary>Reserva exclusiva (RN-13-03): sem outra transferência ativa nem planejamento de rota ativo.</summary>
    private async Task EnsureNotReservedAsync(IReadOnlyCollection<Guid> ids, Guid? exceptTransfer, CancellationToken ct)
    {
        var tenant = ck.Tenant;
        if (await Db.Set<TransferVolume>().AnyAsync(i => i.TenantId == tenant && i.Active && ids.Contains(i.VolumeId) && i.TransferId != exceptTransfer, ct))
            throw new ProblemException(409, "RECURSO_RESERVADO", "Há volume reservado em outra transferência ativa.");
        // Índice comum de reserva (M14): reservas de rota ativas visíveis no escopo do comando.
        if (await Db.Set<RouteReservation>().AnyAsync(r => r.TenantId == tenant && r.Active && r.ResourceKind == "volume" && ids.Contains(r.ResourceId), ct))
            throw new ProblemException(409, "RECURSO_RESERVADO", "Há volume reservado em planejamento de rota ativo.");
    }

    /// <summary>TRF-{filial de origem}-{ano local}-{sequência} (sys.business_sequence).</summary>
    private async Task<string> NextNumberAsync(Guid branchId, DateTimeOffset now, CancellationToken ct)
    {
        var tenant = ck.Tenant;
        var branch = await Db.Branches.AsNoTracking().Where(b => b.TenantId == tenant && b.Id == branchId).Select(b => new { b.Code, b.Timezone }).SingleAsync(ct);
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(branch.Timezone, out var z) ? z : TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
        var year = TimeZoneInfo.ConvertTime(now, zone).Year;
        var seq = await Db.Database.SqlQuery<long>($"""
            INSERT INTO sys.business_sequence (tenant_id, branch_id, document_kind, year, last_value)
            VALUES ({tenant}, {branchId}, 'transfer', {year}, 1)
            ON CONFLICT (tenant_id, branch_id, document_kind, year)
            DO UPDATE SET last_value = sys.business_sequence.last_value + 1
            RETURNING last_value AS "Value"
            """).ToListAsync(ct);
        return $"TRF-{branch.Code}-{year}-{seq.Single():D6}";
    }

    // ================================================================== embarque

    private async Task<Transfer> LockedAsync(Guid id, CancellationToken ct)
    {
        await Kit.LockAsync("transfer:" + id, ct);
        var tenant = ck.Tenant;
        return await Db.Set<Transfer>().SingleOrDefaultAsync(t => t.TenantId == tenant && t.Id == id, ct) ?? throw Errors.NotFound();
    }

    /// <summary>
    /// EP-13-11. Conferência exata no embarque (ausente, excedente e duplicado bloqueiam a saída), posse depósito →
    /// transferência de todos os volumes, manejo antecipado do destino, relação A4 do snapshot de embarque.
    /// </summary>
    public async Task<Guid> ShipAsync(Guid id, long expectedVersion, TransferShipInput input, CancellationToken ct)
    {
        var t = await LockedAsync(id, ct);
        if (!Kit.InScope(t.FromBranchId)) throw Errors.Forbidden("Somente a filial de origem embarca a transferência.");
        OpsKit.RequireVersion(t.Version, expectedVersion);
        if (t.Status != TransferStates.Prepared) throw Errors.State("Somente transferência preparada pode ser embarcada.");
        var scans = input.ScannedCodes ?? [];
        if (scans.Count > CustodiaRules.MaxScans) throw Errors.Field("/scannedCodes", "limite", $"Use até {CustodiaRules.MaxScans} leituras.");
        var at = await ck.OccurredAtAsync(input.OccurredAt, ct);
        var tenant = ck.Tenant;
        var items = await Db.Set<TransferVolume>().Where(i => i.TenantId == tenant && i.TransferId == t.Id && i.Active).OrderBy(i => i.Code).ToListAsync(ct);
        var cmp = CustodiaRules.Compare(items.Select(i => new ExpectedVolume(i.VolumeId, i.Code)).ToList(), scans);
        if (!cmp.Exact) throw Divergent("A leitura do embarque não confere com a relação.", cmp);

        var ids = items.Select(i => i.VolumeId).ToList();
        foreach (var vid in ids.OrderBy(x => x)) await Kit.LockAsync("volume:" + vid, ct);
        var volumes = await Db.Set<Volume>().Where(v => v.TenantId == tenant && ids.Contains(v.Id)).ToListAsync(ct);
        if (volumes.Count != ids.Count) throw Errors.State("Há volume da relação fora do seu alcance.");
        var away = volumes.FirstOrDefault(v => v.HolderKind != HolderKinds.Depot || v.HolderId != t.FromDepotId);
        if (away is not null) throw Errors.State($"O volume {away.Code} não está mais no depósito de origem.");
        await EnsureNotReservedAsync(ids, t.Id, ct);

        await ledger.MoveAsync(new CustodyMove(ids, new HolderRef(HolderKinds.Transfer, t.Id, t.FromBranchId), "transfer-ship", at, "transfer", t.Id), ct);
        await GrantDestinationAsync(volumes, t.ToBranchId, at, ct);
        foreach (var i in items)
        {
            i.Status = TransferVolumeStates.InTransit;
            i.ShippedAt = at;
        }
        t.Status = TransferStates.InTransit;
        t.SentAt = at;
        t.FileId = await RenderAsync(t, items, at, ct);
        Kit.Audit.Record("expedicao.ship-transfer", "transfer", t.Id,
            [new FieldChange("status", TransferStates.Prepared, TransferStates.InTransit), new FieldChange("volumes", null, ids.Count.ToString(CultureInfo.InvariantCulture))],
            branchId: t.FromBranchId);
        // Evento na filial de quem embarca (a origem); o destino segue em toBranchId.
        outbox.Publish(new DomainEvent("transferencia.embarcada", "transfer", t.Id, t.FromBranchId, null,
            new Dictionary<string, string>
            {
                ["ref"] = t.Number, ["volumes"] = ids.Count.ToString(CultureInfo.InvariantCulture), ["toBranchId"] = t.ToBranchId.ToString(),
            }));
        await SaveAsync(ct);
        return t.Id;
    }

    /// <summary>Manejo antecipado do destino para receber (a filial de execução continua a da origem até o recebimento).</summary>
    private async Task GrantDestinationAsync(IReadOnlyList<Volume> volumes, Guid branchId, DateTimeOffset at, CancellationToken ct)
    {
        var tenant = ck.Tenant;
        var ids = volumes.Select(v => v.Id).ToList();
        var rows = await Db.Set<VolumeBranchAccess>().Where(a => a.TenantId == tenant && a.BranchId == branchId && ids.Contains(a.VolumeId)).ToListAsync(ct);
        foreach (var v in volumes)
        {
            var row = rows.SingleOrDefault(r => r.VolumeId == v.Id);
            if (row is null)
            {
                Db.Add(new VolumeBranchAccess
                {
                    Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = branchId, ClientId = v.ClientId, VolumeId = v.Id, ShipmentId = v.ShipmentId,
                    ActiveHandling = true, FirstAt = at, LastAt = at,
                });
            }
            else
            {
                row.ActiveHandling = true;
                row.LastAt = at;
            }
        }
    }

    private async Task<Guid> RenderAsync(Transfer t, IReadOnlyList<TransferVolume> items, DateTimeOffset at, CancellationToken ct)
    {
        var tenant = ck.Tenant;
        var depots = (await DepotsAsync(ct)).ToDictionary(d => d.DepotId);
        var from = depots.GetValueOrDefault(t.FromDepotId);
        var to = depots.GetValueOrDefault(t.ToDepotId);
        var tz = await Db.Branches.AsNoTracking().Where(b => b.TenantId == tenant && b.Id == t.FromBranchId).Select(b => b.Timezone).SingleAsync(ct);
        var responsible = await (from m in Db.Memberships.AsNoTracking()
                                 join a in Db.Accounts.AsNoTracking() on m.AccountId equals a.Id
                                 where m.TenantId == tenant && m.Id == t.ResponsibleId
                                 select a.Name).SingleOrDefaultAsync(ct) ?? "—";
        var shipmentIds = items.Select(i => i.ShipmentId).Distinct().ToList();
        var tracking = await Db.Set<Shipment>().AsNoTracking().Where(s => s.TenantId == tenant && shipmentIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.TrackingCode, ct);
        var now = Kit.Now;
        var pdf = TransferRenderer.Render(new TransferSheet(t.Number, from?.BranchName ?? "—", from is null ? "—" : $"{from.DepotCode} · {from.DepotName}",
            to?.BranchName ?? "—", to is null ? "—" : $"{to.DepotCode} · {to.DepotName}", responsible, OpsKit.Local(at, tz), OpsKit.Local(now, tz),
            items.Select((i, n) => new TransferSheetLine(n + 1, i.Code, tracking.GetValueOrDefault(i.ShipmentId, "—"))).ToList()));
        var fileId = Guid.CreateVersion7();
        var key = storage.KeyFor(tenant, fileId, now);
        using (var content = new MemoryStream(pdf, writable: false))
            await storage.PutAsync(storage.Files, key, content, "application/pdf", ct);
        // Sem filial no arquivo: as duas pontas autorizam pela transferência (bilateral) no download (EP-13-14).
        Db.Files.Add(new FileAsset
        {
            Id = fileId, TenantId = tenant, BranchId = null, ClientId = null, UploaderId = Kit.Rc.RequireMembership(), Purpose = FilePurpose, OwnerType = "transfer",
            OwnerId = t.Id, ObjectKey = key, Sha256 = Convert.ToHexString(SHA256.HashData(pdf)).ToLowerInvariant(), SizeBytes = pdf.Length, Mime = "application/pdf",
            SafeName = $"transferencia-{t.Number}.pdf", State = "clean",
        });
        return fileId;
    }

    // ================================================================== recebimento

    /// <summary>
    /// EP-13-12. Recebimento parcial válido, um resultado por volume; excedente fora da relação não ganha posse; leitura
    /// repetida não move de novo. Tratativa de faltante exige aprovação (custodia.resolve): o item é encerrado com
    /// divergência e o volume fica bloqueado em trânsito (sem baixa física implícita; perda segue o M19).
    /// </summary>
    public async Task<(Guid Id, IReadOnlyList<Discrepancy> Receipt)> ReceiveAsync(Guid id, long expectedVersion, TransferReceiveInput input, CancellationToken ct)
    {
        var t = await LockedAsync(id, ct);
        if (!Kit.InScope(t.ToBranchId)) throw Errors.Forbidden("Somente a filial de destino recebe a transferência.");
        OpsKit.RequireVersion(t.Version, expectedVersion);
        if (!TransferStates.Arriving(t.Status)) throw Errors.State("A transferência não está em trânsito.");
        var scans = input.ScannedCodes ?? [];
        if (scans.Count > CustodiaRules.MaxScans) throw Errors.Field("/scannedCodes", "limite", $"Use até {CustodiaRules.MaxScans} leituras.");
        var resolutions = input.Discrepancies ?? [];
        if (scans.Count == 0 && resolutions.Count == 0) throw Errors.Field("/scannedCodes", "obrigatorio", "Leia ao menos um código ou trate uma divergência.");
        if (resolutions.Count > 0 && !Kit.Rc.Has("custodia.resolve"))
            throw Errors.Forbidden("Tratar divergência de transferência exige aprovação de supervisor.");
        var at = await ck.OccurredAtAsync(input.OccurredAt, ct);
        var tenant = ck.Tenant;
        var items = await Db.Set<TransferVolume>().Where(i => i.TenantId == tenant && i.TransferId == t.Id && i.ShippedAt != null).ToListAsync(ct);
        var pending = items.Where(i => i.Status == TransferVolumeStates.InTransit).ToList();
        var cmp = CustodiaRules.Compare(pending.Select(i => new ExpectedVolume(i.VolumeId, i.Code)).ToList(), scans);
        var receipt = new List<Discrepancy>();
        var already = items.Where(i => i.Status != TransferVolumeStates.InTransit).Select(i => i.Code).ToHashSet(StringComparer.Ordinal);
        var excess = cmp.Unexpected.Where(c => !already.Contains(c)).ToList();
        var repeated = cmp.Unexpected.Count(already.Contains) + cmp.Duplicates.Sum(d => d.Extra);
        if (excess.Count > 0) receipt.Add(new Discrepancy(null, ScanResults.Unexpected, excess.Count));
        if (repeated > 0) receipt.Add(new Discrepancy(null, ScanResults.Duplicate, repeated));
        if (cmp.Invalid > 0) receipt.Add(new Discrepancy(null, "invalid", cmp.Invalid));

        var arrived = cmp.Expected.Where(e => e.Result == ScanResults.Ok).Select(e => pending.Single(i => i.VolumeId == e.Volume.VolumeId)).ToList();
        var resolvedItems = new List<(TransferVolume Item, string Note)>();
        for (var n = 0; n < resolutions.Count; n++)
        {
            var r = resolutions[n];
            var field = $"/discrepancies/{n}";
            var item = items.SingleOrDefault(i => (r.ItemId is { } iid && i.Id == iid) || (r.ItemId is null && r.VolumeId is { } vid && i.VolumeId == vid))
                       ?? throw Errors.Field(field + "/volumeId", "inexistente", "Volume fora da relação.");
            if (item.Status != TransferVolumeStates.InTransit || arrived.Contains(item))
                throw Errors.Field(field, "invalido", "Somente volume ainda em trânsito pode ser tratado.");
            var note = Organizacao.OrgValidation.Text(field + "/note", r.Note, 500);
            switch (r.Decision)
            {
                case Decisions.ResolveLoss:
                    // PK-09: a perda em trânsito é registrada no M19 (Reversa) sobre o volume mantido bloqueado.
                    throw Errors.Rule("Mantenha o volume bloqueado (keep-blocked) e registre a perda pela Reversa (M19), com evidência e aprovação de outro supervisor.");
                case Decisions.KeepBlocked:
                    break;
                default:
                    throw Errors.Field(field + "/decision", "invalido", "Em transferência, trate o faltante com keep-blocked (ou perda pelo M19).");
            }
            if (resolvedItems.Any(x => x.Item == item)) throw Errors.Field(field, "duplicado", "Volume tratado mais de uma vez.");
            resolvedItems.Add((item, note));
        }

        if (arrived.Count > 0)
        {
            var depot = await Db.Depots.SingleOrDefaultAsync(d => d.TenantId == tenant && d.Id == t.ToDepotId, ct) ?? throw Errors.NotFound();
            await ReceiveItemsAsync(t, arrived, depot, at, ct);
        }
        foreach (var (item, note) in resolvedItems)
        {
            await Kit.LockAsync("volume:" + item.VolumeId, ct);
            var v = await Db.Set<Volume>().SingleAsync(x => x.TenantId == tenant && x.Id == item.VolumeId, ct);
            item.Status = TransferVolumeStates.Resolved;
            item.Active = false;
            item.Resolution = note;
            item.ResolvedBy = Kit.Rc.RequireMembership();
            await ck.BlockAsync(v, BlockReasons.Transfer, t.Id, at, $"faltante na transferência {t.Number} tratado com divergência", ct);
        }
        var before = t.Status;
        Close(t, items, at);
        Kit.Audit.Record("expedicao.receive-transfer", "transfer", t.Id,
        [
            new FieldChange("status", before, t.Status), new FieldChange("received", null, arrived.Count.ToString(CultureInfo.InvariantCulture)),
            new FieldChange("resolved", null, resolvedItems.Count.ToString(CultureInfo.InvariantCulture)),
            new FieldChange("excess", null, excess.Count.ToString(CultureInfo.InvariantCulture)),
        ], resolvedItems.Count > 0 ? string.Join(" | ", resolvedItems.Select(x => x.Note)) : null, branchId: t.ToBranchId);
        await SaveAsync(ct);
        return (t.Id, receipt);
    }

    /// <summary>Recebimento de volume em trânsito pela estação de custódia (EP-12-02) no depósito de destino.</summary>
    public async Task<Guid> ReceiveAtDepotAsync(Volume v, Depot depot, DateTimeOffset at, bool damaged, CancellationToken ct)
    {
        var tenant = ck.Tenant;
        var item = await Db.Set<TransferVolume>().SingleOrDefaultAsync(i => i.TenantId == tenant && i.VolumeId == v.Id && i.Active && i.Status == TransferVolumeStates.InTransit, ct)
                   ?? throw Errors.State($"O volume {v.Code} não está em transferência ativa.");
        var t = await LockedAsync(item.TransferId, ct);
        if (t.ToDepotId != depot.Id) throw Errors.State($"O volume {v.Code} está em transferência para outro depósito.");
        var items = await Db.Set<TransferVolume>().Where(i => i.TenantId == tenant && i.TransferId == t.Id && i.ShippedAt != null).ToListAsync(ct);
        var tracked = items.Single(i => i.Id == item.Id);
        var moved = await ReceiveItemsAsync(t, [tracked], depot, at, ct);
        if (damaged) await ck.BlockAsync(v, BlockReasons.Damaged, moved[0].MovementId, at, "avaria no recebimento da transferência", ct);
        var before = t.Status;
        Close(t, items, at);
        Kit.Audit.Record("expedicao.receive-transfer", "transfer", t.Id,
            [new FieldChange("status", before, t.Status), new FieldChange("received", null, "1")], branchId: t.ToBranchId);
        await SaveAsync(ct);
        return moved[0].MovementId;
    }

    private async Task<IReadOnlyList<MovementRecord>> ReceiveItemsAsync(Transfer t, IReadOnlyList<TransferVolume> arrived, Depot depot, DateTimeOffset at,
        CancellationToken ct)
    {
        var moved = await ledger.MoveAsync(new CustodyMove(arrived.Select(i => i.VolumeId).ToList(), new HolderRef(HolderKinds.Depot, depot.Id, depot.BranchId),
            "transfer-receive", at, "transfer", t.Id), ct);
        ck.Use(depot, at);
        foreach (var i in arrived)
        {
            i.Status = TransferVolumeStates.Received;
            i.ReceivedAt = at;
            i.Active = false;
        }
        return moved;
    }

    private static void Close(Transfer t, IReadOnlyList<TransferVolume> items, DateTimeOffset at)
    {
        t.Status = CustodiaRules.TransferStatus(items.Select(i => i.Status).ToList());
        if (t.Status is TransferStates.Received or TransferStates.ClosedWithDiscrepancy) t.ClosedAt ??= at;
    }

    // ================================================================== cancelamento e relação

    /// <summary>EP-13-13. Apenas antes da saída: libera a reserva, mantém trilha e não move posse.</summary>
    public async Task<Guid> CancelAsync(Guid id, long expectedVersion, ReasonInput input, CancellationToken ct)
    {
        var reason = Organizacao.OrgValidation.Text("/reason", input.Reason, 1000);
        var t = await LockedAsync(id, ct);
        if (!Kit.InScope(t.FromBranchId)) throw Errors.Forbidden("Somente a filial de origem cancela a transferência.");
        OpsKit.RequireVersion(t.Version, expectedVersion);
        if (t.Status != TransferStates.Prepared) throw Errors.State("A transferência só pode ser cancelada antes da saída.");
        var tenant = ck.Tenant;
        foreach (var i in await Db.Set<TransferVolume>().Where(i => i.TenantId == tenant && i.TransferId == t.Id && i.Active).ToListAsync(ct)) i.Active = false;
        t.Status = TransferStates.Canceled;
        t.CanceledAt = Kit.Now;
        t.Reason = reason;
        Kit.Audit.Record("expedicao.cancel-transfer", "transfer", t.Id, [new FieldChange("status", TransferStates.Prepared, TransferStates.Canceled)], reason,
            branchId: t.FromBranchId);
        await SaveAsync(ct);
        return t.Id;
    }

    /// <summary>EP-13-14. Relação do embarque; antes da saída → 409. Download auditado.</summary>
    public async Task<(Transfer Transfer, FileAsset File)> AuthorizeDownloadAsync(Guid id, CancellationToken ct)
    {
        var tenant = ck.Tenant;
        var t = await Db.Set<Transfer>().AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct) ?? throw Errors.NotFound();
        if (t.FileId is not { } fileId) throw Errors.State("A relação é emitida no embarque da transferência.");
        var file = await Db.Files.AsNoTracking().SingleOrDefaultAsync(f => f.TenantId == tenant && f.Id == fileId, ct) ?? throw Errors.NotFound();
        FileService.EnsureServable(file);
        Kit.Audit.Record("expedicao.download-transfer", "transfer", t.Id, [new FieldChange("fileId", null, fileId.ToString())],
            branchId: Kit.InScope(t.FromBranchId) ? t.FromBranchId : t.ToBranchId);
        await Db.SaveChangesAsync(ct);
        return (t, file);
    }

    public async Task<Stream> OpenAsync(FileAsset file, HttpResponse res, CancellationToken ct)
    {
        var obj = await storage.OpenAsync(storage.Files, file.ObjectKey, ct);
        res.RegisterForDispose(obj);
        return obj.ResponseStream;
    }

    // ================================================================== apoio

    public static ProblemException Divergent(string detail, ScanComparison cmp)
    {
        var errors = new List<FieldError>();
        errors.AddRange(cmp.Expected.Where(e => e.Result == ScanResults.Missing).Select(e => new FieldError("/scannedCodes", "ausente", $"Volume {e.Volume.Code} não lido.")));
        if (cmp.Unexpected.Count > 0) errors.Add(new FieldError("/scannedCodes", "excedente", $"{cmp.Unexpected.Count} código(s) fora da relação."));
        if (cmp.Duplicates.Count > 0) errors.Add(new FieldError("/scannedCodes", "duplicado", $"{cmp.Duplicates.Sum(d => d.Extra)} leitura(s) repetida(s)."));
        if (cmp.Invalid > 0) errors.Add(new FieldError("/scannedCodes", "invalido", $"{cmp.Invalid} leitura(s) em formato inválido."));
        return new ProblemException(422, "CONFERENCIA_DIVERGENTE", detail, errors);
    }

    /// <summary>Salva traduzindo as restrições do PK-07 (reservas exclusivas) e as comuns do PK-04.</summary>
    public async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await Db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg)
        {
            throw Translate(pg) ?? (Exception)ex;
        }
    }

    public static ProblemException? Translate(PostgresException pg) => pg.SqlState switch
    {
        PostgresErrorCodes.UniqueViolation when pg.ConstraintName == "ux_transfer_volume_active" =>
            new ProblemException(409, "RECURSO_RESERVADO", "Há volume reservado em outra transferência ativa."),
        PostgresErrorCodes.UniqueViolation when pg.ConstraintName == "ux_dispatch_manifest_open" =>
            Errors.State("Já existe expedição aberta para este romaneio."),
        _ => OpsKit.Translate(pg, null),
    };
}
