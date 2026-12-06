using LogiFlow.Api.Infrastructure.Data;

namespace LogiFlow.Api.Modules.Financeiro;

// PK-10 · entidades de M21 (encargos, faturas, itens e livro financeiro) e M22 (políticas, comissões, acertos e itens)
// no schema billing. Configuração EF em FinanceiroModel; RLS e grants em Sql/security.sql (bloco PK-10).
// Valores monetários em BRL com 2 casas (numeric(18,2)). Projeções estáveis para o PK-11: billing.invoice (número,
// período, vencimento, total, saldo, estado) e billing.commission (competência, entregador, evento, base, valor, estado).

public static class ChargeKinds
{
    /// <summary>Frete da encomenda (origem: billing.quote_snapshot).</summary>
    public const string Freight = "freight";
    /// <summary>Cobrança própria da coleta (origem: ops.pickup com preço explícito ou adicional COLETA, D16).</summary>
    public const string Pickup = "pickup";
    /// <summary>Ajuste justificado do preço (origem: billing.price_adjustment do PK-05 ou ajuste de encomenda faturada).</summary>
    public const string Adjustment = "adjustment";
    /// <summary>Reentrega cobrada (origem: decisão de reversa, M19/PK-09).</summary>
    public const string Redelivery = "redelivery";
    /// <summary>Devolução cobrada (origem: decisão de reversa, M19/PK-09).</summary>
    public const string Return = "return";

    public static readonly IReadOnlySet<string> All = new HashSet<string>([Freight, Pickup, Adjustment, Redelivery, Return], StringComparer.Ordinal);
}

public static class ChargeStates
{
    public const string Pending = "pending";
    public const string Eligible = "eligible";
    public const string Invoiced = "invoiced";
    public const string Reversed = "reversed";

    public static readonly IReadOnlySet<string> All = new HashSet<string>([Pending, Eligible, Invoiced, Reversed], StringComparer.Ordinal);
}

public static class InvoiceStates
{
    public const string Draft = "draft";
    public const string Issued = "issued";
    public const string PartiallyPaid = "partially-paid";
    public const string Paid = "paid";
    public const string Canceled = "canceled";

    public static readonly IReadOnlySet<string> All = new HashSet<string>([Draft, Issued, PartiallyPaid, Paid, Canceled], StringComparer.Ordinal);

    /// <summary>Emitida e ainda com saldo possível (recebimentos e ajustes aceitos).</summary>
    public static readonly IReadOnlySet<string> Open = new HashSet<string>([Issued, PartiallyPaid], StringComparer.Ordinal);

    /// <summary>Publicadas ao cliente (RN-21-03): tudo exceto rascunho.</summary>
    public static readonly IReadOnlySet<string> Published = new HashSet<string>([Issued, PartiallyPaid, Paid, Canceled], StringComparer.Ordinal);
}

public static class LedgerKinds
{
    public const string Payment = "payment";
    public const string Credit = "credit";
    public const string Debit = "debit";
    public const string PaymentReversal = "payment-reversal";
    public const string Cancel = "cancel";
}

public static class LedgerStates
{
    public const string Proposed = "proposed";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
}

/// <summary>
/// billing.charge — escopo T/B/C. Encargo com origem única (tipo + origem): frete, coleta, ajuste, reentrega ou
/// devolução. Competência = data local (fuso da filial) do evento que o originou. Valor com sinal só em ajuste.
/// </summary>
public sealed class Charge : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid? ShipmentId { get; set; }
    public Guid? PickupId { get; set; }
    /// <summary>Origem estável (snapshot, coleta, ajuste, decisão de reversa ou lançamento de ajuste faturado).</summary>
    public Guid SourceId { get; set; }
    public string Kind { get; set; } = ChargeKinds.Freight;
    public decimal Amount { get; set; }
    public DateOnly Competence { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public string Status { get; set; } = ChargeStates.Pending;
    public Guid? PreviousId { get; set; }
    public string Description { get; set; } = "";
    /// <summary>Motivo (ajuste, cobrança de reversa) ou motivo da reversão.</summary>
    public string? Reason { get; set; }
    /// <summary>Pendência para revisão: awaiting-outcome, outcome-not-billable, awaiting-decision...</summary>
    public string? PendingReason { get; set; }
    /// <summary>Fatura (rascunho ou emitida) que contém o encargo; nula quando livre.</summary>
    public Guid? InvoiceId { get; set; }
    /// <summary>Desfecho/evento operacional que tornou o encargo elegível (compensação M16).</summary>
    public Guid? OutcomeId { get; set; }
}

