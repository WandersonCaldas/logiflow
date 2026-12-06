using LogiFlow.Api.Infrastructure;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Acesso.Data;
using LogiFlow.Api.Modules.Organizacao.Data;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Organizacao.Provisioning;

/// <summary>
/// Semente de demonstração 100% fictícia, somente em Development e idempotente por chaves naturais (slug, códigos,
/// e-mail). Dois tenants, duas filiais e dois clientes cada, e contas TA/OS/OP e CA/CO para navegar nos três shells.
/// A senha das contas vem de LOGIFLOW_DEMO_PASSWORD ou do arquivo de segredo de desenvolvimento <c>demo_password</c>;
/// nunca é impressa nem gravada no repositório.
/// </summary>
public static class DemoSeed
{
    public const string PasswordEnv = "LOGIFLOW_DEMO_PASSWORD";
    public const string PasswordSecret = "demo_password";

    private sealed record BranchSpec(string Code, string Name, string Municipality, string Uf, string Cep, string Street);
    private sealed record ClientSpec(string Code, string Name, string CnpjBase, int BranchIndex);
    private sealed record TenantSpec(string Slug, string LegalName, string DisplayName, string CnpjBase,
        BranchSpec[] Branches, ClientSpec[] Clients);

    private static readonly TenantSpec[] Tenants =
    [
        new("demo-alfa", "Alfa Logística Demonstração Ltda", "Alfa Logística", "112223330001",
            [new("CTR", "Filial Centro", "São Paulo", "SP", "01001000", "Rua Fictícia das Flores"),
             new("CPS", "Filial Campinas", "Campinas", "SP", "13010000", "Avenida Imaginária")],
            [new("LOJA-SOL", "Loja Sol Nascente (fictícia)", "223334440001", 0),
             new("MERCADO-LUA", "Mercado Lua Cheia (fictício)", "334445550001", 1)]),
        new("demo-beta", "Beta Entregas Demonstração Ltda", "Beta Entregas", "445556660001",
            [new("POA", "Filial Porto Alegre", "Porto Alegre", "RS", "90010000", "Rua Exemplar"),
             new("CXS", "Filial Caxias do Sul", "Caxias do Sul", "RS", "95010000", "Travessa Modelo")],
            [new("ATELIE-VENTO", "Ateliê Vento Sul (fictício)", "556667770001", 0),
             new("FARMA-RIO", "Farmácia Rio Claro (fictícia)", "667778880001", 1)]),
    ];

    public static string Cnpj(string base12) => base12 + OrgValidation.CnpjCheck(base12);

    public static async Task<int> RunAsync(string[] args, IConfiguration config, LogiFlowOptions o, ILogger log, TextWriter stdout)
    {
        var environment = config["ENVIRONMENT"] ?? config["environment"] ??
                          Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production";
        var password = Environment.GetEnvironmentVariable(PasswordEnv);
        if (string.IsNullOrWhiteSpace(password))
        {
            try { password = o.Secrets.Read(PasswordSecret); }
            catch (InvalidOperationException) { password = null; }
        }
        return await SeedAsync(o, environment, password, log, stdout, TimeProvider.System);
    }

