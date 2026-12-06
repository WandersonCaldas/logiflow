import { download, request, type Query } from './http';
import type { Id, JobRef, Page, Timestamp } from './types';
import type { ListQuery } from './endpoints';
import type { BulkItem, Holder, VolumeState } from './operacao';

/**
 * PK-07 · cliente tipado de M12 (custódia completa, conciliação e compensação) e M13 (expedição e transferências).
 * Comandos sobre volume, conciliação, expedição e transferência usam `If-Match` (versão do recurso) e
 * `Idempotency-Key`; lotes respondem 202 com JobRef. A relação de transferência é PDF privado (download).
 */

interface Base {
  id: Id;
  version: number;
  createdAt: Timestamp;
  updatedAt: Timestamp;
}

export type BlockReason = 'damaged' | 'unexpected' | 'missing' | 'transfer';
export type ScanResult = 'ok' | 'missing' | 'unexpected' | 'duplicate' | 'damaged';
export type Decision = 'accept-count' | 'keep-blocked' | 'release' | 'resolve-loss';
export type ReconciliationStatus = 'open' | 'resolved';
export type DispatchStatus = 'open' | 'checked' | 'released' | 'canceled';
export type TransferStatus = 'prepared' | 'in-transit' | 'partial' | 'received' | 'closed-with-discrepancy' | 'canceled';
export type TransferItemStatus = 'planned' | 'in-transit' | 'received' | 'resolved';

/** CustodyView (EP-12-01): volume com posse, bloqueio e posição de triagem. */
export interface CustodyView extends Base {
  branchId: Id;
  clientId: Id;
  shipmentId: Id;
  ordinal: number;
  code: string;
  weightKg: string;
  lengthCm: string;
  widthCm: string;
  heightCm: string;
  state: VolumeState;
  holder: Holder;
  lastMovementAt?: Timestamp | null;
  blocked: boolean;
  depotId?: Id | null;
  sortingLabel?: string | null;
  blockReason?: BlockReason | null;
  shipmentTrackingCode?: string | null;
}

export interface CustodyCounters {
  states: Partial<Record<VolumeState, number>>;
  blocked: number;
}

export interface MovementView {
  id: Id;
  volumeId: Id;
  fromHolder: Holder;
  toHolder: Holder;
  action: string;
  occurredAt: Timestamp;
  recordedAt: Timestamp;
  actorId?: Id | null;
  sequence: number;
  sourceType: string;
  sourceId?: Id | null;
  reversesId?: Id | null;
  reason?: string | null;
  evidenceId?: Id | null;
  reversed: boolean;
}

export interface ReconciliationItemView {
  id: Id;
  volumeId?: Id | null;
  scannedCode?: string | null;
  result: ScanResult;
  resolution?: string | null;
  decision?: Decision | null;
  evidenceId?: Id | null;
}

export interface ReconciliationView extends Base {
  branchId: Id;
  depotId: Id;
  status: ReconciliationStatus;
  occurredAt: Timestamp;
  actorId: Id;
  reason?: string | null;
  items: ReconciliationItemView[];
  unknownCount: number;
}

export interface Discrepancy {
  code?: string | null;
  reason: ScanResult | 'ineligible' | 'invalid';
  count: number;
}

export interface DispatchView extends Base {
  branchId: Id;
  manifestId: Id;
  depotId: Id;
  status: DispatchStatus;
  releasedAt?: Timestamp | null;
  expected: number;
  checked: number;
  manifestNumber: string;
  manifestRevision: number;
  courierId: Id;
  vehicleId: Id;
}

export interface DispatchItemView {
  volumeId: Id;
  code: string;
  status: 'pending' | 'checked' | 'damaged' | 'ineligible';
}

export interface DispatchDetail extends DispatchView {
  items: DispatchItemView[];
  discrepancies: Discrepancy[];
  reason?: string | null;
}

export interface TransferView extends Base {
  fromBranchId: Id;
  toBranchId: Id;
  fromDepotId: Id;
  toDepotId: Id;
  status: TransferStatus;
  sentAt?: Timestamp | null;
  closedAt?: Timestamp | null;
  number: string;
  expected: number;
  sent: number;
  received: number;
}

