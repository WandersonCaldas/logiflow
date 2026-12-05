using System.Net;
using System.Text.Json.Nodes;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;

namespace LogiFlow.Tests.Integration.Cadastros;

/// <summary>M06 · áreas, serviços versionados e elegibilidade (EP-06-01..09, TE-06-01, TE-06-02).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class ServicosTests(TestEnvironment env)
{
    private static object Check(Guid clientId, Guid branchId, Guid serviceId, object address, object[]? volumes = null, string operation = "delivery") =>
        new { clientId, branchId, address, serviceId, volumes, operation };

    private static object ClientCheck(Guid serviceId, object address, object[]? volumes = null, string operation = "delivery") =>
        new { address, serviceId, volumes, operation };

    private static async Task<JsonNode> EligibilityAsync(ApiClient api, string url, object body) =>
        await (await api.PostAsync(url, body, idempotent: false)).JsonAsync(HttpStatusCode.OK);

    private static readonly object Rio = Addr("20040002", "RJ", "Rio de Janeiro", "3304557");

    /// <summary>TE-06-01: menor faixa vence; empate rejeitado; fora da cobertura com motivo nos dois portais.</summary>
    [Fact]
    public async Task TE_06_01_shortest_range_wins_tie_is_rejected_and_out_of_coverage_in_both_portals()
    {
        var t = await env.Data.TenantAsync();
        var os = await SignedAsync(env, t, "OS", allBranches: true);
        var (_, express) = await PublishServiceAsync(os.Api, env, t, "EXPRESSO");
        var (_, economy) = await PublishServiceAsync(os.Api, env, t, "ECONOMICO", kind: "delivery", maxVolumeKg: "10");

        var general = Guid.NewGuid();
        var specific = Guid.NewGuid();
        await CreateAsync(os.Api, $"/api/v1/admin/areas/{general}", Area(t.BranchA, "01000000", "05999999"));
        await CreateAsync(os.Api, $"/api/v1/admin/areas/{specific}", Area(t.BranchA, "01310000", "01319999"));
        var tie = await os.Api.PutAsync($"/api/v1/admin/areas/{Guid.NewGuid()}", Area(t.BranchA, "01315000", "01324999"), createOnly: true);
        var problem = await tie.JsonAsync(HttpStatusCode.Conflict);
        Assert.Equal(specific.ToString(), (string?)problem["dependencies"]![0]!["id"]);
        // Mesmo intervalo em outra filial é permitido; faixa invertida e CEP inválido → 400.
        await CreateAsync(os.Api, $"/api/v1/admin/areas/{Guid.NewGuid()}", Area(t.BranchB, "01315000", "01324999"));
        await os.Api.PutAsync($"/api/v1/admin/areas/{Guid.NewGuid()}", Area(t.BranchA, "02000000", "01000000"), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        await os.Api.PutAsync($"/api/v1/admin/areas/{Guid.NewGuid()}", Area(t.BranchA, "0100", "01000000"), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        // Busca por CEP devolve as faixas que o contêm.
        Assert.Equal(2, (long)(await os.Api.GetJsonAsync($"/api/v1/admin/areas?q=01310100&branchId={t.BranchA}"))["total"]!);

        var ok = await EligibilityAsync(os.Api, "/api/v1/admin/elegibilidade", Check(t.Client1, t.BranchA, express, Addr(), [Volume(1)]));
        Assert.True((bool)ok["eligible"]!);
        Assert.Equal(specific.ToString(), (string?)ok["areaId"]);
        Assert.Null(ok["code"]);

        // Volume acima do limite do serviço econômico: causa por campo e alternativa compatível.
        var heavy = await EligibilityAsync(os.Api, "/api/v1/admin/elegibilidade",
            Check(t.Client1, t.BranchA, economy, Addr("04000000"), [Volume(1, kg: "20")]));
        Assert.False((bool)heavy["eligible"]!);
        Assert.Equal("REGRA_VIOLADA", (string?)heavy["code"]);
        Assert.Equal(general.ToString(), (string?)heavy["areaId"]);
        Assert.Contains(heavy["fields"]!.AsArray(), f => (string?)f!["field"] == "/volumes/0/weightKg" && (string?)f["code"] == "limite-volume");
        Assert.Equal([express.ToString()], heavy["alternatives"]!.AsArray().Select(a => (string?)a!["id"]));

        // Coleta em serviço só de entrega.
        var pickup = await EligibilityAsync(os.Api, "/api/v1/admin/elegibilidade", Check(t.Client1, t.BranchA, economy, Addr(), operation: "pickup"));
        Assert.Contains(pickup["fields"]!.AsArray(), f => (string?)f!["code"] == "tipo-incompativel");

        // Fora da cobertura (administrativo) e cliente não associado à filial.
        var outside = await EligibilityAsync(os.Api, "/api/v1/admin/elegibilidade", Check(t.Client1, t.BranchA, express, Rio));
        Assert.Equal("FORA_COBERTURA", (string?)outside["code"]);
        Assert.Null(outside["areaId"]);
        var unlinked = await EligibilityAsync(os.Api, "/api/v1/admin/elegibilidade", Check(t.Client2, t.BranchA, express, Addr()));
        Assert.Contains(unlinked["fields"]!.AsArray(), f => (string?)f!["code"] == "sem-vinculo");

        // Portal do cliente: sem área interna; fora da cobertura com o mesmo motivo; sem dica de exceção.
        var ca = await SignedAsync(env, t, "CA", clientId: t.Client1);
        var clientOk = await EligibilityAsync(ca.Api, "/api/v1/cliente/elegibilidade", ClientCheck(express, Addr()));
        Assert.True((bool)clientOk["eligible"]!);
        Assert.Null(clientOk["areaId"]);
        var clientOut = await EligibilityAsync(ca.Api, "/api/v1/cliente/elegibilidade", ClientCheck(express, Rio));
        Assert.Equal("FORA_COBERTURA", (string?)clientOut["code"]);
        Assert.DoesNotContain(clientOut["fields"]!.AsArray(), f => (string?)f!["code"] == "excecao-disponivel");
        // Cliente 2 (filial B) não é atendido pela área geral da filial A.
        var ca2 = await SignedAsync(env, t, "CA", clientId: t.Client2);
        Assert.Equal("FORA_COBERTURA", (string?)(await EligibilityAsync(ca2.Api, "/api/v1/cliente/elegibilidade", ClientCheck(express, Addr("04000000"))))["code"]);
        Assert.True((bool)(await EligibilityAsync(ca2.Api, "/api/v1/cliente/elegibilidade", ClientCheck(express, Addr("01320000"))))["eligible"]!);

        // Catálogo do cliente: só serviços vigentes; filtro de tipo inclui "both".
        var services = await ca.Api.GetJsonAsync("/api/v1/cliente/servicos?kind=pickup");
        Assert.Equal(["EXPRESSO"], services["items"]!.AsArray().Select(s => (string?)s!["code"]));
        await ca.Api.GetAsync("/api/v1/admin/areas").AssertStatusAsync(HttpStatusCode.Forbidden);
    }

    /// <summary>TE-06-02: nova versão altera ensaios futuros; a versão capturada continua consultável com os limites antigos.</summary>
    [Fact]
    public async Task TE_06_02_new_version_changes_future_checks_and_keeps_captured_version()
    {
        var t = await env.Data.TenantAsync();
        var os = await SignedAsync(env, t, "OS", allBranches: true);
        var now = env.Clock.GetUtcNow();
        var policy = Guid.NewGuid();
        await CreateAsync(os.Api, $"/api/v1/admin/politicas-sla/{policy}", Policy(t.CalendarId, now));
        await CreateAsync(os.Api, $"/api/v1/admin/areas/{Guid.NewGuid()}", Area(t.BranchA, "01000000", "05999999"));

        var v1 = Guid.NewGuid();
        var first = await CreateAsync(os.Api, $"/api/v1/admin/servicos/{v1}", Service(policy, now.AddSeconds(-50), code: "PADRAO", maxVolumeKg: "10"));
        Assert.Equal(1, (int)first["revision"]!);
        var body = Check(t.Client1, t.BranchA, v1, Addr(), [Volume(1, kg: "20")]);
        Assert.False((bool)(await EligibilityAsync(os.Api, "/api/v1/admin/elegibilidade", body))["eligible"]!);

        // Retroativa → 400; nova versão vigente agora (limite 25 kg).
        await os.Api.PutAsync($"/api/v1/admin/servicos/{Guid.NewGuid()}", Service(policy, now.AddDays(-1), code: "PADRAO"), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        var v2 = Guid.NewGuid();
        var second = await CreateAsync(os.Api, $"/api/v1/admin/servicos/{v2}", Service(policy, now, code: "PADRAO", maxVolumeKg: "25"));
        Assert.Equal(2, (int)second["revision"]!);
        Assert.Equal("current", (string?)second["status"]);
        Assert.Equal("superseded", (string?)(await os.Api.GetJsonAsync($"/api/v1/admin/servicos/{v1}"))["status"]);
        Assert.True((bool)(await EligibilityAsync(os.Api, "/api/v1/admin/elegibilidade", body))["eligible"]!);

        // Versão substituída é imutável; prevista pode ser ajustada com If-Match.
        await os.Api.PutAsync($"/api/v1/admin/servicos/{v1}", Service(policy, now.AddDays(1), code: "PADRAO"), ifMatch: Tag(first))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");
        var v3 = Guid.NewGuid();
        var scheduled = await CreateAsync(os.Api, $"/api/v1/admin/servicos/{v3}", Service(policy, now.AddDays(10), code: "PADRAO", maxVolumeKg: "5"));
        Assert.Equal("scheduled", (string?)scheduled["status"]);
        await os.Api.PutAsync($"/api/v1/admin/servicos/{v3}", Service(policy, now.AddDays(11), code: "PADRAO", maxVolumeKg: "6"), ifMatch: Tag(scheduled))
            .AssertStatusAsync(HttpStatusCode.OK);
        Assert.True((bool)(await EligibilityAsync(os.Api, "/api/v1/admin/elegibilidade", body))["eligible"]!);

        // Contrato do PK-05/PK-04: versão capturada mantém os limites antigos; resolução no instante respeita a vigência.
        await using var scope = env.Factory.Services.CreateAsyncScope();
        var rc = scope.ServiceProvider.GetRequiredService<LogiFlow.Api.Infrastructure.Security.RequestContext>();
        rc.TenantId = t.TenantId;
        rc.Portal = "system";
        var db = scope.ServiceProvider.GetRequiredService<LogiFlow.Api.Infrastructure.Data.AppDbContext>();
        var catalog = scope.ServiceProvider.GetRequiredService<IServiceCatalog>();
        var (captured, atNow, future, versions) = await LogiFlow.Api.Infrastructure.Data.DbScope.InScopeAsync(db,
            LogiFlow.Api.Infrastructure.Data.ScopeValues.System(t.TenantId), async () => (
                await catalog.FindVersionAsync(v1, default), await catalog.ResolveAsync("PADRAO", now, default),
                await catalog.ResolveAsync("PADRAO", now.AddDays(12), default), await catalog.VersionsAsync("PADRAO", default)));
        Assert.Equal(10m, captured!.MaxVolumeKg);
        Assert.Equal(v2, atNow!.Id);
        Assert.Equal(6m, future!.MaxVolumeKg);
        Assert.Equal([1, 2, 3], versions.Select(v => v.Revision));
    }

    /// <summary>Validação de serviço e capacidades da matriz.</summary>
    [Fact]
    public async Task Service_validation_and_capabilities()
    {
        var t = await env.Data.TenantAsync();
        var os = await SignedAsync(env, t, "OS", allBranches: true);
        var now = env.Clock.GetUtcNow();
        var policy = Guid.NewGuid();
        await CreateAsync(os.Api, $"/api/v1/admin/politicas-sla/{policy}", Policy(t.CalendarId, now));
        await os.Api.PutAsync($"/api/v1/admin/servicos/{Guid.NewGuid()}", Service(policy, now, maxVolumeKg: "50", maxShipmentKg: "40"), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        await os.Api.PutAsync($"/api/v1/admin/servicos/{Guid.NewGuid()}", Service(Guid.NewGuid(), now), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        await os.Api.PutAsync($"/api/v1/admin/servicos/{Guid.NewGuid()}", Service(policy, now, kind: "teleporte"), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);

        var op = await SignedAsync(env, t, "OP", [t.BranchA]);
        await op.Api.GetAsync("/api/v1/admin/servicos").AssertStatusAsync(HttpStatusCode.OK);
        await op.Api.PutAsync($"/api/v1/admin/servicos/{Guid.NewGuid()}", Service(policy, now), createOnly: true).AssertStatusAsync(HttpStatusCode.Forbidden);
        await op.Api.PutAsync($"/api/v1/admin/areas/{Guid.NewGuid()}", Area(t.BranchA, "01000000", "01999999"), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.Forbidden);
        // OS restrito à filial A não publica área na filial B nem a enxerga.
        var osA = await SignedAsync(env, t, "OS", [t.BranchA]);
        await osA.Api.PutAsync($"/api/v1/admin/areas/{Guid.NewGuid()}", Area(t.BranchB, "01000000", "01999999"), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.Forbidden);
        var areaB = Guid.NewGuid();
        await CreateAsync(os.Api, $"/api/v1/admin/areas/{areaB}", Area(t.BranchB, "01000000", "01999999"));
        await osA.Api.GetAsync($"/api/v1/admin/areas/{areaB}").AssertStatusAsync(HttpStatusCode.NotFound);
    }
}
