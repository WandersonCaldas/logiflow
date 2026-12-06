using LogiFlow.Api.Modules.Cadastros;

namespace LogiFlow.Api.Modules.Operacao;

// =====================================================================================================================
// Contratos estáveis do PK-04 para os pacotes seguintes. Todos rodam na transação e no escopo RLS da unidade de trabalho
// corrente (requisição HTTP ou item de job do M23) e gravam evento, auditoria e outbox no mesmo commit do efeito.
//
//  - IShipmentCommands (PK-06 importação): criação idempotente por (cliente, referência normalizada). Repetir a mesma
//    entrada devolve a encomenda existente (Replayed = true); referência igual com conteúdo diferente → 409
//    REFERENCIA_DUPLICADA. Não exige Idempotency-Key (a chave durável é a referência do cliente).
//  - ICustodyLedger (PK-07 custódia completa, PK-09 entregas): transferência lógica de posse por volume com lock por
//    volume (IDs ordenados), transição validada, sequência por volume, projeção no volume, acesso de manejo por filial,
//    evento no livro da encomenda e recomputação do estado. Mesma origem + ação + volume não move duas vezes (409).
//  - IFleetReservations (PK-08 roteirização): índice comum de reserva de frota (ops.route_reservation) com exclusion
//    constraint por recurso; conflito → 409 RECURSO_RESERVADO. O PK-04 usa o originador "coleta"; o PK-08 acrescenta
//    a FK de ops.route e usa RouteId.
//  - ISlaClockService (PK-11 SLA completo): relógio iniciado no aceite com política/calendário fixados; o PK-11
//    acrescenta pausas e projeções sobre sla.clock sem reescrever o início.
// =====================================================================================================================

/// <summary>Encomenda a criar (portal administrativo, portal do cliente ou importação).</summary>
/// <param name="Channel">admin, client ou import.</param>
public sealed record ShipmentDraft(Guid ClientId, Guid BranchId, ShipmentInput Input, string Channel);

public sealed record ShipmentCreated(Guid Id, string TrackingCode, bool Replayed);

public interface IShipmentCommands
{
    /// <summary>Cria a encomenda (estado solicitada) com volumes e códigos opacos; idempotente por cliente + referência.</summary>
    Task<ShipmentCreated> CreateAsync(ShipmentDraft draft, CancellationToken ct);
}

/// <summary>
/// Holder sem PII (tipos.md). Id obrigatório para depósito, entregador e transferência. <paramref name="Label"/> é o
/// locationLabel (posição interna de triagem no depósito, PK-07).
/// </summary>
public sealed record HolderRef(string Kind, Guid? Id = null, Guid? BranchId = null, string? Label = null)
{
    public static readonly HolderRef None = new(HolderKinds.None);
}

/// <summary>
/// Pedido de movimento de posse. <paramref name="SourceType"/>/<paramref name="SourceId"/> identificam a operação de
/// origem (ex.: pickup + id da coleta); <paramref name="Action"/> é o verbo estável (pickup-collect, depot-receive...).
/// </summary>
public sealed record CustodyMove(
    IReadOnlyList<Guid> VolumeIds, HolderRef To, string Action, DateTimeOffset OccurredAt, string SourceType, Guid? SourceId,
    string? Reason = null, Guid? EvidenceId = null);

public sealed record MovementRecord(Guid MovementId, Guid VolumeId, Guid ShipmentId, long Sequence, HolderRef From, HolderRef To);

public interface ICustodyLedger
{
    /// <summary>
    /// Move todos os volumes ou nenhum (mesma transação). Transição inválida ou volume bloqueado em disputa (PK-07,
    /// RN-12-02) → 409 ESTADO_INVALIDO; ocorrido antes do último evento físico do volume → 400 /occurredAt retroativo.
    /// </summary>
    Task<IReadOnlyList<MovementRecord>> MoveAsync(CustodyMove move, CancellationToken ct);
}

/// <summary>Recurso reservado no intervalo semiaberto [start, end).</summary>
public sealed record ReservedResource(string Kind, Guid Id);

/// <summary>Exatamente um originador: <paramref name="RouteId"/> (PK-08) ou <paramref name="PickupId"/> (atribuição manual).</summary>
public sealed record FleetReservationRequest(
    Guid BranchId, Guid? RouteId, Guid? PickupId, Guid? ClientId, IReadOnlyList<ReservedResource> Resources, DateTimeOffset Start,
    DateTimeOffset End);

public interface IFleetReservations
{
    /// <summary>Reserva os recursos; sobreposição com reserva ativa do mesmo recurso → 409 RECURSO_RESERVADO.</summary>
    Task ReserveAsync(FleetReservationRequest request, CancellationToken ct);

    /// <summary>Libera as reservas ativas do originador; devolve quantas foram liberadas.</summary>
    Task<int> ReleaseAsync(Guid? pickupId, Guid? routeId, string reason, CancellationToken ct);
}

public interface ISlaClockService
{
    /// <summary>Inicia (ou devolve) o relógio da encomenda com a política do serviço vigente no aceite.</summary>
    Task<SlaClock> StartForShipmentAsync(Shipment shipment, ServiceSnapshot service, DateTimeOffset at, DateTimeOffset? explicitDueAt,
        CancellationToken ct);

    /// <summary>Inicia o relógio da coleta: prazo no fim da janela aceita (ou prazo explícito da exceção).</summary>
    Task<SlaClock> StartForPickupAsync(Pickup pickup, ServiceSnapshot service, DateTimeOffset at, DateTimeOffset? explicitDueAt,
        CancellationToken ct);

    Task CompleteAsync(Guid? shipmentId, Guid? pickupId, DateTimeOffset at, CancellationToken ct);

    Task CancelAsync(Guid? shipmentId, Guid? pickupId, DateTimeOffset at, CancellationToken ct);
}

// ---- PK-11 · extensão do relógio de SLA (pausas, risco e alerta), sem reescrever o início do PK-04
/// <summary>
/// Ganchos do relógio executados na mesma unidade de trabalho do comando dono: ao iniciar (limiar de risco calculado com a
/// política e o calendário fixados) e ao encerrar/cancelar (pausa aberta completada no instante de término, com novo prazo
/// efetivo registrado).
/// </summary>
public interface ISlaClockExtension
{
    void OnStarted(SlaClock clock, SlaPolicySnapshot policy, TimeZoneInfo zone);

    Task OnClosingAsync(SlaClock clock, DateTimeOffset at, CancellationToken ct);
}
// ---- fim PK-11
