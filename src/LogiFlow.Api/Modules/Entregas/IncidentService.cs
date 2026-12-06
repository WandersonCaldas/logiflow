using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Api.Modules.Organizacao;
using LogiFlow.Api.Modules.Roteirizacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Entregas;

/// <summary>
/// M17 · ocorrências e correções de endereço (EP-17-01..11). Uma ocorrência ativa por causa lógica (motivo) e conjunto
/// canônico de volumes; publicação ao cliente é marca independente da fase; eventos sucessivos ficam no livro da
/// encomenda (sourceId = ocorrência). Correção congela endereço anterior e proposto e só se aplica fora de rota.
/// </summary>
public sealed class IncidentService(EntregasKit k, IReasonCatalog reasons, IEligibilityService eligibility, IRouteExecution routes)
{
    private AppDbContext Db => k.Db;
    private OpsKit Ops => k.Ops;
    private static readonly string[] EvidencePurposes = ["incident", "proof"];

    /// <summary>Causa lógica das correções abertas sem ocorrência ativa (não é motivo do catálogo M25).</summary>
    public const string CorrectionReason = "CORRECAO-ENDERECO";

    private static readonly IReadOnlyDictionary<string, System.Linq.Expressions.Expression<Func<Incident, object>>> Sort =
        new Dictionary<string, System.Linq.Expressions.Expression<Func<Incident, object>>>
        {
            ["createdAt"] = i => i.CreatedAt, ["occurredAt"] = i => i.OccurredAt, ["severity"] = i => i.Severity, ["status"] = i => i.Status,
            ["updatedAt"] = i => i.UpdatedAt,
        };

    // ================================================================== leitura

    private IQueryable<Incident> Query(Guid? branchId, Guid? clientId, string? status, string? reasonCode, Guid? assigneeId, string? q)
    {
        var tenant = k.Tenant;
        var query = Db.Set<Incident>().AsNoTracking().Where(i => i.TenantId == tenant);
        if (branchId is { } b) query = query.Where(i => i.BranchId == b);
        if (clientId is { } c) query = query.Where(i => i.ClientId == c);
        if (status is not null)
        {
            if (status == "active") query = query.Where(i => i.Status != IncidentStates.Resolved);
            else if (!IncidentStates.All.Contains(status)) throw Errors.Field("/status", "invalido", "Status desconhecido.");
            else query = query.Where(i => i.Status == status);
        }
        if (reasonCode is not null) query = query.Where(i => i.ReasonCode == reasonCode.Trim().ToUpperInvariant());
        if (assigneeId is { } a) query = query.Where(i => i.AssigneeId == a);
        if (q is not null)
        {
            var upper = q.Trim().ToUpperInvariant();
            var like = "%" + q.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(i => Db.Set<Shipment>().Any(s => s.TenantId == i.TenantId && s.Id == i.ShipmentId &&
                                                                 (s.TrackingCode == upper || EF.Functions.ILike(s.Ref, like))));
        }
        return query;
    }

    /// <summary>EP-17-01.</summary>
    public async Task<Page<IncidentView>> ListAsync(PageQuery page, Guid? branchId, Guid? clientId, string? status, string? reasonCode, Guid? assigneeId,
        CancellationToken ct)
    {
        var q = page.Validate(Sort.Keys.ToList());
        var result = await Query(branchId, clientId, status, reasonCode, assigneeId, q).ToPageAsync(page, Sort, i => i.Id, i => i, ct: ct);
        var codes = await CodesAsync(result.Items.Select(i => i.ShipmentId), ct);
        return new Page<IncidentView>(result.Items.Select(i => ToView(i, codes.GetValueOrDefault(i.ShipmentId, ""))).ToList(), result.PageNumber,
            result.PageSize, result.Total);
    }

    private async Task<Dictionary<Guid, string>> CodesAsync(IEnumerable<Guid> shipmentIds, CancellationToken ct)
    {
        var tenant = k.Tenant;
        var ids = shipmentIds.Distinct().ToList();
        return await Db.Set<Shipment>().AsNoTracking().Where(s => s.TenantId == tenant && ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.TrackingCode, ct);
    }

    private static IncidentView ToView(Incident i, string code) => new(
        i.Id, i.Version, i.CreatedAt, i.UpdatedAt, i.BranchId, i.ClientId, i.ShipmentId, i.ReasonCode, i.AssigneeId, i.OccurredAt, i.Severity, i.Status,
        i.PublicMessage, i.Label, i.PublishedAt, i.VolumeIds, code);

