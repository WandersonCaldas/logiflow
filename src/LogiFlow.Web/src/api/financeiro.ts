import { download, request, type Query } from './http';
import type { Id, Page } from './types';
import type { ListQuery } from './endpoints';

/**
 * PK-10 · cliente tipado do M21 (encargos, faturas, recebimentos, ajustes e contas a receber) e do M22 (políticas,
 * lançamentos e acertos de comissão). Dinheiro trafega como string com ponto e 2 casas; datas locais em AAAA-MM-DD.
 * Comandos de estado usam `If-Match` com a versão da ficha; criações e decisões levam Idempotency-Key estável do formulário.
 */

// ================================================================================================ M21

export type ChargeKind = 'freight' | 'pickup' | 'adjustment' | 'redelivery' | 'return';
export type ChargeStatus = 'pending' | 'eligible' | 'invoiced' | 'reversed';
export type InvoiceStatus = 'draft' | 'issued' | 'partially-paid' | 'paid' | 'canceled';
export type LedgerKind = 'payment' | 'credit' | 'debit' | 'payment-reversal' | 'cancel';
export type LedgerStatus = 'proposed' | 'approved' | 'rejected';
export type PaymentMethod = 'pix' | 'boleto' | 'transferencia' | 'dinheiro' | 'cartao' | 'outro';

export interface DateRange {
  from: string;
  to: string;
}

export interface BillingChargeView {
  id: Id;
  version: number;
  createdAt: string;
  updatedAt: string;
  branchId: Id;
  clientId: Id;
  shipmentId: Id | null;
  pickupId: Id | null;
  sourceId: Id;
  kind: ChargeKind;
  amount: string;
  competence: string;
  status: ChargeStatus;
  previousId: Id | null;
  description: string;
  reason: string | null;
  pendingReason: string | null;
  invoiceId: Id | null;
  occurredAt: string;
  sourceLabel: string | null;
}

export interface InvoiceView {
  id: Id;
  version: number;
  createdAt: string;
  updatedAt: string;
  branchId: Id;
  clientId: Id;
  number: string | null;
  period: DateRange;
  dueDate: string;
  issuedAt: string | null;
  status: InvoiceStatus;
  billedTotal: string;
  balance: string;
  overdue: boolean;
  clientName: string | null;
  branchCode: string | null;
  lastPaymentAt: string | null;
}

export interface InvoiceItemView {
  id: Id;
  chargeId: Id;
  amount: string;
  description: string;
  kind: ChargeKind | null;
  competence: string | null;
  sourceLabel: string | null;
}

export interface LedgerView {
  id: Id;
  invoiceId: Id;
  kind: LedgerKind;
  amount: string;
  occurredAt: string;
  method: string | null;
  externalRef: string | null;
  previousId: Id | null;
  status: LedgerStatus;
  reason: string | null;
  documentRef: string | null;
  fileId: Id | null;
  proposerId: Id;
  approverId: Id | null;
  decidedAt: string | null;
  decisionReason: string | null;
  chargeId: Id | null;
  /** Valor ainda estornável (somente pagamentos aprovados). */
  reversible: string | null;
}

export interface AdjustmentView {
  id: Id;
  version: number;
  createdAt: string;
  updatedAt: string;
  invoiceId: Id;
  kind: LedgerKind;
  amount: string;
  occurredAt: string;
  previousId: Id | null;
  reason: string | null;
  status: LedgerStatus;
  proposerId: Id;
  approverId: Id | null;
  chargeId: Id | null;
  documentRef: string | null;
  decisionReason: string | null;
  decidedAt: string | null;
}

export interface CancelDependency {
  type: string;
  label: string;
  amount: string | null;
}

export interface InvoiceDetail extends InvoiceView {
  items: InvoiceItemView[];
  ledger: LedgerView[];
  pending: AdjustmentView[];
  pdfAvailable: boolean;
  documentVersion: number;
  due: string;
  netPayments: string;
  cancelDependencies: CancelDependency[];
  cancelReason: string | null;
}

export interface InvoiceCreateInput {
  branchId: Id;
  clientId: Id;
  period: DateRange;
  dueDate: string;
  chargeIds: Id[];
}

