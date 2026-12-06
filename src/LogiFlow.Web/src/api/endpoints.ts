import { download, request, type Query } from './http';
import type {
  Address,
  AuditFilter,
  AuditView,
  JobRef,
  PrivacyActionKind,
  PrivacyCaseType,
  PrivacyDetail,
  PrivacyInventoryView,
  LegalHoldView,
  PrivacyView,
  AuthResult,
  BranchView,
  CalendarView,
  ClientView,
  Context,
  Delivery,
  DepotView,
  FilePurpose,
  FileView,
  Id,
  InvitationView,
  JobDetail,
  JobView,
  ManualRecovery,
  MembershipView,
  MfaSetup,
  NotificationView,
  Page,
  PreferencesView,
  RoleView,
  SessionView,
  TenantView,
} from './types';

/**
 * Cliente tipado da API, um método por endpoint (EP-*). Rotas e corpos seguem os documentos dos módulos;
 * qualquer ajuste de contrato fica concentrado aqui.
 */

export interface ListQuery {
  page?: number;
  pageSize?: number;
  sort?: string;
  q?: string;
}

const enc = encodeURIComponent;
const q = (filters: object): Query => filters as Query;

// ---------- M02 · Conta e sessão ----------
export const authApi = {
  /** EP-02-01 */
  login: (body: { email: string; password: string; mfaCode?: string }) =>
    request<AuthResult>('/auth/login', { method: 'POST', body, idempotencyKey: false, preSession: true, noRefresh: true }),
  /** EP-02-02 */
  contexts: () => request<Context[]>('/auth/contextos'),
  /** EP-02-03 */
  selectContext: (body: { membershipId: Id; branchId?: Id }) =>
    request<AuthResult>('/auth/contexto', { method: 'POST', body, idempotencyKey: false }),
  /** EP-02-04 */
  session: () => request<SessionView>('/auth/sessao'),
  /** EP-02-06 */
  logout: () => request<undefined>('/auth/logout', { method: 'POST', idempotencyKey: false, noRefresh: true }),
  /** EP-02-07 */
  revokeSession: (id: Id, reason: string) =>
    request<undefined>(`/auth/sessoes/${enc(id)}/revogar`, { method: 'POST', body: { reason } }),
  /** EP-02-19 (bearer quando a conta já existe) */
  acceptInvite: (body: { code: string; name?: string; password?: string }) =>
    request<undefined>('/auth/convites/aceitar', { method: 'POST', body, idempotencyKey: false, preSession: true }),
  /** EP-02-20 */
  requestReset: (email: string) =>
    request<undefined>('/auth/senhas/solicitar', { method: 'POST', body: { email }, idempotencyKey: false, preSession: true, noRefresh: true }),
  /** EP-02-21 */
  reset: (body: { code: string; newPassword: string }) =>
    request<undefined>('/auth/senhas/redefinir', { method: 'POST', body, idempotencyKey: false, preSession: true, noRefresh: true }),
  /** EP-02-22 */
  changePassword: (body: { currentPassword: string; newPassword: string }) =>
    request<undefined>('/auth/senhas/alterar', { method: 'POST', body, idempotencyKey: false }),
  /** EP-02-23 */
  mfaSetup: (password: string) => request<MfaSetup>('/auth/mfa/preparar', { method: 'POST', body: { password }, idempotencyKey: false }),
  /** EP-02-24 */
  mfaEnable: (code: string) =>
    request<{ recoveryCodes: string[] }>('/auth/mfa/ativar', { method: 'POST', body: { code }, idempotencyKey: false }),
  /** EP-02-25 */
  mfaDisable: (body: { password: string; code: string }) =>
    request<undefined>('/auth/mfa/desativar', { method: 'POST', body, idempotencyKey: false }),
};

// ---------- M02 · Administração de acessos ----------
export interface MembershipFilter extends ListQuery {
  status?: string;
  roleId?: Id;
  branchId?: Id;
}

export interface InvitationFilter extends ListQuery {
  status?: string;
}