    private async Task<Incident> LoadAsync(Guid id, bool forCommand, CancellationToken ct)
    {
        var tenant = k.Tenant;
        var i = await Db.Set<Incident>().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct) ?? throw Errors.NotFound();
        if (forCommand) await k.ShipmentAsync(i.ShipmentId, true, ct, track: false);
        return i;
    }

    /// <summary>EP-17-02.</summary>
    public async Task<IncidentDetail> DetailAsync(Guid id, CancellationToken ct)
    {
        var i = await LoadAsync(id, false, ct);
        var tenant = k.Tenant;
        var code = (await CodesAsync([i.ShipmentId], ct)).GetValueOrDefault(i.ShipmentId, "");
        var events = await Db.Set<ShipmentEvent>().AsNoTracking().Where(e => e.TenantId == tenant && e.ShipmentId == i.ShipmentId && e.SourceId == i.Id)
            .OrderBy(e => e.Sequence).ToListAsync(ct);
        var corrections = await Db.Set<AddressCorrection>().AsNoTracking().Where(c => c.TenantId == tenant && c.IncidentId == i.Id)
            .OrderByDescending(c => c.CreatedAt).ToListAsync(ct);
        var views = corrections.Select(ToCorrectionView).ToList();
        return new IncidentDetail(i.Id, i.Version, i.CreatedAt, i.UpdatedAt, i.BranchId, i.ClientId, i.ShipmentId, i.ReasonCode, i.AssigneeId, i.OccurredAt,
            i.Severity, i.Status, i.PublicMessage, i.Label, i.PublishedAt, i.VolumeIds, code, i.Notes, i.EvidenceIds, i.Resolution,
            events.Select(e => OpsKit.ToEventView(e.Id, e.Sequence, e.EventType, e.OccurredAt, e.RecordedAt, e.ActorId, e.SourceId, e.PayloadJson)).ToList(),
            views.FirstOrDefault(c => c.Status == CorrectionStates.Pending), views, i.PublicLabel, i.Category);
    }

    public static CorrectionView ToCorrectionView(AddressCorrection c) => new(
        c.Id, c.Version, c.CreatedAt, c.UpdatedAt, c.ShipmentId, c.IncidentId, OrgValidation.ToView(c.OldAddress), OrgValidation.ToView(c.ProposedAddress),
        c.Status, c.RequesterId, c.ApproverId, c.Reason, c.DecisionReason, c.DecidedAt, c.Channel);

    public static ClientCorrectionView ToClientCorrectionView(AddressCorrection c) => new(
        c.Id, c.Version, c.CreatedAt, c.UpdatedAt, c.ShipmentId, OrgValidation.ToView(c.ProposedAddress), c.Status, c.Reason, c.DecidedAt);

    public async Task<CorrectionView> CorrectionViewAsync(Guid id, CancellationToken ct)
    {
        var tenant = k.Tenant;
        var c = await Db.Set<AddressCorrection>().AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct) ?? throw Errors.NotFound();
        return ToCorrectionView(c);
    }

    public async Task<ClientCorrectionView> ClientCorrectionViewAsync(Guid id, CancellationToken ct)
    {
        var tenant = k.Tenant;
        var c = await Db.Set<AddressCorrection>().AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id && x.ClientId == Ops.Rc.ClientId, ct)
                ?? throw Errors.NotFound();
        return ToClientCorrectionView(c);
    }

    // ================================================================== abertura (EP-17-03 e insucesso do M16)

    private static string Cut(string text, int max) => text.Length > max ? text[..max] : text;

    /// <summary>
    /// Abre ou atualiza a ocorrência ativa da mesma causa lógica e conjunto de volumes (RN-17-01). Usada pelo insucesso
    /// do M16 (RN-16-02); não confirma a transação.
    /// </summary>
    public async Task<Incident> RecordAsync(Shipment s, IReadOnlyList<Volume> volumes, ReasonSnapshot reason, DateTimeOffset at, string? notes,
        IReadOnlyList<Guid> evidenceIds, Guid? sourceAttemptId, CancellationToken ct, Guid? newId = null)
    {
        var tenant = k.Tenant;
        var key = EntregasRules.VolumeKey(volumes.Select(v => v.Id));
        await Ops.LockAsync($"incident:{s.Id}:{reason.Code}:{key}", ct);
        var existing = await Db.Set<Incident>().SingleOrDefaultAsync(i => i.TenantId == tenant && i.ShipmentId == s.Id && i.ReasonCode == reason.Code &&
                                                                          i.VolumeKey == key && i.Status != IncidentStates.Resolved, ct);
        if (existing is not null)
        {
            existing.OccurredAt = at > existing.OccurredAt ? at : existing.OccurredAt;
            existing.EvidenceIds = existing.EvidenceIds.Concat(evidenceIds).Distinct().ToList();
            if (notes is not null) existing.Notes = Cut(string.IsNullOrEmpty(existing.Notes) ? notes : existing.Notes + "\n" + notes, 4000);
            existing.SourceAttemptId = sourceAttemptId ?? existing.SourceAttemptId;
            Ops.AppendShipmentEvent(s, "incident.updated", at, $"Ocorrência atualizada: {reason.Label} (nova tentativa sem sucesso).",
                [new FieldChangeView("incident", null, existing.Id.ToString())], sourceId: existing.Id);
            k.Audit.Record("ocorrencias.update", "incident", existing.Id, [new FieldChange("occurredAt", null, EntregasKit.T(at))],
                branchId: s.BranchId, clientId: s.ClientId);
            return existing;
        }
        var i = new Incident
        {
            Id = newId ?? Guid.CreateVersion7(), TenantId = tenant, BranchId = s.BranchId, ClientId = s.ClientId, ShipmentId = s.Id, ReasonCode = reason.Code,
            ReasonRevision = reason.Revision, Category = reason.Category, Label = reason.Label, PublicLabel = reason.PublicLabel,
            VolumeIds = volumes.Select(v => v.Id).Order().ToList(), VolumeKey = key, OccurredAt = at, Severity = reason.Severity,
            Status = IncidentStates.Open, Notes = notes, EvidenceIds = evidenceIds.ToList(), SourceAttemptId = sourceAttemptId,
        };
        Db.Add(i);
        Ops.AppendShipmentEvent(s, "incident.opened", at, $"Ocorrência aberta: {reason.Label} ({volumes.Count} volume(s)).",
            [new FieldChangeView("reason", null, reason.Code), new FieldChangeView("severity", null, EntregasKit.I(reason.Severity))], sourceId: i.Id);
        k.Audit.Record("ocorrencias.open", "incident", i.Id, [new FieldChange("reason", null, reason.Code), new FieldChange("volumes", null, key)],
            branchId: s.BranchId, clientId: s.ClientId);
        return i;
    }

    /// <summary>EP-17-03 · abertura manual (uma ativa por causa lógica e conjunto de volumes).</summary>
    public async Task<Incident> OpenAsync(IncidentOpenInput input, CancellationToken ct)
    {
        if (input.ShipmentId is not { } shipmentId) throw Errors.Field("/shipmentId", "obrigatorio", "Informe a encomenda.");
        var code = OrgValidation.Text("/reasonCode", input.ReasonCode, 40).ToUpperInvariant();
        var reason = await reasons.ResolveAsync(code, ct);
        if (reason is not { Active: true }) throw Errors.Field("/reasonCode", "inexistente", "Motivo inexistente ou inativo.");
        var at = await k.OccurredAsync(input.OccurredAt, ct);
        var notes = OrgValidation.OptionalText("/notes", input.Notes, 1000);
        var evidenceIds = input.EvidenceIds ?? [];
        if (evidenceIds.Count > 10) throw Errors.Field("/evidenceIds", "limite", "Anexe até 10 evidências.");
        if (evidenceIds.Distinct().Count() != evidenceIds.Count) throw Errors.Field("/evidenceIds", "duplicado", "Evidência repetida.");
        if (reason.RequiresEvidence && evidenceIds.Count == 0) throw Errors.Field("/evidenceIds", "obrigatorio", "O motivo exige evidência anexada.");
        await Ops.LockAsync("shipment-exec:" + shipmentId, ct);
        var s = await k.ShipmentAsync(shipmentId, true, ct);
        if (s.CanceledAt is not null) throw Errors.State("Encomenda cancelada não recebe ocorrência.");
        var all = await k.VolumesAsync(s.Id, ct);
        var picked = EntregasKit.Pick(all, input.VolumeIds);
        var tenant = k.Tenant;
        var key = EntregasRules.VolumeKey(picked.Select(v => v.Id));
        if (await Db.Set<Incident>().AnyAsync(i => i.TenantId == tenant && i.ShipmentId == s.Id && i.ReasonCode == reason.Code && i.VolumeKey == key &&
                                                   i.Status != IncidentStates.Resolved, ct))
            throw Errors.Duplicate("Já existe ocorrência ativa com este motivo para os mesmos volumes.");
        var files = new List<Guid>();
        var id = Guid.CreateVersion7();
        for (var n = 0; n < evidenceIds.Count; n++)
        {
            var f = await k.EvidenceAsync(evidenceIds[n], $"/evidenceIds/{n}", EvidencePurposes, "incident", id, ct);
            files.Add(f.Id);
            k.Link(f, "incident", id);
        }
        var incident = await RecordAsync(s, picked, reason, at, notes, files, null, ct, id);
        if (incident.Id != id)
        {
            // Corrida resolvida pelo lock: a ocorrência já existia (atualizada acima).
            throw Errors.Duplicate("Já existe ocorrência ativa com este motivo para os mesmos volumes.");
        }
        k.Touch(s);
        await Ops.SaveAsync(ct, "Já existe ocorrência ativa com este motivo para os mesmos volumes.");
        return incident;
    }

    // ================================================================== ações (EP-17-04, EP-17-10)

    public async Task<Incident> ActionAsync(Guid id, long expectedVersion, IncidentActionInput input, CancellationToken ct)
    {
        var action = (input.Action ?? "").Trim();
        if (!IncidentActions.All.Contains(action)) throw Errors.Field("/action", "invalido", "Use assign, publish, resolve, reopen ou await-client.");
        var note = OrgValidation.OptionalText("/note", input.Note, 1000);
        await Ops.LockAsync("incident:" + id, ct);
        var i = await LoadAsync(id, true, ct);
        OpsKit.RequireVersion(i.Version, expectedVersion);
        var next = EntregasRules.IncidentNext(i.Status, action) ?? throw Errors.State($"A ação {action} não é permitida na fase {i.Status}.");
        var s = await k.ShipmentAsync(i.ShipmentId, false, ct);
        var now = k.Now;
        var before = i.Status;
        var changes = new List<FieldChange> { new("status", before, next) };
        string summary;
        string? auditReason = note;
        switch (action)
        {
            case IncidentActions.Assign:
            {
                if (input.AssigneeId is not { } assignee) throw Errors.Field("/assigneeId", "obrigatorio", "Informe o responsável.");
                var tenant = k.Tenant;
                if (!await Db.Memberships.AsNoTracking().AnyAsync(m => m.TenantId == tenant && m.Id == assignee && m.Active && m.ClientId == null, ct))
                    throw Errors.Field("/assigneeId", "inexistente", "Responsável inexistente ou inativo.");
                changes.Add(new FieldChange("assignee", i.AssigneeId?.ToString(), assignee.ToString()));
                i.AssigneeId = assignee;
                summary = "Ocorrência atribuída para análise.";
                break;
            }
            case IncidentActions.Publish:
            {
                var message = OrgValidation.Text("/publicMessage", input.PublicMessage, 1000);
                changes.Add(new FieldChange("publicMessage", i.PublicMessage is null ? null : "anterior", "publicada"));
                i.PublicMessage = message;
                i.PublishedAt = now;
                summary = "Versão sanitizada publicada ao cliente.";
                Ops.AppendShipmentEvent(s, "incident.published", now, summary, [new FieldChangeView("incident", null, i.Id.ToString())],
                    new OpsKit.PublicData(i.PublicLabel ?? "Ocorrência na entrega", message, s.DestinationAddress.Municipality,
                        i.Status == IncidentStates.AwaitingClient ? "Responder à transportadora" : null), i.Id);
                await k.NotifyAsync("ocorrencia.publicada", "incident", i.Id, s, i.PublicLabel ?? "Ocorrência na entrega", ct);
                summary = "";
                break;
            }
            case IncidentActions.Resolve:
            {
                var resolution = OrgValidation.Text("/resolution", input.Resolution, 1000);
                i.Resolution = resolution;
                i.ResolvedAt = now;
                changes.Add(new FieldChange("resolution", null, resolution));
                summary = $"Ocorrência resolvida: {resolution}";
                auditReason = resolution;
                break;
            }
            case IncidentActions.Reopen:
            {
                var reason = OrgValidation.Text("/reason", input.Reason, 1000);
                i.ResolvedAt = null;
                i.Resolution = null;
                summary = $"Ocorrência reaberta: {reason}";
                auditReason = reason;
                var tenant = k.Tenant;
                if (await Db.Set<Incident>().AnyAsync(x => x.TenantId == tenant && x.Id != i.Id && x.ShipmentId == i.ShipmentId && x.ReasonCode == i.ReasonCode &&
                                                           x.VolumeKey == i.VolumeKey && x.Status != IncidentStates.Resolved, ct))
                    throw Errors.State("Já existe outra ocorrência ativa com o mesmo motivo e volumes.");
                break;
            }
            default:
            {
                summary = "Aguardando retorno do cliente.";
                if (input.PublicMessage is not null)
                {
                    var message = OrgValidation.Text("/publicMessage", input.PublicMessage, 1000);
                    i.PublicMessage = message;
                    i.PublishedAt = now;
                    Ops.AppendShipmentEvent(s, "incident.published", now, "Pedido de retorno publicado ao cliente.",
                        [new FieldChangeView("incident", null, i.Id.ToString())],
                        new OpsKit.PublicData(i.PublicLabel ?? "Ocorrência na entrega", message, s.DestinationAddress.Municipality, "Responder à transportadora"), i.Id);
                    await k.NotifyAsync("ocorrencia.publicada", "incident", i.Id, s, i.PublicLabel ?? "Ocorrência na entrega", ct);
                }
                break;
            }
        }
        i.Status = next;
        if (note is not null) i.Notes = Cut(string.IsNullOrEmpty(i.Notes) ? note : i.Notes + "\n" + note, 4000);
        if (summary.Length > 0)
            Ops.AppendShipmentEvent(s, "incident." + action, now, note is null ? summary : $"{summary} Nota interna registrada.",
                [new FieldChangeView("status", before, next)], sourceId: i.Id);
        k.Audit.Record("ocorrencias." + action, "incident", i.Id, changes, auditReason, branchId: i.BranchId, clientId: i.ClientId);
        await Ops.SaveAsync(ct, "Já existe outra ocorrência ativa com o mesmo motivo e volumes.");
        return i;
    }

    // ================================================================== portal do cliente (EP-17-05, EP-17-06)

    public async Task<Page<ClientIncidentView>> ListClientAsync(PageQuery page, string? status, DateTimeOffset? from, DateTimeOffset? to, bool? needsAction,
        CancellationToken ct)
    {
        var q = page.Validate(Sort.Keys.ToList());
        var query = Query(null, Ops.Rc.RequireClient(), status, null, null, q).Where(i => i.PublishedAt != null);
        if (from is { } f) query = query.Where(i => i.OccurredAt >= f);
        if (to is { } t) query = query.Where(i => i.OccurredAt < t);
        if (needsAction is true) query = query.Where(i => i.Status == IncidentStates.AwaitingClient);
        if (needsAction is false) query = query.Where(i => i.Status != IncidentStates.AwaitingClient);
        var result = await query.ToPageAsync(page, Sort, i => i.Id, i => i, ct: ct);
        var views = await ClientViewsAsync(result.Items, false, ct);
        return new Page<ClientIncidentView>(views, result.PageNumber, result.PageSize, result.Total);
    }

    public async Task<ClientIncidentView> ClientViewAsync(Guid id, CancellationToken ct)
    {
        var tenant = k.Tenant;
        var clientId = Ops.Rc.RequireClient();
        var i = await Db.Set<Incident>().AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id && x.ClientId == clientId && x.PublishedAt != null, ct)
                ?? throw Errors.NotFound();
        return (await ClientViewsAsync([i], true, ct))[0];
    }

    private async Task<List<ClientIncidentView>> ClientViewsAsync(IReadOnlyList<Incident> items, bool timeline, CancellationToken ct)
    {
        var tenant = k.Tenant;
        var sids = items.Select(i => i.ShipmentId).Distinct().ToList();
        var ships = await Db.Set<Shipment>().AsNoTracking().Where(s => s.TenantId == tenant && sids.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => new { s.TrackingCode, s.Ref }, ct);
        var ids = items.Select(i => i.Id).ToList();
        var events = timeline
            ? await Db.Set<ShipmentEvent>().AsNoTracking().Where(e => e.TenantId == tenant && e.SourceId != null && ids.Contains(e.SourceId.Value) && e.PublicJson != null)
                .OrderBy(e => e.Sequence).ToListAsync(ct)
            : [];
        return items.Select(i => new ClientIncidentView(i.Id, i.Version, i.CreatedAt, i.UpdatedAt, i.ShipmentId, i.OccurredAt, i.Status,
            i.PublicLabel ?? "Ocorrência na entrega", i.PublicMessage ?? "", i.Status == IncidentStates.AwaitingClient,
            events.Where(e => e.SourceId == i.Id).Select(e => OpsKit.ToClientEventView(e.EventType, e.OccurredAt, e.PublicJson!)).ToList(),
            ships.TryGetValue(i.ShipmentId, out var sh) ? sh.TrackingCode : "", sh?.Ref ?? "")).ToList();
    }

    // ================================================================== correções de endereço (EP-17-07..09, EP-17-11)

    /// <summary>EP-17-07 (admin) e EP-17-08 (cliente): uma pendente por encomenda; congela anterior e proposta.</summary>
    public async Task<AddressCorrection> RequestCorrectionAsync(Guid shipmentId, CorrectionInput input, CancellationToken ct)
    {
        var proposed = OrgValidation.Address("/address", input.Address);
        var reason = OrgValidation.Text("/reason", input.Reason, 1000);
        await Ops.LockAsync("shipment-exec:" + shipmentId, ct);
        var s = await k.ShipmentAsync(shipmentId, true, ct);
        if (Ops.ClientPortal && s.ClientId != Ops.Rc.ClientId) throw Errors.NotFound();
        if (s.CanceledAt is not null || !EntregasRules.ShipmentActive(s.TrackingState) && s.TrackingState != ShipmentStates.Requested)
            throw Errors.State("Encomenda encerrada ou cancelada exige compensação aplicável ou novo pedido.");
        var tenant = k.Tenant;
        if (await Db.Set<AddressCorrection>().AnyAsync(c => c.TenantId == tenant && c.ShipmentId == s.Id && c.Status == CorrectionStates.Pending, ct))
            throw Errors.Duplicate("Já existe correção de endereço pendente para esta encomenda.");
        var all = await k.VolumesAsync(s.Id, ct);
        var open = all.Where(v => !VolumeStates.Terminal(v.State)).ToList();
        if (open.Count == 0) throw Errors.State("Todos os volumes já têm desfecho; a correção não se aplica.");
        var now = k.Now;
        var incident = await Db.Set<Incident>().Where(i => i.TenantId == tenant && i.ShipmentId == s.Id && i.Status != IncidentStates.Resolved &&
                                                           (i.ReasonCode == CorrectionReason || i.Category == "delivery"))
            .OrderByDescending(i => i.ReasonCode == CorrectionReason).ThenByDescending(i => i.CreatedAt).FirstOrDefaultAsync(ct);
        incident ??= await RecordAsync(s, open,
            new ReasonSnapshot(Guid.Empty, CorrectionReason, 0, "delivery", 1, "Correção de endereço solicitada", "Correção de endereço em análise", false, false, true),
            now, null, [], null, ct);
        var c = new AddressCorrection
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = s.BranchId, ClientId = s.ClientId, ShipmentId = s.Id, IncidentId = incident.Id,
            OldAddress = Clone(s.DestinationAddress), ProposedAddress = proposed, Status = CorrectionStates.Pending, RequesterId = Ops.Rc.RequireMembership(),
            Channel = Ops.ClientPortal ? "client" : "admin", Reason = reason,
            ContactKeys = EntregasPrivacy.Keys(tenant, s.DestinationEmail, s.DestinationPhone),
        };
        Db.Add(c);
        Ops.AppendShipmentEvent(s, "address.correction-requested", now,
            $"Correção de endereço solicitada ({c.Channel}): {proposed.Municipality}/{proposed.Uf}.",
            [new FieldChangeView("correction", null, c.Id.ToString())],
            new OpsKit.PublicData("Correção de endereço em análise", null, s.DestinationAddress.Municipality), incident.Id);
        k.Audit.Record(Ops.ClientPortal ? "ocorrencias.request-client" : "ocorrencias.request", "address_correction", c.Id,
            [new FieldChange("status", null, CorrectionStates.Pending), new FieldChange("incident", null, incident.Id.ToString())], reason,
            branchId: s.BranchId, clientId: s.ClientId);
        k.Touch(s);
        await Ops.SaveAsync(ct, "Já existe correção de endereço pendente para esta encomenda.");
        return c;
    }

    private static Address Clone(Address a) => new()
    {
        Cep = a.Cep, Uf = a.Uf, Municipality = a.Municipality, IbgeCode = a.IbgeCode, Street = a.Street, Number = a.Number, Complement = a.Complement,
        District = a.District, Lat = a.Lat, Lng = a.Lng,
    };

    /// <summary>
    /// EP-17-09 · decisão da supervisão. Aprovação exige carga fora de rota (sem volume com entregador nem parada em
    /// execução), revalida cobertura, exige ciência do recálculo de preço (ajuste financeiro em documento próprio do
    /// PK-10), aplica o novo endereço e cancela documentos operacionais ativos para reemissão (RN-17-03).
    /// </summary>
    public async Task<AddressCorrection> DecideCorrectionAsync(Guid id, long expectedVersion, CorrectionDecisionInput input, CancellationToken ct)
    {
        var decision = (input.Decision ?? "").Trim();
        if (decision is not ("approve" or "reject")) throw Errors.Field("/decision", "invalido", "Use approve ou reject.");
        var reason = OrgValidation.Text("/reason", input.Reason, 1000);
        var tenant = k.Tenant;
        var c = await Db.Set<AddressCorrection>().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct) ?? throw Errors.NotFound();
        await Ops.LockAsync("shipment-exec:" + c.ShipmentId, ct);
        await Db.Entry(c).ReloadAsync(ct);
        var s = await k.ShipmentAsync(c.ShipmentId, true, ct);
        OpsKit.RequireVersion(c.Version, expectedVersion);
        if (c.Status != CorrectionStates.Pending) throw Errors.State("A correção já foi decidida.");
        var now = k.Now;
        var me = Ops.Rc.RequireMembership();
        if (decision == "reject")
        {
            c.Status = CorrectionStates.Rejected;
            c.ApproverId = me;
            c.DecisionReason = reason;
            c.DecidedAt = now;
            Ops.AppendShipmentEvent(s, "address.correction-rejected", now, $"Correção de endereço recusada: {reason}",
                [new FieldChangeView("status", CorrectionStates.Pending, CorrectionStates.Rejected)],
                new OpsKit.PublicData("Correção de endereço não aprovada", null, s.DestinationAddress.Municipality), c.IncidentId);
            k.Audit.Record("ocorrencias.decide", "address_correction", c.Id, [new FieldChange("status", CorrectionStates.Pending, CorrectionStates.Rejected)],
                reason, branchId: c.BranchId, clientId: c.ClientId);
            k.Touch(s);
            await Ops.SaveAsync(ct);
            return c;
        }

        if (s.CanceledAt is not null || !EntregasRules.ShipmentActive(s.TrackingState) && s.TrackingState != ShipmentStates.Requested)
            throw Errors.State("Encomenda encerrada ou cancelada exige compensação aplicável ou novo pedido.");
        var volumes = await k.VolumesAsync(s.Id, ct);
        if (volumes.Any(v => v.HolderKind is HolderKinds.Courier or HolderKinds.Transfer))
            throw Errors.State("Há volume em rota ou transferência; aguarde o retorno ao controle administrativo para aplicar a correção.");
        if (await routes.ActiveStopForShipmentAsync(s.Id, ct) is { Status: StopStates.Planned })
            throw Errors.State("A encomenda tem parada em romaneio em execução; libere a parada antes de aplicar a correção.");
        if (input.RepriceAcknowledged is not true)
            throw Errors.Rule("Confirme a ciência do recálculo de preço e prazo (repriceAcknowledged): o ajuste financeiro segue em documento próprio.");
        var volumeInputs = volumes.Select(v => new VolumeInput(v.Ordinal, OpsKit.Dec(v.WeightKg), OpsKit.Dec(v.LengthCm), OpsKit.Dec(v.WidthCm),
            OpsKit.Dec(v.HeightCm))).ToList();
        var window = s.WindowStart is { } ws && s.WindowEnd is { } we ? new WindowInput(ws, we) : null;
        var elig = await eligibility.CheckAsync(new EligibilityRequest(s.ClientId, s.BranchId, ShipmentService.ToInput(c.ProposedAddress), s.ServiceId,
            volumeInputs, null, "delivery", window), false, ct);
        if (!elig.Eligible)
        {
            var onlyCoverage = elig.Fields.All(f => f.Code is "fora-cobertura" or "excecao-disponivel");
            if (input.Exception is not { } ex || !onlyCoverage || !elig.Fields.Any(f => f.Code == "excecao-disponivel"))
                throw new ProblemException(422, elig.Code ?? "REGRA_VIOLADA",
                    elig.Code == "FORA_COBERTURA" ? "O endereço proposto está fora da área de atendimento." : "O endereço proposto não atende às regras do serviço.",
                    elig.Fields);
            if (ex.DueAt is not { } due || due < now) throw Errors.Field("/exception/dueAt", "invalido", "Informe prazo explícito futuro para a exceção.");
            s.ExceptionReason = OrgValidation.Text("/exception/reason", ex.Reason, 1000);
            s.ExceptionDueAt = due;
            s.ExceptionApprovedBy = me;
        }
        else if (input.Exception is not null) throw Errors.Field("/exception", "desnecessaria", "O endereço proposto está coberto; não registre exceção.");

        var old = s.DestinationAddress.Municipality;
        s.DestinationAddress = Clone(c.ProposedAddress);
        s.AreaId = elig.AreaId ?? s.AreaId;
        var docs = await Db.Set<OperationalDocument>().Where(d => d.TenantId == tenant && d.ShipmentId == s.Id && (d.Status == "active" || d.Status == "pending"))
            .ToListAsync(ct);
        foreach (var d in docs)
        {
            d.Status = "canceled";
            d.Reason = "Endereço de destino corrigido; reemita o documento.";
        }
        c.Status = CorrectionStates.Approved;
        c.ApproverId = me;
        c.DecisionReason = reason;
        c.DecidedAt = now;
        c.RepriceAcknowledged = true;
        Ops.AppendShipmentEvent(s, "address.correction-approved", now,
            $"Endereço de destino corrigido ({old} → {c.ProposedAddress.Municipality}); {docs.Count} documento(s) operacional(is) cancelado(s) para reemissão.",
            [new FieldChangeView("destination", old, c.ProposedAddress.Municipality)],
            new OpsKit.PublicData("Endereço de entrega atualizado", null, c.ProposedAddress.Municipality), c.IncidentId);
        k.Audit.Record("ocorrencias.decide", "address_correction", c.Id,
        [
            new FieldChange("status", CorrectionStates.Pending, CorrectionStates.Approved), new FieldChange("documents", null, EntregasKit.I(docs.Count)),
            new FieldChange("exception", null, s.ExceptionReason is null ? "false" : "true"),
        ], reason, branchId: c.BranchId, clientId: c.ClientId);
        k.Touch(s);
        await Ops.SaveAsync(ct);
        return c;
    }

    /// <summary>EP-17-11 · propostas da própria encomenda (sem identificadores do aprovador).</summary>
    public async Task<Page<ClientCorrectionView>> ListClientCorrectionsAsync(Guid shipmentId, PageQuery page, CancellationToken ct)
    {
        page.Validate(["createdAt"]);
        var s = await k.ShipmentAsync(shipmentId, false, ct, track: false);
        if (s.ClientId != Ops.Rc.ClientId) throw Errors.NotFound();
        var tenant = k.Tenant;
        var sort = new Dictionary<string, System.Linq.Expressions.Expression<Func<AddressCorrection, object>>> { ["createdAt"] = c => c.CreatedAt };
        if (page.Sort is null) page.Sort = "-createdAt";
        var result = await Db.Set<AddressCorrection>().AsNoTracking().Where(c => c.TenantId == tenant && c.ShipmentId == s.Id)
            .ToPageAsync(page, sort, c => c.Id, c => c, ct: ct);
        return new Page<ClientCorrectionView>(result.Items.Select(ToClientCorrectionView).ToList(), result.PageNumber, result.PageSize, result.Total);
    }
}

