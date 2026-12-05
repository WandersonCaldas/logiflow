import { describe, expect, it, vi } from 'vitest';
import { AuthStore } from '../auth/store';
import type { Context } from '../api/types';

const ctx: Context = {
  membershipId: 'm1',
  tenantId: 't1',
  tenantName: 'Transportes Exemplo',
  portal: 'admin',
  branches: [{ id: 'b1', name: 'Centro' }],
  allBranches: false,
};

describe('AuthStore', () => {
  it('inicia em booting e guarda o token só em memória', () => {
    const store = new AuthStore();
    expect(store.get().status).toBe('booting');
    store.apply({ stage: 'ready', accessToken: 'tok-1', expiresIn: 600, context: ctx }, 1_000);
    expect(store.get()).toEqual({ status: 'ready', accessToken: 'tok-1', expiresAt: 601_000, context: ctx });
    expect(window.localStorage.length).toBe(0);
    expect(window.sessionStorage.length).toBe(0);
  });

  it('ignora mfa-required (sem sessão) e resultados sem token', () => {
    const store = new AuthStore();
    store.clear();
    store.apply({ stage: 'mfa-required' });
    store.apply({ stage: 'ready' });
    expect(store.get().status).toBe('anonymous');
  });

  it('descarta o contexto fora da etapa ready', () => {
    const store = new AuthStore();
    store.apply({ stage: 'context-required', accessToken: 'pre', expiresIn: 600, context: ctx });
    expect(store.get().status).toBe('context-required');
    expect(store.get().context).toBeUndefined();
  });

  it('notifica assinantes e permite cancelar a assinatura', () => {
    const store = new AuthStore();
    const l = vi.fn();
    const off = store.subscribe(l);
    store.clear();
    off();
    store.clear();
    expect(l).toHaveBeenCalledTimes(1);
  });
});