    public static async Task<int> SeedAsync(LogiFlowOptions o, string environment, string? password, ILogger log,
        TextWriter stdout, TimeProvider clock)
    {
        if (!string.Equals(environment, "Development", StringComparison.Ordinal))
        {
            log.LogError("seed-demo só é permitido em Development (ambiente atual: {Environment})", environment);
            return 2;
        }
        if (password is null || password.Length is < 12 or > 128)
        {
            log.LogError("Defina {Env} ou o segredo de desenvolvimento {Secret} com 12 a 128 caracteres", PasswordEnv, PasswordSecret);
            return 2;
        }

        var passwords = new PasswordService();
        await using var ds = Database.BuildDataSource(o, migrator: true);
        var lines = new List<string>();
        // DEMO · configuração inicial vigente desde 30 dias antes, para a operação narrada dos últimos dias.
        var setup = new ShiftedClock(clock, TimeSpan.FromDays(-30));
        var tenants = new List<(TenantSpec Spec, Guid TenantId, List<Guid> Branches, List<Guid> Clients)>();

        foreach (var spec in Tenants)
        {
            var b0 = spec.Branches[0];
            ProvisionResult p;
            await using (var pdb = OrgCommands.MigratorDb(ds, setup))
            {
                p = await TenantProvisioner.ProvisionAsync(pdb, new ProvisionRequest(
                    spec.Slug, spec.LegalName, spec.DisplayName, Cnpj(spec.CnpjBase), "pt-BR", null,
                    b0.Code, b0.Name, "America/Sao_Paulo", Addr(b0), "PRINCIPAL", $"Depósito {b0.Name}", "Triagem A"),
                    setup, issueInvite: false);
            }

            await using var db = OrgCommands.MigratorDb(ds, clock);
            await using var tx = await db.Database.BeginTransactionAsync();
            var tenantId = p.TenantId;
            var calendarId = await db.Branches.Where(b => b.Id == p.BranchId).Select(b => b.CalendarId).SingleAsync();

            // Filiais e depósitos adicionais.
            var branchIds = new List<Guid> { p.BranchId };
            foreach (var bs in spec.Branches.Skip(1))
            {
                var branch = await db.Branches.SingleOrDefaultAsync(b => b.TenantId == tenantId && b.Code == bs.Code);
                if (branch is null)
                {
                    branch = new Branch
                    {
                        TenantId = tenantId, Code = bs.Code, Name = bs.Name, Timezone = "America/Sao_Paulo",
                        Address = Addr(bs), CalendarId = calendarId,
                    };
                    db.Branches.Add(branch);
                    await db.SaveChangesAsync();
                }
                if (!await db.Depots.AnyAsync(d => d.TenantId == tenantId && d.BranchId == branch.Id && d.Code == "PRINCIPAL"))
                {
                    db.Depots.Add(new Depot
                    {
                        TenantId = tenantId, BranchId = branch.Id, Code = "PRINCIPAL", Name = $"Depósito {bs.Name}",
                        Address = Addr(bs), SortingLabel = "Triagem A",
                    });
                }
                branchIds.Add(branch.Id);
            }
            await db.SaveChangesAsync();

            // Clientes com portal habilitado e filial de atendimento.
            var clientIds = new List<Guid>();
            foreach (var cs in spec.Clients)
            {
                var client = await db.Clients.SingleOrDefaultAsync(c => c.TenantId == tenantId && c.Code == cs.Code);
                if (client is null)
                {
                    client = new Client
                    {
                        TenantId = tenantId, Code = cs.Code, Name = cs.Name, TaxId = Cnpj(cs.CnpjBase),
                        DefaultBranchId = branchIds[cs.BranchIndex], PortalEnabled = true,
                    };
                    db.Clients.Add(client);
                    await db.SaveChangesAsync();
                    db.ClientBranches.Add(new ClientBranch
                    {
                        TenantId = tenantId, ClientId = client.Id, BranchId = branchIds[cs.BranchIndex], CreatedAt = clock.GetUtcNow(),
                    });
                    await db.SaveChangesAsync();
                }
                clientIds.Add(client.Id);
            }

            var roles = await db.Roles.Where(r => r.TenantId == tenantId && r.BuiltIn)
                .ToDictionaryAsync(r => r.BaseCode!, r => r.Id);
            var tag = spec.Slug["demo-".Length..];

            async Task UserAsync(string email, string name, string role, bool all = false, Guid[]? branches = null, Guid? client = null)
            {
                var account = await db.Accounts.SingleOrDefaultAsync(x => x.EmailNorm == email);
                if (account is null)
                {
                    account = new UserAccount
                    {
                        EmailNorm = email, Name = name, PasswordHash = passwords.Hash(password), PasswordChangedAt = clock.GetUtcNow(),
                    };
                    db.Accounts.Add(account);
                    await db.SaveChangesAsync();
                }
                var membership = await db.Memberships.SingleOrDefaultAsync(m =>
                    m.TenantId == tenantId && m.AccountId == account.Id && m.ClientId == client);
                if (membership is null)
                {
                    membership = new Membership
                    {
                        TenantId = tenantId, AccountId = account.Id, RoleId = roles[role], ClientId = client, AllBranches = all,
                    };
                    db.Memberships.Add(membership);
                    await db.SaveChangesAsync();
                    foreach (var b in branches ?? [])
                    {
                        db.MembershipBranches.Add(new MembershipBranch
                        {
                            TenantId = tenantId, MembershipId = membership.Id, BranchId = b, CreatedAt = clock.GetUtcNow(),
                        });
                    }
                    await db.SaveChangesAsync();
                }
                lines.Add($"{spec.DisplayName,-16} {role,-3} {email}");
            }

            await UserAsync($"ta.{tag}@exemplo.test", $"Administração {spec.DisplayName}", "TA", all: true);
            await UserAsync($"os.{tag}@exemplo.test", $"Supervisão {spec.DisplayName}", "OS", all: true);
            await UserAsync($"op.{tag}@exemplo.test", $"Operação {spec.Branches[0].Name}", "OP", branches: [branchIds[0]]);
            await UserAsync($"op2.{tag}@exemplo.test", $"Operação {spec.Branches[1].Name}", "OP", branches: [branchIds[1]]);
            for (var i = 0; i < spec.Clients.Length; i++)
            {
                var c = spec.Clients[i].Code.ToLowerInvariant();
                await UserAsync($"ca.{c}@exemplo.test", $"Administração {spec.Clients[i].Name}", "CA", client: clientIds[i]);
                await UserAsync($"co.{c}@exemplo.test", $"Operação {spec.Clients[i].Name}", "CO", client: clientIds[i]);
            }
            // Conta com dois contextos (troca de contexto entre empresas na demonstração).
            await UserAsync("multi@exemplo.test", "Pessoa Multicontexto (fictícia)", tag == "alfa" ? "OS" : "CA",
                all: tag == "alfa", client: tag == "alfa" ? null : clientIds[0]);

            // PK-03 · cadastros de demonstração (frota, cobertura, serviços, motivos, SLA e cobrança).
            await Cadastros.CadastrosDemo.SeedAsync(db, tenantId, branchIds, clientIds, setup);
            // PK-05 · tarifa geral publicada por serviço (exemplo do M07, D03).
            await Tarifas.TarifasDemo.SeedAsync(db, tenantId, setup);

            // DEMO · perfis internos e do cliente que faltavam para navegar em todas as telas.
            await UserAsync($"fi.{tag}@exemplo.test", $"Financeiro {spec.DisplayName}", "FI", all: true);
            await UserAsync($"pl.{tag}@exemplo.test", $"Planejamento {spec.DisplayName}", "PL", all: true);
            await UserAsync($"au.{tag}@exemplo.test", $"Auditoria {spec.DisplayName}", "AU", all: true);
            await UserAsync($"pp.{tag}@exemplo.test", $"Privacidade {spec.DisplayName}", "PP", all: true);
            var firstClient = spec.Clients[0].Code.ToLowerInvariant();
            await UserAsync($"cf.{firstClient}@exemplo.test", $"Financeiro {spec.Clients[0].Name}", "CF", client: clientIds[0]);
            await UserAsync($"cl.{firstClient}@exemplo.test", $"Leitura {spec.Clients[0].Name}", "CL", client: clientIds[0]);

            await tx.CommitAsync();
            tenants.Add((spec, tenantId, branchIds, clientIds));
        }

        // DEMO · operação fictícia dos últimos dias pelos serviços de domínio (todas as telas dos dois portais).
        await stdout.WriteLineAsync("Operação de demonstração:");
        var now = clock.GetUtcNow();
        await using (var runtime = new DemoRuntime(o, now))
        {
            foreach (var (spec, tenantId, branchIds, clientIds) in tenants)
            {
                DemoTenant demo;
                await using (var db = OrgCommands.MigratorDb(ds, clock))
                    demo = await DemoContextAsync(db, spec, tenantId, branchIds, clientIds, now);
                await new DemoOperacao(runtime, demo, now, stdout).RunAsync();
            }
        }

        await stdout.WriteLineAsync("Semente de demonstração aplicada (dados fictícios). Contas:");
        foreach (var l in lines) await stdout.WriteLineAsync("  " + l);
        await stdout.WriteLineAsync($"Senha: a definida em {PasswordEnv} ou no segredo de desenvolvimento {PasswordSecret}.");
        await stdout.FlushAsync();
        log.LogInformation("Semente de demonstração aplicada");
        return 0;
    }