export const adminAccessApi = {
  /** EP-02-08 */
  listUsers: (f: MembershipFilter, signal?: AbortSignal) => request<Page<MembershipView>>('/admin/usuarios', { query: q(f), signal }),
  /** EP-02-09 */
  getUser: (id: Id) => request<MembershipView>(`/admin/usuarios/${enc(id)}`),
  /** EP-02-11 */
  updateUser: (id: Id, version: number, body: { roleId: Id; branchIds: Id[]; active: boolean }) =>
    request<MembershipView>(`/admin/usuarios/${enc(id)}`, { method: 'PATCH', body, ifMatch: version }),
  /** EP-02-26 */
  manualRecovery: (id: Id, reason: string) =>
    request<ManualRecovery>(`/admin/usuarios/${enc(id)}/recuperacao`, { method: 'POST', body: { reason } }),
  /** EP-02-10 */
  invite: (body: { email: string; roleId: Id; branchIds: Id[]; delivery: Delivery }) =>
    request<InvitationView>('/admin/convites', { method: 'POST', body }),
  /** EP-02-30 */
  listInvitations: (f: InvitationFilter, signal?: AbortSignal) => request<Page<InvitationView>>('/admin/convites', { query: q(f), signal }),
  /** EP-02-28 */
  revokeInvitation: (id: Id, reason: string) =>
    request<undefined>(`/admin/convites/${enc(id)}/revogar`, { method: 'POST', body: { reason } }),
  /** EP-02-12 */
  listRoles: (f: ListQuery, signal?: AbortSignal) => request<Page<RoleView>>('/admin/perfis', { query: q(f), signal }),
  /** EP-02-13 */
  getRole: (id: Id) => request<RoleView>(`/admin/perfis/${enc(id)}`),
  /** EP-02-14 · criação com UUID proposto e If-None-Match: *; edição com If-Match. */
  saveRole: (id: Id, version: number | undefined, body: { name: string; permissions: string[]; active: boolean }) =>
    request<RoleView>(`/admin/perfis/${enc(id)}`, {
      method: 'PUT',
      body,
      ...(version === undefined ? { createOnly: true } : { ifMatch: version }),
    }),
  /** EP-02-33 */
  listClientInvites: (clientId: Id, f: ListQuery, signal?: AbortSignal) =>
    request<Page<InvitationView>>(`/admin/clientes/${enc(clientId)}/convites-de-acesso`, { query: q(f), signal }),
  /** EP-02-34 */
  inviteClientAdmin: (clientId: Id, body: { email: string; delivery: Delivery }) =>
    request<InvitationView>(`/admin/clientes/${enc(clientId)}/convites-de-acesso`, { method: 'POST', body }),
  /** EP-02-35 */
  revokeClientInvite: (clientId: Id, inviteId: Id, reason: string) =>
    request<undefined>(`/admin/clientes/${enc(clientId)}/convites-de-acesso/${enc(inviteId)}/revogar`, {
      method: 'POST',
      body: { reason },
    }),
  /** EP-04-xx (PK-03): identificação do cliente antes de confirmar o convite inicial. */
  getClient: (clientId: Id) => request<ClientView>(`/admin/clientes/${enc(clientId)}`),
};

// ---------- M02 · Equipe do cliente ----------
export const clientTeamApi = {
  /** EP-02-15 */
  list: (f: InvitationFilter, signal?: AbortSignal) => request<Page<MembershipView>>('/cliente/equipe', { query: q(f), signal }),
  /** EP-02-16 */
  get: (id: Id) => request<MembershipView>(`/cliente/equipe/${enc(id)}`),
  /** EP-02-18 */
  update: (id: Id, version: number, body: { roleId: Id; active: boolean }) =>
    request<MembershipView>(`/cliente/equipe/${enc(id)}`, { method: 'PATCH', body, ifMatch: version }),
  /** EP-02-27 */
  manualRecovery: (id: Id, reason: string) =>
    request<ManualRecovery>(`/cliente/equipe/${enc(id)}/recuperacao`, { method: 'POST', body: { reason } }),
  /** EP-02-17 */
  invite: (body: { email: string; roleId: Id; delivery: Delivery }) =>
    request<InvitationView>('/cliente/equipe/convites', { method: 'POST', body }),
  /** EP-02-31 */
  listInvitations: (f: InvitationFilter, signal?: AbortSignal) => request<Page<InvitationView>>('/cliente/equipe/convites', { query: q(f), signal }),
  /** EP-02-29 */
  revokeInvitation: (id: Id, reason: string) =>
    request<undefined>(`/cliente/equipe/convites/${enc(id)}/revogar`, { method: 'POST', body: { reason } }),
  /** EP-02-32 */
  roles: () => request<RoleView[]>('/cliente/equipe/perfis'),
};