export interface InvoicePatchInput {
  dueDate?: string;
  chargeIds?: Id[];
}

export interface ReceiptInput {
  amount: string;
  paidAt: string;
  method: PaymentMethod;
  externalRef: string;
  fileId?: Id | null;
}

export interface AdjustmentProposalInput {
  kind: 'credit' | 'debit' | 'cancel';
  amount?: string | null;
  reason: string;
}

export interface ReceivableView {
  clientId: Id;
  branchId: Id;
  openAmount: string;
  overdueAmount: string;
  lastPaymentAt: string | null;
  clientName: string | null;
  branchCode: string | null;
  invoices: number;
  dueAmount: string;
}

export interface ChargeSyncResult {
  shipments: number;
  pickups: number;
  created: number;
  updated: number;
}

export interface ClientInvoiceView {
  id: Id;
  version: number;
  createdAt: string;
  updatedAt: string;
  number: string | null;
  period: DateRange;
  dueDate: string;
  issuedAt: string | null;
  status: InvoiceStatus;
  billedTotal: string;
  balance: string;
  overdue: boolean;
}

export interface ClientLedgerView {
  id: Id;
  invoiceId: Id;
  kind: LedgerKind | 'invoice';
  amount: string;
  occurredAt: string;
  method: string | null;
  invoiceNumber: string | null;
}

export interface ClientInvoiceDetail extends ClientInvoiceView {
  items: { description: string; amount: string }[];
  ledger: ClientLedgerView[];
  pdfAvailable: boolean;
  debits: string;
  credits: string;
  netPayments: string;
}

export interface ChargeFilter extends ListQuery {
  branchId?: Id;
  clientId?: Id;
  from?: string;
  to?: string;
  status?: string;
  type?: string;
}

export interface InvoiceFilter extends ListQuery {
  branchId?: Id;
  clientId?: Id;
  from?: string;
  to?: string;
  status?: string;
}

const enc = encodeURIComponent;
const q = (f: object): Query => f as Query;

export const billingApi = {
  /** EP-21-01 */
  charges: (f: ChargeFilter, signal?: AbortSignal) => request<Page<BillingChargeView>>('/admin/encargos', { query: q(f), signal }),
  /** TL-21-01 · reavaliação dos encargos a partir das origens (idempotente por natureza, sem chave). */
  sync: (body: { branchId?: Id; clientId?: Id }) =>
    request<ChargeSyncResult>('/admin/encargos/sincronizar', { method: 'POST', body, idempotencyKey: false }),
  /** EP-21-02 */
  list: (f: InvoiceFilter, signal?: AbortSignal) => request<Page<InvoiceView>>('/admin/faturas', { query: q(f), signal }),
  /** EP-21-03 */
  get: (id: Id, signal?: AbortSignal) => request<InvoiceDetail>(`/admin/faturas/${enc(id)}`, { signal }),
  /** EP-21-04 */
  create: (body: InvoiceCreateInput, key: string) => request<InvoiceDetail>('/admin/faturas', { method: 'POST', body, idempotencyKey: key }),
  /** EP-21-16 */
  patch: (id: Id, version: number, body: InvoicePatchInput) => request<InvoiceDetail>(`/admin/faturas/${enc(id)}`, { method: 'PATCH', body, ifMatch: version }),
  /** EP-21-17 */
  discard: (id: Id, version: number, reason: string, key: string) =>
    request<InvoiceDetail>(`/admin/faturas/${enc(id)}/descartar-rascunho`, { method: 'POST', body: { reason }, ifMatch: version, idempotencyKey: key }),
  /** EP-21-05 */
  issue: (id: Id, version: number, key: string) =>
    request<InvoiceDetail>(`/admin/faturas/${enc(id)}/emitir`, { method: 'POST', ifMatch: version, idempotencyKey: key }),
  /** EP-21-06 */
  download: (id: Id, number: string | null) => download(`/admin/faturas/${enc(id)}/arquivo`, `${number ?? 'fatura'}.pdf`),
  /** EP-21-07 */
  receive: (id: Id, body: ReceiptInput, key: string) =>
    request<LedgerView>(`/admin/faturas/${enc(id)}/recebimentos`, { method: 'POST', body, idempotencyKey: key }),
  /** EP-21-08 */
  proposeReversal: (id: Id, entryId: Id, body: { amount: string; reason: string }, key: string) =>
    request<AdjustmentView>(`/admin/faturas/${enc(id)}/recebimentos/${enc(entryId)}/estornos`, { method: 'POST', body, idempotencyKey: key }),
  /** EP-21-09 */
  proposeAdjustment: (id: Id, body: AdjustmentProposalInput, key: string) =>
    request<AdjustmentView>(`/admin/faturas/${enc(id)}/ajustes`, { method: 'POST', body, idempotencyKey: key }),
  /** EP-21-10 */
  decide: (id: Id, entryId: Id, body: { decision: 'approve' | 'reject'; reason: string }, key: string) =>
    request<InvoiceDetail>(`/admin/faturas/${enc(id)}/ajustes/${enc(entryId)}/decidir`, { method: 'POST', body, idempotencyKey: key }),
  /** EP-21-11 */
  receivables: (f: InvoiceFilter, signal?: AbortSignal) => request<Page<ReceivableView>>('/admin/recebiveis', { query: q(f), signal }),
};

