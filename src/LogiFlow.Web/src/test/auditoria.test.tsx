import type { ReactNode } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router';
import { authStore } from '../auth/runtime';
import { queryClient } from '../lib/queryClient';
import { ToastProvider } from '../components/toast';
import { AuditTrailPage, actorLabel, exportRange } from '../pages/admin/AuditPages';
import { PrivacyCasePage, PrivacyCasesPage, allowedActions } from '../pages/admin/PrivacyPages';
import type { AuditView, Context, PrivacyDetail, SessionView } from '../api/types';

// PK-12 · M24 · trilha (TL-24-01), solicitações (TL-24-02) e tratativa (TL-24-03).

const ctx: Context = { membershipId: 'm1', tenantId: 't1', tenantName: 'Transportes Exemplo', portal: 'admin', branches: [], allBranches: true };

function signIn(permissions: string[]) {
  authStore.apply({ stage: 'ready', accessToken: 'tok', expiresIn: 600, context: ctx });
  const session: SessionView = { context: ctx, user: { id: 'u1', name: 'Ana Exemplo', email: 'ana@exemplo.test' }, stage: 'ready', permissions, mfaEnabled: true, sessions: [] };
  queryClient.setQueryData(['auth', 'session', 'ready', ctx.membershipId], session);
}

type Handler = (url: URL, init: RequestInit) => unknown;

function stubApi(routes: Record<string, Handler>) {
  const fetch = vi.fn(async (input: RequestInfo | URL, init: RequestInit = {}) => {
    const url = new URL(String(input), 'http://localhost');
    const key = `${init.method ?? 'GET'} ${url.pathname}`;
    const h = routes[key];
    if (!h) return new Response(JSON.stringify({ status: 404, code: 'NAO_ENCONTRADO', detail: key }), { status: 404 });
    const body = h(url, init);
    if (body instanceof Response) return body;
    return new Response(JSON.stringify(body), { status: 200 });
  });
  vi.stubGlobal('fetch', fetch);
  return fetch;
}

function renderAt(path: string, pattern: string, element: ReactNode) {
  return render(
    <QueryClientProvider client={queryClient}>
      <ToastProvider>
        <MemoryRouter initialEntries={[path]}>
          <Routes>
            <Route path={pattern} element={element} />
          </Routes>
        </MemoryRouter>
      </ToastProvider>
    </QueryClientProvider>,
  );
}

afterEach(() => {
  vi.unstubAllGlobals();
  queryClient.clear();
  authStore.clear();
});

const entry: AuditView = {
  id: '0195a000-0000-7000-8000-00000000a001',
  actorId: '0195a000-0000-7000-8000-0000001234ab',
  resourceType: 'iam.membership',
  resourceId: '0195a000-0000-7000-8000-00000000beef',
  action: 'acesso.membro.reduzir',
  outcome: 'success',
  occurredAt: '2026-12-01T12:00:00.000Z',
  correlationId: 'corr-ficticia-1',
  changes: [{ field: 'email', before: 'a***@exemplo.test', after: 'b***@exemplo.test' }, { field: 'password', after: '[protegido]' }],
  reason: 'Ajuste de alcance',
};

