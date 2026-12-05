using System.Text.Json;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Organizacao.Data;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Cadastros;

/// <summary>
/// Semente de demonstração do PK-03 (somente Development, chamada pelo seed-demo). Idempotente por código; dados
/// 100% fictícios: entregadores, veículos, áreas por filial, política de SLA, serviços, motivos, política da empresa,
/// endereço de cobrança e destinatários de exemplo.
/// </summary>
public static class CadastrosDemo
{
    public static async Task SeedAsync(AppDbContext db, Guid tenantId, IReadOnlyList<Guid> branchIds, IReadOnlyList<Guid> clientIds,
        TimeProvider clock)
    {
        var now = clock.GetUtcNow();
        var branches = await db.Branches.Where(b => b.TenantId == tenantId && branchIds.Contains(b.Id)).ToListAsync();
        var calendarId = branches[0].CalendarId;

        // Política da empresa (linha de base D01) se o provisionamento não a criou.
        if (!await db.SettingsVersions.AnyAsync(s => s.TenantId == tenantId))
        {
            db.SettingsVersions.Add(new SettingsVersion
            {
                TenantId = tenantId, Revision = 1, EffectiveAt = now, Reason = "Política inicial de demonstração",
                SettingsJson = JsonSerializer.Serialize(Organizacao.Provisioning.TenantProvisioner.DefaultSettings()),
            });
        }

        // Motivos (um por categoria; pausa de SLA usada pela política).
        (string Code, string Category, int Severity, string Label, string? Public)[] reasons =
        [
            ("AUSENTE", "delivery", 2, "Destinatário ausente", "Destinatário ausente"),
            ("ENDERECO-INCORRETO", "delivery", 3, "Endereço incorreto", "Endereço não localizado"),
            ("COLETA-NAO-PRONTA", "pickup", 2, "Carga não estava pronta", "Coleta reagendada"),
            ("RECUSA", "return", 3, "Recusa no recebimento", "Recusada pelo destinatário"),
            ("AGUARDA-CLIENTE", "sla", 1, "Aguardando retorno do cliente", "Aguardando seu retorno"),
            ("AVARIA", "custody", 4, "Avaria na custódia", null),
        ];
        foreach (var r in reasons)
        {
            if (await db.Reasons.AnyAsync(x => x.TenantId == tenantId && x.Code == r.Code)) continue;
            var reason = new Reason
            {
                Id = Guid.CreateVersion7(), TenantId = tenantId, Code = r.Code, Revision = 1, Category = r.Category, Severity = r.Severity,
                Label = r.Label, PublicLabel = r.Public, RequiresEvidence = r.Severity >= 3, BlocksProgress = r.Category == "sla",
            };
            db.Reasons.Add(reason);
            db.ReasonHistory.Add(new ReasonHistory
            {
                Id = Guid.CreateVersion7(), TenantId = tenantId, ReasonId = reason.Id, Code = reason.Code, Revision = 1,
                Category = reason.Category, Severity = reason.Severity, Label = reason.Label, PublicLabel = reason.PublicLabel,
                RequiresEvidence = reason.RequiresEvidence, BlocksProgress = reason.BlocksProgress, Active = true,
                ChangeReason = "Cadastro de demonstração", CreatedAt = now,
            });
        }
        await db.SaveChangesAsync();

        // Política de SLA (D01: 480 minutos úteis, alerta 120) e serviços.
        var policy = await db.SlaPolicies.FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Code == "SLA-PADRAO");
        if (policy is null)
        {
            policy = new SlaPolicy
            {
                TenantId = tenantId, Code = "SLA-PADRAO", Revision = 1, CalendarId = calendarId, Minutes = 480, Mode = "business",
                AlertMinutes = 120, PauseCodes = ["AGUARDA-CLIENTE"], EffectiveAt = now,
            };
            db.SlaPolicies.Add(policy);
            await db.SaveChangesAsync();
        }
        (string Code, string Name, string Kind, decimal Vol, decimal Ship, decimal M3, int Max)[] services =
        [
            ("EXPRESSO", "Expresso no dia", "both", 30m, 300m, 2m, 20),
            ("ECONOMICO", "Econômico", "delivery", 15m, 150m, 1m, 10),
            ("COLETA-PROGRAMADA", "Coleta programada", "pickup", 50m, 1000m, 5m, 100),
        ];
        foreach (var s in services)
        {
            if (await db.ServiceVersions.AnyAsync(x => x.TenantId == tenantId && x.Code == s.Code)) continue;
            db.ServiceVersions.Add(new ServiceVersion
            {
                TenantId = tenantId, Code = s.Code, Name = s.Name, Revision = 1, Kind = s.Kind, MaxVolumeKg = s.Vol, MaxShipmentKg = s.Ship,
                MaxCubicM = s.M3, MaxVolumes = s.Max, ContactRequired = s.Kind != "pickup", ProofKinds = ["signature", "photo"],
                MaxAttempts = 3, SlaPolicyId = policy.Id, EffectiveAt = now,
            });
        }

