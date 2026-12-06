import { request, type Query } from './http';
import type { Id, JobRef, Page, Timestamp } from './types';
import type { ListQuery } from './endpoints';
import type { ClientEventView, EventView } from './operacao';

/**
 * PK-11 · cliente tipado do M20: acompanhamento de SLA (EP-20-01), pausa e retomada (EP-20-05/06, If-Match do relógio e
 * Idempotency-Key), painéis (EP-20-07/08), relatórios (EP-20-09/11) e exportações pelo M23 (EP-20-10/12 · 202 JobRef).
 * Datas de recorte são locais (fuso da filial); `to` é exclusivo.
 */

export type SlaStatus = 'active' | 'at-risk' | 'overdue' | 'paused' | 'completed' | 'canceled';
export type ReportTypeKey = 'pickups' | 'deliveries' | 'custody' | 'incidents' | 'sla' | 'billing' | 'commissions';
export type ExportFormat = 'csv' | 'xlsx';

export interface SlaView {
  id: Id;
  version: number;
  createdAt: Timestamp;
  updatedAt: Timestamp;
  branchId: Id;
  clientId: Id;
  shipmentId?: Id | null;
  pickupId?: Id | null;
  policyId: Id;
  startsAt: Timestamp;
  originalDueAt: Timestamp;
  effectiveDueAt: Timestamp;
  completedAt?: Timestamp | null;
  timezone: string;
  status: SlaStatus;
  pauseReason?: string | null;
  /** Minutos elegíveis até o prazo efetivo (negativo quando atrasado). */
  remainingMinutes: number;
  kind: 'pickup' | 'delivery';
  code: string;
  serviceId: Id;
  pausedAt?: Timestamp | null;
  pauseReasonCode?: string | null;
  /** Minutos congelados em pausas encerradas. */
  pausedMinutes: number;
  /** Duração elegível da pausa aberta. */
  pauseMinutes?: number | null;
  canceledAt?: Timestamp | null;
}

export interface SlaFilter extends ListQuery {
  branchId?: Id;
  serviceId?: Id;
  status?: SlaStatus | string;
  from?: string;
  to?: string;
}

export interface Metric {
  key: string;
  label: string;
  /** Nulo quando o denominador é zero (sem base no período). */
  value: number | null;
  numerator?: number | null;
  denominator?: number | null;
  unit: 'count' | 'ratio';
  detailUrl?: string | null;
}

export interface PendingItem {
  kind: string;
  count: number;
  url: string;
}

export interface Dashboard {
  updatedAt: Timestamp;
  metrics: Metric[];
  pending: PendingItem[];
  recent: EventView[];
  from: string;
  to: string;
}

export interface ClientDashboard {
  updatedAt: Timestamp;
  metrics: Metric[];
  pending: PendingItem[];
  recent: ClientEventView[];
  from: string;
  to: string;
}

export interface DashboardFilter {
  from?: string;
  to?: string;
  branchId?: Id;
  serviceId?: Id;
}

export interface ReportFilter {
  from?: string;
  to?: string;
  branchId?: Id;
  clientId?: Id;
  serviceId?: Id;
  status?: string;
  courierId?: Id;
  dateBasis?: 'started' | 'completed' | string;
  kind?: 'pickup' | 'delivery' | string;
}

/** Linha do relatório: `type`, `id` e as colunas v1 do tipo (docs/operacao/relatorios.md). */
export type ReportRow = { type: ReportTypeKey; id: Id } & Record<string, string | number | boolean | null | undefined>;

const enc = encodeURIComponent;
const q = (f: object): Query => f as Query;

export const slaApi = {
  /** EP-20-01 */
  list: (f: SlaFilter, signal?: AbortSignal) => request<Page<SlaView>>('/admin/sla', { query: q(f), signal }),
  /** EP-20-05 */
  pause: (id: Id, version: number, body: { reasonCode: string; reason: string }, idempotencyKey: string) =>
    request<SlaView>(`/admin/sla/${enc(id)}/pausar`, { method: 'POST', body, ifMatch: version, idempotencyKey }),
  /** EP-20-06 */
  resume: (id: Id, version: number, body: { reason: string }, idempotencyKey: string) =>
    request<SlaView>(`/admin/sla/${enc(id)}/retomar`, { method: 'POST', body, ifMatch: version, idempotencyKey }),
};

export const dashboardApi = {
  /** EP-20-07 */
  admin: (f: DashboardFilter, signal?: AbortSignal) => request<Dashboard>('/admin/painel', { query: q(f), signal }),
  /** EP-20-08 */
  client: (f: Pick<DashboardFilter, 'from' | 'to' | 'serviceId'>, signal?: AbortSignal) => request<ClientDashboard>('/cliente/painel', { query: q(f), signal }),
};

export const reportsApi = {
  /** EP-20-09 / EP-20-11 */
  list: (portal: 'admin' | 'cliente', type: ReportTypeKey, f: ReportFilter & ListQuery, signal?: AbortSignal) =>
    request<Page<ReportRow>>(`/${portal}/relatorios/${enc(type)}`, { query: q(f), signal }),
  /** EP-20-10 / EP-20-12 · 202 JobRef; acompanhamento e download pelo M23. */
  export: (portal: 'admin' | 'cliente', type: ReportTypeKey, format: ExportFormat, filters: ReportFilter, idempotencyKey: string) =>
    request<JobRef>(`/${portal}/relatorios/${enc(type)}/exportacoes`, { method: 'POST', body: { format, filters }, idempotencyKey }),
};
