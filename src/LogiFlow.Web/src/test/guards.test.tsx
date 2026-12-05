import type { ReactNode } from 'react';
import { afterEach, describe, expect, it } from 'vitest';
import { render, screen } from '@testing-library/react';
import { QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router';
import { RequirePermission, RequirePortal } from '../auth/session';
import { authStore } from '../auth/runtime';
import { queryClient } from '../lib/queryClient';
import { adminNav, clientNav, filterNav } from '../layouts/nav';
import type { Context, SessionView } from '../api/types';

const adminCtx: Context = { membershipId: 'm1', tenantId: 't1', tenantName: 'Transportes Exemplo', portal: 'admin', branches: [], allBranches: true };

function signIn(ctx: Context, permissions: string[]) {
  authStore.apply({ stage: 'ready', accessToken: 'tok', expiresIn: 600, context: ctx });
  const session: SessionView = {
    context: ctx,
    user: { id: 'u1', name: 'Ana Exemplo', email: 'ana@exemplo.test' },
    stage: 'ready',
    permissions,
    mfaEnabled: true,
    sessions: [],
  };
  queryClient.setQueryData(['auth', 'session', 'ready', ctx.membershipId], session);
}

function renderAt(path: string, element: ReactNode) {
  return render(
    <QueryClientProvider client={queryClient}>
      <MemoryRouter initialEntries={[path]}>
        <Routes>
          <Route path="/entrar" element={<p>Tela de entrada</p>} />
          <Route path="/conta/contextos" element={<p>Escolha de contexto</p>} />
          <Route path="*" element={element} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

afterEach(() => {
  queryClient.clear();
  authStore.clear();
});

describe('guarda de permissão', () => {
  it('exibe o conteúdo quando a sessão tem alguma das capacidades', () => {
    signIn(adminCtx, ['organizacao.read-branches']);
    renderAt('/admin/estrutura/filiais', <RequirePermission any={['organizacao.read-branches']}>Lista de filiais</RequirePermission>);
    expect(screen.getByText('Lista de filiais')).toBeInTheDocument();
  });

  it('navegação direta sem capacidade mostra 403', () => {
    signIn(adminCtx, ['notificacoes.read']);
    renderAt('/admin/acessos/usuarios', <RequirePermission any={['acesso.read']}>Usuários</RequirePermission>);
    expect(screen.queryByText('Usuários')).not.toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Você não tem acesso a esta área.' })).toBeInTheDocument();
  });
});

describe('guarda de portal', () => {
  it('sem sessão redireciona para /entrar', () => {
    authStore.clear();
    renderAt('/admin', <RequirePortal portal="admin">Painel</RequirePortal>);
    expect(screen.getByText('Tela de entrada')).toBeInTheDocument();
  });

  it('etapa context-required leva à escolha de contexto', () => {
    authStore.apply({ stage: 'context-required', accessToken: 'pre', expiresIn: 600 });
    renderAt('/cliente', <RequirePortal portal="client">Painel</RequirePortal>);
    expect(screen.getByText('Escolha de contexto')).toBeInTheDocument();
  });

  it('contexto de outro portal mostra 403 com saída para trocar contexto', () => {
    signIn(adminCtx, []);
    renderAt('/cliente', <RequirePortal portal="client">Painel do cliente</RequirePortal>);
    expect(screen.queryByText('Painel do cliente')).not.toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Trocar contexto' })).toHaveAttribute('href', '/conta/contextos');
  });
});

describe('navegação filtrada por permissões', () => {
  it('remove itens e grupos sem capacidade e aplica destino alternativo', () => {
    const has = (c: string) => ['acesso.read-roles', 'organizacao.read'].includes(c);
    const groups = filterNav(adminNav, has);
    const labels = groups.flatMap((g) => g.items.map((i) => `${i.label}→${i.to}`));
    expect(labels).toEqual(['Painel→/admin', 'Empresa→/admin/estrutura/empresa', 'Usuários e Perfis→/admin/acessos/perfis']);
  });

  it('cliente sem gestão de equipe vê só o painel', () => {
    expect(filterNav(clientNav, () => false).map((g) => g.id)).toEqual(['inicio']);
  });
});
