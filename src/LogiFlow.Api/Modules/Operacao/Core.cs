using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Notificacoes.Outbox;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Operacao;

/// <summary>Recalcula o estado projetado da encomenda a partir dos volumes (RN-10-03).</summary>
public static class ShipmentProjection
{
    public static async Task RecomputeAsync(OpsKit kit, Shipment s, CancellationToken ct)
    {
        var tenant = s.TenantId;
        var volumes = await kit.Db.Set<Volume>().Where(v => v.TenantId == tenant && v.ShipmentId == s.Id).Select(v => new { v.Id, v.State }).ToListAsync(ct);
        // Estados das entidades rastreadas (alterações ainda não salvas) prevalecem.
        var tracked = kit.Db.ChangeTracker.Entries<Volume>().Where(e => e.Entity.ShipmentId == s.Id).ToDictionary(e => e.Entity.Id, e => e.Entity.State);
        var states = volumes.Select(v => tracked.TryGetValue(v.Id, out var st) ? st : v.State).ToList();
        var anyMovement = tracked.Count > 0 && kit.Db.ChangeTracker.Entries<Movement>().Any(e => e.Entity.ShipmentId == s.Id)
                          || await kit.Db.Set<Movement>().AnyAsync(m => m.TenantId == tenant && m.ShipmentId == s.Id, ct);
        s.TrackingState = OperacaoRules.Project(s.CanceledAt is not null, s.AcceptedAt is not null, states, anyMovement);
    }
}

/// <summary>
/// Opções internas da custódia completa (PK-07), fora do contrato estável: triagem no mesmo depósito, compensação
/// (restaura o holder de origem do movimento estornado, sem tabela de transições nem regra de retroatividade) e
/// movimento de volume bloqueado por tratativa de divergência.
/// </summary>
public sealed record CustodyMoveOptions(bool SameDepot = false, Guid? ReversesId = null, bool AllowBlocked = false)
{
    public static readonly CustodyMoveOptions Default = new();
}

/// <summary>
/// Custódia (M12, contrato <see cref="ICustodyLedger"/>): lock por volume em ordem estável, transição validada, volume
/// em disputa bloqueado, ocorrido não anterior ao último evento físico, movimento append-only com sequência por volume,
/// projeção no volume (holder, posição interna), manejo por filial (RN-10-04), evento no livro da encomenda,
/// recomputação do estado e outbox — tudo no mesmo commit do comando dono. Núcleo do PK-04 completado no PK-07.
/// </summary>
public sealed class CustodyLedger(OpsKit kit, OutboxPublisher outbox) : ICustodyLedger
{
    /// <summary>Rótulos de ação: resumo interno e rótulo publicado ao cliente (null = evento interno).</summary>
    private static readonly Dictionary<string, (string Summary, string? Public)> Actions = new(StringComparer.Ordinal)
    {
        ["pickup-collect"] = ("Volumes recolhidos na coleta e sob posse do entregador", "Coletado"),
        // PK-07 · custódia completa, transferências e expedição.
        ["depot-receive"] = ("Volumes recebidos no depósito", "Recebido na unidade"),
        ["depot-sort"] = ("Volumes triados no depósito", null),
        ["reconciliation-accept"] = ("Volumes aceitos no depósito por conciliação física", null),
        ["transfer-ship"] = ("Volumes embarcados em transferência entre unidades", "Em transferência entre unidades"),
        ["transfer-receive"] = ("Volumes recebidos da transferência no depósito de destino", "Recebido na unidade de destino"),
        ["dispatch-release"] = ("Volumes liberados na expedição e sob posse do entregador", "Saiu para entrega"),
        ["compensation"] = ("Lançamento compensatório de custódia", null),
    };

    public Task<IReadOnlyList<MovementRecord>> MoveAsync(CustodyMove move, CancellationToken ct) => MoveAsync(move, CustodyMoveOptions.Default, ct);

