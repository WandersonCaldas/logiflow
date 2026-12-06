import { download, request, type Query } from './http';
import type { Address, FileView, Id, JobRef, Page, Timestamp } from './types';
import type { ListQuery } from './endpoints';
import type { WindowInput } from './cadastros-types';
import type { BulkItem, ClientEventView, ContactAddress, EventView, TrackingState, VolumeCounts, VolumeView, WindowView } from './operacao';

/**
 * PK-09 · cliente tipado de M16 (entregas), M17 (ocorrências e correção de endereço), M18 (comprovantes) e M19
 * (reentrega, devolução e perda). Comandos usam `If-Match` com a versão lida (da encomenda, nos resultados de entrega)
 * e `Idempotency-Key` (gerada pelo cliente HTTP em todo POST ou mantida pelo formulário para repetir com segurança).
 */

export type AttemptOutcome = 'success' | 'failure' | 'reversal';
export type IncidentStatus = 'open' | 'in-analysis' | 'awaiting-client' | 'resolved' | 'reopened';
export type IncidentAction = 'assign' | 'publish' | 'resolve' | 'reopen' | 'await-client';
export type CorrectionStatus = 'pending' | 'approved' | 'rejected';
export type ProofStatus = 'draft' | 'validated' | 'linked' | 'published' | 'invalidated';
export type ProofKind = 'delivery' | 'return';
export type ProofMethod = 'manual' | 'photo' | 'signature' | 'document';
export type ReverseKind = 'redelivery' | 'return' | 'loss';
export type ReverseStatus = 'requested' | 'approved' | 'rejected' | 'scheduled' | 'executing' | 'partial' | 'completed' | 'canceled';
export type ReverseVolumeState = 'pending' | 'scheduled' | 'delivered' | 'returned' | 'lost' | 'released';

interface Base {
  id: Id;
  version: number;
  createdAt: Timestamp;
  updatedAt: Timestamp;
}

// ---------- M16 · Entregas ----------
export interface ActiveStopView {
  stopId: Id;
  manifestId: Id;
  manifestNumber: string;
  ordinal: number;
  courierId: Id;
  window: WindowView;
  volumeIds: Id[];
  status: string;
}

export interface DeliveryView extends Base {
  branchId: Id;
  clientId: Id;
  ref: string;
  trackingCode: string;
  serviceId: Id;
  window?: WindowView | null;
  acceptedAt?: Timestamp | null;
  dueAt?: Timestamp | null;
  trackingState: TrackingState;
  destinationCity: string;
  counts: VolumeCounts;
  flags: string[];
  attempts: number;
  manifestId?: Id | null;
  courierId?: Id | null;
  stopId?: Id | null;
}

export interface DeliveryDetail extends DeliveryView {
  volumes: VolumeView[];
  requiredProofKinds: string[];
  directAllowed: boolean;
  attemptLimit: number;
  activeStop?: ActiveStopView | null;
  openIncidents: number;
  destinationName: string;
  destinationLine: string;
}

export interface AttemptView {
  id: Id;
  shipmentId: Id;
  stopId?: Id | null;
  courierId: Id;
  attemptNo: number;
  occurredAt: Timestamp;
  outcome: AttemptOutcome;
  reasonCode?: string | null;
  notes?: string | null;
  proofId?: Id | null;
  reversesId?: Id | null;
  volumeIds: Id[];
  direct: boolean;
  evidenceIds: Id[];
  compensatedVolumeIds: Id[];
  actorId?: Id | null;
  recordedAt: Timestamp;
}

export interface DeliveryFinishInput {
  volumeIds: Id[];
  courierId: Id;
  stopId?: Id | null;
  occurredAt: Timestamp;
  proofId?: Id | null;
  directReason?: string;
  directDepotId?: Id | null;
}

export interface DeliveryFailInput {
  volumeIds: Id[];
  courierId: Id;
  stopId?: Id | null;
  occurredAt: Timestamp;
  reasonCode: string;
  evidenceIds?: Id[];
  notes?: string;
}

export interface CompensateInput {
  volumeIds: Id[];
  occurredAt: Timestamp;
  evidenceId: Id;
  reason: string;
}

