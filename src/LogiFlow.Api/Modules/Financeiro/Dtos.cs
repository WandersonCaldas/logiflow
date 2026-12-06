using System.ComponentModel.DataAnnotations;

namespace LogiFlow.Api.Modules.Financeiro;

// Contratos HTTP do PK-10 (docs/modulos/21-faturamento.md e 22-comissoes.md; projeções em docs/fundacao/projecoes.md).
// Dinheiro em string com ponto e 2 casas; datas locais (competência, período, vencimento) em AAAA-MM-DD.
// Acréscimos às projeções normativas (somente acréscimos): em ChargeView (BillingChargeView) `description`, `reason`,
// `pendingReason`, `invoiceId`, `occurredAt` e `sourceLabel`; em InvoiceView `clientName`, `branchCode`, `lastPaymentAt`;
// em InvoiceDetail `documentVersion`, `dueDays`; em LedgerView/AdjustmentView `reason`, `documentRef`, `decisionReason`,
// `decidedAt`, `chargeId`, `reversible`; em ReceivableView `clientName`, `branchCode`, `invoices`; em CommissionView
// `shipmentId`, `unit`, `formula`, `occurredAt`; em SettlementView `periodFrom/periodTo` dentro de `period`.

/// <summary>DateRange (tipos.md): início incluído, fim excluído.</summary>
public sealed record DateRangeInput(DateOnly? From, DateOnly? To);

public sealed record DateRangeView(DateOnly From, DateOnly To);

// ================================================================================================ M21

/// <summary>ChargeView: V + B + C + charge{shipmentId,pickupId,sourceId,kind,amount,competence,status,previousId} + acréscimos.</summary>
public sealed record BillingChargeView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid ClientId, Guid? ShipmentId, Guid? PickupId,
    Guid SourceId, string Kind, string Amount, DateOnly Competence, string Status, Guid? PreviousId, string Description, string? Reason,
    string? PendingReason, Guid? InvoiceId, DateTimeOffset OccurredAt, string? SourceLabel);

/// <summary>InvoiceView: V + B + C + invoice{number,period,dueDate,issuedAt,status,billedTotal} + balance, overdue.</summary>
public sealed record InvoiceView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid ClientId, string? Number, DateRangeView Period,
    DateOnly DueDate, DateTimeOffset? IssuedAt, string Status, string BilledTotal, string Balance, bool Overdue, string? ClientName, string? BranchCode,
    DateTimeOffset? LastPaymentAt);

/// <summary>InvoiceItemView: I + invoice_item{chargeId,amount,description}.</summary>
public sealed record InvoiceItemView(Guid Id, Guid ChargeId, string Amount, string Description, string? Kind, DateOnly? Competence, string? SourceLabel);

/// <summary>LedgerView: I + ledger{invoiceId,kind,amount,occurredAt,method,externalRef,previousId,status} + acréscimos.</summary>
public sealed record LedgerView(
    Guid Id, Guid InvoiceId, string Kind, string Amount, DateTimeOffset OccurredAt, string? Method, string? ExternalRef, Guid? PreviousId,
    string Status, string? Reason, string? DocumentRef, Guid? FileId, Guid ProposerId, Guid? ApproverId, DateTimeOffset? DecidedAt,
    string? DecisionReason, Guid? ChargeId, string? Reversible);

/// <summary>AdjustmentView: V + ledger{invoiceId,kind,amount,occurredAt,previousId,reason,status,proposerId,approverId}.</summary>
public sealed record AdjustmentView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid InvoiceId, string Kind, string Amount, DateTimeOffset OccurredAt,
    Guid? PreviousId, string? Reason, string Status, Guid ProposerId, Guid? ApproverId, Guid? ChargeId, string? DocumentRef, string? DecisionReason,
    DateTimeOffset? DecidedAt);

/// <summary>Dependência do cancelamento (TL-21-03).</summary>
public sealed record CancelDependency(string Type, string Label, string? Amount);