// ---------- M03 · Organização ----------
export interface BranchInput {
  code: string;
  name: string;
  timezone: string;
  address: Address;
  calendarId: Id;
  active: boolean;
  reason?: string;
}

export interface DepotInput {
  branchId: Id;
  code: string;
  name: string;
  address: Address;
  sortingLabel: string;
  active: boolean;
  reason?: string;
}

export const orgApi = {
  /** EP-03-01 */
  tenant: () => request<TenantView>('/admin/empresa'),
  /** EP-03-02 */
  listBranches: (f: ListQuery & { uf?: string; active?: boolean }, signal?: AbortSignal) => request<Page<BranchView>>('/admin/filiais', { query: q(f), signal }),
  /** EP-03-03 */
  getBranch: (id: Id) => request<BranchView>(`/admin/filiais/${enc(id)}`),
  /** EP-03-04 · criação por PUT com UUID proposto e If-None-Match: *. */
  saveBranch: (id: Id, version: number | undefined, body: BranchInput) =>
    request<BranchView>(`/admin/filiais/${enc(id)}`, {
      method: 'PUT',
      body,
      ...(version === undefined ? { createOnly: true } : { ifMatch: version }),
    }),
  /** EP-03-05 */
  listDepots: (f: ListQuery & { branchId?: Id; active?: boolean }, signal?: AbortSignal) => request<Page<DepotView>>('/admin/depositos', { query: q(f), signal }),
  /** EP-03-06 */
  getDepot: (id: Id) => request<DepotView>(`/admin/depositos/${enc(id)}`),
  /** EP-03-07 */
  saveDepot: (id: Id, version: number | undefined, body: DepotInput) =>
    request<DepotView>(`/admin/depositos/${enc(id)}`, {
      method: 'PUT',
      body,
      ...(version === undefined ? { createOnly: true } : { ifMatch: version }),
    }),
  /** EP-25 (calendários, M25): opções do formulário de filial quando disponível. */
  listCalendars: () => request<Page<CalendarView>>('/admin/calendarios', { query: { pageSize: 100 } }),
};

// ---------- M23 · Notificações, processamentos e arquivos ----------
export type PortalSegment = 'admin' | 'cliente';

export interface NotificationFilter extends ListQuery {
  unread?: boolean;
  category?: string;
}

export interface JobFilter extends ListQuery {
  kind?: string;
  status?: string;
}

export const notificationsApi = {
  /** EP-23-01 / EP-23-04 */
  list: (p: PortalSegment, f: NotificationFilter, signal?: AbortSignal) => request<Page<NotificationView>>(`/${p}/notificacoes`, { query: q(f), signal }),
  /** EP-23-02 / EP-23-05 · ids e all se excluem. */
  markRead: (p: PortalSegment, target: { ids: Id[] } | { all: true }) =>
    request<undefined>(`/${p}/notificacoes/ler`, { method: 'POST', body: target }),
  /** EP-23-03 / EP-23-06 */
  preferences: (p: PortalSegment) => request<PreferencesView>(`/${p}/notificacoes/preferencias`),
  /** EP-23-16 / EP-23-17 · substituição com If-Match da versão lida. */
  savePreferences: (p: PortalSegment, version: number, emailEvents: string[]) =>
    request<PreferencesView>(`/${p}/notificacoes/preferencias`, { method: 'PUT', body: { emailEvents }, ifMatch: version }),
};

export const jobsApi = {
  /** EP-23-07 / EP-23-10 */
  list: (p: PortalSegment, f: JobFilter, signal?: AbortSignal) => request<Page<JobView>>(`/${p}/processamentos`, { query: q(f), signal }),
  /** EP-23-08 / EP-23-11 · Q para itens. */
  get: (p: PortalSegment, id: Id, items: ListQuery) => request<JobDetail>(`/${p}/processamentos/${enc(id)}`, { query: q(items) }),
  /** EP-23-09 / EP-23-12 */
  downloadResult: (p: PortalSegment, id: Id) => download(`/${p}/processamentos/${enc(id)}/resultado`, `processamento-${id}`),
};

