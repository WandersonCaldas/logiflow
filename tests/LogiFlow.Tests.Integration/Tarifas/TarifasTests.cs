using System.Collections.Concurrent;
using System.Net;
using System.Text.Json.Nodes;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Tarifas;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;

namespace LogiFlow.Tests.Integration.Tarifas;

/// <summary>M07 · tarifas versionadas, simulação e ajustes (EP-07-01..06, TE-07-01, TE-07-02, RN-07-01..03).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class TarifasTests(TestEnvironment env)
{
    // ---------------------------------------------------------------- corpos fictícios

    private static object Band(string from, string? to, string @base, string minimum = "0", string allowance = "0", string rate = "0") =>
        new { fromKg = from, toKg = to, @base, minimum, allowanceKg = allowance, ratePerKg = rate };

    /// <summary>TE-07-01: faixa única, base 12, franquia 2 kg, 2/kg; extra SEGURO 1.</summary>
    private static object[] Te0701Bands(string @base = "12") => [Band("0", null, @base, "0", "2", "2")];

    private static object[] Seguro => [new { code = "SEGURO", label = "Seguro adicional", amount = "1.00" }];

    private static object Tariff(Guid serviceId, DateTimeOffset from, DateTimeOffset? until = null, Guid? branchId = null, Guid? clientId = null,
        Guid? areaId = null, string name = "Tabela fictícia", string factor = "300", object[]? bands = null, object[]? extras = null) => new
    {
        name, serviceId, branchId, clientId, areaId, from, until, volumetricFactor = factor, bands = bands ?? Te0701Bands(),
        extras = extras ?? Seguro,
    };

    private static object QuoteBody(Guid serviceId, Guid clientId, Guid branchId, Guid? areaId = null, string kg = "1.5", string[]? extras = null) => new
    {
        serviceId, clientId, branchId, areaId, volumes = new[] { Volume(1, kg: kg, l: "10", w: "10", h: "100") }, extraCodes = extras ?? ["SEGURO"],
    };

    private static async Task<JsonNode> PublishAsync(ApiClient api, JsonNode draft, string reason = "Aprovação da tabela fictícia")
    {
        var res = await api.PostAsync($"/api/v1/admin/tarifas/{(string)draft["id"]!}/publicar", new { reason }, ifMatch: Tag(draft));
        return await res.JsonAsync(HttpStatusCode.OK);
    }

    private static async Task<JsonNode> DraftAndPublishAsync(ApiClient api, object body)
    {
        var draft = await CreateAsync(api, $"/api/v1/admin/tarifas/{Guid.NewGuid()}", body);
        return await PublishAsync(api, draft);
    }

    /// <summary>Instantes iguais à precisão do PostgreSQL (microssegundos).</summary>
    private static void Close(DateTimeOffset expected, DateTimeOffset actual) =>
        Assert.InRange((actual - expected).Duration(), TimeSpan.Zero, TimeSpan.FromMilliseconds(1));

    private static async Task<JsonNode> QuoteAsync(ApiClient api, object body) =>
        await (await api.PostAsync("/api/v1/admin/cotacoes", body)).JsonAsync(HttpStatusCode.Created);

    // ---------------------------------------------------------------- TE-07-01

    /// <summary>TE-07-01 pela API: 1,5 kg reais, 0,01 m³, fator 300, base 12, 2/kg após 2 kg e adicional 1 → R$ 15,00; expirada não se aplica.</summary>
    [Fact]
    public async Task TE_07_01_quote_totals_15_and_expired_tariff_is_not_applied()
    {
        var t = await env.Data.TenantAsync();
        var os = await SignedAsync(env, t, "OS", allBranches: true);
        var fi = await SignedAsync(env, t, "FI", allBranches: true);
        var (_, service) = await PublishServiceAsync(os.Api, env, t, "EXPRESSO");
        var now = env.Clock.GetUtcNow();

        var draft = await CreateAsync(fi.Api, $"/api/v1/admin/tarifas/{Guid.NewGuid()}", Tariff(service, now));
        Assert.Equal("draft", (string?)draft["status"]);
        Assert.Equal("draft", (string?)draft["situation"]);
        Assert.Equal(1, (int)draft["revision"]!);
        Assert.Equal("EXPRESSO", (string?)draft["serviceCode"]);
        // Rascunho não se aplica.
        await os.Api.PostAsync("/api/v1/admin/cotacoes", QuoteBody(service, t.Client1, t.BranchA)).AssertStatusAsync((HttpStatusCode)422, "TARIFA_AUSENTE");

        var published = await PublishAsync(fi.Api, draft);
        Assert.Equal("published", (string?)published["status"]);
        Assert.Equal("current", (string?)published["situation"]);

        var quote = await QuoteAsync(os.Api, QuoteBody(service, t.Client1, t.BranchA));
        Assert.Equal("15.00", (string?)quote["total"]);
        Assert.Equal("1.5", (string?)quote["actualKg"]);
        Assert.Equal("3", (string?)quote["billableKg"]);
        Assert.Equal("0.01", (string?)quote["cubicM"]);
        Assert.Equal("3", (string?)quote["volumetricKg"]);
        Assert.Equal((string?)draft["id"], (string?)quote["tariffId"]);
        Assert.Equal(0, (int)quote["band"]!["index"]!);
        Assert.Equal(["base", "excess", "extra"], quote["parts"]!.AsArray().Select(p => (string?)p!["kind"]));
        Assert.Equal(["12.00", "2.00", "1.00"], quote["parts"]!.AsArray().Select(p => (string?)p!["amount"]));
        Close(now + PricingService.QuoteTtl, DateTimeOffset.Parse((string)quote["expiresAt"]!));
        Assert.Equal(["SEGURO"], quote["availableExtras"]!.AsArray().Select(e => (string?)e!["code"]));
        // Extra inexistente → 422 com campo.
        var unknown = await (await os.Api.PostAsync("/api/v1/admin/cotacoes", QuoteBody(service, t.Client1, t.BranchA, extras: ["GELO"])))
            .JsonAsync((HttpStatusCode)422);
        Assert.Equal("/extraCodes/0", (string?)unknown["errors"]![0]!["field"]);

        // Versão publicada que já expirou (preparada direto no banco: o relógio do teste não avança) não se aplica.
        var (_, economy) = await PublishServiceAsync(os.Api, env, t, "ECONOMICO");
        var expiredId = Guid.NewGuid();
        await env.Data.ExecuteAsync(async db =>
        {
            db.Tariffs.Add(new LogiFlow.Api.Modules.Tarifas.Tariff
            {
                Id = expiredId, TenantId = t.TenantId, Name = "Expirada", ServiceId = economy, ServiceCode = "ECONOMICO", From = now.AddDays(-2),
                Until = now.AddDays(-1), VolumetricFactor = 300m, BandsJson = "[{\"fromKg\":0,\"toKg\":null,\"base\":12,\"minimum\":0,\"allowanceKg\":2,\"ratePerKg\":2}]",
                ExtrasJson = "[]", Revision = 1, Status = "published", PublishedAt = now.AddDays(-2), PublishReason = "Fictícia",
            });
            await Task.CompletedTask;
        });
        Assert.Equal("expired", (string?)(await fi.Api.GetJsonAsync($"/api/v1/admin/tarifas/{expiredId}"))["situation"]);
        await os.Api.PostAsync("/api/v1/admin/cotacoes", QuoteBody(economy, t.Client1, t.BranchA, extras: [])).AssertStatusAsync((HttpStatusCode)422, "TARIFA_AUSENTE");
        var expiredList = await fi.Api.GetJsonAsync("/api/v1/admin/tarifas?status=expired");
        Assert.Equal([expiredId.ToString()], expiredList["items"]!.AsArray().Select(i => (string?)i!["id"]));
    }

    // ---------------------------------------------------------------- RN-07-01

    /// <summary>Prioridade cliente → filial → área; sobreposição vetada; anterior aberta encerrada; publicada imutável; validações.</summary>
    [Fact]
    public async Task RN_07_01_priority_overlap_and_immutability()
    {
        var t = await env.Data.TenantAsync();
        var os = await SignedAsync(env, t, "OS", allBranches: true);
        var fi = await SignedAsync(env, t, "FI", allBranches: true);
        var (_, service) = await PublishServiceAsync(os.Api, env, t, "EXPRESSO");
        var areaA = Guid.NewGuid();
        await CreateAsync(os.Api, $"/api/v1/admin/areas/{areaA}", Area(t.BranchA, "01000000", "05999999"));
        var areaB = Guid.NewGuid();
        await CreateAsync(os.Api, $"/api/v1/admin/areas/{areaB}", Area(t.BranchB, "01000000", "05999999"));
        var now = env.Clock.GetUtcNow();

        await DraftAndPublishAsync(fi.Api, Tariff(service, now, name: "Geral", bands: Te0701Bands("12")));
        var branchTariff = await DraftAndPublishAsync(fi.Api, Tariff(service, now, branchId: t.BranchA, name: "Filial A", bands: Te0701Bands("20")));
        await DraftAndPublishAsync(fi.Api, Tariff(service, now, branchId: t.BranchA, areaId: areaA, name: "Área A", bands: Te0701Bands("25")));
        await DraftAndPublishAsync(fi.Api, Tariff(service, now, clientId: t.Client2, name: "Cliente 2", bands: Te0701Bands("30")));

        // TE base 12 → 15; logo base X → X + 3.
        Assert.Equal("28.00", (string?)(await QuoteAsync(os.Api, QuoteBody(service, t.Client1, t.BranchA, areaA)))["total"]);
        Assert.Equal("23.00", (string?)(await QuoteAsync(os.Api, QuoteBody(service, t.Client1, t.BranchA)))["total"]);
        Assert.Equal("33.00", (string?)(await QuoteAsync(os.Api, QuoteBody(service, t.Client2, t.BranchB, areaB)))["total"]);
        // Cliente não associado à filial → 422.
        await os.Api.PostAsync("/api/v1/admin/cotacoes", QuoteBody(service, t.Client2, t.BranchA)).AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        // Área de outra filial → 400.
        await os.Api.PostAsync("/api/v1/admin/cotacoes", QuoteBody(service, t.Client1, t.BranchA, areaB)).AssertStatusAsync(HttpStatusCode.BadRequest);

        // Nova versão na mesma chave a partir de amanhã: a anterior (aberta) é encerrada no início da nova.
        var tomorrow = now.AddDays(1);
        var v2 = await DraftAndPublishAsync(fi.Api, Tariff(service, tomorrow, branchId: t.BranchA, name: "Filial A v2", bands: Te0701Bands("21")));
        Assert.Equal(2, (int)v2["revision"]!);
        Assert.Equal("scheduled", (string?)v2["situation"]);
        var closed = await fi.Api.GetJsonAsync($"/api/v1/admin/tarifas/{(string)branchTariff["id"]!}");
        Close(tomorrow, DateTimeOffset.Parse((string)closed["until"]!));
        Assert.Equal("current", (string?)closed["situation"]);
        Assert.Equal("23.00", (string?)(await QuoteAsync(os.Api, QuoteBody(service, t.Client1, t.BranchA)))["total"]);

        // Sobreposição com versão publicada limitada → 409 com a versão em conflito.
        var overlapping = await CreateAsync(fi.Api, $"/api/v1/admin/tarifas/{Guid.NewGuid()}",
            Tariff(service, now.AddHours(2), now.AddHours(3), branchId: t.BranchA, name: "Sobreposta"));
        var conflict = await (await fi.Api.PostAsync($"/api/v1/admin/tarifas/{(string)overlapping["id"]!}/publicar", new { reason = "Teste de sobreposição" },
            ifMatch: Tag(overlapping))).JsonAsync(HttpStatusCode.Conflict);
        Assert.Equal("DEPENDENCIA_ATIVA", (string?)conflict["code"]);
        Assert.Equal((string?)branchTariff["id"], (string?)conflict["dependencies"]![0]!["id"]);

        // Publicada é imutável; publicar de novo é estado inválido.
        await fi.Api.PutAsync($"/api/v1/admin/tarifas/{(string)v2["id"]!}", Tariff(service, tomorrow, branchId: t.BranchA), ifMatch: Tag(v2))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");
        await fi.Api.PostAsync($"/api/v1/admin/tarifas/{(string)v2["id"]!}/publicar", new { reason = "De novo" }, ifMatch: Tag(v2))
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");

        // Rascunho retroativo não publica; faixas conflitantes e área sem filial → 400.
        var retro = await CreateAsync(fi.Api, $"/api/v1/admin/tarifas/{Guid.NewGuid()}", Tariff(service, now.AddHours(-1), clientId: t.Client1));
        await fi.Api.PostAsync($"/api/v1/admin/tarifas/{(string)retro["id"]!}/publicar", new { reason = "Retroativa" }, ifMatch: Tag(retro))
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        var gap = await (await fi.Api.PutAsync($"/api/v1/admin/tarifas/{Guid.NewGuid()}",
            Tariff(service, now, bands: [Band("0", "5", "10"), Band("6", null, "20")]), createOnly: true)).JsonAsync(HttpStatusCode.BadRequest);
        Assert.Contains(gap["errors"]!.AsArray(), e => (string?)e!["field"] == "/bands/1/fromKg");
        await fi.Api.PutAsync($"/api/v1/admin/tarifas/{Guid.NewGuid()}", Tariff(service, now, areaId: areaA), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        await fi.Api.PutAsync($"/api/v1/admin/tarifas/{Guid.NewGuid()}", Tariff(service, now, branchId: t.BranchB, areaId: areaA), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        await fi.Api.PutAsync($"/api/v1/admin/tarifas/{Guid.NewGuid()}",
            Tariff(service, now, extras: [new { code = "X", label = "X", amount = "1" }, new { code = "x", label = "Y", amount = "2" }]), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);

        // Rascunho editável com If-Match; versão desatualizada → 412.
        var edited = await (await fi.Api.PutAsync($"/api/v1/admin/tarifas/{(string)retro["id"]!}",
            Tariff(service, now.AddHours(1), clientId: t.Client1, name: "Cliente 1 ajustada"), ifMatch: Tag(retro))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("Cliente 1 ajustada", (string?)edited["name"]);
        await fi.Api.PutAsync($"/api/v1/admin/tarifas/{(string)retro["id"]!}", Tariff(service, now.AddHours(1), clientId: t.Client1), ifMatch: Tag(retro))
            .AssertStatusAsync(HttpStatusCode.PreconditionFailed);
        await fi.Api.PostAsync($"/api/v1/admin/tarifas/{(string)edited["id"]!}/publicar", new { reason = "Sem versão" })
            .AssertStatusAsync(HttpStatusCode.PreconditionRequired);

        // Filtros da lista: serviço, filial, cliente e situação.
        var byBranch = await fi.Api.GetJsonAsync($"/api/v1/admin/tarifas?branchId={t.BranchA}&serviceId={service}&sort=revision");
        Assert.Equal(4, (long)byBranch["total"]!); // filial A v1, área A, v2 e a sobreposta (rascunho)
        Assert.Equal(1, (long)(await fi.Api.GetJsonAsync($"/api/v1/admin/tarifas?clientId={t.Client1}"))["total"]!);
        Assert.Equal(1, (long)(await fi.Api.GetJsonAsync("/api/v1/admin/tarifas?status=scheduled"))["total"]!);
        await fi.Api.GetAsync("/api/v1/admin/tarifas?status=vigente").AssertStatusAsync(HttpStatusCode.BadRequest);

        // Trilha: publicação com motivo e encerramento automático.
        await using var db = env.MigratorDb();
        var actions = await db.Audit.Where(a => a.TenantId == t.TenantId && a.ResourceType == "tariff").Select(a => new { a.Action, a.Reason, a.ActorId })
            .ToListAsync();
        Assert.Contains(actions, a => a.Action == "tarifas.tariff.publish" && a.Reason == "Aprovação da tabela fictícia" && a.ActorId == fi.Membership);
        Assert.Contains(actions, a => a.Action == "tarifas.tariff.close");
        Assert.Contains(actions, a => a.Action == "tarifas.tariff.update");
    }

    // ---------------------------------------------------------------- autorização e isolamento

    [Fact]
    public async Task Capabilities_branch_scope_and_tenant_isolation()
    {
        var t = await env.Data.TenantAsync();
        var os = await SignedAsync(env, t, "OS", allBranches: true);
        var fi = await SignedAsync(env, t, "FI", allBranches: true);
        var (_, service) = await PublishServiceAsync(os.Api, env, t, "EXPRESSO");
        var now = env.Clock.GetUtcNow();
        var general = await DraftAndPublishAsync(fi.Api, Tariff(service, now, name: "Geral"));
        var tariffB = await DraftAndPublishAsync(fi.Api, Tariff(service, now, branchId: t.BranchB, name: "Filial B"));

        // OP: cota na própria filial; não lê nem edita tabelas; filial fora do alcance → 403.
        var op = await SignedAsync(env, t, "OP", [t.BranchA]);
        Assert.Equal("15.00", (string?)(await QuoteAsync(op.Api, QuoteBody(service, t.Client1, t.BranchA)))["total"]);
        await op.Api.PostAsync("/api/v1/admin/cotacoes", QuoteBody(service, t.Client2, t.BranchB)).AssertStatusAsync(HttpStatusCode.Forbidden);
        await op.Api.GetAsync("/api/v1/admin/tarifas").AssertStatusAsync(HttpStatusCode.Forbidden);
        await op.Api.PutAsync($"/api/v1/admin/tarifas/{Guid.NewGuid()}", Tariff(service, now), createOnly: true).AssertStatusAsync(HttpStatusCode.Forbidden);
        // Cotação sem Idempotency-Key → 428.
        await op.Api.PostAsync("/api/v1/admin/cotacoes", QuoteBody(service, t.Client1, t.BranchA), idempotent: false)
            .AssertStatusAsync(HttpStatusCode.PreconditionRequired);

        // OS e AU leem, não editam nem publicam.
        await os.Api.GetAsync("/api/v1/admin/tarifas").AssertStatusAsync(HttpStatusCode.OK);
        await os.Api.PutAsync($"/api/v1/admin/tarifas/{Guid.NewGuid()}", Tariff(service, now), createOnly: true).AssertStatusAsync(HttpStatusCode.Forbidden);
        var au = await SignedAsync(env, t, "AU", allBranches: true);
        await au.Api.GetAsync($"/api/v1/admin/tarifas/{(string)general["id"]!}").AssertStatusAsync(HttpStatusCode.OK);
        await au.Api.PostAsync("/api/v1/admin/cotacoes", QuoteBody(service, t.Client1, t.BranchA)).AssertStatusAsync(HttpStatusCode.Forbidden);
        var draft = await CreateAsync(fi.Api, $"/api/v1/admin/tarifas/{Guid.NewGuid()}", Tariff(service, now.AddDays(3), clientId: t.Client1));
        await os.Api.PostAsync($"/api/v1/admin/tarifas/{(string)draft["id"]!}/publicar", new { reason = "Sem permissão" }, ifMatch: Tag(draft))
            .AssertStatusAsync(HttpStatusCode.Forbidden);

        // FI restrito à filial A: vê geral e filial A; filial B → 404; não cria geral nem na filial B.
        var fiA = await SignedAsync(env, t, "FI", [t.BranchA]);
        var visible = await fiA.Api.GetJsonAsync("/api/v1/admin/tarifas");
        Assert.DoesNotContain(visible["items"]!.AsArray(), i => (string?)i!["id"] == (string?)tariffB["id"]);
        Assert.Contains(visible["items"]!.AsArray(), i => (string?)i!["id"] == (string?)general["id"]);
        await fiA.Api.GetAsync($"/api/v1/admin/tarifas/{(string)tariffB["id"]!}").AssertStatusAsync(HttpStatusCode.NotFound);
        await fiA.Api.PutAsync($"/api/v1/admin/tarifas/{Guid.NewGuid()}", Tariff(service, now), createOnly: true).AssertStatusAsync(HttpStatusCode.Forbidden);
        await fiA.Api.PutAsync($"/api/v1/admin/tarifas/{Guid.NewGuid()}", Tariff(service, now, branchId: t.BranchB), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.Forbidden);
        await fiA.Api.PostAsync($"/api/v1/admin/tarifas/{(string)draft["id"]!}/publicar", new { reason = "Geral fora do alcance" }, ifMatch: Tag(draft))
            .AssertStatusAsync(HttpStatusCode.Forbidden);
        await CreateAsync(fiA.Api, $"/api/v1/admin/tarifas/{Guid.NewGuid()}", Tariff(service, now.AddDays(1), branchId: t.BranchA));

        // Portal do cliente não alcança o M07; outra empresa → 404 e lista vazia.
        var ca = await SignedAsync(env, t, "CA", clientId: t.Client1);
        await ca.Api.GetAsync("/api/v1/admin/tarifas").AssertStatusAsync(HttpStatusCode.Forbidden);
        var other = await env.Data.TenantAsync();
        var fiOther = await SignedAsync(env, other, "FI", allBranches: true);
        await fiOther.Api.GetAsync($"/api/v1/admin/tarifas/{(string)general["id"]!}").AssertStatusAsync(HttpStatusCode.NotFound);
        Assert.Equal(0, (long)(await fiOther.Api.GetJsonAsync("/api/v1/admin/tarifas"))["total"]!);
        await fiOther.Api.PutAsync($"/api/v1/admin/tarifas/{Guid.NewGuid()}", Tariff(service, now), createOnly: true).AssertStatusAsync(HttpStatusCode.BadRequest);

        // RLS no SQL: papel runtime de outra empresa e portal cliente não leem tarifas.
        await using var ds = env.RuntimeSource();
        await using var conn = await ds.OpenConnectionAsync();
        foreach (var (tenant, portal) in new[] { (other.TenantId, "admin"), (t.TenantId, "client") })
        {
            await using var tx = await conn.BeginTransactionAsync();
            await using (var set = new Npgsql.NpgsqlCommand("SELECT set_config('app.tenant_id', $1, true), set_config('app.portal', $2, true), " +
                                                            "set_config('app.all_branches', '1', true), set_config('app.client_id', $3, true)", conn, tx))
            {
                set.Parameters.AddWithValue(tenant.ToString());
                set.Parameters.AddWithValue(portal);
                set.Parameters.AddWithValue(t.Client1.ToString());
                await set.ExecuteNonQueryAsync();
            }
            await using var count = new Npgsql.NpgsqlCommand("SELECT count(*) FROM billing.tariff", conn, tx);
            Assert.Equal(0L, (long)(await count.ExecuteScalarAsync())!);
        }
    }

    // ---------------------------------------------------------------- TE-07-02 e EP-07-06

    /// <summary>Encomendas fictícias do PK-04 (probe substituído no teste).</summary>
    public sealed class FakeShipments : IShipmentPricingProbe
    {
        public ConcurrentDictionary<Guid, PricedShipment> Items { get; } = new();

        public Task<PricedShipment?> FindAsync(Guid shipmentId, CancellationToken ct) =>
            Task.FromResult(Items.TryGetValue(shipmentId, out var s) ? s : null);
    }

    private (WebApplicationFactory<Program> Factory, FakeShipments Shipments) WithShipments()
    {
        var fake = new FakeShipments();
        var f = env.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IShipmentPricingProbe>(fake)));
        return (f, fake);
    }

    private static async Task<T> InSystemAsync<T>(WebApplicationFactory<Program> f, Guid tenant, Func<IPricingService, Task<T>> work,
        string[]? permissions = null)
    {
        await using var scope = f.Services.CreateAsyncScope();
        var rc = scope.ServiceProvider.GetRequiredService<RequestContext>();
        rc.TenantId = tenant;
        rc.Portal = "system";
        rc.AllBranches = true;
        if (permissions is not null) rc.Permissions = permissions.ToHashSet();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var pricing = scope.ServiceProvider.GetRequiredService<IPricingService>();
        return await db.InScopeAsync(ScopeValues.System(tenant), () => work(pricing));
    }

    private static PricingRequest Pricing(Guid service, TenantSeed t, string kg = "1.5") =>
        new(service, t.Client1, t.BranchA, null,
            new PriceInput([new CargoVolume(decimal.Parse(kg, System.Globalization.CultureInfo.InvariantCulture), 10m, 10m, 100m)], ["SEGURO"]));

    /// <summary>
    /// TE-07-02: alterar a tabela após o aceite conserva R$ 15,00; ajuste de R$ 2,00 gera item separado com ator e motivo;
    /// repetição idempotente não duplica o encargo. Inclui divergência de cotação (409) e preço explícito (D07).
    /// </summary>
    [Fact]
    public async Task TE_07_02_snapshot_survives_tariff_change_and_adjustment_is_separate_and_idempotent()
    {
        var t = await env.Data.TenantAsync();
        var (factory, shipments) = WithShipments();
        var os = await SignInOnAsync(env, factory, t, "OS");
        var fi = await SignedAsync(env, t, "FI", allBranches: true);
        var (_, service) = await PublishServiceAsync(os, env, t, "EXPRESSO");
        var now = env.Clock.GetUtcNow();
        var v1 = await DraftAndPublishAsync(fi.Api, Tariff(service, now));
        var quote = await QuoteAsync(os, QuoteBody(service, t.Client1, t.BranchA));

        var shipment = new PricedShipment(Guid.NewGuid(), 3, t.BranchA, t.Client1, Invoiced: false);
        shipments.Items[shipment.Id] = shipment;
        var snap = await InSystemAsync(factory, t.TenantId, p => p.CaptureAsync(
            new PriceCaptureRequest(shipment.Id, Pricing(service, t), now, QuoteId: Guid.Parse((string)quote["id"]!)), default));
        Assert.Equal("15.00", snap.Total);
        Assert.Equal(Guid.Parse((string)v1["id"]!), snap.TariffId);
        Assert.Equal(1, snap.TariffRevision);

        // Após o aceite, a tabela muda para o cliente (versão mais específica, base 50, vigente já): o snapshot é preservado.
        await DraftAndPublishAsync(fi.Api, Tariff(service, now, clientId: t.Client1, name: "Cliente 1", bands: Te0701Bands("50")));
        Assert.Equal("53.00", (string?)(await QuoteAsync(os, QuoteBody(service, t.Client1, t.BranchA)))["total"]);
        var again = await InSystemAsync(factory, t.TenantId, p => p.CaptureAsync(
            new PriceCaptureRequest(shipment.Id, Pricing(service, t, kg: "9"), env.Clock.GetUtcNow()), default));
        Assert.Equal(snap.Id, again.Id);
        Assert.Equal("15.00", again.Total);

        // Cotação antiga para nova encomenda: diverge do vigente → 409 com a composição atual.
        var divergence = await Assert.ThrowsAsync<PriceDivergenceException>(() => InSystemAsync(factory, t.TenantId, p => p.CaptureAsync(
            new PriceCaptureRequest(Guid.NewGuid(), Pricing(service, t), env.Clock.GetUtcNow(), QuoteId: Guid.Parse((string)quote["id"]!)), default)));
        Assert.Equal("53.00", divergence.Current.Total);

        // EP-07-06: ajuste de R$ 2,00 com If-Match da encomenda e Idempotency-Key.
        var url = $"/api/v1/admin/encomendas/{shipment.Id}/ajustes-de-preco";
        var body = new { delta = "2.00", reason = "Reentrega fictícia autorizada" };
        var key = Guid.NewGuid();
        var charge = await (await os.PostAsync(url, body, key: key, ifMatch: "\"v3\"")).JsonAsync(HttpStatusCode.Created);
        Assert.Equal("2.00", (string?)charge["amount"]);
        Assert.Equal("adjustment", (string?)charge["kind"]);
        Assert.Equal("pending", (string?)charge["status"]);
        Assert.Equal(snap.Id.ToString(), (string?)charge["sourceId"]);
        Assert.Equal("Reentrega fictícia autorizada", (string?)charge["reason"]);
        var replay = await (await os.PostAsync(url, body, key: key, ifMatch: "\"v3\"")).JsonAsync(HttpStatusCode.Created);
        Assert.Equal((string?)charge["id"], (string?)replay["id"]);
        await os.PostAsync(url, new { delta = "3.00", reason = "Outro conteúdo, mesma chave" }, key: key, ifMatch: "\"v3\"")
            .AssertStatusAsync(HttpStatusCode.Conflict, "CHAVE_REUTILIZADA");
        var price = await os.GetJsonAsync($"/api/v1/admin/encomendas/{shipment.Id}/preco");
        Assert.Equal("15.00", (string?)price["snapshot"]!["total"]);
        Assert.Equal("17.00", (string?)price["currentTotal"]);
        Assert.Single(price["adjustments"]!.AsArray());

        await using (var db = env.MigratorDb())
        {
            Assert.Equal(1, await db.PriceAdjustments.CountAsync(a => a.TenantId == t.TenantId && a.ShipmentId == shipment.Id));
            Assert.Equal(15.00m, (await db.QuoteSnapshots.SingleAsync(s => s.TenantId == t.TenantId && s.ShipmentId == shipment.Id)).Total);
            var entry = await db.Audit.SingleAsync(a => a.TenantId == t.TenantId && a.Action == "tarifas.adjust");
            Assert.Equal("Reentrega fictícia autorizada", entry.Reason);
            Assert.NotNull(entry.ActorId);
            Assert.Equal(t.BranchA, entry.BranchId);
        }

        // Precondições e regras: sem If-Match → 428; desatualizado → 412; total negativo → 422; motivo curto → 400.
        await os.PostAsync(url, body).AssertStatusAsync(HttpStatusCode.PreconditionRequired);
        await os.PostAsync(url, body, ifMatch: "\"v2\"").AssertStatusAsync(HttpStatusCode.PreconditionFailed);
        await os.PostAsync(url, new { delta = "-17.01", reason = "Desconto acima do preço" }, ifMatch: "\"v3\"")
            .AssertStatusAsync((HttpStatusCode)422, "REGRA_VIOLADA");
        await os.PostAsync(url, new { delta = "1.00", reason = "ok" }, ifMatch: "\"v3\"").AssertStatusAsync(HttpStatusCode.BadRequest);
        await os.PostAsync(url, new { delta = "0", reason = "Valor zero não é ajuste" }, ifMatch: "\"v3\"").AssertStatusAsync(HttpStatusCode.BadRequest);

        // Encomenda faturada: destino do PK-10 indisponível → 409. Desconhecida → 404 (também no ramo fechado padrão).
        var invoiced = shipment with { Id = Guid.NewGuid(), Invoiced = true };
        shipments.Items[invoiced.Id] = invoiced;
        await InSystemAsync(factory, t.TenantId, p => p.CaptureAsync(new PriceCaptureRequest(invoiced.Id, Pricing(service, t), env.Clock.GetUtcNow()), default));
        await os.PostAsync($"/api/v1/admin/encomendas/{invoiced.Id}/ajustes-de-preco", body, ifMatch: "\"v3\"")
            .AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");
        await os.PostAsync($"/api/v1/admin/encomendas/{Guid.NewGuid()}/ajustes-de-preco", body, ifMatch: "\"v1\"")
            .AssertStatusAsync(HttpStatusCode.NotFound);
        var osMain = await SignedAsync(env, t, "OS", allBranches: true);
        await osMain.Api.PostAsync(url, body, ifMatch: "\"v3\"").AssertStatusAsync(HttpStatusCode.NotFound);
        // Fora do alcance de filial → 404; sem capacidade → 403.
        var osB = await SignInOnAsync(env, factory, t, "OS", allBranches: false, branches: [t.BranchB]);
        await osB.PostAsync(url, body, ifMatch: "\"v3\"").AssertStatusAsync(HttpStatusCode.NotFound);
        var op = await SignInOnAsync(env, factory, t, "OP", allBranches: false, branches: [t.BranchA]);
        await op.PostAsync(url, body, ifMatch: "\"v3\"").AssertStatusAsync(HttpStatusCode.Forbidden);

        // Sem tarifa vigente → 422; preço explícito exige supervisor (aceite + ajuste) e motivo.
        var (_, noTariff) = await PublishServiceAsync(os, env, t, "SEM-TARIFA");
        var bare = Guid.NewGuid();
        var missing = await Assert.ThrowsAsync<LogiFlow.Api.Infrastructure.Http.ProblemException>(() => InSystemAsync(factory, t.TenantId,
            p => p.CaptureAsync(new PriceCaptureRequest(bare, Pricing(noTariff, t), env.Clock.GetUtcNow()), default)));
        Assert.Equal("TARIFA_AUSENTE", missing.Code);
        var explicitPrice = new ExplicitPrice(42.5m, "Cliente estratégico, preço negociado fictício");
        var denied = await Assert.ThrowsAsync<LogiFlow.Api.Infrastructure.Http.ProblemException>(() => InSystemAsync(factory, t.TenantId,
            p => p.CaptureAsync(new PriceCaptureRequest(bare, Pricing(noTariff, t), env.Clock.GetUtcNow(), Explicit: explicitPrice), default),
            ["encomendas.accept"]));
        Assert.Equal(403, denied.Status);
        var explicitSnap = await InSystemAsync(factory, t.TenantId,
            p => p.CaptureAsync(new PriceCaptureRequest(bare, Pricing(noTariff, t), env.Clock.GetUtcNow(), Explicit: explicitPrice), default),
            ["encomendas.accept", "tarifas.adjust"]);
        Assert.Equal("42.50", explicitSnap.Total);
        Assert.Null(explicitSnap.TariffId);
        Assert.Equal("explicit", explicitSnap.Parts.Single().Kind);
    }

    /// <summary>Retenção: cotações vencidas além do prazo são apagadas pela política tarifas.cotacao.</summary>
    [Fact]
    public async Task Expired_quotes_are_purged_by_retention_policy()
    {
        var t = await env.Data.TenantAsync();
        var os = await SignedAsync(env, t, "OS", allBranches: true);
        var fi = await SignedAsync(env, t, "FI", allBranches: true);
        var (_, service) = await PublishServiceAsync(os.Api, env, t, "EXPRESSO");
        await DraftAndPublishAsync(fi.Api, Tariff(service, env.Clock.GetUtcNow()));
        var quote = await QuoteAsync(os.Api, QuoteBody(service, t.Client1, t.BranchA));
        var policy = new QuoteRetention();
        await using var db = env.MigratorDb();
        var expires = DateTimeOffset.Parse((string)quote["expiresAt"]!);
        Assert.Empty(await policy.DueAsync(db, t.TenantId, expires, expires, 10, default));
        var due = await policy.DueAsync(db, t.TenantId, expires.AddDays(1), expires.AddMinutes(1), 10, default);
        var candidate = Assert.Single(due);
        Assert.Equal(t.Client1, candidate.ClientId);
        await policy.PurgeAsync(db, t.TenantId, candidate, default);
        Assert.False(await db.Quotes.AnyAsync(q => q.TenantId == t.TenantId));
    }
}
