using Microsoft.EntityFrameworkCore.Storage;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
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
/// M10 · encomendas e rastreamento (EP-10-01 a EP-10-13). Comandos sem dependência de HttpContext: a idempotência de
/// requisição fica no controller e os mesmos métodos rodam em itens de lote do M23.
/// </summary>
public sealed class ShipmentService(
    OpsKit kit, IClientCatalog clients, IServiceCatalog services, IEligibilityService eligibility, IPricingService pricing,
    ISlaClockService clocks, OutboxPublisher outbox) : IShipmentCommands
{
    private AppDbContext Db => kit.Db;

    public static readonly IReadOnlyDictionary<string, System.Linq.Expressions.Expression<Func<Shipment, object>>> Sort =
        new Dictionary<string, System.Linq.Expressions.Expression<Func<Shipment, object>>>
        {
            ["createdAt"] = s => s.CreatedAt, ["updatedAt"] = s => s.UpdatedAt, ["ref"] = s => s.Ref, ["dueAt"] = s => s.DueAt!,
            ["acceptedAt"] = s => s.AcceptedAt!, ["trackingState"] = s => s.TrackingState,
        };

    // ================================================================== validação da entrada

    private sealed record Parsed(
        string Ref, (string Name, string? Phone, string? Email, Address Address) Origin, (string Name, string? Phone, string? Email, Address Address) Destination,
        Guid? RecipientId, Guid ServiceId, List<(int Ordinal, CargoVolume Cargo)> Volumes, DateTimeOffset? WindowStart, DateTimeOffset? WindowEnd,
        string? Notes, List<string> ExtraCodes)
    {
        public string Hash => Idempotency.HashOf("shipment", new
        {
            Ref = OperacaoRules.NormalizeRef(Ref), Origin, Destination, RecipientId, ServiceId,
            Volumes = Volumes.OrderBy(v => v.Ordinal).Select(v => new { v.Ordinal, v.Cargo.WeightKg, v.Cargo.LengthCm, v.Cargo.WidthCm, v.Cargo.HeightCm }),
            WindowStart = WindowStart?.ToUniversalTime(), WindowEnd = WindowEnd?.ToUniversalTime(), Notes, ExtraCodes,
        });
    }

    private async Task<Parsed> ParseAsync(Guid clientId, ShipmentInput input, CancellationToken ct)
    {
        var reference = OrgValidation.Text("/ref", input.Ref, 100);
        var origin = OpsKit.Contact("/origin", input.Origin);
        var destination = OpsKit.Contact("/destination", input.Destination);
        if (input.ServiceId is not { } serviceId) throw Errors.Field("/serviceId", "obrigatorio", "Informe o serviço.");
        var list = input.Volumes ?? [];
        var cargo = PricingService.ParseVolumes(list);
        var volumes = list.Select((v, i) => (v.Ordinal!.Value, cargo[i])).ToList();
        DateTimeOffset? ws = null, we = null;
        if (input.Window is { } w)
        {
            OperacaoRules.RequireWindow("/window", w.StartAt, w.EndAt);
            (ws, we) = (w.StartAt, w.EndAt);
        }
        var notes = OrgValidation.OptionalText("/notes", input.Notes, 1000);
        var extras = input.ExtraCodes ?? [];
        if (extras.Count > 30) throw Errors.Field("/extraCodes", "limite", "Use até 30 adicionais.");
        var codes = extras.Select((c, i) => OrgValidation.Code($"/extraCodes/{i}", c)).Distinct(StringComparer.Ordinal).ToList();

        var tenant = kit.Tenant;
        var service = await services.FindVersionAsync(serviceId, ct) ?? throw Errors.Field("/serviceId", "inexistente", "Serviço inexistente.");
        if (await services.ResolveAsync(service.Code, kit.Now, ct) is not { Active: true })
            throw new ProblemException(422, "REGRA_VIOLADA", "O serviço não está disponível.",
                [new FieldError("/serviceId", "servico-indisponivel", "Serviço sem versão vigente ativa.")]);
        if (input.RecipientId is { } rid &&
            !await Db.Recipients.AsNoTracking().AnyAsync(r => r.TenantId == tenant && r.Id == rid && r.ClientId == clientId, ct))
            throw Errors.Field("/recipientId", "inexistente", "Destinatário inexistente na agenda do cliente.");
        return new Parsed(reference, origin, destination, input.RecipientId, serviceId, volumes, ws, we, notes, codes);
    }

    private async Task<ClientSnapshot> OrderingClientAsync(Guid clientId, Guid branchId, CancellationToken ct)
    {
        var client = await clients.FindAsync(clientId, ct) ?? throw Errors.Field("/clientId", "inexistente", "Cliente inexistente.");
        if (!await CanOrderAsync(client, branchId, ct))
            throw new ProblemException(422, "REGRA_VIOLADA", "O cliente não pode contratar nesta filial.",
                [new FieldError("/branchId", "sem-vinculo", "Cliente inativo, filial inativa ou cliente sem associação com a filial.")]);
        return client;
    }

    /// <summary>D14: no portal do cliente a filial é a padrão ativa vinculada, inferida no servidor.</summary>
    public async Task<Guid> ClientBranchAsync(CancellationToken ct)
    {
        var clientId = kit.Rc.RequireClient();
        var client = await clients.FindAsync(clientId, ct) ?? throw Errors.NotFound();
        if (client.DefaultBranchId is not { } b || !await CanOrderAsync(client, b, ct))
            throw Errors.Rule("Sua empresa não tem filial padrão ativa para novos pedidos. Fale com a transportadora.");
        return b;
    }

    /// <summary>
    /// Cliente ativo, associado à filial ativa. O portal cliente não lê org.branch: usa a função estreita do PK-03
    /// (org.fn_client_branches), que responde apenas pelo cliente do vínculo.
    /// </summary>
    public async Task<bool> CanOrderAsync(ClientSnapshot client, Guid branchId, CancellationToken ct)
    {
        if (!kit.ClientPortal) return await clients.CanOrderAsync(client.Id, branchId, ct);
        if (!client.Active || client.Id != kit.Rc.ClientId) return false;
        var conn = Db.Database.GetDbConnection();
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = Db.Database.CurrentTransaction?.GetDbTransaction();
        cmd.CommandText = "SELECT count(*) FROM org.fn_client_branches() WHERE active AND branch_id = @b";
        var p = cmd.CreateParameter();
        p.ParameterName = "b";
        p.Value = branchId;
        cmd.Parameters.Add(p);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct)) > 0;
    }

    // ================================================================== criação (IShipmentCommands)

    public async Task<ShipmentCreated> CreateAsync(ShipmentDraft draft, CancellationToken ct)
    {
        if (draft.Channel is not ("admin" or "client" or "import")) throw new ArgumentException("Canal inválido.", nameof(draft));
        if (!kit.ClientPortal && !kit.InScope(draft.BranchId)) throw Errors.Forbidden("A filial está fora do seu alcance.");
        if (kit.ClientPortal && draft.ClientId != kit.Rc.ClientId) throw Errors.Forbidden();
        await OrderingClientAsync(draft.ClientId, draft.BranchId, ct);
        var p = await ParseAsync(draft.ClientId, draft.Input, ct);
        var tenant = kit.Tenant;
        var refNorm = OperacaoRules.NormalizeRef(p.Ref);
        await kit.LockAsync($"shipment-ref:{draft.ClientId}:{refNorm}", ct);
        var existing = await Db.Set<Shipment>().AsNoTracking()
            .Where(s => s.TenantId == tenant && s.ClientId == draft.ClientId && s.RefNorm == refNorm)
            .Select(s => new { s.Id, s.TrackingCode, s.InputHash, s.BranchId }).SingleOrDefaultAsync(ct);
        if (existing is not null)
        {
            if (existing.InputHash == p.Hash && existing.BranchId == draft.BranchId) return new ShipmentCreated(existing.Id, existing.TrackingCode, true);
            throw Errors.Duplicate("Já existe pedido com esta referência para o cliente (inclusive cancelado).");
        }

        var now = kit.Now;
        var s = new Shipment
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = draft.BranchId, ClientId = draft.ClientId, Ref = p.Ref, RefNorm = refNorm,
            TrackingCode = OperacaoRules.NewTrackingCode(), Channel = draft.Channel, InputHash = p.Hash,
        };
        Apply(s, p);
        Db.Add(s);
        foreach (var (ordinal, cargo) in p.Volumes.OrderBy(v => v.Ordinal)) Db.Add(NewVolume(s, ordinal, cargo));
        kit.AppendShipmentEvent(s, "shipment.created", now, $"Pedido registrado com {p.Volumes.Count} volume(s).",
            [new FieldChangeView("ref", null, p.Ref), new FieldChangeView("channel", null, draft.Channel)],
            new OpsKit.PublicData("Pedido registrado", $"{p.Volumes.Count} volume(s)", s.OriginAddress.Municipality));
        kit.Audit.Record("encomendas.create", "shipment", s.Id,
            [new FieldChange("ref", null, p.Ref), new FieldChange("channel", null, draft.Channel), new FieldChange("volumes", null, p.Volumes.Count.ToString(CultureInfo.InvariantCulture))],
            branchId: s.BranchId, clientId: s.ClientId);
        await kit.SaveAsync(ct, "Já existe pedido com esta referência para o cliente (inclusive cancelado).");
        return new ShipmentCreated(s.Id, s.TrackingCode, false);
    }

    private static void Apply(Shipment s, Parsed p)
    {
        s.Ref = p.Ref;
        s.RefNorm = OperacaoRules.NormalizeRef(p.Ref);
        (s.OriginName, s.OriginPhone, s.OriginEmail, s.OriginAddress) = p.Origin;
        (s.DestinationName, s.DestinationPhone, s.DestinationEmail, s.DestinationAddress) = p.Destination;
        s.RecipientId = p.RecipientId;
        s.ServiceId = p.ServiceId;
        s.WindowStart = p.WindowStart;
        s.WindowEnd = p.WindowEnd;
        s.Notes = p.Notes;
        s.ExtraCodes = p.ExtraCodes;
        s.InputHash = p.Hash;
    }

    private static Volume NewVolume(Shipment s, int ordinal, CargoVolume c) => new()
    {
        Id = Guid.CreateVersion7(), TenantId = s.TenantId, BranchId = s.BranchId, ClientId = s.ClientId, ShipmentId = s.Id, Ordinal = ordinal,
        Code = OperacaoRules.NewVolumeCode(), WeightKg = c.WeightKg, LengthCm = c.LengthCm, WidthCm = c.WidthCm, HeightCm = c.HeightCm,
    };

    /// <summary>EP-10-03.</summary>
    public Task<ShipmentCreated> CreateAdminAsync(AdminShipmentInput input, CancellationToken ct)
    {
        if (input.ClientId is not { } clientId) throw Errors.Field("/clientId", "obrigatorio", "Informe o cliente.");
        if (input.BranchId is not { } branchId) throw Errors.Field("/branchId", "obrigatorio", "Informe a filial.");
        return CreateAsync(new ShipmentDraft(clientId, branchId, input.Base, "admin"), ct);
    }

    /// <summary>EP-10-10: cliente do vínculo e filial padrão inferidos no servidor.</summary>
    public async Task<ShipmentCreated> CreateClientAsync(ShipmentInput input, CancellationToken ct)
    {
        var branch = await ClientBranchAsync(ct);
        return await CreateAsync(new ShipmentDraft(kit.Rc.RequireClient(), branch, input, "client"), ct);
    }

    // ================================================================== leitura

    /// <summary>Encomenda visível pelo RLS; no administrativo a alteração exige a filial comercial no alcance.</summary>
    private async Task<Shipment> LoadAsync(Guid id, bool forCommand, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var s = await Db.Set<Shipment>().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct) ?? throw Errors.NotFound();
        if (forCommand && !kit.ClientPortal && !kit.InScope(s.BranchId)) throw Errors.NotFound();
        return s;
    }

    private IQueryable<Shipment> Query(Guid? branchId, Guid? clientId, Guid? serviceId, string? status, DateTimeOffset? from, DateTimeOffset? to,
        string? q)
    {
        var tenant = kit.Tenant;
        var query = Db.Set<Shipment>().AsNoTracking().Where(s => s.TenantId == tenant);
        if (branchId is { } b) query = query.Where(s => s.BranchId == b);
        if (clientId is { } c) query = query.Where(s => s.ClientId == c);
        if (serviceId is { } sv)
        {
            var code = Db.ServiceVersions.Where(v => v.TenantId == tenant && v.Id == sv).Select(v => v.Code);
            query = query.Where(s => Db.ServiceVersions.Any(v => v.TenantId == tenant && v.Id == s.ServiceId && code.Contains(v.Code)));
        }
        if (status is not null)
        {
            if (status == "late") query = query.Where(s => s.DueAt != null && s.DueAt < kit.Now && !Closed.Contains(s.TrackingState));
            else if (!ShipmentStates.All.Contains(status)) throw Errors.Field("/status", "invalido", "Status desconhecido.");
            else query = query.Where(s => s.TrackingState == status);
        }
        if (from is { } f) query = query.Where(s => s.CreatedAt >= f);
        if (to is { } t) query = query.Where(s => s.CreatedAt < t);
        if (q is not null)
        {
            var like = "%" + q.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            var upper = q.Trim().ToUpperInvariant();
            query = query.Where(s => EF.Functions.ILike(s.Ref, like) || s.TrackingCode == upper ||
                                     Db.Set<Volume>().Any(v => v.TenantId == s.TenantId && v.ShipmentId == s.Id && v.Code == upper));
        }
        return query;
    }

    private static readonly string[] Closed = [ShipmentStates.Delivered, ShipmentStates.Returned, ShipmentStates.ClosedPartially, ShipmentStates.Canceled];

    private async Task<Page<T>> PageAsync<T>(IQueryable<Shipment> query, PageQuery page, Func<Shipment, IReadOnlyList<string>, T> map,
        CancellationToken ct)
    {
        var total = await query.LongCountAsync(ct);
        var sort = page.Sort ?? "-createdAt";
        var key = Sort[sort.TrimStart('-')];
        var ordered = sort.StartsWith('-') ? query.OrderByDescending(key) : query.OrderBy(key);
        var rows = await ordered.ThenBy(s => s.Id).Skip((page.EffectivePage - 1) * page.EffectiveSize).Take(page.EffectiveSize).ToListAsync(ct);
        var states = await VolumeStatesAsync(rows.Select(r => r.Id).ToList(), ct);
        return new Page<T>(rows.Select(r => map(r, states.TryGetValue(r.Id, out var v) ? v : [])).ToList(), page.EffectivePage,
            page.EffectiveSize, total);
    }

    private async Task<Dictionary<Guid, IReadOnlyList<string>>> VolumeStatesAsync(List<Guid> ids, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var rows = await Db.Set<Volume>().AsNoTracking().Where(v => v.TenantId == tenant && ids.Contains(v.ShipmentId))
            .Select(v => new { v.ShipmentId, v.State }).ToListAsync(ct);
        return rows.GroupBy(r => r.ShipmentId).ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(x => x.State).ToList());
    }

    public IReadOnlyList<string> Flags(Shipment s)
    {
        var flags = new List<string>();
        if (s.DueAt is { } due && due < kit.Now && !Closed.Contains(s.TrackingState)) flags.Add("late");
        if (s.ExceptionReason is not null) flags.Add("coverage-exception");
        return flags;
    }

    public ShipmentView ToView(Shipment s, IReadOnlyList<string> volumeStates) => new(
        s.Id, s.Version, s.CreatedAt, s.UpdatedAt, s.BranchId, s.ClientId, s.Ref, s.TrackingCode, s.ServiceId, OpsKit.Window(s.WindowStart, s.WindowEnd),
        s.AcceptedAt, s.DueAt, s.TrackingState, s.DestinationAddress.Municipality, OperacaoRules.Counts(volumeStates.ToList()), Flags(s));

    public ClientShipmentView ToClientView(Shipment s, IReadOnlyList<string> volumeStates) => new(
        s.Id, s.Version, s.CreatedAt, s.UpdatedAt, s.Ref, s.TrackingCode, s.ServiceId, OpsKit.Window(s.WindowStart, s.WindowEnd), s.AcceptedAt,
        s.DueAt, s.TrackingState, s.DestinationAddress.Municipality, OperacaoRules.Counts(volumeStates.ToList()), Flags(s));

    /// <summary>EP-10-01.</summary>
    public Task<Page<ShipmentView>> ListAsync(PageQuery page, Guid? branchId, Guid? clientId, Guid? serviceId, string? status,
        DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct)
    {
        var q = page.Validate(Sort.Keys.ToList());
        return PageAsync(Query(branchId, clientId, serviceId, status, from, to, q), page, ToView, ct);
    }

    /// <summary>EP-10-09 (RLS restringe ao cliente do vínculo).</summary>
    public Task<Page<ClientShipmentView>> ListClientAsync(PageQuery page, string? status, DateTimeOffset? from, DateTimeOffset? to,
        CancellationToken ct)
    {
        var q = page.Validate(Sort.Keys.ToList());
        return PageAsync(Query(null, kit.Rc.RequireClient(), null, status, from, to, q), page, ToClientView, ct);
    }

    public static VolumeView ToVolumeView(Volume v, string? locationLabel = null, Shipment? s = null, int? total = null) => new(
        v.Id, v.Version, v.CreatedAt, v.UpdatedAt, v.BranchId, v.ClientId, v.ShipmentId, v.Ordinal, v.Code, OpsKit.Dec(v.WeightKg),
        OpsKit.Dec(v.LengthCm), OpsKit.Dec(v.WidthCm), OpsKit.Dec(v.HeightCm), v.State,
        new HolderView(v.HolderKind, v.HolderId, v.HolderBranchId, locationLabel ?? v.SortingLabel), s?.TrackingState, s?.TrackingCode, total);

    /// <summary>EP-10-02. Filial que recebeu volume transferido vê somente os volumes sob seu manejo (RN-10-04).</summary>
    public async Task<ShipmentDetail> DetailAsync(Guid id, CancellationToken ct)
    {
        var s = await LoadAsync(id, false, ct);
        return await DetailOfAsync(s, ct);
    }

    private async Task<ShipmentDetail> DetailOfAsync(Shipment s, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var volumes = await Db.Set<Volume>().AsNoTracking().Where(v => v.TenantId == tenant && v.ShipmentId == s.Id).OrderBy(v => v.Ordinal).ToListAsync(ct);
        var commercial = kit.InScope(s.BranchId);
        var visible = volumes;
        if (!commercial)
        {
            var handled = await Db.Set<VolumeBranchAccess>().AsNoTracking()
                .Where(a => a.TenantId == tenant && a.ShipmentId == s.Id && a.ActiveHandling).Select(a => new { a.VolumeId, a.BranchId }).ToListAsync(ct);
            var ids = handled.Where(h => kit.InScope(h.BranchId)).Select(h => h.VolumeId).ToHashSet();
            visible = volumes.Where(v => ids.Contains(v.Id)).ToList();
        }
        var pickupId = await Db.Set<PickupShipment>().AsNoTracking().Where(p => p.TenantId == tenant && p.ShipmentId == s.Id && p.Active)
            .Select(p => (Guid?)p.PickupId).FirstOrDefaultAsync(ct);
        var states = volumes.Select(v => v.State).ToList();
        return new ShipmentDetail(s.Id, s.Version, s.CreatedAt, s.UpdatedAt, s.BranchId, s.ClientId, s.Ref, s.TrackingCode, s.ServiceId,
            OpsKit.Window(s.WindowStart, s.WindowEnd), s.AcceptedAt, s.DueAt, s.TrackingState, s.DestinationAddress.Municipality,
            OperacaoRules.Counts(states), Flags(s), OpsKit.ContactView(s.OriginName, s.OriginPhone, s.OriginEmail, s.OriginAddress),
            OpsKit.ContactView(s.DestinationName, s.DestinationPhone, s.DestinationEmail, s.DestinationAddress), s.RecipientId,
            commercial ? s.Notes : null, s.ExtraCodes, s.AreaId,
            visible.Select(v => ToVolumeView(v)).ToList(), pickupId);
    }

    /// <summary>EP-10-11: projeção exclusiva do cliente (sem telefone/e-mail do destinatário).</summary>
    public async Task<ClientShipmentDetail> ClientDetailAsync(Guid id, CancellationToken ct)
    {
        var s = await LoadAsync(id, false, ct);
        var tenant = kit.Tenant;
        var volumes = await Db.Set<Volume>().AsNoTracking().Where(v => v.TenantId == tenant && v.ShipmentId == s.Id).OrderBy(v => v.Ordinal)
            .Select(v => new { v.Ordinal, v.State }).ToListAsync(ct);
        var states = volumes.Select(v => v.State).ToList();
        var a = s.DestinationAddress;
        var actions = new List<string>();
        if (OperacaoRules.CanCancelShipment(s.TrackingState, false, clientPortal: true) && kit.Rc.Has("encomendas.cancel-client")) actions.Add("cancel");
        return new ClientShipmentDetail(s.Id, s.Version, s.CreatedAt, s.UpdatedAt, s.Ref, s.TrackingCode, s.ServiceId,
            OpsKit.Window(s.WindowStart, s.WindowEnd), s.AcceptedAt, s.DueAt, s.TrackingState, a.Municipality, OperacaoRules.Counts(states), Flags(s),
            new ClientDestinationView(a.Municipality, a.Uf, a.Cep, a.Street, a.Number, a.District, a.Complement),
            volumes.Select(v => new ClientVolumeView(v.Ordinal, v.State)).ToList(), actions);
    }

    /// <summary>EP-10-08: livro de eventos por occurredAt com desempate pela sequência do pedido.</summary>
    public async Task<Page<EventView>> EventsAsync(Guid id, PageQuery page, CancellationToken ct)
    {
        page.Validate(["occurredAt"]);
        var s = await LoadAsync(id, false, ct);
        var tenant = kit.Tenant;
        var query = Db.Set<ShipmentEvent>().AsNoTracking().Where(e => e.TenantId == tenant && e.ShipmentId == s.Id);
        var total = await query.LongCountAsync(ct);
        var ordered = page.Sort == "-occurredAt"
            ? query.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Sequence)
            : query.OrderBy(e => e.OccurredAt).ThenBy(e => e.Sequence);
        var rows = await ordered.Skip((page.EffectivePage - 1) * page.EffectiveSize).Take(page.EffectiveSize).ToListAsync(ct);
        return new Page<EventView>(rows.Select(e => OpsKit.ToEventView(e.Id, e.Sequence, e.EventType, e.OccurredAt, e.RecordedAt, e.ActorId,
            e.SourceId, e.PayloadJson)).ToList(), page.EffectivePage, page.EffectiveSize, total);
    }

    /// <summary>EP-10-12: somente eventos publicados (sem notas internas).</summary>
    public async Task<Page<ClientEventView>> ClientEventsAsync(Guid id, PageQuery page, CancellationToken ct)
    {
        page.Validate(["occurredAt"]);
        var s = await LoadAsync(id, false, ct);
        var tenant = kit.Tenant;
        var query = Db.Set<ShipmentEvent>().AsNoTracking().Where(e => e.TenantId == tenant && e.ShipmentId == s.Id && e.PublicJson != null);
        var total = await query.LongCountAsync(ct);
        var ordered = page.Sort == "-occurredAt"
            ? query.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Sequence)
            : query.OrderBy(e => e.OccurredAt).ThenBy(e => e.Sequence);
        var rows = await ordered.Skip((page.EffectivePage - 1) * page.EffectiveSize).Take(page.EffectiveSize)
            .Select(e => new { e.EventType, e.OccurredAt, e.PublicJson }).ToListAsync(ct);
        return new Page<ClientEventView>(rows.Select(e => OpsKit.ToClientEventView(e.EventType, e.OccurredAt, e.PublicJson!)).ToList(),
            page.EffectivePage, page.EffectiveSize, total);
    }

    // ================================================================== EP-10-04 · alteração antes do aceite

    private static readonly HashSet<string> PatchFields =
        ["ref", "origin", "destination", "recipientId", "serviceId", "volumes", "window", "notes", "extraCodes"];

    public async Task<ShipmentDetail> PatchAsync(Guid id, long expectedVersion, JsonElement body, CancellationToken ct)
    {
        if (body.ValueKind != JsonValueKind.Object) throw Errors.Invalid("Envie um objeto com ao menos um campo.");
        var props = body.EnumerateObject().ToList();
        if (props.Count == 0) throw Errors.Invalid("Informe ao menos um campo.");
        foreach (var p in props)
            if (!PatchFields.Contains(p.Name)) throw Errors.Field("/" + p.Name, "desconhecido", "Campo não suportado.");

        var s = await LoadAsync(id, true, ct);
        await kit.LockAsync("shipment:" + s.Id, ct);
        await Db.Entry(s).ReloadAsync(ct);
        OpsKit.RequireVersion(s.Version, expectedVersion);
        if (!OperacaoRules.CanEdit(s.TrackingState))
            throw Errors.State("O pedido só pode ser alterado antes do aceite. Após o aceite, registre correção ou cancele e crie novo pedido.");

        var tenant = kit.Tenant;
        var volumes = await Db.Set<Volume>().Where(v => v.TenantId == tenant && v.ShipmentId == s.Id).OrderBy(v => v.Ordinal).ToListAsync(ct);
        var merged = JsonSerializer.SerializeToNode(CurrentInput(s, volumes), JsonDefaults.Web)!.AsObject();
        foreach (var p in props) merged[p.Name] = JsonNode.Parse(p.Value.GetRawText());
        ShipmentInput input;
        try
        {
            input = merged.Deserialize<ShipmentInput>(JsonDefaults.Web) ?? throw Errors.Invalid("Entrada inválida.");
        }
        catch (JsonException)
        {
            throw Errors.Invalid("Revise o formato dos campos informados.");
        }
        var parsed = await ParseAsync(s.ClientId, input, ct);
        var before = Snapshot(s, volumes);
        var refNorm = OperacaoRules.NormalizeRef(parsed.Ref);
        if (refNorm != s.RefNorm &&
            await Db.Set<Shipment>().AnyAsync(x => x.TenantId == tenant && x.ClientId == s.ClientId && x.RefNorm == refNorm && x.Id != s.Id, ct))
            throw Errors.Duplicate("Já existe pedido com esta referência para o cliente (inclusive cancelado).");
        Apply(s, parsed);
        var byOrdinal = volumes.ToDictionary(v => v.Ordinal);
        foreach (var (ordinal, cargo) in parsed.Volumes)
        {
            if (byOrdinal.Remove(ordinal, out var v))
            {
                (v.WeightKg, v.LengthCm, v.WidthCm, v.HeightCm) = (cargo.WeightKg, cargo.LengthCm, cargo.WidthCm, cargo.HeightCm);
            }
            else
            {
                Db.Add(NewVolume(s, ordinal, cargo));
            }
        }
        foreach (var gone in byOrdinal.Values) Db.Remove(gone);
        var after = Snapshot(s, parsed.Volumes.Select(v => (v.Ordinal, v.Cargo)).ToList());
        var changes = AuditWriter.Diff(before, after).ToList();
        if (changes.Count == 0) return await DetailOfAsync(s, ct);
        s.UpdatedAt = kit.Now; // força nova versão mesmo quando só volumes mudaram
        kit.AppendShipmentEvent(s, "shipment.updated", kit.Now, "Pedido alterado antes do aceite.",
            changes.Select(c => new FieldChangeView(c.Field, Mask(c.Field, c.Before), Mask(c.Field, c.After))).ToList());
        kit.Audit.Record("encomendas.edit", "shipment", s.Id, changes.Select(c => new FieldChange(c.Field, Mask(c.Field, c.Before), Mask(c.Field, c.After))),
            branchId: s.BranchId, clientId: s.ClientId);
        await kit.SaveAsync(ct, "Já existe pedido com esta referência para o cliente (inclusive cancelado).");
        return await DetailOfAsync(s, ct);
    }

    /// <summary>Dados pessoais (nome, telefone, e-mail, endereço) não vão em claro para eventos e trilha.</summary>
    private static string? Mask(string field, string? v) => field.EndsWith("Name", StringComparison.Ordinal) || field.EndsWith("Phone", StringComparison.Ordinal) ||
                                                            field.EndsWith("Email", StringComparison.Ordinal) || field.EndsWith("Address", StringComparison.Ordinal)
        ? (v is null ? null : "alterado")
        : v;

    private static ShipmentInput CurrentInput(Shipment s, List<Volume> volumes) => new(
        s.Ref, Contact(s.OriginName, s.OriginPhone, s.OriginEmail, s.OriginAddress),
        Contact(s.DestinationName, s.DestinationPhone, s.DestinationEmail, s.DestinationAddress), s.RecipientId, s.ServiceId,
        volumes.Select(v => new VolumeInput(v.Ordinal, OpsKit.Dec(v.WeightKg), OpsKit.Dec(v.LengthCm), OpsKit.Dec(v.WidthCm), OpsKit.Dec(v.HeightCm))).ToList(),
        s.WindowStart is { } ws && s.WindowEnd is { } we ? new WindowInput(ws, we) : null, s.Notes, s.ExtraCodes);

    public static AddressInput ToInput(Address a) => new(a.Cep, a.Uf, a.Municipality, a.IbgeCode, a.Street, a.Number, a.Complement, a.District,
        a.Lat?.ToString("0.######", CultureInfo.InvariantCulture), a.Lng?.ToString("0.######", CultureInfo.InvariantCulture));

    private static ContactAddressInput Contact(string name, string? phone, string? email, Address a) => new(name, phone, email, ToInput(a));

    private static Dictionary<string, string?> Snapshot(Shipment s, IEnumerable<Volume> volumes) =>
        Snapshot(s, volumes.Select(v => (v.Ordinal, new CargoVolume(v.WeightKg, v.LengthCm, v.WidthCm, v.HeightCm))).ToList());

    private static Dictionary<string, string?> Snapshot(Shipment s, List<(int Ordinal, CargoVolume Cargo)> volumes) => new()
    {
        ["ref"] = s.Ref, ["originName"] = s.OriginName, ["originPhone"] = s.OriginPhone, ["originEmail"] = s.OriginEmail,
        ["originAddress"] = OrgValidation.Flatten(s.OriginAddress), ["destinationName"] = s.DestinationName, ["destinationPhone"] = s.DestinationPhone,
        ["destinationEmail"] = s.DestinationEmail, ["destinationAddress"] = OrgValidation.Flatten(s.DestinationAddress),
        ["recipientId"] = s.RecipientId?.ToString(), ["serviceId"] = s.ServiceId.ToString(),
        ["window"] = s.WindowStart is null ? null : $"{s.WindowStart:O}/{s.WindowEnd:O}", ["notes"] = s.Notes,
        ["extraCodes"] = string.Join(",", s.ExtraCodes),
        ["volumes"] = string.Join("; ", volumes.OrderBy(v => v.Ordinal).Select(v =>
            $"{v.Ordinal}: {OpsKit.Dec(v.Cargo.WeightKg)} kg {OpsKit.Dec(v.Cargo.LengthCm)}x{OpsKit.Dec(v.Cargo.WidthCm)}x{OpsKit.Dec(v.Cargo.HeightCm)} cm")),
    };

    // ================================================================== EP-10-05 · aceite

    public async Task<ShipmentDetail> AcceptAsync(Guid id, long expectedVersion, ShipmentAcceptInput input, CancellationToken ct)
    {
        var s = await LoadAsync(id, true, ct);
        await kit.LockAsync("shipment:" + s.Id, ct);
        await Db.Entry(s).ReloadAsync(ct);
        OpsKit.RequireVersion(s.Version, expectedVersion);
        if (s.CanceledAt is not null) throw Errors.State("O pedido está cancelado.");
        if (s.AcceptedAt is not null) throw Errors.State("O pedido já foi aceito; o preço e os códigos não mudam.");

        var now = kit.Now;
        var chosen = await services.FindVersionAsync(s.ServiceId, ct) ?? throw Errors.NotFound();
        var current = await services.ResolveAsync(chosen.Code, now, ct);
        if (current is not { Active: true })
            throw new ProblemException(422, "REGRA_VIOLADA", "O serviço não está disponível.",
                [new FieldError("/serviceId", "servico-indisponivel", "Serviço sem versão vigente ativa.")]);
        var tenant = kit.Tenant;
        var volumes = await Db.Set<Volume>().AsNoTracking().Where(v => v.TenantId == tenant && v.ShipmentId == s.Id).OrderBy(v => v.Ordinal).ToListAsync(ct);
        var volumeInputs = volumes.Select(v => new VolumeInput(v.Ordinal, OpsKit.Dec(v.WeightKg), OpsKit.Dec(v.LengthCm), OpsKit.Dec(v.WidthCm),
            OpsKit.Dec(v.HeightCm))).ToList();
        var window = s.WindowStart is { } ws && s.WindowEnd is { } we ? new WindowInput(ws, we) : null;
        var elig = await eligibility.CheckAsync(new EligibilityRequest(s.ClientId, s.BranchId, ToInput(s.DestinationAddress), current.Id, volumeInputs,
            null, "delivery", window), false, ct);

        var (exceptionReason, exceptionDue) = Coverage(elig, input.Exception, input.ExplicitPrice, "encomendas.accept", now);
        ExplicitPrice? explicitPrice = null;
        if (!string.IsNullOrWhiteSpace(input.ExplicitPrice))
        {
            if (!kit.Supervisor("encomendas.accept")) throw Errors.Forbidden("Preço explícito exige supervisor autorizado.");
            var amount = TariffText.Parse("/explicitPrice", input.ExplicitPrice, 2, 1_000_000m);
            explicitPrice = new ExplicitPrice(amount, input.Reason ?? exceptionReason ?? "");
        }

        var snapshot = await pricing.CaptureAsync(new PriceCaptureRequest(s.Id,
            new PricingRequest(current.Id, s.ClientId, s.BranchId, elig.AreaId, new PriceInput(PricingService.ParseVolumes(volumeInputs), s.ExtraCodes)),
            now, input.QuoteId, explicitPrice), ct);

        var before = s.ServiceId;
        s.ServiceId = current.Id;
        s.AreaId = elig.AreaId;
        s.AcceptedAt = now;
        s.PriceSnapshotId = snapshot.Id;
        if (exceptionReason is not null)
        {
            s.ExceptionReason = exceptionReason;
            s.ExceptionDueAt = exceptionDue;
            s.ExceptionApprovedBy = kit.Rc.MembershipId;
        }
        var clock = await clocks.StartForShipmentAsync(s, current, now, exceptionDue, ct);
        s.DueAt = clock.EffectiveDueAt;
        await ShipmentProjection.RecomputeAsync(kit, s, ct);
        var changes = new List<FieldChangeView>
        {
            new("trackingState", ShipmentStates.Requested, ShipmentStates.Accepted), new("total", null, snapshot.Total),
            new("dueAt", null, s.DueAt?.ToString("O", CultureInfo.InvariantCulture)),
        };
        if (before != current.Id) changes.Add(new FieldChangeView("serviceId", before.ToString(), current.Id.ToString()));
        if (exceptionReason is not null) changes.Add(new FieldChangeView("coverageException", null, "aprovada"));
        kit.AppendShipmentEvent(s, "shipment.accepted", now, "Pedido aceito com preço e prazo congelados.", changes,
            new OpsKit.PublicData("Pedido aceito", s.DueAt is { } due ? "Previsão: " + OpsKit.Local(due, clock.Timezone) : null, s.OriginAddress.Municipality));
        kit.Audit.Record("encomendas.accept", "shipment", s.Id, changes.Select(c => new FieldChange(c.Field, c.Before, c.After)),
            exceptionReason ?? explicitPrice?.Reason, branchId: s.BranchId, clientId: s.ClientId);
        await PublishAsync(s, "Pedido aceito", ct);
        await kit.SaveAsync(ct);
        return await DetailOfAsync(s, ct);
    }

    /// <summary>
    /// Avalia a elegibilidade no aceite. Fora de cobertura só passa com exceção (supervisor, motivo, prazo ≥ aceite e preço
    /// explícito) quando a configuração a permite (D01: desligada por padrão → "excecao-disponivel" ausente).
    /// </summary>
    public (string? Reason, DateTimeOffset? DueAt) Coverage(EligibilityView elig, CoverageExceptionInput? exception, string? explicitPrice,
        string acceptCapability, DateTimeOffset now)
    {
        if (elig.Eligible)
        {
            if (exception is not null) throw Errors.Field("/exception", "desnecessaria", "O endereço está coberto; não registre exceção de cobertura.");
            return (null, null);
        }
        var onlyCoverage = elig.Fields.All(f => f.Code is "fora-cobertura" or "excecao-disponivel");
        var available = elig.Fields.Any(f => f.Code == "excecao-disponivel");
        if (exception is null || !onlyCoverage || !available)
            throw new ProblemException(422, elig.Code ?? "REGRA_VIOLADA",
                elig.Code == "FORA_COBERTURA" ? "O endereço está fora da área de atendimento." : "O pedido não atende às regras do serviço.",
                elig.Fields);
        if (!kit.Supervisor(acceptCapability)) throw Errors.Forbidden("Exceção de cobertura exige supervisor autorizado.");
        var reason = OrgValidation.Text("/exception/reason", exception.Reason, 1000);
        if (exception.DueAt is not { } due) throw Errors.Field("/exception/dueAt", "obrigatorio", "Informe o prazo explícito.");
        if (due < now) throw Errors.Field("/exception/dueAt", "invalido", "O prazo da exceção deve ser igual ou posterior ao aceite.");
        if (string.IsNullOrWhiteSpace(explicitPrice))
            throw Errors.Field("/explicitPrice", "obrigatorio", "Exceção de cobertura exige preço explícito autorizado.");
        return (reason, due);
    }

    /// <summary>M23: evento de entrega para os interessados; cliente com restrição de contato (M24) não recebe aviso.</summary>
    private async Task PublishAsync(Shipment s, string label, CancellationToken ct)
    {
        var client = await clients.FindAsync(s.ClientId, ct);
        var audience = client is { ContactRestricted: true } ? (Guid?)null : s.ClientId;
        outbox.Publish(new DomainEvent("entrega.evento", "shipment", s.Id, s.BranchId, audience,
            new Dictionary<string, string> { ["ref"] = s.Ref, ["evento"] = label, ["codigo"] = s.TrackingCode }));
    }

    // ================================================================== EP-10-06 / EP-10-13 · cancelamento pré-posse

    public async Task<Shipment> CancelAsync(Guid id, long expectedVersion, CancelInput input, CancellationToken ct)
    {
        var reason = OrgValidation.Text("/reason", input.Reason, 1000);
        var s = await LoadAsync(id, true, ct);
        await kit.LockAsync("shipment:" + s.Id, ct);
        await Db.Entry(s).ReloadAsync(ct);
        OpsKit.RequireVersion(s.Version, expectedVersion);
        var tenant = kit.Tenant;
        var volumes = await Db.Set<Volume>().Where(v => v.TenantId == tenant && v.ShipmentId == s.Id).ToListAsync(ct);
        var anyCustody = volumes.Any(v => v.HolderKind != HolderKinds.None) ||
                         await Db.Set<Movement>().AnyAsync(m => m.TenantId == tenant && m.ShipmentId == s.Id, ct);
        if (!OperacaoRules.CanCancelShipment(s.TrackingState, anyCustody, kit.ClientPortal))
            throw Errors.State(kit.ClientPortal
                ? "O pedido já foi aceito. Fale com a transportadora para cancelar."
                : anyCustody ? "Há volume sob posse: trate pela devolução (M19) ou registre correção." : "O pedido não pode mais ser cancelado.");
        var now = kit.Now;
        var previous = s.TrackingState;
        s.CanceledAt = now;
        s.CancelReason = reason;
        s.TrackingState = ShipmentStates.Canceled;
        s.UpdatedAt = now;
        await CancelEffectsAsync(s, volumes.Select(v => v.Id).ToList(), now, "Pedido cancelado", ct);
        kit.AppendShipmentEvent(s, "shipment.canceled", now, "Pedido cancelado antes da posse.",
            [new FieldChangeView("trackingState", previous, ShipmentStates.Canceled)],
            new OpsKit.PublicData("Pedido cancelado", null, s.OriginAddress.Municipality));
        kit.Audit.Record(kit.ClientPortal ? "encomendas.cancel-client" : "encomendas.cancel", "shipment", s.Id,
            [new FieldChange("trackingState", previous, ShipmentStates.Canceled)], reason, branchId: s.BranchId, clientId: s.ClientId);
        await kit.SaveAsync(ct);
        return s;
    }

    /// <summary>RN-10-02: libera planejamento, encerra o relógio, invalida documentos e encerra vínculo de coleta.</summary>
    private async Task CancelEffectsAsync(Shipment s, List<Guid> volumeIds, DateTimeOffset now, string why, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var reservations = await Db.Set<RouteReservation>()
            .Where(r => r.TenantId == tenant && r.Active && r.ResourceKind == "volume" && volumeIds.Contains(r.ResourceId)).ToListAsync(ct);
        foreach (var r in reservations)
        {
            r.Active = false;
            r.ReleasedAt = now;
            r.ReleaseReason = why;
        }
        await clocks.CancelAsync(s.Id, null, now, ct);
        var docs = await Db.Set<OperationalDocument>().Where(d => d.TenantId == tenant && d.ShipmentId == s.Id && (d.Status == "active" || d.Status == "pending"))
            .ToListAsync(ct);
        foreach (var d in docs)
        {
            d.Status = "canceled";
            d.Reason ??= why;
        }
        var links = await Db.Set<PickupShipment>().Where(p => p.TenantId == tenant && p.ShipmentId == s.Id && p.Active).ToListAsync(ct);
        foreach (var l in links)
        {
            l.Active = false;
            l.EndedAt = now;
        }
    }

    public async Task<ShipmentView> ViewAsync(Shipment s, CancellationToken ct)
    {
        var states = await VolumeStatesAsync([s.Id], ct);
        return ToView(s, states.TryGetValue(s.Id, out var v) ? v : []);
    }

    public async Task<ClientShipmentView> ClientViewAsync(Guid id, CancellationToken ct)
    {
        var s = await LoadAsync(id, false, ct);
        var states = await VolumeStatesAsync([s.Id], ct);
        return ToClientView(s, states.TryGetValue(s.Id, out var v) ? v : []);
    }

    public async Task<ShipmentView> AdminViewAsync(Guid id, CancellationToken ct)
    {
        var s = await LoadAsync(id, false, ct);
        return await ViewAsync(s, ct);
    }
}