/// <summary>InvoiceDetail: InvoiceView + items, ledger, pending, pdfAvailable (+ dependências do cancelamento).</summary>
public sealed record InvoiceDetail(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid ClientId, string? Number, DateRangeView Period,
    DateOnly DueDate, DateTimeOffset? IssuedAt, string Status, string BilledTotal, string Balance, bool Overdue, string? ClientName, string? BranchCode,
    DateTimeOffset? LastPaymentAt, IReadOnlyList<InvoiceItemView> Items, IReadOnlyList<LedgerView> Ledger, IReadOnlyList<AdjustmentView> Pending,
    bool PdfAvailable, int DocumentVersion, string Due, string NetPayments, IReadOnlyList<CancelDependency> CancelDependencies, string? CancelReason);

/// <summary>EP-21-04.</summary>
public sealed record InvoiceCreateInput(
    [Required] Guid? BranchId,
    [Required] Guid? ClientId,
    [Required] DateRangeInput? Period,
    [Required] DateOnly? DueDate,
    [Required] List<Guid>? ChargeIds);

/// <summary>EP-21-16 · ao menos um campo.</summary>
public sealed record InvoicePatchInput(DateOnly? DueDate, List<Guid>? ChargeIds);

/// <summary>EP-21-17, EP-22-13.</summary>
public sealed record DiscardInput([Required, MaxLength(1000)] string Reason);

/// <summary>EP-21-07.</summary>
public sealed record ReceiptInput(
    [Required, MaxLength(20)] string Amount,
    [Required] DateTimeOffset? PaidAt,
    [Required, MaxLength(40)] string Method,
    [Required, MaxLength(120)] string ExternalRef,
    Guid? FileId);

/// <summary>EP-21-08.</summary>
public sealed record ReversalInput([Required, MaxLength(20)] string Amount, [Required, MaxLength(1000)] string Reason);

/// <summary>EP-21-09 · kind credit/debit/cancel.</summary>
public sealed record AdjustmentProposalInput([Required, MaxLength(20)] string Kind, [MaxLength(20)] string? Amount, [Required, MaxLength(1000)] string Reason);

/// <summary>EP-21-10 · decision approve/reject.</summary>
public sealed record DecisionInput([Required, MaxLength(20)] string Decision, [Required, MaxLength(1000)] string Reason);

/// <summary>ReceivableView: clientId, branchId, openAmount, overdueAmount, lastPaymentAt (+ acréscimos).</summary>
public sealed record ReceivableView(Guid ClientId, Guid BranchId, string OpenAmount, string OverdueAmount, DateTimeOffset? LastPaymentAt, string? ClientName,
    string? BranchCode, int Invoices, string DueAmount);

/// <summary>ClientInvoiceView: V + invoice{number,period,dueDate,issuedAt,status,billedTotal} + balance, overdue.</summary>
public sealed record ClientInvoiceView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string? Number, DateRangeView Period, DateOnly DueDate,
    DateTimeOffset? IssuedAt, string Status, string BilledTotal, string Balance, bool Overdue);

/// <summary>ClientLedgerView: I + ledger{invoiceId,kind,amount,occurredAt,method}. Apenas lançamentos aprovados (+ emissão no extrato).</summary>
public sealed record ClientLedgerView(Guid Id, Guid InvoiceId, string Kind, string Amount, DateTimeOffset OccurredAt, string? Method, string? InvoiceNumber);

public sealed record ClientInvoiceItem(string Description, string Amount);

/// <summary>ClientInvoiceDetail: ClientInvoiceView + items, ledger, pdfAvailable (+ créditos e saldo discriminado).</summary>
public sealed record ClientInvoiceDetail(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string? Number, DateRangeView Period, DateOnly DueDate,
    DateTimeOffset? IssuedAt, string Status, string BilledTotal, string Balance, bool Overdue, IReadOnlyList<ClientInvoiceItem> Items,
    IReadOnlyList<ClientLedgerView> Ledger, bool PdfAvailable, string Debits, string Credits, string NetPayments);

/// <summary>Sincronização manual de encargos (TL-21-01, leitura auxiliar).</summary>
public sealed record ChargeSyncInput(Guid? BranchId, Guid? ClientId);

