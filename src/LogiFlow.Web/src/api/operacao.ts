import { download, request, type Query } from './http';
import type { Address, Id, JobRef, Page, Timestamp } from './types';
import type { ListQuery } from './endpoints';
import type { VolumeInput, WindowInput } from './cadastros-types';

/**
 * PK-04 · cliente tipado de M09 (coletas), M10 (encomendas) e M11 (minutas e etiquetas). Comandos de estado usam
 * `If-Match` com a versão lida e `Idempotency-Key` (gerada pelo cliente HTTP em todo POST, ou mantida pelo formulário
 * para repetir com segurança). Emissões e lotes respondem 202 com JobRef; o acompanhamento é por processamentos.
 */

export type PickupStatus = 'requested' | 'scheduled' | 'assigned' | 'collected' | 'failed' | 'canceled';
export type TrackingState = 'requested' | 'accepted' | 'in-operation' | 'delivered' | 'closed-partially' | 'returned' | 'canceled';
export type VolumeState = 'no-custody' | 'at-depot' | 'with-courier' | 'in-transfer' | 'delivered' | 'returned' | 'lost';
export type HolderKind = 'none' | 'depot' | 'courier' | 'transfer' | 'recipient' | 'returned' | 'lost';
export type DocumentKind = 'waybill' | 'label';
export type DocumentFormat = 'a4' | 'label100x150';
export type DocumentStatus = 'pending' | 'active' | 'superseded' | 'canceled' | 'failed';

export interface WindowView {
  startAt: Timestamp;
  endAt: Timestamp;
}

export interface ContactAddress {
  name: string;
  phone?: string | null;
  email?: string | null;
  address: Address;
}

export interface CoverageException {
  reason: string;
  dueAt: Timestamp;
}

export interface Holder {
  kind: HolderKind;
  id?: Id | null;
  branchId?: Id | null;
  locationLabel?: string | null;
}

export interface FieldChange {
  field: string;
  before?: string | null;
  after?: string | null;
}

export interface EventView {
  id: Id;
  sequence: number;
  eventType: string;
  occurredAt: Timestamp;
  recordedAt: Timestamp;
  actorId?: Id | null;
  sourceId?: Id | null;
  summary: string;
  changes?: FieldChange[] | null;
}

export interface ClientEventView {
  eventType: string;
  occurredAt: Timestamp;
  municipality?: string | null;
  label: string;
  detail?: string | null;
  action?: string | null;
}

interface Base {
  id: Id;
  version: number;
  createdAt: Timestamp;
  updatedAt: Timestamp;
}

// ---------- M09 · Coletas ----------
export interface PickupInput {
  ref: string;
  origin: ContactAddress;
  window: WindowInput;
  serviceId: Id;
  expectedVolumes: number;
  notes?: string;
}

export interface AdminPickupInput extends PickupInput {
  clientId: Id;
  branchId: Id;
}

export interface PickupView extends Base {
  branchId: Id;
  clientId: Id;
  ref: string;
  serviceId: Id;
  window: WindowView;
  expectedVolumes: number;
  courierId?: Id | null;
  status: PickupStatus;
  collectedAt?: Timestamp | null;
  originCity: string;
}

export interface PickupDetail extends PickupView {
  origin: ContactAddress;
  notes?: string | null;
  vehicleId?: Id | null;
  exception?: CoverageException | null;
  shipmentIds: Id[];
  timeline: EventView[];
  collectedVolumes?: number | null;
  discrepancyReason?: string | null;
  failureReasonCode?: string | null;
}

export interface ClientPickupView extends Base {
  ref: string;
  serviceId: Id;
  window: WindowView;
  expectedVolumes: number;
  status: PickupStatus;
  collectedAt?: Timestamp | null;
  originCity: string;
}

export interface ClientPickupDetail extends ClientPickupView {
  origin: ContactAddress;
  notes?: string | null;
  timeline: ClientEventView[];
}

export interface PickupAcceptInput {
  window: WindowInput;
  exception?: CoverageException;
  explicitPrice?: string;
  reason?: string;
}

export interface AssignInput {
  courierId: Id;
  vehicleId: Id;
  window: WindowInput;
}

export interface CollectInput {
  shipmentIds: Id[];
  volumeIds: Id[];
  occurredAt: Timestamp;
  discrepancyReason?: string;
}

export interface FailInput {
  reasonCode: string;
  occurredAt: Timestamp;
  notes?: string;
}

// ---------- M10 · Encomendas ----------
export interface ShipmentInput {
  ref: string;
  origin: ContactAddress;
  destination: ContactAddress;
  recipientId?: Id;
  serviceId: Id;
  volumes: VolumeInput[];
  window?: WindowInput;
  notes?: string;
  extraCodes?: string[];
}

