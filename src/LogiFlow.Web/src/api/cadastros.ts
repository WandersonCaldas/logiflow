import { request, type Query } from './http';
import type { Id, Page } from './types';
import type { ListQuery } from './endpoints';
import type {
  AdminEligibilityInput,
  AreaInput,
  AreaView,
  AvailabilityInput,
  AvailabilityView,
  BookRecipientInput,
  CalendarInput,
  CalendarRecord,
  ClientEligibilityInput,
  ClientInput,
  ClientRecord,
  ClientServiceView,
  CourierInput,
  CourierView,
  EligibilityView,
  ReasonInput,
  ReasonView,
  RecipientInput,
  RecipientView,
  ServiceInput,
  ServiceView,
  SettingsInput,
  SettingsVersionView,
  SlaPolicyInput,
  SlaPolicyView,
  VehicleInput,
  VehicleView,
} from './cadastros-types';

/**
 * PK-03 · cliente tipado de M04 (clientes e agenda), M05 (frota), M06 (cobertura e serviços), M25 (configurações) e
 * política de SLA (M20). Criação por PUT usa UUID proposto e `If-None-Match: *`; edição usa `If-Match` da versão.
 */

const enc = encodeURIComponent;
const q = (filters: object): Query => filters as Query;

/** PUT de criação (version indefinida) ou atualização. */
function put<T>(path: string, version: number | undefined, body: unknown) {
  return request<T>(path, { method: 'PUT', body, ...(version === undefined ? { createOnly: true } : { ifMatch: version }) });
}

// ---------- M04 · Clientes ----------
export interface ClientFilter extends ListQuery {
  branchId?: Id;
  active?: boolean;
}

export const clientsApi = {
  /** EP-04-01 */
  list: (f: ClientFilter, signal?: AbortSignal) => request<Page<ClientRecord>>('/admin/clientes', { query: q(f), signal }),
  /** EP-04-02 */
  get: (id: Id) => request<ClientRecord>(`/admin/clientes/${enc(id)}`),
  /** EP-04-03 */
  save: (id: Id, version: number | undefined, body: ClientInput) => put<ClientRecord>(`/admin/clientes/${enc(id)}`, version, body),
};

// ---------- M04 · Destinatários ----------
export interface RecipientFilter extends ListQuery {
  clientId?: Id;
  active?: boolean;
}

export const recipientsApi = {
  /** EP-04-04 (clientId obrigatório) */
  list: (f: RecipientFilter, signal?: AbortSignal) => request<Page<RecipientView>>('/admin/destinatarios', { query: q(f), signal }),
  /** EP-04-05 */
  get: (id: Id) => request<RecipientView>(`/admin/destinatarios/${enc(id)}`),
  /** EP-04-06 */
  save: (id: Id, version: number | undefined, body: RecipientInput) => put<RecipientView>(`/admin/destinatarios/${enc(id)}`, version, body),
};

export const bookApi = {
  /** EP-04-07 */
  list: (f: ListQuery & { active?: boolean }, signal?: AbortSignal) => request<Page<RecipientView>>('/cliente/destinatarios', { query: q(f), signal }),
  /** EP-04-08 */
  get: (id: Id) => request<RecipientView>(`/cliente/destinatarios/${enc(id)}`),
  /** EP-04-09 */
  save: (id: Id, version: number | undefined, body: BookRecipientInput) => put<RecipientView>(`/cliente/destinatarios/${enc(id)}`, version, body),
};

// ---------- M05 · Frota ----------
export const couriersApi = {
  /** EP-05-01 */
  list: (f: ListQuery & { branchId?: Id; active?: boolean }, signal?: AbortSignal) => request<Page<CourierView>>('/admin/entregadores', { query: q(f), signal }),
  /** EP-05-02 */
  get: (id: Id) => request<CourierView>(`/admin/entregadores/${enc(id)}`),
  /** EP-05-03 */
  save: (id: Id, version: number | undefined, body: CourierInput) => put<CourierView>(`/admin/entregadores/${enc(id)}`, version, body),
};

export interface AvailabilityFilter extends ListQuery {
  branchId?: Id;
  from?: string;
  to?: string;
  resourceId?: Id;
}

export const availabilityApi = {
  /** EP-05-04 */
  list: (f: AvailabilityFilter, signal?: AbortSignal) => request<Page<AvailabilityView>>('/admin/disponibilidades', { query: q(f), signal }),
  /** EP-05-05 */
  save: (id: Id, version: number | undefined, body: AvailabilityInput) => put<AvailabilityView>(`/admin/disponibilidades/${enc(id)}`, version, body),
};

