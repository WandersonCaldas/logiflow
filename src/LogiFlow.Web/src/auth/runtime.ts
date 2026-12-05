import type { AuthResult } from '../api/types';
import { readProblem, ApiError } from '../api/problem';
import { CSRF_HEADER, readCsrf } from './csrf';
import { AuthStore } from './store';
import { Refresher, AUTH_CHANNEL, type ChannelLike, type LocksLike } from './refresh';

/** Instâncias únicas da sessão no navegador. */
export const authStore = new AuthStore();

async function fetchRefresh(): Promise<AuthResult> {
  const csrf = readCsrf();
  if (!csrf) throw new ApiError({ status: 401, code: 'SESSAO_INVALIDA' });
  let res: Response;
  try {
    res = await fetch('/api/v1/auth/refresh', {
      method: 'POST',
      credentials: 'same-origin',
      headers: { Accept: 'application/json', [CSRF_HEADER]: csrf },
    });
  } catch {
    throw ApiError.network();
  }
  if (!res.ok) throw await readProblem(res);
  return (await res.json()) as AuthResult;
}

function makeChannel(): ChannelLike | undefined {
  return typeof BroadcastChannel === 'function' ? (new BroadcastChannel(AUTH_CHANNEL) as unknown as ChannelLike) : undefined;
}

function makeLocks(): LocksLike | undefined {
  const locks = typeof navigator !== 'undefined' ? navigator.locks : undefined;
  if (!locks) return undefined;
  return { request: (name, cb) => locks.request(name, { mode: 'exclusive' }, cb) };
}

export const refresher = new Refresher(authStore, {
  fetchRefresh,
  locks: makeLocks(),
  channel: makeChannel(),
});

/** Chamado quando a sessão é perdida durante uma requisição (refresh falhou). */
let sessionLost: () => void = () => {};
export function onSessionLost(cb: () => void): void {
  sessionLost = cb;
}
export function notifySessionLost(): void {
  sessionLost();
}