export interface DeliveryFilter extends ListQuery {
  branchId?: Id;
  clientId?: Id;
  courierId?: Id;
  status?: string;
  from?: string;
  to?: string;
}

// ---------- M17 · Ocorrências ----------
export interface IncidentView extends Base {
  branchId: Id;
  clientId: Id;
  shipmentId: Id;
  reasonCode: string;
  assigneeId?: Id | null;
  occurredAt: Timestamp;
  severity: number;
  status: IncidentStatus;
  publicMessage?: string | null;
  reasonLabel: string;
  publishedAt?: Timestamp | null;
  volumeIds: Id[];
  trackingCode: string;
}

export interface CorrectionView extends Base {
  shipmentId: Id;
  incidentId: Id;
  oldAddress: Address;
  proposedAddress: Address;
  status: CorrectionStatus;
  requesterId: Id;
  approverId?: Id | null;
  reason: string;
  decisionReason?: string | null;
  decidedAt?: Timestamp | null;
  channel: string;
}

export interface IncidentDetail extends IncidentView {
  notes?: string | null;
  evidenceIds: Id[];
  resolution?: string | null;
  timeline: EventView[];
  pendingCorrection?: CorrectionView | null;
  corrections: CorrectionView[];
  publicLabel?: string | null;
  category: string;
}

export interface IncidentOpenInput {
  shipmentId: Id;
  volumeIds: Id[];
  reasonCode: string;
  occurredAt: Timestamp;
  notes?: string;
  evidenceIds?: Id[];
}

export interface IncidentActionInput {
  action: IncidentAction;
  assigneeId?: Id;
  publicMessage?: string;
  note?: string;
  resolution?: string;
  reason?: string;
}

export interface CorrectionDecisionInput {
  decision: 'approve' | 'reject';
  reason: string;
  repriceAcknowledged?: boolean;
  exception?: { reason: string; dueAt: Timestamp };
}

export interface IncidentFilter extends ListQuery {
  branchId?: Id;
  clientId?: Id;
  status?: string;
  reasonCode?: string;
  assigneeId?: Id;
}

export interface ClientIncidentView extends Base {
  shipmentId: Id;
  occurredAt: Timestamp;
  status: IncidentStatus;
  publicReason: string;
  publicMessage: string;
  needsAction: boolean;
  timeline: ClientEventView[];
  trackingCode: string;
  shipmentRef: string;
}

export interface ClientCorrectionView extends Base {
  shipmentId: Id;
  proposedAddress: Address;
  status: CorrectionStatus;
  reason: string;
  decidedAt?: Timestamp | null;
}

// ---------- M18 · Comprovantes ----------
export interface ProofView extends Base {
  shipmentId: Id;
  kind: ProofKind;
  revision: number;
  receiverName: string;
  relation: string;
  method: ProofMethod;
  occurredAt: Timestamp;
  internalNotes?: string | null;
  status: ProofStatus;
  publishedAt?: Timestamp | null;
  invalidationReason?: string | null;
  files: FileView[];
  branchId: Id;
  clientId: Id;
  trackingCode: string;
  attemptId?: Id | null;
  caseId?: Id | null;
  supersedesId?: Id | null;
  supersededById?: Id | null;
  filesRemoved: boolean;
}

export interface ProofCreateInput {
  shipmentId: Id;
  kind: ProofKind;
  receiverName: string;
  relation: string;
  method: ProofMethod;
  fileIds: Id[];
  occurredAt: Timestamp;
  internalNotes?: string;
}

export interface ProofFilter extends ListQuery {
  shipmentId?: Id;
  clientId?: Id;
  status?: string;
  from?: string;
  to?: string;
}

export interface ClientProofView extends Base {
  shipmentId: Id;
  kind: ProofKind;
  revision: number;
  occurredAt: Timestamp;
  publishedAt?: Timestamp | null;
  pdfAvailable: boolean;
  trackingCode: string;
  shipmentRef: string;
}

// ---------- M19 · Reversa ----------
export interface ReverseCounts {
  pending: number;
  resolved: number;
}

