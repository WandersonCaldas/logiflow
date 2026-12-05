import { describe, expect, it, vi } from 'vitest';
import { AuthStore } from '../auth/store';
import { Refresher, type AuthMessage, type ChannelLike, type LocksLike } from '../auth/refresh';
import type { AuthResult } from '../api/types';

function deferred<T>() {
  let resolve!: (v: T) => void;
  let reject!: (e: unknown) => void;
  const promise = new Promise<T>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, resolve, reject };
}

/** Lock exclusivo compartilhado entre "abas" (equivalente a navigator.locks). */
function sharedLocks(): LocksLike {
  let tail: Promise<unknown> = Promise.resolve();
  return {
    request<T>(_name: string, cb: () => Promise<T>): Promise<T> {
      const run = tail.then(cb, cb);
      tail = run.catch(() => undefined);
      return run;
    },
  };
}

/** Par de canais conectados (BroadcastChannel entre duas abas). */
function channelPair(): [ChannelLike, ChannelLike] {
  const listeners: [((ev: MessageEvent<AuthMessage>) => void)[], ((ev: MessageEvent<AuthMessage>) => void)[]] = [[], []];
  const make = (self: 0 | 1): ChannelLike => ({
    postMessage: (msg) => listeners[self === 0 ? 1 : 0].forEach((l) => l({ data: msg } as MessageEvent<AuthMessage>)),
    addEventListener: (_t, l) => listeners[self].push(l),
    close: () => undefined,
  });
  return [make(0), make(1)];
}

const ready = (token: string): AuthResult => ({ stage: 'ready', accessToken: token, tokenType: 'Bearer', expiresIn: 600 });

describe('Refresher', () => {
  it('compartilha um único refresh entre chamadas concorrentes da mesma aba', async () => {
    const store = new AuthStore();
    store.apply(ready('old'));
    const d = deferred<AuthResult>();
    const fetchRefresh = vi.fn(() => d.promise);
    const r = new Refresher(store, { fetchRefresh });
    const calls = [r.refresh(), r.refresh(), r.refresh()];
    d.resolve(ready('new'));
    await expect(Promise.all(calls)).resolves.toEqual([true, true, true]);
    expect(fetchRefresh).toHaveBeenCalledTimes(1);
    expect(store.get().accessToken).toBe('new');
  });

  it('serializa entre abas: a segunda aba reaproveita o token anunciado e não reapresenta o cookie', async () => {
    const locks = sharedLocks();
    const [chA, chB] = channelPair();
    const storeA = new AuthStore();
    const storeB = new AuthStore();
    storeA.apply(ready('old'));
    storeB.apply(ready('old'));
    const dA = deferred<AuthResult>();
    const fetchA = vi.fn(() => dA.promise);
    const fetchB = vi.fn(async () => ready('should-not-happen'));
    const a = new Refresher(storeA, { fetchRefresh: fetchA, locks, channel: chA });
    const b = new Refresher(storeB, { fetchRefresh: fetchB, locks, channel: chB });

    const pa = a.refresh();
    const pb = b.refresh();
    dA.resolve(ready('rotated'));
    await expect(pa).resolves.toBe(true);
    await expect(pb).resolves.toBe(true);
    expect(fetchA).toHaveBeenCalledTimes(1);
    expect(fetchB).not.toHaveBeenCalled();
    expect(storeB.get().accessToken).toBe('rotated');
  });

  it('falha do refresh (401, reuso ou rede em dúvida) limpa a sessão local', async () => {
    const store = new AuthStore();
    store.apply(ready('old'));
    const r = new Refresher(store, { fetchRefresh: () => Promise.reject(new Error('401')) });
    await expect(r.refresh()).resolves.toBe(false);
    expect(store.get().status).toBe('anonymous');
    expect(store.get().accessToken).toBeUndefined();
  });

  it('propaga logout e troca de contexto para as demais abas', () => {
    const [chA, chB] = channelPair();
    const storeA = new AuthStore();
    const storeB = new AuthStore();
    storeB.apply(ready('old'));
    const a = new Refresher(storeA, { fetchRefresh: vi.fn(), channel: chA });
    const b = new Refresher(storeB, { fetchRefresh: vi.fn(), channel: chB });
    const onContextChanged = vi.fn();
    const onSignedOut = vi.fn();
    b.on({ onContextChanged, onSignedOut });

    const next: AuthResult = { ...ready('ctx-b'), context: { membershipId: 'm2', tenantId: 't', tenantName: 'B', portal: 'client', branches: [], allBranches: false } };
    a.announceContext(next);
    expect(onContextChanged).toHaveBeenCalledWith(next);
    expect(storeB.get().context?.membershipId).toBe('m2');

    a.announceSignedOut();
    expect(onSignedOut).toHaveBeenCalled();
    expect(storeB.get().status).toBe('anonymous');
  });
});