public sealed record ChargeSyncResult(int Shipments, int Pickups, int Created, int Updated);

// ================================================================================================ M22

/// <summary>CommissionPolicyView: V + commission_policy{branchId,courierId,eventType,unit,mode,amount,pct,includeExtras,from,until} + revision.</summary>
public sealed record CommissionPolicyView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid? BranchId, Guid? CourierId, string EventType, string Unit,
    string Mode, string? Amount, string? Pct, bool IncludeExtras, DateTimeOffset From, DateTimeOffset? Until, int Revision, string Situation);

/// <summary>EP-22-03 · criação (If-None-Match: *) ou alteração (If-Match) de versão.</summary>
public sealed record CommissionPolicyInput(
    Guid? BranchId,
    Guid? CourierId,
    [Required, MaxLength(20)] string EventType,
    [Required, MaxLength(20)] string Unit,
    [Required, MaxLength(20)] string Mode,
    [MaxLength(20)] string? Amount,
    [MaxLength(20)] string? Pct,
    bool IncludeExtras,
    [Required] DateTimeOffset? From,
    DateTimeOffset? Until);

/// <summary>CommissionView: V + B + commission{...} + settlementId? (+ acréscimos).</summary>
public sealed record CommissionView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid CourierId, Guid? PolicyId, Guid SourceId,
    string EventType, Guid SourceUnitId, string Base, string Amount, DateOnly Competence, string Status, Guid? PreviousId, string? Reason,
    Guid? SettlementId, Guid? ShipmentId, string Unit, string Formula, DateTimeOffset OccurredAt, string Compensated);

/// <summary>EP-22-05.</summary>
public sealed record CommissionSimulationInput(
    [Required] Guid? CourierId,
    [Required] Guid? BranchId,
    [Required, MaxLength(20)] string EventType,
    [Required] DateTimeOffset? OccurredAt,
    [Required, MaxLength(20)] string Base,
    [Required] int? UnitCount);

/// <summary>CommissionQuote: policyId?, base, amount?, unitCount, mode?, pendingReason? (+ fórmula).</summary>
public sealed record CommissionQuote(Guid? PolicyId, string Base, string? Amount, int UnitCount, string? Mode, string? PendingReason, string? Formula,
    string? Unit);

/// <summary>EP-22-12.</summary>
public sealed record CompensationInput([Required, MaxLength(20)] string Amount, [Required, MaxLength(1000)] string Reason);

/// <summary>SettlementView: V + B + settlement{courierId,period,status,total,paidAt,externalRef} + itemsCount.</summary>
public sealed record SettlementView(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid CourierId, DateRangeView Period, string Status,
    string Total, DateTimeOffset? PaidAt, string? ExternalRef, int ItemsCount, string? CourierName);

/// <summary>SettlementDetail: SettlementView + settlement{closedBy,approvedBy,paymentMethod} + items (+ pendências e motivos).</summary>
public sealed record SettlementDetail(
    Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid CourierId, DateRangeView Period, string Status,
    string Total, DateTimeOffset? PaidAt, string? ExternalRef, int ItemsCount, string? CourierName, Guid? ClosedBy, Guid? ApprovedBy,
    string? PaymentMethod, IReadOnlyList<CommissionView> Items, int PendingCount, string? ApprovalReason, string? CancelReason, DateTimeOffset? ClosedAt,
    DateTimeOffset? ApprovedAt, Guid? CarryCommissionId, Guid? FileId);

/// <summary>EP-22-08.</summary>
public sealed record SettlementCreateInput([Required] Guid? BranchId, [Required] Guid? CourierId, [Required] DateRangeInput? Period, [Required] List<Guid>? CommissionIds);

/// <summary>EP-22-10.</summary>
public sealed record SettlementApproveInput([Required, MaxLength(1000)] string Reason);

/// <summary>EP-22-11.</summary>
public sealed record SettlementPayInput([Required] DateTimeOffset? PaidAt, [Required, MaxLength(40)] string Method, [Required, MaxLength(120)] string ExternalRef,
    Guid? FileId);
