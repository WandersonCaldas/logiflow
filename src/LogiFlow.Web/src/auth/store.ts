import type { AuthResult, Context, Stage } from '../api/types';

/** `booting` enquanto a sessão é restaurada por refresh; `anonymous` sem sessão. */
export type AuthStatus = 'booting' | 'anonymous' | Exclude<Stage, 'mfa-required'>;

export interface AuthState {
  status: AuthStatus;
  /** Access token apenas em memória (nunca em storage). */
  accessToken?: string;
  expiresAt?: number;
  context?: Context;
}

type Listener = (s: AuthState) => void;

export class AuthStore {
  private state: AuthState = { status: 'booting' };
  private readonly listeners = new Set<Listener>();

  get = (): AuthState => this.state;

  subscribe = (l: Listener): (() => void) => {
    this.listeners.add(l);
    return () => this.listeners.delete(l);
  };

  /** Aplica um AuthResult com token. `mfa-required` não cria sessão e é tratado pela tela de entrada. */
  apply(result: AuthResult, now = Date.now()): void {
    if (!result.accessToken || result.stage === 'mfa-required') return;
    this.set({
      status: result.stage,
      accessToken: result.accessToken,
      expiresAt: result.expiresIn ? now + result.expiresIn * 1000 : undefined,
      context: result.stage === 'ready' ? result.context : undefined,
    });
  }

  clear(): void {
    this.set({ status: 'anonymous' });
  }

  private set(next: AuthState): void {
    this.state = next;
    for (const l of this.listeners) l(next);
  }
}
