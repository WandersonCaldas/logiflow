import { useEffect, useSyncExternalStore, type ReactNode } from 'react';
import { Navigate, useLocation, useNavigate } from 'react-router';
import { useQuery } from '@tanstack/react-query';
import { authApi } from '../api/endpoints';
import type { AuthResult, Context, Portal, SessionView } from '../api/types';
import { queryClient } from '../lib/queryClient';
import { readCsrf } from './csrf';
import { authStore, onSessionLost, refresher } from './runtime';
import type { AuthState } from './store';
import { LoadingState } from '../components/feedback';
import { ForbiddenPage } from '../pages/errors';

export function useAuth(): AuthState {
  return useSyncExternalStore(authStore.subscribe, authStore.get, authStore.get);
}

/** Rota inicial de cada portal. */
export const portalHome = (p: Portal) => (p === 'admin' ? '/admin' : '/cliente');

/** Destino após autenticação conforme a etapa da sessão. */
export function nextRouteFor(result: AuthResult): string {
  switch (result.stage) {
    case 'mfa-enroll':
      return '/conta/mfa';
    case 'context-required':
      return '/conta/contextos';
    case 'ready':
      return result.context ? portalHome(result.context.portal) : '/conta/contextos';
    default:
      return '/entrar';
  }
}

/** Restaura a sessão (refresh por cookie), agenda a renovação e reage a eventos de outras abas. */
export function useSessionLifecycle(): void {
  const navigate = useNavigate();
  const state = useAuth();

  useEffect(() => {
    if (authStore.get().status !== 'booting') return;
    if (readCsrf()) void refresher.refresh();
    else authStore.clear();
  }, []);

  useEffect(() => {
    refresher.on({
      onSignedOut: () => {
        queryClient.clear();
        void navigate('/entrar', { replace: true });
      },
      onContextChanged: (result) => {
        queryClient.clear();
        void navigate(nextRouteFor(result), { replace: true });
      },
    });
    onSessionLost(() => {
      queryClient.clear();
      void navigate('/entrar', { replace: true, state: { expired: true } });
    });
  }, [navigate]);

  // Renovação proativa a 80% da validade do access token.
  useEffect(() => {
    if (!state.expiresAt) return;
    const delay = Math.max(5_000, (state.expiresAt - Date.now()) * 0.8);
    const t = setTimeout(() => void refresher.refresh(), delay);
    return () => clearTimeout(t);
  }, [state.expiresAt]);
}

/** SessionView da sessão atual (permissões efetivas, usuário, MFA e sessões). */
export function useSession() {
  const auth = useAuth();
  const enabled = auth.status === 'ready' || auth.status === 'context-required' || auth.status === 'mfa-enroll';
  return useQuery<SessionView>({
    queryKey: ['auth', 'session', auth.status, auth.context?.membershipId ?? null],
    queryFn: authApi.session,
    enabled,
    staleTime: 60_000,
  });
}

export function usePermissions(): { has: (cap: string) => boolean; any: (caps: readonly string[]) => boolean; loaded: boolean } {
  const { data } = useSession();
  const set = new Set(data?.permissions ?? []);
  return {
    has: (c) => set.has(c),
    any: (caps) => caps.length === 0 || caps.some((c) => set.has(c)),
    loaded: data !== undefined,
  };
}

/** Seleciona contexto: descarta cache do contexto anterior, aplica o novo par e avisa as demais abas. */
export async function selectContext(membershipId: string, branchId?: string): Promise<AuthResult> {
  const result = await authApi.selectContext({ membershipId, branchId });
  queryClient.clear();
  authStore.apply(result);
  refresher.announceContext(result);
  return result;
}

/** Logout: revoga a família no servidor, limpa token, cache e consultas, e avisa as demais abas. */
export async function signOut(): Promise<void> {
  try {
    if (authStore.get().accessToken) await authApi.logout();
  } catch {
    /* encerra localmente mesmo sem resposta */
  }
  authStore.clear();
  queryClient.clear();
  refresher.announceSignedOut();
}

/** Aplica resultado de login/refresh no armazenamento em memória. */
export function applyAuthResult(result: AuthResult): void {
  if (result.stage !== 'mfa-required') {
    queryClient.clear();
    authStore.apply(result);
  }
}

function BootScreen() {
  return (
    <div className="lf-auth-main">
      <LoadingState label="Verificando a sessão…" />
    </div>
  );
}

/**
 * Guarda de portal: exige sessão pronta no portal da rota. Sem sessão → /entrar com retorno; etapa restrita →
 * etapa correspondente; outro portal → 403 com saída para trocar contexto.
 */
export function RequirePortal({ portal, children }: { portal: Portal; children: ReactNode }) {
  const auth = useAuth();
  const location = useLocation();
  if (auth.status === 'booting') return <BootScreen />;
  if (auth.status === 'anonymous') {
    return <Navigate to="/entrar" replace state={{ from: location.pathname + location.search }} />;
  }
  if (auth.status === 'mfa-enroll') return <Navigate to="/conta/mfa" replace />;
  if (auth.status === 'context-required') return <Navigate to="/conta/contextos" replace />;
  if (auth.context?.portal !== portal) {
    return (
      <ForbiddenPage
        standalone
        message={
          portal === 'admin'
            ? 'O contexto atual é do portal do cliente. Troque de contexto para acessar o portal administrativo.'
            : 'O contexto atual é do portal administrativo. Troque de contexto para acessar o portal do cliente.'
        }
      />
    );
  }
  return <>{children}</>;
}

/** Exige sessão autenticada em qualquer etapa (conta, troca de contexto, MFA). */
export function RequireSession({ children, stages }: { children: ReactNode; stages?: AuthState['status'][] }) {
  const auth = useAuth();
  const location = useLocation();
  if (auth.status === 'booting') return <BootScreen />;
  if (auth.status === 'anonymous') return <Navigate to="/entrar" replace state={{ from: location.pathname }} />;
  if (stages && !stages.includes(auth.status)) {
    if (auth.status === 'mfa-enroll') return <Navigate to="/conta/mfa" replace />;
    return <Navigate to={auth.context ? portalHome(auth.context.portal) : '/conta/contextos'} replace />;
  }
  return <>{children}</>;
}

/**
 * Guarda de capacidade: sem nenhuma das capacidades exibe 403 (navegação direta). A autorização decisiva é do
 * servidor; aqui só se evita mostrar telas e ações indisponíveis.
 */
export function RequirePermission({ any, children }: { any: readonly string[]; children: ReactNode }) {
  const session = useSession();
  if (session.isPending) return <LoadingState />;
  const perms = new Set(session.data?.permissions ?? []);
  if (!any.some((c) => perms.has(c))) return <ForbiddenPage />;
  return <>{children}</>;
}

export function contextLabel(ctx: Context | undefined): { primary: string; secondary: string } {
  if (!ctx) return { primary: '', secondary: '' };
  if (ctx.portal === 'client') return { primary: ctx.clientName ?? 'Cliente', secondary: ctx.tenantName };
  const branch = ctx.selectedBranchId ? ctx.branches.find((b) => b.id === ctx.selectedBranchId)?.name : undefined;
  return { primary: ctx.tenantName, secondary: branch ?? (ctx.allBranches ? 'Todas as filiais' : 'Filiais do vínculo') };
}
