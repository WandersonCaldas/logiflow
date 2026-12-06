using System.Text.Json.Nodes;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Organizacao.Provisioning;
using LogiFlow.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace LogiFlow.Tests.Integration.Organizacao;

/// <summary>RN-03-01 / TE-03-01 / NT-06: provisionamento por rotina restrita e semente de demonstração.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class ProvisioningTests(TestEnvironment env)
{
    private string SecretPath => env.Options.Secrets.PathOf("bootstrap_secret");

    private static string[] Args(string slug, string secretFile, string email = "admin.inicial@exemplo.test") =>
    [
        "--secret-file", secretFile, "--slug", slug, "--legal-name", "Transportes Provisionados Ltda (fictícia)",
        "--display-name", "Transportes Provisionados", "--admin-email", email, "--branch-code", "MTZ",
        "--branch-name", "Matriz Fictícia", "--cep", "01001000", "--uf", "SP", "--municipality", "São Paulo",
        "--street", "Rua Fictícia do Bootstrap", "--number", "1", "--district", "Centro",
    ];

    private async Task<(int Code, string Out)> RunAsync(string[] args, Func<Task>? beforeCommit = null)
    {
        var sw = new StringWriter();
        var code = await OrgCommands.ProvisionAsync(args, env.Options, NullLogger.Instance, sw, new StringReader(""),
            env.Clock, beforeCommit);
        return (code, sw.ToString());
    }

    private static Dictionary<string, string> Parse(string output) => output.Split('\n')
        .Where(l => l.Contains('=') && !l.StartsWith('#')).Select(l => l.Trim().Split('=', 2))
        .ToDictionary(p => p[0], p => p[1]);

    private static string Slug() => "p" + Guid.NewGuid().ToString("N")[..12];

    [Fact]
    public async Task Provision_creates_complete_tenant_and_single_use_invite_shown_once()
    {
        var slug = Slug();
        var (code, output) = await RunAsync(Args(slug, SecretPath));
        Assert.Equal(0, code);
        var o = Parse(output);
        var tenantId = Guid.Parse(o["tenantId"]);
        var inviteCode = o["inviteCode"];
        Assert.Matches("^[A-Z2-9]{5}(-[A-Z2-9]{5}){3}$", inviteCode);

        await using var db = env.MigratorDb();
        var tenant = await db.Tenants.AsNoTracking().SingleAsync(t => t.Slug == slug);
        Assert.Equal(tenantId, tenant.Id);
        Assert.True(tenant.Active);
        var roles = await db.Roles.AsNoTracking().Where(r => r.TenantId == tenantId).ToListAsync();
        Assert.Equal(CapabilityCatalog.AdminRoles.Length + CapabilityCatalog.ClientRoles.Length, roles.Count);
        Assert.All(roles, r => Assert.True(r.BuiltIn && r.TemplateVersion == BaseRoleTemplates.Version && r.Permissions.Count > 0));
        var branch = await db.Branches.AsNoTracking().SingleAsync(b => b.TenantId == tenantId);
        Assert.Equal(("MTZ", Guid.Parse(o["branchId"])), (branch.Code, branch.Id));
        var depot = await db.Depots.AsNoTracking().SingleAsync(d => d.TenantId == tenantId);
        Assert.Equal(("PRINCIPAL", branch.Id), (depot.Code, depot.BranchId));
        Assert.Equal(branch.CalendarId, (await db.Calendars.AsNoTracking().SingleAsync(c => c.TenantId == tenantId)).Id);
        var settings = await db.SettingsVersions.AsNoTracking().SingleAsync(s => s.TenantId == tenantId);
        var json = JsonNode.Parse(settings.SettingsJson)!;
        Assert.Equal(500, (int)json["bulkLimit"]!);
        Assert.Equal("1.30", (string?)json["travelFactor"]);

        // Convite de uso único: somente hash persistido, papel TA, 48 h, sem conta nem vínculo criados ainda.
        var invite = await db.Challenges.AsNoTracking().SingleAsync(c => c.TenantId == tenantId);
        Assert.Equal(Guid.Parse(o["inviteId"]), invite.Id);
        Assert.Equal("invite", invite.Kind);
        Assert.Equal(OpaqueTokens.Hash(OpaqueTokens.NormalizeHumanCode(inviteCode)), invite.TokenHash);
        Assert.DoesNotContain(OpaqueTokens.NormalizeHumanCode(inviteCode), invite.TokenHash, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(roles.Single(r => r.BaseCode == "TA").Id, invite.RoleId);
        Assert.Equal("admin.inicial@exemplo.test", invite.EmailNorm);
        Assert.True(invite.AllBranches);
        Assert.Equal(TimeSpan.FromHours(48), invite.ExpiresAt - invite.CreatedAt);
        Assert.False(await db.Memberships.AnyAsync(m => m.TenantId == tenantId));

        // Auditoria do bootstrap com ator de serviço, sem o código.
        var audit = await db.Audit.AsNoTracking().SingleAsync(a => a.TenantId == tenantId);
        Assert.Equal((TenantProvisioner.Action, "bootstrap"), (audit.Action, audit.ServiceActor));
        Assert.DoesNotContain(inviteCode, audit.ChangesJson);

        // Repetição igual: mesmas referências, sem reexibir convite.
        var (code2, output2) = await RunAsync(Args(slug, SecretPath));
        Assert.Equal(0, code2);
        var o2 = Parse(output2);
        Assert.Equal(o["tenantId"], o2["tenantId"]);
        Assert.Equal(o["inviteId"], o2["inviteId"]);
        Assert.False(o2.ContainsKey("inviteCode"));
        Assert.Equal(1, await db.Tenants.CountAsync(t => t.Slug == slug));
        Assert.Equal(1, await db.Challenges.CountAsync(c => c.TenantId == tenantId));

        // Mesmo slug com pedido divergente: recusado.
        await Assert.ThrowsAsync<ProvisioningException>(() => RunAsync(Args(slug, SecretPath, "outra.pessoa@exemplo.test")));
    }

    [Fact]
    public async Task Provision_requires_bootstrap_secret()
    {
        var slug = Slug();
        var wrong = Path.Combine(Path.GetTempPath(), $"lf-wrong-{Guid.NewGuid():N}");
        await File.WriteAllTextAsync(wrong, "segredo-incorreto-ficticio");
        try
        {
            Assert.Equal(3, (await RunAsync(Args(slug, wrong))).Code);
            var noSecret = Args(slug, SecretPath)[2..];
            Assert.Equal(3, (await RunAsync(noSecret)).Code);
        }
        finally
        {
            File.Delete(wrong);
        }
        await using var db = env.MigratorDb();
        Assert.False(await db.Tenants.AnyAsync(t => t.Slug == slug));
        Assert.True(await db.SecurityEvents.AnyAsync(e => e.EventType == "bootstrap" && e.Outcome == "denied"));
    }

    /// <summary>TE-03-01: falha parcial reverte tudo; nova execução com o mesmo pedido conclui normalmente.</summary>
    [Fact]
    public async Task Partial_failure_is_rolled_back_and_retry_succeeds()
    {
        var slug = Slug();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            RunAsync(Args(slug, SecretPath), () => throw new InvalidOperationException("falha injetada")));

        await using (var db = env.MigratorDb())
        {
            Assert.False(await db.Tenants.AnyAsync(t => t.Slug == slug));
            Assert.False(await db.Idempotency.AnyAsync(i => i.Key == TenantProvisioner.KeyFor(slug)));
        }

        var (code, output) = await RunAsync(Args(slug, SecretPath));
        Assert.Equal(0, code);
        Assert.Contains("inviteCode=", output);
    }

    /// <summary>NT-06: provisionamentos concorrentes do mesmo slug geram um único tenant e um único convite exibido.</summary>
    [Fact]
    public async Task Concurrent_provisioning_with_same_slug_creates_one_tenant()
    {
        var slug = Slug();
        var runs = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => RunAsync(Args(slug, SecretPath)))));
        Assert.All(runs, r => Assert.Equal(0, r.Code));
        Assert.Single(runs.Select(r => Parse(r.Out)["tenantId"]).Distinct());
        Assert.Single(runs, r => r.Out.Contains("inviteCode="));

        await using var db = env.MigratorDb();
        Assert.Equal(1, await db.Tenants.CountAsync(t => t.Slug == slug));
        var tenantId = await db.Tenants.Where(t => t.Slug == slug).Select(t => t.Id).SingleAsync();
        Assert.Equal(1, await db.Challenges.CountAsync(c => c.TenantId == tenantId));
        Assert.Equal(1, await db.Branches.CountAsync(b => b.TenantId == tenantId));
    }

    [Fact]
    public async Task Invalid_request_is_rejected_without_side_effects()
    {
        var slug = Slug();
        var args = Args(slug, SecretPath);
        args[Array.IndexOf(args, "--uf") + 1] = "ZZ";
        var ex = await Assert.ThrowsAsync<ProvisioningException>(() => RunAsync(args));
        Assert.Contains("uf", ex.Message);
        await using var db = env.MigratorDb();
        Assert.False(await db.Tenants.AnyAsync(t => t.Slug == slug));
    }

    /// <summary>Semente de demonstração: só em Development, idempotente, navegável nos portais admin e cliente.</summary>
    [Fact]
    public async Task Demo_seed_is_development_only_idempotent_and_navigable()
    {
        var password = "demo-" + Guid.NewGuid().ToString("N");
        var output = new StringWriter();
        Assert.Equal(2, await DemoSeed.SeedAsync(env.Options, "Production", password, NullLogger.Instance, output, env.Clock));
        Assert.Equal(2, await DemoSeed.SeedAsync(env.Options, "Development", "curta", NullLogger.Instance, output, env.Clock));
        await using (var db = env.MigratorDb())
            Assert.False(await db.Tenants.AnyAsync(t => t.Slug == "demo-alfa"));

        Assert.Equal(0, await DemoSeed.SeedAsync(env.Options, "Development", password, NullLogger.Instance, output, env.Clock));
        Assert.DoesNotContain(password, output.ToString());

        async Task<int[]> CountsAsync()
        {
            await using var db = env.MigratorDb();
            var ids = await db.Tenants.Where(t => t.Slug.StartsWith("demo-")).Select(t => t.Id).ToListAsync();
            return
            [
                ids.Count,
                await db.Branches.CountAsync(b => ids.Contains(b.TenantId)),
                await db.Depots.CountAsync(d => ids.Contains(d.TenantId)),
                await db.Clients.CountAsync(c => ids.Contains(c.TenantId)),
                await db.Memberships.CountAsync(m => ids.Contains(m.TenantId)),
                await db.Memberships.Where(m => ids.Contains(m.TenantId)).Select(m => m.AccountId).Distinct().CountAsync(),
                // DEMO · operação fictícia por módulo (índices 6 em diante; mínimos conferidos abaixo).
                await db.Couriers.CountAsync(x => ids.Contains(x.TenantId)),
                await db.Tariffs.CountAsync(x => ids.Contains(x.TenantId)),
                await db.Availabilities.CountAsync(x => ids.Contains(x.TenantId)),
                await db.Shipments.CountAsync(x => ids.Contains(x.TenantId)),
                await db.Shipments.CountAsync(x => ids.Contains(x.TenantId) && x.CanceledAt != null),
                await db.Pickups.CountAsync(x => ids.Contains(x.TenantId)),
                await db.OperationalDocuments.CountAsync(x => ids.Contains(x.TenantId)),
                await db.ImportBatches.CountAsync(x => ids.Contains(x.TenantId)),
                await db.Movements.CountAsync(x => ids.Contains(x.TenantId)),
                await db.Reconciliations.CountAsync(x => ids.Contains(x.TenantId)),
                await db.Transfers.CountAsync(x => ids.Contains(x.TenantId)),
                await db.Dispatches.CountAsync(x => ids.Contains(x.TenantId)),
                await db.Routes.CountAsync(x => ids.Contains(x.TenantId) && x.Status != "draft"),
                await db.Manifests.CountAsync(x => ids.Contains(x.TenantId) && x.Status == "closed"),
                await db.Manifests.CountAsync(x => ids.Contains(x.TenantId) && x.Status == "finished"),
                await db.DeliveryAttempts.CountAsync(x => ids.Contains(x.TenantId) && x.Outcome == "success"),
                await db.DeliveryAttempts.CountAsync(x => ids.Contains(x.TenantId) && x.Outcome == "failure"),
                await db.Incidents.CountAsync(x => ids.Contains(x.TenantId)),
                await db.Proofs.CountAsync(x => ids.Contains(x.TenantId) && x.Status == "published"),
                await db.ReverseCases.CountAsync(x => ids.Contains(x.TenantId) && x.Kind == "redelivery"),
                await db.ReverseCases.CountAsync(x => ids.Contains(x.TenantId) && x.Kind == "return"),
                await db.Charges.CountAsync(x => ids.Contains(x.TenantId)),
                await db.Invoices.CountAsync(x => ids.Contains(x.TenantId) && x.Status != "draft"),
                await db.Ledger.CountAsync(x => ids.Contains(x.TenantId) && x.Kind == "payment"),
                await db.Settlements.CountAsync(x => ids.Contains(x.TenantId) && x.Status == "approved"),
                await db.SlaClocks.CountAsync(x => ids.Contains(x.TenantId) && x.Status == "active" && x.EffectiveDueAt < env.Clock.GetUtcNow()),
                await db.SlaClocks.CountAsync(x => ids.Contains(x.TenantId) && x.Status == "active" && x.EffectiveDueAt >= env.Clock.GetUtcNow() &&
                                                   x.RiskAt <= env.Clock.GetUtcNow()),
                await db.Notifications.CountAsync(x => ids.Contains(x.TenantId)),
            ];
        }
        var first = await CountsAsync();
        Assert.Equal([2, 4, 4, 4], first[..4]);
        // Mínimos por módulo nas duas empresas: cadastros, operação, importação, custódia, rotas, execução, financeiro, SLA e avisos.
        int[] minimums = [4, 6, 8, 26, 2, 14, 10, 2, 40, 2, 2, 2, 4, 2, 2, 4, 4, 4, 6, 2, 2, 4, 2, 2, 2, 4, 2, 1];
        for (var i = 0; i < minimums.Length; i++)
            Assert.True(first[6 + i] >= minimums[i], $"Contagem {6 + i} da semente abaixo do mínimo: {first[6 + i]} < {minimums[i]}");
        Assert.Equal(0, await DemoSeed.SeedAsync(env.Options, "Development", password, NullLogger.Instance, output, env.Clock));
        Assert.Equal(first, await CountsAsync());

        // Admin (OS sem MFA obrigatório) vê as duas filiais da própria empresa.
        using var os = env.Factory.NewClient();
        await os.SignInAsync("os.alfa@exemplo.test", password);
        var branches = await os.GetJsonAsync("/api/v1/admin/filiais");
        Assert.Equal(2, (long)branches["total"]!);
        // OP de uma filial só vê a sua.
        using var op = env.Factory.NewClient();
        await op.SignInAsync("op.alfa@exemplo.test", password);
        Assert.Equal(1, (long)(await op.GetJsonAsync("/api/v1/admin/filiais"))["total"]!);
        // Portal do cliente.
        using var ca = env.Factory.NewClient();
        var auth = await ca.SignInAsync("ca.loja-sol@exemplo.test", password);
        Assert.Equal("client", (string?)auth["context"]!["portal"]);
        // DEMO · o cliente vê os próprios pedidos e faturas da operação fictícia.
        Assert.True((long)(await ca.GetJsonAsync("/api/v1/cliente/encomendas"))["total"]! >= 8);
        Assert.True((long)(await os.GetJsonAsync("/api/v1/admin/encomendas"))["total"]! >= 13);
        // Conta multicontexto enxerga as duas empresas.
        using var multi = env.Factory.NewClient();
        var login = await multi.LoginAsync("multi@exemplo.test", password);
        multi.Use((await OrgTestKit.JsonAsync(login)));
        Assert.Equal(2, (await multi.GetJsonAsync("/api/v1/auth/contextos")).AsArray().Count);
    }
}