export interface AdminShipmentInput extends ShipmentInput {
  clientId: Id;
  branchId: Id;
}

export interface VolumeCounts {
  expected: number;
  delivered: number;
  returned: number;
  lost: number;
  pending: number;
}

export interface ShipmentView extends Base {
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
}

export interface VolumeView extends Base {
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
  shipmentState?: TrackingState | null;
  shipmentTrackingCode?: string | null;
  shipmentVolumes?: number | null;
}

export interface ShipmentDetail extends ShipmentView {
  origin: ContactAddress;
  destination: ContactAddress;
  recipientId?: Id | null;
  notes?: string | null;
  extraCodes: string[];
  areaId?: Id | null;
  volumes: VolumeView[];
  pickupId?: Id | null;
}

export interface ClientShipmentView extends Base {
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
}

export interface ClientShipmentDetail extends ClientShipmentView {
  destination: { municipality: string; uf: string; cep: string; street: string; number: string; district: string; complement?: string | null };
  volumes: { ordinal: number; state: VolumeState }[];
  eligibleActions: string[];
}

export interface ShipmentAcceptInput {
  quoteId?: Id;
  explicitPrice?: string;
  exception?: CoverageException;
  reason?: string;
}

// ---------- M11 · Documentos ----------
export interface DocumentView extends Base {
  shipmentId: Id;
  volumeId?: Id | null;
  kind: DocumentKind;
  format: DocumentFormat;
  number: string;
  revision: number;
  status: DocumentStatus;
  templateVersion: string;
  fileReady: boolean;
  issuedAt?: Timestamp | null;
  reason?: string | null;
  createdBy?: Id | null;
}

export interface DocumentIssueInput {
  kind: DocumentKind;
  format: DocumentFormat;
  volumeIds?: Id[];
  reason?: string;
}

export interface BulkItem {
  itemKey: string;
  id: Id;
  version: number;
  action: string;
  payload?: unknown;
}

// ---------- Filtros ----------
export interface PickupFilter extends ListQuery {
  branchId?: Id;
  clientId?: Id;
  status?: string;
  from?: string;
  to?: string;
  courierId?: Id;
}

export interface ShipmentFilter extends ListQuery {
  branchId?: Id;
  clientId?: Id;
  serviceId?: Id;
  status?: string;
  from?: string;
  to?: string;
}

export interface DocumentFilter extends ListQuery {
  shipmentId?: Id;
  kind?: DocumentKind;
  status?: DocumentStatus;
}

const enc = encodeURIComponent;
const q = (f: object): Query => f as Query;

export const pickupsApi = {
  /** EP-09-01 */
  list: (f: PickupFilter, signal?: AbortSignal) => request<Page<PickupView>>('/admin/coletas', { query: q(f), signal }),
  /** EP-09-02 */
  get: (id: Id, signal?: AbortSignal) => request<PickupDetail>(`/admin/coletas/${enc(id)}`, { signal }),
  /** EP-09-03 */
  create: (body: AdminPickupInput, idempotencyKey: string) => request<PickupView>('/admin/coletas', { method: 'POST', body, idempotencyKey }),
  /** EP-09-04 */
  accept: (id: Id, version: number, body: PickupAcceptInput) => request<PickupView>(`/admin/coletas/${enc(id)}/aceitar`, { method: 'POST', body, ifMatch: version }),
  /** EP-09-05 */
  reschedule: (id: Id, version: number, body: { window: WindowInput; reason: string }) =>
    request<PickupView>(`/admin/coletas/${enc(id)}/reagendar`, { method: 'POST', body, ifMatch: version }),
  /** EP-09-06 */
  cancel: (id: Id, version: number, reason: string) => request<PickupView>(`/admin/coletas/${enc(id)}/cancelar`, { method: 'POST', body: { reason }, ifMatch: version }),
  /** EP-09-07 */
  assign: (id: Id, version: number, body: AssignInput) => request<PickupView>(`/admin/coletas/${enc(id)}/atribuir`, { method: 'POST', body, ifMatch: version }),
  /** EP-09-08 */
  collect: (id: Id, version: number, body: CollectInput, idempotencyKey: string) =>
    request<PickupDetail>(`/admin/coletas/${enc(id)}/recolher`, { method: 'POST', body, ifMatch: version, idempotencyKey }),
  /** EP-09-09 */
  fail: (id: Id, version: number, body: FailInput) => request<PickupDetail>(`/admin/coletas/${enc(id)}/insucesso`, { method: 'POST', body, ifMatch: version }),
  /** EP-09-10 */
  batch: (items: BulkItem[]) => request<JobRef>('/admin/coletas/lotes', { method: 'POST', body: { items } }),
};

