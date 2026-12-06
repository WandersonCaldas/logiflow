using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Notificacoes;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Notificacoes.Outbox;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Api.Modules.Organizacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Roteirizacao;

/// <summary>
/// M15 · romaneios (EP-15-01..08) e contratos de liberação (PK-07) e execução (PK-09). Um romaneio ativo por rota
/// publicada; número por filial/ano; revisão fechada imutável com snapshot e PDF privado gerado por job; reabertura
/// antes da liberação invalida a revisão e as expedições abertas; encerramento exige desfecho de cada parada e posse
/// final de cada volume, libera reservas, fixa totais e emite evento para relatórios e comissão.
/// </summary>
public sealed class ManifestService(
    OpsKit kit, RoutePlanner planner, IFleetReservations reservations, IEnumerable<IManifestDispatchHooks> hooks, JobService jobs,
    ObjectStorage storage, OutboxPublisher outbox) : IManifestRelease, IRouteExecution
{
    public const string FilePurpose = "manifest";
    private AppDbContext Db => kit.Db;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly IReadOnlyDictionary<string, System.Linq.Expressions.Expression<Func<Manifest, object>>> Sort =
        new Dictionary<string, System.Linq.Expressions.Expression<Func<Manifest, object>>>
        {
            ["createdAt"] = m => m.CreatedAt, ["number"] = m => m.Number, ["status"] = m => m.Status, ["closedAt"] = m => m.ClosedAt!,
        };

    private IQueryable<Manifest> Visible()
    {
        var tenant = kit.Tenant;
        var q = Db.Set<Manifest>().Where(m => m.TenantId == tenant);
        if (!kit.Global)
        {
            var scope = kit.Branches.ToList();
            q = q.Where(m => scope.Contains(m.BranchId));
        }
        return q;
    }

    private async Task<Manifest> LoadAsync(Guid id, bool track, CancellationToken ct)
    {
        var q = Visible().Where(m => m.Id == id);
        return await (track ? q : q.AsNoTracking()).SingleOrDefaultAsync(ct) ?? throw Errors.NotFound();
    }

    private async Task<Route> RouteAsync(Guid routeId, bool track, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var q = Db.Set<Route>().Where(r => r.TenantId == tenant && r.Id == routeId);
        return await (track ? q : q.AsNoTracking()).SingleAsync(ct);
    }

    private static ManifestView ToView(Manifest m, Route r) => new(m.Id, m.Version, m.CreatedAt, m.UpdatedAt, m.BranchId, m.RouteId, m.Number,
        m.CurrentRevision, m.Status, m.ClosedAt, m.FinishedAt, r.CourierId, r.VehicleId, r.StopsCount, r.VolumeCount, r.ServiceDate);

    // ================================================================== leitura

    /// <summary>EP-15-01 · from/to filtram a data local da rota (padrão 30 dias, máximo 366).</summary>
    public async Task<Page<ManifestView>> ListAsync(PageQuery page, Guid? branchId, string? status, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        page.Validate(Sort.Keys.ToList());
        var q = Visible().AsNoTracking();
        if (branchId is { } b) q = q.Where(m => m.BranchId == b);
        if (status is not null)
        {
            if (!ManifestStates.All.Contains(status)) throw Errors.Field("/status", "invalido", "Status desconhecido.");
            q = q.Where(m => m.Status == status);
        }
        if (from is not null || to is not null)
        {
            var (f, t) = Cadastros.CadastroKit.DateRange(from, to, DateOnly.FromDateTime(kit.Now.UtcDateTime));
            var tenant = kit.Tenant;
            var routes = Db.Set<Route>().Where(r => r.TenantId == tenant && r.ServiceDate >= f && r.ServiceDate <= t).Select(r => r.Id);
            q = q.Where(m => routes.Contains(m.RouteId));
        }
        var result = await q.ToPageAsync(page, Sort, m => m.Id, m => m, ct: ct);
        var routeIds = result.Items.Select(m => m.RouteId).ToList();
        var tenantId = kit.Tenant;
        var byId = await Db.Set<Route>().AsNoTracking().Where(r => r.TenantId == tenantId && routeIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
        return new Page<ManifestView>(result.Items.Select(m => ToView(m, byId[m.RouteId])).ToList(), result.PageNumber, result.PageSize, result.Total);
    }

    public async Task<ManifestView> ViewAsync(Guid id, CancellationToken ct)
    {
        var m = await LoadAsync(id, false, ct);
        return ToView(m, await RouteAsync(m.RouteId, false, ct));
    }

    /// <summary>EP-15-02.</summary>
    public async Task<ManifestDetail> DetailAsync(Guid id, CancellationToken ct)
    {
        var m = await LoadAsync(id, false, ct);
        var r = await RouteAsync(m.RouteId, false, ct);
        var d = await planner.LoadAsync(r, false, ct);
        var tenant = kit.Tenant;
        var revisions = await Db.Set<ManifestRevision>().AsNoTracking().Where(x => x.TenantId == tenant && x.ManifestId == m.Id).OrderBy(x => x.Revision)
            .Select(x => new ManifestRevisionView(x.Revision, x.ClosedAt, x.SupersededAt, x.FileId != null, x.Reason)).ToListAsync(ct);
        var ordinal = d.Stops.ToDictionary(s => s.Id, s => s.Ordinal);
        var volumes = d.StopVolumes.Where(v => d.Volumes.ContainsKey(v.VolumeId)).Select(v => d.Volumes[v.VolumeId])
            .Select(v => new ManifestVolumeView(v.Id, v.Code, v.ShipmentId, ordinal[d.StopVolumes.First(x => x.VolumeId == v.Id).StopId], v.State, v.HolderKind))
            .OrderBy(v => v.StopOrdinal).ThenBy(v => v.Code).ToList();
        var stops = d.Stops.OrderBy(s => s.Ordinal).Select(s => new ManifestStopView(s.Ordinal, s.Kind, s.TargetId, s.Status,
            new WindowView(s.WindowStart, s.WindowEnd), d.VolumeIdsOf(s.Id).Order().ToList(), s.Id, d.Label(s), s.Eta)).ToList();
        var remaining = m.Status == ManifestStates.Executing ? Remaining(d).Select(v => v.Id).Order().ToList() : [];
        var load = RoutePlanner.LoadOf(d.StopVolumes.Where(v => d.Volumes.ContainsKey(v.VolumeId)).Select(v => d.Volumes[v.VolumeId]));
        var outcome = m.TotalsJson is null ? null : JsonSerializer.Deserialize<ManifestOutcomeView>(m.TotalsJson, Json);
        return new ManifestDetail(m.Id, m.Version, m.CreatedAt, m.UpdatedAt, m.BranchId, m.RouteId, m.Number, m.CurrentRevision, m.Status, m.ClosedAt,
            m.FinishedAt, r.CourierId, r.VehicleId, r.StopsCount, r.VolumeCount, r.ServiceDate, stops, revisions, remaining, volumes,
            new ManifestTotalsView(OpsKit.Dec(load.Kg), RoutePlanner.Dec(load.CubicM), load.Count, d.Stops.Count), m.ReleasedAt, m.CancelReason, outcome);
    }

    /// <summary>Volumes da rota (entregas e recolhidos nas coletas) ainda com o entregador da rota.</summary>
    private static IEnumerable<Volume> Remaining(PlanData d)
    {
        var courier = d.Route.CourierId;
        var collectedShipments = d.Stops.Where(s => s.PickupId != null).SelectMany(s => d.PickupShipments.GetValueOrDefault(s.PickupId!.Value, [])).ToHashSet();
        var mine = d.StopVolumes.Select(v => v.VolumeId).ToHashSet();
        return d.Volumes.Values.Where(v => (mine.Contains(v.Id) || collectedShipments.Contains(v.ShipmentId)) &&
                                           v.HolderKind == HolderKinds.Courier && v.HolderId == courier);
    }

    // ================================================================== emissão, fechamento e reabertura

    /// <summary>EP-15-03 · rota publicada sem romaneio ativo; número ROM-{filial}-{ano}-NNNNNN.</summary>
    public async Task<Manifest> CreateAsync(ManifestCreateInput input, CancellationToken ct)
    {
        var routeId = input.RouteId!.Value;
        await kit.LockAsync("route:" + routeId, ct);
        var tenant = kit.Tenant;
        var r = await Db.Set<Route>().AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == routeId, ct);
        if (r is null || !kit.InScope(r.BranchId)) throw Errors.Field("/routeId", "inexistente", "Rota inexistente ou fora do seu alcance.");
        if (r.Status != RouteStates.Published) throw Errors.State("Somente rota publicada recebe romaneio.");
        if (await Db.Set<Manifest>().AnyAsync(m => m.TenantId == tenant && m.RouteId == routeId &&
                                                   (m.Status == ManifestStates.Draft || m.Status == ManifestStates.Closed || m.Status == ManifestStates.Executing), ct))
            throw Errors.State("A rota já tem romaneio ativo.");
        var m = new Manifest
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = r.BranchId, RouteId = r.Id, Number = await NextNumberAsync(r.BranchId, ct),
            CurrentRevision = 1, Status = ManifestStates.Draft,
        };
        Db.Add(m);
        kit.Audit.Record("romaneios.create", "manifest", m.Id, [new FieldChange("number", null, m.Number), new FieldChange("routeId", null, r.Id.ToString())],
            branchId: r.BranchId);
        await kit.SaveAsync(ct, "A rota já tem romaneio ativo.");
        return m;
    }

    private async Task<string> NextNumberAsync(Guid branchId, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var branch = await Db.Branches.AsNoTracking().Where(b => b.TenantId == tenant && b.Id == branchId).Select(b => new { b.Code, b.Timezone })
            .SingleAsync(ct);
        var year = TimeZoneInfo.ConvertTime(kit.Now, RoutePlanner.Zone(branch.Timezone)).Year;
        var seq = await Db.Database.SqlQuery<long>($"""
            INSERT INTO sys.business_sequence (tenant_id, branch_id, document_kind, year, last_value)
            VALUES ({tenant}, {branchId}, 'manifest', {year}, 1)
            ON CONFLICT (tenant_id, branch_id, document_kind, year)
            DO UPDATE SET last_value = sys.business_sequence.last_value + 1
            RETURNING last_value AS "Value"
            """).ToListAsync(ct);
        return $"ROM-{branch.Code}-{year}-{seq.Single():D6}";
    }

    /// <summary>
    /// EP-15-04 · congela a revisão corrente (snapshot imutável sem valores financeiros) e enfileira o PDF privado. A rota
    /// precisa continuar publicada e viável.
    /// </summary>
    public async Task<(Manifest Manifest, ManifestRevision Revision)> CloseAsync(Guid id, long expectedVersion, CancellationToken ct)
    {
        await kit.LockAsync("manifest:" + id, ct);
        var m = await LoadAsync(id, true, ct);
        OpsKit.RequireVersion(m.Version, expectedVersion);
        if (m.Status != ManifestStates.Draft) throw Errors.State("Somente romaneio em rascunho pode ser fechado.");
        var r = await RouteAsync(m.RouteId, false, ct);
        if (r.Status != RouteStates.Published) throw Errors.State("A rota do romaneio não está publicada.");
        var d = await planner.LoadAsync(r, false, ct);
        var sim = RoutePlanner.Simulate(d);
        var errors = await planner.ValidateAsync(d, sim, ct);
        if (errors.Count > 0) throw new ProblemException(422, "REGRA_VIOLADA", "A rota deixou de ser viável. Despublique e replaneje.", errors);

        var now = kit.Now;
        var tenant = kit.Tenant;
        var previous = await Db.Set<ManifestRevision>().AsNoTracking().Where(x => x.TenantId == tenant && x.ManifestId == m.Id && x.Revision < m.CurrentRevision)
            .OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct);
        var snapshot = await SnapshotAsync(m, d, sim, previous, now, ct);
        var rev = new ManifestRevision
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = m.BranchId, ManifestId = m.Id, Revision = m.CurrentRevision,
            SnapshotJson = JsonSerializer.Serialize(snapshot, Json), ClosedAt = now, ClosedBy = kit.Rc.MembershipId,
        };
        Db.Add(rev);
        m.Status = ManifestStates.Closed;
        m.ClosedAt = now;
        kit.Audit.Record("romaneios.close", "manifest", m.Id,
            [new FieldChange("status", ManifestStates.Draft, ManifestStates.Closed), new FieldChange("revision", null, rev.Revision.ToString(CultureInfo.InvariantCulture))],
            branchId: m.BranchId);
        await kit.SaveAsync(ct, "Outro fechamento concorrente criou esta revisão.");
        await jobs.EnqueueAsync(ManifestFileJob.KindName, new ManifestFilePayload(rev.Id, m.Id), m.BranchId, sourceId: m.Id, total: 1, ct: ct);
        return (m, rev);
    }

    private async Task<ManifestSnapshot> SnapshotAsync(Manifest m, PlanData d, Simulation sim, ManifestRevision? previous, DateTimeOffset now,
        CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var r = d.Route;
        var branch = await Db.Branches.AsNoTracking().Where(b => b.TenantId == tenant && b.Id == r.BranchId).Select(b => new { b.Code, b.Name }).SingleAsync(ct);
        string Local(DateTimeOffset at) => OpsKit.Local(at, d.Timezone);
        string Hour(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, RoutePlanner.Zone(d.Timezone)).ToString("HH:mm", CultureInfo.InvariantCulture);
        string Win(DateTimeOffset s, DateTimeOffset e) => $"{Local(s)}–{(DateOnly.FromDateTime(s.UtcDateTime) == DateOnly.FromDateTime(e.UtcDateTime) ? Hour(e) : Local(e))}";
        var stops = d.Stops.OrderBy(s => s.Ordinal).Select((s, i) =>
        {
            var vols = d.VolumeIdsOf(s.Id).Where(d.Volumes.ContainsKey).Select(v => d.Volumes[v]).OrderBy(v => v.ShipmentId).ThenBy(v => v.Ordinal).ToList();
            string? contact = null, address = null;
            IReadOnlyList<string>? keys = null;
            if (s.PickupId is { } pid && d.Pickups.TryGetValue(pid, out var p))
            {
                contact = p.OriginName;
                address = RoutePlanner.AddressLine(p.OriginAddress);
                keys = RoutingPrivacy.Keys(tenant, p.OriginEmail, p.OriginPhone);
            }
            else if (s.ShipmentId is { } sid && d.Shipments.TryGetValue(sid, out var sh))
            {
                contact = sh.DestinationName;
                address = RoutePlanner.AddressLine(sh.DestinationAddress);
                keys = RoutingPrivacy.Keys(tenant, sh.DestinationEmail, sh.DestinationPhone);
            }
            else if (s.DepotId is { } did && d.Depots.TryGetValue(did, out var dep))
            {
                address = RoutePlanner.AddressLine(dep.Address);
            }
            return new SnapshotStop(s.Id, s.Ordinal, s.Kind, s.TargetId, d.Label(s), Win(s.WindowStart, s.WindowEnd), Hour(sim.Stops[i].Eta),
                s.ServiceMinutes, contact, address, vols.Select(v => new SnapshotVolume(v.Id, v.ShipmentId, v.Code, OpsKit.Dec(v.WeightKg))).ToList(),
                OpsKit.Dec(vols.Sum(v => v.WeightKg)), s.ClientId, keys);
        }).ToList();
        var load = RoutePlanner.LoadOf(d.StopVolumes.Where(v => d.Volumes.ContainsKey(v.VolumeId)).Select(v => d.Volumes[v.VolumeId]));
        var start = d.Depots[r.StartDepotId];
        var end = d.Depots[r.EndDepotId];
        return new ManifestSnapshot(m.Number, m.CurrentRevision, previous?.Revision, previous?.Reason, Local(now), r.ServiceDate, branch.Code, branch.Name,
            r.Id, r.CourierId, d.Courier!.Code, d.Courier.Name, r.VehicleId, d.Vehicle!.Code, d.Vehicle.Plate, d.Vehicle.Kind, $"{start.Code} · {start.Name}",
            $"{end.Code} · {end.Name}", Win(r.WindowStart, r.WindowEnd), stops, OpsKit.Dec(load.Kg), RoutePlanner.Dec(load.CubicM), load.Count,
            sim.TotalMinutes, sim.ReturnMinutes, RoutePlanner.Dec(d.Settings.TravelFactor), RoutePlanner.Dec(d.Settings.TravelSpeedKmh),
            RouteSimulator.EngineVersion);
    }

    /// <summary>Renderiza o PDF da revisão (item de job). Idempotente: revisão com arquivo é devolvida.</summary>
    public async Task<Guid> RenderAsync(Guid revisionId, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var rev = await Db.Set<ManifestRevision>().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == revisionId, ct) ?? throw Errors.NotFound();
        if (rev.FileId is not null) return rev.Id;
        var snapshot = JsonSerializer.Deserialize<ManifestSnapshot>(rev.SnapshotJson, Json)!;
        var pdf = ManifestRenderer.Render(snapshot);
        var now = kit.Now;
        var fileId = Guid.CreateVersion7();
        var key = storage.KeyFor(tenant, fileId, now);
        using (var content = new MemoryStream(pdf, writable: false))
            await storage.PutAsync(storage.Files, key, content, "application/pdf", ct);
        var sha = Convert.ToHexString(SHA256.HashData(pdf)).ToLowerInvariant();
        Db.Files.Add(new FileAsset
        {
            Id = fileId, TenantId = tenant, BranchId = rev.BranchId, UploaderId = kit.Rc.RequireMembership(), Purpose = FilePurpose, OwnerType = "manifest_revision",
            OwnerId = rev.Id, ObjectKey = key, Sha256 = sha, SizeBytes = pdf.Length, Mime = "application/pdf",
            SafeName = $"romaneio-{snapshot.Number}-r{rev.Revision}.pdf", State = "clean",
        });
        await kit.SaveAsync(ct);
        rev.FileId = fileId;
        rev.Sha256 = sha;
        kit.Audit.Record("romaneios.generate", "manifest", rev.ManifestId,
            [new FieldChange("revision", null, rev.Revision.ToString(CultureInfo.InvariantCulture)), new FieldChange("sha256", null, sha)], branchId: rev.BranchId);
        await kit.SaveAsync(ct);
        return rev.Id;
    }

    /// <summary>EP-15-05 · revisão informada (inclusive histórica) ou a última fechada; arquivo pendente → 409.</summary>
    public async Task<FileAsset> AuthorizeDownloadAsync(Guid id, int? revision, CancellationToken ct)
    {
        var m = await LoadAsync(id, false, ct);
        var tenant = kit.Tenant;
        var q = Db.Set<ManifestRevision>().AsNoTracking().Where(x => x.TenantId == tenant && x.ManifestId == m.Id);
        var rev = revision is { } n
            ? await q.SingleOrDefaultAsync(x => x.Revision == n, ct) ?? throw Errors.NotFound()
            : await q.OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct) ?? throw Errors.State("O romaneio ainda não foi fechado.");
        if (rev.FileId is not { } fileId) throw new ProblemException(409, "ARQUIVO_PENDENTE", "O PDF do romaneio ainda está sendo gerado.");
        var file = await Db.Files.AsNoTracking().SingleOrDefaultAsync(f => f.TenantId == tenant && f.Id == fileId, ct) ?? throw Errors.NotFound();
        FileService.EnsureServable(file);
        kit.Audit.Record("romaneios.download", "manifest", m.Id,
            [new FieldChange("revision", null, rev.Revision.ToString(CultureInfo.InvariantCulture)), new FieldChange("superseded", null, (rev.SupersededAt != null).ToString())],
            branchId: m.BranchId);
        await Db.SaveChangesAsync(ct);
        return file;
    }

    public async Task<Stream> OpenAsync(FileAsset file, HttpResponse res, CancellationToken ct)
    {
        var obj = await storage.OpenAsync(storage.Files, file.ObjectKey, ct);
        res.RegisterForDispose(obj);
        return obj.ResponseStream;
    }

    /// <summary>EP-15-06 · somente fechado (antes da liberação): invalida a revisão e as expedições abertas.</summary>
    public async Task<Manifest> ReopenAsync(Guid id, long expectedVersion, RouteReasonInput input, CancellationToken ct)
    {
        var reason = OrgValidation.Text("/reason", input.Reason, 1000);
        await kit.LockAsync("manifest:" + id, ct);
        var m = await LoadAsync(id, true, ct);
        OpsKit.RequireVersion(m.Version, expectedVersion);
        if (m.Status is ManifestStates.Executing or ManifestStates.Finished)
            throw Errors.State("O romaneio já foi liberado. Após a saída, a reabertura ordinária é recusada; use ocorrência e retorno.");
        if (m.Status != ManifestStates.Closed) throw Errors.State("Somente romaneio fechado pode ser reaberto.");
        foreach (var h in hooks) await h.InvalidateOpenAsync(m.Id, reason, ct);
        var tenant = kit.Tenant;
        var rev = await Db.Set<ManifestRevision>().SingleAsync(x => x.TenantId == tenant && x.ManifestId == m.Id && x.Revision == m.CurrentRevision, ct);
        var now = kit.Now;
        rev.SupersededAt = now;
        rev.Reason = reason;
        m.Status = ManifestStates.Draft;
        m.CurrentRevision++;
        m.ClosedAt = null;
        kit.Audit.Record("romaneios.reopen", "manifest", m.Id,
        [
            new FieldChange("status", ManifestStates.Closed, ManifestStates.Draft),
            new FieldChange("revision", rev.Revision.ToString(CultureInfo.InvariantCulture), m.CurrentRevision.ToString(CultureInfo.InvariantCulture)),
        ], reason, branchId: m.BranchId);
        await kit.SaveAsync(ct);
        return m;
    }

    /// <summary>Despublicação da rota (EP-14-06): romaneio ativo não liberado é cancelado (revisões preservadas).</summary>
    public async Task CancelForRouteAsync(Route r, string reason, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var m = await Db.Set<Manifest>().SingleOrDefaultAsync(x => x.TenantId == tenant && x.RouteId == r.Id &&
                                                                   (x.Status == ManifestStates.Draft || x.Status == ManifestStates.Closed || x.Status == ManifestStates.Executing), ct);
        if (m is null) return;
        if (m.Status == ManifestStates.Executing) throw Errors.State("O romaneio já foi liberado; a rota não pode ser despublicada.");
        foreach (var h in hooks) await h.InvalidateOpenAsync(m.Id, reason, ct);
        var before = m.Status;
        m.Status = ManifestStates.Canceled;
        m.CanceledAt = kit.Now;
        m.CancelReason = reason;
        kit.Audit.Record("romaneios.cancel", "manifest", m.Id, [new FieldChange("status", before, ManifestStates.Canceled)], reason, branchId: m.BranchId);
    }

    // ================================================================== encerramento (EP-15-08)

    public async Task<Manifest> FinishAsync(Guid id, long expectedVersion, ManifestFinishInput input, CancellationToken ct)
    {
        var occurredAt = input.OccurredAt!.Value;
        var notes = OrgValidation.OptionalText("/notes", input.Notes, 1000);
        await kit.LockAsync("manifest:" + id, ct);
        var m = await LoadAsync(id, true, ct);
        OpsKit.RequireVersion(m.Version, expectedVersion);
        if (m.Status != ManifestStates.Executing) throw Errors.State("Somente romaneio em execução pode ser encerrado.");
        if (occurredAt > kit.Now.AddMinutes(5)) throw Errors.Field("/occurredAt", "futuro", "O encerramento não pode estar no futuro.");
        if (m.ReleasedAt is { } rel && occurredAt < rel) throw Errors.Field("/occurredAt", "invalido", "O encerramento deve ser posterior à saída.");
        var r = await RouteAsync(m.RouteId, true, ct);
        var d = await planner.LoadAsync(r, true, ct);

        var remaining = Remaining(d).OrderBy(v => v.Code).ToList();
        if (remaining.Count > 0)
            throw Errors.State($"{remaining.Count} volume(s) ainda em posse do entregador ({string.Join(", ", remaining.Take(5).Select(v => v.Code))}). " +
                               "Registre a entrega ou receba-os de volta no depósito antes de encerrar.");

        // Desfecho de cada parada: entrega registrada pelo PK-09; coleta derivada do estado da coleta; retorno executado.
        var missing = new List<int>();
        foreach (var s in d.Stops.Where(s => s.Status == StopStates.Planned))
        {
            string? outcome = s.Kind switch
            {
                StopKinds.Return => StopStates.Executed,
                StopKinds.Pickup => d.Pickups.GetValueOrDefault(s.PickupId!.Value)?.Status switch
                {
                    PickupStates.Collected => StopStates.Executed,
                    PickupStates.Failed or PickupStates.Canceled or PickupStates.Scheduled => StopStates.Failed,
                    _ => null,
                },
                _ => DeliveryOutcome(d, s),
            };
            if (outcome is null)
            {
                missing.Add(s.Ordinal);
                continue;
            }
            s.Status = outcome;
            s.OutcomeAt = occurredAt;
        }
        if (missing.Count > 0)
            throw Errors.State($"Parada(s) sem desfecho registrado: {string.Join(", ", missing)}. Registre o resultado antes de encerrar.");

        var states = d.StopVolumes.Where(v => d.Volumes.ContainsKey(v.VolumeId)).Select(v => d.Volumes[v.VolumeId]).ToList();
        var totals = new ManifestOutcomeView(states.Count(v => v.State == VolumeStates.Delivered), states.Count(v => v.State == VolumeStates.Returned),
            states.Count(v => v.State == VolumeStates.Lost), states.Count(v => v.HolderKind == HolderKinds.Depot),
            d.Stops.Count(s => s.Status == StopStates.Executed), d.Stops.Count(s => s.Status == StopStates.Failed));
        m.Status = ManifestStates.Finished;
        m.FinishedAt = occurredAt;
        m.FinishNotes = notes;
        m.TotalsJson = JsonSerializer.Serialize(totals, Json);
        r.Status = RouteStates.Completed;
        r.CompletedAt = occurredAt;
        var released = await reservations.ReleaseAsync(null, r.Id, "Encerramento do romaneio " + m.Number, ct);
        outbox.Publish(new DomainEvent("romaneio.encerrado", "manifest", m.Id, m.BranchId, null, new Dictionary<string, string>
        {
            ["number"] = m.Number, ["routeId"] = r.Id.ToString(), ["courierId"] = r.CourierId.ToString(), ["vehicleId"] = r.VehicleId.ToString(),
            ["delivered"] = totals.Delivered.ToString(CultureInfo.InvariantCulture), ["returned"] = totals.Returned.ToString(CultureInfo.InvariantCulture),
            ["lost"] = totals.Lost.ToString(CultureInfo.InvariantCulture), ["atDepot"] = totals.AtDepot.ToString(CultureInfo.InvariantCulture),
            ["stopsExecuted"] = totals.StopsExecuted.ToString(CultureInfo.InvariantCulture), ["stopsFailed"] = totals.StopsFailed.ToString(CultureInfo.InvariantCulture),
            ["finishedAt"] = occurredAt.ToString("O", CultureInfo.InvariantCulture),
        }));
        kit.Audit.Record("romaneios.finish", "manifest", m.Id,
        [
            new FieldChange("status", ManifestStates.Executing, ManifestStates.Finished), new FieldChange("reservations", null, released.ToString(CultureInfo.InvariantCulture)),
            new FieldChange("delivered", null, totals.Delivered.ToString(CultureInfo.InvariantCulture)), new FieldChange("atDepot", null, totals.AtDepot.ToString(CultureInfo.InvariantCulture)),
        ], notes, branchId: m.BranchId);
        await kit.SaveAsync(ct);
        return m;
    }

    /// <summary>
    /// PK-09: o desfecho da parada de entrega é o registrado pelos resultados de entrega (IRouteExecution.
    /// RecordStopOutcomeAsync, quando todos os volumes designados têm resultado). Parada planejada sem resultado registrado
    /// bloqueia o encerramento; apenas parada sem volume designado (remanejada por completo) encerra como sem sucesso.
    /// </summary>
    private static string? DeliveryOutcome(PlanData d, Stop s) =>
        d.VolumeIdsOf(s.Id).Any(d.Volumes.ContainsKey) ? null : StopStates.Failed;

    // ================================================================== lote de impressão (EP-15-07)

    /// <summary>Item do lote: romaneio visível com revisão fechada (a informada ou a última).</summary>
    public async Task<ManifestSnapshot> PrintableAsync(Guid id, long version, int? revision, CancellationToken ct)
    {
        var m = await LoadAsync(id, false, ct);
        OpsKit.RequireVersion(m.Version, version);
        var tenant = kit.Tenant;
        var q = Db.Set<ManifestRevision>().AsNoTracking().Where(x => x.TenantId == tenant && x.ManifestId == m.Id);
        var rev = revision is { } n
            ? await q.SingleOrDefaultAsync(x => x.Revision == n, ct) ?? throw Errors.NotFound()
            : await q.OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct) ?? throw Errors.State("O romaneio ainda não foi fechado.");
        kit.Audit.Record("romaneios.download-batch", "manifest", m.Id, [new FieldChange("revision", null, rev.Revision.ToString(CultureInfo.InvariantCulture))],
            branchId: m.BranchId);
        await Db.SaveChangesAsync(ct);
        return JsonSerializer.Deserialize<ManifestSnapshot>(rev.SnapshotJson, Json)!;
    }

    // ================================================================== IManifestRelease (PK-07)

    public async Task<ManifestDispatchSnapshot> GetForDispatchAsync(Guid manifestId, CancellationToken ct)
    {
        var m = await LoadAsync(manifestId, false, ct);
        if (m.Status != ManifestStates.Closed) throw Errors.State("Somente romaneio fechado autoriza a conferência de saída.");
        var r = await RouteAsync(m.RouteId, false, ct);
        var tenant = kit.Tenant;
        var rev = await Db.Set<ManifestRevision>().AsNoTracking().SingleAsync(x => x.TenantId == tenant && x.ManifestId == m.Id && x.Revision == m.CurrentRevision, ct);
        var snap = JsonSerializer.Deserialize<ManifestSnapshot>(rev.SnapshotJson, Json)!;
        var clients = await Db.Set<StopVolume>().AsNoTracking().Where(v => v.TenantId == tenant && v.RouteId == r.Id).ToDictionaryAsync(v => v.VolumeId, v => v.ClientId, ct);
        var volumes = snap.Stops.SelectMany(s => s.Volumes.Select(v => new ManifestDispatchVolume(v.VolumeId, v.ShipmentId, clients.GetValueOrDefault(v.VolumeId),
            v.Code, s.StopId, s.Ordinal))).ToList();
        return new ManifestDispatchSnapshot(m.Id, m.Number, m.CurrentRevision, m.Version, m.Status, r.Id, r.BranchId, r.StartDepotId, r.EndDepotId, r.CourierId,
            r.VehicleId, r.WindowStart, r.WindowEnd, volumes, snap.Stops.All(s => s.Kind != StopKinds.Delivery));
    }

    public async Task ActivateAsync(Guid manifestId, int revision, DateTimeOffset occurredAt, Guid? dispatchId, CancellationToken ct)
    {
        await kit.LockAsync("manifest:" + manifestId, ct);
        var m = await LoadAsync(manifestId, true, ct);
        if (m.Status != ManifestStates.Closed) throw Errors.State("Somente romaneio fechado pode ser liberado.");
        if (m.CurrentRevision != revision) throw Errors.State("O romaneio foi reaberto ou regenerado; confira a revisão corrente.");
        var r = await RouteAsync(m.RouteId, true, ct);
        if (r.Status != RouteStates.Published) throw Errors.State("A rota do romaneio não está publicada.");
        m.Status = ManifestStates.Executing;
        m.ReleasedAt = occurredAt;
        m.DispatchId = dispatchId;
        r.Status = RouteStates.Executing;
        r.StartedAt = occurredAt;
        kit.Audit.Record("romaneios.release", "manifest", m.Id,
            [new FieldChange("status", ManifestStates.Closed, ManifestStates.Executing), new FieldChange("revision", null, revision.ToString(CultureInfo.InvariantCulture))],
            branchId: m.BranchId);
        await kit.SaveAsync(ct);
    }

    // ================================================================== IRouteExecution (PK-09)

    public async Task<ExecutionManifest?> ForManifestAsync(Guid manifestId, CancellationToken ct)
    {
        var m = await Visible().AsNoTracking().SingleOrDefaultAsync(x => x.Id == manifestId, ct);
        if (m is null) return null;
        var r = await RouteAsync(m.RouteId, false, ct);
        var tenant = kit.Tenant;
        var stops = await Db.Set<Stop>().AsNoTracking().Where(s => s.TenantId == tenant && s.RouteId == r.Id).OrderBy(s => s.Ordinal).ToListAsync(ct);
        var vols = await Db.Set<StopVolume>().AsNoTracking().Where(v => v.TenantId == tenant && v.RouteId == r.Id).ToListAsync(ct);
        return new ExecutionManifest(m.Id, m.Number, m.CurrentRevision, m.Status, r.Id, r.BranchId, r.CourierId, r.VehicleId,
            stops.Select(s => ToExecution(s, m.Id, vols)).ToList());
    }

    private static ExecutionStop ToExecution(Stop s, Guid manifestId, List<StopVolume> vols) => new(s.Id, s.RouteId, manifestId, s.Ordinal, s.Kind, s.TargetId,
        s.Status, s.WindowStart, s.WindowEnd, s.Eta, vols.Where(v => v.StopId == s.Id).Select(v => v.VolumeId).Order().ToList());

    public async Task<ExecutionStop?> ActiveStopForShipmentAsync(Guid shipmentId, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var executing = Visible().Where(m => m.Status == ManifestStates.Executing);
        var hit = await (from s in Db.Set<Stop>().AsNoTracking()
                         join m in executing on s.RouteId equals m.RouteId
                         where s.TenantId == tenant && s.ShipmentId == shipmentId
                         select new { Stop = s, ManifestId = m.Id }).FirstOrDefaultAsync(ct);
        if (hit is null) return null;
        var vols = await Db.Set<StopVolume>().AsNoTracking().Where(v => v.TenantId == tenant && v.StopId == hit.Stop.Id).ToListAsync(ct);
        return ToExecution(hit.Stop, hit.ManifestId, vols);
    }

    public async Task RecordStopOutcomeAsync(Guid stopId, string outcome, DateTimeOffset occurredAt, CancellationToken ct)
    {
        if (outcome is not (StopStates.Executed or StopStates.Failed)) throw Errors.Field("/outcome", "invalido", "Use executed ou failed.");
        var tenant = kit.Tenant;
        var s = await Db.Set<Stop>().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == stopId, ct) ?? throw Errors.NotFound();
        if (!kit.InScope(s.BranchId)) throw Errors.NotFound();
        await kit.LockAsync("route:" + s.RouteId, ct);
        var executing = await Db.Set<Manifest>().AnyAsync(m => m.TenantId == tenant && m.RouteId == s.RouteId && m.Status == ManifestStates.Executing, ct);
        if (!executing) throw Errors.State("A parada não pertence a romaneio em execução.");
        if (s.Status == outcome) return;
        if (s.Status != StopStates.Planned) throw Errors.State("A parada já tem outro desfecho registrado.");
        s.Status = outcome;
        s.OutcomeAt = occurredAt;
        kit.Audit.Record("romaneios.stop-outcome", "stop", s.Id, [new FieldChange("status", StopStates.Planned, outcome)], branchId: s.BranchId,
            clientId: s.ClientId);
        await kit.SaveAsync(ct);
    }
}