export interface TransferItemView {
  volumeId: Id;
  code: string;
  status: TransferItemStatus;
  receivedAt?: Timestamp | null;
  resolution?: string | null;
}

export interface TransferDetail extends TransferView {
  responsibleId: Id;
  reason?: string | null;
  items: TransferItemView[];
  fileReady: boolean;
  discrepancies: Discrepancy[];
}

export interface TransferDepotView {
  depotId: Id;
  depotCode: string;
  depotName: string;
  branchId: Id;
  branchCode: string;
  branchName: string;
}

export interface ResolutionInput {
  itemId?: Id;
  volumeId?: Id;
  decision: Decision;
  evidenceId?: Id | null;
  note: string;
}

export interface CustodyFilter extends ListQuery {
  branchId?: Id;
  depotId?: Id;
  holderId?: Id;
  state?: string;
  clientId?: Id;
  blocked?: boolean;
}

export interface ReconciliationFilter extends ListQuery {
  depotId?: Id;
  status?: string;
}

export interface DispatchFilter extends ListQuery {
  branchId?: Id;
  depotId?: Id;
  status?: string;
  from?: string;
  to?: string;
}

export interface TransferFilter extends ListQuery {
  branchId?: Id;
  status?: string;
  from?: string;
  to?: string;
}

const enc = encodeURIComponent;
const q = (f: object): Query => f as Query;

export const custodyApi = {
  /** EP-12-01 */
  list: (f: CustodyFilter, signal?: AbortSignal) => request<Page<CustodyView>>('/admin/custodia/volumes', { query: q(f), signal }),
  /** TL-12-01 · contadores por estado no mesmo recorte. */
  counters: (f: Pick<CustodyFilter, 'branchId' | 'depotId' | 'holderId' | 'clientId'>, signal?: AbortSignal) =>
    request<CustodyCounters>('/admin/custodia/volumes/contadores', { query: q(f), signal }),
  get: (id: Id, signal?: AbortSignal) => request<CustodyView>(`/admin/custodia/volumes/${enc(id)}`, { signal }),
  /** EP-12-06 */
  movements: (id: Id, f: ListQuery, signal?: AbortSignal) => request<Page<MovementView>>(`/admin/custodia/volumes/${enc(id)}/movimentos`, { query: q(f), signal }),
  /** EP-12-02 */
  receive: (id: Id, version: number, body: { depotId: Id; occurredAt: string; condition: 'ok' | 'damaged'; sourceMovementId?: Id }) =>
    request<MovementView>(`/admin/custodia/volumes/${enc(id)}/receber`, { method: 'POST', body, ifMatch: version }),
  /** EP-12-03 */
  sort: (id: Id, version: number, body: { depotId: Id; sortingLabel: string; occurredAt: string }) =>
    request<MovementView>(`/admin/custodia/volumes/${enc(id)}/triar`, { method: 'POST', body, ifMatch: version }),
  /** EP-12-04 · 202 JobRef. */
  batch: (items: BulkItem[]) => request<JobRef>('/admin/custodia/lotes', { method: 'POST', body: { items } }),
  /** EP-12-09 */
  compensate: (id: Id, version: number, body: { movementId: Id; occurredAt: string; evidenceId: Id; reason: string }) =>
    request<MovementView>(`/admin/custodia/volumes/${enc(id)}/compensar`, { method: 'POST', body, ifMatch: version }),
};

export const reconciliationsApi = {
  /** EP-12-07 */
  list: (f: ReconciliationFilter, signal?: AbortSignal) => request<Page<ReconciliationView>>('/admin/custodia/conciliacoes', { query: q(f), signal }),
  get: (id: Id, signal?: AbortSignal) => request<ReconciliationView>(`/admin/custodia/conciliacoes/${enc(id)}`, { signal }),
  /** EP-12-05 */
  create: (body: { depotId: Id; expectedVolumeIds: Id[]; scannedCodes: string[]; damagedCodes?: string[]; occurredAt: string }, idempotencyKey?: string) =>
    request<ReconciliationView>('/admin/custodia/conciliacoes', { method: 'POST', body, idempotencyKey }),
  /** EP-12-08 */
  resolve: (id: Id, version: number, body: { items: ResolutionInput[]; reason: string }) =>
    request<ReconciliationView>(`/admin/custodia/conciliacoes/${enc(id)}/resolver`, { method: 'POST', body, ifMatch: version }),
};