export const shipmentsApi = {
  /** EP-10-01 */
  list: (f: ShipmentFilter, signal?: AbortSignal) => request<Page<ShipmentView>>('/admin/encomendas', { query: q(f), signal }),
  /** EP-10-02 */
  get: (id: Id, signal?: AbortSignal) => request<ShipmentDetail>(`/admin/encomendas/${enc(id)}`, { signal }),
  /** EP-10-03 · referência repetida com o mesmo conteúdo devolve o pedido existente. */
  create: (body: AdminShipmentInput, idempotencyKey: string) => request<ShipmentView>('/admin/encomendas', { method: 'POST', body, idempotencyKey }),
  /** EP-10-04 · alteração parcial antes do aceite. */
  patch: (id: Id, version: number, body: Partial<ShipmentInput>) => request<ShipmentDetail>(`/admin/encomendas/${enc(id)}`, { method: 'PATCH', body, ifMatch: version }),
  /** EP-10-05 */
  accept: (id: Id, version: number, body: ShipmentAcceptInput) => request<ShipmentDetail>(`/admin/encomendas/${enc(id)}/aceitar`, { method: 'POST', body, ifMatch: version }),
  /** EP-10-06 */
  cancel: (id: Id, version: number, reason: string) => request<ShipmentView>(`/admin/encomendas/${enc(id)}/cancelar`, { method: 'POST', body: { reason }, ifMatch: version }),
  /** EP-10-07 */
  batch: (items: BulkItem[]) => request<JobRef>('/admin/encomendas/lotes', { method: 'POST', body: { items } }),
  /** EP-10-08 */
  events: (id: Id, f: ListQuery, signal?: AbortSignal) => request<Page<EventView>>(`/admin/encomendas/${enc(id)}/eventos`, { query: q(f), signal }),
};

export const documentsApi = {
  /** EP-11-01 */
  list: (f: DocumentFilter, signal?: AbortSignal) => request<Page<DocumentView>>('/admin/documentos', { query: q(f), signal }),
  /** EP-11-02 · 202 JobRef. */
  issue: (shipmentId: Id, body: DocumentIssueInput) => request<JobRef>(`/admin/encomendas/${enc(shipmentId)}/documentos`, { method: 'POST', body }),
  /** EP-11-03 · PDF autenticado (anexo). */
  download: (d: Pick<DocumentView, 'id' | 'kind' | 'number' | 'revision'>) =>
    download(`/admin/documentos/${enc(d.id)}/arquivo`, `${d.kind === 'waybill' ? 'minuta' : 'etiqueta'}-${d.number}-r${d.revision}.pdf`),
  /** EP-11-04 */
  batch: (items: BulkItem[]) => request<JobRef>('/admin/documentos/lotes', { method: 'POST', body: { items } }),
  /** EP-11-05 · teclado ou QR (mesmo texto). */
  scan: (code: string, signal?: AbortSignal) => request<VolumeView>(`/admin/volumes/por-codigo/${enc(code)}`, { signal }),
};

export const clientPickupsApi = {
  /** EP-09-11 */
  list: (f: ListQuery & { status?: string; from?: string; to?: string }, signal?: AbortSignal) => request<Page<ClientPickupView>>('/cliente/coletas', { query: q(f), signal }),
  /** EP-09-12 */
  get: (id: Id, signal?: AbortSignal) => request<ClientPickupDetail>(`/cliente/coletas/${enc(id)}`, { signal }),
  /** EP-09-13 */
  create: (body: PickupInput, idempotencyKey: string) => request<ClientPickupView>('/cliente/coletas', { method: 'POST', body, idempotencyKey }),
  /** EP-09-14 */
  cancel: (id: Id, version: number, reason: string) => request<ClientPickupView>(`/cliente/coletas/${enc(id)}/cancelar`, { method: 'POST', body: { reason }, ifMatch: version }),
};

export const clientShipmentsApi = {
  /** EP-10-09 */
  list: (f: ListQuery & { status?: string; from?: string; to?: string }, signal?: AbortSignal) => request<Page<ClientShipmentView>>('/cliente/encomendas', { query: q(f), signal }),
  /** EP-10-10 */
  create: (body: ShipmentInput, idempotencyKey: string) => request<ClientShipmentView>('/cliente/encomendas', { method: 'POST', body, idempotencyKey }),
  /** EP-10-11 */
  get: (id: Id, signal?: AbortSignal) => request<ClientShipmentDetail>(`/cliente/encomendas/${enc(id)}`, { signal }),
  /** EP-10-12 */
  events: (id: Id, f: ListQuery, signal?: AbortSignal) => request<Page<ClientEventView>>(`/cliente/encomendas/${enc(id)}/eventos`, { query: q(f), signal }),
  /** EP-10-13 */
  cancel: (id: Id, version: number, reason: string) => request<ClientShipmentView>(`/cliente/encomendas/${enc(id)}/cancelar`, { method: 'POST', body: { reason }, ifMatch: version }),
};
