using System.Net;
using System.Text.Json.Nodes;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Tests.Integration.Acesso;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;

namespace LogiFlow.Tests.Integration.Operacao;

/// <summary>Cenário operacional fictício: serviço publicado, cobertura nas duas filiais e tarifa vigente.</summary>
public sealed record OpsScenario(TenantSeed T, Signed Os, Guid Service, Guid Policy, Guid Tariff);

/// <summary>Corpos e preparação dos testes do PK-04 (dados 100% fictícios).</summary>
public static class OperacaoTestKit
{
    public const string CoveredCep = "01310100";
    public const string UncoveredCep = "69900000";

    public static async Task<OpsScenario> ScenarioAsync(TestEnvironment env, string serviceCode = "EXPRESSO")
    {
        var t = await env.Data.TenantAsync();
        var os = await SignedAsync(env, t, "OS", allBranches: true);
        var (policy, service) = await PublishServiceAsync(os.Api, env, t, serviceCode);
        await CreateAsync(os.Api, $"/api/v1/admin/areas/{Guid.NewGuid()}", Area(t.BranchA, "01000000", "05999999"));
        await CreateAsync(os.Api, $"/api/v1/admin/areas/{Guid.NewGuid()}", Area(t.BranchB, "01000000", "05999999"));
        var fi = await SignedAsync(env, t, "FI", allBranches: true);
        var now = env.Clock.GetUtcNow();
        var tariffId = Guid.NewGuid();
        var draft = await CreateAsync(fi.Api, $"/api/v1/admin/tarifas/{tariffId}", new
        {
            name = "Tabela fictícia", serviceId = service, branchId = (Guid?)null, clientId = (Guid?)null, areaId = (Guid?)null, from = now,
            until = (DateTimeOffset?)null, volumetricFactor = "300",
            bands = new[] { new { fromKg = "0", toKg = (string?)null, @base = "12", minimum = "0", allowanceKg = "2", ratePerKg = "2" } },
            extras = new[] { new { code = "SEGURO", label = "Seguro adicional", amount = "1.00" }, new { code = "COLETA", label = "Coleta avulsa", amount = "8.00" } },
        });
        await (await fi.Api.PostAsync($"/api/v1/admin/tarifas/{tariffId}/publicar", new { reason = "Aprovação fictícia" }, ifMatch: Tag(draft)))
            .JsonAsync(HttpStatusCode.OK);
        return new OpsScenario(t, os, service, policy, tariffId);
    }

    public static object Contact(string name = "Contato Fictício", string cep = CoveredCep, string? email = null, string? phone = null) =>
        new { name, phone, email, address = Addr(cep) };

    public static object ShipmentBody(Guid service, string reference, int volumes = 2, string destCep = CoveredCep, Guid? clientId = null,
        Guid? branchId = null, string[]? extras = null, string? destEmail = "destino@exemplo.test")
    {
        var vols = Enumerable.Range(1, volumes).Select(i => Volume(i, kg: "1.5", l: "10", w: "10", h: "100")).ToArray();
        object origin = Contact("Remetente Fictício", email: "remetente@exemplo.test", phone: "+5511911112222");
        object destination = Contact("Destinatária Fictícia", destCep, destEmail, "+5511933334444");
        return clientId is null
            ? new { @ref = reference, origin, destination, serviceId = service, volumes = vols, extraCodes = extras ?? Array.Empty<string>() }
            : new { @ref = reference, origin, destination, serviceId = service, volumes = vols, extraCodes = extras ?? Array.Empty<string>(), clientId, branchId };
    }

    /// <summary>Janela futura longa o bastante para cruzar um dia útil do calendário fictício.</summary>
    public static object Window(TestEnvironment env, double startHours = 2, double days = 4) => new
    {
        startAt = env.Clock.GetUtcNow().AddHours(startHours), endAt = env.Clock.GetUtcNow().AddHours(startHours).AddDays(days),
    };

    public static object PickupBody(TestEnvironment env, Guid service, string reference, int expected = 2, Guid? clientId = null, Guid? branchId = null,
        string cep = CoveredCep)
    {
        object origin = Contact("Expedição Fictícia", cep, "coleta@exemplo.test", "+5511955556666");
        return clientId is null
            ? new { @ref = reference, origin, window = Window(env), serviceId = service, expectedVolumes = expected, notes = "Portão lateral" }
            : new { @ref = reference, origin, window = Window(env), serviceId = service, expectedVolumes = expected, notes = "Portão lateral", clientId, branchId };
    }

    public static async Task<JsonNode> CreateShipmentAsync(ApiClient api, object body) =>
        await (await api.PostAsync("/api/v1/admin/encomendas", body)).JsonAsync(HttpStatusCode.Created);

    public static async Task<JsonNode> AcceptAsync(ApiClient api, Guid id, object? body = null)
    {
        var current = await api.GetJsonAsync($"/api/v1/admin/encomendas/{id}");
        return await (await api.PostAsync($"/api/v1/admin/encomendas/{id}/aceitar", body ?? new { }, ifMatch: Tag(current))).JsonAsync(HttpStatusCode.OK);
    }

    /// <summary>Encomenda criada e aceita no portal administrativo.</summary>
    public static async Task<JsonNode> AcceptedShipmentAsync(OpsScenario s, string reference, int volumes = 2, Guid? clientId = null, Guid? branchId = null)
    {
        var created = await CreateShipmentAsync(s.Os.Api, ShipmentBody(s.Service, reference, volumes, clientId: clientId ?? s.T.Client1,
            branchId: branchId ?? s.T.BranchA));
        return await AcceptAsync(s.Os.Api, Guid.Parse((string)created["id"]!));
    }

    public static async Task<int> RunJobsAsync(TestEnvironment env)
    {
        var total = 0;
        for (var i = 0; i < 5; i++)
        {
            var n = await env.Factory.Services.GetRequiredService<JobRunner>().RunOnceAsync();
            total += n;
            if (n == 0) break;
        }
        return total;
    }

    public static async Task<JsonNode> JobAsync(ApiClient api, Guid jobId) => await api.GetJsonAsync($"/api/v1/admin/processamentos/{jobId}");

    public static Guid Id(JsonNode n) => Guid.Parse((string)n["id"]!);

    /// <summary>Entregador e veículo da filial com janela de disponibilidade cobrindo os próximos dias.</summary>
    public static async Task<(Guid Courier, Guid Vehicle)> FleetAsync(TestEnvironment env, ApiClient os, Guid branchId, string suffix = "1")
    {
        var courier = Guid.NewGuid();
        await CreateAsync(os, $"/api/v1/admin/entregadores/{courier}",
            new { code = "E" + suffix, name = "Entregador Fictício " + suffix, phone = "+5511987654321", branchIds = new[] { branchId }, active = true, reason = (string?)null });
        var vehicle = Guid.NewGuid();
        await CreateAsync(os, $"/api/v1/admin/veiculos/{vehicle}",
            new { branchId, code = "V" + suffix, kind = "van", plate = "ABC1D2" + suffix[^1], kg = "800", cubicM = "6.5", packages = 120, active = true, reason = (string?)null });
        var start = env.Clock.GetUtcNow();
        foreach (var (c, v) in new[] { ((Guid?)courier, (Guid?)null), (null, vehicle) })
        {
            await CreateAsync(os, $"/api/v1/admin/disponibilidades/{Guid.NewGuid()}",
                new { courierId = c, vehicleId = v, branchId, startAt = start, endAt = start.AddDays(10), kind = "available", reason = (string?)null, active = true });
        }
        return (courier, vehicle);
    }
}
