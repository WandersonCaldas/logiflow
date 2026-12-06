using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Api.Modules.Organizacao;
using LogiFlow.Api.Modules.Roteirizacao;
using LogiFlow.Api.Modules.Tarifas;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Entregas;

/// <summary>
/// M19 · reentregas, devoluções e perdas (EP-19-01..14). Mesma encomenda e código de rastreio; uma tratativa ativa por
/// volume (UQ parcial); decisão da supervisão com cobrança publicada ao PK-10 e tentativas adicionais (D02); devolução
/// com posse e comprovante de devolução; perda com evidência e aprovação por outro ator; compensação de devolução pelo
/// lançamento compensatório do M12.
/// </summary>
public sealed class ReverseService(
    EntregasKit k, CustodyLedger ledger, IRouteExecution routes, ProofService proofs, CustodyCompensation compensation, IExecutionFinancialGuard financial,
    Custodia.CustodyKit custody)
{
    private AppDbContext Db => k.Db;
    private OpsKit Ops => k.Ops;
    private static readonly string[] LossPurposes = ["incident", "custody", "proof"];

    private static readonly IReadOnlyDictionary<string, System.Linq.Expressions.Expression<Func<ReverseCase, object>>> Sort =
        new Dictionary<string, System.Linq.Expressions.Expression<Func<ReverseCase, object>>>
        {
            ["createdAt"] = c => c.CreatedAt, ["updatedAt"] = c => c.UpdatedAt, ["status"] = c => c.Status, ["kind"] = c => c.Kind,
            ["windowStart"] = c => c.WindowStart!,
        };

    // ================================================================== leitura

    private IQueryable<ReverseCase> Query(Guid? branchId, Guid? clientId, string? status, string? kind, string? q)
    {
        var tenant = k.Tenant;
        var query = Db.Set<ReverseCase>().AsNoTracking().Where(c => c.TenantId == tenant);
        if (branchId is { } b) query = query.Where(c => c.BranchId == b);
        if (clientId is { } cl) query = query.Where(c => c.ClientId == cl);
        if (status is not null)
        {
            if (status == "active") query = query.Where(c => c.Status != ReverseStates.Rejected && c.Status != ReverseStates.Completed && c.Status != ReverseStates.Canceled);
            else if (!ReverseStates.All.Contains(status)) throw Errors.Field("/status", "invalido", "Status desconhecido.");
            else query = query.Where(c => c.Status == status);
        }
        if (kind is not null)
        {
            if (!ReverseKinds.All.Contains(kind)) throw Errors.Field("/kind", "invalido", "Tipo desconhecido.");
            query = query.Where(c => c.Kind == kind);
        }
        if (q is not null)
        {
            var upper = q.Trim().ToUpperInvariant();
            var like = "%" + q.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(c => Db.Set<Shipment>().Any(s => s.TenantId == c.TenantId && s.Id == c.ShipmentId &&
                                                                 (s.TrackingCode == upper || EF.Functions.ILike(s.Ref, like))));
        }
        return query;
    }

    private sealed record Ctx(Dictionary<Guid, (string Code, string Ref)> Ships, ILookup<Guid, ReverseVolume> Volumes);

    private async Task<Ctx> ContextAsync(IReadOnlyList<ReverseCase> cases, CancellationToken ct)
    {
        var tenant = k.Tenant;
        var sids = cases.Select(c => c.ShipmentId).Distinct().ToList();
        var ids = cases.Select(c => c.Id).ToList();
        var ships = await Db.Set<Shipment>().AsNoTracking().Where(s => s.TenantId == tenant && sids.Contains(s.Id))
            .Select(s => new { s.Id, s.TrackingCode, s.Ref }).ToDictionaryAsync(s => s.Id, s => (s.TrackingCode, s.Ref), ct);
        var vols = await Db.Set<ReverseVolume>().AsNoTracking().Where(v => v.TenantId == tenant && ids.Contains(v.CaseId)).ToListAsync(ct);
        return new Ctx(ships, vols.ToLookup(v => v.CaseId));
    }

    private static ReverseCounts Counts(IEnumerable<ReverseVolume> vols)
    {
        var list = vols.Where(v => v.State != ReverseVolumeStates.Released).ToList();
        var resolved = list.Count(v => ReverseVolumeStates.Resolved(v.State));
        return new ReverseCounts(list.Count - resolved, resolved);
    }

    private static ReverseView ToView(ReverseCase c, Ctx x) => new(
        c.Id, c.Version, c.CreatedAt, c.UpdatedAt, c.BranchId, c.ClientId, c.ShipmentId, c.Kind, c.Status, OpsKit.Window(c.WindowStart, c.WindowEnd), c.Reason,
        c.AttemptsGranted, Counts(x.Volumes[c.Id]), x.Ships.TryGetValue(c.ShipmentId, out var sh) ? sh.Code : "");

    /// <summary>EP-19-01.</summary>
    public async Task<Page<ReverseView>> ListAsync(PageQuery page, Guid? branchId, Guid? clientId, string? status, string? kind, CancellationToken ct,
        Guid? shipmentId = null)
    {
        var q = page.Validate(Sort.Keys.ToList());
        var query = Query(branchId, clientId, status, kind, q);
        if (shipmentId is { } sid) query = query.Where(c => c.ShipmentId == sid);
        var result = await query.ToPageAsync(page, Sort, c => c.Id, c => c, ct: ct);
        var x = await ContextAsync(result.Items, ct);
        return new Page<ReverseView>(result.Items.Select(c => ToView(c, x)).ToList(), result.PageNumber, result.PageSize, result.Total);
    }

    private async Task<ReverseCase> LoadAsync(Guid id, bool forCommand, CancellationToken ct)
    {
        var tenant = k.Tenant;
        var c = await Db.Set<ReverseCase>().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct) ?? throw Errors.NotFound();
        if (forCommand) await k.ShipmentAsync(c.ShipmentId, true, ct, track: false);
        return c;
    }

    public async Task<ReverseView> ViewAsync(Guid id, CancellationToken ct)
    {
        var c = await LoadAsync(id, false, ct);
        return ToView(c, await ContextAsync([c], ct));
    }

    /// <summary>EP-19-02.</summary>
    public async Task<ReverseDetail> DetailAsync(Guid id, CancellationToken ct)
    {
        var c = await LoadAsync(id, false, ct);
        var x = await ContextAsync([c], ct);
        var v = ToView(c, x);
        var tenant = k.Tenant;
        var vids = x.Volumes[c.Id].Select(r => r.VolumeId).ToList();
        var vols = await Db.Set<Volume>().AsNoTracking().Where(r => r.TenantId == tenant && vids.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
        var events = await Db.Set<ShipmentEvent>().AsNoTracking().Where(e => e.TenantId == tenant && e.ShipmentId == c.ShipmentId && e.SourceId == c.Id)
            .OrderBy(e => e.Sequence).ToListAsync(ct);
        ContactAddressView? destination = c.DestinationName is null || c.DestinationAddress is null
            ? null
            : OpsKit.ContactView(c.DestinationName, c.DestinationPhone, c.DestinationEmail, c.DestinationAddress);
        return new ReverseDetail(v.Id, v.Version, v.CreatedAt, v.UpdatedAt, v.BranchId, v.ClientId, v.ShipmentId, v.Kind, v.Status, v.Window, v.Reason,
            v.AttemptsGranted, v.Counts, v.TrackingCode, destination, c.DecisionReason, c.DecisionBy, c.LossProposedBy, c.EvidenceId, c.ChargeId,
            x.Volumes[c.Id].Select(r => new ReverseVolumeView(r.VolumeId, r.State, r.ResolvedAt, r.ProofId, vols.GetValueOrDefault(r.VolumeId)?.Code ?? "",
                vols.GetValueOrDefault(r.VolumeId)?.Ordinal ?? 0)).OrderBy(r => r.Ordinal).ToList(),
            c.ExtraCharge is { } extra ? OpsKit.Dec(extra) : null, c.Channel, c.SourceAttemptId, c.LossVolumeIds, c.LossReason, c.DecidedAt, c.CancelReason,
            events.Select(e => OpsKit.ToEventView(e.Id, e.Sequence, e.EventType, e.OccurredAt, e.RecordedAt, e.ActorId, e.SourceId, e.PayloadJson)).ToList());
    }

    // ================================================================== portal do cliente (EP-19-06, EP-19-07)

    public async Task<Page<ClientReverseView>> ListClientAsync(PageQuery page, string? status, string? kind, DateTimeOffset? from, DateTimeOffset? to,
        CancellationToken ct)
    {
        var q = page.Validate(Sort.Keys.ToList());
        var query = Query(null, Ops.Rc.RequireClient(), status, kind, q);
        if (from is { } f) query = query.Where(c => c.CreatedAt >= f);
        if (to is { } t) query = query.Where(c => c.CreatedAt < t);
        var result = await query.ToPageAsync(page, Sort, c => c.Id, c => c, ct: ct);
        var views = await ClientViewsAsync(result.Items, false, ct);
        return new Page<ClientReverseView>(views, result.PageNumber, result.PageSize, result.Total);
    }

    public async Task<ClientReverseView> ClientViewAsync(Guid id, CancellationToken ct)
    {
        var tenant = k.Tenant;
        var clientId = Ops.Rc.RequireClient();
        var c = await Db.Set<ReverseCase>().AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id && x.ClientId == clientId, ct)
                ?? throw Errors.NotFound();
        return (await ClientViewsAsync([c], true, ct))[0];
    }

    private static string PublicReason(ReverseCase c) => c.Kind switch
    {
        ReverseKinds.Redelivery => c.Channel == "client" ? "Reentrega solicitada por você" : "Reentrega após tentativa sem sucesso",
        ReverseKinds.Return => "Devolução ao remetente",
        _ => "Tratativa de extravio ou avaria",
    };

    private async Task<List<ClientReverseView>> ClientViewsAsync(IReadOnlyList<ReverseCase> cases, bool timeline, CancellationToken ct)
    {
        var x = await ContextAsync(cases, ct);
        var tenant = k.Tenant;
        var ids = cases.Select(c => c.Id).ToList();
        var events = timeline
            ? await Db.Set<ShipmentEvent>().AsNoTracking().Where(e => e.TenantId == tenant && e.SourceId != null && ids.Contains(e.SourceId.Value) && e.PublicJson != null)
                .OrderBy(e => e.Sequence).ToListAsync(ct)
            : [];
        return cases.Select(c => new ClientReverseView(c.Id, c.Version, c.CreatedAt, c.UpdatedAt, c.ShipmentId, c.Kind, c.Status,
            OpsKit.Window(c.WindowStart, c.WindowEnd), PublicReason(c), c.DestinationAddress?.Municipality, Counts(x.Volumes[c.Id]),
            events.Where(e => e.SourceId == c.Id).Select(e => OpsKit.ToClientEventView(e.EventType, e.OccurredAt, e.PublicJson!)).ToList(),
            x.Ships.TryGetValue(c.ShipmentId, out var sh) ? sh.Code : "", sh.Ref ?? "")).ToList();
    }

    // ================================================================== apoio

    private static string Label(string kind) => kind switch
    {
        ReverseKinds.Redelivery => "Reentrega",
        ReverseKinds.Return => "Devolução",
        _ => "Perda",
    };

    private async Task RequireNoActiveCaseAsync(IReadOnlyCollection<Guid> volumeIds, CancellationToken ct)
    {
        var tenant = k.Tenant;
        if (await Db.Set<ReverseVolume>().AnyAsync(v => v.TenantId == tenant && v.Active && volumeIds.Contains(v.VolumeId), ct))
            throw Errors.Duplicate("Já existe tratativa reversa ativa para algum dos volumes.");
    }

    private static (DateTimeOffset Start, DateTimeOffset End)? Window(WindowInput? w, string field = "/window")
    {
        if (w is null) return null;
        OperacaoRules.RequireWindow(field, w.StartAt, w.EndAt);
        return (w.StartAt!.Value, w.EndAt!.Value);
    }

    private ReverseCase NewCase(Shipment s, string kind, string reason, Guid? sourceAttemptId) => new()
    {
        Id = Guid.CreateVersion7(), TenantId = k.Tenant, BranchId = s.BranchId, ClientId = s.ClientId, ShipmentId = s.Id, Kind = kind,
        Status = ReverseStates.Requested, Reason = reason, Channel = Ops.ClientPortal ? "client" : "admin", RequestedBy = Ops.Rc.RequireMembership(),
        SourceAttemptId = sourceAttemptId,
    };

    private void AddVolumes(ReverseCase c, Shipment s, IEnumerable<Volume> vols)
    {
        foreach (var v in vols)
            Db.Add(new ReverseVolume
            {
                Id = Guid.CreateVersion7(), TenantId = c.TenantId, BranchId = s.BranchId, ClientId = s.ClientId, CaseId = c.Id, ShipmentId = s.Id, VolumeId = v.Id,
                Active = true, State = ReverseVolumeStates.Pending,
            });
    }

    private void PublishReverse(Shipment s, ReverseCase c, IReadOnlyCollection<Guid> volumes, string? decision = null) =>
        k.Publish(ExecutionEvents.Reverse, "reverse_case", c.Id, s, new Dictionary<string, string>
        {
            ["kind"] = c.Kind, ["status"] = c.Status, ["decision"] = decision ?? "", ["extraCharge"] = c.ExtraCharge is { } e ? OpsKit.Dec(e) : "",
            ["attemptsGranted"] = c.AttemptsGranted is { } g ? EntregasKit.I(g) : "", ["windowStart"] = c.WindowStart is { } ws ? EntregasKit.T(ws) : "",
            ["windowEnd"] = c.WindowEnd is { } we ? EntregasKit.T(we) : "", ["volumes"] = string.Join(",", volumes),
        });

    private async Task<List<ReverseVolume>> CaseVolumesAsync(ReverseCase c, CancellationToken ct)
    {
        var tenant = k.Tenant;
        return await Db.Set<ReverseVolume>().Where(v => v.TenantId == tenant && v.CaseId == c.Id).ToListAsync(ct);
    }

    private async Task<(ReverseCase C, Shipment S)> LoadForCommandAsync(Guid id, long expectedVersion, CancellationToken ct)
    {
        var tenant = k.Tenant;
        var shipmentId = await Db.Set<ReverseCase>().Where(x => x.TenantId == tenant && x.Id == id).Select(x => (Guid?)x.ShipmentId).SingleOrDefaultAsync(ct)
                         ?? throw Errors.NotFound();
        await Ops.LockAsync("shipment-exec:" + shipmentId, ct);
        var c = await LoadAsync(id, true, ct);
        await Db.Entry(c).ReloadAsync(ct);
        OpsKit.RequireVersion(c.Version, expectedVersion);
        var s = await k.ShipmentAsync(c.ShipmentId, false, ct);
        return (c, s);
    }

    // ================================================================== EP-19-03 / EP-19-08 · reentrega

    private async Task<List<Volume>> FailedPendingAsync(Shipment s, IReadOnlyList<Volume> all, CancellationToken ct)
    {
        var tenant = k.Tenant;
        var failed = await Db.Set<AttemptVolume>().Where(av => av.TenantId == tenant && av.ShipmentId == s.Id && av.Active &&
                                                                av.Outcome == AttemptOutcomes.Failure).Select(av => av.VolumeId).ToListAsync(ct);
        var busy = await Db.Set<ReverseVolume>().Where(r => r.TenantId == tenant && r.ShipmentId == s.Id && r.Active).Select(r => r.VolumeId).ToListAsync(ct);
        var picked = all.Where(v => !VolumeStates.Terminal(v.State) && failed.Contains(v.Id) && !busy.Contains(v.Id)).ToList();
        if (picked.Count == 0) throw Errors.Rule("Não há volumes com tentativa sem sucesso aguardando reentrega neste pedido.");
        return picked;
    }

    public async Task<ReverseCase> RequestRedeliveryAsync(RedeliveryInput input, CancellationToken ct)
    {
        if (input.ShipmentId is not { } shipmentId) throw Errors.Field("/shipmentId", "obrigatorio", "Informe a encomenda.");
        var reason = OrgValidation.Text("/reason", input.Reason, 1000);
        var window = Window(input.Window);
        await Ops.LockAsync("shipment-exec:" + shipmentId, ct);
        var s = await k.ShipmentAsync(shipmentId, true, ct);
        if (Ops.ClientPortal && s.ClientId != Ops.Rc.ClientId) throw Errors.NotFound();
        if (!EntregasRules.ShipmentActive(s.TrackingState)) throw Errors.State("A encomenda não está ativa; estado terminal exige compensação prévia.");
        var all = await k.VolumesAsync(s.Id, ct);
        var tenant = k.Tenant;
        // Portal do cliente: lista vazia = todos os volumes pendentes com insucesso vigente e sem tratativa ativa.
        var picked = Ops.ClientPortal && input.VolumeIds is null or { Count: 0 }
            ? await FailedPendingAsync(s, all, ct)
            : EntregasKit.Pick(all, input.VolumeIds);
        if (picked.Any(v => VolumeStates.Terminal(v.State))) throw Errors.State("Reentrega usa apenas volumes pendentes.");
        var ids = picked.Select(v => v.Id).ToList();
        // RN-19-01: vínculo ao evento anterior (insucesso vigente de cada volume).
        var failures = await (from av in Db.Set<AttemptVolume>()
                              join a in Db.Set<DeliveryAttempt>() on new { av.TenantId, Id = av.AttemptId } equals new { a.TenantId, a.Id }
                              where av.TenantId == tenant && av.ShipmentId == s.Id && av.Active && av.Outcome == AttemptOutcomes.Failure && ids.Contains(av.VolumeId)
                              select new { av.VolumeId, a.Id, a.OccurredAt }).ToListAsync(ct);
        var missing = picked.Where(v => failures.All(f => f.VolumeId != v.Id)).ToList();
        if (missing.Count > 0) throw Errors.Rule($"Reentrega exige tentativa sem sucesso anterior para o volume {missing[0].Code}.");
        var source = failures.OrderByDescending(f => f.OccurredAt).First();
        if (Ops.ClientPortal)
        {
            var hours = (await k.Settings.ResolveAsync(k.Now, ct)).RedeliveryRequestHours;
            if (!EntregasRules.WithinRedeliveryWindow(source.OccurredAt, k.Now, hours))
                throw Errors.Rule($"A solicitação de reentrega pelo portal vale por {hours} h após a tentativa sem sucesso. Fale com a transportadora.");
        }
        await RequireNoActiveCaseAsync(ids, ct);
        var c = NewCase(s, ReverseKinds.Redelivery, reason, source.Id);
        if (window is { } w) (c.WindowStart, c.WindowEnd) = (w.Start, w.End);
        Db.Add(c);
        AddVolumes(c, s, picked);
        Ops.AppendShipmentEvent(s, "reverse.requested", k.Now, $"Reentrega solicitada ({c.Channel}) para {picked.Count} volume(s): {reason}",
            [new FieldChangeView("case", null, c.Id.ToString())], new OpsKit.PublicData("Reentrega solicitada", $"{picked.Count} volume(s)", s.DestinationAddress.Municipality), c.Id);
        k.Audit.Record(Ops.ClientPortal ? "reversa.request-client" : "reversa.request", "reverse_case", c.Id,
            [new FieldChange("kind", null, c.Kind), new FieldChange("volumes", null, string.Join(",", ids))], reason, branchId: s.BranchId, clientId: s.ClientId);
        PublishReverse(s, c, ids);
        k.Touch(s);
        await Ops.SaveAsync(ct, "Já existe tratativa reversa ativa para algum dos volumes.");
        return c;
    }

    // ================================================================== EP-19-04 · decisão

    public async Task<ReverseCase> DecideAsync(Guid id, long expectedVersion, ReverseDecisionInput input, CancellationToken ct)
    {
        var decision = (input.Decision ?? "").Trim();
        if (decision is not ("approve" or "reject")) throw Errors.Field("/decision", "invalido", "Use approve ou reject.");
        var reason = OrgValidation.Text("/reason", input.Reason, 1000);
        var window = Window(input.Window);
        decimal? extra = string.IsNullOrWhiteSpace(input.ExtraCharge) ? null : TariffText.Parse("/extraCharge", input.ExtraCharge, 2, 1_000_000m);
        var (c, s) = await LoadForCommandAsync(id, expectedVersion, ct);
        if (!EntregasRules.CanDecide(c.Status)) throw Errors.State("Somente tratativa solicitada pode ser decidida.");
        var vols = await CaseVolumesAsync(c, ct);
        var now = k.Now;
        var me = Ops.Rc.RequireMembership();
        var before = c.Status;
        c.DecisionReason = reason;
        c.DecisionBy = me;
        c.DecidedAt = now;
        if (decision == "reject")
        {
            c.Status = ReverseStates.Rejected;
            foreach (var v in vols)
            {
                v.Active = false;
                v.State = ReverseVolumeStates.Released;
            }
            Ops.AppendShipmentEvent(s, "reverse.rejected", now, $"{Label(c.Kind)} recusada: {reason}", [new FieldChangeView("status", before, c.Status)],
                new OpsKit.PublicData($"{Label(c.Kind)} não aprovada", null, s.DestinationAddress.Municipality), c.Id);
        }
        else
        {
            if (c.Kind == ReverseKinds.Loss) throw Errors.State("Perda é aprovada por registrar-perda (estágio approve) com outro supervisor.");
            if (input.AttemptsGranted is { } granted)
            {
                if (c.Kind != ReverseKinds.Redelivery) throw Errors.Field("/attemptsGranted", "invalido", "Tentativas adicionais valem só para reentrega.");
                var max = (await k.Settings.ResolveAsync(now, ct)).MaxExtraAttempts;
                if (granted < 0 || granted > max) throw Errors.Field("/attemptsGranted", "limite", $"Conceda de 0 a {max} tentativa(s) adicional(is).");
                c.AttemptsGranted = granted;
            }
            c.ExtraCharge = extra;
            c.Status = ReverseStates.Approved;
            if (window is { } w)
            {
                if (c.Kind != ReverseKinds.Redelivery) throw Errors.Field("/window", "invalido", "Janela vale só para reentrega.");
                await ScheduleCoreAsync(c, s, vols, w, ct);
            }
            Ops.AppendShipmentEvent(s, "reverse.approved", now,
                $"{Label(c.Kind)} aprovada: {reason}{(extra is { } e ? $" · cobrança adicional {OpsKit.Dec(e)}" : "")}{(c.AttemptsGranted is { } g ? $" · +{g} tentativa(s)" : "")}.",
                [new FieldChangeView("status", before, c.Status)],
                new OpsKit.PublicData($"{Label(c.Kind)} aprovada", c.WindowStart is { } ws ? $"Nova janela a partir de {OpsKit.Local(ws)}" : null,
                    s.DestinationAddress.Municipality), c.Id);
        }
        await NotifyAsync(c, s, $"{Label(c.Kind)} {(decision == "approve" ? "aprovada" : "não aprovada")}", ct);
        k.Audit.Record("reversa.decide", "reverse_case", c.Id,
        [
            new FieldChange("status", before, c.Status), new FieldChange("extraCharge", null, extra is { } x ? OpsKit.Dec(x) : null),
            new FieldChange("attemptsGranted", null, c.AttemptsGranted is { } ag ? EntregasKit.I(ag) : null),
        ], reason, branchId: c.BranchId, clientId: c.ClientId);
        PublishReverse(s, c, vols.Select(v => v.VolumeId).ToList(), decision);
        k.Touch(s);
        await Ops.SaveAsync(ct);
        return c;
    }

    private Task NotifyAsync(ReverseCase c, Shipment s, string label, CancellationToken ct) =>
        k.NotifyAsync(c.Kind == ReverseKinds.Return ? "devolucao.evento" : "entrega.evento", "reverse_case", c.Id, s, label, ct);

    // ================================================================== EP-19-05 · programação

    /// <summary>RN-19-02: volume volta ao planejamento só sob posse elegível (depósito) e sem rota em execução.</summary>
    private async Task ScheduleCoreAsync(ReverseCase c, Shipment s, List<ReverseVolume> vols, (DateTimeOffset Start, DateTimeOffset End) w, CancellationToken ct)
    {
        var tenant = k.Tenant;
        var pending = vols.Where(v => v.Active && !ReverseVolumeStates.Resolved(v.State) && v.State != ReverseVolumeStates.Released).ToList();
        var ids = pending.Select(v => v.VolumeId).ToList();
        var volumes = await Db.Set<Volume>().AsNoTracking().Where(v => v.TenantId == tenant && ids.Contains(v.Id)).ToListAsync(ct);
        var away = volumes.FirstOrDefault(v => v.HolderKind != HolderKinds.Depot);
        if (away is not null) throw Errors.State($"O volume {away.Code} precisa estar no depósito para voltar ao planejamento.");
        if (await routes.ActiveStopForShipmentAsync(s.Id, ct) is { Status: StopStates.Planned })
            throw Errors.State("A encomenda tem parada em romaneio em execução; aguarde o encerramento.");
        if (w.End <= k.Now) throw Errors.Field("/window/endAt", "invalido", "A nova janela deve terminar no futuro.");
        c.WindowStart = w.Start;
        c.WindowEnd = w.End;
        c.Status = ReverseStates.Scheduled;
        foreach (var v in pending) v.State = ReverseVolumeStates.Scheduled;
        // Nova promessa separada do SLA original (dueAt preservado): a janela de entrega da encomenda segue a reentrega.
        s.WindowStart = w.Start;
        s.WindowEnd = w.End;
    }

    public async Task<ReverseCase> ScheduleAsync(Guid id, long expectedVersion, ScheduleInput input, CancellationToken ct)
    {
        var w = Window(input.Window) ?? throw Errors.Field("/window", "obrigatorio", "Informe a nova janela.");
        var (c, s) = await LoadForCommandAsync(id, expectedVersion, ct);
        if (!EntregasRules.CanSchedule(c.Kind, c.Status)) throw Errors.State("Somente reentrega aprovada ou programada pode receber nova janela.");
        var vols = await CaseVolumesAsync(c, ct);
        var before = c.Status;
        await ScheduleCoreAsync(c, s, vols, w, ct);
        Ops.AppendShipmentEvent(s, "reverse.scheduled", k.Now, $"Reentrega programada para {OpsKit.Local(w.Start)}–{OpsKit.Local(w.End)}.",
            [new FieldChangeView("status", before, c.Status)],
            new OpsKit.PublicData("Reentrega programada", $"A partir de {OpsKit.Local(w.Start)}", s.DestinationAddress.Municipality), c.Id);
        await NotifyAsync(c, s, "Reentrega programada", ct);
        k.Audit.Record("reversa.schedule", "reverse_case", c.Id,
            [new FieldChange("status", before, c.Status), new FieldChange("window", null, $"{EntregasKit.T(w.Start)}/{EntregasKit.T(w.End)}")],
            branchId: c.BranchId, clientId: c.ClientId);
        PublishReverse(s, c, vols.Select(v => v.VolumeId).ToList());
        k.Touch(s);
        await Ops.SaveAsync(ct);
        return c;
    }

    // ================================================================== EP-19-09 / EP-19-10 · devolução

    public async Task<ReverseCase> RequestReturnAsync(ReturnRequestInput input, CancellationToken ct)
    {
        if (input.ShipmentId is not { } shipmentId) throw Errors.Field("/shipmentId", "obrigatorio", "Informe a encomenda.");
        var reason = OrgValidation.Text("/reason", input.Reason, 1000);
        var destination = OpsKit.Contact("/destination", input.Destination);
        await Ops.LockAsync("shipment-exec:" + shipmentId, ct);
        var s = await k.ShipmentAsync(shipmentId, true, ct);
        if (!EntregasRules.ShipmentActive(s.TrackingState)) throw Errors.State("A encomenda não está ativa; estado terminal exige compensação prévia.");
        var all = await k.VolumesAsync(s.Id, ct);
        var picked = EntregasKit.Pick(all, input.VolumeIds);
        if (picked.Any(v => VolumeStates.Terminal(v.State) || v.HolderKind == HolderKinds.None))
            throw Errors.State("Devolução abrange somente volumes pendentes sob custódia.");
        var ids = picked.Select(v => v.Id).ToList();
        await RequireNoActiveCaseAsync(ids, ct);
        var c = NewCase(s, ReverseKinds.Return, reason, null);
        (c.DestinationName, c.DestinationPhone, c.DestinationEmail, c.DestinationAddress) = destination;
        Db.Add(c);
        AddVolumes(c, s, picked);
        Ops.AppendShipmentEvent(s, "reverse.return-requested", k.Now, $"Devolução solicitada para {picked.Count} volume(s) com destino em {destination.Address.Municipality}: {reason}",
            [new FieldChangeView("case", null, c.Id.ToString())], new OpsKit.PublicData("Devolução em análise", $"{picked.Count} volume(s)", s.DestinationAddress.Municipality), c.Id);
        k.Audit.Record("reversa.request-return", "reverse_case", c.Id,
            [new FieldChange("kind", null, c.Kind), new FieldChange("volumes", null, string.Join(",", ids))], reason, branchId: s.BranchId, clientId: s.ClientId);
        PublishReverse(s, c, ids);
        k.Touch(s);
        await Ops.SaveAsync(ct, "Já existe tratativa reversa ativa para algum dos volumes.");
        return c;
    }

    /// <summary>RN-19-03: devolução exige posse (portador) e comprovante de devolução validado; aceita subconjunto.</summary>
    public async Task<ReverseCase> ConfirmReturnAsync(Guid id, long expectedVersion, ReturnConfirmInput input, CancellationToken ct)
    {
        var at = await k.OccurredAsync(input.OccurredAt, ct);
        var (c, s) = await LoadForCommandAsync(id, expectedVersion, ct);
        if (!EntregasRules.CanConfirmReturn(c.Kind, c.Status)) throw Errors.State("Somente devolução aprovada pode ser confirmada.");
        var vols = await CaseVolumesAsync(c, ct);
        var all = await k.VolumesAsync(s.Id, ct, track: true);
        var picked = EntregasKit.Pick(all, input.VolumeIds);
        var ids = picked.Select(v => v.Id).ToList();
        var rows = vols.Where(v => ids.Contains(v.VolumeId)).ToList();
        if (rows.Count != ids.Count) throw Errors.Field("/volumeIds", "invalido", "Há volume fora desta devolução.");
        if (rows.Any(r => !r.Active || ReverseVolumeStates.Resolved(r.State) || r.State == ReverseVolumeStates.Released))
            throw Errors.State("Há volume desta devolução já resolvido.");
        var away = picked.FirstOrDefault(v => v.HolderKind != HolderKinds.Courier);
        if (away is not null) throw Errors.Rule($"O volume {away.Code} precisa estar com o portador para a entrega da devolução.");
        EntregasKit.NotBeforeLastMovement(picked, at);
        var proof = await proofs.RequireLinkableAsync(input.ProofId, s, ProofKinds.Return, ct);
        var moved = await ledger.MoveAsync(new CustodyMove(ids, new HolderRef(HolderKinds.Returned), "return-handover", at, "reverse_case", c.Id), ct);
        var byVolume = moved.ToDictionary(m => m.VolumeId, m => m.MovementId);
        proofs.Link(proof, null, c.Id);
        await k.ResolveCaseVolumesAsync(s.Id, ids, ReverseKinds.Return, ReverseVolumeStates.Returned, proof.Id, byVolume, at, ct);
        if (c.Status is ReverseStates.Approved or ReverseStates.Scheduled) c.Status = ReverseStates.Executing;
        await k.UpdateProgressAsync(c, at, ct);
        var count = all.Count(v => v.State == VolumeStates.Returned);
        Ops.AppendShipmentEvent(s, "reverse.returned", at, $"Devolução confirmada para {picked.Count} volume(s) a {proof.ReceiverName}.",
            [new FieldChangeView("proof", null, proof.Id.ToString()), new FieldChangeView("volumes", null, EntregasKit.I(picked.Count))],
            new OpsKit.PublicData(count == all.Count ? "Devolvido ao remetente" : "Devolução parcial", $"{picked.Count} volume(s)", c.DestinationAddress?.Municipality), c.Id);
        await NotifyAsync(c, s, "Devolução registrada", ct);
        await k.AfterCustodyAsync(s, at, ct);
        k.Audit.Record("reversa.confirm-return", "reverse_case", c.Id,
            [new FieldChange("volumes", null, string.Join(",", ids)), new FieldChange("proof", null, proof.Id.ToString()), new FieldChange("status", null, c.Status)],
            branchId: c.BranchId, clientId: c.ClientId);
        k.Publish(ExecutionEvents.Return, "reverse_case", c.Id, s, new Dictionary<string, string>
        {
            ["action"] = "confirmed", ["volumes"] = string.Join(",", ids), ["occurredAt"] = EntregasKit.T(at), ["proofId"] = proof.Id.ToString(),
        });
        k.Touch(s);
        await Ops.SaveAsync(ct);
        return c;
    }

    // ================================================================== EP-19-11 / EP-19-13 · perda

    public async Task<ReverseCase> CreateLossAsync(LossCreateInput input, CancellationToken ct)
    {
        if (input.ShipmentId is not { } shipmentId) throw Errors.Field("/shipmentId", "obrigatorio", "Informe a encomenda.");
        var reason = OrgValidation.Text("/reason", input.Reason, 1000);
        await Ops.LockAsync("shipment-exec:" + shipmentId, ct);
        var s = await k.ShipmentAsync(shipmentId, true, ct);
        if (!EntregasRules.ShipmentActive(s.TrackingState)) throw Errors.State("A encomenda não está ativa; estado terminal exige compensação prévia.");
        var all = await k.VolumesAsync(s.Id, ct);
        var picked = EntregasKit.Pick(all, input.VolumeIds);
        if (picked.Any(v => VolumeStates.Terminal(v.State))) throw Errors.State("Entregas e devoluções já terminais exigem compensação auditada prévia.");
        var ids = picked.Select(v => v.Id).ToList();
        var tenant = k.Tenant;
        if (await Db.Set<ReverseVolume>().AnyAsync(v => v.TenantId == tenant && v.Active && ids.Contains(v.VolumeId), ct))
            throw Errors.Duplicate("O volume já está em tratativa ativa; registre a perda nela (registrar-perda).");
        var c = NewCase(s, ReverseKinds.Loss, reason, null);
        var evidence = await k.EvidenceAsync(input.EvidenceId, "/evidenceId", LossPurposes, "reverse_case", c.Id, ct);
        k.Link(evidence, "reverse_case", c.Id);
        Propose(c, ids, reason, evidence.Id);
        Db.Add(c);
        AddVolumes(c, s, picked);
        Ops.AppendShipmentEvent(s, "reverse.loss-proposed", k.Now, $"Baixa por perda proposta para {picked.Count} volume(s): {reason}",
            [new FieldChangeView("case", null, c.Id.ToString())], sourceId: c.Id);
        k.Audit.Record("reversa.record-loss", "reverse_case", c.Id,
            [new FieldChange("stage", null, "propose"), new FieldChange("volumes", null, string.Join(",", ids))], reason, branchId: s.BranchId, clientId: s.ClientId);
        PublishLoss(s, c, "proposed", ids, k.Now);
        k.Touch(s);
        await Ops.SaveAsync(ct, "O volume já está em tratativa ativa; registre a perda nela (registrar-perda).");
        return c;
    }

    /// <summary>
    /// PK-07 → PK-09 (<see cref="Custodia.ICustodyLossSink"/>): tratativa resolve-loss da conciliação abre a proposta de perda
    /// com a evidência do item, sem confirmar a transação. O volume segue bloqueado até a aprovação por outro supervisor.
    /// </summary>
    public async Task<Guid> ProposeFromCustodyAsync(Guid volumeId, Guid reconciliationId, Guid evidenceId, string reason, CancellationToken ct)
    {
        var tenant = k.Tenant;
        var shipmentId = await Db.Set<Volume>().Where(v => v.TenantId == tenant && v.Id == volumeId).Select(v => v.ShipmentId).SingleAsync(ct);
        await Ops.LockAsync("shipment-exec:" + shipmentId, ct);
        var s = await k.ShipmentAsync(shipmentId, true, ct);
        var v = (await k.VolumesAsync(s.Id, ct)).Single(x => x.Id == volumeId);
        if (VolumeStates.Terminal(v.State)) throw Errors.State($"O volume {v.Code} já está em estado terminal.");
        if (await Db.Set<ReverseVolume>().AnyAsync(r => r.TenantId == tenant && r.Active && r.VolumeId == volumeId, ct))
            throw Errors.Duplicate($"O volume {v.Code} já está em tratativa reversa ativa; registre a perda nela pela Reversa.");
        var c = NewCase(s, ReverseKinds.Loss, reason, null);
        Propose(c, [volumeId], reason, evidenceId);
        Db.Add(c);
        AddVolumes(c, s, [v]);
        Ops.AppendShipmentEvent(s, "reverse.loss-proposed", k.Now, $"Baixa por perda proposta na conciliação física para o volume {v.Code}: {reason}",
            [new FieldChangeView("case", null, c.Id.ToString()), new FieldChangeView("reconciliation", null, reconciliationId.ToString())], sourceId: c.Id);
        k.Audit.Record("reversa.record-loss", "reverse_case", c.Id,
            [new FieldChange("stage", null, "propose"), new FieldChange("volumes", null, volumeId.ToString()), new FieldChange("reconciliation", null, reconciliationId.ToString())],
            reason, branchId: s.BranchId, clientId: s.ClientId);
        PublishLoss(s, c, "proposed", [volumeId], k.Now);
        k.Touch(s);
        return c.Id;
    }

    private void Propose(ReverseCase c, IReadOnlyCollection<Guid> ids, string reason, Guid evidenceId)
    {
        c.LossProposedBy = Ops.Rc.RequireMembership();
        c.LossProposedAt = k.Now;
        c.LossReason = reason;
        c.LossVolumeIds = ids.Order().ToList();
        c.EvidenceId = evidenceId;
        c.LossApprovedBy = null;
    }

    private void PublishLoss(Shipment s, ReverseCase c, string stage, IReadOnlyCollection<Guid> ids, DateTimeOffset at) =>
        k.Publish(ExecutionEvents.Loss, "reverse_case", c.Id, s, new Dictionary<string, string>
        {
            ["stage"] = stage, ["volumes"] = string.Join(",", ids), ["occurredAt"] = EntregasKit.T(at),
        });

    public async Task<ReverseCase> RecordLossAsync(Guid id, long expectedVersion, LossInput input, CancellationToken ct)
    {
        var stage = (input.Stage ?? "").Trim();
        if (stage is not ("propose" or "approve")) throw Errors.Field("/stage", "invalido", "Use propose ou approve.");
        var reason = OrgValidation.Text("/reason", input.Reason, 1000);
        var (c, s) = await LoadForCommandAsync(id, expectedVersion, ct);
        if (ReverseStates.Closed(c.Status)) throw Errors.State("A tratativa está encerrada.");
        var vols = await CaseVolumesAsync(c, ct);
        var all = await k.VolumesAsync(s.Id, ct, track: true);
        var picked = EntregasKit.Pick(all, input.VolumeIds);
        var ids = picked.Select(v => v.Id).ToList();
        var rows = vols.Where(v => ids.Contains(v.VolumeId)).ToList();
        if (rows.Count != ids.Count) throw Errors.Field("/volumeIds", "invalido", "Há volume fora desta tratativa.");
        if (rows.Any(r => !r.Active || ReverseVolumeStates.Resolved(r.State) || r.State == ReverseVolumeStates.Released))
            throw Errors.State("Há volume desta tratativa já resolvido.");
        if (picked.Any(v => VolumeStates.Terminal(v.State))) throw Errors.State("Entregas e devoluções já terminais exigem compensação auditada prévia.");
        var now = k.Now;
        if (stage == "propose")
        {
            var evidence = await k.EvidenceAsync(input.EvidenceId, "/evidenceId", LossPurposes, "reverse_case", c.Id, ct);
            k.Link(evidence, "reverse_case", c.Id);
            Propose(c, ids, reason, evidence.Id);
            Ops.AppendShipmentEvent(s, "reverse.loss-proposed", now, $"Baixa por perda proposta para {picked.Count} volume(s): {reason}",
                [new FieldChangeView("case", null, c.Id.ToString())], sourceId: c.Id);
            k.Audit.Record("reversa.record-loss", "reverse_case", c.Id,
                [new FieldChange("stage", null, "propose"), new FieldChange("volumes", null, string.Join(",", ids))], reason, branchId: c.BranchId, clientId: c.ClientId);
            PublishLoss(s, c, "proposed", ids, now);
            k.Touch(s);
            await Ops.SaveAsync(ct);
            return c;
        }

        // Aprovação: proposta vigente com evidência, mesmo conjunto e outro ator (conta diferente da que propôs).
        if (c.LossProposedBy is not { } proposer || c.EvidenceId is null) throw Errors.State("Registre a proposta de perda com evidência antes da aprovação.");
        if (!ids.Order().SequenceEqual(c.LossVolumeIds.Order())) throw Errors.Field("/volumeIds", "invalido", "A aprovação deve abranger os volumes da proposta.");
        if (input.EvidenceId is { } ev && ev != c.EvidenceId) throw Errors.Field("/evidenceId", "invalido", "Informe a evidência da proposta.");
        var tenant = k.Tenant;
        var proposerAccount = await Db.Memberships.AsNoTracking().Where(m => m.TenantId == tenant && m.Id == proposer).Select(m => (Guid?)m.AccountId).SingleOrDefaultAsync(ct);
        if (proposer == Ops.Rc.MembershipId || proposerAccount == Ops.Rc.AccountId)
            throw Errors.Rule("A perda exige aprovação por outro supervisor, diferente de quem a propôs.");
        if (await routes.ActiveStopForShipmentAsync(s.Id, ct) is { Status: StopStates.Planned } stop && stop.VolumeIds.Any(ids.Contains))
            throw Errors.State("O volume está designado em parada de romaneio em execução; remova-o do percurso antes de aprovar a perda.");
        // Volume bloqueado em divergência (PK-07) pode ser baixado: a perda aprovada é a tratativa final e libera o bloqueio.
        var moved = await ledger.MoveAsync(new CustodyMove(ids, new HolderRef(HolderKinds.Lost), "loss", now, "reverse_case", c.Id, reason, c.EvidenceId),
            new CustodyMoveOptions(AllowBlocked: true), ct);
        foreach (var v in picked.Where(v => v.Blocked)) await custody.UnblockAsync(v, c.Id, now, "baixa por perda aprovada", reason, ct);
        var byVolume = moved.ToDictionary(m => m.VolumeId, m => m.MovementId);
        foreach (var r in rows)
        {
            r.State = ReverseVolumeStates.Lost;
            r.ResolvedAt = now;
            r.MovementId = byVolume[r.VolumeId];
        }
        c.LossApprovedBy = Ops.Rc.RequireMembership();
        if (c.Kind == ReverseKinds.Loss && c.Status == ReverseStates.Requested)
        {
            c.Status = ReverseStates.Approved;
            c.DecisionBy = c.LossApprovedBy;
            c.DecidedAt = now;
            c.DecisionReason = reason;
        }
        await k.UpdateProgressAsync(c, now, ct);
        Ops.AppendShipmentEvent(s, "reverse.loss-approved", now, $"Baixa por perda aprovada para {picked.Count} volume(s): {reason}",
            [new FieldChangeView("volumes", null, EntregasKit.I(picked.Count))],
            new OpsKit.PublicData("Volume extraviado ou avariado", $"{picked.Count} volume(s)", s.DestinationAddress.Municipality), c.Id);
        await k.NotifyAsync("entrega.evento", "reverse_case", c.Id, s, "Volume extraviado ou avariado", ct);
        await k.AfterCustodyAsync(s, now, ct);
        k.Audit.Record("reversa.record-loss", "reverse_case", c.Id,
            [new FieldChange("stage", "propose", "approve"), new FieldChange("volumes", null, string.Join(",", ids))], reason, branchId: c.BranchId, clientId: c.ClientId);
        PublishLoss(s, c, "approved", ids, now);
        k.Touch(s);
        await Ops.SaveAsync(ct);
        return c;
    }

    // ================================================================== EP-19-12 · cancelamento

    public async Task<ReverseCase> CancelAsync(Guid id, long expectedVersion, ExecutionReasonInput input, CancellationToken ct)
    {
        var reason = OrgValidation.Text("/reason", input.Reason, 1000);
        var (c, s) = await LoadForCommandAsync(id, expectedVersion, ct);
        var vols = await CaseVolumesAsync(c, ct);
        if (!EntregasRules.CanCancel(c.Status, vols.Any(v => ReverseVolumeStates.Resolved(v.State))))
            throw Errors.State("A tratativa só pode ser cancelada antes de movimento.");
        var before = c.Status;
        c.Status = ReverseStates.Canceled;
        c.CanceledAt = k.Now;
        c.CancelReason = reason;
        foreach (var v in vols)
        {
            v.Active = false;
            v.State = ReverseVolumeStates.Released;
        }
        Ops.AppendShipmentEvent(s, "reverse.canceled", k.Now, $"{Label(c.Kind)} cancelada: {reason}", [new FieldChangeView("status", before, c.Status)],
            c.Kind == ReverseKinds.Loss ? null : new OpsKit.PublicData($"{Label(c.Kind)} cancelada", null, s.DestinationAddress.Municipality), c.Id);
        k.Audit.Record("reversa.cancel", "reverse_case", c.Id, [new FieldChange("status", before, c.Status)], reason, branchId: c.BranchId, clientId: c.ClientId);
        PublishReverse(s, c, vols.Select(v => v.VolumeId).ToList());
        k.Touch(s);
        await Ops.SaveAsync(ct);
        return c;
    }

    // ================================================================== EP-19-14 · compensação de devolução

    public async Task<ReverseCase> CompensateReturnAsync(Guid id, long expectedVersion, CompensateInput input, CancellationToken ct)
    {
        var reason = OrgValidation.Text("/reason", input.Reason, 1000);
        var at = await k.OccurredAsync(input.OccurredAt, ct);
        var (c, s) = await LoadForCommandAsync(id, expectedVersion, ct);
        if (c.Kind != ReverseKinds.Return) throw Errors.State("Somente devolução confirmada pode ser compensada.");
        var vols = await CaseVolumesAsync(c, ct);
        var all = await k.VolumesAsync(s.Id, ct);
        var picked = EntregasKit.Pick(all, input.VolumeIds);
        var ids = picked.Select(v => v.Id).ToList();
        var rows = vols.Where(v => ids.Contains(v.VolumeId)).ToList();
        if (rows.Count != ids.Count || rows.Any(r => r.State != ReverseVolumeStates.Returned))
            throw Errors.State("Há volume que não está devolvido nesta tratativa.");
        var blockers = await financial.BlockersAsync(s.Id, ids, ct);
        if (blockers.Count > 0)
            throw Errors.ActiveDependency("Há efeito financeiro reconciliado (M21/M22) que exige ajuste antes da compensação.",
                blockers.Select(b => (object)new { kind = b.Kind, id = b.Id, label = b.Label }).ToList());
        var evidence = await k.EvidenceAsync(input.EvidenceId, "/evidenceId", LossPurposes, "reverse_case", c.Id, ct);
        k.Link(evidence, "reverse_case", c.Id);
        var proofIds = rows.Where(r => r.ProofId != null).Select(r => r.ProofId!.Value).Distinct().ToList();
        foreach (var r in rows.OrderBy(r => r.VolumeId))
        {
            if (r.MovementId is not { } mid) throw Errors.State("A devolução não tem movimento de custódia a compensar.");
            await compensation.CompensateAsync(mid, at, "reverse_case", c.Id, reason, evidence.Id, ct);
            r.State = ReverseVolumeStates.Pending;
            r.ResolvedAt = null;
            r.ProofId = null;
            r.MovementId = null;
        }
        var wasPublished = false;
        foreach (var pid in proofIds) wasPublished |= await proofs.InvalidateByCompensationAsync(pid, reason, ct);
        foreach (var v in vols.Where(v => v.State != ReverseVolumeStates.Released)) v.Active = true;
        c.Status = vols.Any(v => ReverseVolumeStates.Resolved(v.State)) ? ReverseStates.Partial : ReverseStates.Approved;
        c.CompletedAt = null;
        await k.ReopenClockAsync(s, ct);
        Ops.AppendShipmentEvent(s, "reverse.return-compensated", at, $"Compensação da devolução de {picked.Count} volume(s): {reason}",
            [new FieldChangeView("status", null, c.Status)],
            wasPublished ? new OpsKit.PublicData("Registro de devolução corrigido", $"{picked.Count} volume(s)", s.DestinationAddress.Municipality) : null, c.Id);
        if (wasPublished) await NotifyAsync(c, s, "Registro de devolução corrigido", ct);
        k.Audit.Record("reversa.compensate-return", "reverse_case", c.Id,
            [new FieldChange("volumes", null, string.Join(",", ids)), new FieldChange("status", null, c.Status)], reason, branchId: c.BranchId, clientId: c.ClientId);
        k.Publish(ExecutionEvents.Return, "reverse_case", c.Id, s, new Dictionary<string, string>
        {
            ["action"] = "compensated", ["volumes"] = string.Join(",", ids), ["occurredAt"] = EntregasKit.T(at), ["proofId"] = "",
        });
        k.Touch(s);
        await Ops.SaveAsync(ct);
        return c;
    }
}

/// <summary>PK-07 → PK-09 (<see cref="Custodia.ICustodyLossSink"/>): resolve-loss da conciliação vira proposta de perda no M19.</summary>
public sealed class CustodyLossSink(ReverseService reverses) : Custodia.ICustodyLossSink
{
    public Task<Guid> ProposeLossAsync(Guid volumeId, Guid reconciliationId, Guid evidenceId, string reason, CancellationToken ct) =>
        reverses.ProposeFromCustodyAsync(volumeId, reconciliationId, evidenceId, reason, ct);
}
