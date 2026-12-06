using System.Text.Json;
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
/// M16 · entregas e tentativas (EP-16-01..07). Resultado reconciliado com a custódia (M12 via ICustodyLedger), com o
/// comprovante (M18), com a parada do romaneio em execução (PK-08 via IRouteExecution) e com o relógio de SLA.
/// </summary>
public sealed class DeliveryService(
    EntregasKit k, ICustodyLedger ledger, IRouteExecution routes, ProofService proofs, IncidentService incidents, IReasonCatalog reasons,
    CustodyCompensation compensation, IExecutionFinancialGuard financial)
{
    private AppDbContext Db => k.Db;
    private OpsKit Ops => k.Ops;
    private static readonly string[] EvidencePurposes = ["incident", "proof"];

    private static readonly IReadOnlyDictionary<string, System.Linq.Expressions.Expression<Func<Shipment, object>>> Sort =
        new Dictionary<string, System.Linq.Expressions.Expression<Func<Shipment, object>>>
        {
            ["createdAt"] = s => s.CreatedAt, ["dueAt"] = s => s.DueAt!, ["ref"] = s => s.Ref, ["trackingState"] = s => s.TrackingState,
        };

    private static readonly string[] Closed = [ShipmentStates.Delivered, ShipmentStates.Returned, ShipmentStates.ClosedPartially, ShipmentStates.Canceled];

    // ================================================================== leitura (EP-16-01, EP-16-02, EP-16-06)

    private sealed record StopHit(Guid ShipmentId, Guid StopId, Guid ManifestId, Guid CourierId);

    private async Task<List<StopHit>> ActiveStopsAsync(IReadOnlyCollection<Guid> shipmentIds, CancellationToken ct)
    {
        var tenant = k.Tenant;
        return await (from st in Db.Set<Stop>().AsNoTracking()
                      join m in Db.Set<Manifest>().AsNoTracking() on new { st.TenantId, st.RouteId } equals new { m.TenantId, m.RouteId }
                      join r in Db.Set<Roteirizacao.Route>().AsNoTracking() on new { st.TenantId, Id = st.RouteId } equals new { r.TenantId, r.Id }
                      where st.TenantId == tenant && st.ShipmentId != null && shipmentIds.Contains(st.ShipmentId.Value) &&
                            st.Kind == StopKinds.Delivery && m.Status == ManifestStates.Executing
                      select new StopHit(st.ShipmentId!.Value, st.Id, m.Id, r.CourierId)).ToListAsync(ct);
    }

    /// <summary>EP-16-01 · encomendas aceitas (fila de entregas), por data de prazo, entregador e estado.</summary>
    public async Task<Page<DeliveryView>> ListAsync(PageQuery page, Guid? branchId, Guid? clientId, DateTimeOffset? from, DateTimeOffset? to,
        Guid? courierId, string? status, CancellationToken ct)
    {
        var q = page.Validate(Sort.Keys.ToList());
        var tenant = k.Tenant;
        var now = k.Now;
        var query = Db.Set<Shipment>().AsNoTracking().Where(s => s.TenantId == tenant && s.AcceptedAt != null && s.CanceledAt == null);
        if (branchId is { } b) query = query.Where(s => s.BranchId == b);
        if (clientId is { } c) query = query.Where(s => s.ClientId == c);
        if (from is { } f) query = query.Where(s => s.DueAt >= f);
        if (to is { } t) query = query.Where(s => s.DueAt < t);
        if (status is not null)
        {
            if (status == "late") query = query.Where(s => s.DueAt != null && s.DueAt < now && !Closed.Contains(s.TrackingState));
            else if (status == "pending") query = query.Where(s => !Closed.Contains(s.TrackingState));
            else if (!ShipmentStates.All.Contains(status)) throw Errors.Field("/status", "invalido", "Status desconhecido.");
            else query = query.Where(s => s.TrackingState == status);
        }
        if (courierId is { } cid)
        {
            query = query.Where(s =>
                Db.Set<Volume>().Any(v => v.TenantId == s.TenantId && v.ShipmentId == s.Id && v.HolderKind == HolderKinds.Courier && v.HolderId == cid) ||
                (from st in Db.Set<Stop>()
                 join m in Db.Set<Manifest>() on new { st.TenantId, st.RouteId } equals new { m.TenantId, m.RouteId }
                 join r in Db.Set<Roteirizacao.Route>() on new { st.TenantId, Id = st.RouteId } equals new { r.TenantId, r.Id }
                 where st.TenantId == s.TenantId && st.ShipmentId == s.Id && m.Status == ManifestStates.Executing && r.CourierId == cid
                 select st.Id).Any());
        }
        if (q is not null)
        {
            var like = "%" + q.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            var upper = q.Trim().ToUpperInvariant();
            query = query.Where(s => EF.Functions.ILike(s.Ref, like) || s.TrackingCode == upper ||
                                     Db.Set<Volume>().Any(v => v.TenantId == s.TenantId && v.ShipmentId == s.Id && v.Code == upper));
        }
        var result = await query.ToPageAsync(page, Sort, s => s.Id, s => s, ct: ct);
        var views = await ViewsAsync(result.Items, ct);
        return new Page<DeliveryView>(views, result.PageNumber, result.PageSize, result.Total);
    }

    private async Task<List<DeliveryView>> ViewsAsync(IReadOnlyList<Shipment> rows, CancellationToken ct)
    {
        var tenant = k.Tenant;
        var ids = rows.Select(r => r.Id).ToList();
        var states = (await Db.Set<Volume>().AsNoTracking().Where(v => v.TenantId == tenant && ids.Contains(v.ShipmentId))
            .Select(v => new { v.ShipmentId, v.State }).ToListAsync(ct)).ToLookup(x => x.ShipmentId, x => x.State);
        var attempts = await AttemptCountsAsync(ids, ct);
        var stops = (await ActiveStopsAsync(ids, ct)).GroupBy(x => x.ShipmentId).ToDictionary(g => g.Key, g => g.First());
        return rows.Select(s =>
        {
            var st = stops.GetValueOrDefault(s.Id);
            var vs = states[s.Id].ToList();
            return new DeliveryView(s.Id, s.Version, s.CreatedAt, s.UpdatedAt, s.BranchId, s.ClientId, s.Ref, s.TrackingCode, s.ServiceId,
                OpsKit.Window(s.WindowStart, s.WindowEnd), s.AcceptedAt, s.DueAt, s.TrackingState, s.DestinationAddress.Municipality,
                OperacaoRules.Counts(vs), Flags(s), attempts.GetValueOrDefault(s.Id), st?.ManifestId, st?.CourierId, st?.StopId);
        }).ToList();
    }

    private IReadOnlyList<string> Flags(Shipment s)
    {
        var flags = new List<string>();
        if (s.DueAt is { } due && due < k.Now && !Closed.Contains(s.TrackingState)) flags.Add("late");
        if (s.ExceptionReason is not null) flags.Add("coverage-exception");
        return flags;
    }

    /// <summary>Tentativas vigentes por encomenda (sucesso/insucesso com algum volume não compensado).</summary>
    private async Task<Dictionary<Guid, int>> AttemptCountsAsync(List<Guid> ids, CancellationToken ct)
    {
        var tenant = k.Tenant;
        return await Db.Set<DeliveryAttempt>().AsNoTracking()
            .Where(a => a.TenantId == tenant && ids.Contains(a.ShipmentId) && a.Outcome != AttemptOutcomes.Reversal &&
                        Db.Set<AttemptVolume>().Any(v => v.TenantId == tenant && v.AttemptId == a.Id && v.Active))
            .GroupBy(a => a.ShipmentId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
    }

    /// <summary>EP-16-02 · painel de posse com volumes, provas exigidas, limite de tentativas e parada em execução.</summary>
    public async Task<DeliveryDetail> DetailAsync(Guid id, CancellationToken ct)
    {
        var s = await k.ShipmentAsync(id, false, ct, track: false);
        if (s.AcceptedAt is null) throw Errors.NotFound();
        var v = (await ViewsAsync([s], ct))[0];
        var volumes = await k.VolumesAsync(s.Id, ct);
        var service = await k.Services.FindVersionAsync(s.ServiceId, ct);
        var limit = Math.Max(1, service?.MaxAttempts ?? 1) + await k.GrantedAttemptsAsync(s.Id, ct);
        ActiveStopView? active = null;
        if (await routes.ActiveStopForShipmentAsync(s.Id, ct) is { } stop && await routes.ForManifestAsync(stop.ManifestId, ct) is { } m)
            active = new ActiveStopView(stop.StopId, m.ManifestId, m.Number, stop.Ordinal, m.CourierId, new WindowView(stop.WindowStart, stop.WindowEnd),
                stop.VolumeIds, stop.Status);
        var tenant = k.Tenant;
        var open = await Db.Set<Incident>().CountAsync(i => i.TenantId == tenant && i.ShipmentId == s.Id && i.Status != IncidentStates.Resolved, ct);
        var a = s.DestinationAddress;
        return new DeliveryDetail(v.Id, v.Version, v.CreatedAt, v.UpdatedAt, v.BranchId, v.ClientId, v.Ref, v.TrackingCode, v.ServiceId, v.Window,
            v.AcceptedAt, v.DueAt, v.TrackingState, v.DestinationCity, v.Counts, v.Flags, v.Attempts, v.ManifestId, v.CourierId, v.StopId,
            volumes.Select(x => ShipmentService.ToVolumeView(x)).ToList(), service?.ProofKinds ?? [], k.Supervisor, limit, active, open, s.DestinationName,
            $"{a.Street}, {a.Number}{(string.IsNullOrWhiteSpace(a.Complement) ? "" : " " + a.Complement)} · {a.District} · {a.Municipality}/{a.Uf}");
    }

    /// <summary>EP-16-06 · histórico de tentativas (mais recente primeiro).</summary>
    public async Task<Page<AttemptView>> AttemptsAsync(Guid shipmentId, PageQuery page, CancellationToken ct)
    {
        page.Validate(["attemptNo", "occurredAt"]);
        await k.ShipmentAsync(shipmentId, false, ct, track: false);
        var tenant = k.Tenant;
        var sort = new Dictionary<string, System.Linq.Expressions.Expression<Func<DeliveryAttempt, object>>>
        {
            ["attemptNo"] = a => a.AttemptNo, ["occurredAt"] = a => a.OccurredAt,
        };
        if (page.Sort is null) page.Sort = "-attemptNo";
        var result = await Db.Set<DeliveryAttempt>().AsNoTracking().Where(a => a.TenantId == tenant && a.ShipmentId == shipmentId)
            .ToPageAsync(page, sort, a => a.Id, a => a, ct: ct);
        var views = await AttemptViewsAsync(result.Items, ct);
        return new Page<AttemptView>(views, result.PageNumber, result.PageSize, result.Total);
    }

    private async Task<List<AttemptView>> AttemptViewsAsync(IReadOnlyList<DeliveryAttempt> attempts, CancellationToken ct)
    {
        var tenant = k.Tenant;
        var ids = attempts.Select(a => a.Id).ToList();
        var vols = await Db.Set<AttemptVolume>().AsNoTracking().Where(v => v.TenantId == tenant && ids.Contains(v.AttemptId)).ToListAsync(ct);
        return attempts.Select(a =>
        {
            var mine = vols.Where(v => v.AttemptId == a.Id).ToList();
            return new AttemptView(a.Id, a.ShipmentId, a.StopId, a.CourierId, a.AttemptNo, a.OccurredAt, a.Outcome, a.ReasonCode, a.Notes, a.ProofId,
                a.ReversesId, mine.Select(v => v.VolumeId).Order().ToList(), a.Direct, a.EvidenceIds,
                a.Outcome == AttemptOutcomes.Reversal ? [] : mine.Where(v => !v.Active).Select(v => v.VolumeId).Order().ToList(), a.CreatedBy, a.CreatedAt);
        }).ToList();
    }

    public async Task<AttemptView> AttemptViewAsync(Guid attemptId, CancellationToken ct)
    {
        var tenant = k.Tenant;
        var a = await Db.Set<DeliveryAttempt>().AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == attemptId, ct) ?? throw Errors.NotFound();
        return (await AttemptViewsAsync([a], ct))[0];
    }

    // ================================================================== apoio aos comandos

    private async Task<Courier> CourierAsync(Guid? courierId, CancellationToken ct)
    {
        if (courierId is not { } id) throw Errors.Field("/courierId", "obrigatorio", "Informe o entregador.");
        var tenant = k.Tenant;
        var c = await Db.Couriers.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct)
                ?? throw Errors.Field("/courierId", "inexistente", "Entregador inexistente.");
        return c;
    }

    /// <summary>
    /// Parada do romaneio em execução que alcança a encomenda: a informada (precisa ser a ativa) ou a ativa quando o
    /// entregador é o do romaneio e todos os volumes declarados estão designados nela.
    /// </summary>
    private async Task<(ExecutionStop Stop, ExecutionManifest Manifest)?> ResolveStopAsync(Guid shipmentId, Guid? stopId, Guid courierId,
        IReadOnlyCollection<Guid> volumeIds, CancellationToken ct)
    {
        var active = await routes.ActiveStopForShipmentAsync(shipmentId, ct);
        if (stopId is { } given)
        {
            if (active is null || active.StopId != given) throw Errors.State("A parada informada não pertence a romaneio em execução desta encomenda.");
        }
        if (active is null) return null;
        var m = await routes.ForManifestAsync(active.ManifestId, ct);
        if (m is null) return null;
        var covered = volumeIds.All(active.VolumeIds.Contains);
        if (stopId is not null)
        {
            if (m.CourierId != courierId) throw Errors.Rule("O entregador informado não é o do romaneio em execução.");
            if (!covered) throw Errors.Rule("Há volume declarado que não está designado nesta parada.");
            return (active, m);
        }
        return m.CourierId == courierId && covered ? (active, m) : null;
    }

    /// <summary>Desfecho da parada quando todos os volumes designados têm resultado vigente (inclusive insucesso).</summary>
    private async Task RecordStopIfCompleteAsync(ExecutionStop stop, DateTimeOffset at, CancellationToken ct)
    {
        if (stop.Status != StopStates.Planned) return;
        var tenant = k.Tenant;
        var ids = stop.VolumeIds.ToList();
        var withResult = await Db.Set<AttemptVolume>().Where(v => v.TenantId == tenant && v.StopId == stop.StopId && v.Active &&
                                                                  v.ReversesAttemptVolumeId == null && ids.Contains(v.VolumeId))
            .Select(v => v.VolumeId).Distinct().ToListAsync(ct);
        var pending = Db.ChangeTracker.Entries<AttemptVolume>().Where(e => e.State == EntityState.Added && e.Entity.StopId == stop.StopId)
            .Select(e => e.Entity.VolumeId);
        var has = withResult.Concat(pending).ToHashSet();
        var states = await Db.Set<Volume>().Where(v => v.TenantId == tenant && ids.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.State, ct);
        var outcome = EntregasRules.StopOutcome(ids.Select(id => (has.Contains(id), states.GetValueOrDefault(id) == VolumeStates.Delivered)).ToList());
        if (outcome is not null) await routes.RecordStopOutcomeAsync(stop.StopId, outcome, at, ct);
    }

    private async Task RequireBelowLimitAsync(Shipment s, CancellationToken ct)
    {
        var service = await k.ServiceAsync(s, ct);
        var effective = await k.EffectiveAttemptsAsync(s.Id, ct);
        var granted = await k.GrantedAttemptsAsync(s.Id, ct);
        if (EntregasRules.LimitReached(effective, service.MaxAttempts, granted))
            throw new ProblemException(422, "LIMITE_TENTATIVAS",
                $"A encomenda atingiu o limite de {Math.Max(1, service.MaxAttempts) + granted} tentativa(s). Solicite reentrega com decisão da supervisão.");
    }

    private async Task<(Shipment S, List<Volume> All)> LoadForCommandAsync(Guid id, long? expectedVersion, CancellationToken ct)
    {
        await Ops.LockAsync("shipment-exec:" + id, ct);
        var s = await k.ShipmentAsync(id, true, ct);
        if (expectedVersion is { } ev) OpsKit.RequireVersion(s.Version, ev);
        var all = await k.VolumesAsync(s.Id, ct, track: true);
        return (s, all);
    }

    private static string VolumeList(IEnumerable<Volume> vols) => string.Join(", ", vols.Select(v => $"volume {v.Ordinal} ({v.Code})"));

    // ================================================================== EP-16-03 · sucesso

    public async Task<DeliveryAttempt> FinishAsync(Guid id, long expectedVersion, DeliveryFinishInput input, CancellationToken ct)
    {
        var courier = await CourierAsync(input.CourierId, ct);
        var at = await k.OccurredAsync(input.OccurredAt, ct);
        var directReason = OrgValidation.OptionalText("/directReason", input.DirectReason, 1000);
        var (s, all) = await LoadForCommandAsync(id, expectedVersion, ct);
        if (!EntregasRules.ShipmentActive(s.TrackingState)) throw Errors.State("A encomenda não está ativa para entrega.");
        var picked = EntregasKit.Pick(all, input.VolumeIds);
        var ids = picked.Select(v => v.Id).ToList();

        var resolved = await ResolveStopAsync(s.Id, input.StopId, courier.Id, ids, ct);
        var direct = resolved is null;
        Guid? directDepotId = null;
        if (direct)
        {
            // RN-16-01: sem parada em execução, somente entrega direta por supervisor, com justificativa e cadeia explícita.
            if (!k.Supervisor || directReason is null)
                throw Errors.Rule("Sem parada em execução para estes volumes: a entrega direta exige supervisor e justificativa (directReason).");
            if (input.DirectDepotId is { } depotId)
            {
                var tenant = k.Tenant;
                var depot = await Db.Depots.AsNoTracking().SingleOrDefaultAsync(d => d.TenantId == tenant && d.Id == depotId, ct)
                            ?? throw Errors.Field("/directDepotId", "inexistente", "Depósito inexistente.");
                if (picked.Any(v => v.HolderKind != HolderKinds.Depot || v.HolderId != depot.Id))
                    throw Errors.Rule("Há volume declarado que não está no depósito informado.");
                directDepotId = depot.Id;
            }
        }
        else if (input.DirectDepotId is not null || directReason is not null)
            throw Errors.Field("/directReason", "invalido", "Entrega em parada de romaneio em execução não é direta.");

        if (directDepotId is null && picked.Any(v => v.HolderKind != HolderKinds.Courier || v.HolderId != courier.Id))
            throw Errors.Rule("Há volume declarado fora da posse do entregador selecionado.");
        EntregasKit.NotBeforeLastMovement(picked, at);
        await RequireBelowLimitAsync(s, ct);
        var proof = await proofs.RequireLinkableAsync(input.ProofId, s, ProofKinds.Delivery, ct);

        var attempt = new DeliveryAttempt
        {
            Id = Guid.CreateVersion7(), TenantId = k.Tenant, BranchId = s.BranchId, ClientId = s.ClientId, ShipmentId = s.Id,
            StopId = resolved?.Stop.StopId, ManifestId = resolved?.Manifest.ManifestId, CourierId = courier.Id,
            AttemptNo = await k.NextAttemptNoAsync(s.Id, ct), OccurredAt = at, Outcome = AttemptOutcomes.Success, ProofId = proof.Id, Direct = direct,
            DirectReason = direct ? directReason : null, DirectDepotId = directDepotId,
        };
        Db.Add(attempt);
        if (directDepotId is { } dep)
        {
            // Cadeia explícita no mesmo comando: depósito → entregador antes da entrega ao recebedor.
            var branch = picked[0].HolderBranchId ?? s.BranchId;
            await ledger.MoveAsync(new CustodyMove(ids, new HolderRef(HolderKinds.Courier, courier.Id, branch), "direct-handover", at, "delivery_attempt",
                attempt.Id, directReason), ct);
        }
        var moved = await ledger.MoveAsync(new CustodyMove(ids, new HolderRef(HolderKinds.Recipient), "delivery", at, "delivery_attempt", attempt.Id), ct);
        var byVolume = moved.ToDictionary(m => m.VolumeId, m => m.MovementId);
        foreach (var v in picked)
            Db.Add(new AttemptVolume
            {
                Id = Guid.CreateVersion7(), TenantId = k.Tenant, BranchId = s.BranchId, ClientId = s.ClientId, AttemptId = attempt.Id, ShipmentId = s.Id,
                VolumeId = v.Id, StopId = attempt.StopId, Outcome = AttemptOutcomes.Success, MovementId = byVolume[v.Id], CreatedAt = k.Now,
            });
        proofs.Link(proof, attempt.Id, null);
        await k.ResolveCaseVolumesAsync(s.Id, ids, ReverseKinds.Redelivery, ReverseVolumeStates.Delivered, proof.Id, byVolume, at, ct);
        if (resolved is { } r) await RecordStopIfCompleteAsync(r.Stop, at, ct);

        Ops.AppendShipmentEvent(s, "delivery.success", at,
            $"Tentativa {attempt.AttemptNo}: entregue ({VolumeList(picked)}) a {proof.ReceiverName}{(direct ? " · entrega direta: " + directReason : "")}.",
            [new FieldChangeView("volumes", null, EntregasKit.I(picked.Count)), new FieldChangeView("proof", null, proof.Id.ToString())],
            new OpsKit.PublicData(picked.Count == all.Count ? "Entregue" : "Entrega parcial", $"{picked.Count} de {all.Count} volume(s)",
                s.DestinationAddress.Municipality), attempt.Id);
        await k.NotifyAsync("entrega.evento", "shipment", s.Id, s, picked.Count == all.Count ? "Entregue" : "Entrega parcial", ct);
        await k.AfterCustodyAsync(s, at, ct);
        k.Touch(s);
        k.Audit.Record("entregas.finish", "delivery_attempt", attempt.Id,
        [
            new FieldChange("outcome", null, AttemptOutcomes.Success), new FieldChange("volumes", null, string.Join(",", ids)),
            new FieldChange("courier", null, courier.Id.ToString()), new FieldChange("direct", null, direct ? "true" : "false"),
        ], directReason, branchId: s.BranchId, clientId: s.ClientId);
        PublishAttempt(s, attempt, ids);
        await Ops.SaveAsync(ct);
        return attempt;
    }

    private void PublishAttempt(Shipment s, DeliveryAttempt a, IReadOnlyCollection<Guid> volumeIds) =>
        k.Publish(ExecutionEvents.Attempt, "delivery_attempt", a.Id, s, new Dictionary<string, string>
        {
            ["attemptNo"] = EntregasKit.I(a.AttemptNo), ["outcome"] = a.Outcome, ["occurredAt"] = EntregasKit.T(a.OccurredAt), ["courierId"] = a.CourierId.ToString(),
            ["stopId"] = a.StopId?.ToString() ?? "", ["manifestId"] = a.ManifestId?.ToString() ?? "", ["reasonCode"] = a.ReasonCode ?? "",
            ["volumes"] = string.Join(",", volumeIds), ["reversesId"] = a.ReversesId?.ToString() ?? "", ["direct"] = a.Direct ? "true" : "false",
        });

    // ================================================================== EP-16-05 · insucesso

    public async Task<DeliveryAttempt> FailAsync(Guid id, long expectedVersion, DeliveryFailInput input, CancellationToken ct)
    {
        var courier = await CourierAsync(input.CourierId, ct);
        var at = await k.OccurredAsync(input.OccurredAt, ct);
        var notes = OrgValidation.OptionalText("/notes", input.Notes, 1000);
        var code = OrgValidation.Text("/reasonCode", input.ReasonCode, 40).ToUpperInvariant();
        var reason = await reasons.ResolveAsync(code, ct);
        if (reason is not { Active: true }) throw Errors.Field("/reasonCode", "inexistente", "Motivo inexistente ou inativo.");
        if (reason.Category is not ("delivery" or "return"))
            throw Errors.Field("/reasonCode", "invalido", "Use um motivo de entrega ou de recusa para a tentativa sem sucesso.");
        var evidenceIds = input.EvidenceIds ?? [];
        if (evidenceIds.Count > 10) throw Errors.Field("/evidenceIds", "limite", "Anexe até 10 evidências.");
        if (evidenceIds.Distinct().Count() != evidenceIds.Count) throw Errors.Field("/evidenceIds", "duplicado", "Evidência repetida.");
        if (reason.RequiresEvidence && evidenceIds.Count == 0)
            throw Errors.Field("/evidenceIds", "obrigatorio", "O motivo exige evidência anexada.");

        var (s, all) = await LoadForCommandAsync(id, expectedVersion, ct);
        if (!EntregasRules.ShipmentActive(s.TrackingState)) throw Errors.State("A encomenda não está ativa para tentativa de entrega.");
        var picked = EntregasKit.Pick(all, input.VolumeIds);
        var ids = picked.Select(v => v.Id).ToList();
        var tenant = k.Tenant;
        // Insucesso não altera posse: volume com o entregador, ou já recolhido ao depósito vindo desse entregador (M12).
        var current = picked.Where(v => v.CurrentMovementId != null).Select(v => v.CurrentMovementId!.Value).ToList();
        var lastFrom = await Db.Set<Movement>().AsNoTracking().Where(m => m.TenantId == tenant && current.Contains(m.Id))
            .ToDictionaryAsync(m => m.VolumeId, m => new { m.FromKind, m.FromId }, ct);
        foreach (var v in picked)
        {
            var ok = (v.HolderKind == HolderKinds.Courier && v.HolderId == courier.Id) ||
                     (v.HolderKind == HolderKinds.Depot && lastFrom.TryGetValue(v.Id, out var lf) && lf.FromKind == HolderKinds.Courier && lf.FromId == courier.Id);
            if (!ok) throw Errors.Rule($"O volume {v.Code} não está sob posse do entregador selecionado nem foi recolhido dele.");
        }
        var resolved = await ResolveStopAsync(s.Id, input.StopId, courier.Id, ids, ct);
        EntregasKit.NotBeforeLastMovement(picked.Where(v => v.HolderKind == HolderKinds.Courier), at);
        await RequireBelowLimitAsync(s, ct);

        var attempt = new DeliveryAttempt
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = s.BranchId, ClientId = s.ClientId, ShipmentId = s.Id, StopId = resolved?.Stop.StopId,
            ManifestId = resolved?.Manifest.ManifestId, CourierId = courier.Id, AttemptNo = await k.NextAttemptNoAsync(s.Id, ct), OccurredAt = at,
            Outcome = AttemptOutcomes.Failure, ReasonCode = reason.Code, ReasonRevision = reason.Revision, Notes = notes,
        };
        for (var i = 0; i < evidenceIds.Count; i++)
        {
            var f = await k.EvidenceAsync(evidenceIds[i], $"/evidenceIds/{i}", EvidencePurposes, "delivery_attempt", attempt.Id, ct);
            k.Link(f, "delivery_attempt", attempt.Id);
            attempt.EvidenceIds.Add(f.Id);
        }
        Db.Add(attempt);
        foreach (var v in picked)
            Db.Add(new AttemptVolume
            {
                Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = s.BranchId, ClientId = s.ClientId, AttemptId = attempt.Id, ShipmentId = s.Id,
                VolumeId = v.Id, StopId = attempt.StopId, Outcome = AttemptOutcomes.Failure, CreatedAt = k.Now,
            });
        var incident = await incidents.RecordAsync(s, picked, reason, at, notes, attempt.EvidenceIds, attempt.Id, ct);
        attempt.IncidentId = incident.Id;
        await k.MarkExecutingAsync(s.Id, ids, ct);
        if (resolved is { } r) await RecordStopIfCompleteAsync(r.Stop, at, ct);

        Ops.AppendShipmentEvent(s, "delivery.failure", at, $"Tentativa {attempt.AttemptNo} sem sucesso ({VolumeList(picked)}): {reason.Label}.",
            [new FieldChangeView("reason", null, reason.Code), new FieldChangeView("volumes", null, EntregasKit.I(picked.Count))],
            new OpsKit.PublicData("Tentativa de entrega sem sucesso", reason.PublicLabel, s.DestinationAddress.Municipality), attempt.Id);
        await k.NotifyAsync("entrega.evento", "shipment", s.Id, s, "Tentativa de entrega sem sucesso", ct);
        k.Touch(s);
        k.Audit.Record("entregas.fail", "delivery_attempt", attempt.Id,
        [
            new FieldChange("outcome", null, AttemptOutcomes.Failure), new FieldChange("reason", null, reason.Code),
            new FieldChange("volumes", null, string.Join(",", ids)), new FieldChange("incident", null, incident.Id.ToString()),
        ], notes, branchId: s.BranchId, clientId: s.ClientId);
        PublishAttempt(s, attempt, ids);
        await Ops.SaveAsync(ct, "Esta execução já foi registrada para o volume nesta parada.");
        return attempt;
    }

    // ================================================================== EP-16-07 · compensação

    public async Task<DeliveryAttempt> CompensateAsync(Guid id, Guid attemptId, long expectedVersion, CompensateInput input, CancellationToken ct)
    {
        var reason = OrgValidation.Text("/reason", input.Reason, 1000);
        var at = await k.OccurredAsync(input.OccurredAt, ct);
        var (s, all) = await LoadForCommandAsync(id, expectedVersion, ct);
        var tenant = k.Tenant;
        var original = await Db.Set<DeliveryAttempt>().SingleOrDefaultAsync(a => a.TenantId == tenant && a.Id == attemptId && a.ShipmentId == s.Id, ct)
                       ?? throw Errors.NotFound();
        if (original.Outcome == AttemptOutcomes.Reversal) throw Errors.State("Uma tentativa de reversão não pode ser compensada.");
        var picked = EntregasKit.Pick(all, input.VolumeIds);
        var ids = picked.Select(v => v.Id).ToList();
        var rows = await Db.Set<AttemptVolume>().Where(v => v.TenantId == tenant && v.AttemptId == original.Id && ids.Contains(v.VolumeId)).ToListAsync(ct);
        if (rows.Count != ids.Count) throw Errors.Field("/volumeIds", "invalido", "Há volume que não pertence à tentativa.");
        if (rows.Any(r => !r.Active)) throw Errors.State("Há volume desta tentativa já compensado.");

        if (original.Outcome == AttemptOutcomes.Success)
        {
            var blockers = await financial.BlockersAsync(s.Id, ids, ct);
            if (blockers.Count > 0)
                throw Errors.ActiveDependency("Há efeito financeiro reconciliado (M21/M22) que exige ajuste antes da compensação.",
                    blockers.Select(b => (object)new { kind = b.Kind, id = b.Id, label = b.Label }).ToList());
        }
        // Tratativa de devolução/perda ativa ou ocorrência de custódia em aberto sobre os volumes: ajuste prévio exigido.
        var incompatible = await (from rv in Db.Set<ReverseVolume>()
                                  join c in Db.Set<ReverseCase>() on new { rv.TenantId, Id = rv.CaseId } equals new { c.TenantId, c.Id }
                                  where rv.TenantId == tenant && rv.Active && ids.Contains(rv.VolumeId) && c.Kind != ReverseKinds.Redelivery
                                  select new { c.Id, c.Kind }).FirstOrDefaultAsync(ct);
        if (incompatible is not null)
            throw Errors.ActiveDependency("Há tratativa de devolução ou perda ativa para o volume; resolva-a antes da compensação.",
                [new { kind = "reverse_case", id = incompatible.Id, label = incompatible.Kind }]);
        var blocking = await Db.Set<Incident>().Where(i => i.TenantId == tenant && i.ShipmentId == s.Id && i.Status != IncidentStates.Resolved &&
                                                           i.Category == "custody").ToListAsync(ct);
        var hit = blocking.FirstOrDefault(i => i.VolumeIds.Any(ids.Contains));
        if (hit is not null)
            throw Errors.ActiveDependency("Há ocorrência de custódia em aberto para o volume; resolva-a antes da compensação.",
                [new { kind = "incident", id = hit.Id, label = hit.Label }]);

        var reversal = new DeliveryAttempt
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = s.BranchId, ClientId = s.ClientId, ShipmentId = s.Id, StopId = original.StopId,
            ManifestId = original.ManifestId, CourierId = original.CourierId, AttemptNo = await k.NextAttemptNoAsync(s.Id, ct), OccurredAt = at,
            Outcome = AttemptOutcomes.Reversal, ReversesId = original.Id, Notes = reason,
        };
        var evidence = await k.EvidenceAsync(input.EvidenceId, "/evidenceId", EvidencePurposes, "delivery_attempt", reversal.Id, ct);
        k.Link(evidence, "delivery_attempt", reversal.Id);
        reversal.EvidenceIds.Add(evidence.Id);
        Db.Add(reversal);
        await Ops.SaveAsync(ct);

        foreach (var row in rows.OrderBy(r => r.VolumeId))
        {
            Guid? movementId = null;
            if (original.Outcome == AttemptOutcomes.Success)
            {
                if (row.MovementId is not { } mid) throw Errors.State("O resultado não tem movimento de custódia a compensar.");
                movementId = (await compensation.CompensateAsync(mid, at, "delivery_attempt", reversal.Id, reason, evidence.Id, ct)).Id;
            }
            row.Active = false;
            Db.Add(new AttemptVolume
            {
                Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = s.BranchId, ClientId = s.ClientId, AttemptId = reversal.Id, ShipmentId = s.Id,
                VolumeId = row.VolumeId, StopId = row.StopId, Outcome = AttemptOutcomes.Reversal, MovementId = movementId, ReversesAttemptVolumeId = row.Id,
                CreatedAt = k.Now,
            });
        }

        var notifyPublic = false;
        if (original.Outcome == AttemptOutcomes.Success)
        {
            if (original.ProofId is { } pid) notifyPublic = await proofs.InvalidateByCompensationAsync(pid, reason, ct);
            await ReopenCaseVolumesAsync(s.Id, ids, at, ct);
            await k.ReopenClockAsync(s, ct);
        }
        Ops.AppendShipmentEvent(s, "delivery.reversal", at,
            $"Compensação da tentativa {original.AttemptNo} ({VolumeList(picked)}): {reason}",
            [new FieldChangeView("reverses", null, original.Id.ToString())],
            notifyPublic ? new OpsKit.PublicData("Registro de entrega corrigido", $"{picked.Count} volume(s)", s.DestinationAddress.Municipality) : null,
            reversal.Id);
        if (notifyPublic) await k.NotifyAsync("entrega.evento", "shipment", s.Id, s, "Registro de entrega corrigido", ct);
        k.Touch(s);
        k.Audit.Record("entregas.reverse", "delivery_attempt", original.Id,
        [
            new FieldChange("reversal", null, reversal.Id.ToString()), new FieldChange("outcome", original.Outcome, AttemptOutcomes.Reversal),
            new FieldChange("volumes", null, string.Join(",", ids)),
        ], reason, branchId: s.BranchId, clientId: s.ClientId);
        PublishAttempt(s, reversal, ids);
        await Ops.SaveAsync(ct);
        return reversal;
    }

    /// <summary>Entrega de reentrega compensada: volume volta a pendente e a tratativa reabre a execução.</summary>
    private async Task ReopenCaseVolumesAsync(Guid shipmentId, IReadOnlyCollection<Guid> ids, DateTimeOffset at, CancellationToken ct)
    {
        var tenant = k.Tenant;
        var rows = await Db.Set<ReverseVolume>().Where(v => v.TenantId == tenant && v.ShipmentId == shipmentId && ids.Contains(v.VolumeId) &&
                                                            v.State == ReverseVolumeStates.Delivered).ToListAsync(ct);
        foreach (var caseId in rows.Select(r => r.CaseId).Distinct())
        {
            var c = await Db.Set<ReverseCase>().SingleAsync(x => x.TenantId == tenant && x.Id == caseId, ct);
            if (c.Kind != ReverseKinds.Redelivery) continue;
            var others = await Db.Set<ReverseVolume>().Where(v => v.TenantId == tenant && v.CaseId == c.Id).ToListAsync(ct);
            foreach (var r in rows.Where(r => r.CaseId == c.Id))
            {
                r.State = ReverseVolumeStates.Pending;
                r.ResolvedAt = null;
                r.ProofId = null;
                r.MovementId = null;
            }
            foreach (var o in others.Where(o => o.State != ReverseVolumeStates.Released)) o.Active = true;
            c.Status = others.Any(o => ReverseVolumeStates.Resolved(o.State)) ? ReverseStates.Partial : ReverseStates.Executing;
            c.CompletedAt = null;
        }
        _ = at;
    }
}

