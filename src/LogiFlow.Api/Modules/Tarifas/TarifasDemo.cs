using LogiFlow.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Tarifas;

/// <summary>
/// Semente de demonstração do PK-05 (somente Development, chamada pelo seed-demo após o PK-03). Idempotente: uma tarifa
/// geral publicada por serviço demonstrativo, com os valores do exemplo do TE-07-01 (D03: sem extras cobrados por
/// padrão; o extra de exemplo só se aplica quando solicitado). Dados fictícios.
/// </summary>
public static class TarifasDemo
{
    public static async Task SeedAsync(AppDbContext db, Guid tenantId, TimeProvider clock)
    {
        var now = clock.GetUtcNow();
        var current = (await db.ServiceVersions.AsNoTracking().Where(s => s.TenantId == tenantId && s.EffectiveAt <= now).ToListAsync())
            .GroupBy(s => s.Code).Select(g => g.OrderByDescending(s => s.EffectiveAt).First()).ToList();
        var bands = new List<TariffBandDef>
        {
            new(0m, 10m, 12m, 12m, 2m, 2m),
            new(10m, 30m, 30m, 30m, 10m, 1.5m),
            new(30m, null, 55m, 55m, 30m, 1.2m),
        };
        var extras = new List<TariffExtraDef> { new("SEGURO", "Seguro adicional", 1m), new("AGENDADA", "Entrega agendada", 5m) };
        foreach (var s in current)
        {
            if (await db.Tariffs.AnyAsync(t => t.TenantId == tenantId && t.ServiceCode == s.Code)) continue;
            db.Tariffs.Add(new Tariff
            {
                TenantId = tenantId, Name = $"Tabela geral {s.Name}", ServiceId = s.Id, ServiceCode = s.Code, From = now, VolumetricFactor = 300m,
                BandsJson = TariffText.Json(bands), ExtrasJson = TariffText.Json(extras), Revision = 1, Status = TariffStatus.Published,
                PublishedAt = now, PublishReason = "Tabela de demonstração (dados fictícios)",
            });
        }
        await db.SaveChangesAsync();
    }
}
