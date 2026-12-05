using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Acesso.Data;
using LogiFlow.Api.Modules.Organizacao.Data;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Organizacao.Provisioning;

/// <summary>Pedido de provisionamento de tenant (RN-03-01). Sem segredos: o convite é gerado aqui.</summary>
public sealed record ProvisionRequest(
    string Slug, string LegalName, string DisplayName, string? TaxId, string Locale, string? AdminEmail,
    string BranchCode, string BranchName, string Timezone, Address BranchAddress,
    string DepotCode, string DepotName, string SortingLabel);

/// <summary>
/// Referências do tenant provisionado. <see cref="InviteCode"/> só existe na criação inédita (exibido uma vez);
/// repetição devolve apenas as referências, sem reexibir o convite.
/// </summary>
public sealed record ProvisionResult(Guid TenantId, Guid BranchId, Guid DepotId, Guid? InviteId, string? InviteCode, bool Created);

/// <summary>Falha de provisionamento com mensagem segura (sem tokens ou dados pessoais).</summary>
public sealed class ProvisioningException(string message) : Exception(message);

/// <summary>
/// RN-03-01: cria, numa única transação, empresa ativa, perfis-base, primeira filial, depósito padrão, calendário e
/// configuração inicial de M25 e o convite de uso único do primeiro TA (vínculo pendente). Idempotente por slug:
/// lock consultivo sobre o slug, UNIQUE em org.tenant.slug e registro do hash canônico do pedido em sys.idempotency.
/// Usa o contexto do papel migrator (rotina restrita de container), nunca o runtime HTTP.
/// </summary>
public static class TenantProvisioner
{
    public const string Action = "organizacao.tenant.provision";
    public const string ServiceActor = "bootstrap";
    public static readonly TimeSpan InviteTtl = TimeSpan.FromHours(48);

    /// <summary>Padrões iniciais de M25 (SettingsInput) conforme baseline de docs/planejamento/decisoes.md.</summary>
    public static object DefaultSettings() => new
    {
        schema = "settings-input",
        schemaVersion = 1,
        allowCoverageException = false,
        redeliveryRequestHours = 48,
        maxExtraAttempts = 1,
        maxBackdateHours = 72,
        billingTrigger = "completion",
        bulkLimit = 500,
        travelFactor = "1.30",
        travelSpeedKmh = "22.00",
        defaultStopMinutes = 8,
    };

    /// <summary>Valida e normaliza o pedido (lança ProblemException com campo inválido).</summary>
    public static ProvisionRequest Normalize(ProvisionRequest r, bool requireAdmin) => r with
    {
        Slug = OrgValidation.Slug("slug", r.Slug),
        LegalName = OrgValidation.Text("legal-name", r.LegalName),
        DisplayName = OrgValidation.Text("display-name", r.DisplayName),
        TaxId = string.IsNullOrWhiteSpace(r.TaxId) ? null : OrgValidation.TaxId("tax-id", r.TaxId),
        Locale = r.Locale is "pt-BR" or "en-US" or "es" ? r.Locale : throw Errors.Field("locale", "invalido", "Idioma não suportado."),
        AdminEmail = requireAdmin || !string.IsNullOrWhiteSpace(r.AdminEmail) ? OrgValidation.Email("admin-email", r.AdminEmail) : null,
        BranchCode = OrgValidation.Code("branch-code", r.BranchCode),
        BranchName = OrgValidation.Text("branch-name", r.BranchName),
        Timezone = OrgValidation.Timezone("timezone", r.Timezone),
        BranchAddress = OrgValidation.Address("address", new AddressInput(
            r.BranchAddress.Cep, r.BranchAddress.Uf, r.BranchAddress.Municipality, r.BranchAddress.IbgeCode,
            r.BranchAddress.Street, r.BranchAddress.Number, r.BranchAddress.Complement, r.BranchAddress.District,
            null, null)),
        DepotCode = OrgValidation.Code("depot-code", r.DepotCode),
        DepotName = OrgValidation.Text("depot-name", r.DepotName),
        SortingLabel = OrgValidation.Text("sorting-label", r.SortingLabel),
    };

    /// <summary>Chave estável derivada do slug (registro de replay do provisionamento).</summary>
    public static Guid KeyFor(string slug)
    {
        var h = SHA256.HashData(Encoding.UTF8.GetBytes("provision:" + slug));
        return new Guid(h.AsSpan(0, 16));
    }