    public async Task<IReadOnlyList<MovementRecord>> MoveAsync(CustodyMove move, CustodyMoveOptions options, CancellationToken ct)
    {
        var ids = move.VolumeIds.Distinct().OrderBy(x => x).ToList();
        if (ids.Count == 0) throw Errors.Field("/volumeIds", "obrigatorio", "Informe ao menos um volume.");
        if (!HolderKinds.All.Contains(move.To.Kind)) throw Errors.Field("/to/kind", "invalido", "Tipo de posse inválido.");
        if (move.To.Kind is HolderKinds.Depot or HolderKinds.Courier or HolderKinds.Transfer && (move.To.Id is null || move.To.BranchId is null))
            throw Errors.Field("/to/id", "obrigatorio", "Informe o custodiante e a filial.");
        var tenant = kit.Tenant;
        foreach (var id in ids) await kit.LockAsync("volume:" + id, ct);

        var db = kit.Db;
        var volumes = await db.Set<Volume>().Where(v => v.TenantId == tenant && ids.Contains(v.Id)).OrderBy(v => v.Id).ToListAsync(ct);
        if (volumes.Count != ids.Count) throw Errors.NotFound();
        var now = kit.Now;
        var records = new List<MovementRecord>();
        foreach (var v in volumes)
        {
            // Cabeça do livro fora do RLS do leitor (a filial de destino não vê os movimentos da origem).
            var head = await db.Database.SqlQuery<LedgerHead>(
                $"SELECT last_sequence, last_physical FROM ops.fn_volume_ledger_head({v.Id})").SingleAsync(ct);
            if (v.Blocked && !options.AllowBlocked)
                throw Errors.State($"O volume {v.Code} está bloqueado em disputa. Trate a divergência antes de movê-lo.");
            if (options.ReversesId is null)
            {
                var allowed = options.SameDepot
                    ? v.HolderKind == HolderKinds.Depot && move.To.Kind == HolderKinds.Depot && v.HolderId == move.To.Id
                    : HolderKinds.CanMove(v.HolderKind, move.To.Kind);
                if (!allowed) throw Errors.State($"O volume {v.Code} não pode passar de {v.HolderKind} para {move.To.Kind}.");
                // Ocorrido não anterior ao último evento físico (compensações e movimentos estornados não contam).
                if (head.LastPhysical is { } lp && move.OccurredAt < lp)
                    throw Errors.Field("/occurredAt", "retroativo",
                        $"O horário informado é anterior ao último evento físico do volume {v.Code} (último evento em {OpsKit.Local(lp)}).");
            }
            var last = head.LastSequence;
            var from = new HolderRef(v.HolderKind, v.HolderId, v.HolderBranchId, v.SortingLabel);
            var toLabel = move.To.Kind == HolderKinds.Depot ? move.To.Label : null;
            var m = new Movement
            {
                Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = move.To.BranchId ?? v.HolderBranchId ?? v.BranchId, ClientId = v.ClientId,
                VolumeId = v.Id, ShipmentId = v.ShipmentId, Sequence = last + 1, FromKind = from.Kind, FromId = from.Id, FromBranchId = from.BranchId,
                ToKind = move.To.Kind, ToId = move.To.Id, ToBranchId = move.To.BranchId, Action = move.Action, OccurredAt = move.OccurredAt,
                RecordedAt = now, ActorId = kit.Rc.MembershipId, SourceType = move.SourceType, SourceId = move.SourceId, Reason = move.Reason,
                EvidenceId = move.EvidenceId, ReversesId = options.ReversesId, FromLabel = from.Label, ToLabel = toLabel,
            };
            db.Add(m);
            v.HolderKind = move.To.Kind;
            v.HolderId = move.To.Id;
            v.HolderBranchId = move.To.BranchId;
            v.SortingLabel = toLabel;
            v.State = HolderKinds.VolumeState(move.To.Kind);
            v.CurrentMovementId = m.Id;
            v.LastMovementAt = move.OccurredAt;
            await GrantHandlingAsync(v, move.To.BranchId, move.OccurredAt, ct);
            records.Add(new MovementRecord(m.Id, v.Id, v.ShipmentId, m.Sequence, from, move.To with { Label = toLabel }));
        }

        var (summary, published) = Actions.TryGetValue(move.Action, out var a) ? a : ("Movimento de posse registrado", null);
        var shipmentIds = volumes.Select(v => v.ShipmentId).Distinct().ToList();
        var shipments = await db.Set<Shipment>().Where(s => s.TenantId == tenant && shipmentIds.Contains(s.Id)).ToListAsync(ct);
        foreach (var s in shipments)
        {
            var moved = volumes.Where(v => v.ShipmentId == s.Id).OrderBy(v => v.Ordinal).ToList();
            kit.AppendShipmentEvent(s, "custody." + move.Action, move.OccurredAt,
                $"{summary}: {string.Join(", ", moved.Select(v => $"volume {v.Ordinal} ({v.Code})"))}.",
                [new FieldChangeView("volumes", null, moved.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))],
                published is null ? null : new OpsKit.PublicData(published, $"{moved.Count} volume(s)", s.OriginAddress.Municipality),
                move.SourceId);
            await ShipmentProjection.RecomputeAsync(kit, s, ct);
            outbox.Publish(new DomainEvent("custodia.movimentada", "shipment", s.Id, move.To.BranchId ?? s.BranchId, s.ClientId,
                new Dictionary<string, string>
                {
                    ["acao"] = move.Action, ["destino"] = move.To.Kind,
                    ["volumes"] = moved.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                }));
        }
        kit.Audit.Record(options.ReversesId is null ? "custodia.move" : "custodia.reverse", "volume", ids.Count == 1 ? ids[0] : null,
        [
            new FieldChange("action", null, move.Action), new FieldChange("to", null, move.To.Kind + (move.To.Id is { } tid ? ":" + tid : "")),
            new FieldChange("volumes", null, string.Join(",", ids)),
        ], move.Reason, branchId: move.To.BranchId ?? volumes[0].BranchId, clientId: volumes[0].ClientId);
        await kit.SaveAsync(ct);
        return records;
    }

    /// <summary>Somente a transação de movimento ativa/desativa o manejo da filial (RN-10-04).</summary>
    private async Task GrantHandlingAsync(Volume v, Guid? branchId, DateTimeOffset at, CancellationToken ct)
    {
        var db = kit.Db;
        var rows = await db.Set<VolumeBranchAccess>().Where(x => x.TenantId == v.TenantId && x.VolumeId == v.Id).ToListAsync(ct);
        foreach (var r in rows) r.ActiveHandling = branchId is not null && r.BranchId == branchId;
        if (branchId is not { } b) return;
        var row = rows.SingleOrDefault(r => r.BranchId == b);
        if (row is null)
        {
            db.Add(new VolumeBranchAccess
            {
                Id = Guid.CreateVersion7(), TenantId = v.TenantId, BranchId = b, ClientId = v.ClientId, VolumeId = v.Id, ShipmentId = v.ShipmentId,
                ActiveHandling = true, FirstAt = at, LastAt = at,
            });
        }
        else
        {
            row.LastAt = at;
        }
    }
}

