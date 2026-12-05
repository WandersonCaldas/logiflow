// Projeções da API (docs/fundacao/projecoes.md) e tipos compartilhados (docs/fundacao/tipos.md).
// Campos de `Entidade{a,b}` chegam achatados no objeto da projeção, em camelCase.

export type Id = string;
export type Timestamp = string;

export interface Versioned {
  id: Id;
  version: number;
  createdAt: Timestamp;
  updatedAt: Timestamp;
}

export interface Page<T> {
  items: T[];
  page: number;
  pageSize: number;
  total: number;
}

export interface FieldError {
  field: string;
  code: string;
  message: string;
  line?: number;
}

export interface ProblemDetails {
  type?: string;
  title?: string;
  status: number;
  code?: string;
  detail?: string;
  traceId?: string;
  errors?: FieldError[];
  currentVersion?: number;
  dependencies?: unknown[];
}

// ---------- Conta e sessão (M02) ----------
export type Stage = 'mfa-required' | 'mfa-enroll' | 'context-required' | 'ready';
export type Portal = 'admin' | 'client';

export interface BranchRef {
  id: Id;
  name: string;
}

export interface Context {
  membershipId: Id;
  tenantId: Id;
  tenantName: string;
  portal: Portal;
  clientId?: Id;
  clientName?: string;
  selectedBranchId?: Id;
  branches: BranchRef[];
  allBranches: boolean;
}

export interface AuthResult {
  stage: Stage;
  accessToken?: string;
  tokenType?: 'Bearer';
  expiresIn?: number;
  context?: Context;
}

export interface SessionItem {
  id: Id;
  lastSeenAt: Timestamp;
  expiresAt: Timestamp;
  current: boolean;
}

export interface SessionView {
  context?: Context;
  user: { id: Id; name: string; email: string };
  stage: Stage;
  permissions: string[];
  mfaEnabled: boolean;
  sessions: SessionItem[];
}

export interface MembershipView extends Versioned {
  accountId: Id;
  name: string;
  email: string;
  roleId: Id;
  roleName: string;
  branchIds?: Id[];
  active: boolean;
}

export type Realm = 'admin' | 'client';

export interface RoleView extends Versioned {
  name: string;
  realm: Realm;
  permissions: string[];
  active: boolean;
  builtIn: boolean;
}

export type InvitationStatus = 'pending' | 'accepted' | 'revoked' | 'expired';
export type Delivery = 'manual' | 'smtp';

export interface InvitationView {
  id: Id;
  email: string;
  roleId: Id;
  status: InvitationStatus;
  expiresAt: Timestamp;
  manualCode?: string;
}

export interface ManualRecovery {
  code: string;
  expiresAt: Timestamp;
}

export interface MfaSetup {
  provisioningUri: string;
  expiresAt: Timestamp;
}

// ---------- Organização (M03) ----------
export interface Address {
  cep: string;
  uf: string;
  municipality: string;
  ibgeCode?: string;
  street: string;
  number: string;
  complement?: string;
  district: string;
  lat?: string;
  lng?: string;
}

export interface TenantView {
  id: Id;
  slug: string;
  legalName: string;
  displayName: string;
  active: boolean;
}

export interface BranchView extends Versioned {
  code: string;
  name: string;
  timezone: string;
  address: Address;
  calendarId: Id;
  active: boolean;
}

export interface DepotView extends Versioned {
  branchId: Id;
  code: string;
  name: string;
  address: Address;
  sortingLabel: string;
  active: boolean;
}

export interface CalendarView extends Versioned {
  code: string;
  name: string;
}

export interface ClientView extends Versioned {
  code: string;
  name: string;
  portalEnabled: boolean;
  active: boolean;
}

// ---------- Notificações, jobs e arquivos (M23) ----------
export interface NotificationView {
  id: Id;
  category: string;
  title: string;
  body: string;
  resourceType?: string;
  resourceId?: Id;
  deliveredAt: Timestamp;
  readAt?: Timestamp;
}

export interface PreferencesView {
  version: number;
  emailEvents: string[];
  smtpAvailable: boolean;
}

export type JobStatus = 'queued' | 'running' | 'completed' | 'partial' | 'failed' | 'canceled' | 'expired';

export interface JobView extends Versioned {
  kind: string;
  status: JobStatus;
  progress: number;
  total: number;
  expiresAt?: Timestamp;
  sourceId?: Id;
  resultAvailable: boolean;
}

export interface JobItem {
  itemKey: string;
  status: string;
  code?: string;
  resultResourceId?: Id;
}

export interface JobDetail extends JobView {
  items: Page<JobItem>;
  resultResourceId?: Id;
}

export type FileStatus = 'quarantined' | 'clean' | 'rejected' | 'expired' | 'removed';

export interface FileView extends Versioned {
  purpose: string;
  sha256: string;
  sizeBytes: number;
  mime: string;
  safeName: string;
  state: FileStatus;
  expiresAt?: Timestamp;
}

export type FilePurpose = 'proof' | 'incident' | 'custody' | 'privacy' | 'finance';