/// <summary>Lote de entregas (EP-16-04): itens concluir/insucesso com o payload do comando correspondente.</summary>
public sealed class DeliveryBatchJob : IJobHandler
{
    public const string KindName = "entregas.lote";
    public static readonly IReadOnlyDictionary<string, string> Actions = new Dictionary<string, string>
    {
        ["concluir"] = "entregas.finish", ["insucesso"] = "entregas.fail",
    };
    public string Kind => KindName;
    public string Label => "Lote de entregas";
    public string? AdminCapability => "entregas.batch";
    public string? ClientCapability => null;
    public TimeSpan ResultTtl => TimeSpan.FromDays(7);

    public Task ExecuteAsync(JobContext ctx, CancellationToken ct) => Bulk.RunAsync(ctx, Actions, async (sp, item) =>
    {
        var svc = sp.GetRequiredService<DeliveryService>();
        var a = item.Action switch
        {
            "concluir" => await svc.FinishAsync(item.Id, item.Version, Bulk.Payload<DeliveryFinishInput>(item), ct),
            "insucesso" => await svc.FailAsync(item.Id, item.Version, Bulk.Payload<DeliveryFailInput>(item), ct),
            _ => throw Errors.Invalid("Ação não suportada."),
        };
        return a.Id;
    }, ct);
}
