using System.Net;
using LogiFlow.Tests.Integration.Acesso;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;

namespace LogiFlow.Tests.Integration.Cadastros;

/// <summary>M04 · clientes e destinatários (EP-04-01..09, TE-04-01, TE-04-02) e integração com o convite do PK-01.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class ClientesTests(TestEnvironment env)
{
    /// <summary>Criação, ETag, concorrência otimista, unicidade, validação por campo e auditoria.</summary>
    [Fact]
    public async Task Client_crud_enforces_preconditions_uniqueness_and_audits()
    {
        var t = await env.Data.TenantAsync();
        var os = await SignedAsync(env, t, "OS", allBranches: true);
        var id = Guid.NewGuid();
        var created = await CreateAsync(os.Api, $"/api/v1/admin/clientes/{id}", Client("C9", [t.BranchA, t.BranchB], t.BranchB));
        Assert.Equal("C9", (string?)created["code"]);
        Assert.Equal(t.BranchB.ToString(), (string?)created["defaultBranchId"]);
        Assert.Equal(2, created["branchIds"]!.AsArray().Count);

        var detail = await os.Api.GetAsync($"/api/v1/admin/clientes/{id}");
        Assert.Equal(Tag(created), detail.Headers.ETag!.ToString());

        // Sem If-Match → 428; versão antiga → 412; código duplicado → 409; filial padrão fora das associadas → 400.
        await os.Api.PutAsync($"/api/v1/admin/clientes/{id}", Client("C9", [t.BranchA], t.BranchA)).AssertStatusAsync((HttpStatusCode)428);
        await os.Api.PutAsync($"/api/v1/admin/clientes/{id}", Client("C9", [t.BranchA], t.BranchA), ifMatch: "\"v99\"")
            .AssertStatusAsync(HttpStatusCode.PreconditionFailed);
        await os.Api.PutAsync($"/api/v1/admin/clientes/{Guid.NewGuid()}", Client("C1", [t.BranchA], t.BranchA), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.Conflict, "REFERENCIA_DUPLICADA");
        await os.Api.PutAsync($"/api/v1/admin/clientes/{Guid.NewGuid()}", Client("C10", [t.BranchA], t.BranchB), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);

        var updated = await (await os.Api.PutAsync($"/api/v1/admin/clientes/{id}", Client("C9", [t.BranchA], t.BranchA, name: "Cliente Renomeado"),
            ifMatch: Tag(created))).JsonAsync(HttpStatusCode.OK);
        Assert.Equal("Cliente Renomeado", (string?)updated["name"]);
        Assert.Single(updated["branchIds"]!.AsArray());

        await using var db = env.MigratorDb();
        var actions = await db.Audit.AsNoTracking().Where(a => a.TenantId == t.TenantId && a.ResourceId == id).Select(a => a.Action).ToListAsync();
        Assert.Contains("clientes.client.create", actions);
        Assert.Contains("clientes.client.update", actions);
    }

    /// <summary>Alcance de filial: OP da filial A não vê cliente só da filial B; OS restrito não associa filial fora do alcance.</summary>
    [Fact]
    public async Task Branch_scope_limits_clients_and_writes()
    {
        var t = await env.Data.TenantAsync();
        var other = await env.Data.TenantAsync();
        var op = await SignedAsync(env, t, "OP", [t.BranchA]);
        var list = await op.Api.GetJsonAsync("/api/v1/admin/clientes");
        Assert.Equal([t.Client1.ToString()], list["items"]!.AsArray().Select(i => (string?)i!["id"]));
        await op.Api.GetAsync($"/api/v1/admin/clientes/{t.Client2}").AssertStatusAsync(HttpStatusCode.NotFound);
        await op.Api.GetAsync($"/api/v1/admin/clientes/{other.Client1}").AssertStatusAsync(HttpStatusCode.NotFound);
        // OP não gerencia clientes (matriz).
        await op.Api.PutAsync($"/api/v1/admin/clientes/{Guid.NewGuid()}", Client("X1", [t.BranchA], t.BranchA), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.Forbidden);

        var osA = await SignedAsync(env, t, "OS", [t.BranchA]);
        await osA.Api.PutAsync($"/api/v1/admin/clientes/{Guid.NewGuid()}", Client("X2", [t.BranchA, t.BranchB], t.BranchA), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.BadRequest);
        // Cliente que já atende filial fora do alcance não é alterado por quem não a cobre.
        var c2 = await (await os2(t)).Api.GetJsonAsync($"/api/v1/admin/clientes/{t.Client2}");
        await osA.Api.PutAsync($"/api/v1/admin/clientes/{t.Client2}", Client("C2", [t.BranchA], t.BranchA), ifMatch: Tag(c2))
            .AssertStatusAsync(HttpStatusCode.NotFound);
        // Portal do cliente não acessa o administrativo.
        var ca = await SignedAsync(env, t, "CA", clientId: t.Client1);
        await ca.Api.GetAsync("/api/v1/admin/clientes").AssertStatusAsync(HttpStatusCode.Forbidden);
    }

    private Task<Signed> os2(TenantSeed t) => SignedAsync(env, t, "OS", allBranches: true);

    /// <summary>TE-04-01: mesma referência em dois clientes; inativação impede nova operação e preserva o histórico.</summary>
    [Fact]
    public async Task TE_04_01_same_reference_in_two_clients_and_inactivation_blocks_new_orders()
    {
        var t = await env.Data.TenantAsync();
        var os = await SignedAsync(env, t, "OS", allBranches: true);
        var r1 = Guid.NewGuid();
        await CreateAsync(os.Api, $"/api/v1/admin/destinatarios/{r1}", Recipient(t.Client1, Guid.NewGuid(), "LOJA-7"));
        await CreateAsync(os.Api, $"/api/v1/admin/destinatarios/{Guid.NewGuid()}", Recipient(t.Client2, Guid.NewGuid(), "LOJA-7"));
        await os.Api.PutAsync($"/api/v1/admin/destinatarios/{Guid.NewGuid()}", Recipient(t.Client1, Guid.NewGuid(), "LOJA-7"), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.Conflict, "REFERENCIA_DUPLICADA");
        // clientId obrigatório na lista administrativa.
        await os.Api.GetAsync("/api/v1/admin/destinatarios").AssertStatusAsync(HttpStatusCode.BadRequest);
        Assert.Equal(1, (long)(await os.Api.GetJsonAsync($"/api/v1/admin/destinatarios?clientId={t.Client1}"))["total"]!);

        var c1 = await os.Api.GetJsonAsync($"/api/v1/admin/clientes/{t.Client1}");
        await os.Api.PutAsync($"/api/v1/admin/clientes/{t.Client1}", Client("C1", [t.BranchA], t.BranchA, active: false, reason: "Encerramento fictício"),
            ifMatch: Tag(c1)).AssertStatusAsync(HttpStatusCode.OK);

        // Histórico preservado: destinatário segue legível; cliente inativo não aceita novas operações (contrato IClientCatalog).
        Assert.Equal("LOJA-7", (string?)(await os.Api.GetJsonAsync($"/api/v1/admin/destinatarios/{r1}"))["externalRef"]);
        await using var db = env.MigratorDb();
        Assert.False((await db.Clients.AsNoTracking().SingleAsync(c => c.Id == t.Client1)).Active);
        var (_, serviceId) = await PublishServiceAsync(os.Api, env, t);
        await CreateAsync(os.Api, $"/api/v1/admin/areas/{Guid.NewGuid()}", Area(t.BranchA, "01000000", "05999999"));
        var check = await (await os.Api.PostAsync("/api/v1/admin/elegibilidade", new
        {
            clientId = t.Client1, branchId = t.BranchA, address = Addr(), serviceId, operation = "delivery",
        }, idempotent: false)).JsonAsync(HttpStatusCode.OK);
        Assert.False((bool)check["eligible"]!);
        Assert.Contains(check["fields"]!.AsArray(), f => (string?)f!["code"] == "cliente-inativo");
    }

    /// <summary>TE-04-02: CEP inválido por campo; outro cliente não encontra destinatário em busca nem por ID; endereço omitido é inativado.</summary>
    [Fact]
    public async Task TE_04_02_book_is_isolated_per_client_and_validates_by_field()
    {
        var t = await env.Data.TenantAsync();
        var ca1 = await SignedAsync(env, t, "CA", clientId: t.Client1);
        var ca2 = await SignedAsync(env, t, "CA", clientId: t.Client2);
        var id = Guid.NewGuid();
        var addr = Guid.NewGuid();

        var bad = await ca1.Api.PutAsync($"/api/v1/cliente/destinatarios/{Guid.NewGuid()}", Book(Guid.NewGuid(), cep: "0131"), createOnly: true);
        var problem = await bad.JsonAsync(HttpStatusCode.BadRequest);
        Assert.Contains(problem["errors"]!.AsArray(), e => ((string?)e!["field"])!.StartsWith("/addresses/0/address/cep"));

        var created = await CreateAsync(ca1.Api, $"/api/v1/cliente/destinatarios/{id}", Book(addr, "MINHA-REF", name: "Maria Fictícia"));
        Assert.Null(created["clientId"]);
        Assert.Equal(1, (long)(await ca1.Api.GetJsonAsync("/api/v1/cliente/destinatarios?q=Maria"))["total"]!);
        Assert.Equal(0, (long)(await ca2.Api.GetJsonAsync("/api/v1/cliente/destinatarios?q=Maria"))["total"]!);
        await ca2.Api.GetAsync($"/api/v1/cliente/destinatarios/{id}").AssertStatusAsync(HttpStatusCode.NotFound);
        await ca2.Api.PutAsync($"/api/v1/cliente/destinatarios/{id}", Book(addr), ifMatch: Tag(created)).AssertStatusAsync(HttpStatusCode.NotFound);

        // Troca de endereço: novo endereço padrão; o anterior fica inativo (não é apagado).
        var addr2 = Guid.NewGuid();
        var updated = await (await ca1.Api.PutAsync($"/api/v1/cliente/destinatarios/{id}", Book(addr2, "MINHA-REF", cep: "01311000"),
            ifMatch: Tag(created))).JsonAsync(HttpStatusCode.OK);
        var entries = updated["addresses"]!.AsArray();
        Assert.Equal(2, entries.Count);
        Assert.False((bool)entries.Single(e => (string?)e!["id"] == addr.ToString())!["active"]!);
        Assert.Equal(addr2.ToString(), (string?)updated["defaultAddressId"]);

        // CL lê, mas não grava a agenda.
        var cl = await SignedAsync(env, t, "CL", clientId: t.Client1);
        Assert.Equal(1, (long)(await cl.Api.GetJsonAsync("/api/v1/cliente/destinatarios"))["total"]!);
        await cl.Api.PutAsync($"/api/v1/cliente/destinatarios/{Guid.NewGuid()}", Book(Guid.NewGuid()), createOnly: true)
            .AssertStatusAsync(HttpStatusCode.Forbidden);
    }

    /// <summary>Integração PK-01: cliente criado no M04 com portal habilitado recebe o convite do primeiro CA; desabilitar o portal revoga a sessão.</summary>
    [Fact]
    public async Task New_client_with_portal_gets_first_admin_invite_and_portal_disable_revokes_sessions()
    {
        var t = await env.Data.TenantAsync();
        var ta = await SignedAsync(env, t, "TA", allBranches: true);
        var id = Guid.NewGuid();
        var created = await CreateAsync(ta.Api, $"/api/v1/admin/clientes/{id}", Client("NOVO", [t.BranchA], t.BranchA, portalEnabled: false));

        var access = $"/api/v1/admin/clientes/{id}/convites-de-acesso";
        var email = $"ca.{Guid.NewGuid():N}@exemplo.test";
        await ta.Api.PostAsync(access, new { email, delivery = "manual" }).AssertStatusAsync((HttpStatusCode)422);

        var enabled = await (await ta.Api.PutAsync($"/api/v1/admin/clientes/{id}", Client("NOVO", [t.BranchA], t.BranchA, portalEnabled: true),
            ifMatch: Tag(created))).JsonAsync(HttpStatusCode.OK);
        var invite = await (await ta.Api.PostAsync(access, new { email, delivery = "manual" })).JsonAsync(HttpStatusCode.Created);
        await AcceptNewAsync(env, (string)invite["manualCode"]!).AssertStatusAsync(HttpStatusCode.NoContent);

        using var ca = env.Factory.NewClient();
        var ready = await ca.SignInAsync(email);
        Assert.Equal(id.ToString(), (string?)ready["context"]!["clientId"]);
        Assert.Equal(0, (long)(await ca.GetJsonAsync("/api/v1/cliente/destinatarios"))["total"]!);

        await ta.Api.PutAsync($"/api/v1/admin/clientes/{id}", Client("NOVO", [t.BranchA], t.BranchA, portalEnabled: false, reason: "Suspensão fictícia"),
            ifMatch: Tag(enabled)).AssertStatusAsync(HttpStatusCode.OK);
        var after = await ca.GetAsync("/api/v1/cliente/destinatarios");
        Assert.Contains((int)after.StatusCode, new[] { 401, 403 });

        await using var db = env.MigratorDb();
        Assert.Contains("clientes.client.portal-disable",
            await db.Audit.AsNoTracking().Where(a => a.ResourceId == id).Select(a => a.Action).ToListAsync());
    }

    /// <summary>M24 (PK-12): fontes de dados pessoais do M04 extraem, restringem e anonimizam no tenant/cliente do caso.</summary>
    [Fact]
    public async Task Privacy_sources_extract_restrict_and_anonymize_client_contacts_and_recipients()
    {
        var t = await env.Data.TenantAsync();
        var other = await env.Data.TenantAsync();
        var os = await SignedAsync(env, t, "OS", allBranches: true);
        var c1 = await os.Api.GetJsonAsync($"/api/v1/admin/clientes/{t.Client1}");
        await os.Api.PutAsync($"/api/v1/admin/clientes/{t.Client1}", Client("C1", [t.BranchA], t.BranchA), ifMatch: Tag(c1))
            .AssertStatusAsync(HttpStatusCode.OK); // e-mail de cobrança cobranca@exemplo.test
        var r1 = Guid.NewGuid();
        var created = await CreateAsync(os.Api, $"/api/v1/admin/destinatarios/{r1}", Recipient(t.Client1, Guid.NewGuid()));
        var osB = await SignedAsync(env, other, "OS", allBranches: true);
        await CreateAsync(osB.Api, $"/api/v1/admin/destinatarios/{Guid.NewGuid()}", Recipient(other.Client1, Guid.NewGuid()));

        var sources = env.Factory.Services.GetServices<LogiFlow.Api.Modules.Auditoria.Privacy.IPersonalDataSource>().ToList();
        var recipients = sources.Single(s => s.Category == "clientes.destinatario");
        var contacts = sources.Single(s => s.Category == "clientes.contato-cobranca");

        async Task<T> RunAsync<T>(Func<LogiFlow.Api.Infrastructure.Data.AppDbContext, Task<T>> work)
        {
            await using var scope = env.Factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LogiFlow.Api.Infrastructure.Data.AppDbContext>();
            return await LogiFlow.Api.Infrastructure.Data.DbScope.InScopeAsync(db, LogiFlow.Api.Infrastructure.Data.ScopeValues.System(t.TenantId), () => work(db));
        }
        var byEmail = new LogiFlow.Api.Modules.Auditoria.Privacy.PrivacySubject(t.TenantId, null, Guid.NewGuid(), "Dest@Exemplo.test");
        var byPhone = new LogiFlow.Api.Modules.Auditoria.Privacy.PrivacySubject(t.TenantId, t.Client1, Guid.NewGuid(), "+55 (11) 91234-5678");
        var billing = new LogiFlow.Api.Modules.Auditoria.Privacy.PrivacySubject(t.TenantId, null, Guid.NewGuid(), "cobranca@exemplo.test");

        var extract = await RunAsync(db => recipients.ExtractAsync(db, byEmail, default));
        Assert.Contains(extract, i => i.Field == "nome" && i.Value == "Destinatária Fictícia");
        Assert.Contains(await RunAsync(db => contacts.ExtractAsync(db, billing, default)), i => i.Field == "emailCobranca");

        Assert.Equal(1, await RunAsync(db => recipients.RestrictAsync(db, byPhone, default)));
        var restricted = await os.Api.GetJsonAsync($"/api/v1/admin/destinatarios/{r1}");
        Assert.False((bool)restricted["active"]!);
        // Restrito não volta a ser ativado pela agenda.
        await os.Api.PutAsync($"/api/v1/admin/destinatarios/{r1}", Recipient(t.Client1, (Guid)Guid.Parse((string)created["defaultAddressId"]!)),
            ifMatch: Tag(restricted)).AssertStatusAsync(HttpStatusCode.Conflict, "ESTADO_INVALIDO");

        Assert.Equal(1, await RunAsync(db => recipients.AnonymizeAsync(db, byEmail, default)));
        Assert.Equal(1, await RunAsync(db => contacts.AnonymizeAsync(db, billing, default)));
        await using var check = env.MigratorDb();
        var anon = await check.Recipients.AsNoTracking().SingleAsync(r => r.Id == r1);
        Assert.Equal("Destinatário anonimizado", anon.Name);
        Assert.Null(anon.Email);
        Assert.Null(anon.Phone);
        Assert.Equal("Anonimizado", (await check.RecipientAddresses.AsNoTracking().FirstAsync(a => a.RecipientId == r1)).Address.Street);
        var client = await check.Clients.AsNoTracking().SingleAsync(c => c.Id == t.Client1);
        Assert.Null(client.BillingEmail);
        Assert.True(client.ContactRestricted);
        // Outro tenant intocado.
        Assert.Equal(1, await check.Recipients.AsNoTracking().CountAsync(r => r.TenantId == other.TenantId && r.Email == "dest@exemplo.test"));
    }
}