export const clientBillingApi = {
  /** EP-21-12 */
  list: (f: ListQuery & { from?: string; to?: string; status?: string }, signal?: AbortSignal) =>
    request<Page<ClientInvoiceView>>('/cliente/faturas', { query: q(f), signal }),
  /** EP-21-13 */
  get: (id: Id, signal?: AbortSignal) => request<ClientInvoiceDetail>(`/cliente/faturas/${enc(id)}`, { signal }),
  /** EP-21-14 */
  download: (id: Id, number: string | null) => download(`/cliente/faturas/${enc(id)}/arquivo`, `${number ?? 'fatura'}.pdf`),
  /** EP-21-15 */
  statement: (f: ListQuery & { from?: string; to?: string }, signal?: AbortSignal) =>
    request<Page<ClientLedgerView>>('/cliente/extrato', { query: q(f), signal }),
};

// ================================================================================================ M22

export type CommissionEvent = 'pickup' | 'delivery' | 'attempt' | 'return' | 'compensation' | 'balance-carry';
export type CommissionStatus = 'pending' | 'eligible' | 'committed' | 'paid' | 'reversed';
export type SettlementStatus = 'draft' | 'closed' | 'approved' | 'paid' | 'balance-carried' | 'canceled';
export type PolicySituation = 'scheduled' | 'current' | 'ended';

export interface CommissionPolicyInput {
  branchId: Id | null;
  courierId: Id | null;
  eventType: 'pickup' | 'delivery' | 'attempt' | 'return';
  unit: 'shipment' | 'volume';
  mode: 'fixed' | 'percentage';
  amount: string | null;
  pct: string | null;
  includeExtras: boolean;
  from: string;
  until: string | null;
}

export interface CommissionPolicyView extends CommissionPolicyInput {
  id: Id;
  version: number;
  createdAt: string;
  updatedAt: string;
  revision: number;
  situation: PolicySituation | string;
}

export interface CommissionView {
  id: Id;
  version: number;
  createdAt: string;
  updatedAt: string;
  branchId: Id;
  courierId: Id;
  policyId: Id | null;
  sourceId: Id;
  eventType: CommissionEvent;
  sourceUnitId: Id;
  base: string;
  amount: string;
  competence: string;
  status: CommissionStatus;
  previousId: Id | null;
  reason: string | null;
  settlementId: Id | null;
  shipmentId: Id | null;
  unit: string;
  formula: string;
  occurredAt: string;
  compensated: string;
}

export interface CommissionQuote {
  policyId: Id | null;
  base: string;
  amount: string | null;
  unitCount: number;
  mode: string | null;
  pendingReason: string | null;
  formula: string | null;
  unit: string | null;
}

export interface SettlementView {
  id: Id;
  version: number;
  createdAt: string;
  updatedAt: string;
  branchId: Id;
  courierId: Id;
  period: DateRange;
  status: SettlementStatus;
  total: string;
  paidAt: string | null;
  externalRef: string | null;
  itemsCount: number;
  courierName: string | null;
}

