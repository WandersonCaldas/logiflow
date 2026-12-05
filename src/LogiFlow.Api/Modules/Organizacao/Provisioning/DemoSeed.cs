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

        foreach (var spec in Tenants)
        {
            var b0 = spec.Branches[0];
            ProvisionResult p;
            await using (var pdb = OrgCommands.MigratorDb(ds, clock))
            {
                p = await TenantProvisioner.ProvisionAsync(pdb, new ProvisionRequest(
                    spec.Slug, spec.LegalName, spec.DisplayName, Cnpj(spec.CnpjBase), "pt-BR", null,
                    b0.Code, b0.Name, "America/Sao_Paulo", Addr(b0), "PRINCIPAL", $"Depósito {b0.Name}", "Triagem A"),
                    clock, issueInvite: false);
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
            await Cadastros.CadastrosDemo.SeedAsync(db, tenantId, branchIds, clientIds, clock);
            // PK-05 · tarifa geral publicada por serviço (exemplo do M07, D03).
            await Tarifas.TarifasDemo.SeedAsync(db, tenantId, clock);

            await tx.CommitAsync();
        }

        await stdout.WriteLineAsync("Semente de demonstração aplicada (dados fictícios). Contas:");
        foreach (var l in lines) await stdout.WriteLineAsync("  " + l);
        await stdout.WriteLineAsync($"Senha: a definida em {PasswordEnv} ou no segredo de desenvolvimento {PasswordSecret}.");
        await stdout.FlushAsync();
        log.LogInformation("Semente de demonstração aplicada");
        return 0;
    }

    private static Address Addr(BranchSpec b) => new()
    {
        Cep = b.Cep, Uf = b.Uf, Municipality = b.Municipality, Street = b.Street, Number = "100", District = "Centro",
    };
}
