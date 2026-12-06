using System.Globalization;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Notificacoes.Outbox;
using LogiFlow.Api.Modules.Organizacao;
using LogiFlow.Api.Modules.Tarifas;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Operacao;

/// <summary>
/// M09 · coletas (EP-09-01 a EP-09-14). Atribuição manual reserva frota no índice comum (originador coleta); recolhimento
/// move a posse dos volumes etiquetados para o entregador e encerra o relógio da coleta.
/// </summary>
public sealed class PickupService(
    OpsKit kit, IClientCatalog clients, IServiceCatalog services, IEligibilityService eligibility, IPricingService pricing,
    ISlaClockService clocks, IOperationalSettings settings, IReasonCatalog reasons, IFleetAvailability availability,
    IFleetReservations reservations, ICustodyLedger custody, ShipmentService shipments, OutboxPublisher outbox)
{
    private AppDbContext Db => kit.Db;

    /// <summary>Código do adicional de tarifa que representa a coleta avulsa (cobrança própria).</summary>
    public const string PickupExtraCode = "COLETA";

    public static readonly IReadOnlyDictionary<string, System.Linq.Expressions.Expression<Func<Pickup, object>>> Sort =
        new Dictionary<string, System.Linq.Expressions.Expression<Func<Pickup, object>>>
        {
            ["createdAt"] = p => p.CreatedAt, ["updatedAt"] = p => p.UpdatedAt, ["ref"] = p => p.Ref, ["windowStart"] = p => p.WindowStart,
            ["status"] = p => p.Status,
        };

    // ================================================================== criação

    public async Task<Pickup> CreateAsync(Guid clientId, Guid branchId, PickupInput input, string channel, CancellationToken ct)
    {
        if (!kit.ClientPortal && !kit.InScope(branchId)) throw Errors.Forbidden("A filial está fora do seu alcance.");
        var reference = OrgValidation.Text("/ref", input.Ref, 100);
        var origin = OpsKit.Contact("/origin", input.Origin);
        if (input.Window is null) throw Errors.Field("/window", "obrigatorio", "Informe a janela.");
        OperacaoRules.RequireWindow("/window", input.Window.StartAt, input.Window.EndAt);
        var now = kit.Now;
        if (input.Window.EndAt <= now) throw Errors.Field("/window/endAt", "passado", "A janela deve terminar no futuro.");
        var expected = CadastroValidation.IntRange("/expectedVolumes", input.ExpectedVolumes, 1, 1000);
        var notes = OrgValidation.OptionalText("/notes", input.Notes, 1000);
        if (input.ServiceId is not { } serviceId) throw Errors.Field("/serviceId", "obrigatorio", "Informe o serviço.");
        var service = await services.FindVersionAsync(serviceId, ct) ?? throw Errors.Field("/serviceId", "inexistente", "Serviço inexistente.");
        if (await services.ResolveAsync(service.Code, now, ct) is not { Active: true })
            throw new ProblemException(422, "REGRA_VIOLADA", "O serviço não está disponível.",
                [new FieldError("/serviceId", "servico-indisponivel", "Serviço sem versão vigente ativa.")]);
        var client = await clients.FindAsync(clientId, ct) ?? throw Errors.Field("/clientId", "inexistente", "Cliente inexistente.");
        if (!await shipments.CanOrderAsync(client, branchId, ct))
            throw new ProblemException(422, "REGRA_VIOLADA", "O cliente não pode contratar nesta filial.",
                [new FieldError("/branchId", "sem-vinculo", "Cliente inativo, filial inativa ou cliente sem associação com a filial.")]);

        var tenant = kit.Tenant;
        var refNorm = OperacaoRules.NormalizeRef(reference);
        if (await Db.Set<Pickup>().AnyAsync(p => p.TenantId == tenant && p.ClientId == clientId && p.RefNorm == refNorm, ct))
            throw Errors.Duplicate("Já existe coleta com esta referência para o cliente.");
        var p = new Pickup
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = branchId, ClientId = clientId, Ref = reference, RefNorm = refNorm,
            ServiceId = serviceId, OriginName = origin.Name, OriginPhone = origin.Phone, OriginEmail = origin.Email, OriginAddress = origin.Address,
            WindowStart = input.Window.StartAt!.Value, WindowEnd = input.Window.EndAt!.Value, ExpectedVolumes = expected, Notes = notes,
            Channel = channel,
        };
        Db.Add(p);
        kit.AppendPickupEvent(p, "pickup.created", now, $"Coleta solicitada para {expected} volume(s).",
            [new FieldChangeView("window", null, WindowText(p.WindowStart, p.WindowEnd))],
            new OpsKit.PublicData("Coleta solicitada", $"{expected} volume(s)", origin.Address.Municipality));
        kit.Audit.Record(kit.ClientPortal ? "coletas.create-client" : "coletas.create", "pickup", p.Id,
            [new FieldChange("ref", null, reference), new FieldChange("expectedVolumes", null, expected.ToString(CultureInfo.InvariantCulture))],
            branchId: branchId, clientId: clientId);
        await kit.SaveAsync(ct, "Já existe coleta com esta referência para o cliente.");
        return p;
    }

    public Task<Pickup> CreateAdminAsync(AdminPickupInput i, CancellationToken ct)
    {
        if (i.ClientId is not { } clientId) throw Errors.Field("/clientId", "obrigatorio", "Informe o cliente.");
        if (i.BranchId is not { } branchId) throw Errors.Field("/branchId", "obrigatorio", "Informe a filial.");
        return CreateAsync(clientId, branchId, new PickupInput(i.Ref, i.Origin, i.Window, i.ServiceId, i.ExpectedVolumes, i.Notes), "admin", ct);
    }

    public async Task<Pickup> CreateClientAsync(PickupInput input, CancellationToken ct)
    {
        var branch = await shipments.ClientBranchAsync(ct);
        return await CreateAsync(kit.Rc.RequireClient(), branch, input, "client", ct);
    }

    private static string WindowText(DateTimeOffset start, DateTimeOffset end) =>
        $"{start.ToUniversalTime():yyyy-MM-dd'T'HH:mm'Z'} → {end.ToUniversalTime():yyyy-MM-dd'T'HH:mm'Z'}";

    // ================================================================== leitura

    private async Task<Pickup> LoadAsync(Guid id, bool forCommand, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var p = await Db.Set<Pickup>().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct) ?? throw Errors.NotFound();
        if (!kit.ClientPortal && !kit.InScope(p.BranchId)) throw Errors.NotFound();
        if (forCommand)
        {
            await kit.LockAsync("pickup:" + p.Id, ct);
            await Db.Entry(p).ReloadAsync(ct);
        }
        return p;
    }

    private IQueryable<Pickup> Query(Guid? branchId, Guid? clientId, string? status, DateTimeOffset? from, DateTimeOffset? to, Guid? courierId,
        string? q)
    {
        var tenant = kit.Tenant;
        var query = Db.Set<Pickup>().AsNoTracking().Where(p => p.TenantId == tenant);
        if (!kit.ClientPortal && !kit.Global)
        {
            var scope = kit.Branches.ToList();
            query = query.Where(p => scope.Contains(p.BranchId));
        }
        if (branchId is { } b) query = query.Where(p => p.BranchId == b);
        if (clientId is { } c) query = query.Where(p => p.ClientId == c);
        if (status is not null)
        {
            if (!PickupStates.All.Contains(status)) throw Errors.Field("/status", "invalido", "Status desconhecido.");
            query = query.Where(p => p.Status == status);
        }
        if (from is { } f) query = query.Where(p => p.WindowEnd > f);
        if (to is { } t) query = query.Where(p => p.WindowStart < t);
        if (courierId is { } cr) query = query.Where(p => p.CourierId == cr);
        if (q is not null)
        {
            var like = "%" + q.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(p => EF.Functions.ILike(p.Ref, like));
        }
        return query;
    }

    public static PickupView ToView(Pickup p) => new(p.Id, p.Version, p.CreatedAt, p.UpdatedAt, p.BranchId, p.ClientId, p.Ref, p.ServiceId,
        new WindowView(p.WindowStart, p.WindowEnd), p.ExpectedVolumes, p.CourierId, p.Status, p.CollectedAt, p.OriginAddress.Municipality);

    public static ClientPickupView ToClientView(Pickup p) => new(p.Id, p.Version, p.CreatedAt, p.UpdatedAt, p.Ref, p.ServiceId,
        new WindowView(p.WindowStart, p.WindowEnd), p.ExpectedVolumes, p.Status, p.CollectedAt, p.OriginAddress.Municipality);

    public async Task<Page<PickupView>> ListAsync(PageQuery page, Guid? branchId, Guid? clientId, string? status, DateTimeOffset? from,
        DateTimeOffset? to, Guid? courierId, CancellationToken ct)
    {
        var q = page.Validate(Sort.Keys.ToList());
        var r = await Query(branchId, clientId, status, from, to, courierId, q).ToPageAsync(page, Sort, p => p.Id, p => p, ct: ct);
        return new Page<PickupView>(r.Items.Select(ToView).ToList(), r.PageNumber, r.PageSize, r.Total);
    }

    public async Task<Page<ClientPickupView>> ListClientAsync(PageQuery page, string? status, DateTimeOffset? from, DateTimeOffset? to,
        CancellationToken ct)
    {
        var q = page.Validate(Sort.Keys.ToList());
        var r = await Query(null, kit.Rc.RequireClient(), status, from, to, null, q).ToPageAsync(page, Sort, p => p.Id, p => p, ct: ct);
        return new Page<ClientPickupView>(r.Items.Select(ToClientView).ToList(), r.PageNumber, r.PageSize, r.Total);
    }

    public async Task<PickupDetail> DetailAsync(Guid id, CancellationToken ct) => await DetailOfAsync(await LoadAsync(id, false, ct), ct);

    public async Task<PickupDetail> DetailOfAsync(Pickup p, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var shipmentIds = await Db.Set<PickupShipment>().AsNoTracking().Where(x => x.TenantId == tenant && x.PickupId == p.Id && x.Active)
            .OrderBy(x => x.CreatedAt).Select(x => x.ShipmentId).ToListAsync(ct);
        var events = await Db.Set<PickupEvent>().AsNoTracking().Where(e => e.TenantId == tenant && e.PickupId == p.Id)
            .OrderBy(e => e.OccurredAt).ThenBy(e => e.Sequence).ToListAsync(ct);
        return new PickupDetail(p.Id, p.Version, p.CreatedAt, p.UpdatedAt, p.BranchId, p.ClientId, p.Ref, p.ServiceId,
            new WindowView(p.WindowStart, p.WindowEnd), p.ExpectedVolumes, p.CourierId, p.Status, p.CollectedAt, p.OriginAddress.Municipality,
            OpsKit.ContactView(p.OriginName, p.OriginPhone, p.OriginEmail, p.OriginAddress), p.Notes, p.VehicleId,
            p.ExceptionReason is { } r && p.ExceptionDueAt is { } d ? new CoverageExceptionView(r, d) : null, shipmentIds,
            events.Select(e => OpsKit.ToEventView(e.Id, e.Sequence, e.EventType, e.OccurredAt, e.RecordedAt, e.ActorId, e.SourceId, e.PayloadJson)).ToList(),
            p.CollectedVolumes, p.DiscrepancyReason, p.FailureReasonCode);
    }

    public async Task<ClientPickupDetail> ClientDetailAsync(Guid id, CancellationToken ct)
    {
        var p = await LoadAsync(id, false, ct);
        var tenant = kit.Tenant;
        var events = await Db.Set<PickupEvent>().AsNoTracking().Where(e => e.TenantId == tenant && e.PickupId == p.Id && e.PublicJson != null)
            .OrderBy(e => e.OccurredAt).ThenBy(e => e.Sequence).Select(e => new { e.EventType, e.OccurredAt, e.PublicJson }).ToListAsync(ct);
        return new ClientPickupDetail(p.Id, p.Version, p.CreatedAt, p.UpdatedAt, p.Ref, p.ServiceId, new WindowView(p.WindowStart, p.WindowEnd),
            p.ExpectedVolumes, p.Status, p.CollectedAt, p.OriginAddress.Municipality,
            OpsKit.ContactView(p.OriginName, p.OriginPhone, p.OriginEmail, p.OriginAddress), p.Notes,
            events.Select(e => OpsKit.ToClientEventView(e.EventType, e.OccurredAt, e.PublicJson!)).ToList());
    }

    public async Task<ClientPickupView> ClientViewAsync(Guid id, CancellationToken ct) => ToClientView(await LoadAsync(id, false, ct));

    public async Task<PickupView> ViewAsync(Guid id, CancellationToken ct) => ToView(await LoadAsync(id, false, ct));

    // ================================================================== EP-09-04 · aceite/agendamento

    private (DateTimeOffset Start, DateTimeOffset End) FutureWindow(WindowInput? w, string field = "/window")
    {
        if (w is null) throw Errors.Field(field, "obrigatorio", "Informe a janela.");
        OperacaoRules.RequireWindow(field, w.StartAt, w.EndAt);
        if (w.StartAt <= kit.Now)
            throw new ProblemException(422, "REGRA_VIOLADA", "A janela de coleta deve ser futura.",
                [new FieldError(field + "/startAt", "passado", "Informe um início posterior ao momento atual.")]);
        return (w.StartAt!.Value, w.EndAt!.Value);
    }

    public async Task<Pickup> AcceptAsync(Guid id, long expectedVersion, PickupAcceptInput input, CancellationToken ct)
    {
        var (start, end) = FutureWindow(input.Window);
        var p = await LoadAsync(id, true, ct);
        OpsKit.RequireVersion(p.Version, expectedVersion);
        if (!OperacaoRules.CanSchedule(p.Status)) throw Errors.State("A coleta já foi agendada ou encerrada.");
        var now = kit.Now;
        var chosen = await services.FindVersionAsync(p.ServiceId, ct) ?? throw Errors.NotFound();
        var current = await services.ResolveAsync(chosen.Code, now, ct);
        if (current is not { Active: true })
            throw new ProblemException(422, "REGRA_VIOLADA", "O serviço não está disponível.",
                [new FieldError("/serviceId", "servico-indisponivel", "Serviço sem versão vigente ativa.")]);
        var elig = await eligibility.CheckAsync(new EligibilityRequest(p.ClientId, p.BranchId, ShipmentService.ToInput(p.OriginAddress), current.Id,
            null, p.ExpectedVolumes, "pickup", new WindowInput(start, end)), false, ct);
        var (exceptionReason, exceptionDue) = shipments.Coverage(elig, input.Exception, input.ExplicitPrice, "coletas.schedule", now);

        // Preço próprio da coleta: explícito (supervisor) ou adicional COLETA da tarifa vigente; senão incluída no frete.
        string? charge = null;
        string source = "included";
        Guid? tariffId = null;
        int? tariffRevision = null;
        string? priceReason = null;
        if (!string.IsNullOrWhiteSpace(input.ExplicitPrice))
        {
            if (!kit.Supervisor("coletas.schedule")) throw Errors.Forbidden("Preço explícito exige supervisor autorizado.");
            var amount = TariffText.Parse("/explicitPrice", input.ExplicitPrice, 2, 1_000_000m);
            priceReason = OrgValidation.Text("/reason", input.Reason ?? exceptionReason, 1000);
            charge = TariffText.Json(new List<MoneyPart> { new("explicit", "Coleta com preço explícito autorizado", amount) });
            source = "explicit";
        }
        else if (await pricing.ResolveAsync(current.Id, p.ClientId, p.BranchId, elig.AreaId, now, ct) is { } tariff)
        {
            var extra = tariff.Rates.Extras.FirstOrDefault(x => x.Code == PickupExtraCode);
            if (extra is not null)
            {
                charge = TariffText.Json(new List<MoneyPart> { new("extra", extra.Label, extra.Amount, extra.Code) });
                source = "tariff";
                tariffId = tariff.Id;
                tariffRevision = tariff.Revision;
            }
        }

        var before = WindowText(p.WindowStart, p.WindowEnd);
        p.ServiceId = current.Id;
        p.WindowStart = start;
        p.WindowEnd = end;
        p.Status = PickupStates.Scheduled;
        p.AcceptedAt = now;
        p.ChargeJson = charge;
        p.PriceSource = source;
        p.TariffId = tariffId;
        p.TariffRevision = tariffRevision;
        if (exceptionReason is not null)
        {
            p.ExceptionReason = exceptionReason;
            p.ExceptionDueAt = exceptionDue;
            p.ExceptionApprovedBy = kit.Rc.MembershipId;
        }
        var clock = await clocks.StartForPickupAsync(p, current, now, exceptionDue, ct);
        var changes = new List<FieldChangeView>
        {
            new("status", PickupStates.Requested, PickupStates.Scheduled), new("window", before, WindowText(start, end)), new("priceSource", null, source),
        };
        if (exceptionReason is not null) changes.Add(new FieldChangeView("coverageException", null, "aprovada"));
        kit.AppendPickupEvent(p, "pickup.scheduled", now, "Coleta aceita e agendada.", changes,
            new OpsKit.PublicData("Coleta agendada", OpsKit.Local(start, clock.Timezone) + " a " + OpsKit.Local(end, clock.Timezone),
                p.OriginAddress.Municipality));
        kit.Audit.Record("coletas.schedule", "pickup", p.Id, changes.Select(c => new FieldChange(c.Field, c.Before, c.After)),
            exceptionReason ?? priceReason, branchId: p.BranchId, clientId: p.ClientId);
        await PublishAsync(p, "coleta.aceita", ct);
        await kit.SaveAsync(ct);
        return p;
    }

    private async Task PublishAsync(Pickup p, string eventType, CancellationToken ct)
    {
        var client = await clients.FindAsync(p.ClientId, ct);
        var audience = client is { ContactRestricted: true } ? (Guid?)null : p.ClientId;
        outbox.Publish(new DomainEvent(eventType, "pickup", p.Id, p.BranchId, audience, new Dictionary<string, string> { ["ref"] = p.Ref }));
    }

    // ================================================================== EP-09-05 · reagendamento (mesmo relógio)

    public async Task<Pickup> RescheduleAsync(Guid id, long expectedVersion, RescheduleInput input, CancellationToken ct)
    {
        var (start, end) = FutureWindow(input.Window);
        var reason = OrgValidation.Text("/reason", input.Reason, 1000);
        var p = await LoadAsync(id, true, ct);
        OpsKit.RequireVersion(p.Version, expectedVersion);
        if (!OperacaoRules.CanReschedule(p.Status)) throw Errors.State("Somente coleta agendada, atribuída ou com insucesso pode ser reagendada.");
        var now = kit.Now;
        var before = WindowText(p.WindowStart, p.WindowEnd);
        var previous = p.Status;
        if (p.Status == PickupStates.Assigned) await reservations.ReleaseAsync(p.Id, null, "Coleta reagendada", ct);
        p.WindowStart = start;
        p.WindowEnd = end;
        p.Status = PickupStates.Scheduled;
        p.CourierId = null;
        p.VehicleId = null;
        p.UpdatedAt = now;
        var changes = new List<FieldChangeView> { new("window", before, WindowText(start, end)), new("status", previous, PickupStates.Scheduled) };
        kit.AppendPickupEvent(p, "pickup.rescheduled", now, "Coleta reagendada: " + reason, changes,
            new OpsKit.PublicData("Coleta reagendada", OpsKit.Local(start) + " a " + OpsKit.Local(end), p.OriginAddress.Municipality));
        kit.Audit.Record("coletas.reschedule", "pickup", p.Id, changes.Select(c => new FieldChange(c.Field, c.Before, c.After)), reason,
            branchId: p.BranchId, clientId: p.ClientId);
        await kit.SaveAsync(ct);
        return p;
    }

    // ================================================================== EP-09-06 / EP-09-14 · cancelamento

    public async Task<Pickup> CancelAsync(Guid id, long expectedVersion, CancelInput input, CancellationToken ct)
    {
        var reason = OrgValidation.Text("/reason", input.Reason, 1000);
        var p = await LoadAsync(id, true, ct);
        OpsKit.RequireVersion(p.Version, expectedVersion);
        if (!OperacaoRules.CanCancel(p.Status, kit.ClientPortal))
            throw Errors.State(kit.ClientPortal
                ? "A coleta já foi agendada. Fale com a transportadora para cancelar."
                : "A coleta já foi encerrada e não pode ser cancelada.");
        var now = kit.Now;
        var previous = p.Status;
        await reservations.ReleaseAsync(p.Id, null, "Coleta cancelada", ct);
        await clocks.CancelAsync(null, p.Id, now, ct);
        p.Status = PickupStates.Canceled;
        p.CanceledAt = now;
        p.CancelReason = reason;
        kit.AppendPickupEvent(p, "pickup.canceled", now, "Coleta cancelada.", [new FieldChangeView("status", previous, PickupStates.Canceled)],
            new OpsKit.PublicData("Coleta cancelada", null, p.OriginAddress.Municipality));
        kit.Audit.Record(kit.ClientPortal ? "coletas.cancel-client" : "coletas.cancel", "pickup", p.Id,
            [new FieldChange("status", previous, PickupStates.Canceled)], reason, branchId: p.BranchId, clientId: p.ClientId);
        await kit.SaveAsync(ct);
        return p;
    }

    // ================================================================== EP-09-07 · atribuição manual com reserva de frota

    public async Task<Pickup> AssignAsync(Guid id, long expectedVersion, AssignInput input, CancellationToken ct)
    {
        if (input.CourierId is not { } courierId) throw Errors.Field("/courierId", "obrigatorio", "Informe o entregador.");
        if (input.VehicleId is not { } vehicleId) throw Errors.Field("/vehicleId", "obrigatorio", "Informe o veículo.");
        if (input.Window is null) throw Errors.Field("/window", "obrigatorio", "Informe a janela.");
        OperacaoRules.RequireWindow("/window", input.Window.StartAt, input.Window.EndAt);
        var (start, end) = (input.Window.StartAt!.Value, input.Window.EndAt!.Value);
        if (end <= kit.Now) throw Errors.Field("/window/endAt", "passado", "A janela de execução deve terminar no futuro.");
        var p = await LoadAsync(id, true, ct);
        OpsKit.RequireVersion(p.Version, expectedVersion);
        if (!OperacaoRules.CanAssign(p.Status)) throw Errors.State("Somente coleta agendada pode ser atribuída.");

        var tenant = kit.Tenant;
        var courier = await Db.Couriers.AsNoTracking().SingleOrDefaultAsync(c => c.TenantId == tenant && c.Id == courierId, ct);
        var enabled = courier is not null && await Db.CourierBranches.AsNoTracking()
            .AnyAsync(cb => cb.TenantId == tenant && cb.CourierId == courierId && cb.BranchId == p.BranchId, ct);
        if (courier is null || !enabled) throw Errors.Field("/courierId", "inexistente", "Entregador inexistente ou não habilitado na filial da coleta.");
        var vehicle = await Db.Vehicles.AsNoTracking().SingleOrDefaultAsync(v => v.TenantId == tenant && v.Id == vehicleId, ct);
        if (vehicle is null || vehicle.BranchId != p.BranchId) throw Errors.Field("/vehicleId", "inexistente", "Veículo inexistente ou de outra filial.");

        var fields = new List<FieldError>();
        if (!courier.Active) fields.Add(new FieldError("/courierId", "inactive", "Entregador inativo."));
        if (!vehicle.Active) fields.Add(new FieldError("/vehicleId", "inactive", "Veículo inativo."));
        var ca = await availability.CheckAsync(courierId, null, start, end, ct);
        if (!ca.Available && courier.Active) fields.Add(new FieldError("/courierId", ca.Reason ?? "indisponivel", AvailabilityText(ca.Reason)));
        var va = await availability.CheckAsync(null, vehicleId, start, end, ct);
        if (!va.Available && vehicle.Active) fields.Add(new FieldError("/vehicleId", va.Reason ?? "indisponivel", AvailabilityText(va.Reason)));
        foreach (var limit in await availability.CapacityViolationsAsync(vehicleId, new Load(0, 0, p.ExpectedVolumes), ct))
            fields.Add(new FieldError("/vehicleId", "capacidade", $"A carga prevista excede o limite do veículo ({limit})."));
        if (fields.Count > 0) throw new ProblemException(422, "REGRA_VIOLADA", "O entregador ou o veículo não pode atender esta coleta.", fields);

        var now = kit.Now;
        var previousCourier = p.CourierId;
        await reservations.ReleaseAsync(p.Id, null, "Reatribuição da coleta", ct);
        await reservations.ReserveAsync(new FleetReservationRequest(p.BranchId, null, p.Id, p.ClientId,
            [new ReservedResource("courier", courierId), new ReservedResource("vehicle", vehicleId)], start, end), ct);
        p.CourierId = courierId;
        p.VehicleId = vehicleId;
        p.Status = PickupStates.Assigned;
        p.UpdatedAt = now;
        var changes = new List<FieldChangeView>
        {
            new("courierId", previousCourier?.ToString(), courierId.ToString()), new("vehicleId", null, vehicleId.ToString()),
            new("execution", null, WindowText(start, end)),
        };
        kit.AppendPickupEvent(p, "pickup.assigned", now, $"Coleta atribuída a {courier.Code} com o veículo {vehicle.Code}.", changes,
            new OpsKit.PublicData("Coleta em preparação", null, p.OriginAddress.Municipality));
        kit.Audit.Record("coletas.assign", "pickup", p.Id, changes.Select(c => new FieldChange(c.Field, c.Before, c.After)),
            branchId: p.BranchId, clientId: p.ClientId);
        await kit.SaveAsync(ct);
        return p;
    }

    private static string AvailabilityText(string? reason) => reason switch
    {
        "inactive" => "Recurso inativo.",
        "blocked" => "Recurso bloqueado no intervalo.",
        "no-window" => "Recurso sem janela de disponibilidade cadastrada.",
        "outside-window" => "Intervalo fora da janela de disponibilidade.",
        _ => "Recurso indisponível no intervalo.",
    };

    private async Task<DateTimeOffset> OccurredAsync(DateTimeOffset? occurredAt, CancellationToken ct)
    {
        if (occurredAt is not { } at) throw Errors.Field("/occurredAt", "obrigatorio", "Informe quando ocorreu.");
        var now = kit.Now;
        if (at > now + TimeSpan.FromMinutes(5)) throw Errors.Field("/occurredAt", "futuro", "A ocorrência não pode estar no futuro.");
        var s = await settings.ResolveAsync(now, ct);
        if (at < now - TimeSpan.FromHours(s.MaxBackdateHours))
            throw Errors.Field("/occurredAt", "retroativo", $"Registro retroativo limitado a {s.MaxBackdateHours} h.");
        return at;
    }

    // ================================================================== EP-09-08 · recolhimento com posse

    public async Task<Pickup> CollectAsync(Guid id, long expectedVersion, CollectInput input, CancellationToken ct)
    {
        var shipmentIds = (input.ShipmentIds ?? []).Distinct().ToList();
        var volumeIds = (input.VolumeIds ?? []).Distinct().ToList();
        if (shipmentIds.Count == 0) throw Errors.Field("/shipmentIds", "obrigatorio", "Vincule ao menos uma encomenda antes de concluir com carga.");
        if (volumeIds.Count == 0) throw Errors.Field("/volumeIds", "obrigatorio", "Informe os volumes recolhidos.");
        if (shipmentIds.Count > 500 || volumeIds.Count > 5000) throw Errors.Field("/volumeIds", "limite", "Quantidade acima do limite por coleta.");
        var occurredAt = await OccurredAsync(input.OccurredAt, ct);
        var discrepancy = OrgValidation.OptionalText("/discrepancyReason", input.DiscrepancyReason, 1000);
        var p = await LoadAsync(id, true, ct);
        OpsKit.RequireVersion(p.Version, expectedVersion);
        if (!OperacaoRules.CanCollect(p.Status))
            throw Errors.State(p.Status == PickupStates.Collected ? "A coleta já foi recolhida." : "Atribua entregador e veículo antes de registrar o recolhimento.");

        var tenant = kit.Tenant;
        var ships = await Db.Set<Shipment>().Where(s => s.TenantId == tenant && shipmentIds.Contains(s.Id)).ToListAsync(ct);
        if (ships.Count != shipmentIds.Count) throw Errors.Field("/shipmentIds", "inexistente", "Encomenda inexistente.");
        foreach (var s in ships)
        {
            if (s.ClientId != p.ClientId || s.BranchId != p.BranchId)
                throw Errors.Field("/shipmentIds", "outro-cliente", $"A encomenda {s.Ref} é de outro cliente ou filial.");
            if (s.AcceptedAt is null || s.CanceledAt is not null)
                throw Errors.Field("/shipmentIds", "nao-aceita", $"A encomenda {s.Ref} precisa estar aceita.");
        }
        var linked = await Db.Set<PickupShipment>().AsNoTracking()
            .Where(x => x.TenantId == tenant && x.Active && shipmentIds.Contains(x.ShipmentId) && x.PickupId != p.Id).Select(x => x.ShipmentId).ToListAsync(ct);
        if (linked.Count > 0) throw Errors.State("Encomenda já vinculada a outra coleta ativa.");
        var volumes = await Db.Set<Volume>().AsNoTracking().Where(v => v.TenantId == tenant && volumeIds.Contains(v.Id)).ToListAsync(ct);
        if (volumes.Count != volumeIds.Count || volumes.Any(v => !shipmentIds.Contains(v.ShipmentId)))
            throw Errors.Field("/volumeIds", "inexistente", "Volume inexistente ou de encomenda não vinculada.");
        var labeled = await Db.Set<OperationalDocument>().AsNoTracking()
            .Where(d => d.TenantId == tenant && d.Kind == "label" && d.Status == "active" && d.VolumeId != null && volumeIds.Contains(d.VolumeId.Value))
            .Select(d => d.VolumeId!.Value).Distinct().ToListAsync(ct);
        var unlabeled = volumes.Where(v => !labeled.Contains(v.Id)).Select(v => v.Code).ToList();
        if (unlabeled.Count > 0)
            throw new ProblemException(422, "REGRA_VIOLADA", "Etiquete os volumes antes de concluir a coleta.",
                [new FieldError("/volumeIds", "sem-etiqueta", "Volumes sem etiqueta ativa: " + string.Join(", ", unlabeled.Take(10)))]);
        if (volumes.Count != p.ExpectedVolumes && discrepancy is null)
            throw new ProblemException(422, "REGRA_VIOLADA", "A quantidade recolhida difere da prevista.",
                [new FieldError("/discrepancyReason", "obrigatorio", $"Previstos {p.ExpectedVolumes}, recolhidos {volumes.Count}: justifique a divergência.")]);

        var now = kit.Now;
        foreach (var s in ships)
        {
            Db.Add(new PickupShipment
            {
                Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = p.BranchId, ClientId = p.ClientId, PickupId = p.Id, ShipmentId = s.Id,
                CreatedAt = now,
            });
        }
        p.Status = PickupStates.Collected;
        p.CollectedAt = occurredAt;
        p.CollectedVolumes = volumes.Count;
        p.DiscrepancyReason = discrepancy;
        p.UpdatedAt = now;
        await kit.SaveAsync(ct);
        await custody.MoveAsync(new CustodyMove(volumeIds, new HolderRef(HolderKinds.Courier, p.CourierId, p.BranchId), "pickup-collect", occurredAt,
            "pickup", p.Id), ct);
        await clocks.CompleteAsync(null, p.Id, occurredAt, ct);
        await reservations.ReleaseAsync(p.Id, null, "Coleta concluída", ct);
        var changes = new List<FieldChangeView>
        {
            new("status", PickupStates.Assigned, PickupStates.Collected), new("volumes", null, volumes.Count.ToString(CultureInfo.InvariantCulture)),
            new("shipments", null, ships.Count.ToString(CultureInfo.InvariantCulture)),
        };
        if (discrepancy is not null) changes.Add(new FieldChangeView("discrepancy", null, $"previstos {p.ExpectedVolumes}"));
        kit.AppendPickupEvent(p, "pickup.collected", occurredAt,
            discrepancy is null ? "Coleta realizada com a quantidade prevista." : "Coleta realizada com divergência: " + discrepancy, changes,
            new OpsKit.PublicData("Coleta realizada", $"{volumes.Count} volume(s)", p.OriginAddress.Municipality));
        kit.Audit.Record("coletas.collect", "pickup", p.Id, changes.Select(c => new FieldChange(c.Field, c.Before, c.After)), discrepancy,
            branchId: p.BranchId, clientId: p.ClientId);
        var client = await clients.FindAsync(p.ClientId, ct);
        foreach (var s in ships)
        {
            outbox.Publish(new DomainEvent("entrega.evento", "shipment", s.Id, s.BranchId, client is { ContactRestricted: true } ? null : s.ClientId,
                new Dictionary<string, string> { ["ref"] = s.Ref, ["evento"] = "Coletado", ["codigo"] = s.TrackingCode }));
        }
        await kit.SaveAsync(ct);
        return p;
    }

    // ================================================================== EP-09-09 · insucesso

    public async Task<Pickup> FailAsync(Guid id, long expectedVersion, FailInput input, CancellationToken ct)
    {
        var occurredAt = await OccurredAsync(input.OccurredAt, ct);
        var notes = OrgValidation.OptionalText("/notes", input.Notes, 1000);
        var code = OrgValidation.Code("/reasonCode", input.ReasonCode);
        var reason = await reasons.ResolveAsync(code, ct);
        if (reason is null || !reason.Active || reason.Category != "pickup")
            throw Errors.Field("/reasonCode", "invalido", "Use um motivo ativo da categoria coleta.");
        var p = await LoadAsync(id, true, ct);
        OpsKit.RequireVersion(p.Version, expectedVersion);
        if (!OperacaoRules.CanFail(p.Status)) throw Errors.State("Somente coleta agendada ou atribuída pode registrar insucesso.");
        var now = kit.Now;
        var previous = p.Status;
        await reservations.ReleaseAsync(p.Id, null, "Insucesso da coleta", ct);
        p.Status = PickupStates.Failed;
        p.FailedAt = occurredAt;
        p.FailureReasonCode = reason.Code;
        p.UpdatedAt = now;
        var changes = new List<FieldChangeView>
        {
            new("status", previous, PickupStates.Failed), new("reasonCode", null, reason.Code), new("reasonRevision", null, reason.Revision.ToString(CultureInfo.InvariantCulture)),
        };
        kit.AppendPickupEvent(p, "pickup.failed", occurredAt, $"Insucesso: {reason.Label}." + (notes is null ? "" : " " + notes), changes,
            new OpsKit.PublicData(reason.PublicLabel ?? "Coleta não realizada", null, p.OriginAddress.Municipality, "A transportadora fará novo agendamento."));
        kit.Audit.Record("coletas.fail", "pickup", p.Id, changes.Select(c => new FieldChange(c.Field, c.Before, c.After)), notes,
            branchId: p.BranchId, clientId: p.ClientId);
        await kit.SaveAsync(ct);
        return p;
    }
}