export interface SettlementDetail extends SettlementView {
  closedBy: Id | null;
  approvedBy: Id | null;
  paymentMethod: string | null;
  items: CommissionView[];
  pendingCount: number;
  approvalReason: string | null;
  cancelReason: string | null;
  closedAt: string | null;
  approvedAt: string | null;
  carryCommissionId: Id | null;
  fileId: Id | null;
}

export interface CommissionFilter extends ListQuery {
  branchId?: Id;
  courierId?: Id;
  from?: string;
  to?: string;
  status?: string;
  eventType?: string;
}

export const commissionsApi = {
  /** EP-22-01 */
  policies: (f: ListQuery & { branchId?: Id; courierId?: Id; eventType?: string }, signal?: AbortSignal) =>
    request<Page<CommissionPolicyView>>('/admin/politicas-comissao', { query: q(f), signal }),
  /** EP-22-02 */
  policy: (id: Id, signal?: AbortSignal) => request<CommissionPolicyView>(`/admin/politicas-comissao/${enc(id)}`, { signal }),
  /** EP-22-03: versão nova (If-None-Match: *) ou alteração da versão (If-Match). */
  savePolicy: (id: Id, version: number | undefined, body: CommissionPolicyInput) =>
    request<CommissionPolicyView>(`/admin/politicas-comissao/${enc(id)}`, {
      method: 'PUT',
      body,
      ...(version === undefined ? { createOnly: true } : { ifMatch: version }),
    }),
  /** EP-22-04 */
  list: (f: CommissionFilter, signal?: AbortSignal) => request<Page<CommissionView>>('/admin/comissoes', { query: q(f), signal }),
  /** EP-22-05: simulação sem gravar (sem chave de idempotência). */
  simulate: (body: { courierId: Id; branchId: Id; eventType: string; occurredAt: string; base: string; unitCount: number }) =>
    request<CommissionQuote>('/admin/comissoes/simular', { method: 'POST', body, idempotencyKey: false }),
  /** EP-22-12 */
  compensate: (id: Id, body: { amount: string; reason: string }, key: string) =>
    request<CommissionView>(`/admin/comissoes/${enc(id)}/compensar`, { method: 'POST', body, idempotencyKey: key }),
  /** EP-22-06 */
  settlements: (f: CommissionFilter, signal?: AbortSignal) => request<Page<SettlementView>>('/admin/acertos', { query: q(f), signal }),
  /** EP-22-07 */
  settlement: (id: Id, signal?: AbortSignal) => request<SettlementDetail>(`/admin/acertos/${enc(id)}`, { signal }),
  /** EP-22-08 */
  createSettlement: (body: { branchId: Id; courierId: Id; period: DateRange; commissionIds: Id[] }, key: string) =>
    request<SettlementDetail>('/admin/acertos', { method: 'POST', body, idempotencyKey: key }),
  /** EP-22-09 */
  close: (id: Id, version: number, key: string) =>
    request<SettlementDetail>(`/admin/acertos/${enc(id)}/fechar`, { method: 'POST', ifMatch: version, idempotencyKey: key }),
  /** EP-22-10 */
  approve: (id: Id, version: number, reason: string, key: string) =>
    request<SettlementDetail>(`/admin/acertos/${enc(id)}/aprovar`, { method: 'POST', body: { reason }, ifMatch: version, idempotencyKey: key }),
  /** EP-22-11 */
  pay: (id: Id, version: number, body: { paidAt: string; method: string; externalRef: string; fileId?: Id | null }, key: string) =>
    request<SettlementDetail>(`/admin/acertos/${enc(id)}/pagar`, { method: 'POST', body, ifMatch: version, idempotencyKey: key }),
  /** EP-22-13 */
  discard: (id: Id, version: number, reason: string, key: string) =>
    request<SettlementDetail>(`/admin/acertos/${enc(id)}/descartar-rascunho`, { method: 'POST', body: { reason }, ifMatch: version, idempotencyKey: key }),
};
