using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Auditoria.Retention;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LogiFlow.Api.Modules.Tarifas;

/// <summary>
/// PK-05 · M07 (tarifas, simulação e ajustes). Contratos estáveis em <c>Contracts.cs</c>: <see cref="ITariffCalculator"/>
/// (puro) e <see cref="IPricingService"/> (resolução e snapshot no aceite). <see cref="IShipmentPricingProbe"/> fica
/// fechado até o PK-04 registrar a implementação real (a última registrada prevalece).
/// </summary>
public static class TarifasModule
{
    public static void Add(IServiceCollection services)
    {
        services.AddSingleton<ITariffCalculator, TariffCalculator>();
        services.AddScoped<TarifasService>();
        services.AddScoped<PricingService>();
        services.AddScoped<IPricingService>(sp => sp.GetRequiredService<PricingService>());
        services.TryAddScoped<IShipmentPricingProbe, ClosedShipmentPricingProbe>();
    }

    /// <summary>
    /// M24: tarifas não guardam dados pessoais (sem fonte IPersonalDataSource). A cotação administrativa é expurgada
    /// após o TTL operacional (dicionário billing.quote).
    /// </summary>
    public static void AddPrivacyExtensions(IServiceCollection services)
    {
        services.AddSingleton<IRetentionPolicy, QuoteRetention>();
    }
}

/// <summary>billing.quote: cotação vencida (15 min) sem valor operacional; o snapshot do aceite não depende dela.</summary>
public sealed class QuoteRetention : IRetentionPolicy
{
    public string Category => "tarifas.cotacao";
    public string Label => "Cotações administrativas vencidas";
    public string Module => "M07";
    public int DefaultDays => 1;
    public string Effect => "Apaga cotações vencidas; o preço aceito fica no snapshot da encomenda.";

    public async Task<IReadOnlyList<RetentionCandidate>> DueAsync(AppDbContext db, Guid tenantId, DateTimeOffset now, DateTimeOffset cutoff,
        int limit, CancellationToken ct) =>
        await db.Quotes.AsNoTracking().Where(q => q.TenantId == tenantId && q.ExpiresAt < cutoff)
            .OrderBy(q => q.ExpiresAt).Take(limit)
            .Select(q => new RetentionCandidate(q.Id, q.ClientId, q.BranchId)).ToListAsync(ct);

    public async Task PurgeAsync(AppDbContext db, Guid tenantId, RetentionCandidate candidate, CancellationToken ct)
    {
        await db.Quotes.Where(q => q.TenantId == tenantId && q.Id == candidate.Id).ExecuteDeleteAsync(ct);
    }
}