    /// <summary>Contexto da operação: vínculos reais (grants do perfil), frota por filial, serviço e vigência mais recente.</summary>
    private static async Task<DemoTenant> DemoContextAsync(AppDbContext db, TenantSpec spec, Guid tenantId, List<Guid> branchIds, List<Guid> clientIds,
        DateTimeOffset now)
    {
        async Task<DemoActor> ActorAsync(string email, Guid? clientId)
        {
            var m = await (from mm in db.Memberships.AsNoTracking()
                           join a in db.Accounts.AsNoTracking() on mm.AccountId equals a.Id
                           join r in db.Roles.AsNoTracking() on mm.RoleId equals r.Id
                           where mm.TenantId == tenantId && a.EmailNorm == email && mm.ClientId == clientId
                           select new { mm.Id, mm.AccountId, r.Permissions }).SingleAsync();
            var portal = clientId is null ? "admin" : "client";
            var permissions = m.Permissions.Where(p => portal == "client" ? CapabilityCatalog.IsClientCapability(p) : CapabilityCatalog.IsAdminCapability(p))
                .ToHashSet(StringComparer.Ordinal);
            return new DemoActor(m.AccountId, m.Id, tenantId, portal, clientId, permissions);
        }

        var tag = spec.Slug["demo-".Length..];
        var branches = new List<DemoBranch>();
        for (var i = 0; i < branchIds.Count; i++)
        {
            var b = await db.Branches.AsNoTracking().SingleAsync(x => x.Id == branchIds[i]);
            var depot = await db.Depots.AsNoTracking().Where(d => d.TenantId == tenantId && d.BranchId == b.Id && d.Code == "PRINCIPAL").Select(d => d.Id).SingleAsync();
            var courier = await db.Couriers.AsNoTracking().Where(c => c.TenantId == tenantId && c.Code == $"ENT-{b.Code}").Select(c => c.Id).SingleAsync();
            var vehicle = await db.Vehicles.AsNoTracking().Where(v => v.TenantId == tenantId && v.Code == $"VAN-{b.Code}").Select(v => v.Id).SingleAsync();
            branches.Add(new DemoBranch(b.Id, b.Code, depot, courier, vehicle, b.Address));
        }
        var clients = new List<DemoClient>();
        for (var i = 0; i < spec.Clients.Length; i++)
            clients.Add(new DemoClient(clientIds[i], spec.Clients[i].Code, spec.Clients[i].BranchIndex,
                await ActorAsync($"ca.{spec.Clients[i].Code.ToLowerInvariant()}@exemplo.test", clientIds[i])));
        var service = (await db.ServiceVersions.AsNoTracking().Where(s => s.TenantId == tenantId && s.Code == "EXPRESSO" && s.EffectiveAt <= now).ToListAsync())
            .OrderByDescending(s => s.EffectiveAt).First();
        var floors = new List<DateTimeOffset> { service.EffectiveAt };
        floors.AddRange(await db.SlaPolicies.AsNoTracking().Where(p => p.TenantId == tenantId && p.EffectiveAt <= now).Select(p => p.EffectiveAt).ToListAsync());
        floors.AddRange(await db.SettingsVersions.AsNoTracking().Where(p => p.TenantId == tenantId && p.EffectiveAt <= now).Select(p => p.EffectiveAt).ToListAsync());
        floors.AddRange(await db.Tariffs.AsNoTracking().Where(p => p.TenantId == tenantId && p.ServiceCode == "EXPRESSO" && p.From <= now).Select(p => p.From).ToListAsync());
        return new DemoTenant(tag, tenantId, branches, clients, await ActorAsync($"ta.{tag}@exemplo.test", null), await ActorAsync($"os.{tag}@exemplo.test", null),
            await ActorAsync($"fi.{tag}@exemplo.test", null), service.Id, floors.Max());
    }

    private static Address Addr(BranchSpec b) => new()
    {
        Cep = b.Cep, Uf = b.Uf, Municipality = b.Municipality, Street = b.Street, Number = "100", District = "Centro",
    };
}
