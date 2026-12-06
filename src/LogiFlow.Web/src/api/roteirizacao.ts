import { download, request, type Query } from './http';
import type { Id, JobRef, Page, Timestamp } from './types';
import type { ListQuery } from './endpoints';
import type { WindowInput } from './cadastros-types';
import type { BulkItem, HolderKind, VolumeState, WindowView } from './operacao';

/**
 * PK-08 · cliente tipado de M14 (rotas e roteirização) e M15 (romaneios). Rotas são criadas por PUT com UUID proposto
 * (`If-None-Match: *`) e alteradas com `If-Match`; comandos de estado usam `If-Match` e `Idempotency-Key`. A
 * roteirização e o lote de impressão respondem 202 com JobRef.
 */

export type RouteStatus = 'draft' | 'published' | 'executing' | 'completed' | 'canceled';
export type StopKind = 'pickup' | 'delivery' | 'return';
export type StopStatus = 'planned' | 'executed' | 'failed';
export type ManifestStatus = 'draft' | 'closed' | 'executing' | 'finished' | 'canceled';
export type OptimizationState = 'queued' | 'running' | 'completed' | 'failed' | 'canceled' | 'partial';

interface Base {
  id: Id;
  version: number;
  createdAt: Timestamp;
  updatedAt: Timestamp;
}

export interface Coordinates {
  lat: string | number;
  lng: string | number;
}

export interface StopInput {
  id: Id;
  kind: StopKind;
  targetId: Id;
  volumeIds?: Id[];
  window: WindowInput;
  coordinates?: Coordinates | null;
  travelMinutes?: number | null;
  serviceMinutes: number;
}

export interface RouteInput {
  branchId: Id;
  startDepotId: Id;
  endDepotId: Id;
  courierId: Id;
  vehicleId: Id;
  window: WindowInput;
  breaks: WindowInput[];
  returnTravelMinutes?: number | null;
  stops: StopInput[];
}

export interface RouteView extends Base {
  branchId: Id;
  startDepotId: Id;
  endDepotId: Id;
  courierId: Id;
  vehicleId: Id;
  window: WindowView;
  status: RouteStatus;
  stopsCount: number;
  volumeCount: number;
  totalMinutes: number;
  date: string;
  manifestId?: Id | null;
}

export interface RouteStopView {
  id: Id;
  ordinal: number;
  kind: StopKind;
  targetId: Id;
  volumeIds: Id[];
  window: WindowView;
  travelMinutes: number;
  serviceMinutes: number;
  eta: Timestamp;
  status: StopStatus;
  label: string;
  coordinates?: { lat: number; lng: number } | null;
  kmEstimate?: string | null;
  travelEstimated: boolean;
}

export interface RouteDetail extends RouteView {
  breaks: WindowView[];
  returnTravelMinutes: number;
  publishedAt?: Timestamp | null;
  engineVersion?: string | null;
  stops: RouteStopView[];
  returnTravelEstimated: boolean;
  returnKmEstimate?: string | null;
  peakKg: string;
  peakCubicM: string;
  peakVolumes: number;
  estimate: { travelFactor: string; travelSpeedKmh: string; engineVersion: string };
  statusReason?: string | null;
}

export interface FieldError {
  field: string;
  code: string;
  message: string;
}

export interface RouteValidation {
  valid: boolean;
  errors: FieldError[];
  estimatedMinutes: number;
  peakKg: string;
  peakCubicM: string;
  peakVolumes: number;
}

export interface ResourceInput {
  courierId: Id;
  vehicleId: Id;
  startDepotId: Id;
  endDepotId: Id;
  window: WindowInput;
  breaks?: WindowInput[];
  returnTravelMinutes?: number | null;
}

export interface OptimizationInput {
  branchId: Id;
  date: string;
  candidateStops: StopInput[];
  resources: ResourceInput[];
}

export interface ProposalStop {
  id: Id;
  kind: StopKind;
  targetId: Id;
  volumeIds: Id[];
  window: WindowView;
  coordinates?: { lat: number; lng: number } | null;
  travelMinutes?: number | null;
  serviceMinutes: number;
  eta?: Timestamp | null;
}

export interface ProposalRoute {
  id: Id;
  resource: {
    courierId: Id;
    vehicleId: Id;
    startDepotId: Id;
    endDepotId: Id;
    window: WindowView;
    breaks: WindowView[];
    returnTravelMinutes?: number | null;
  };
  stops: ProposalStop[];
  validation: RouteValidation;
  applied: boolean;
}

export interface OptimizationView extends Base {
  branchId: Id;
  requestedAt: Timestamp;
  policyVersion: string;
  engineVersion: string;
  state: OptimizationState;
  routes: ProposalRoute[];
  unassigned: { stopId: Id; code: string; detail: string }[];
  date: string;
  durationMs?: number | null;
}

export interface ManifestView extends Base {
  branchId: Id;
  routeId: Id;
  number: string;
  currentRevision: number;
  status: ManifestStatus;
  closedAt?: Timestamp | null;
  finishedAt?: Timestamp | null;
  courierId: Id;
  vehicleId: Id;
  stopsCount: number;
  volumeCount: number;
  date: string;
}

export interface ManifestStop {
  ordinal: number;
  kind: StopKind;
  targetId: Id;
  status: StopStatus;
  window: WindowView;
  volumeIds: Id[];
  stopId: Id;
  label: string;
  eta: Timestamp;
}

