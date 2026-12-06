using System.Globalization;
using System.Text;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Custodia;
using LogiFlow.Api.Modules.Entregas;
using LogiFlow.Api.Modules.Financeiro;
using LogiFlow.Api.Modules.Importacoes;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Api.Modules.Operacao.Documentos;
using LogiFlow.Api.Modules.Roteirizacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Organizacao.Provisioning;

/// <summary>Filial de demonstração: depósito principal, entregador, veículo e endereço (cobertura pelo prefixo do CEP).</summary>
public sealed record DemoBranch(Guid Id, string Code, Guid DepotId, Guid CourierId, Guid VehicleId, Address Address);

/// <summary>Cliente de demonstração com o vínculo CA usado nos comandos do portal do cliente.</summary>
public sealed record DemoClient(Guid Id, string Code, int BranchIndex, DemoActor Admin);

/// <summary>Contexto de uma empresa de demonstração já provisionada (cadastros, tarifas e contas).</summary>
public sealed record DemoTenant(
    string Tag, Guid TenantId, IReadOnlyList<DemoBranch> Branches, IReadOnlyList<DemoClient> Clients, DemoActor Admin, DemoActor Supervisor,
    DemoActor Finance, Guid ServiceId, DateTimeOffset Floor);

/// <summary>
/// Operação fictícia dos últimos dias contada pelos serviços de domínio de cada módulo (invariantes, auditoria, outbox
/// e projeções iguais às da API). O relógio da semente avança pela linha do tempo; vigências mais recentes que o início
/// narrado comprimem a linha do tempo sem mudar a ordem dos fatos. Idempotente por história: cada uma é guardada pela
/// referência natural do primeiro registro que cria (pedido, lote de importação, fatura, política).
/// </summary>
public sealed class DemoOperacao(DemoRuntime rt, DemoTenant t, DateTimeOffset now, TextWriter log)
{
    private static readonly TimeZoneInfo Zone =
        TimeZoneInfo.TryFindSystemTimeZoneById("America/Sao_Paulo", out var z) ? z : TimeZoneInfo.Utc;

