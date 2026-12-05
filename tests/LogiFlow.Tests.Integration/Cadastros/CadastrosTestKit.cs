using System.Net;
using System.Text.Json.Nodes;
using LogiFlow.Tests.Integration.Acesso;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;

namespace LogiFlow.Tests.Integration.Cadastros;

/// <summary>Corpos fictícios e apoio dos testes do PK-03.</summary>
public static class CadastrosTestKit
{
    public static object Addr(string cep = "01310100", string uf = "SP", string municipality = "São Paulo", string? ibge = "3550308",
        string street = "Avenida Fictícia") =>
        new { cep, uf, municipality, ibgeCode = ibge, street, number = "100", district = "Bela Vista" };

    public static object Client(string code, Guid[] branchIds, Guid defaultBranchId, bool active = true, bool portalEnabled = true,
        string name = "Cliente Fictício", string? reason = null, string? billingTrigger = null) => new
    {
        code, name, taxId = (string?)null, billingEmail = "cobranca@exemplo.test", billingAddress = Addr(), branchIds, defaultBranchId,
        active, billingTrigger, portalEnabled, reason,
    };

    public static object Entry(Guid id, string label = "Principal", string cep = "01310100", bool active = true) =>
        new { id, label, address = Addr(cep), active };

    public static object Recipient(Guid clientId, Guid addressId, string? externalRef = "REF-1", string name = "Destinatária Fictícia",
        string cep = "01310100", bool active = true) => new
    {
        clientId, name, externalRef, phone = "+5511912345678", email = "dest@exemplo.test", addresses = new[] { Entry(addressId, cep: cep) },
        defaultAddressId = addressId, active,
    };

    public static object Book(Guid addressId, string? externalRef = "REF-1", string name = "Destinatário do Cliente", string cep = "01310100") => new
    {
        name, externalRef, phone = "+5511912345678", email = (string?)null, addresses = new[] { Entry(addressId, cep: cep) },
        defaultAddressId = addressId, active = true,
    };

    public static object Area(Guid branchId, string first, string last, bool active = true, string uf = "SP") =>
        new { branchId, uf, municipality = "São Paulo", firstCep = first, lastCep = last, active };

    public static object Policy(Guid calendarId, DateTimeOffset effectiveAt, string code = "SLA-PADRAO", int minutes = 480, string mode = "business",
        int alert = 120, string[]? pause = null) =>
        new { code, calendarId, minutes, mode, alertMinutes = alert, pauseCodes = pause ?? [], effectiveAt };

    public static object Service(Guid policyId, DateTimeOffset effectiveAt, string code = "EXPRESSO", string name = "Expresso",
        string kind = "both", string maxVolumeKg = "30", string maxShipmentKg = "300", string maxCubicM = "1.5", int maxVolumes = 20,
        bool active = true) => new
    {
        code, name, kind, maxVolumeKg, maxShipmentKg, maxCubicM, maxVolumes, contactRequired = false, proofKinds = new[] { "signature" },
        maxAttempts = 3, slaPolicyId = policyId, effectiveAt, active,
    };

    public static object Calendar(string code, DateTimeOffset effectiveAt, string opens = "08:00", string closes = "18:00",
        DateOnly[]? holidays = null, string name = "Calendário Fictício") => new
    {
        code, name, effectiveAt, reason = "Ajuste fictício de horário", holidays = holidays ?? [],
        weekdays = Enumerable.Range(1, 5).Select(d => new { weekday = d, windows = new[] { new { opensAt = opens, closesAt = closes } } }).ToArray(),
    };

    public static object Volume(int ordinal, string kg = "2.5", string l = "30", string w = "20", string h = "10") =>
        new { ordinal, weightKg = kg, lengthCm = l, widthCm = w, heightCm = h };

    public static async Task<JsonNode> CreateAsync(ApiClient api, string url, object body)
    {
        var res = await api.PutAsync(url, body, createOnly: true);
        return await res.JsonAsync(HttpStatusCode.Created);
    }

    public static string Tag(JsonNode view) => $"\"v{(long)view["version"]!}\"";

    /// <summary>OS (sem MFA) numa variação da fábrica (serviços substituídos).</summary>
    public static async Task<ApiClient> SignInOnAsync(TestEnvironment env, WebApplicationFactory<Program> factory, TenantSeed t, string role,
        bool allBranches = true, Guid[]? branches = null)
    {
        var (_, _, email) = await env.Data.UserAsync(t, role, branches, allBranches);
        var api = Organizacao.OrgTestKit.NewClient(factory);
        await api.SignInAsync(email);
        return api;
    }

    /// <summary>Política e serviço vigentes publicados por um OS; devolve (policyId, serviceId).</summary>
    public static async Task<(Guid Policy, Guid Service)> PublishServiceAsync(ApiClient os, TestEnvironment env, TenantSeed t,
        string code = "EXPRESSO", string kind = "both", string maxVolumeKg = "30")
    {
        var now = env.Clock.GetUtcNow();
        var policyId = Guid.NewGuid();
        await CreateAsync(os, $"/api/v1/admin/politicas-sla/{policyId}", Policy(t.CalendarId, now, code: "SLA-" + code));
        var serviceId = Guid.NewGuid();
        await CreateAsync(os, $"/api/v1/admin/servicos/{serviceId}", Service(policyId, now, code: code, name: "Serviço " + code, kind: kind,
            maxVolumeKg: maxVolumeKg));
        return (policyId, serviceId);
    }
}