export interface ManifestRevision {
  revision: number;
  closedAt: Timestamp;
  supersededAt?: Timestamp | null;
  fileReady: boolean;
  reason?: string | null;
}

export interface ManifestVolume {
  id: Id;
  code: string;
  shipmentId: Id;
  stopOrdinal: number;
  state: VolumeState;
  holderKind: HolderKind;
}

export interface ManifestOutcome {
  delivered: number;
  returned: number;
  lost: number;
  atDepot: number;
  stopsExecuted: number;
  stopsFailed: number;
}

export interface ManifestDetail extends ManifestView {
  stops: ManifestStop[];
  revisions: ManifestRevision[];
  remainingVolumeIds: Id[];
  volumes: ManifestVolume[];
  totals: { kg: string; cubicM: string; volumes: number; stops: number };
  releasedAt?: Timestamp | null;
  cancelReason?: string | null;
  outcome?: ManifestOutcome | null;
}

export interface RouteFilter extends ListQuery {
  branchId?: Id;
  date?: string;
  status?: string;
  courierId?: Id;
}

export interface ManifestFilter extends ListQuery {
  branchId?: Id;
  status?: string;
  from?: string;
  to?: string;
}

const enc = encodeURIComponent;
const q = (f: object): Query => f as Query;

export const routesApi = {
  /** EP-14-01 */
  list: (f: RouteFilter, signal?: AbortSignal) => request<Page<RouteView>>('/admin/rotas', { query: q(f), signal }),
  /** EP-14-02 */
  get: (id: Id, signal?: AbortSignal) => request<RouteDetail>(`/admin/rotas/${enc(id)}`, { signal }),
  /** EP-14-03 · criação (sem versão) ou alteração do rascunho. */
  save: (id: Id, version: number | undefined, body: RouteInput) =>
    request<RouteDetail>(`/admin/rotas/${enc(id)}`, { method: 'PUT', body, ...(version === undefined ? { createOnly: true } : { ifMatch: version }) }),
  /** EP-14-04 · consulta sem mutação. */
  validate: (id: Id) => request<RouteValidation>(`/admin/rotas/${enc(id)}/validar`, { method: 'POST', idempotencyKey: false }),
  /** EP-14-05 */
  publish: (id: Id, version: number) => request<RouteDetail>(`/admin/rotas/${enc(id)}/publicar`, { method: 'POST', body: {}, ifMatch: version }),
  /** EP-14-06 */
  unpublish: (id: Id, version: number, reason: string) =>
    request<RouteDetail>(`/admin/rotas/${enc(id)}/despublicar`, { method: 'POST', body: { reason }, ifMatch: version }),
  /** EP-14-10 */
  archive: (id: Id, version: number, reason: string) => request<RouteDetail>(`/admin/rotas/${enc(id)}/arquivar`, { method: 'POST', body: { reason }, ifMatch: version }),
};

export const optimizationsApi = {
  /** EP-14-07 · 202 JobRef (mesmo ID da roteirização). */
  request: (body: OptimizationInput, idempotencyKey: string) => request<JobRef>('/admin/roteirizacoes', { method: 'POST', body, idempotencyKey }),
  /** EP-14-08 */
  get: (id: Id, signal?: AbortSignal) => request<OptimizationView>(`/admin/roteirizacoes/${enc(id)}`, { signal }),
  /** EP-14-09 · 201 com os rascunhos criados. */
  apply: (id: Id, version: number, proposalRouteIds: Id[], idempotencyKey: string) =>
    request<RouteView[]>(`/admin/roteirizacoes/${enc(id)}/aplicar`, { method: 'POST', body: { proposalRouteIds }, ifMatch: version, idempotencyKey }),
};

export const manifestsApi = {
  /** EP-15-01 */
  list: (f: ManifestFilter, signal?: AbortSignal) => request<Page<ManifestView>>('/admin/romaneios', { query: q(f), signal }),
  /** EP-15-02 */
  get: (id: Id, signal?: AbortSignal) => request<ManifestDetail>(`/admin/romaneios/${enc(id)}`, { signal }),
  /** EP-15-03 */
  create: (routeId: Id, idempotencyKey: string) => request<ManifestView>('/admin/romaneios', { method: 'POST', body: { routeId }, idempotencyKey }),
  /** EP-15-04 */
  close: (id: Id, version: number) => request<ManifestDetail>(`/admin/romaneios/${enc(id)}/fechar`, { method: 'POST', body: {}, ifMatch: version }),
  /** EP-15-05 · PDF privado da revisão (padrão: a última fechada). */
  download: (m: Pick<ManifestView, 'id' | 'number'>, revision?: number) =>
    download(`/admin/romaneios/${enc(m.id)}/arquivo${revision ? `?revision=${revision}` : ''}`, `romaneio-${m.number}${revision ? `-r${revision}` : ''}.pdf`),
  /** EP-15-06 */
  reopen: (id: Id, version: number, reason: string) => request<ManifestDetail>(`/admin/romaneios/${enc(id)}/reabrir`, { method: 'POST', body: { reason }, ifMatch: version }),
  /** EP-15-07 · 202 JobRef; PDF único do lote no resultado do processamento. */
  print: (items: BulkItem[]) => request<JobRef>('/admin/romaneios/impressao', { method: 'POST', body: { items } }),
  /** EP-15-08 */
  finish: (id: Id, version: number, body: { occurredAt: string; notes?: string }) =>
    request<ManifestDetail>(`/admin/romaneios/${enc(id)}/encerrar`, { method: 'POST', body, ifMatch: version }),
};