export const filesApi = {
  /** EP-23-13 · multipart; resposta 202 FileView em quarentena. */
  upload: (
    file: File,
    meta: { purpose: FilePurpose; branchId?: Id; clientId?: Id; ownerType?: string; ownerId?: Id },
    onProgress?: (fraction: number) => void,
    signal?: AbortSignal,
  ) => {
    const form = new FormData();
    form.set('file', file);
    for (const [k, v] of Object.entries(meta)) if (v) form.set(k, v);
    return request<FileView>('/admin/arquivos', { method: 'POST', body: form, onUploadProgress: onProgress, signal });
  },
  /** EP-23-14 */
  get: (id: Id) => request<FileView>(`/admin/arquivos/${enc(id)}`),
  /** EP-23-15 */
  download: (id: Id, name: string) => download(`/admin/arquivos/${enc(id)}/conteudo`, name),
};

// ---------- PK-12 · M24 · Auditoria e privacidade ----------
export interface AuditListFilter extends ListQuery {
  branchId?: Id;
  actorId?: Id;
  action?: string;
  entity?: string;
  from?: string;
  to?: string;
  correlationId?: string;
}

export interface PrivacyListFilter extends ListQuery {
  clientId?: Id;
  type?: string;
  status?: string;
  from?: string;
  to?: string;
  legalHold?: boolean;
}

export interface PrivacyCreateInput {
  type: PrivacyCaseType;
  clientId?: Id;
  subjectRef: string;
  channel: string;
  dueDate: string;
  reason: string;
}

export interface PrivacyActionInput {
  action: PrivacyActionKind;
  reason: string;
  evidenceRef?: string;
  resolution?: string;
}

export const auditApi = {
  /** EP-24-01 */
  list: (f: AuditListFilter, signal?: AbortSignal) => request<Page<AuditView>>('/admin/auditoria', { query: q(f), signal }),
  /** EP-24-02 */
  get: (id: Id) => request<AuditView>(`/admin/auditoria/${enc(id)}`),
  /** EP-24-03 · 202 JobRef; resultado em Processamentos. */
  export: (filters: AuditFilter) => request<JobRef>('/admin/auditoria/exportacoes', { method: 'POST', body: { filters } }),
};

export const privacyApi = {
  /** EP-24-04 */
  list: (f: PrivacyListFilter, signal?: AbortSignal) => request<Page<PrivacyView>>('/admin/privacidade/solicitacoes', { query: q(f), signal }),
  /** EP-24-05 */
  get: (id: Id) => request<PrivacyDetail>(`/admin/privacidade/solicitacoes/${enc(id)}`),
  /** EP-24-06 */
  create: (body: PrivacyCreateInput) => request<PrivacyView>('/admin/privacidade/solicitacoes', { method: 'POST', body }),
  /** EP-24-07 · If-Match da versão lida e Idempotency-Key. */
  act: (id: Id, version: number, body: PrivacyActionInput) =>
    request<PrivacyView>(`/admin/privacidade/solicitacoes/${enc(id)}/acoes`, { method: 'POST', body, ifMatch: version }),
  /** Inventário de tratamento e retenção (somente leitura). */
  inventory: () => request<PrivacyInventoryView>('/admin/privacidade/inventario'),
  /** PK-12 · retenções legais da empresa, de cliente e de casos. */
  holds: (f: LegalHoldListFilter, signal?: AbortSignal) => request<Page<LegalHoldView>>('/admin/privacidade/retencoes-legais', { query: q(f), signal }),
  /** PK-12 · aplica retenção legal (empresa toda ou cliente; todas as categorias ou uma). */
  createHold: (body: LegalHoldCreateInput) => request<LegalHoldView>('/admin/privacidade/retencoes-legais', { method: 'POST', body }),
  /** PK-12 · libera retenção legal de empresa ou cliente (If-Match). */
  releaseHold: (id: Id, version: number, reason: string) =>
    request<LegalHoldView>(`/admin/privacidade/retencoes-legais/${enc(id)}/liberar`, { method: 'POST', body: { reason }, ifMatch: version }),
};

export interface LegalHoldListFilter extends ListQuery {
  active?: boolean;
  clientId?: Id;
  category?: string;
}

export interface LegalHoldCreateInput {
  clientId?: Id;
  category?: string;
  reason: string;
}
