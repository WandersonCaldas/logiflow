using System.Globalization;
using System.Text.Json.Nodes;
using LogiFlow.Api.Modules.Entregas;
using LogiFlow.Api.Modules.Operacao;

namespace LogiFlow.Api.Modules.Indicadores;

/// <summary>
/// Linha comum das projeções analíticas (mesma origem para página, painel e exportação). Cada tipo preenche só os campos
/// da sua família; <see cref="At"/> é o instante de corte (ordenação e paginação por chave na exportação).
/// </summary>
public sealed class ReportRecord
{
    public Guid Id { get; set; }
    public DateTimeOffset At { get; set; }
    public string? Ref { get; set; }
    public string? TrackingCode { get; set; }
    public DateTimeOffset? WindowStart { get; set; }
    public DateTimeOffset? WindowEnd { get; set; }
    public DateTimeOffset? CollectedAt { get; set; }
    public DateTimeOffset? OccurredAt { get; set; }
    public string? Status { get; set; }
    public int? Volumes { get; set; }
    public int? AttemptedVolumes { get; set; }
    public int? DeliveredVolumes { get; set; }
    public int? Attempts { get; set; }
    public string? Municipality { get; set; }
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid? CourierId { get; set; }
    public string? VolumeCode { get; set; }
    public DateTimeOffset? LastMovedAt { get; set; }
    public Guid? DepotId { get; set; }
    public string? HolderKind { get; set; }
    public string? Reason { get; set; }
    public string? PublicMessage { get; set; }
    public int? Severity { get; set; }
    public string? Kind { get; set; }
    public DateTimeOffset? StartsAt { get; set; }
    public DateTimeOffset? OriginalDueAt { get; set; }
    public DateTimeOffset? EffectiveDueAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public bool? OnTimeOriginal { get; set; }
    public bool? OnTimeEffective { get; set; }
    // financeiro (PK-10)
    public string? Number { get; set; }
    public DateOnly? PeriodFrom { get; set; }
    public DateOnly? PeriodTo { get; set; }
    public DateOnly? DueDate { get; set; }
    public decimal? BilledTotal { get; set; }
    public decimal? Balance { get; set; }
    public DateOnly? Competence { get; set; }
    public string? EventType { get; set; }
    public decimal? Base { get; set; }
    public decimal? Amount { get; set; }
    public Guid? SettlementId { get; set; }
}

public enum ColumnKind { Text, Id, Timestamp, Date, Int, Bool, Money }

/// <summary>Coluna estável v1. <see cref="Internal"/> = omitida no portal do cliente; <see cref="Capability"/> = mascarada sem o grant.</summary>
public sealed record ReportColumn(string Name, ColumnKind Kind, Func<ReportRecord, object?> Get, bool Internal = false, string? Capability = null);

/// <summary>Tipo de relatório (relatorios.md): corte, filtros por portal, situações aceitas, colunas e grants originais.</summary>
public sealed record ReportType(
    string Key, string Label, string Cut, string AdminCapability, string? ClientCapability, IReadOnlySet<string> Filters, IReadOnlyList<string> Statuses,
    IReadOnlyList<ReportColumn> Columns, bool Financial = false, bool Snapshot = false)
{
    /// <summary>Projeção registrada nas exportações (metadado do job).</summary>
    public string Projection => $"relatorio.{Key}.v1";

    public static readonly IReadOnlySet<string> InternalFilters = new HashSet<string> { "branchId", "clientId", "courierId" };

    public bool Allows(string filter, bool client) => Filters.Contains(filter) && !(client && InternalFilters.Contains(filter));

    public IReadOnlyList<ReportColumn> ColumnsFor(bool client) => client ? Columns.Where(c => !c.Internal).ToList() : Columns;
}

/// <summary>Catálogo analítico v1 (docs/operacao/relatorios.md). Colunas na mesma ordem em UI, CSV e XLSX.</summary>
public static class ReportCatalog
{
    public const int MaxExportRows = 100_000;