/// <summary>
/// billing.invoice — escopo T/B/C. Rascunho editável; emitida congela itens, total, vencimento, número e documento.
/// <see cref="Balance"/> é derivado do livro (recalculado na mesma transação de cada lançamento aprovado).
/// </summary>
public sealed class Invoice : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public string? Number { get; set; }
    /// <summary>Período semiaberto [from, to) em datas locais da filial.</summary>
    public DateOnly PeriodFrom { get; set; }
    public DateOnly PeriodTo { get; set; }
    public DateOnly DueDate { get; set; }
    public DateTimeOffset? IssuedAt { get; set; }
    public Guid? IssuedBy { get; set; }
    public string Status { get; set; } = InvoiceStates.Draft;
    public decimal BilledTotal { get; set; }
    public decimal Balance { get; set; }
    public DateTimeOffset? LastPaymentAt { get; set; }
    public Guid? FileId { get; set; }
    public string? Sha256 { get; set; }
    /// <summary>Versão do documento operacional (o PDF original é mantido).</summary>
    public int DocumentVersion { get; set; }
    /// <summary>Conteúdo congelado na emissão (emitente, cliente, itens): base imutável do PDF.</summary>
    public string? SnapshotJson { get; set; }
    public DateTimeOffset? CanceledAt { get; set; }
    public string? CancelReason { get; set; }
    /// <summary>Sequência dos documentos de ajuste da fatura ({número}/A{n}).</summary>
    public int AdjustmentSequence { get; set; }
}

