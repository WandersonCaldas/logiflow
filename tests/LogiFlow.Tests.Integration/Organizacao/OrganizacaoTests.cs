using System.Net;
using System.Text.Json.Nodes;
using LogiFlow.Api.Modules.Organizacao;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Organizacao.OrgTestKit;

namespace LogiFlow.Tests.Integration.Organizacao;

/// <summary>M03 · EP-03-01..07, TE-03-01/02, NT-01, NT-02 e auditoria.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class OrganizacaoTests(TestEnvironment env)
{
    private static IEnumerable<string> Ids(JsonNode page) => page["items"]!.AsArray().Select(i => (string)i!["id"]!);

    /// <summary>EP-03-01: empresa do contexto; capacidade conforme matriz (OP e portal do cliente sem acesso).</summary>
    [Fact]
    public async Task Tenant_endpoint_returns_own_company_and_enforces_capability_and_portal()
    {
        var t = await env.Data.TenantAsync();
        using var os = await SignInAsync(env, t, "OS", allBranches: true);
        var view = await os.GetJsonAsync("/api/v1/admin/empresa");
        Assert.Equal(t.TenantId.ToString(), (string?)view["id"]);
        Assert.Equal(t.Slug, (string?)view["slug"]);
        Assert.True((bool)view["active"]!);
        Assert.Equal("pt-BR", (string?)view["locale"]);

        using var op = await SignInAsync(env, t, "OP", [t.BranchA]);
        var denied = await op.GetAsync("/api/v1/admin/empresa");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal("SEM_PERMISSAO", (string?)(await JsonAsync(denied))["code"]);

        using var ca = await SignInAsync(env, t, "CA", clientId: t.Client1);
        Assert.Equal(HttpStatusCode.Forbidden, (await ca.GetAsync("/api/v1/admin/filiais")).StatusCode);
    }

    /// <summary>NT-01 + TE-03-01: tenants A/B com a mesma sigla de filial coexistem; listas, totais, detalhe e escrita isolados.</summary>
    [Fact]
    public async Task Tenants_are_isolated_in_lists_totals_detail_and_writes()
    {
        var a = await env.Data.TenantAsync();
        var b = await env.Data.TenantAsync();
        using var api = await SignInWithTotpAsync(env, a, "TA", allBranches: true);

        var branches = await api.GetJsonAsync("/api/v1/admin/filiais");
        Assert.Equal(2, (long)branches["total"]!);
        Assert.Equal(new[] { a.BranchA, a.BranchB }.Select(x => x.ToString()).Order(), Ids(branches).Order());
        Assert.Contains(branches["items"]!.AsArray(), i => (string?)i!["code"] == "CTR"); // mesma sigla em B

        var depots = await api.GetJsonAsync("/api/v1/admin/depositos?pageSize=100");
        Assert.Equal(2, (long)depots["total"]!);
        Assert.DoesNotContain(b.DepotA.ToString(), Ids(depots));

        // Filtro com ID de terceiro: vazio, sem erro.
        var foreign = await api.GetJsonAsync($"/api/v1/admin/depositos?branchId={b.BranchA}");
        Assert.Equal(0, (long)foreign["total"]!);

        // Detalhe e escrita cruzados: mesmo 404 de ausência.
        var detail = await api.GetAsync($"/api/v1/admin/filiais/{b.BranchA}");
        Assert.Equal(HttpStatusCode.NotFound, detail.StatusCode);
        var missing = await api.GetAsync($"/api/v1/admin/filiais/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        var (p1, p2) = (await JsonAsync(detail), await JsonAsync(missing));
        Assert.Equal((string?)p2["code"], (string?)p1["code"]);
        Assert.Equal((string?)p2["detail"], (string?)p1["detail"]);
        Assert.Equal(HttpStatusCode.NotFound, (await api.GetAsync($"/api/v1/admin/depositos/{b.DepotA}")).StatusCode);

        var edit = await api.PutAsync($"/api/v1/admin/filiais/{b.BranchA}", Branch("INV", a.CalendarId), ifMatch: "\"v1\"");
        Assert.Equal(HttpStatusCode.NotFound, edit.StatusCode); // TE-03-02
        var editDepot = await api.PutAsync($"/api/v1/admin/depositos/{b.DepotA}", Depot(a.BranchA, "INV"), ifMatch: "\"v1\"");
        Assert.Equal(HttpStatusCode.NotFound, editDepot.StatusCode);

        // Criar com ID já usado em outro tenant: não revela a existência e não altera o registro alheio.
        var hijack = await api.PutAsync($"/api/v1/admin/filiais/{b.BranchB}", Branch("NOVA", a.CalendarId), createOnly: true);
        Assert.Equal(HttpStatusCode.NotFound, hijack.StatusCode);
        // Depósito apontando para filial de outro tenant.
        var crossDepot = await api.PutAsync($"/api/v1/admin/depositos/{Guid.NewGuid()}", Depot(b.BranchA, "X1"), createOnly: true);
        Assert.Equal(HttpStatusCode.BadRequest, crossDepot.StatusCode);
        // Calendário de outro tenant.
        var crossCal = await api.PutAsync($"/api/v1/admin/filiais/{Guid.NewGuid()}", Branch("CAL", b.CalendarId), createOnly: true);
        Assert.Equal(HttpStatusCode.BadRequest, crossCal.StatusCode);

        await using var db = env.MigratorDb();
        var bBranch = await db.Branches.AsNoTracking().SingleAsync(x => x.Id == b.BranchB);
        Assert.Equal(b.TenantId, bBranch.TenantId);
        Assert.Equal("NRT", bBranch.Code);
        Assert.Equal(1, bBranch.Version);
    }

    /// <summary>NT-02: escopo por filial em lista, total, filtro, detalhe e escrita; criação exige alcance global.</summary>
    [Fact]
    public async Task Branch_scope_limits_reads_and_writes()
    {
        var t = await env.Data.TenantAsync();
        using var op = await SignInAsync(env, t, "OP", [t.BranchA]);

        var branches = await op.GetJsonAsync("/api/v1/admin/filiais");
        Assert.Equal(1, (long)branches["total"]!);
        Assert.Equal([t.BranchA.ToString()], Ids(branches));
        var depots = await op.GetJsonAsync("/api/v1/admin/depositos");
        Assert.Equal([t.DepotA.ToString()], Ids(depots));
        Assert.Equal(1, (long)depots["total"]!);
        Assert.Equal(0, (long)(await op.GetJsonAsync($"/api/v1/admin/depositos?branchId={t.BranchB}"))["total"]!);
        Assert.Equal(HttpStatusCode.NotFound, (await op.GetAsync($"/api/v1/admin/filiais/{t.BranchB}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await op.GetAsync($"/api/v1/admin/depositos/{t.DepotB}")).StatusCode);
        // OP não gerencia filiais.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await op.PutAsync($"/api/v1/admin/filiais/{t.BranchA}", Branch("CTR", t.CalendarId), ifMatch: "\"v1\"")).StatusCode);

        // TA vinculado somente à filial A.
        using var ta = await SignInWithTotpAsync(env, t, "TA", [t.BranchA]);
        Assert.Equal(1, (long)(await ta.GetJsonAsync("/api/v1/admin/filiais"))["total"]!);
        Assert.Equal(HttpStatusCode.NotFound,
            (await ta.PutAsync($"/api/v1/admin/filiais/{t.BranchB}", Branch("NRT", t.CalendarId), ifMatch: "\"v1\"")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await ta.PutAsync($"/api/v1/admin/depositos/{t.DepotB}", Depot(t.BranchB, "D1"), ifMatch: "\"v1\"")).StatusCode);
        // Mover depósito próprio para filial fora do alcance.
        var move = await ta.PutAsync($"/api/v1/admin/depositos/{t.DepotA}", Depot(t.BranchB, "D9"), ifMatch: "\"v1\"");
        Assert.Equal(HttpStatusCode.BadRequest, move.StatusCode);
        // Criar filial amplia alcance: exige grant global.
        var create = await ta.PutAsync($"/api/v1/admin/filiais/{Guid.NewGuid()}", Branch("SUL", t.CalendarId), createOnly: true);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        // Edição dentro do alcance funciona.
        var ok = await ta.PutAsync($"/api/v1/admin/filiais/{t.BranchA}", Branch("CTR", t.CalendarId, name: "Filial Centro Renomeada"), ifMatch: "\"v1\"");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    /// <summary>EP-03-02..04: criação via If-None-Match, ETag/If-Match, idempotência, filtros, ordenação e validação.</summary>
    [Fact]
    public async Task Branch_lifecycle_with_preconditions_idempotency_paging_and_audit()
    {
        var t = await env.Data.TenantAsync();
        using var api = await SignInWithTotpAsync(env, t, "TA", allBranches: true);
        var id = Guid.NewGuid();
        var url = $"/api/v1/admin/filiais/{id}";

        // Sem pré-condição em recurso inexistente.
        Assert.Equal(HttpStatusCode.NotFound, (await api.PutAsync(url, Branch("LST", t.CalendarId))).StatusCode);

        var key = Guid.NewGuid();
        var created = await api.SendAsync(HttpMethod.Put, url, Branch("LST", t.CalendarId, name: "Filial Leste"), idempotent: true, key: key, createOnly: true);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(url, created.Headers.Location!.ToString());
        Assert.Equal("\"v1\"", ETagOf(created));
        var body = await JsonAsync(created);
        Assert.Equal("LST", (string?)body["code"]);
        Assert.Equal(1, (long)body["version"]!);
        Assert.Equal("01001000", (string?)body["address"]!["cep"]);

        // Repetição com a mesma chave: mesmo resultado de negócio; com outro conteúdo: 409.
        var replay = await api.SendAsync(HttpMethod.Put, url, Branch("LST", t.CalendarId, name: "Filial Leste"), idempotent: true, key: key, createOnly: true);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal(id.ToString(), (string?)(await JsonAsync(replay))["id"]);
        var reused = await api.SendAsync(HttpMethod.Put, url, Branch("LST", t.CalendarId, name: "Outra"), idempotent: true, key: key, createOnly: true);
        Assert.Equal(HttpStatusCode.Conflict, reused.StatusCode);
        Assert.Equal("CHAVE_REUTILIZADA", (string?)(await JsonAsync(reused))["code"]);
        // Sem chave, a criação repetida falha pela pré-condição.
        var again = await api.PutAsync(url, Branch("LST", t.CalendarId), createOnly: true);
        Assert.Equal(HttpStatusCode.PreconditionFailed, again.StatusCode);

        // Detalhe com ETag.
        var detail = await api.GetAsync(url);
        Assert.Equal("\"v1\"", ETagOf(detail));

        // If-Match ausente → 428; desatualizado → 412 com versão atual.
        var noMatch = await api.PutAsync(url, Branch("LST", t.CalendarId, name: "Filial Leste 2"));
        Assert.Equal((HttpStatusCode)428, noMatch.StatusCode);
        var stale = await api.PutAsync(url, Branch("LST", t.CalendarId, name: "Filial Leste 2"), ifMatch: "\"v7\"");
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal(1, (long)(await JsonAsync(stale))["currentVersion"]!);

        var updated = await api.PutAsync(url, Branch("LST", t.CalendarId, name: "Filial Leste 2"), ifMatch: "\"v1\"");
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal("\"v2\"", ETagOf(updated));
        Assert.Equal("Filial Leste 2", (string?)(await JsonAsync(updated))["name"]);

        // Código duplicado no tenant; fuso inválido; campo desconhecido; filtro desconhecido.
        var dup = await api.PutAsync(url, Branch("CTR", t.CalendarId), ifMatch: "\"v2\"");
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);
        Assert.Equal("REFERENCIA_DUPLICADA", (string?)(await JsonAsync(dup))["code"]);
        var tz = await api.PutAsync(url, Branch("LST", t.CalendarId, timezone: "Hora/Brasil"), ifMatch: "\"v2\"");
        Assert.Equal(HttpStatusCode.BadRequest, tz.StatusCode);
        Assert.Contains("/timezone", await BodyAsync(tz));
        var unknown = await api.PutAsync(url, new
        {
            code = "LST", name = "X", timezone = "America/Sao_Paulo", address = Address(), calendarId = t.CalendarId,
            active = true, extra = 1,
        }, ifMatch: "\"v2\"");
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.GetAsync("/api/v1/admin/filiais?cidade=x")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.GetAsync("/api/v1/admin/filiais?uf=XX")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.GetAsync("/api/v1/admin/filiais?pageSize=10")).StatusCode);

        // Filtros, busca sem acento e ordenação.
        var page = await api.GetJsonAsync("/api/v1/admin/filiais?uf=SP&active=true&sort=code&pageSize=25");
        Assert.Equal(new[] { "CTR", "LST", "NRT" }, page["items"]!.AsArray().Select(i => (string)i!["code"]!));
        var search = await api.GetJsonAsync("/api/v1/admin/filiais?q=sao%20paulo");
        Assert.Equal(3, (long)search["total"]!);
        var second = await api.GetJsonAsync("/api/v1/admin/filiais?q=leste");
        Assert.Equal([id.ToString()], Ids(second));

        // Auditoria gravada na mesma transação.
        await using var db = env.MigratorDb();
        var trail = await db.Audit.AsNoTracking().Where(x => x.ResourceId == id).OrderBy(x => x.OccurredAt).ThenBy(x => x.Id).ToListAsync();
        Assert.Equal(["organizacao.branch.create", "organizacao.branch.update"], trail.Select(x => x.Action));
        Assert.All(trail, x => Assert.Equal(t.TenantId, x.TenantId));
        Assert.Contains("Filial Leste 2", trail[1].ChangesJson);
        Assert.NotNull(trail[1].ActorId);
    }

    /// <summary>RN-03-03: DEPENDENCIA_ATIVA ao inativar filial com vínculos; reativação respeita a filial.</summary>
    [Fact]
    public async Task Branch_deactivation_requires_no_active_dependencies()
    {
        var t = await env.Data.TenantAsync();
        await env.Data.UserAsync(t, "OP", [t.BranchB]);
        using var api = await SignInWithTotpAsync(env, t, "TA", allBranches: true);

        var res = await api.PutAsync($"/api/v1/admin/filiais/{t.BranchB}", Branch("NRT", t.CalendarId, active: false, reason: "Encerramento fictício"), ifMatch: "\"v1\"");
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        var problem = await JsonAsync(res);
        Assert.Equal("DEPENDENCIA_ATIVA", (string?)problem["code"]);
        var deps = problem["dependencies"]!.AsArray();
        Assert.Contains(deps, d => (string?)d!["type"] == "depot" && (string?)d["id"] == t.DepotB.ToString());
        Assert.Contains(deps, d => (string?)d!["type"] == "client" && (string?)d["id"] == t.Client2.ToString());
        Assert.Contains(deps, d => (string?)d!["type"] == "membership" && (int)d["count"]! == 1);

        // Resolve vínculos: inativa depósito e cliente, remove vínculo do membro.
        var depot = await api.PutAsync($"/api/v1/admin/depositos/{t.DepotB}", Depot(t.BranchB, "D1", active: false, reason: "Encerramento"), ifMatch: "\"v1\"");
        Assert.Equal(HttpStatusCode.OK, depot.StatusCode);
        await env.Data.ExecuteAsync(async db =>
        {
            var c = await db.Clients.SingleAsync(x => x.Id == t.Client2);
            c.Active = false;
            db.MembershipBranches.RemoveRange(db.MembershipBranches.Where(x => x.BranchId == t.BranchB));
        });

        var ok = await api.PutAsync($"/api/v1/admin/filiais/{t.BranchB}", Branch("NRT", t.CalendarId, active: false, reason: "Encerramento fictício"), ifMatch: "\"v1\"");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.False((bool)(await JsonAsync(ok))["active"]!);

        // Histórico consultável: filial inativa segue no detalhe e no filtro.
        Assert.Equal(1, (long)(await api.GetJsonAsync("/api/v1/admin/filiais?active=false"))["total"]!);

        // Depósito não reativa nem é criado em filial inativa.
        var reactivate = await api.PutAsync($"/api/v1/admin/depositos/{t.DepotB}", Depot(t.BranchB, "D1"), ifMatch: "\"v2\"");
        Assert.Equal((HttpStatusCode)422, reactivate.StatusCode);
        var create = await api.PutAsync($"/api/v1/admin/depositos/{Guid.NewGuid()}", Depot(t.BranchB, "D2"), createOnly: true);
        Assert.Equal((HttpStatusCode)422, create.StatusCode);

        await using var db = env.MigratorDb();
        var actions = await db.Audit.AsNoTracking().Where(x => x.ResourceId == t.BranchB || x.ResourceId == t.DepotB)
            .Select(x => x.Action).ToListAsync();
        Assert.Contains("organizacao.branch.deactivate", actions);
        Assert.Contains("organizacao.depot.deactivate", actions);
    }

    /// <summary>EP-03-05..07: criação, transferência antes do uso, bloqueio após uso e código único por filial.</summary>
    [Fact]
    public async Task Depot_lifecycle_and_transfer_rules()
    {
        var t = await env.Data.TenantAsync();
        using var api = await SignInWithTotpAsync(env, t, "TA", allBranches: true);
        var id = Guid.NewGuid();
        var url = $"/api/v1/admin/depositos/{id}";

        var created = await api.PutAsync(url, Depot(t.BranchA, "D2", name: "Depósito Auxiliar"), createOnly: true);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(t.BranchA.ToString(), (string?)(await JsonAsync(created))["branchId"]);

        // Mesmo código em outra filial é permitido; na mesma, duplicado.
        var dup = await api.PutAsync($"/api/v1/admin/depositos/{Guid.NewGuid()}", Depot(t.BranchA, "D1"), createOnly: true);
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);

        // Transferência antes do primeiro uso.
        var moved = await api.PutAsync(url, Depot(t.BranchB, "D2", name: "Depósito Auxiliar"), ifMatch: "\"v1\"");
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        var mv = await JsonAsync(moved);
        Assert.Equal(t.BranchB.ToString(), (string?)mv["branchId"]);
        Assert.Equal(2, (long)mv["version"]!);

        var list = await api.GetJsonAsync($"/api/v1/admin/depositos?branchId={t.BranchB}&sort=code");
        Assert.Equal(new[] { "D1", "D2" }, list["items"]!.AsArray().Select(i => (string)i!["code"]!));

        // Após o primeiro uso, transferência proibida.
        await env.Data.ExecuteAsync(async db =>
        {
            var d = await db.Depots.SingleAsync(x => x.Id == id);
            d.FirstUsedAt = env.Clock.GetUtcNow();
        });
        var blocked = await api.PutAsync(url, Depot(t.BranchA, "D2", name: "Depósito Auxiliar"), ifMatch: "\"v3\"");
        Assert.Equal((HttpStatusCode)422, blocked.StatusCode);
        Assert.Equal("REGRA_VIOLADA", (string?)(await JsonAsync(blocked))["code"]);

        await using var db = env.MigratorDb();
        var depot = await db.Depots.AsNoTracking().SingleAsync(x => x.Id == id);
        Assert.Equal(t.BranchB, depot.BranchId);
        var actions = await db.Audit.AsNoTracking().Where(x => x.ResourceId == id).Select(x => x.Action).ToListAsync();
        Assert.Contains("organizacao.depot.transfer", actions);
    }

    /// <summary>TE-03-02: inativar depósito com volume sob guarda falha e preserva a custódia (sonda de dependência).</summary>
    [Fact]
    public async Task Depot_with_custody_cannot_be_deactivated()
    {
        var t = await env.Data.TenantAsync();
        await using var factory = env.Factory.WithWebHostBuilder(b =>
            b.ConfigureServices(s => s.AddScoped<IOrganizacaoDependencyProbe>(_ => new CustodyProbe(t.DepotA))));
        using var api = await SignInWithTotpAsync(env, t, "TA", allBranches: true, factory: factory);

        var res = await api.PutAsync($"/api/v1/admin/depositos/{t.DepotA}", Depot(t.BranchA, "D1", active: false), ifMatch: "\"v1\"");
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        var problem = await JsonAsync(res);
        Assert.Equal("DEPENDENCIA_ATIVA", (string?)problem["code"]);
        Assert.Equal("custody", (string?)problem["dependencies"]![0]!["type"]);

        await using var db = env.MigratorDb();
        Assert.True((await db.Depots.AsNoTracking().SingleAsync(x => x.Id == t.DepotA)).Active);
    }

    private sealed class CustodyProbe(Guid depotWithCustody) : IOrganizacaoDependencyProbe
    {
        public Task<IReadOnlyList<DependencyRef>> ForBranchAsync(Guid branchId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DependencyRef>>([]);

        public Task<IReadOnlyList<DependencyRef>> ForDepotAsync(Guid depotId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DependencyRef>>(depotId == depotWithCustody
                ? [new DependencyRef("custody", null, "Volumes sob guarda", 3)]
                : []);
    }
}
