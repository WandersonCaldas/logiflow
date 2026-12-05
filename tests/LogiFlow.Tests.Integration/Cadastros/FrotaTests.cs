using System.Net;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Organizacao;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;

namespace LogiFlow.Tests.Integration.Cadastros;

/// <summary>M05 · entregadores, veículos e disponibilidade (EP-05-01..08, TE-05-01).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class FrotaTests(TestEnvironment env)
{
    private sealed class RouteProbe(Guid courierId) : IRouteConflictProbe
    {
        public Task<IReadOnlyList<CadastroDependency>> ConflictsAsync(Guid? c, Guid? v, DateTimeOffset s, DateTimeOffset e, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<CadastroDependency>>(c == courierId ? [new CadastroDependency("route", Guid.Empty, "Rota R-0001")] : []);
    }

    private static object Courier(string code, Guid[] branches, bool active = true, string phone = "+5511987654321") =>
        new { code, name = "Entregador Fictício " + code, phone, branchIds = branches, active, reason = (string?)null };

    private static object Vehicle(Guid branchId, string code, string kind = "van", string? plate = "ABC1D23", string kg = "800",
        string cubicM = "6.5", int packages = 120, bool active = true) =>
        new { branchId, code, kind, plate, kg, cubicM, packages, active, reason = (string?)null };

    private static object Slot(Guid branchId, DateTimeOffset start, DateTimeOffset end, Guid? courierId = null, Guid? vehicleId = null,
        string kind = "available", string? reason = null, bool active = true) =>
        new { courierId, vehicleId, branchId, startAt = start, endAt = end, kind, reason, active };

    /// <summary>TE-05-01: bloqueio impede alocação; bloqueio que colide com rota publicada informa a rota.</summary>
    [Fact]
    public async Task TE_05_01_block_prevails_and_route_collision_is_reported()
    {
        var t = await env.Data.TenantAsync();
        var courierId = Guid.NewGuid();
        await using var factory = env.Factory.WithWebHostBuilder(b =>
            b.ConfigureServices(s => s.AddScoped<IRouteConflictProbe>(_ => new RouteProbe(courierId))));
        using var os = await SignInOnAsync(env, factory, t, "OS");
        await CreateAsync(os, $"/api/v1/admin/entregadores/{courierId}", Courier("E1", [t.BranchA]));
        var other = Guid.NewGuid();
        await CreateAsync(os, $"/api/v1/admin/entregadores/{other}", Courier("E2", [t.BranchA]));

        var start = env.Clock.GetUtcNow().AddDays(1);
        await CreateAsync(os, $"/api/v1/admin/disponibilidades/{Guid.NewGuid()}", Slot(t.BranchA, start, start.AddHours(10), courierId));
        await CreateAsync(os, $"/api/v1/admin/disponibilidades/{Guid.NewGuid()}", Slot(t.BranchA, start, start.AddHours(10), other));

        // Bloqueio do entregador com rota: 409 com a rota para replanejamento; nada gravado.
        var conflict = await os.PutAsync($"/api/v1/admin/disponibilidades/{Guid.NewGuid()}",
            Slot(t.BranchA, start.AddHours(2), start.AddHours(3), courierId, kind: "blocked", reason: "Consulta médica"), createOnly: true);
        var problem = await conflict.JsonAsync(HttpStatusCode.Conflict);
        Assert.Equal("DEPENDENCIA_ATIVA", (string?)problem["code"]);
        Assert.Equal("route", (string?)problem["dependencies"]![0]!["type"]);

        // Bloqueio sem motivo → 400; bloqueio de outro entregador sem rota é aceito e prevalece na checagem.
        await os.PutAsync($"/api/v1/admin/disponibilidades/{Guid.NewGuid()}",
            Slot(t.BranchA, start.AddHours(2), start.AddHours(3), other, kind: "blocked"), createOnly: true).AssertStatusAsync(HttpStatusCode.BadRequest);
        await CreateAsync(os, $"/api/v1/admin/disponibilidades/{Guid.NewGuid()}",
            Slot(t.BranchA, start.AddHours(2), start.AddHours(3), other, kind: "blocked", reason: "Manutenção da moto"));

        var list = await os.GetJsonAsync($"/api/v1/admin/disponibilidades?resourceId={other}&from={DateOnly.FromDateTime(start.UtcDateTime.AddDays(-1)):yyyy-MM-dd}");
        Assert.Equal(2, (long)list["total"]!);

        // Dois recursos ou nenhum → 400; entregador não vinculado à filial → 400.
        await os.PutAsync($"/api/v1/admin/disponibilidades/{Guid.NewGuid()}", Slot(t.BranchA, start, start.AddHours(1)), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        await os.PutAsync($"/api/v1/admin/disponibilidades/{Guid.NewGuid()}", Slot(t.BranchB, start, start.AddHours(1), other), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);
    }

    /// <summary>Disponibilidade calculada pelo contrato <see cref="IFleetAvailability"/> (consumido pelo PK-08).</summary>
    [Fact]
    public async Task Availability_contract_reports_block_window_and_capacity()
    {
        var t = await env.Data.TenantAsync();
        var os = await SignedAsync(env, t, "OS", allBranches: true);
        var courierId = Guid.NewGuid();
        await CreateAsync(os.Api, $"/api/v1/admin/entregadores/{courierId}", Courier("E9", [t.BranchA]));
        var vehicleId = Guid.NewGuid();
        await CreateAsync(os.Api, $"/api/v1/admin/veiculos/{vehicleId}", Vehicle(t.BranchA, "V9", kg: "100", cubicM: "1", packages: 50));
        var start = env.Clock.GetUtcNow().AddDays(2);
        await CreateAsync(os.Api, $"/api/v1/admin/disponibilidades/{Guid.NewGuid()}", Slot(t.BranchA, start, start.AddHours(8), courierId));
        await CreateAsync(os.Api, $"/api/v1/admin/disponibilidades/{Guid.NewGuid()}",
            Slot(t.BranchA, start.AddHours(4), start.AddHours(5), courierId, kind: "blocked", reason: "Pausa"));

        var results = await RunAsSystemAsync(t, async fleet => new[]
        {
            (await fleet.CheckAsync(courierId, null, start.AddHours(1), start.AddHours(3), default)).Reason,
            (await fleet.CheckAsync(courierId, null, start.AddHours(3), start.AddHours(6), default)).Reason,
            (await fleet.CheckAsync(courierId, null, start.AddHours(7), start.AddHours(9), default)).Reason,
            (await fleet.CheckAsync(null, vehicleId, start, start.AddHours(1), default)).Reason,
            string.Join(',', await fleet.CapacityViolationsAsync(vehicleId, new Load(120m, 0.5m, 10), default)),
        });
        Assert.Equal([null, "blocked", "outside-window", "no-window", "kg"], results);
    }

    /// <summary>Executa o contrato como rotina de sistema do tenant (como o PK-08 fará em jobs).</summary>
    private async Task<string?[]> RunAsSystemAsync(TenantSeed t, Func<IFleetAvailability, Task<string?[]>> work)
    {
        await using var scope = env.Factory.Services.CreateAsyncScope();
        var rc = scope.ServiceProvider.GetRequiredService<LogiFlow.Api.Infrastructure.Security.RequestContext>();
        rc.TenantId = t.TenantId;
        rc.Portal = "system";
        rc.AllBranches = true;
        var db = scope.ServiceProvider.GetRequiredService<LogiFlow.Api.Infrastructure.Data.AppDbContext>();
        return await LogiFlow.Api.Infrastructure.Data.DbScope.InScopeAsync(db, LogiFlow.Api.Infrastructure.Data.ScopeValues.System(t.TenantId),
            () => work(scope.ServiceProvider.GetRequiredService<IFleetAvailability>()));
    }

    /// <summary>Veículo: placa normalizada e única, capacidade validada, troca de filial bloqueada com disponibilidade.</summary>
    [Fact]
    public async Task Vehicle_rules_and_branch_scope()
    {
        var t = await env.Data.TenantAsync();
        var os = await SignedAsync(env, t, "OS", allBranches: true);
        var id = Guid.NewGuid();
        var v = await CreateAsync(os.Api, $"/api/v1/admin/veiculos/{id}", Vehicle(t.BranchA, "VAN1", plate: "abc-1d23", kg: "800.5"));
        Assert.Equal("ABC1D23", (string?)v["plate"]);
        Assert.Equal("800.5", (string?)v["kg"]);
        await os.Api.PutAsync($"/api/v1/admin/veiculos/{Guid.NewGuid()}", Vehicle(t.BranchA, "VAN2", plate: "ABC1D23"), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.Conflict, "REFERENCIA_DUPLICADA");
        await os.Api.PutAsync($"/api/v1/admin/veiculos/{Guid.NewGuid()}", Vehicle(t.BranchA, "CARRO", kind: "car", plate: null), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        await os.Api.PutAsync($"/api/v1/admin/veiculos/{Guid.NewGuid()}", Vehicle(t.BranchA, "VAN3", plate: "XYZ9A88", kg: "-1"), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        await CreateAsync(os.Api, $"/api/v1/admin/veiculos/{Guid.NewGuid()}", Vehicle(t.BranchA, "BIKE", kind: "bicycle", plate: null, kg: "20",
            cubicM: "0.1", packages: 5));

        // PL da filial B não vê veículo da filial A; filtro por categoria inválida → 400.
        var pl = await SignedAsync(env, t, "PL", [t.BranchB]);
        await pl.Api.GetAsync($"/api/v1/admin/veiculos/{id}").AssertStatusAsync(HttpStatusCode.NotFound);
        Assert.Equal(0, (long)(await pl.Api.GetJsonAsync("/api/v1/admin/veiculos"))["total"]!);
        await os.Api.GetAsync("/api/v1/admin/veiculos?kind=foguete").AssertStatusAsync(HttpStatusCode.BadRequest);
        await os.Api.GetAsync("/api/v1/admin/veiculos?cor=azul").AssertStatusAsync(HttpStatusCode.BadRequest);

        var start = env.Clock.GetUtcNow().AddDays(1);
        await CreateAsync(os.Api, $"/api/v1/admin/disponibilidades/{Guid.NewGuid()}", Slot(t.BranchA, start, start.AddHours(4), vehicleId: id));
        await os.Api.PutAsync($"/api/v1/admin/veiculos/{id}", Vehicle(t.BranchB, "VAN1"), ifMatch: Tag(v))
            .AssertStatusAsync((HttpStatusCode)422);

        // Filial com veículo ativo não pode ser inativada (probe do M03).
        var branch = await os.Api.GetAsync($"/api/v1/admin/filiais/{t.BranchA}");
        var ta = await SignedAsync(env, t, "TA", allBranches: true);
        await ta.Api.PutAsync($"/api/v1/admin/filiais/{t.BranchA}",
            Organizacao.OrgTestKit.Branch("CTR", t.CalendarId, active: false, reason: "Fechamento fictício"), ifMatch: branch.Headers.ETag!.ToString())
            .AssertStatusAsync(HttpStatusCode.Conflict, "DEPENDENCIA_ATIVA");
    }

    /// <summary>Entregador: telefone visível só com acesso operacional; retirar filial com janelas futuras é bloqueado.</summary>
    [Fact]
    public async Task Courier_phone_visibility_and_branch_removal()
    {
        var t = await env.Data.TenantAsync();
        var os = await SignedAsync(env, t, "OS", allBranches: true);
        var id = Guid.NewGuid();
        var c = await CreateAsync(os.Api, $"/api/v1/admin/entregadores/{id}", Courier("E5", [t.BranchA, t.BranchB], phone: "+55 11 98765-4321"));
        Assert.Equal("+5511987654321", (string?)c["phone"]);
        await os.Api.PutAsync($"/api/v1/admin/entregadores/{Guid.NewGuid()}", Courier("E6", [t.BranchA], phone: "123"), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);

        var au = await SignedAsync(env, t, "AU", allBranches: true);
        var seen = await au.Api.GetJsonAsync($"/api/v1/admin/entregadores/{id}");
        Assert.Null(seen["phone"]);

        var start = env.Clock.GetUtcNow().AddDays(3);
        await CreateAsync(os.Api, $"/api/v1/admin/disponibilidades/{Guid.NewGuid()}", Slot(t.BranchB, start, start.AddHours(4), id));
        await os.Api.PutAsync($"/api/v1/admin/entregadores/{id}", Courier("E5", [t.BranchA]), ifMatch: Tag(c))
            .AssertStatusAsync(HttpStatusCode.Conflict);

        // OS da filial A não altera entregador que também atende B.
        var osA = await SignedAsync(env, t, "OS", [t.BranchA]);
        await osA.Api.PutAsync($"/api/v1/admin/entregadores/{id}", Courier("E5", [t.BranchA], active: false), ifMatch: Tag(c))
            .AssertStatusAsync(HttpStatusCode.Forbidden);
    }
}
