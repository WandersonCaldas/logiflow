import { ApiError, readProblem } from './problem';
import { uuidv4 } from '../lib/uuid';
import { CSRF_HEADER, ensurePreSessionCsrf, readCsrf } from '../auth/csrf';
import { authStore, notifySessionLost, refresher } from '../auth/runtime';

export const API_BASE = '/api/v1';

export type Query = Record<string, string | number | boolean | undefined | null>;

export interface RequestOptions {
  method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE';
  body?: unknown;
  query?: Query;
  /** Versão do recurso: vira `If-Match: "v<versão>"`; string é usada como ETag literal. */
  ifMatch?: number | string;
  /** Criação via PUT: `If-None-Match: *`. */
  createOnly?: boolean;
  /**
   * Idempotency-Key (UUID v4). Padrão: gerada em todo POST, exceto quando `false`
   * (login, refresh, logout, MFA e recuperação usam guarda de sessão, não chave de replay).
   */
  idempotencyKey?: string | false;
  /** Endpoint público de autenticação: garante o par CSRF pré-sessão. */
  preSession?: boolean;
  signal?: AbortSignal;
  /** Sem retentativa com refresh em 401 (endpoints de autenticação). */
  noRefresh?: boolean;
  /** Acompanhar o progresso do envio (multipart). Usa XHR. */
  onUploadProgress?: (fraction: number) => void;
}

export function buildUrl(path: string, query?: Query): string {
  const url = API_BASE + path;
  if (!query) return url;
  const params = new URLSearchParams();
  for (const [k, v] of Object.entries(query)) {
    if (v === undefined || v === null || v === '') continue;
    params.set(k, String(v));
  }
  const qs = params.toString();
  return qs ? `${url}?${qs}` : url;
}

export function etagFor(version: number | string): string {
  return typeof version === 'number' ? `"v${version}"` : version;
}

function buildHeaders(path: string, opts: RequestOptions, idempotencyKey: string | undefined): Headers {
  const h = new Headers({ Accept: 'application/json, application/problem+json' });
  const isForm = typeof FormData !== 'undefined' && opts.body instanceof FormData;
  if (opts.body !== undefined && !isForm) h.set('Content-Type', 'application/json');
  const token = authStore.get().accessToken;
  if (token) h.set('Authorization', `Bearer ${token}`);
  if (path.startsWith('/auth/')) {
    const csrf = opts.preSession ? ensurePreSessionCsrf() : readCsrf();
    if (csrf) h.set(CSRF_HEADER, csrf);
  }
  if (idempotencyKey) h.set('Idempotency-Key', idempotencyKey);
  if (opts.ifMatch !== undefined) h.set('If-Match', etagFor(opts.ifMatch));
  if (opts.createOnly) h.set('If-None-Match', '*');
  return h;
}

function xhrSend(url: string, method: string, headers: Headers, body: XMLHttpRequestBodyInit, onProgress: (f: number) => void, signal?: AbortSignal): Promise<Response> {
  return new Promise((resolve, reject) => {
    const xhr = new XMLHttpRequest();
    xhr.open(method, url);
    headers.forEach((v, k) => xhr.setRequestHeader(k, v));
    xhr.upload.onprogress = (ev) => {
      if (ev.lengthComputable) onProgress(ev.loaded / ev.total);
    };
    xhr.onload = () => {
      const resHeaders = new Headers();
      for (const line of xhr.getAllResponseHeaders().trim().split(/[\r\n]+/)) {
        const i = line.indexOf(':');
        if (i > 0) resHeaders.append(line.slice(0, i).trim(), line.slice(i + 1).trim());
      }
      const status = xhr.status;
      const nullBody = status === 204 || status === 205 || status === 304;
      resolve(new Response(nullBody ? null : xhr.responseText, { status, headers: resHeaders }));
    };
    xhr.onerror = () => reject(new TypeError('network'));
    xhr.onabort = () => reject(new DOMException('Aborted', 'AbortError'));
    signal?.addEventListener('abort', () => xhr.abort());
    xhr.send(body);
  });
}

async function send(path: string, opts: RequestOptions, idempotencyKey: string | undefined): Promise<Response> {
  const method = opts.method ?? 'GET';
  const url = buildUrl(path, opts.query);
  const headers = buildHeaders(path, opts, idempotencyKey);
  const isForm = typeof FormData !== 'undefined' && opts.body instanceof FormData;
  const body = opts.body === undefined ? undefined : isForm ? (opts.body as FormData) : JSON.stringify(opts.body);
  try {
    if (opts.onUploadProgress && body !== undefined) {
      return await xhrSend(url, method, headers, body, opts.onUploadProgress, opts.signal);
    }
    return await fetch(url, { method, headers, body, credentials: 'same-origin', signal: opts.signal });
  } catch (e) {
    if (e instanceof DOMException && e.name === 'AbortError') throw e;
    throw ApiError.network();
  }
}

/**
 * Executa uma requisição à API. Em 401 fora da autenticação, tenta um refresh coordenado e repete uma vez
 * com a mesma Idempotency-Key (replay seguro). Sem sessão recuperável, notifica a casca para voltar ao acesso.
 */
export async function requestRaw(path: string, opts: RequestOptions = {}): Promise<Response> {
  const method = opts.method ?? 'GET';
  const idempotencyKey =
    opts.idempotencyKey === false ? undefined : (opts.idempotencyKey ?? (method === 'POST' ? uuidv4() : undefined));
  let res = await send(path, opts, idempotencyKey);
  if (res.status === 401 && !opts.noRefresh && !path.startsWith('/auth/refresh')) {
    const hadSession = authStore.get().accessToken !== undefined;
    const ok = hadSession && (await refresher.refresh());
    if (ok) {
      res = await send(path, opts, idempotencyKey);
    } else if (hadSession) {
      notifySessionLost();
    }
  }
  if (!res.ok) throw await readProblem(res);
  return res;
}

export async function request<T>(path: string, opts: RequestOptions = {}): Promise<T> {
  const res = await requestRaw(path, opts);
  // 202/204 podem vir sem corpo; respostas com corpo são JSON.
  const text = await res.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

/** Baixa um arquivo autenticado (Bearer) e entrega ao navegador com o nome do Content-Disposition. */
export async function download(path: string, fallbackName: string): Promise<void> {
  const res = await requestRaw(path, { method: 'GET' });
  const blob = await res.blob();
  const name = filenameFrom(res.headers.get('Content-Disposition')) ?? fallbackName;
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = name;
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 30_000);
}

export function filenameFrom(disposition: string | null): string | undefined {
  if (!disposition) return undefined;
  const star = /filename\*=UTF-8''([^;]+)/i.exec(disposition);
  if (star?.[1]) {
    try {
      return decodeURIComponent(star[1]);
    } catch {
      /* segue para filename= */
    }
  }
  const plain = /filename="?([^";]+)"?/i.exec(disposition);
  return plain?.[1];
}