    // 1×1 PNG válido (comprovantes e evidências fictícias).
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private readonly DateOnly _today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Zone).DateTime);
    private DemoBranch B0 => t.Branches[0];
    private DemoBranch B1 => t.Branches[1];
    private DemoClient C0 => t.Clients.First(c => c.BranchIndex == 0);
    private DemoClient C1 => t.Clients.First(c => c.BranchIndex == 1);
    private DemoActor Ta => t.Admin;

    private string Ref(string suffix) => $"DEMO-{t.Tag.ToUpperInvariant()}-{suffix}";

    // ================================================================== linha do tempo

    private SlaPolicySnapshot? _policy;
    private readonly Dictionary<int, DateOnly> _days = [];

    private static DateTimeOffset Local(DateOnly date, int hour, int minute = 0)
    {
        var local = date.ToDateTime(new TimeOnly(hour, minute));
        return new DateTimeOffset(local, Zone.GetUtcOffset(local)).ToUniversalTime();
    }

    /// <summary>Dia útil do calendário da filial (janela da manhã intercepta o atendimento).</summary>
    private bool Business(DateOnly d) => _policy is null || BusinessCalendar.Intersects(Local(d, 9), Local(d, 12), _policy.Calendar, Zone);

    /// <summary>Dias da narrativa: N dias úteis antes (negativo) ou depois (positivo) de hoje; 0 é hoje.</summary>
    private DateOnly Day(int n)
    {
        if (n == 0) return _today;
        if (_days.TryGetValue(n, out var cached)) return cached;
        var step = Math.Sign(n);
        var d = _today;
        for (var found = 0; found < Math.Abs(n);)
        {
            d = d.AddDays(step);
            if (Business(d)) found++;
        }
        return _days[n] = d;
    }

    private DateTimeOffset Raw(int day, int hour, int minute = 0) => Local(Day(day), hour, minute);

    /// <summary>Instante do passado comprimido para depois da vigência mais recente (futuro inalterado).</summary>
    private DateTimeOffset Map(DateTimeOffset at)
    {
        var start = Raw(-5, 6);
        var floor = t.Floor.AddMinutes(1);
        if (at >= now || floor <= start) return at;
        return floor + (at - start) * ((now - floor) / (now - start));
    }

    private DateTimeOffset T(int day, int hour, int minute = 0) => Map(Raw(day, hour, minute));
    private DateTimeOffset R(double hours) => Map(now.AddHours(hours));
    private void At(DateTimeOffset at) => rt.Clock.Now = at;

    private Task<T> Admin<T>(Func<IServiceProvider, Task<T>> work, Action<HttpRequest>? request = null) => rt.AsAsync(Ta, work, request);
    private Task Admin(Func<IServiceProvider, Task> work, Action<HttpRequest>? request = null) => rt.AsAsync(Ta, work, request);

    private async Task<bool> ExistsAsync(Func<AppDbContext, Task<bool>> q) =>
        await Admin(sp => q(sp.GetRequiredService<AppDbContext>()));

    // ================================================================== entradas fictícias

    private static AddressInput Addr(Address home, string cepSuffix, string street, string number) =>
        new(home.Cep[..3] + cepSuffix, home.Uf, home.Municipality, null, street, number, null, "Centro", null, null);

    private static ContactAddressInput Contact(string name, string email, string phone, AddressInput a) => new(name, phone, email, a);

    private ContactAddressInput Sender(DemoBranch b, DemoClient c) =>
        Contact($"Expedição {c.Code} (fictícia)", $"expedicao.{c.Code.ToLowerInvariant()}@exemplo.test", "+5511900001000",
            Addr(b.Address, "20200", "Rua Fictícia do Remetente", "300"));

    private ContactAddressInput Recipient(DemoBranch b, int n) =>
        Contact($"Destinatária Fictícia {n}", $"destinataria{n}.{t.Tag}@exemplo.test", $"+55119000020{n:00}",
            Addr(b.Address, $"10{n % 10}00", "Avenida Fictícia", (100 + n * 10).ToString(CultureInfo.InvariantCulture)));

    private static List<VolumeInput> Volumes(int count) =>
        Enumerable.Range(1, count).Select(i => new VolumeInput(i, "1.5", "30", "20", "15")).ToList();

    private static WindowInput Win(DateTimeOffset start, DateTimeOffset end) => new(start, end);

    // ================================================================== comandos reutilizados

    private Task<Guid> ShipmentAsync(DemoBranch b, DemoClient c, string reference, int volumes, int n) => Admin(async sp =>
    {
        var input = new AdminShipmentInput(reference, Sender(b, c), Recipient(b, n), null, t.ServiceId, Volumes(volumes), null,
            "Pedido de demonstração (dados fictícios).", [], c.Id, b.Id);
        return (await sp.GetRequiredService<ShipmentService>().CreateAdminAsync(input, default)).Id;
    });

    private Task<Guid> ClientShipmentAsync(DemoBranch b, DemoClient c, string reference, int volumes, int n) => rt.AsAsync(c.Admin, async sp =>
    {
        var input = new ShipmentInput(reference, Sender(b, c), Recipient(b, n), null, t.ServiceId, Volumes(volumes), null,
            "Pedido feito no portal do cliente (fictício).", []);
        return (await sp.GetRequiredService<ShipmentService>().CreateClientAsync(input, default)).Id;
    });

    private Task AcceptAsync(Guid shipment) => Admin(async sp =>
        await sp.GetRequiredService<ShipmentService>().AcceptAsync(shipment, await DemoRuntime.VersionAsync<Shipment>(sp, shipment),
            new ShipmentAcceptInput(null, null, null, null), default));

    private Task<List<(Guid Id, string Code)>> VolumesOfAsync(Guid shipment) => Admin(async sp =>
        (await sp.GetRequiredService<AppDbContext>().Volumes.AsNoTracking().Where(v => v.ShipmentId == shipment).OrderBy(v => v.Ordinal)
            .Select(v => new { v.Id, v.Code }).ToListAsync()).Select(v => (v.Id, v.Code)).ToList());

    private async Task ReceiveAsync(Guid shipment, DemoBranch b, DateTimeOffset at)
    {
        foreach (var (id, _) in await VolumesOfAsync(shipment))
            await Admin(async sp => await sp.GetRequiredService<CustodyService>().ReceiveAsync(id, await DemoRuntime.VersionAsync<Volume>(sp, id),
                new ReceiveInput(b.DepotId, null, at, "ok"), default));
    }

    private async Task SortAsync(Guid shipment, DemoBranch b, string label, DateTimeOffset at)
    {
        foreach (var (id, _) in await VolumesOfAsync(shipment))
            await Admin(async sp => await sp.GetRequiredService<CustodyService>().SortAsync(id, await DemoRuntime.VersionAsync<Volume>(sp, id),
                new SortInput(b.DepotId, label, at), default));
    }

    private Task IssueDocumentAsync(Guid shipment, string kind) => Admin(async sp =>
    {
        var input = kind == "label" ? new DocumentIssueInput("label", "label100x150", null, null) : new DocumentIssueInput("waybill", "a4", null, null);
        var prepared = await sp.GetRequiredService<DocumentService>().PrepareAsync(shipment, null, input, default);
        await sp.GetRequiredService<JobService>().EnqueueAsync(DocumentIssueJob.KindName,
            new DocumentJobPayload(prepared.ShipmentId, prepared.Render, prepared.Reprint), prepared.BranchId, sourceId: prepared.ShipmentId,
            total: prepared.Render.Count + prepared.Reprint.Count);
    });

    private Task<Guid> PickupAsync(DemoBranch b, DemoClient c, string reference, DateTimeOffset start, DateTimeOffset end, int expected) => Admin(async sp =>
        (await sp.GetRequiredService<PickupService>().CreateAdminAsync(new AdminPickupInput(reference, Sender(b, c), Win(start, end), t.ServiceId,
            expected, "Portão lateral (fictício).", c.Id, b.Id), default)).Id);

    private Task AcceptPickupAsync(Guid pickup, DateTimeOffset start, DateTimeOffset end) => Admin(async sp =>
        await sp.GetRequiredService<PickupService>().AcceptAsync(pickup, await DemoRuntime.VersionAsync<Pickup>(sp, pickup),
            new PickupAcceptInput(Win(start, end), null, null, null), default));

    private Task AssignPickupAsync(Guid pickup, DemoBranch b, DateTimeOffset start, DateTimeOffset end) => Admin(async sp =>
        await sp.GetRequiredService<PickupService>().AssignAsync(pickup, await DemoRuntime.VersionAsync<Pickup>(sp, pickup),
            new AssignInput(b.CourierId, b.VehicleId, Win(start, end)), default));

    /// <summary>Upload real do M23 (quarentena, varredura e liberação pelos workers).</summary>
    private async Task<Guid> UploadAsync(string purpose, DemoBranch b, DemoClient c, string name)
    {
        var fields = new Dictionary<string, string> { ["purpose"] = purpose, ["branchId"] = b.Id.ToString(), ["clientId"] = c.Id.ToString() };
        var id = await Admin(async sp => (await sp.GetRequiredService<FileService>().UploadAsync(
            sp.GetRequiredService<IHttpContextAccessor>().HttpContext!.Request, default)).View.Id, DemoRuntime.Form(Png, name, "image/png", fields));
        for (var i = 0; i < 10; i++)
        {
            await rt.DrainAsync();
            var state = await Admin(sp => sp.GetRequiredService<AppDbContext>().Files.AsNoTracking().Where(f => f.Id == id).Select(f => f.State).SingleAsync());
            if (state == "clean") return id;
            if (state != "quarantined") throw new InvalidOperationException($"Arquivo de demonstração recusado pela varredura ({state}).");
            await Task.Delay(500);
        }
        throw new InvalidOperationException("O antivírus não liberou o arquivo de demonstração. Confira o serviço de varredura.");
    }

    /// <summary>Comprovante validado (rascunho com foto limpa → validação).</summary>
    private async Task<Guid> ProofAsync(Guid shipment, DemoBranch b, DemoClient c, string kind, DateTimeOffset at)
    {
        var file = await UploadAsync("proof", b, c, kind == "return" ? "devolucao.png" : "comprovante.png");
        return await Admin(async sp =>
        {
            var proofs = sp.GetRequiredService<ProofService>();
            var p = await proofs.CreateAsync(new ProofCreateInput(shipment, kind, "Recebedora Fictícia", kind == "return" ? "Remetente" : "Portaria",
                "photo", [file], at, "Registro de demonstração."), default);
            await proofs.ValidateAsync(p.Id, await DemoRuntime.VersionAsync<Proof>(sp, p.Id), default);
            return p.Id;
        });
    }

    private Task PublishProofAsync(Guid proof) => Admin(async sp =>
        await sp.GetRequiredService<ProofService>().PublishAsync(proof, await DemoRuntime.VersionAsync<Proof>(sp, proof), default));

    private async Task DeliverAsync(Guid shipment, DemoBranch b, DemoClient c, DateTimeOffset at)
    {
        At(at.AddMinutes(5));
        var proof = await ProofAsync(shipment, b, c, "delivery", at);
        var vols = (await VolumesOfAsync(shipment)).Select(v => v.Id).ToList();
        await Admin(async sp => await sp.GetRequiredService<DeliveryService>().FinishAsync(shipment, await DemoRuntime.VersionAsync<Shipment>(sp, shipment),
            new DeliveryFinishInput(vols, b.CourierId, null, at, proof, null, null), default));
        await PublishProofAsync(proof);
    }

    private async Task FailAsync(Guid shipment, DemoBranch b, DateTimeOffset at)
    {
        At(at.AddMinutes(5));
        var vols = (await VolumesOfAsync(shipment)).Select(v => v.Id).ToList();
        await Admin(async sp => await sp.GetRequiredService<DeliveryService>().FailAsync(shipment, await DemoRuntime.VersionAsync<Shipment>(sp, shipment),
            new DeliveryFailInput(vols, b.CourierId, null, at, "AUSENTE", null, "Ninguém atendeu; portão fechado (fictício)."), default));
    }

    private Task<Guid> IncidentOfAsync(Guid shipment) => Admin(sp =>
        sp.GetRequiredService<AppDbContext>().Incidents.AsNoTracking().Where(i => i.ShipmentId == shipment).OrderBy(i => i.CreatedAt)
            .Select(i => i.Id).FirstAsync());

    private Task IncidentActionAsync(Guid incident, IncidentActionInput input) => Admin(async sp =>
        await sp.GetRequiredService<IncidentService>().ActionAsync(incident, await DemoRuntime.VersionAsync<Incident>(sp, incident), input, default));

    /// <summary>Rota publicada (todas as entregas na janela da jornada) com romaneio criado e fechado.</summary>
    private async Task<Guid> RouteWithClosedManifestAsync(DemoBranch b, IReadOnlyList<Guid> shipments, DateTimeOffset start, DateTimeOffset end)
    {
        var routeId = Guid.CreateVersion7();
        var stops = shipments.Select((s, i) => new StopInput(Guid.CreateVersion7(), "delivery", s, null, Win(start, end), null, 20 + i * 5, 5)).ToList();
        var input = new RouteInput(b.Id, b.DepotId, b.DepotId, b.CourierId, b.VehicleId, Win(start, end), null, 15, stops);
        await Admin(sp => sp.GetRequiredService<RouteService>().PutAsync(routeId, input, default), DemoRuntime.CreateOnly);
        await Admin(async sp => await sp.GetRequiredService<RouteService>().PublishAsync(routeId, await DemoRuntime.VersionAsync<Roteirizacao.Route>(sp, routeId), default));
        var manifest = await Admin(async sp => (await sp.GetRequiredService<ManifestService>().CreateAsync(new ManifestCreateInput(routeId), default)).Id);
        await Admin(async sp => await sp.GetRequiredService<ManifestService>().CloseAsync(manifest, await DemoRuntime.VersionAsync<Manifest>(sp, manifest), default));
        return manifest;
    }

    /// <summary>
    /// Janela de coleta cujo prazo (fim da janela) ainda não venceu, mas já passou do limiar de alerta da política, e que
    /// intercepta o horário de atendimento da filial.
    /// </summary>
    private (DateTimeOffset Start, DateTimeOffset End) AtRiskWindow()
    {
        var accepted = R(-3);
        var start = R(-2);
        for (var k = 1; k < 24 * 4 * 10; k++)
        {
            var end = now.AddMinutes(15 * k);
            if (_policy is null) return (start, now.AddHours(1));
            if (!BusinessCalendar.Intersects(start, end, _policy.Calendar, Zone)) continue;
            if (Indicadores.SlaMath.RiskAt(accepted, end, _policy.AlertMinutes, _policy.Mode, _policy.Calendar, Zone) <= now) return (start, end);
        }
        return (start, now.AddHours(1));
    }

    // ================================================================== histórias

    public async Task RunAsync()
    {
        _policy = await Admin(async sp =>
        {
            var policyId = await sp.GetRequiredService<AppDbContext>().ServiceVersions.AsNoTracking().Where(x => x.Id == t.ServiceId)
                .Select(x => x.SlaPolicyId).SingleAsync();
            return await sp.GetRequiredService<ISlaPolicyCatalog>().ResolveAsync(policyId, now, default);
        });
        await FleetAndPolicyAsync();
        await ExecutedRouteAsync();
        await CustodyAsync();
        await TodayAsync();
        await ImportAsync();
        await FinanceAsync();
        At(now);
        await rt.DrainAsync();
    }

    /// <summary>Disponibilidade longa da frota e política de comissão por entrega (antes dos fatos narrados).</summary>
    private async Task FleetAndPolicyAsync()
    {
        At(T(-5, 6));
        var from = T(-5, 0);
        var until = now.AddDays(30);
        foreach (var b in t.Branches)
        {
            foreach (var (courier, vehicle) in new[] { ((Guid?)b.CourierId, (Guid?)null), (null, b.VehicleId) })
            {
                if (await ExistsAsync(db => db.Availabilities.AnyAsync(a => a.TenantId == t.TenantId && a.CourierId == courier && a.VehicleId == vehicle &&
                                                                          a.Kind == "available" && a.Active && a.StartAt <= from && a.EndAt >= now.AddDays(7))))
                    continue;
                await Admin(sp => sp.GetRequiredService<FrotaService>().PutAvailabilityAsync(Guid.CreateVersion7(),
                    new AvailabilityInput(courier, vehicle, b.Id, from, until, "available", null, true), default), DemoRuntime.CreateOnly);
            }
            if (await ExistsAsync(db => db.CommissionPolicies.AnyAsync(p => p.TenantId == t.TenantId && p.BranchId == b.Id && p.EventType == "delivery")))
                continue;
            At(T(-5, 6, 10));
            await Admin(sp => sp.GetRequiredService<CommissionService>().PutPolicyAsync(Guid.CreateVersion7(),
                new CommissionPolicyInput(b.Id, null, CommissionEvents.Delivery, CommissionUnits.Shipment, CommissionModes.Fixed, "6.50", null, false,
                    rt.Clock.Now, null), default), DemoRuntime.CreateOnly);
        }
    }

    /// <summary>
    /// Coleta recolhida, recebimento e triagem, rota de ontem executada pela expedição: duas entregas com comprovante
    /// publicado, uma falha com reentrega programada e uma falha devolvida ao remetente; ocorrências tratadas.
    /// </summary>
    private async Task ExecutedRouteAsync()
    {
        var b = B0;
        var c = C0;
        if (await ExistsAsync(db => db.Shipments.AnyAsync(s => s.ClientId == c.Id && s.Ref == Ref("001")))) return;
        await log.WriteLineAsync($"  {t.Tag}: rota executada, comprovantes, reentrega e devolução");

        At(T(-4, 7, 30));
        var e01 = await ShipmentAsync(b, c, Ref("001"), 2, 1);
        var e03 = await ShipmentAsync(b, c, Ref("003"), 1, 3);
        var e02 = await ShipmentAsync(b, c, Ref("002"), 1, 2);
        var e04 = await ShipmentAsync(b, c, Ref("004"), 1, 4);
        foreach (var s in new[] { e01, e03, e02, e04 }) await AcceptAsync(s);
        await IssueDocumentAsync(e01, "label");
        await IssueDocumentAsync(e01, "waybill");
        await IssueDocumentAsync(e03, "label");
        await rt.DrainAsync();

        // Coleta recolhida com as duas encomendas etiquetadas.
        At(T(-4, 7, 40));
        var c01 = await PickupAsync(b, c, Ref("C01"), T(-4, 9), T(-4, 12), 3);
        await AcceptPickupAsync(c01, T(-4, 9), T(-4, 12));
        await AssignPickupAsync(c01, b, T(-4, 9), T(-4, 12));
        At(T(-4, 10, 5));
        var collected = (await VolumesOfAsync(e01)).Concat(await VolumesOfAsync(e03)).Select(v => v.Id).ToList();
        await Admin(async sp => await sp.GetRequiredService<PickupService>().CollectAsync(c01, await DemoRuntime.VersionAsync<Pickup>(sp, c01),
            new CollectInput([e01, e03], collected, T(-4, 10), null), default));

        At(T(-4, 11, 5));
        foreach (var s in new[] { e01, e03, e02, e04 }) await ReceiveAsync(s, b, T(-4, 11));
        At(T(-4, 11, 35));
        foreach (var s in new[] { e01, e03, e02, e04 }) await SortAsync(s, b, "Rota 1", T(-4, 11, 30));

        // Rota de ontem: publicação, romaneio, expedição conferida e liberada.
        At(T(-3, 7));
        var manifest = await RouteWithClosedManifestAsync(b, [e01, e03, e02, e04], T(-3, 8), T(-3, 17));
        await rt.DrainAsync();
        At(T(-3, 7, 30));
        var codes = new List<string>();
        foreach (var s in new[] { e01, e03, e02, e04 }) codes.AddRange((await VolumesOfAsync(s)).Select(v => v.Code));
        var dispatch = await Admin(sp => sp.GetRequiredService<DispatchService>().OpenAsync(new DispatchOpenInput(manifest, null), default));
        await Admin(async sp => await sp.GetRequiredService<DispatchService>().CheckAsync(dispatch, await DemoRuntime.VersionAsync<Dispatch>(sp, dispatch),
            new DispatchCheckInput(codes, null), default));
        At(T(-3, 7, 50));
        await Admin(async sp => await sp.GetRequiredService<DispatchService>().ReleaseAsync(dispatch, await DemoRuntime.VersionAsync<Dispatch>(sp, dispatch),
            new DispatchReleaseInput(T(-3, 7, 45)), default));

        // Execução: entregas, falhas, devolução e retorno ao depósito.
        await DeliverAsync(e01, b, c, T(-3, 10));
        await DeliverAsync(e03, b, c, T(-3, 11));
        await FailAsync(e02, b, T(-3, 12));
        await FailAsync(e04, b, T(-3, 13));

        At(T(-3, 14));
        var e04Vols = (await VolumesOfAsync(e04)).Select(v => v.Id).ToList();
        var ret = await Admin(async sp => (await sp.GetRequiredService<ReverseService>().RequestReturnAsync(new ReturnRequestInput(e04, e04Vols,
            Sender(b, c), "Destinatária ausente; o cliente pediu a devolução (fictício)."), default)).Id);
        await Admin(async sp => await sp.GetRequiredService<ReverseService>().DecideAsync(ret, await DemoRuntime.VersionAsync<ReverseCase>(sp, ret),
            new ReverseDecisionInput("approve", "Devolução autorizada pela supervisão (fictício).", null, null, null), default));
        At(T(-3, 14, 35));
        var returnProof = await ProofAsync(e04, b, c, "return", T(-3, 14, 30));
        await Admin(async sp => await sp.GetRequiredService<ReverseService>().ConfirmReturnAsync(ret, await DemoRuntime.VersionAsync<ReverseCase>(sp, ret),
            new ReturnConfirmInput(e04Vols, returnProof, T(-3, 14, 30)), default));
        await PublishProofAsync(returnProof);

        At(T(-3, 16, 5));
        await ReceiveAsync(e02, b, T(-3, 16));
        At(T(-3, 17, 5));
        await Admin(async sp => await sp.GetRequiredService<ManifestService>().FinishAsync(manifest, await DemoRuntime.VersionAsync<Manifest>(sp, manifest),
            new ManifestFinishInput(T(-3, 17), "Jornada encerrada sem intercorrências além das registradas (fictício)."), default));

        // Ocorrências: uma em análise e publicada ao cliente, outra resolvida pela devolução.
        At(T(-3, 17, 20));
        var inc02 = await IncidentOfAsync(e02);
        await IncidentActionAsync(inc02, new IncidentActionInput("assign", t.Supervisor.MembershipId, null, "Contatar a destinatária.", null, null));
        await IncidentActionAsync(inc02, new IncidentActionInput("publish", null, "Não encontramos ninguém no endereço. Vamos tentar novamente.", null, null, null));
        await IncidentActionAsync(await IncidentOfAsync(e04),
            new IncidentActionInput("resolve", null, null, null, "Volume devolvido ao remetente com comprovante.", null));

        // Reentrega aprovada com nova janela (amanhã à tarde).
        At(T(-2, 9));
        var e02Vols = (await VolumesOfAsync(e02)).Select(v => v.Id).ToList();
        var red = await Admin(async sp => (await sp.GetRequiredService<ReverseService>().RequestRedeliveryAsync(new RedeliveryInput(e02, e02Vols,
            "Destinatária pediu nova tentativa à tarde (fictício).", null), default)).Id);
        await Admin(async sp => await sp.GetRequiredService<ReverseService>().DecideAsync(red, await DemoRuntime.VersionAsync<ReverseCase>(sp, red),
            new ReverseDecisionInput("approve", "Reentrega aprovada (fictício).", Win(T(1, 13), T(1, 18)), null, null), default));
        await rt.DrainAsync();
    }

    /// <summary>Custódia: volumes no depósito, transferência entre filiais, conciliação com pendência, coletas vencidas e com falha.</summary>
    private async Task CustodyAsync()
    {
        var b = B0;
        var c = C0;
        if (await ExistsAsync(db => db.Shipments.AnyAsync(s => s.ClientId == c.Id && s.Ref == Ref("005")))) return;
        await log.WriteLineAsync($"  {t.Tag}: custódia, transferência, conciliação e coletas");

        At(T(-4, 8));
        var e05 = await ShipmentAsync(b, c, Ref("005"), 2, 5);
        var e06 = await ShipmentAsync(b, c, Ref("006"), 1, 6);
        var e11 = await ShipmentAsync(b, c, Ref("011"), 1, 11);
        foreach (var s in new[] { e05, e06, e11 }) await AcceptAsync(s);
        At(T(-4, 9, 5));
        await ReceiveAsync(e05, b, T(-4, 9));
        await ReceiveAsync(e06, b, T(-4, 9));

        // Transferência para o depósito da outra filial.
        At(T(-2, 10));
        var e06Vols = await VolumesOfAsync(e06);
        var transfer = await Admin(sp => sp.GetRequiredService<TransferService>().CreateAsync(new TransferCreateInput(b.DepotId, B1.DepotId,
            t.Supervisor.MembershipId, e06Vols.Select(v => v.Id).ToList()), default));
        At(T(-2, 10, 35));
        await Admin(async sp => await sp.GetRequiredService<TransferService>().ShipAsync(transfer, await DemoRuntime.VersionAsync<Transfer>(sp, transfer),
            new TransferShipInput(e06Vols.Select(v => v.Code).ToList(), T(-2, 10, 30)), default));
        At(T(-2, 15, 5));
        await Admin(async sp => await sp.GetRequiredService<TransferService>().ReceiveAsync(transfer, await DemoRuntime.VersionAsync<Transfer>(sp, transfer),
            new TransferReceiveInput(e06Vols.Select(v => v.Code).ToList(), T(-2, 15), null), default));

        // Conciliação física: um volume esperado não lido fica em tratativa.
        At(T(-2, 11, 5));
        var e05Vols = await VolumesOfAsync(e05);
        await Admin(sp => sp.GetRequiredService<ReconciliationService>().CreateAsync(new ReconciliationInput(b.DepotId,
            e05Vols.Select(v => v.Id).ToList(), [e05Vols[0].Code], T(-2, 11), null), default));

        // Coleta com insucesso e coleta aceita cujo prazo venceu.
        At(T(-2, 7));
        var c02 = await PickupAsync(b, c, Ref("C02"), T(-2, 9), T(-2, 12), 2);
        await AcceptPickupAsync(c02, T(-2, 9), T(-2, 12));
        var c03 = await PickupAsync(b, c, Ref("C03"), T(-2, 9), T(-1, 12), 4);
        await AcceptPickupAsync(c03, T(-2, 9), T(-1, 12));
        At(T(-2, 9, 35));
        await Admin(async sp => await sp.GetRequiredService<PickupService>().FailAsync(c02, await DemoRuntime.VersionAsync<Pickup>(sp, c02),
            new FailInput("COLETA-NAO-PRONTA", T(-2, 9, 30), "Carga ainda em embalagem (fictício)."), default));
        await rt.DrainAsync();
    }

    /// <summary>Hoje: rota de amanhã com romaneio fechado, coletas em risco e agendadas, pedidos do portal e um cancelado.</summary>
    private async Task TodayAsync()
    {
        var b = B0;
        var c = C0;
        if (await ExistsAsync(db => db.Shipments.AnyAsync(s => s.ClientId == c.Id && s.Ref == Ref("007")))) return;
        await log.WriteLineAsync($"  {t.Tag}: rota de amanhã, coletas e pedidos do portal");

        // Coleta aceita cuja janela termina em uma hora (prazo em risco).
        At(R(-3));
        var (riskStart, riskEnd) = AtRiskWindow();
        var c04 = await PickupAsync(b, c, Ref("C04"), riskStart, riskEnd, 2);
        await AcceptPickupAsync(c04, riskStart, riskEnd);

        At(R(-2.5));
        var e07 = await ShipmentAsync(b, c, Ref("007"), 2, 7);
        var e08 = await ShipmentAsync(b, c, Ref("008"), 1, 8);
        foreach (var s in new[] { e07, e08 }) await AcceptAsync(s);
        await IssueDocumentAsync(e07, "label");
        await IssueDocumentAsync(e08, "label");
        At(R(-2));
        await ReceiveAsync(e07, b, R(-2.05));
        await ReceiveAsync(e08, b, R(-2.05));
        await SortAsync(e07, b, "Rota 2", R(-1.95));
        await SortAsync(e08, b, "Rota 2", R(-1.95));
        At(R(-1.5));
        await RouteWithClosedManifestAsync(b, [e07, e08], T(1, 8), T(1, 12));

        At(R(-1));
        var c05 = await PickupAsync(b, c, Ref("C05"), T(2, 9), T(2, 12), 3);
        await AcceptPickupAsync(c05, T(2, 9), T(2, 12));
        await AssignPickupAsync(c05, b, T(2, 9), T(2, 12));

        var e10 = await ShipmentAsync(b, c, Ref("010"), 1, 10);
        await Admin(async sp => await sp.GetRequiredService<ShipmentService>().CancelAsync(e10, await DemoRuntime.VersionAsync<Shipment>(sp, e10),
            new CancelInput("Cliente desistiu do envio (fictício)."), default));

        // Portal do cliente: pedidos aguardando aceite e coletas solicitadas.
        At(R(-0.5));
        await ClientShipmentAsync(b, c, Ref("009"), 1, 9);
        await rt.AsAsync(c.Admin, async sp => await sp.GetRequiredService<PickupService>().CreateClientAsync(new PickupInput(Ref("C06"), Sender(b, c),
            Win(T(3, 9), T(3, 12)), t.ServiceId, 2, "Retirar na recepção (fictício)."), default));
        var c1 = C1;
        var e12 = await ClientShipmentAsync(B1, c1, Ref("012"), 2, 12);
        await AcceptAsync(e12);
        await ReceiveAsync(e12, B1, R(-0.45));
        await ClientShipmentAsync(B1, c1, Ref("013"), 1, 13);
        await rt.AsAsync(c1.Admin, async sp => await sp.GetRequiredService<PickupService>().CreateClientAsync(new PickupInput(Ref("C07"), Sender(B1, c1),
            Win(T(2, 14), T(2, 17)), t.ServiceId, 1, "Coleta solicitada pelo portal (fictício)."), default));
        await rt.DrainAsync();
    }

    /// <summary>Lote de importação de encomendas com uma linha inválida, aplicado só com as válidas.</summary>
    private async Task ImportAsync()
    {
        var b = B0;
        var c = C0;
        if (await ExistsAsync(db => db.ImportBatches.AnyAsync(x => x.TenantId == t.TenantId && x.ClientId == c.Id))) return;
        await log.WriteLineAsync($"  {t.Tag}: lote de importação");
        At(R(-0.4));
        var a = b.Address;
        Dictionary<string, string> Row(string reference, string cep, int volume) => new()
        {
            ["referencia"] = reference, ["servico"] = "EXPRESSO", ["origem_nome"] = $"Expedição {c.Code} (fictícia)", ["origem_cep"] = a.Cep,
            ["origem_uf"] = a.Uf, ["origem_municipio"] = a.Municipality, ["origem_logradouro"] = "Rua Fictícia do Remetente", ["origem_numero"] = "300",
            ["origem_bairro"] = "Centro", ["origem_complemento"] = "", ["origem_email"] = "expedicao@exemplo.test", ["origem_telefone"] = "+5511900001000",
            ["destinatario"] = "Destinatário Importado (fictício)", ["cep"] = cep, ["uf"] = a.Uf, ["municipio"] = a.Municipality,
            ["logradouro"] = "Rua Fictícia da Importação", ["numero"] = "45", ["complemento"] = "", ["bairro"] = "Centro",
            ["email"] = "importado@exemplo.test", ["telefone"] = "+5511900003000", ["janela_inicio"] = "", ["janela_fim"] = "",
            ["volume_indice"] = volume.ToString(CultureInfo.InvariantCulture), ["peso_kg"] = "2,5", ["altura_cm"] = "10", ["largura_cm"] = "20",
            ["comprimento_cm"] = "30",
        };
        var covered = a.Cep[..3] + "30300";
        var rows = new[] { Row(Ref("IMP-1"), covered, 1), Row(Ref("IMP-2"), covered, 1), Row(Ref("IMP-2"), covered, 2), Row(Ref("IMP-3"), "69900000", 1) };
        var header = ImportTemplates.For(ImportKinds.Shipments).Select(x => x.Name).ToList();
        var sb = new StringBuilder();
        sb.Append(string.Join(';', header)).Append("\r\n");
        foreach (var r in rows) sb.Append(string.Join(';', header.Select(h => r.GetValueOrDefault(h) ?? ""))).Append("\r\n");
        byte[] csv = [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
        var fields = new Dictionary<string, string> { ["kind"] = ImportKinds.Shipments, ["clientId"] = c.Id.ToString(), ["branchId"] = b.Id.ToString() };
        var started = await Admin(sp => sp.GetRequiredService<ImportService>().StartAsync(sp.GetRequiredService<IHttpContextAccessor>().HttpContext!.Request,
            default), DemoRuntime.Form(csv, "encomendas-demonstracao.csv", "text/csv", fields));
        await rt.DrainAsync();
        var batch = await Admin(sp => sp.GetRequiredService<AppDbContext>().ImportBatches.AsNoTracking().SingleAsync(x => x.Id == started.ImportId));
        if (batch.Status != ImportStatuses.Ready || batch.Valid == 0)
        {
            await log.WriteLineAsync($"  {t.Tag}: lote de importação ficou em {batch.Status} (sem aplicação).");
            return;
        }
        await Admin(sp => sp.GetRequiredService<ImportService>().ConfirmAsync(batch.Id, batch.Version, new ImportConfirmInput("only-valid"), default));
        await rt.DrainAsync();
    }

    /// <summary>Encargos sincronizados, fatura emitida com recebimento parcial e acerto de comissão aprovado por outra pessoa.</summary>
    private async Task FinanceAsync()
    {
        var b = B0;
        var c = C0;
        if (await ExistsAsync(db => db.Invoices.AnyAsync(x => x.TenantId == t.TenantId && x.ClientId == c.Id))) return;
        await log.WriteLineAsync($"  {t.Tag}: faturamento e comissões");
        At(R(-0.3));
        await Admin(sp => sp.GetRequiredService<InvoiceService>().SyncAsync(new ChargeSyncInput(null, null), default));
        var charges = await Admin(sp => sp.GetRequiredService<AppDbContext>().Charges.AsNoTracking()
            .Where(x => x.TenantId == t.TenantId && x.BranchId == b.Id && x.ClientId == c.Id && x.Status == ChargeStates.Eligible && x.InvoiceId == null)
            .Select(x => x.Id).ToListAsync());
        var from = _today.AddDays(-30);
        var to = _today.AddDays(1);
        if (charges.Count > 0)
        {
            var invoice = await Admin(sp => sp.GetRequiredService<InvoiceService>().CreateDraftAsync(new InvoiceCreateInput(b.Id, c.Id,
                new DateRangeInput(from, to), _today.AddDays(10), charges), default));
            await Admin(async sp => await sp.GetRequiredService<InvoiceService>().IssueAsync(invoice, await DemoRuntime.VersionAsync<Invoice>(sp, invoice), default));
            await rt.DrainAsync();
            var balance = await Admin(sp => sp.GetRequiredService<AppDbContext>().Invoices.AsNoTracking().Where(x => x.Id == invoice).Select(x => x.Balance).SingleAsync());
            var paid = Math.Round(balance / 2, 2);
            if (paid > 0)
                await Admin(sp => sp.GetRequiredService<InvoiceService>().ReceiveAsync(invoice, new ReceiptInput(paid.ToString("0.00", CultureInfo.InvariantCulture),
                    R(-0.35), "pix", $"PIX-DEMO-{t.Tag.ToUpperInvariant()}-0001", null), default));
        }
        else
        {
            await log.WriteLineAsync($"  {t.Tag}: nenhum encargo elegível para faturar.");
        }

        // Acerto do entregador: fechado pela administração e aprovado pelo financeiro (outra pessoa).
        var commissions = await Admin(sp => sp.GetRequiredService<AppDbContext>().Commissions.AsNoTracking()
            .Where(x => x.TenantId == t.TenantId && x.BranchId == b.Id && x.CourierId == b.CourierId && x.Status == CommissionStates.Eligible &&
                        x.Competence >= from && x.Competence < to)
            .Select(x => x.Id).ToListAsync());
        if (commissions.Count == 0)
        {
            await log.WriteLineAsync($"  {t.Tag}: nenhuma comissão elegível para acerto.");
            return;
        }
        var settlement = await Admin(sp => sp.GetRequiredService<SettlementService>().CreateAsync(new SettlementCreateInput(b.Id, b.CourierId,
            new DateRangeInput(from, to), commissions), default));
        await Admin(async sp => await sp.GetRequiredService<SettlementService>().CloseAsync(settlement, await DemoRuntime.VersionAsync<Settlement>(sp, settlement), default));
        await rt.AsAsync(t.Finance, async sp => await sp.GetRequiredService<SettlementService>().ApproveAsync(settlement,
            await DemoRuntime.VersionAsync<Settlement>(sp, settlement), new SettlementApproveInput("Conferido com os comprovantes (fictício)."), default));
    }
}