/// <summary>Lote de ocorrências (EP-17-10): itens assign/resolve com o payload de ação.</summary>
public sealed class IncidentBatchJob : IJobHandler
{
    public const string KindName = "ocorrencias.lote";
    public static readonly IReadOnlyDictionary<string, string> Actions = new Dictionary<string, string>
    {
        ["assign"] = "ocorrencias.manage", ["resolve"] = "ocorrencias.manage",
    };
    public string Kind => KindName;
    public string Label => "Lote de ocorrências";
    public string? AdminCapability => "ocorrencias.manage";
    public string? ClientCapability => null;
    public TimeSpan ResultTtl => TimeSpan.FromDays(7);

    public Task ExecuteAsync(JobContext ctx, CancellationToken ct) => Bulk.RunAsync(ctx, Actions, async (sp, item) =>
    {
        var svc = sp.GetRequiredService<IncidentService>();
        var p = item.Payload is { ValueKind: System.Text.Json.JsonValueKind.Object } ? Bulk.Payload<IncidentActionInput>(item) : new IncidentActionInput(item.Action, null, null, null, null, null);
        var input = p with { Action = item.Action };
        return (await svc.ActionAsync(item.Id, item.Version, input, ct)).Id;
    }, ct);
}

/// <summary>
/// PK-07 → PK-09 (<see cref="Custodia.ICustodyIncidentSink"/>): avaria no recebimento abre (ou atualiza) a ocorrência de
/// custódia do volume na mesma transação do bloqueio. Motivo padrão provisório: código AVARIA do M25; sem cadastro ativo,
/// usa um retrato fixo de categoria custody (severidade 3), para que a avaria nunca fique sem tratativa.
/// </summary>
public sealed class CustodyIncidentSink(EntregasKit k, IReasonCatalog reasons, IncidentService incidents) : Custodia.ICustodyIncidentSink
{
    public const string DamageReason = "AVARIA";

    public async Task DamagedOnReceiptAsync(Guid volumeId, Guid shipmentId, Guid movementId, Guid depotId, DateTimeOffset occurredAt, CancellationToken ct)
    {
        var reason = await reasons.ResolveAsync(DamageReason, ct);
        if (reason is not { Active: true })
            reason = new ReasonSnapshot(Guid.Empty, DamageReason, 0, "custody", 3, "Avaria no recebimento", "Volume avariado", false, false, true);
        var s = await k.ShipmentAsync(shipmentId, true, ct);
        var v = (await k.VolumesAsync(s.Id, ct)).Single(x => x.Id == volumeId);
        await incidents.RecordAsync(s, [v], reason, occurredAt, $"Avaria registrada no recebimento (movimento {movementId}, depósito {depotId}).", [], null, ct);
    }
}