export interface ReverseView extends Base {
  branchId: Id;
  clientId: Id;
  shipmentId: Id;
  kind: ReverseKind;
  status: ReverseStatus;
  window?: WindowView | null;
  reason: string;
  attemptsGranted?: number | null;
  counts: ReverseCounts;
  trackingCode: string;
}

export interface ReverseVolumeView {
  volumeId: Id;
  state: ReverseVolumeState;
  resolvedAt?: Timestamp | null;
  proofId?: Id | null;
  code: string;
  ordinal: number;
}

export interface ReverseDetail extends ReverseView {
  destination?: ContactAddress | null;
  decisionReason?: string | null;
  decisionBy?: Id | null;
  lossProposedBy?: Id | null;
  evidenceId?: Id | null;
  chargeId?: Id | null;
  volumes: ReverseVolumeView[];
  extraCharge?: string | null;
  channel: string;
  sourceAttemptId?: Id | null;
  lossVolumeIds: Id[];
  lossReason?: string | null;
  decidedAt?: Timestamp | null;
  cancelReason?: string | null;
  timeline: EventView[];
}

export interface RedeliveryInput {
  shipmentId: Id;
  volumeIds: Id[];
  reason: string;
  window?: WindowInput | null;
}

export interface ReverseDecisionInput {
  decision: 'approve' | 'reject';
  reason: string;
  window?: WindowInput | null;
  extraCharge?: string;
  attemptsGranted?: number;
}

export interface ReturnRequestInput {
  shipmentId: Id;
  volumeIds: Id[];
  destination: ContactAddress;
  reason: string;
}

export interface LossInput {
  volumeIds: Id[];
  evidenceId: Id;
  reason: string;
  stage: 'propose' | 'approve';
}

export interface ReverseFilter extends ListQuery {
  shipmentId?: Id;
  branchId?: Id;
  clientId?: Id;
  status?: string;
  kind?: string;
}

export interface ClientReverseView extends Base {
  shipmentId: Id;
  kind: ReverseKind;
  status: ReverseStatus;
  window?: WindowView | null;
  publicReason: string;
  destinationCity?: string | null;
  counts: ReverseCounts;
  timeline: ClientEventView[];
  trackingCode: string;
  shipmentRef: string;
}

const enc = encodeURIComponent;
const q = (f: object): Query => f as Query;

export const deliveriesApi = {
  /** EP-16-01 */
  list: (f: DeliveryFilter, signal?: AbortSignal) => request<Page<DeliveryView>>('/admin/entregas', { query: q(f), signal }),
  /** EP-16-02 */
  get: (id: Id, signal?: AbortSignal) => request<DeliveryDetail>(`/admin/entregas/${enc(id)}`, { signal }),
  /** EP-16-03 · If-Match da encomenda. */
  finish: (id: Id, version: number, body: DeliveryFinishInput, idempotencyKey: string) =>
    request<DeliveryDetail>(`/admin/entregas/${enc(id)}/concluir`, { method: 'POST', body, ifMatch: version, idempotencyKey }),
  /** EP-16-04 · 202 JobRef. */
  batch: (items: BulkItem[]) => request<JobRef>('/admin/entregas/lotes', { method: 'POST', body: { items } }),
  /** EP-16-05 · If-Match da encomenda. */
  fail: (id: Id, version: number, body: DeliveryFailInput, idempotencyKey: string) =>
    request<AttemptView>(`/admin/entregas/${enc(id)}/tentativas`, { method: 'POST', body, ifMatch: version, idempotencyKey }),
  /** EP-16-06 */
  attempts: (id: Id, f: ListQuery, signal?: AbortSignal) => request<Page<AttemptView>>(`/admin/entregas/${enc(id)}/tentativas`, { query: q(f), signal }),
  /** EP-16-07 · supervisor; If-Match da encomenda. */
  compensate: (id: Id, attemptId: Id, version: number, body: CompensateInput) =>
    request<AttemptView>(`/admin/entregas/${enc(id)}/tentativas/${enc(attemptId)}/compensar`, { method: 'POST', body, ifMatch: version }),
};