    private static ReportColumn T(string n, Func<ReportRecord, object?> g, bool internalOnly = false) => new(n, ColumnKind.Text, g, internalOnly);
    private static ReportColumn Ts(string n, Func<ReportRecord, object?> g) => new(n, ColumnKind.Timestamp, g);
    private static ReportColumn I(string n, Func<ReportRecord, object?> g, bool internalOnly = false) => new(n, ColumnKind.Int, g, internalOnly);
    private static ReportColumn Id(string n, Func<ReportRecord, object?> g, string? cap = null) => new(n, ColumnKind.Id, g, true, cap);
    private static ReportColumn D(string n, Func<ReportRecord, object?> g) => new(n, ColumnKind.Date, g);
    private static ReportColumn M(string n, Func<ReportRecord, object?> g) => new(n, ColumnKind.Money, g);

    private static HashSet<string> F(params string[] f) => new(f);

    public static readonly IReadOnlyList<string> SlaStatuses = Indicadores.SlaStatuses.All;
    public static readonly IReadOnlyList<string> CustodyStatuses = [VolumeStates.NoCustody, VolumeStates.AtDepot, VolumeStates.WithCourier, VolumeStates.InTransfer];
    public static readonly IReadOnlyList<string> IncidentStatuses = [.. IncidentStates.All, "active"];
    public static readonly IReadOnlyList<string> InvoiceStatuses = ["draft", "issued", "partially-paid", "paid", "canceled"];
    public static readonly IReadOnlyList<string> CommissionStatuses = ["pending", "eligible", "committed", "paid", "reversed"];