/// <summary>Reserva de frota sobre ops.route_reservation (contrato <see cref="IFleetReservations"/>).</summary>
public sealed class FleetReservations(OpsKit kit) : IFleetReservations
{
    public async Task ReserveAsync(FleetReservationRequest r, CancellationToken ct)
    {
        if ((r.RouteId is null) == (r.PickupId is null)) throw new ArgumentException("Informe exatamente um originador.");
        if (r.End <= r.Start) throw Errors.Field("/window/endAt", "invalido", "O fim da janela deve ser posterior ao início.");
        var now = kit.Now;
        foreach (var res in r.Resources)
        {
            kit.Db.Add(new RouteReservation
            {
                Id = Guid.CreateVersion7(), TenantId = kit.Tenant, BranchId = r.BranchId, ClientId = r.ClientId, RouteId = r.RouteId,
                PickupId = r.PickupId, ResourceKind = res.Kind, ResourceId = res.Id, RangeStart = r.Start, RangeEnd = r.End, Active = true,
                CreatedAt = now,
            });
        }
        await kit.SaveAsync(ct);
    }

    public async Task<int> ReleaseAsync(Guid? pickupId, Guid? routeId, string reason, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var rows = await kit.Db.Set<RouteReservation>()
            .Where(x => x.TenantId == tenant && x.Active && (pickupId != null ? x.PickupId == pickupId : x.RouteId == routeId)).ToListAsync(ct);
        var now = kit.Now;
        foreach (var x in rows)
        {
            x.Active = false;
            x.ReleasedAt = now;
            x.ReleaseReason = reason.Length > 200 ? reason[..200] : reason;
        }
        if (rows.Count > 0) await kit.SaveAsync(ct);
        return rows.Count;
    }
}