export const incidentsApi = {
  /** EP-17-01 */
  list: (f: IncidentFilter, signal?: AbortSignal) => request<Page<IncidentView>>('/admin/ocorrencias', { query: q(f), signal }),
  /** EP-17-02 */
  get: (id: Id, signal?: AbortSignal) => request<IncidentDetail>(`/admin/ocorrencias/${enc(id)}`, { signal }),
  /** EP-17-03 */
  open: (body: IncidentOpenInput, idempotencyKey: string) => request<IncidentDetail>('/admin/ocorrencias', { method: 'POST', body, idempotencyKey }),
  /** EP-17-04 */
  action: (id: Id, version: number, body: IncidentActionInput) =>
    request<IncidentDetail>(`/admin/ocorrencias/${enc(id)}/acoes`, { method: 'POST', body, ifMatch: version }),
  /** EP-17-10 · 202 JobRef. */
  batch: (items: BulkItem[]) => request<JobRef>('/admin/ocorrencias/lotes', { method: 'POST', body: { items } }),
  /** EP-17-07 */
  requestCorrection: (shipmentId: Id, body: { address: Address; reason: string }, idempotencyKey: string) =>
    request<CorrectionView>(`/admin/encomendas/${enc(shipmentId)}/correcoes-de-endereco`, { method: 'POST', body, idempotencyKey }),
  /** EP-17-09 */
  decideCorrection: (id: Id, version: number, body: CorrectionDecisionInput) =>
    request<CorrectionView>(`/admin/correcoes-de-endereco/${enc(id)}/decidir`, { method: 'POST', body, ifMatch: version }),
};

export const proofsApi = {
  /** EP-18-01 */
  list: (f: ProofFilter, signal?: AbortSignal) => request<Page<ProofView>>('/admin/comprovantes', { query: q(f), signal }),
  /** EP-18-02 */
  get: (id: Id, signal?: AbortSignal) => request<ProofView>(`/admin/comprovantes/${enc(id)}`, { signal }),
  /** EP-18-03 */
  create: (body: ProofCreateInput, idempotencyKey: string) => request<ProofView>('/admin/comprovantes', { method: 'POST', body, idempotencyKey }),
  /** EP-18-04 */
  validate: (id: Id, version: number) => request<ProofView>(`/admin/comprovantes/${enc(id)}/validar`, { method: 'POST', body: {}, ifMatch: version }),
  /** EP-18-05 */
  invalidate: (id: Id, version: number, reason: string) =>
    request<ProofView>(`/admin/comprovantes/${enc(id)}/invalidar`, { method: 'POST', body: { reason }, ifMatch: version }),
  /** EP-18-06 */
  publish: (id: Id, version: number) => request<ProofView>(`/admin/comprovantes/${enc(id)}/publicar`, { method: 'POST', body: {}, ifMatch: version }),
  /** EP-18-10 */
  replace: (id: Id, version: number, newProofId: Id, reason: string) =>
    request<ProofView>(`/admin/comprovantes/${enc(id)}/substituir`, { method: 'POST', body: { newProofId, reason }, ifMatch: version }),
  /** EP-18-07 · PDF interno (auditado). */
  download: (p: Pick<ProofView, 'id' | 'trackingCode' | 'revision'>) => download(`/admin/comprovantes/${enc(p.id)}/arquivo`, `comprovante-${p.trackingCode}-r${p.revision}.pdf`),
};