    public static readonly IReadOnlyDictionary<string, ReportType> Types = new[]
    {
        new ReportType("pickups", "Coletas", "windowStart", "coletas.read", "coletas.read-client",
            F("serviceId", "status", "branchId", "clientId", "courierId"), PickupStates.All,
            [T("ref", r => r.Ref), Ts("windowStart", r => r.WindowStart), Ts("windowEnd", r => r.WindowEnd), Ts("collectedAt", r => r.CollectedAt),
             T("status", r => r.Status), I("volumes", r => r.Volumes), T("municipality", r => r.Municipality), Id("branchId", r => r.BranchId),
             Id("clientId", r => r.ClientId), Id("courierId", r => r.CourierId, "frota.read")]),
        new ReportType("deliveries", "Entregas", "occurredAt", "entregas.read", "encomendas.read-client",
            F("serviceId", "status", "branchId", "clientId", "courierId"), ShipmentStates.All,
            [T("ref", r => r.Ref), T("trackingCode", r => r.TrackingCode), Ts("occurredAt", r => r.OccurredAt), T("status", r => r.Status),
             I("attemptedVolumes", r => r.AttemptedVolumes), I("deliveredVolumes", r => r.DeliveredVolumes), T("municipality", r => r.Municipality),
             Id("branchId", r => r.BranchId), Id("clientId", r => r.ClientId), Id("courierId", r => r.CourierId, "frota.read")]),
        new ReportType("custody", "Custódia", "volumeCode", "custodia.read", null, F("branchId", "clientId", "status"), CustodyStatuses,
            [T("volumeCode", r => r.VolumeCode), T("state", r => r.Status), Ts("lastMovedAt", r => r.LastMovedAt), Id("depotId", r => r.DepotId),
             T("holderKind", r => r.HolderKind), Id("branchId", r => r.BranchId), Id("clientId", r => r.ClientId)], Snapshot: true),
        new ReportType("incidents", "Ocorrências", "occurredAt", "ocorrencias.read", "ocorrencias.read-client",
            F("status", "branchId", "clientId", "serviceId"), IncidentStatuses,
            [T("ref", r => r.Ref), Ts("occurredAt", r => r.OccurredAt), T("reason", r => r.Reason), T("status", r => r.Status),
             T("publicMessage", r => r.PublicMessage), I("severity", r => r.Severity, internalOnly: true), Id("branchId", r => r.BranchId),
             Id("clientId", r => r.ClientId)]),
        new ReportType("sla", "SLA", "startsAt", "indicadores.read-sla", "encomendas.read-client",
            F("status", "serviceId", "branchId", "clientId", "dateBasis", "kind"), SlaStatuses,
            [T("ref", r => r.Ref), T("kind", r => r.Kind), Ts("startsAt", r => r.StartsAt), Ts("originalDueAt", r => r.OriginalDueAt),
             Ts("effectiveDueAt", r => r.EffectiveDueAt), Ts("completedAt", r => r.CompletedAt), T("status", r => r.Status),
             new ReportColumn("onTimeOriginal", ColumnKind.Bool, r => r.OnTimeOriginal), new ReportColumn("onTimeEffective", ColumnKind.Bool, r => r.OnTimeEffective),
             Id("branchId", r => r.BranchId), Id("clientId", r => r.ClientId)]),
        new ReportType("billing", "Faturamento", "periodFrom", "faturamento.read", "faturamento.read-client", F("status", "branchId", "clientId"),
            InvoiceStatuses,
            [T("number", r => r.Number), D("periodFrom", r => r.PeriodFrom), D("periodTo", r => r.PeriodTo), D("dueDate", r => r.DueDate),
             M("billedTotal", r => r.BilledTotal), M("balance", r => r.Balance), T("status", r => r.Status), Id("branchId", r => r.BranchId),
             Id("clientId", r => r.ClientId)], Financial: true),
        new ReportType("commissions", "Comissões", "competence", "comissoes.read", null, F("status", "branchId", "courierId"), CommissionStatuses,
            [D("competence", r => r.Competence), new ReportColumn("courierId", ColumnKind.Id, r => r.CourierId), T("eventType", r => r.EventType),
             M("base", r => r.Base), M("amount", r => r.Amount), T("status", r => r.Status), new ReportColumn("settlementId", ColumnKind.Id, r => r.SettlementId),
             new ReportColumn("branchId", ColumnKind.Id, r => r.BranchId)], Financial: true),
    }.ToDictionary(t => t.Key, StringComparer.Ordinal);

    /// <summary>Tipos do portal do cliente (relatorios.md).</summary>
    public static readonly IReadOnlyList<string> ClientTypes = ["pickups", "deliveries", "incidents", "sla", "billing"];

    public static ReportType Resolve(string type, bool client)
    {
        if (!Types.TryGetValue(type, out var t) || (client && !ClientTypes.Contains(type)))
            throw Infrastructure.Http.Errors.NotFound();
        return t;
    }

    /// <summary>Valor tipado da célula (UI/JSON): datas ISO UTC, dinheiro em texto com ponto, ids em texto.</summary>
    public static JsonNode? Json(ReportColumn c, object? v) => v switch
    {
        null => null,
        DateTimeOffset d => JsonValue.Create(Iso(d)),
        DateOnly d => JsonValue.Create(d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        decimal m => JsonValue.Create(Money(m)),
        Guid g => JsonValue.Create(g.ToString()),
        bool b => JsonValue.Create(b),
        int i => JsonValue.Create(i),
        _ => JsonValue.Create(v.ToString()),
    };

    /// <summary>Texto da célula para CSV (antes da neutralização de fórmulas).</summary>
    public static string? Text(object? v) => v switch
    {
        null => null,
        DateTimeOffset d => Iso(d),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        decimal m => Money(m),
        bool b => b ? "true" : "false",
        int i => i.ToString(CultureInfo.InvariantCulture),
        _ => v.ToString(),
    };

    public static string Iso(DateTimeOffset d) => d.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    public static string Money(decimal m) => m.ToString("0.00", CultureInfo.InvariantCulture);
}
