using System.Text.Json.Nodes;
using LogiFlow.Api.Modules.Operacao;

namespace LogiFlow.Api.Modules.Indicadores;

/// <summary>
/// SlaView (projecoes.md): V + B + C + clock{shipmentId,pickupId,policyId,startsAt,originalDueAt,effectiveDueAt,completedAt,
/// timezone,status} + pauseReason?, remainingMinutes. Acréscimos de leitura para a tela TL-20-01: kind (pickup/delivery),
/// code (rastreio ou referência da coleta), serviceId, pausedAt, pauseReasonCode, pausedMinutes (congelados) e
/// pauseMinutes (duração corrente da pausa aberta).
/// </summary>
public sealed record SlaView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid ClientId,
    Guid? ShipmentId, Guid? PickupId, Guid PolicyId, DateTimeOffset StartsAt, DateTimeOffset OriginalDueAt, DateTimeOffset EffectiveDueAt,
    DateTimeOffset? CompletedAt, string Timezone, string Status, string? PauseReason, int RemainingMinutes,
    string Kind, string Code, Guid ServiceId, DateTimeOffset? PausedAt, string? PauseReasonCode, int PausedMinutes, int? PauseMinutes,
    DateTimeOffset? CanceledAt);

/// <summary>EP-20-05 · reasonCode do M25 (categoria sla) permitido pela política fixada no relógio.</summary>
public sealed record SlaPauseInput(string? ReasonCode, string? Reason);

/// <summary>EP-20-06.</summary>
public sealed record SlaResumeInput(string? Reason);

/// <summary>Metric (projecoes.md): value nulo quando denominador zero; detailUrl com filtros coerentes.</summary>
public sealed record Metric(string Key, string Label, decimal? Value, long? Numerator, long? Denominator, string Unit, string? DetailUrl);

public sealed record PendingItem(string Kind, int Count, string Url);

/// <summary>Dashboard (EP-20-07). Acréscimo: from/to efetivos (datas locais) do recorte aplicado.</summary>
public sealed record Dashboard(DateTimeOffset UpdatedAt, IReadOnlyList<Metric> Metrics, IReadOnlyList<PendingItem> Pending,
    IReadOnlyList<EventView> Recent, DateOnly From, DateOnly To);

/// <summary>ClientDashboard (EP-20-08).</summary>
public sealed record ClientDashboard(DateTimeOffset UpdatedAt, IReadOnlyList<Metric> Metrics, IReadOnlyList<PendingItem> Pending,
    IReadOnlyList<ClientEventView> Recent, DateOnly From, DateOnly To);

/// <summary>ReportFilter (tipos.md). Campos aceitos dependem do tipo (relatorios.md); fora da família → 400.</summary>
public sealed record ReportFilter(
    DateOnly? From = null, DateOnly? To = null, Guid? BranchId = null, Guid? ClientId = null, Guid? ServiceId = null, string? Status = null,
    Guid? CourierId = null, string? DateBasis = null, string? Kind = null);

/// <summary>EP-20-10/12 · format csv/xlsx.</summary>
public sealed record ExportInput(string? Format, ReportFilter? Filters);