/// <summary>Payload do job de PDF do romaneio.</summary>
public sealed record ManifestFilePayload(Guid RevisionId, Guid ManifestId);

/// <summary>Job "romaneios.arquivo": renderiza o PDF privado da revisão fechada (estado pendente até concluir).</summary>
public sealed class ManifestFileJob : IJobHandler
{
    public const string KindName = "romaneios.arquivo";
    public string Kind => KindName;
    public string Label => "PDF do romaneio";
    public string? AdminCapability => "romaneios.close";
    public string? ClientCapability => null;
    public TimeSpan ResultTtl => TimeSpan.FromDays(7);
    public bool Notify => false;

    public async Task ExecuteAsync(JobContext ctx, CancellationToken ct)
    {
        var p = JsonSerializer.Deserialize<ManifestFilePayload>(ctx.PayloadJson, JsonDefaults.Web) ?? throw new InvalidOperationException("payload inválido");
        await ctx.RunItemAsync(p.RevisionId.ToString(), async (_, sp) => ItemResult.Done(await sp.GetRequiredService<ManifestService>().RenderAsync(p.RevisionId, ct)), ct);
        ctx.ResultResourceId = p.ManifestId;
    }
}

/// <summary>Job "romaneios.impressao" (EP-15-07): confere cada item e gera um PDF único do lote (resultado do job).</summary>
public sealed class ManifestPrintJob : IJobHandler
{
    public const string KindName = "romaneios.impressao";
    public string Kind => KindName;
    public string Label => "Impressão de romaneios";
    public string? AdminCapability => "romaneios.download-batch";
    public string? ClientCapability => null;
    public TimeSpan ResultTtl => TimeSpan.FromDays(7);

