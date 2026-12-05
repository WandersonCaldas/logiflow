import type { AuthResult } from '../api/types';
import type { AuthStore } from './store';

/**
 * Coordenação do refresh (docs/fundacao/seguranca.md): um refresh corrente por família, serializado entre abas
 * com Web Locks e resultado compartilhado de forma efêmera por BroadcastChannel (o JWT nunca é persistido).
 * Dentro da aba, chamadas concorrentes compartilham a mesma promessa.
 */

export type AuthMessage =
  | { type: 'refreshed'; result: AuthResult }
  | { type: 'context-changed'; result: AuthResult }
  | { type: 'signed-out' };

export interface ChannelLike {
  postMessage(msg: AuthMessage): void;
  addEventListener(type: 'message', l: (ev: MessageEvent<AuthMessage>) => void): void;
  close(): void;
}

export interface LocksLike {
  request<T>(name: string, cb: () => Promise<T>): Promise<T>;
}

export interface RefresherDeps {
  /** Chama POST /api/v1/auth/refresh; rejeita em qualquer falha. */
  fetchRefresh: () => Promise<AuthResult>;
  locks?: LocksLike;
  channel?: ChannelLike;
  now?: () => number;
}

export interface RefresherEvents {
  /** Outra aba encerrou a sessão. */
  onSignedOut?: () => void;
  /** Outra aba trocou de contexto: limpar caches e seguir o novo contexto. */
  onContextChanged?: (result: AuthResult) => void;
}

export const REFRESH_LOCK = 'logiflow-auth-refresh';
export const AUTH_CHANNEL = 'logiflow-auth';

export class Refresher {
  private inflight: Promise<boolean> | null = null;
  private events: RefresherEvents = {};

  constructor(
    private readonly store: AuthStore,
    private readonly deps: RefresherDeps,
  ) {
    deps.channel?.addEventListener('message', (ev) => this.onMessage(ev.data));
  }

  on(events: RefresherEvents): void {
    this.events = events;
  }

  /** Renova o access token. Resolve `true` com sessão válida; `false` limpa a sessão local. */
  refresh(): Promise<boolean> {
    if (this.inflight) return this.inflight;
    const tokenBefore = this.store.get().accessToken;
    const run = async (): Promise<boolean> => {
      // Outra aba pode ter renovado enquanto esperávamos o lock: o resultado chegou pelo canal.
      const current = this.store.get().accessToken;
      if (current && current !== tokenBefore) return true;
      try {
        const result = await this.deps.fetchRefresh();
        this.store.apply(result, this.now());
        this.deps.channel?.postMessage({ type: 'refreshed', result });
        return true;
      } catch {
        // 401, reuso detectado ou rede em dúvida: pedir nova autenticação.
        this.store.clear();
        return false;
      }
    };
    const p = (this.deps.locks ? this.deps.locks.request(REFRESH_LOCK, run) : run()).finally(() => {
      this.inflight = null;
    });
    this.inflight = p;
    return p;
  }

  /** Anuncia às demais abas uma troca de contexto feita nesta aba. */
  announceContext(result: AuthResult): void {
    this.deps.channel?.postMessage({ type: 'context-changed', result });
  }

  announceSignedOut(): void {
    this.deps.channel?.postMessage({ type: 'signed-out' });
  }

  private onMessage(msg: AuthMessage): void {
    switch (msg.type) {
      case 'refreshed': {
        const ctxBefore = this.store.get().context?.membershipId;
        this.store.apply(msg.result, this.now());
        if (msg.result.context?.membershipId !== ctxBefore && this.store.get().status === 'ready') {
          this.events.onContextChanged?.(msg.result);
        }
        break;
      }
      case 'context-changed':
        this.store.apply(msg.result, this.now());
        this.events.onContextChanged?.(msg.result);
        break;
      case 'signed-out':
        this.store.clear();
        this.events.onSignedOut?.();
        break;
    }
  }

  private now(): number {
    return this.deps.now ? this.deps.now() : Date.now();
  }
}