/// <summary>billing.invoice_item — escopo T/B/C. Um encargo em no máximo uma fatura (UQ); descartar o rascunho libera.</summary>
public sealed class InvoiceItem
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid InvoiceId { get; set; }
    public Guid ChargeId { get; set; }
    public decimal Amount { get; set; }
    public string Description { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// billing.ledger — escopo T/B/C. Livro da fatura: recebimento (aprovado no registro), crédito, débito, estorno de
/// recebimento e cancelamento (propostos e decididos por outra pessoa). Valores sempre positivos; o tipo dá o sinal.
/// Aprovado é imutável (append-only); proposta muda só para decidida.
/// </summary>
public sealed class LedgerEntry : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid ClientId { get; set; }
    public Guid InvoiceId { get; set; }
    public string Kind { get; set; } = LedgerKinds.Payment;
    public decimal Amount { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public string? Method { get; set; }
    public string? ExternalRef { get; set; }
    public Guid? FileId { get; set; }
    public Guid? PreviousId { get; set; }
    public string? Reason { get; set; }
    public string Status { get; set; } = LedgerStates.Proposed;
    public Guid ProposerId { get; set; }
    public Guid? ProposerAccountId { get; set; }
    public Guid? ApproverId { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionReason { get; set; }
    /// <summary>Encargo relacionado (ajuste de encomenda faturada, D07).</summary>
    public Guid? ChargeId { get; set; }
    /// <summary>Referência do documento de ajuste ({número}/A{n}) quando aprovado.</summary>
    public string? DocumentRef { get; set; }
}

public static class CommissionModes
{
    public const string Fixed = "fixed";
    public const string Percentage = "percentage";
}

public static class CommissionUnits
{
    public const string Shipment = "shipment";
    public const string Volume = "volume";
}

public static class CommissionEvents
{
    public const string Pickup = "pickup";
    public const string Delivery = "delivery";
    public const string Attempt = "attempt";
    public const string Return = "return";
    /// <summary>Lançamento compensatório (EP-22-12, M16).</summary>
    public const string Compensation = "compensation";
    /// <summary>Saldo negativo transportado de um acerto anterior (RN-22-03).</summary>
    public const string BalanceCarry = "balance-carry";

    /// <summary>Eventos que admitem política (RN-22-02).</summary>
    public static readonly IReadOnlySet<string> Policy = new HashSet<string>([Pickup, Delivery, Attempt, Return], StringComparer.Ordinal);
}

public static class CommissionStates
{
    public const string Pending = "pending";
    public const string Eligible = "eligible";
    public const string Committed = "committed";
    public const string Paid = "paid";
    public const string Reversed = "reversed";

    public static readonly IReadOnlySet<string> All = new HashSet<string>([Pending, Eligible, Committed, Paid, Reversed], StringComparer.Ordinal);
}

public static class SettlementStates
{
    public const string Draft = "draft";
    public const string Closed = "closed";
    public const string Approved = "approved";
    public const string Paid = "paid";
    public const string BalanceCarried = "balance-carried";
    public const string Canceled = "canceled";

    public static readonly IReadOnlySet<string> All = new HashSet<string>([Draft, Closed, Approved, Paid, BalanceCarried, Canceled], StringComparer.Ordinal);
}

/// <summary>
/// billing.commission_policy — escopo T/B?. Versão por chave (filial?, entregador?, evento) com vigência semiaberta
/// [from, until), sem sobreposição na mesma chave. Fixa (valor por unidade) ou percentual exclusivo (0–100).
/// </summary>
public sealed class CommissionPolicy : TenantEntity
{
    public Guid? BranchId { get; set; }
    public Guid? CourierId { get; set; }
    public string EventType { get; set; } = CommissionEvents.Delivery;
    public string Unit { get; set; } = CommissionUnits.Shipment;
    public string Mode { get; set; } = CommissionModes.Fixed;
    public decimal? Amount { get; set; }
    public decimal? Pct { get; set; }
    public bool IncludeExtras { get; set; }
    public DateTimeOffset From { get; set; }
    public DateTimeOffset? Until { get; set; }
    /// <summary>Número da versão na chave (campo `version` do dicionário; Version é o token de concorrência).</summary>
    public int Revision { get; set; }
}

/// <summary>
/// billing.commission — escopo T/B (C quando associada à encomenda). Um lançamento por evento, unidade e tipo (UQ).
/// Pendência sem política não é pagável. Compensação é lançamento separado com <see cref="PreviousId"/>.
/// </summary>
public sealed class Commission : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid? ClientId { get; set; }
    public Guid CourierId { get; set; }
    public Guid? PolicyId { get; set; }
    public Guid SourceId { get; set; }
    public string EventType { get; set; } = CommissionEvents.Delivery;
    public Guid SourceUnitId { get; set; }
    public Guid? ShipmentId { get; set; }
    public string Unit { get; set; } = CommissionUnits.Shipment;
    public decimal Base { get; set; }
    public decimal Amount { get; set; }
    public DateOnly Competence { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public string Status { get; set; } = CommissionStates.Pending;
    public Guid? PreviousId { get; set; }
    public string? Reason { get; set; }
    /// <summary>Explicação do cálculo (fórmula, base, política e evento).</summary>
    public string Formula { get; set; } = "";
}

/// <summary>billing.settlement — escopo T/B. Acerto por entregador, filial e período; quem fecha não aprova.</summary>
public sealed class Settlement : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid CourierId { get; set; }
    public DateOnly PeriodFrom { get; set; }
    public DateOnly PeriodTo { get; set; }
    public string Status { get; set; } = SettlementStates.Draft;
    public decimal Total { get; set; }
    public Guid? ClosedBy { get; set; }
    public Guid? ClosedByAccount { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? ApprovalReason { get; set; }
    public DateTimeOffset? PaidAt { get; set; }
    public string? PaymentMethod { get; set; }
    public string? ExternalRef { get; set; }
    public Guid? FileId { get; set; }
    public string? CancelReason { get; set; }
    /// <summary>Lançamento de saldo transportado gerado (total negativo).</summary>
    public Guid? CarryCommissionId { get; set; }
}

/// <summary>billing.settlement_item — escopo T/B. Comissão em no máximo um acerto (UQ); descartar o rascunho libera.</summary>
public sealed class SettlementItem
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid BranchId { get; set; }
    public Guid SettlementId { get; set; }
    public Guid CommissionId { get; set; }
    public decimal Amount { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