    public static readonly IReadOnlyDictionary<string, string> Actions = new Dictionary<string, string> { ["imprimir"] = "romaneios.download-batch" };

    public async Task ExecuteAsync(JobContext ctx, CancellationToken ct)
    {
        var payload = JsonSerializer.Deserialize<BulkJobPayload>(ctx.PayloadJson, JsonDefaults.Web) ?? throw new InvalidOperationException("payload inválido");
        var snapshots = new List<ManifestSnapshot>();
        foreach (var item in payload.Items)
        {
            if (await ctx.IsCanceledAsync(ct)) return;
            await ctx.RunItemAsync(item.ItemKey.ToString(), async (_, sp) =>
            {
                var rc = sp.GetRequiredService<Infrastructure.Security.RequestContext>();
                if (!rc.Has(Actions[item.Action])) return ItemResult.Failed("SEM_PERMISSAO");
                var revision = item.Payload is { ValueKind: JsonValueKind.Object } ? Bulk.Payload<ManifestPrintPayload>(item).Revision : null;
                var snap = await sp.GetRequiredService<ManifestService>().PrintableAsync(item.Id, item.Version, revision, ct);
                return ItemResult.Done(item.Id, JsonSerializer.Serialize(snap, JsonDefaults.Web));
            }, ct);
        }
        // Retomada: os snapshots vêm dos recibos persistidos dos itens concluídos (ordem do lote).
        var done = await ctx.InRequesterScopeAsync(async (db, _) => await db.JobItems.AsNoTracking()
            .Where(i => i.TenantId == ctx.TenantId && i.JobId == ctx.JobId && i.State == "done" && i.ResultJson != null)
            .Select(i => new { i.ItemKey, i.ResultJson }).ToListAsync(ct), ct);
        var order = payload.Items.Select((it, i) => (it.ItemKey.ToString(), i)).ToDictionary(x => x.Item1, x => x.i);
        snapshots.AddRange(done.OrderBy(x => order.GetValueOrDefault(x.ItemKey, int.MaxValue))
            .Select(x => JsonSerializer.Deserialize<ManifestSnapshot>(x.ResultJson!, JsonDefaults.Web)!));
        if (snapshots.Count == 0) return;
        using var content = new MemoryStream(ManifestRenderer.Render(snapshots), writable: false);
        await ctx.SaveResultAsync(content, $"romaneios-lote-{DateTime.UtcNow:yyyyMMddHHmm}.pdf", "application/pdf", ct);
    }
}