/// <summary>Relógio inicial de SLA (contrato <see cref="ISlaClockService"/>): política e calendário fixados no aceite.</summary>
public sealed class SlaClockService(OpsKit kit, ISlaPolicyCatalog policies, IEnumerable<ISlaClockExtension> extensions) : ISlaClockService
{
    private async Task<(SlaPolicySnapshot Policy, string Timezone)> ResolveAsync(Guid branchId, ServiceSnapshot service, DateTimeOffset at,
        CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var tz = await kit.Db.Branches.AsNoTracking().Where(b => b.TenantId == tenant && b.Id == branchId).Select(b => b.Timezone).SingleAsync(ct);
        var policy = await policies.ResolveAsync(service.SlaPolicyId, at, ct)
                     ?? throw Errors.Rule("O serviço não tem política de prazo vigente. Revise a política de SLA do serviço.");
        return (policy, tz);
    }

    private static TimeZoneInfo Zone(string id) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(id, out var z) ? z : TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    public async Task<SlaClock> StartForShipmentAsync(Shipment shipment, ServiceSnapshot service, DateTimeOffset at, DateTimeOffset? explicitDueAt,
        CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var existing = await kit.Db.Set<SlaClock>().SingleOrDefaultAsync(c => c.TenantId == tenant && c.ShipmentId == shipment.Id, ct);
        if (existing is not null) return existing;
        var (policy, tz) = await ResolveAsync(shipment.BranchId, service, at, ct);
        var due = explicitDueAt ?? policy.DueAt(at, Zone(tz));
        var clock = New(shipment.BranchId, shipment.ClientId, policy, tz, at, due, explicitDueAt is null ? "policy" : "exception");
        clock.ShipmentId = shipment.Id;
        foreach (var x in extensions) x.OnStarted(clock, policy, Zone(tz)); // PK-11
        kit.Db.Add(clock);
        return clock;
    }

    public async Task<SlaClock> StartForPickupAsync(Pickup pickup, ServiceSnapshot service, DateTimeOffset at, DateTimeOffset? explicitDueAt,
        CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var existing = await kit.Db.Set<SlaClock>().SingleOrDefaultAsync(c => c.TenantId == tenant && c.PickupId == pickup.Id, ct);
        if (existing is not null) return existing;
        var (policy, tz) = await ResolveAsync(pickup.BranchId, service, at, ct);
        var due = explicitDueAt ?? pickup.WindowEnd;
        var clock = New(pickup.BranchId, pickup.ClientId, policy, tz, at, due, explicitDueAt is null ? "window" : "exception");
        clock.PickupId = pickup.Id;
        foreach (var x in extensions) x.OnStarted(clock, policy, Zone(tz)); // PK-11
        kit.Db.Add(clock);
        return clock;
    }

    private SlaClock New(Guid branchId, Guid clientId, SlaPolicySnapshot policy, string tz, DateTimeOffset at, DateTimeOffset due, string source) => new()
    {
        TenantId = kit.Tenant, BranchId = branchId, ClientId = clientId, PolicyId = policy.Id, PolicyRevision = policy.Revision,
        CalendarId = policy.Calendar.Id, StartsAt = at, OriginalDueAt = due < at ? at : due, EffectiveDueAt = due < at ? at : due, Timezone = tz,
        Status = "active", DueSource = source,
    };

    private async Task<SlaClock?> FindAsync(Guid? shipmentId, Guid? pickupId, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        return shipmentId is { } s
            ? await kit.Db.Set<SlaClock>().SingleOrDefaultAsync(c => c.TenantId == tenant && c.ShipmentId == s, ct)
            : await kit.Db.Set<SlaClock>().SingleOrDefaultAsync(c => c.TenantId == tenant && c.PickupId == pickupId, ct);
    }

    public async Task CompleteAsync(Guid? shipmentId, Guid? pickupId, DateTimeOffset at, CancellationToken ct)
    {
        var c = await FindAsync(shipmentId, pickupId, ct);
        if (c is null || c.Status is "completed" or "canceled") return;
        foreach (var x in extensions) await x.OnClosingAsync(c, at, ct); // PK-11
        c.Status = "completed";
        c.CompletedAt = at;
    }

    public async Task CancelAsync(Guid? shipmentId, Guid? pickupId, DateTimeOffset at, CancellationToken ct)
    {
        var c = await FindAsync(shipmentId, pickupId, ct);
        if (c is null || c.Status is "completed" or "canceled") return;
        foreach (var x in extensions) await x.OnClosingAsync(c, at, ct); // PK-11
        c.Status = "canceled";
        c.CanceledAt = at;
    }
}

/// <summary>Linha de ops.fn_volume_ledger_head (PK-07).</summary>
public sealed record LedgerHead(long LastSequence, DateTimeOffset? LastPhysical);