        // Por filial: área geral do município (prefixo de 3 dígitos do CEP), entregadores, veículos e janela de amanhã.
        var i = 0;
        foreach (var b in branches.OrderBy(b => branchIds.ToList().IndexOf(b.Id)))
        {
            i++;
            var prefix = b.Address.Cep[..3];
            if (!await db.Areas.AnyAsync(a => a.TenantId == tenantId && a.BranchId == b.Id))
            {
                db.Areas.Add(new Area
                {
                    TenantId = tenantId, BranchId = b.Id, Uf = b.Address.Uf, Municipality = b.Address.Municipality,
                    FirstCep = prefix + "00000", LastCep = prefix + "99999",
                });
            }
            var courierCode = $"ENT-{b.Code}";
            var courier = await db.Couriers.FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Code == courierCode);
            if (courier is null)
            {
                courier = new Courier { TenantId = tenantId, Code = courierCode, Name = $"Entregador Fictício {i}", Phone = $"+55119000000{i:00}" };
                db.Couriers.Add(courier);
                await db.SaveChangesAsync();
                db.CourierBranches.Add(new CourierBranch { TenantId = tenantId, CourierId = courier.Id, BranchId = b.Id, CreatedAt = now });
                var tomorrow = now.UtcDateTime.Date.AddDays(1).AddHours(11);
                db.Availabilities.Add(new Availability
                {
                    TenantId = tenantId, BranchId = b.Id, CourierId = courier.Id, StartAt = new DateTimeOffset(tomorrow, TimeSpan.Zero),
                    EndAt = new DateTimeOffset(tomorrow.AddHours(9), TimeSpan.Zero), Kind = "available",
                });
            }
            var vehicleCode = $"VAN-{b.Code}";
            if (!await db.Vehicles.AnyAsync(v => v.TenantId == tenantId && v.Code == vehicleCode))
            {
                db.Vehicles.Add(new Vehicle
                {
                    TenantId = tenantId, BranchId = b.Id, Code = vehicleCode, Kind = "van", Plate = $"DEM{i}A{i:00}"[..7], Kg = 800m, CubicM = 6.5m,
                    Packages = 120,
                });
            }
            await db.SaveChangesAsync();
        }

        // Clientes: endereço e e-mail de cobrança; um destinatário de exemplo por cliente.
        foreach (var clientId in clientIds)
        {
            var client = await db.Clients.SingleAsync(c => c.Id == clientId);
            var home = branches.Single(b => b.Id == client.DefaultBranchId);
            client.BillingEmail ??= $"cobranca.{client.Code.ToLowerInvariant()}@exemplo.test";
            client.BillingAddress ??= new Address
            {
                Cep = home.Address.Cep, Uf = home.Address.Uf, Municipality = home.Address.Municipality, Street = "Rua Fictícia da Cobrança",
                Number = "50", District = "Centro",
            };
            if (!await db.Recipients.AnyAsync(r => r.TenantId == tenantId && r.ClientId == clientId))
            {
                var recipientId = Guid.CreateVersion7();
                var addressId = Guid.CreateVersion7();
                db.Recipients.Add(new Recipient
                {
                    Id = recipientId, TenantId = tenantId, ClientId = clientId, Name = "Destinatária Fictícia", ExternalRef = "DEMO-1",
                    Email = $"destinataria.{client.Code.ToLowerInvariant()}@exemplo.test", DefaultAddressId = addressId,
                });
                db.RecipientAddresses.Add(new RecipientAddress
                {
                    Id = addressId, TenantId = tenantId, ClientId = clientId, RecipientId = recipientId, Label = "Principal",
                    Address = new Address
                    {
                        Cep = home.Address.Cep[..3] + "10100", Uf = home.Address.Uf, Municipality = home.Address.Municipality,
                        Street = "Avenida Fictícia", Number = "1000", District = "Centro",
                    },
                });
            }
        }
        await db.SaveChangesAsync();
    }
}