    /// <param name="db">Contexto do papel migrator (rotina restrita).</param>
    /// <param name="issueInvite">Falso apenas na semente de demonstração, que cria contas fictícias diretamente.</param>
    /// <param name="beforeCommit">Ponto de injeção de falha para testes de reversão (TE-03-01).</param>
    public static async Task<ProvisionResult> ProvisionAsync(AppDbContext db, ProvisionRequest request, TimeProvider clock,
        bool issueInvite = true, Func<Task>? beforeCommit = null, CancellationToken ct = default)
    {
        var req = Normalize(request, requireAdmin: issueInvite);
        var hash = Idempotency.HashOf(Action, new { req, issueInvite });

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Serializa provisionamentos concorrentes do mesmo slug (NT-06).
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"provision:" + req.Slug}, 0))", ct);

        var existing = await db.Tenants.AsNoTracking().Where(t => t.Slug == req.Slug).Select(t => (Guid?)t.Id).SingleOrDefaultAsync(ct);
        if (existing is { } tenantId)
        {
            var record = await db.Idempotency.AsNoTracking()
                .SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Action == Action && x.Key == KeyFor(req.Slug), ct);
            if (record is null || record.RequestHash != hash)
                throw new ProvisioningException("O slug já está em uso por um tenant provisionado com outros dados.");
            var refs = JsonSerializer.Deserialize<Refs>(record.ResultRef!, JsonDefaults.Web)!;
            await tx.CommitAsync(ct);
            return new ProvisionResult(tenantId, refs.BranchId, refs.DepotId, refs.InviteId, null, false);
        }

        var now = clock.GetUtcNow();
        var tenant = new Tenant
        {
            Id = Guid.CreateVersion7(), Slug = req.Slug, LegalName = req.LegalName, DisplayName = req.DisplayName,
            TaxId = req.TaxId, Locale = req.Locale, Active = true,
        };
        db.Tenants.Add(tenant);

        var calendar = new Calendar
        {
            Id = Guid.CreateVersion7(), TenantId = tenant.Id, Code = "PADRAO", Name = "Dias úteis 08h–18h",
            Weekdays = Enumerable.Range(1, 5).Select(d => new DayWindows { Weekday = d, Windows = [new TimeWindow()] }).ToList(),
            EffectiveAt = now, Reason = "Padrão inicial do provisionamento",
        };
        db.Calendars.Add(calendar);

        db.SettingsVersions.Add(new SettingsVersion
        {
            TenantId = tenant.Id, EffectiveAt = now, Reason = "Padrão inicial do provisionamento",
            SettingsJson = JsonSerializer.Serialize(DefaultSettings(), JsonDefaults.Web),
        });

        var roles = new Dictionary<string, Guid>();
        foreach (var baseCode in CapabilityCatalog.AdminRoles.Concat(CapabilityCatalog.ClientRoles))
        {
            var name = BaseRoleTemplates.Names[baseCode];
            var role = new Role
            {
                Id = Guid.CreateVersion7(), TenantId = tenant.Id, Name = name, NameNorm = name.ToLowerInvariant(),
                Realm = CapabilityCatalog.ClientRoles.Contains(baseCode) ? "client" : "admin", BuiltIn = true, BaseCode = baseCode,
                Permissions = [.. CapabilityCatalog.ForBaseRole(baseCode)], TemplateVersion = BaseRoleTemplates.Version,
            };
            db.Roles.Add(role);
            roles[baseCode] = role.Id;
        }

        var branch = new Branch
        {
            Id = Guid.CreateVersion7(), TenantId = tenant.Id, Code = req.BranchCode, Name = req.BranchName,
            Timezone = req.Timezone, Address = req.BranchAddress, CalendarId = calendar.Id, Active = true,
        };
        db.Branches.Add(branch);
        var depot = new Depot
        {
            Id = Guid.CreateVersion7(), TenantId = tenant.Id, BranchId = branch.Id, Code = req.DepotCode, Name = req.DepotName,
            Address = Clone(req.BranchAddress), SortingLabel = req.SortingLabel, Active = true,
        };
        db.Depots.Add(depot);

        Guid? inviteId = null;
        string? code = null;
        if (issueInvite)
        {
            code = OpaqueTokens.NewHumanCode();
            var invite = new Challenge
            {
                Id = Guid.CreateVersion7(), Kind = "invite", TokenHash = OpaqueTokens.Hash(OpaqueTokens.NormalizeHumanCode(code)),
                TenantId = tenant.Id, RoleId = roles["TA"], AllBranches = true, BranchIds = [branch.Id],
                EmailNorm = req.AdminEmail, Delivery = "manual", Reason = "Primeiro administrador (provisionamento)",
                CreatedAt = now, ExpiresAt = now + InviteTtl,
            };
            db.Challenges.Add(invite);
            inviteId = invite.Id;
        }

        var refs2 = new Refs(branch.Id, depot.Id, inviteId);
        db.Idempotency.Add(new IdempotencyRecord
        {
            Id = Guid.CreateVersion7(), TenantId = tenant.Id, ActorId = Guid.Empty, Action = Action, Key = KeyFor(req.Slug),
            RequestHash = hash, ResultRef = JsonSerializer.Serialize(refs2, JsonDefaults.Web), ResultCode = 201,
            // Registro durável: a invariante final é UNIQUE(slug); o hash permite validar repetições.
            CreatedAt = now, ExpiresAt = now.AddYears(100),
        });

        db.Audit.Add(new AuditEntry
        {
            Id = Guid.CreateVersion7(), TenantId = tenant.Id, BranchId = branch.Id, ServiceActor = ServiceActor,
            ResourceType = "tenant", ResourceId = tenant.Id, Action = Action, Outcome = "success", OccurredAt = now,
            ChangesJson = JsonSerializer.Serialize(new object[]
            {
                new { field = "slug", after = req.Slug },
                new { field = "branchId", after = branch.Id.ToString() },
                new { field = "depotId", after = depot.Id.ToString() },
                new { field = "calendarId", after = calendar.Id.ToString() },
                new { field = "roles", after = string.Join(',', roles.Keys) },
                new { field = "inviteId", after = inviteId?.ToString() },
            }, JsonDefaults.Web),
            Reason = "Provisionamento por rotina restrita",
        });

        await db.SaveChangesAsync(ct);
        if (beforeCommit is not null) await beforeCommit();
        await tx.CommitAsync(ct);
        return new ProvisionResult(tenant.Id, branch.Id, depot.Id, inviteId, code, true);
    }

    private static Address Clone(Address a) => new()
    {
        Cep = a.Cep, Uf = a.Uf, Municipality = a.Municipality, IbgeCode = a.IbgeCode, Street = a.Street, Number = a.Number,
        Complement = a.Complement, District = a.District, Lat = a.Lat, Lng = a.Lng,
    };

    private sealed record Refs(Guid BranchId, Guid DepotId, Guid? InviteId);
}