export const reverseApi = {
  /** EP-19-01 */
  list: (f: ReverseFilter, signal?: AbortSignal) => request<Page<ReverseView>>('/admin/reversa', { query: q(f), signal }),
  /** EP-19-02 */
  get: (id: Id, signal?: AbortSignal) => request<ReverseDetail>(`/admin/reversa/${enc(id)}`, { signal }),
  /** EP-19-03 */
  requestRedelivery: (body: RedeliveryInput, idempotencyKey: string) => request<ReverseView>('/admin/reentregas', { method: 'POST', body, idempotencyKey }),
  /** EP-19-04 */
  decide: (id: Id, version: number, body: ReverseDecisionInput) => request<ReverseView>(`/admin/reversa/${enc(id)}/decidir`, { method: 'POST', body, ifMatch: version }),
  /** EP-19-05 */
  schedule: (id: Id, version: number, window: WindowInput) =>
    request<ReverseView>(`/admin/reentregas/${enc(id)}/programar`, { method: 'POST', body: { window }, ifMatch: version }),
  /** EP-19-09 */
  requestReturn: (body: ReturnRequestInput, idempotencyKey: string) => request<ReverseView>('/admin/devolucoes', { method: 'POST', body, idempotencyKey }),
  /** EP-19-10 */
  confirmReturn: (id: Id, version: number, body: { volumeIds: Id[]; proofId: Id; occurredAt: Timestamp }) =>
    request<ReverseView>(`/admin/devolucoes/${enc(id)}/confirmar`, { method: 'POST', body, ifMatch: version }),
  /** EP-19-11 */
  recordLoss: (id: Id, version: number, body: LossInput) => request<ReverseView>(`/admin/reversa/${enc(id)}/registrar-perda`, { method: 'POST', body, ifMatch: version }),
  /** EP-19-12 */
  cancel: (id: Id, version: number, reason: string) => request<ReverseView>(`/admin/reversa/${enc(id)}/cancelar`, { method: 'POST', body: { reason }, ifMatch: version }),
  /** EP-19-13 */
  createLoss: (body: { shipmentId: Id; volumeIds: Id[]; evidenceId: Id; reason: string }, idempotencyKey: string) =>
    request<ReverseView>('/admin/perdas', { method: 'POST', body, idempotencyKey }),
  /** EP-19-14 */
  compensateReturn: (id: Id, version: number, body: CompensateInput) =>
    request<ReverseView>(`/admin/devolucoes/${enc(id)}/compensar`, { method: 'POST', body, ifMatch: version }),
};

export const clientExecutionApi = {
  /** EP-17-05 */
  incidents: (f: ListQuery & { status?: string; needsAction?: boolean }, signal?: AbortSignal) =>
    request<Page<ClientIncidentView>>('/cliente/ocorrencias', { query: q(f), signal }),
  /** EP-17-06 */
  incident: (id: Id, signal?: AbortSignal) => request<ClientIncidentView>(`/cliente/ocorrencias/${enc(id)}`, { signal }),
  /** EP-17-08 */
  requestCorrection: (shipmentId: Id, body: { address: Address; reason: string }, idempotencyKey: string) =>
    request<ClientCorrectionView>(`/cliente/encomendas/${enc(shipmentId)}/correcoes-de-endereco`, { method: 'POST', body, idempotencyKey }),
  /** EP-17-11 */
  corrections: (shipmentId: Id, signal?: AbortSignal) =>
    request<Page<ClientCorrectionView>>(`/cliente/encomendas/${enc(shipmentId)}/correcoes-de-endereco`, { query: { pageSize: 20 }, signal }),
  /** EP-18-08 */
  proofs: (f: ListQuery & { shipmentId?: Id; kind?: string }, signal?: AbortSignal) => request<Page<ClientProofView>>('/cliente/comprovantes', { query: q(f), signal }),
  /** EP-18-09 */
  downloadProof: (p: Pick<ClientProofView, 'id' | 'trackingCode' | 'revision'>) =>
    download(`/cliente/comprovantes/${enc(p.id)}/arquivo`, `comprovante-${p.trackingCode}-r${p.revision}.pdf`),
  /** EP-19-06 */
  reverse: (f: ListQuery & { status?: string; kind?: string }, signal?: AbortSignal) => request<Page<ClientReverseView>>('/cliente/reversa', { query: q(f), signal }),
  /** EP-19-07 */
  reverseCase: (id: Id, signal?: AbortSignal) => request<ClientReverseView>(`/cliente/reversa/${enc(id)}`, { signal }),
  /** EP-19-08 · lista vazia de volumes = todos os volumes com insucesso vigente. */
  requestRedelivery: (body: RedeliveryInput, idempotencyKey: string) => request<ClientReverseView>('/cliente/reentregas', { method: 'POST', body, idempotencyKey }),
};