describe('TL-24-01 · Trilha de auditoria', () => {
  it('lista com ator pseudonimizado, mostra diff mascarado e exporta com os filtros', async () => {
    signIn(['auditoria.read', 'auditoria.export']);
    const fetch = stubApi({
      'GET /api/v1/admin/auditoria': () => ({ items: [entry], page: 1, pageSize: 25, total: 1 }),
      [`GET /api/v1/admin/auditoria/${entry.id}`]: () => entry,
      'POST /api/v1/admin/auditoria/exportacoes': () => ({ id: 'job-1', status: 'queued' }),
    });
    renderAt('/admin/administracao/auditoria?entity=iam.membership', '/admin/administracao/auditoria', <AuditTrailPage />);
    const row = (await screen.findByRole('button', { name: /acesso\.membro\.reduzir/ })).closest('tr')!;
    expect(within(row).getByText('Membro 1234AB')).toBeInTheDocument();
    expect(row).not.toHaveTextContent('ana@exemplo.test');

    await userEvent.click(within(row).getByRole('button', { name: /acesso\.membro\.reduzir/ }));
    const dialog = await screen.findByRole('dialog');
    expect(await within(dialog).findByText('a***@exemplo.test')).toBeInTheDocument();
    expect(within(dialog).getByText('[protegido]')).toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: /Exportar/, hidden: true }));
    expect(await screen.findByText('Exportação solicitada.')).toBeInTheDocument();
    const call = fetch.mock.calls.find(([u, i]) => String(u).includes('/exportacoes') && i?.method === 'POST')!;
    const body = JSON.parse(call[1]!.body as string);
    expect(body.filters.entity).toBe('iam.membership');
    expect(body.filters.from).toMatch(/Z$/);
    expect(new Headers(call[1]!.headers).get('Idempotency-Key')).toBeTruthy();
  });

  it('sem capacidade de exportação não exibe o botão', async () => {
    signIn(['auditoria.read']);
    stubApi({ 'GET /api/v1/admin/auditoria': () => ({ items: [], page: 1, pageSize: 25, total: 0 }) });
    renderAt('/admin/administracao/auditoria', '/admin/administracao/auditoria', <AuditTrailPage />);
    expect(await screen.findByText('Nenhum registro no período.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Exportar/ })).not.toBeInTheDocument();
  });

  it('ator de serviço e intervalo padrão de 30 dias', () => {
    expect(actorLabel({ serviceActor: 'retencao' })).toBe('Serviço: retencao');
    const r = exportRange(undefined, undefined, new Date('2026-12-05T00:00:00Z'));
    expect(new Date(r.to).getTime() - new Date(r.from).getTime()).toBe(30 * 86_400_000);
  });
});

const detail: PrivacyDetail = {
  id: 'case-1',
  version: 3,
  createdAt: '2026-12-01T12:00:00.000Z',
  updatedAt: '2026-12-01T12:00:00.000Z',
  caseType: 'elimination',
  receivedAt: '2026-12-01T12:00:00.000Z',
  dueDate: '2099-12-20',
  status: 'in-analysis',
  legalHold: false,
  reviewerId: '0195a000-0000-7000-8000-0000000000aa',
  protocol: 'PRV-20261201-ABC123',
  timeline: [{ action: 'receive', occurredAt: '2026-12-01T12:00:00.000Z', reason: 'Pedido por e-mail', actorId: '0195a000-0000-7000-8000-0000000000aa' }],
  subjectHint: 't***@exemplo.test',
};

describe('TL-24-03 · Tratativa de privacidade', () => {
  it('mapeia ações por situação como o servidor', () => {
    expect(allowedActions('received', false)).toEqual(['verify', 'hold']);
    expect(allowedActions('approved', true)).toEqual(['execute', 'release-hold']);
    expect(allowedActions('closed', false)).toEqual([]);
  });

  it('mostra só as ações permitidas, avisa a dupla validação e envia If-Match', async () => {
    signIn(['auditoria.read-privacy', 'auditoria.act-privacy']);
    const fetch = stubApi({
      'GET /api/v1/admin/privacidade/solicitacoes/case-1': () => detail,
      'POST /api/v1/admin/privacidade/solicitacoes/case-1/acoes': () => ({ ...detail, status: 'approved', version: 4 }),
    });
    renderAt('/admin/administracao/privacidade/case-1', '/admin/administracao/privacidade/:id', <PrivacyCasePage />);
    expect(await screen.findByText('t***@exemplo.test')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Aprovar' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Recusar' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Executar' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Registrar verificação' })).not.toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Aprovar' }));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText('Dupla validação.')).toBeInTheDocument();
    await userEvent.click(within(dialog).getByRole('button', { name: 'Aprovar' }));
    expect(await within(dialog).findByText('Informe o motivo.', { selector: '.lf-field-error' })).toBeInTheDocument();
    await userEvent.type(within(dialog).getByLabelText(/Motivo/), 'Decisão conferida');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Aprovar' }));
    await vi.waitFor(() => expect(fetch.mock.calls.some(([, i]) => i?.method === 'POST')).toBe(true));
    const call = fetch.mock.calls.find(([, i]) => i?.method === 'POST')!;
    const headers = new Headers(call[1]!.headers);
    expect(headers.get('If-Match')).toBe('"v3"');
    expect(JSON.parse(call[1]!.body as string)).toEqual({ action: 'approve', reason: 'Decisão conferida' });
  });

  it('sem capacidade de ação mostra só a leitura', async () => {
    signIn(['auditoria.read-privacy']);
    stubApi({ 'GET /api/v1/admin/privacidade/solicitacoes/case-1': () => detail });
    renderAt('/admin/administracao/privacidade/case-1', '/admin/administracao/privacidade/:id', <PrivacyCasePage />);
    expect(await screen.findByText('Linha do tempo')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Aprovar' })).not.toBeInTheDocument();
  });
});

