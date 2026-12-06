import { download, request, type Query } from './http';
import type { Id, Page, Timestamp } from './types';
import type { ListQuery } from './endpoints';

/**
 * PK-06 · cliente tipado do M08 (planilhas e importação em lote). O envio é multipart com `Idempotency-Key` (mantida
 * pela tela para repetir com segurança) e responde 202 com JobRef + `importId`; validação e aplicação correm em
 * segundo plano e a ficha do lote é consultada até um estado estável. Confirmar e retentar usam `If-Match`.
 */

export type ImportKind = 'shipments' | 'pickups';
export type ImportFormat = 'csv' | 'xlsx';
export type ImportStatus = 'received' | 'validating' | 'ready' | 'invalid' | 'applying' | 'completed' | 'partial' | 'failed';
export type ImportMode = 'all-valid' | 'only-valid';
export type RowResult = 'valid' | 'invalid' | 'applied' | 'skipped' | 'failed';

export interface ImportFieldError {
  field: string;
  code: string;
  message: string;
  line?: number | null;
  /** Valor seguro (dado pessoal mascarado). */
  value?: string | null;
}

export interface ImportRowView {
  line: number;
  groupKey: string;
  reference?: string | null;
  volumeIndex?: number | null;
  errors: ImportFieldError[];
  result: RowResult;
  failureCode?: string | null;
  createdId?: Id | null;
}

export interface ImportCounts {
  valid: number;
  invalid: number;
  applied: number;
  skipped: number;
  failed: number;
}

interface ImportBase {
  id: Id;
  version: number;
  createdAt: Timestamp;
  updatedAt: Timestamp;
  kind: ImportKind;
  status: ImportStatus;
  mode?: ImportMode | null;
  total: number;
  valid: number;
  applied: number;
  failed: number;
  failureCode?: string | null;
  format: ImportFormat;
  fileName: string;
  templateVersion: string;
  jobId?: Id | null;
  confirmedAt?: Timestamp | null;
  finishedAt?: Timestamp | null;
}

export interface ImportView extends ImportBase {
  branchId: Id;
  clientId: Id;
  channel: 'admin' | 'client';
  actorId: Id;
  actorName?: string | null;
  clientName?: string | null;
  branchName?: string | null;
}

export type ClientImportView = ImportBase;

export interface DetailExtras {
  rows: Page<ImportRowView>;
  counts: ImportCounts;
  retryable: boolean;
}

export type ImportDetail = ImportView & DetailExtras;
export type ClientImportDetail = ClientImportView & DetailExtras;

export interface ImportJobRef {
  id: Id;
  status: string;
  importId: Id;
}

export interface ImportFilter extends ListQuery {
  kind?: string;
  status?: string;
  from?: string;
  to?: string;
  branchId?: Id;
  clientId?: Id;
}

export interface RowsQuery {
  page?: number;
  pageSize?: number;
  sort?: string;
  result?: string;
}

export interface StartInput {
  file: File;
  kind: ImportKind;
  clientId?: Id;
  branchId?: Id;
}

const q = (f: object): Query => f as Query;

function form(input: StartInput): FormData {
  const fd = new FormData();
  fd.append('kind', input.kind);
  if (input.clientId) fd.append('clientId', input.clientId);
  if (input.branchId) fd.append('branchId', input.branchId);
  fd.append('file', input.file, input.file.name);
  return fd;
}

export const templateName = (kind: ImportKind, format: ImportFormat) => `modelo-${kind === 'pickups' ? 'coletas' : 'encomendas'}-v1.${format}`;

function api<V, D>(base: string) {
  return {
    /** EP-08-01 / EP-08-08 */
    list: (f: ImportFilter, signal?: AbortSignal) => request<Page<V>>(base, { query: q(f), signal }),
    /** EP-08-02 / EP-08-09 */
    get: (id: Id, rows: RowsQuery = {}, signal?: AbortSignal) => request<D>(`${base}/${id}`, { query: q(rows), signal }),
    /** EP-08-03 / EP-08-10 */
    template: (kind: ImportKind, format: ImportFormat) => download(`${base}/modelo?kind=${kind}&format=${format}`, templateName(kind, format)),
    /** EP-08-04 / EP-08-11 */
    start: (input: StartInput, idempotencyKey: string, onUploadProgress?: (f: number) => void) =>
      request<ImportJobRef>(base, { method: 'POST', body: form(input), idempotencyKey, onUploadProgress }),
    /** EP-08-05 / EP-08-12 */
    errors: (id: Id) => download(`${base}/${id}/erros`, `erros-importacao-${id.slice(0, 8)}.csv`),
    /** EP-08-06 / EP-08-13 */
    confirm: (id: Id, version: number, mode: ImportMode, idempotencyKey?: string) =>
      request<ImportJobRef>(`${base}/${id}/confirmar`, { method: 'POST', body: { mode }, ifMatch: version, idempotencyKey }),
    /** EP-08-07 / EP-08-14 */
    retry: (id: Id, version: number, idempotencyKey?: string) =>
      request<ImportJobRef>(`${base}/${id}/retentar`, { method: 'POST', body: {}, ifMatch: version, idempotencyKey }),
  };
}

export const importsApi = api<ImportView, ImportDetail>('/admin/importacoes');
export const clientImportsApi = api<ClientImportView, ClientImportDetail>('/cliente/importacoes');
export type ImportsApi = typeof importsApi | typeof clientImportsApi;