export const dispatchesApi = {
  /** EP-13-01 */
  list: (f: DispatchFilter, signal?: AbortSignal) => request<Page<DispatchView>>('/admin/expedicoes', { query: q(f), signal }),
  /** EP-13-02 */
  get: (id: Id, signal?: AbortSignal) => request<DispatchDetail>(`/admin/expedicoes/${enc(id)}`, { signal }),
  /** EP-13-03 · sem depósito: o de início da rota do romaneio. */
  open: (body: { manifestId: Id; depotId?: Id }, idempotencyKey?: string) => request<DispatchView>('/admin/expedicoes', { method: 'POST', body, idempotencyKey }),
  /** EP-13-04 */
  check: (id: Id, version: number, body: { scannedCodes: string[]; damagedCodes?: string[] }) =>
    request<DispatchDetail>(`/admin/expedicoes/${enc(id)}/conferir`, { method: 'POST', body, ifMatch: version }),
  /** EP-13-05 */
  release: (id: Id, version: number, occurredAt: string) =>
    request<DispatchDetail>(`/admin/expedicoes/${enc(id)}/liberar`, { method: 'POST', body: { occurredAt }, ifMatch: version }),
  /** EP-13-06 · 202 JobRef (abrir: id = romaneio; liberar: id = expedição). */
  batch: (items: BulkItem[]) => request<JobRef>('/admin/expedicoes/lotes', { method: 'POST', body: { items } }),
  /** EP-13-07 */
  cancel: (id: Id, version: number, reason: string) =>
    request<DispatchView>(`/admin/expedicoes/${enc(id)}/cancelar`, { method: 'POST', body: { reason }, ifMatch: version }),
};

export const transfersApi = {
  /** EP-13-08 */
  list: (f: TransferFilter, signal?: AbortSignal) => request<Page<TransferView>>('/admin/transferencias', { query: q(f), signal }),
  /** EP-13-09 */
  get: (id: Id, signal?: AbortSignal) => request<TransferDetail>(`/admin/transferencias/${enc(id)}`, { signal }),
  /** Depósitos ativos de todas as filiais (destino). */
  depots: (signal?: AbortSignal) => request<TransferDepotView[]>('/admin/transferencias/depositos', { signal }),
  /** EP-13-10 */
  create: (body: { fromDepotId: Id; toDepotId: Id; responsibleId: Id; volumeIds: Id[] }, idempotencyKey?: string) =>
    request<TransferDetail>('/admin/transferencias', { method: 'POST', body, idempotencyKey }),
  /** EP-13-11 */
  ship: (id: Id, version: number, body: { scannedCodes: string[]; occurredAt: string }) =>
    request<TransferDetail>(`/admin/transferencias/${enc(id)}/embarcar`, { method: 'POST', body, ifMatch: version }),
  /** EP-13-12 */
  receive: (id: Id, version: number, body: { scannedCodes: string[]; occurredAt: string; discrepancies?: ResolutionInput[] }) =>
    request<TransferDetail>(`/admin/transferencias/${enc(id)}/receber`, { method: 'POST', body, ifMatch: version }),
  /** EP-13-13 */
  cancel: (id: Id, version: number, reason: string) =>
    request<TransferDetail>(`/admin/transferencias/${enc(id)}/cancelar`, { method: 'POST', body: { reason }, ifMatch: version }),
  /** EP-13-14 · relação A4. */
  download: (t: Pick<TransferView, 'id' | 'number'>) => download(`/admin/transferencias/${enc(t.id)}/arquivo`, `transferencia-${t.number}.pdf`),
};