describe('TL-24-02 · Solicitações de titulares', () => {
  it('valida o registro localmente antes de enviar', async () => {
    signIn(['auditoria.read-privacy', 'auditoria.create-privacy']);
    const fetch = stubApi({
      'GET /api/v1/admin/privacidade/solicitacoes': () => ({ items: [], page: 1, pageSize: 25, total: 0 }),
      'GET /api/v1/admin/privacidade/inventario': () => ({ sources: [], retention: [], activeLegalHolds: 0 }),
    });
    renderAt('/admin/administracao/privacidade', '/admin/administracao/privacidade', <PrivacyCasesPage />);
    await userEvent.click((await screen.findAllByRole('button', { name: /Registrar solicitação/ }))[0]!);
    const dialog = await screen.findByRole('dialog');
    await userEvent.type(within(dialog).getByLabelText(/Cliente \(opcional\)/), 'nao-e-uuid');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Registrar' }));
    const alert = await within(dialog).findByRole('alert');
    expect(alert).toHaveTextContent('Escolha o tipo.');
    expect(alert).toHaveTextContent('Use o identificador do cliente.');
    expect(alert).toHaveTextContent('Informe a referência do titular.');
    expect(fetch.mock.calls.some(([, i]) => i?.method === 'POST')).toBe(false);
  });

  // PK-03 · com leitura de clientes, o cliente é escolhido numa lista (M04) em vez de digitar o identificador.
  it('oferece seletor de clientes a quem lê clientes', async () => {
    signIn(['auditoria.read-privacy', 'auditoria.create-privacy', 'clientes.read']);
    stubApi({
      'GET /api/v1/admin/privacidade/solicitacoes': () => ({ items: [], page: 1, pageSize: 25, total: 0 }),
      'GET /api/v1/admin/privacidade/inventario': () => ({ sources: [], retention: [], activeLegalHolds: 0 }),
      'GET /api/v1/admin/clientes': () => ({
        items: [{ id: '0190a000-0000-7000-8000-000000000001', version: 1, code: 'LOJA-01', name: 'Loja Fictícia', active: true, portalEnabled: true, branchIds: [] }],
        page: 1, pageSize: 100, total: 1,
      }),
    });
    renderAt('/admin/administracao/privacidade', '/admin/administracao/privacidade', <PrivacyCasesPage />);
    await userEvent.click((await screen.findAllByRole('button', { name: /Registrar solicitação/ }))[0]!);
    const dialog = await screen.findByRole('dialog');
    const select = within(dialog).getByLabelText(/Cliente \(opcional\)/);
    expect(select.tagName).toBe('SELECT');
    await within(dialog).findByRole('option', { name: 'LOJA-01 · Loja Fictícia' });
    await userEvent.selectOptions(select, 'LOJA-01 · Loja Fictícia');
    expect(select).toHaveValue('0190a000-0000-7000-8000-000000000001');
  });
});
