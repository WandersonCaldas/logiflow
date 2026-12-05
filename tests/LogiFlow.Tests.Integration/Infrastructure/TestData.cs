using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Acesso.Data;
using LogiFlow.Api.Modules.Organizacao.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LogiFlow.Tests.Integration.Infrastructure;

/// <summary>Tenant fictício com duas filiais, dois depósitos, dois clientes e os perfis-base.</summary>
public sealed record TenantSeed(
    Guid TenantId, string Slug, Guid CalendarId, Guid BranchA, Guid BranchB, Guid DepotA, Guid DepotB,
    Guid Client1, Guid Client2, IReadOnlyDictionary<string, Guid> Roles);

/// <summary>
/// Preparação direta de dados (papel migrator, BYPASSRLS) — apenas Arrange dos testes. O comportamento sob teste
/// sempre passa pela API/runtime com RLS. Dados 100% fictícios.
/// </summary>
public sealed class TestData(NpgsqlDataSource migrator, TimeProvider clock)
{
    public const string Password = "senha-ficticia-segura-123";
    private static readonly PasswordService Passwords = new();
    private static readonly Lazy<string> PasswordHash = new(() => Passwords.Hash(Password));

    private AppDbContext Db()
    {
        var b = new DbContextOptionsBuilder<AppDbContext>();
        Database.Configure(b, migrator);
        return new AppDbContext(b.Options, clock);
    }

    public async Task<TenantSeed> TenantAsync(string? slug = null)
    {
        slug ??= "t" + Guid.NewGuid().ToString("N")[..10];
        await using var db = Db();
        var tenant = new Tenant { Slug = slug, LegalName = $"Transportes {slug} Ltda (fictícia)", DisplayName = $"Transportes {slug}" };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();
        var cal = new Calendar
        {
            TenantId = tenant.Id, Code = "PADRAO", Name = "Dias úteis 08h–18h", EffectiveAt = clock.GetUtcNow(),
            Weekdays = Enumerable.Range(1, 5).Select(d => new DayWindows { Weekday = d, Windows = [new TimeWindow()] }).ToList(),
        };
        db.Calendars.Add(cal);
        await db.SaveChangesAsync();
        var a = new Branch { TenantId = tenant.Id, Code = "CTR", Name = "Filial Centro", CalendarId = cal.Id, Address = Addr("Rua Fictícia A") };
        var b = new Branch { TenantId = tenant.Id, Code = "NRT", Name = "Filial Norte", CalendarId = cal.Id, Address = Addr("Rua Fictícia B") };
        db.Branches.AddRange(a, b);
        await db.SaveChangesAsync();
        var da = new Depot { TenantId = tenant.Id, BranchId = a.Id, Code = "D1", Name = "Depósito Centro", SortingLabel = "Triagem 1", Address = Addr("Rua Fictícia A") };
        var dbb = new Depot { TenantId = tenant.Id, BranchId = b.Id, Code = "D1", Name = "Depósito Norte", SortingLabel = "Triagem 1", Address = Addr("Rua Fictícia B") };
        var c1 = new Client { Id = Guid.CreateVersion7(), TenantId = tenant.Id, Code = "C1", Name = "Loja Exemplo Um", PortalEnabled = true, DefaultBranchId = a.Id };
        var c2 = new Client { Id = Guid.CreateVersion7(), TenantId = tenant.Id, Code = "C2", Name = "Loja Exemplo Dois", PortalEnabled = true, DefaultBranchId = b.Id };
        db.Depots.AddRange(da, dbb);
        db.Clients.AddRange(c1, c2);
        // Filial padrão e vínculo no mesmo commit (FK diferível fk_client_default_branch_link, PK-03).
        db.ClientBranches.AddRange(
            new ClientBranch { TenantId = tenant.Id, ClientId = c1.Id, BranchId = a.Id, CreatedAt = clock.GetUtcNow() },
            new ClientBranch { TenantId = tenant.Id, ClientId = c2.Id, BranchId = b.Id, CreatedAt = clock.GetUtcNow() });
        await db.SaveChangesAsync();
        var roles = new Dictionary<string, Guid>();
        foreach (var code in CapabilityCatalog.AdminRoles.Concat(CapabilityCatalog.ClientRoles))
        {
            var name = BaseRoleTemplates.Names[code];
            var role = new Role
            {
                TenantId = tenant.Id, Name = name, NameNorm = name.ToLowerInvariant(), BuiltIn = true, BaseCode = code,
                Realm = CapabilityCatalog.ClientRoles.Contains(code) ? "client" : "admin",
                Permissions = [.. CapabilityCatalog.ForBaseRole(code)], TemplateVersion = BaseRoleTemplates.Version,
            };
            db.Roles.Add(role);
            roles[code] = role.Id = Guid.CreateVersion7();
        }
        await db.SaveChangesAsync();
        return new TenantSeed(tenant.Id, slug, cal.Id, a.Id, b.Id, da.Id, dbb.Id, c1.Id, c2.Id, roles);
    }

    public async Task<Guid> AccountAsync(string email, bool withTotpSecret = false, string? totpProtected = null)
    {
        await using var db = Db();
        var acc = new UserAccount
        {
            EmailNorm = email.ToLowerInvariant(), Name = "Pessoa " + email.Split('@')[0], PasswordHash = PasswordHash.Value,
            TotpSecret = withTotpSecret ? totpProtected : null,
        };
        db.Accounts.Add(acc);
        await db.SaveChangesAsync();
        return acc.Id;
    }

    /// <summary>Vínculo: interno com filiais explícitas (ou todas), ou de cliente.</summary>
    public async Task<Guid> MembershipAsync(Guid accountId, TenantSeed t, string roleCode, Guid[]? branches = null,
        bool allBranches = false, Guid? clientId = null)
    {
        await using var db = Db();
        var m = new Membership
        {
            TenantId = t.TenantId, AccountId = accountId, RoleId = t.Roles[roleCode], ClientId = clientId, AllBranches = allBranches,
        };
        db.Memberships.Add(m);
        await db.SaveChangesAsync();
        foreach (var b in branches ?? [])
            db.MembershipBranches.Add(new MembershipBranch { TenantId = t.TenantId, MembershipId = m.Id, BranchId = b, CreatedAt = clock.GetUtcNow() });
        await db.SaveChangesAsync();
        return m.Id;
    }

    /// <summary>Conta + vínculo em um passo; retorna (conta, vínculo, e-mail).</summary>
    public async Task<(Guid Account, Guid Membership, string Email)> UserAsync(TenantSeed t, string roleCode,
        Guid[]? branches = null, bool allBranches = false, Guid? clientId = null)
    {
        var email = $"{roleCode.ToLowerInvariant()}.{Guid.NewGuid():N}@exemplo.test";
        var acc = await AccountAsync(email);
        var m = await MembershipAsync(acc, t, roleCode, branches, allBranches, clientId);
        return (acc, m, email);
    }

    public async Task ExecuteAsync(Func<AppDbContext, Task> work)
    {
        await using var db = Db();
        await work(db);
        await db.SaveChangesAsync();
    }

    private static Address Addr(string street) => new()
    {
        Cep = "01001000", Uf = "SP", Municipality = "São Paulo", Street = street, Number = "100", District = "Centro",
    };
}