export const vehiclesApi = {
  /** EP-05-06 */
  list: (f: ListQuery & { branchId?: Id; kind?: string; active?: boolean }, signal?: AbortSignal) => request<Page<VehicleView>>('/admin/veiculos', { query: q(f), signal }),
  /** EP-05-07 */
  get: (id: Id) => request<VehicleView>(`/admin/veiculos/${enc(id)}`),
  /** EP-05-08 */
  save: (id: Id, version: number | undefined, body: VehicleInput) => put<VehicleView>(`/admin/veiculos/${enc(id)}`, version, body),
};

// ---------- M06 · Cobertura, serviços e elegibilidade ----------
export const areasApi = {
  /** EP-06-01 */
  list: (f: ListQuery & { branchId?: Id; uf?: string; municipality?: string; active?: boolean }, signal?: AbortSignal) =>
    request<Page<AreaView>>('/admin/areas', { query: q(f), signal }),
  /** EP-06-02 */
  get: (id: Id) => request<AreaView>(`/admin/areas/${enc(id)}`),
  /** EP-06-03 */
  save: (id: Id, version: number | undefined, body: AreaInput) => put<AreaView>(`/admin/areas/${enc(id)}`, version, body),
};

export const eligibilityApi = {
  /** EP-06-04 · consulta sem mutação (sem Idempotency-Key). */
  admin: (body: AdminEligibilityInput) => request<EligibilityView>('/admin/elegibilidade', { method: 'POST', body, idempotencyKey: false }),
  /** EP-06-05 · consulta sem mutação no portal do cliente. */
  client: (body: ClientEligibilityInput) => request<EligibilityView>('/cliente/elegibilidade', { method: 'POST', body, idempotencyKey: false }),
};

export const servicesApi = {
  /** EP-06-06 · todas as versões, com revision e status. */
  list: (f: ListQuery & { active?: boolean; kind?: string }, signal?: AbortSignal) => request<Page<ServiceView>>('/admin/servicos', { query: q(f), signal }),
  /** EP-06-07 */
  get: (id: Id) => request<ServiceView>(`/admin/servicos/${enc(id)}`),
  /** EP-06-08 · nova versão (UUID novo, If-None-Match) ou ajuste da versão prevista (If-Match). */
  save: (id: Id, version: number | undefined, body: ServiceInput) => put<ServiceView>(`/admin/servicos/${enc(id)}`, version, body),
  /** EP-06-09 */
  listClient: (f: ListQuery & { kind?: string }, signal?: AbortSignal) => request<Page<ClientServiceView>>('/cliente/servicos', { query: q(f), signal }),
};

// ---------- M25 · Configurações ----------
export const settingsApi = {
  /** EP-25-01 */
  current: () => request<SettingsVersionView>('/admin/configuracoes/operacao'),
  /** EP-25-02 · POST com Idempotency-Key. */
  publish: (body: { settings: SettingsInput; effectiveAt: string; reason: string }) =>
    request<SettingsVersionView>('/admin/configuracoes/operacao/versoes', { method: 'POST', body }),
};

export const calendarsApi = {
  /** EP-25-03 */
  list: (f: ListQuery, signal?: AbortSignal) => request<Page<CalendarRecord>>('/admin/calendarios', { query: q(f), signal }),
  /** EP-25-04 */
  get: (id: Id) => request<CalendarRecord>(`/admin/calendarios/${enc(id)}`),
  /** EP-25-05 */
  save: (id: Id, version: number | undefined, body: CalendarInput) => put<CalendarRecord>(`/admin/calendarios/${enc(id)}`, version, body),
};

export const reasonsApi = {
  /** EP-25-06 */
  list: (f: ListQuery & { category?: string; active?: boolean }, signal?: AbortSignal) => request<Page<ReasonView>>('/admin/motivos', { query: q(f), signal }),
  /** EP-25-07 */
  get: (id: Id) => request<ReasonView>(`/admin/motivos/${enc(id)}`),
  /** EP-25-08 */
  save: (id: Id, version: number | undefined, body: ReasonInput) => put<ReasonView>(`/admin/motivos/${enc(id)}`, version, body),
};

// ---------- M20 · Política de SLA (persistência no PK-03) ----------
export const slaPoliciesApi = {
  /** EP-20-02 */
  list: (f: ListQuery, signal?: AbortSignal) => request<Page<SlaPolicyView>>('/admin/politicas-sla', { query: q(f), signal }),
  /** EP-20-03 */
  get: (id: Id) => request<SlaPolicyView>(`/admin/politicas-sla/${enc(id)}`),
  /** EP-20-04 */
  save: (id: Id, version: number | undefined, body: SlaPolicyInput) => put<SlaPolicyView>(`/admin/politicas-sla/${enc(id)}`, version, body),
};
