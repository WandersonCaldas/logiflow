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

// ---------- PK-12 · M24 · Auditoria e privacidade ----------
export interface FieldChange {
  field: string;
  before?: string;
  after?: string;
}

/** AuditView: entrada da trilha com alterações e motivo já mascarados pelo servidor. */
export interface AuditView {
  id: Id;
  actorId?: Id;
  serviceActor?: string;
  resourceType: string;
  resourceId?: Id;
  action: string;
  outcome: string;
  occurredAt: Timestamp;
  correlationId?: string;
  requestId?: string;
  changes: FieldChange[];
  reason?: string;
}

export interface AuditFilter {
  from: Timestamp;
  to: Timestamp;
  branchId?: Id;
  actorId?: Id;
  action?: string;
  entity?: string;
  correlationId?: string;
}

export interface JobRef {
  id: Id;
  status: JobStatus;
}

export type PrivacyCaseType = 'access' | 'correction' | 'portability' | 'block' | 'elimination';
export type PrivacyStatus = 'received' | 'verified' | 'in-analysis' | 'approved' | 'denied' | 'executed' | 'responded' | 'closed';
export type PrivacyActionKind = 'verify' | 'hold' | 'release-hold' | 'propose' | 'approve' | 'reject' | 'execute' | 'respond';

export interface PrivacyView extends Versioned {
  clientId?: Id;
  caseType: PrivacyCaseType;
  receivedAt: Timestamp;
  dueDate: string;
  status: PrivacyStatus;
  legalHold: boolean;
  reviewerId?: Id;
  protocol: string;
}

export interface PrivacyTimelineEntry {
  action: string;
  occurredAt: Timestamp;
  reason: string;
  actorId: Id;
}

export interface PrivacyDetail extends PrivacyView {
  approverId?: Id;
  timeline: PrivacyTimelineEntry[];
  /** Referência do atendimento mascarada. */
  subjectHint: string;
}

export interface RetentionPolicyView {
  category: string;
  label: string;
  module: string;
  retentionDays: number;
  effect: string;
  active: boolean;
  lastRunAt?: Timestamp;
  lastPurged?: number;
  lastHeld?: number;
}

export interface PersonalDataSourceView {
  category: string;
  label: string;
  module: string;
  supports: string[];
}

export interface PrivacyInventoryView {
  sources: PersonalDataSourceView[];
  retention: RetentionPolicyView[];
  activeLegalHolds: number;
}

/** Retenção legal (PK-12): empresa toda, cliente ou originada em caso de titular; categoria opcional (vazia = todas). */
export type LegalHoldScope = 'company' | 'client' | 'case';

export interface LegalHoldView extends Versioned {
  scope: LegalHoldScope;
  clientId?: Id;
  caseId?: Id;
  category?: string;
  reason: string;
  placedBy: Id;
  placedAt: Timestamp;
  active: boolean;
  releasedBy?: Id;
  releasedAt?: Timestamp;
  releaseReason?: string;
}
