using LogiFlow.Api.Infrastructure.Http;

namespace LogiFlow.Api.Modules.Tarifas;

// =====================================================================================================================
// Contratos estáveis do PK-05 para PK-04 (aceite de coletas e encomendas) e PK-10 (faturamento). Todas as consultas
// rodam no escopo RLS da unidade de trabalho corrente. O cálculo é puro (ITariffCalculator); IPricingService resolve
// a versão publicada vigente e grava o snapshot no aceite, na transação do chamador.
//
// Ramos produtivos fechados até a integração real:
//  - IShipmentPricingProbe (PK-04): sem implementação registrada nenhuma encomenda é encontrada (EP-07-06 → 404).
//  - IInvoicedAdjustmentSink (PK-10): sem implementação, ajuste de encomenda faturada é recusado (409).
// =====================================================================================================================

/// <summary>Cálculo puro e determinístico (RN-07-02). Mesma entrada → mesma composição.</summary>
public interface ITariffCalculator
{
    PriceBreakdown Calculate(TariffRates rates, PriceInput input);
}

public sealed class TariffCalculator : ITariffCalculator
{
    public PriceBreakdown Calculate(TariffRates rates, PriceInput input) => TariffMath.Calculate(rates, input);
}

/// <summary>Versão de tarifa resolvida (RN-07-01), com os parâmetros congelados da versão.</summary>
public sealed record ResolvedTariff(
    Guid Id, string Name, int Revision, Guid ServiceId, string ServiceCode, Guid? BranchId, Guid? ClientId, Guid? AreaId,
    DateTimeOffset From, DateTimeOffset? Until, TariffRates Rates);

/// <summary>Pedido de preço: serviço (qualquer versão; a seleção usa o código estável), cliente, filial, área e carga.</summary>
public sealed record PricingRequest(Guid ServiceId, Guid ClientId, Guid BranchId, Guid? AreaId, PriceInput Input);

/// <summary>Preço calculado com a versão usada.</summary>
public sealed record PriceQuote(ResolvedTariff Tariff, PriceBreakdown Breakdown);

/// <summary>Preço explícito autorizado (D07/RN-07-01): supervisor (TA/OS) com motivo; dispensa tarifa.</summary>
public sealed record ExplicitPrice(decimal Amount, string Reason);

/// <summary>
/// Captura no aceite (RN-07-03). <paramref name="QuoteId"/>: cotação apresentada ao operador; divergência do cálculo
/// vigente → 409 com a composição atual (<see cref="PriceDivergenceException"/>). Repetir a captura para a mesma
/// encomenda devolve o snapshot existente (não recalcula).
/// </summary>
public sealed record PriceCaptureRequest(
    Guid ShipmentId, PricingRequest Pricing, DateTimeOffset AcceptedAt, Guid? QuoteId = null, ExplicitPrice? Explicit = null);

public interface IPricingService
{
    /// <summary>Versão publicada vigente no instante para o código do serviço, ou null (RN-07-01).</summary>
    Task<ResolvedTariff?> ResolveAsync(Guid serviceId, Guid clientId, Guid branchId, Guid? areaId, DateTimeOffset at, CancellationToken ct);

    /// <summary>Resolve e calcula. Sem tarifa → 422 TARIFA_AUSENTE.</summary>
    Task<PriceQuote> PriceAsync(PricingRequest request, DateTimeOffset at, CancellationToken ct);

    /// <summary>Grava (ou devolve o existente) o snapshot do preço da encomenda. Chamado pelo PK-04 no aceite.</summary>
    Task<PriceSnapshotView> CaptureAsync(PriceCaptureRequest request, CancellationToken ct);

    Task<PriceSnapshotView?> FindSnapshotAsync(Guid shipmentId, CancellationToken ct);
}

/// <summary>Encomenda vista pelo módulo de preço. <paramref name="Version"/> é o ETag da encomenda (subcomando de ajuste).</summary>
public sealed record PricedShipment(Guid Id, long Version, Guid BranchId, Guid ClientId, bool Invoiced);

/// <summary>PK-04 implementa: encomenda visível no escopo corrente, ou null.</summary>
public interface IShipmentPricingProbe
{
    Task<PricedShipment?> FindAsync(Guid shipmentId, CancellationToken ct);
}

/// <summary>Ramo fechado até o PK-04: nenhuma encomenda existe.</summary>
public sealed class ClosedShipmentPricingProbe : IShipmentPricingProbe
{
    public Task<PricedShipment?> FindAsync(Guid shipmentId, CancellationToken ct) => Task.FromResult<PricedShipment?>(null);
}

/// <summary>
/// PK-10 implementa: ajuste de encomenda já faturada vira ajuste/estorno em M21 (dupla decisão, D07). O PK-05 entrega o
/// delta já validado e o snapshot; a chave de requisição garante não duplicar o encargo.
/// </summary>
public interface IInvoicedAdjustmentSink
{
    Task<ChargeView> AdjustInvoicedAsync(PricedShipment shipment, PriceSnapshotView snapshot, decimal delta, string reason, Guid requestKey,
        CancellationToken ct);

    /// <summary>Replay idempotente (PK-10): encargo de ajuste já encaminhado ao faturamento, por ID; null se não for do sink.</summary>
    Task<ChargeView?> FindAsync(Guid chargeId, CancellationToken ct) => Task.FromResult<ChargeView?>(null);
}

/// <summary>409 com a composição atual autorizada quando a cotação informada diverge do cálculo vigente.</summary>
public sealed class PriceDivergenceException : ProblemException
{
    public PriceDivergenceException(QuoteView current)
        : base(409, "ESTADO_INVALIDO", "O preço vigente diverge da cotação informada. Confirme a nova composição.")
    {
        Current = current;
        Dependencies = [current];
    }

    public QuoteView Current { get; }
}
