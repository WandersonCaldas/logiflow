import type { ReactNode } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router';
import { authStore } from '../auth/runtime';
import { queryClient } from '../lib/queryClient';
import type { Context, SessionView } from '../api/types';
import type { ClientDashboard, Dashboard, SlaView } from '../api/indicadores';
import { adminNav, clientNav, filterNav } from '../layouts/nav';
import { addDays, apiPeriod, defaultPeriod, formatMinutes, metricValue, remainingLabel } from '../pages/indicadores/shared';
import { SlaPage } from '../pages/admin/indicadores/SlaPage';
import { AdminHome } from '../pages/admin/indicadores/DashboardPage';
import { ReportsPage } from '../pages/indicadores/ReportsPage';
import { ClientHome } from '../pages/client/IndicadoresPages';

const adminCtx: Context = { membershipId: 'm1', tenantId: 't1', tenantName: 'Transportes Exemplo', portal: 'admin', branches: [], allBranches: true };
const clientCtx: Context = { membershipId: 'm2', tenantId: 't1', tenantName: 'Transportes Exemplo', portal: 'client', branches: [], allBranches: false, clientId: 'c1', clientName: 'Loja Exemplo' };

function signIn(permissions: string[], ctx: Context = adminCtx) {
  authStore.apply({ stage: 'ready', accessToken: 'tok', expiresIn: 600, context: ctx });
  const session: SessionView = { context: ctx, user: { id: 'u1', name: 'Ana Exemplo', email: 'ana@exemplo.test' }, stage: 'ready', permissions, mfaEnabled: true, sessions: [] };
  queryClient.setQueryData(['auth', 'session', 'ready', ctx.membershipId], session);
}

function renderAt(path: string, pattern: string, element: ReactNode) {
  return render(
    <QueryClientProvider client={queryClient}>
      <MemoryRouter initialEntries={[path]}>
        <Routes>
          <Route path={pattern} element={element} />
          <Route path="*" element={<p>outra rota</p>} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

const ts = '2026-12-06T12:00:00Z';
const page = <T,>(items: T[]) => ({ items, page: 1, pageSize: 25, total: items.length });
const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': status >= 400 ? 'application/problem+json' : 'application/json' } });
const header = (init: RequestInit, name: string) => new Headers(init.headers).get(name);
type Handler = (url: URL, init: RequestInit) => Response | undefined;

function mockFetch(handler: Handler) {
  const fn = vi.fn(async (input: RequestInfo | URL, init: RequestInit = {}) => {
    const url = new URL(String(input), 'http://localhost');
    return handler(url, init) ?? json(page([]));
  });
  vi.stubGlobal('fetch', fn);
  return fn;
}

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
  queryClient.clear();
  authStore.clear();
});

const clock = (over: Partial<SlaView> = {}): SlaView => ({
  id: 'k1',
  version: 3,
  createdAt: ts,
  updatedAt: ts,
  branchId: 'b1',
  clientId: 'c1',
  shipmentId: 's1',
  pickupId: null,
  policyId: 'p1',
  startsAt: ts,
  originalDueAt: '2026-12-06T20:00:00Z',
  effectiveDueAt: '2026-12-06T20:00:00Z',
  completedAt: null,
  timezone: 'America/Sao_Paulo',
  status: 'at-risk',
  pauseReason: null,
  remainingMinutes: 45,
  kind: 'delivery',
  code: 'LF7K2M9Q4X',
  serviceId: 'sv1',
  pausedAt: null,
  pauseReasonCode: null,
  pausedMinutes: 0,
  pauseMinutes: null,
  canceledAt: null,
  ...over,
});

describe('regras de exibição', () => {
  it('formata minutos restantes e atraso', () => {
    expect(formatMinutes(135)).toBe('2 h 15 min');
    expect(formatMinutes(1500)).toBe('1 d 1 h');
    expect(remainingLabel(-30, 'overdue')).toBe('Atrasado há 30 min');
    expect(remainingLabel(10, 'completed')).toBe('—');
  });

  it('período padrão de 30 dias e fim exclusivo na API', () => {
    expect(defaultPeriod('2026-12-06')).toEqual({ from: '2026-11-07', to: '2026-12-06' });
    expect(apiPeriod('2026-12-01', '2026-12-06')).toEqual({ from: '2026-12-01', to: '2026-12-07' });
    expect(addDays('2026-12-31', 1)).toBe('2027-01-01');
  });

  it('denominador zero mostra "Sem entregas no período" sem divisão', () => {
    expect(metricValue({ key: 'onTimeOriginal', label: 'No prazo', value: null, numerator: 0, denominator: 0, unit: 'ratio' })).toBe('Sem entregas no período');
    expect(metricValue({ key: 'onTimeOriginal', label: 'No prazo', value: 0.5, numerator: 1, denominator: 2, unit: 'ratio' })).toMatch(/50\s?%/);
  });

  it('navegação mostra indicadores só com as capacidades', () => {
    const admin = filterNav(adminNav, (c) => c === 'indicadores.read-sla').flatMap((g) => g.items.map((i) => i.to));
    expect(admin).toContain('/admin/indicadores/sla');
    expect(admin).not.toContain('/admin/indicadores/relatorios');
    const client = filterNav(clientNav, (c) => c === 'indicadores.read-client-report').flatMap((g) => g.items.map((i) => i.to));
    expect(client).toContain('/cliente/relatorios');
  });
});

describe('TL-20-01 · prazos', () => {
  it('lista com filtro e pausa com motivo, If-Match e Idempotency-Key', async () => {
    signIn(['indicadores.read-sla', 'indicadores.pause']);
    let paused = false;
    const fetch = mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/sla') return json(page([clock(paused ? { status: 'paused', pauseReason: 'Aguardando cliente', version: 4 } : {})]));
      if (url.pathname === '/api/v1/admin/motivos') return json(page([{ id: 'r1', version: 1, createdAt: ts, updatedAt: ts, code: 'CLIENTE', revision: 1, category: 'sla', severity: 1, label: 'Aguardando cliente', requiresEvidence: false, blocksProgress: true, active: true }]));
      if (url.pathname === '/api/v1/admin/sla/k1/pausar' && init.method === 'POST') {
        paused = true;
        return json(clock({ status: 'paused', pauseReason: 'Aguardando cliente', version: 4 }));
      }
      return undefined;
    });
    renderAt('/admin/indicadores/sla?status=at-risk', '/admin/indicadores/sla', <SlaPage />);
    expect(await screen.findByText('LF7K2M9Q4X')).toBeInTheDocument();
    expect(screen.getAllByText('Em risco').length).toBeGreaterThan(0);
    expect(screen.getByText('Faltam 45 min')).toBeInTheDocument();
    expect(fetch.mock.calls.some(([u]) => String(u).includes('status=at-risk'))).toBe(true);

    await userEvent.click(screen.getByRole('button', { name: 'Pausar prazo LF7K2M9Q4X' }));
    const dialog = await screen.findByRole('dialog', { name: 'Pausar prazo' });
    await userEvent.click(within(dialog).getByRole('button', { name: 'Pausar' }));
    expect((await within(dialog).findAllByText('Escolha o motivo da pausa.')).length).toBeGreaterThan(0);
    await waitFor(() => expect(within(dialog).getByRole('option', { name: 'CLIENTE · Aguardando cliente' })).toBeInTheDocument());
    await userEvent.selectOptions(within(dialog).getByLabelText(/Motivo/), 'CLIENTE');
    await userEvent.type(within(dialog).getByLabelText(/Justificativa/), 'Cliente pediu reagendamento');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Pausar' }));
    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Pausar prazo' })).not.toBeInTheDocument());
    const call = fetch.mock.calls.find(([u, i]) => String(u).endsWith('/admin/sla/k1/pausar') && i?.method === 'POST');
    expect(call).toBeDefined();
    const init = call?.[1] ?? {};
    expect(header(init, 'If-Match')).toBe('"v3"');
    expect(header(init, 'Idempotency-Key')).toBeTruthy();
    expect(JSON.parse(String(init.body))).toEqual({ reasonCode: 'CLIENTE', reason: 'Cliente pediu reagendamento' });
    expect(await screen.findByRole('button', { name: 'Retomar prazo LF7K2M9Q4X' })).toBeInTheDocument();
  });

  it('sem indicadores.pause não oferece ações', async () => {
    signIn(['indicadores.read-sla']);
    mockFetch((url) => (url.pathname === '/api/v1/admin/sla' ? json(page([clock()])) : undefined));
    renderAt('/admin/indicadores/sla', '/admin/indicadores/sla', <SlaPage />);
    expect(await screen.findByText('LF7K2M9Q4X')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Pausar prazo/ })).not.toBeInTheDocument();
  });

  it('versão desatualizada na retomada oferece recarregar', async () => {
    signIn(['indicadores.read-sla', 'indicadores.pause']);
    mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/sla') return json(page([clock({ status: 'paused', pauseReason: 'Aguardando cliente', pausedAt: ts, pauseMinutes: 30 })]));
      if (url.pathname === '/api/v1/admin/sla/k1/retomar' && init.method === 'POST')
        return json({ type: 'about:blank', title: 'Versão desatualizada', status: 412, code: 'VERSAO_DESATUALIZADA', detail: 'O registro mudou.' }, 412);
      return undefined;
    });
    renderAt('/admin/indicadores/sla', '/admin/indicadores/sla', <SlaPage />);
    await userEvent.click(await screen.findByRole('button', { name: 'Retomar prazo LF7K2M9Q4X' }));
    const dialog = await screen.findByRole('dialog', { name: 'Retomar prazo' });
    expect(within(dialog).getByText(/30 min elegíveis/)).toBeInTheDocument();
    await userEvent.type(within(dialog).getByLabelText(/Justificativa/), 'Cliente respondeu');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Retomar' }));
    expect(await within(dialog).findByRole('button', { name: 'Carregar versão atual' })).toBeInTheDocument();
  });
});

const dashboard = (over: Partial<Dashboard> = {}): Dashboard => ({
  updatedAt: ts,
  from: '2026-11-07',
  to: '2026-12-07',
  metrics: [
    { key: 'onTimeOriginal', label: 'Entregas no prazo (prazo original)', value: null, numerator: 0, denominator: 0, unit: 'ratio', detailUrl: '/admin/indicadores/relatorios?type=sla&status=completed' },
    { key: 'slaOverdue', label: 'Prazos atrasados em aberto', value: 2, unit: 'count', detailUrl: '/admin/indicadores/relatorios?type=sla&status=overdue' },
  ],
  pending: [{ kind: 'sla-overdue', count: 2, url: '/admin/indicadores/sla?status=overdue' }, { kind: 'incidents-open', count: 0, url: '/admin/operacao/ocorrencias' }],
  recent: [{ id: 'e1', sequence: 1, eventType: 'sla-paused', occurredAt: ts, recordedAt: ts, summary: 'Prazo pausado: Aguardando cliente.' }],
  ...over,
});

describe('TL-20-03 · painel operacional', () => {
  it('mostra métricas, denominador zero, pendências e eventos', async () => {
    signIn(['indicadores.read-dashboard', 'indicadores.read-report']);
    const fetch = mockFetch((url) => (url.pathname === '/api/v1/admin/painel' ? json(dashboard()) : undefined));
    renderAt('/admin?from=2026-12-01&to=2026-12-06', '/admin', <AdminHome />);
    expect(await screen.findByText('Sem entregas no período')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Prazos atrasados em aberto' })).toHaveAttribute('href', '/admin/indicadores/relatorios?type=sla&status=overdue');
    expect(screen.getByRole('link', { name: 'Prazos atrasados' })).toHaveAttribute('href', '/admin/indicadores/sla?status=overdue');
    expect(screen.queryByText('Ocorrências abertas')).not.toBeInTheDocument();
    expect(screen.getByText('Prazo pausado: Aguardando cliente.')).toBeInTheDocument();
    const url = String(fetch.mock.calls.find(([u]) => String(u).includes('/admin/painel'))?.[0]);
    expect(url).toContain('from=2026-12-01');
    expect(url).toContain('to=2026-12-07');
  });

  it('sem indicadores.read-dashboard mantém o painel-base', async () => {
    signIn(['organizacao.read-branches']);
    mockFetch(() => undefined);
    renderAt('/admin', '/admin', <AdminHome />);
    expect(await screen.findByText('Filiais ativas')).toBeInTheDocument();
  });
});

describe('TL-20-05/06 · relatórios', () => {
  it('admin: tipos pelo grant, colunas na ordem do catálogo e exportação 202', async () => {
    signIn(['indicadores.read-report', 'indicadores.export', 'coletas.read']);
    const fetch = mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/relatorios/pickups')
        return json(page([{ type: 'pickups', id: 'p1', ref: 'COL-0001', windowStart: ts, windowEnd: ts, status: 'collected', volumes: 3, municipality: 'São Paulo', branchId: 'b1', clientId: 'c1' }]));
      if (url.pathname === '/api/v1/admin/relatorios/pickups/exportacoes' && init.method === 'POST') return json({ id: 'j1', status: 'queued' }, 202);
      return undefined;
    });
    renderAt('/admin/indicadores/relatorios?type=pickups&from=2026-12-01&to=2026-12-06', '/admin/indicadores/relatorios', <ReportsPage portal="admin" />);
    expect(await screen.findByText('COL-0001')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Coletas' })).toHaveAttribute('aria-current', 'page');
    expect(screen.queryByRole('button', { name: 'Faturamento' })).not.toBeInTheDocument();
    const headers = screen.getAllByRole('columnheader').map((h) => h.textContent);
    expect(headers[0]).toContain('Referência');
    expect(headers[1]).toContain('Início da janela');
    expect(headers[2]).toContain('Fim da janela');
    expect(screen.getByRole('cell', { name: 'Coletada' })).toBeInTheDocument();
    expect(screen.getByText('Restrito')).toBeInTheDocument();

    await userEvent.selectOptions(screen.getByLabelText('Formato'), 'xlsx');
    await userEvent.click(screen.getByRole('button', { name: 'Exportar' }));
    expect(await screen.findByRole('link', { name: 'Ver processamento' })).toHaveAttribute('href', '/admin/processamentos?detalhe=j1');
    const call = fetch.mock.calls.find(([u, i]) => String(u).endsWith('/exportacoes') && i?.method === 'POST');
    expect(JSON.parse(String(call?.[1]?.body))).toEqual({ format: 'xlsx', filters: { from: '2026-12-01', to: '2026-12-07' } });
  });

  it('admin: período sem dados mostra vazio e erro 422 do financeiro aparece', async () => {
    signIn(['indicadores.read-report', 'faturamento.read']);
    mockFetch((url) =>
      url.pathname === '/api/v1/admin/relatorios/billing'
        ? json({ type: 'about:blank', title: 'Regra violada', status: 422, code: 'REGRA_VIOLADA', detail: 'Relatórios financeiros ficam disponíveis quando o módulo de faturamento e comissões estiver ativo.' }, 422)
        : undefined,
    );
    renderAt('/admin/indicadores/relatorios?type=billing', '/admin/indicadores/relatorios', <ReportsPage portal="admin" />);
    expect(await screen.findByText(/módulo de faturamento e comissões/)).toBeInTheDocument();
  });

  it('cliente: sem colunas internas nem filtro de filial, com histórico de exportações', async () => {
    signIn(['indicadores.read-client-report', 'indicadores.export-client', 'coletas.read-client', 'notificacoes.read-client-jobs', 'notificacoes.download-client-jobs'], clientCtx);
    const fetch = mockFetch((url) => {
      if (url.pathname === '/api/v1/cliente/relatorios/pickups') return json(page([{ type: 'pickups', id: 'p1', ref: 'COL-0002', windowStart: ts, windowEnd: ts, status: 'requested', volumes: 1 }]));
      if (url.pathname === '/api/v1/cliente/processamentos')
        return json(page([{ id: 'j9', version: 1, createdAt: ts, updatedAt: ts, kind: 'indicadores.exportacao', status: 'completed', progress: 1, total: 1, expiresAt: '2026-12-13T12:00:00Z', resultAvailable: true }]));
      return undefined;
    });
    renderAt('/cliente/relatorios', '/cliente/relatorios', <ReportsPage portal="client" />);
    expect(await screen.findByText('COL-0002')).toBeInTheDocument();
    expect(screen.queryByRole('columnheader', { name: /Filial/ })).not.toBeInTheDocument();
    expect(screen.queryByLabelText('Filial')).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Custódia' })).not.toBeInTheDocument();
    expect(await screen.findByRole('button', { name: /Baixar/ })).toBeInTheDocument();
    const listUrl = String(fetch.mock.calls.find(([u]) => String(u).includes('/cliente/relatorios/pickups'))?.[0]);
    expect(listUrl).not.toContain('branchId');
    expect(String(fetch.mock.calls.find(([u]) => String(u).includes('/cliente/processamentos'))?.[0])).toContain('kind=indicadores.exportacao');
  });
});

describe('TL-20-04 · painel do cliente', () => {
  it('mostra somente os indicadores e movimentações públicas do cliente', async () => {
    signIn(['indicadores.read-client-dashboard'], clientCtx);
    const body: ClientDashboard = {
      updatedAt: ts,
      from: '2026-11-07',
      to: '2026-12-07',
      metrics: [{ key: 'delivered', label: 'Entregues no período', value: 12, unit: 'count', detailUrl: '/cliente/relatorios?type=deliveries&status=delivered' }],
      pending: [{ kind: 'actions-required', count: 1, url: '/cliente/ocorrencias?needsAction=true' }],
      recent: [{ eventType: 'delivered', occurredAt: ts, municipality: 'São Paulo', label: 'Entregue' }],
    };
    mockFetch((url) => (url.pathname === '/api/v1/cliente/painel' ? json(body) : undefined));
    renderAt('/cliente', '/cliente', <ClientHome />);
    expect(await screen.findByText('12')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Ocorrências aguardando sua ação' })).toHaveAttribute('href', '/cliente/ocorrencias?needsAction=true');
    expect(screen.getByText('Entregue')).toBeInTheDocument();
    expect(screen.queryByLabelText('Filial')).not.toBeInTheDocument();
  });
});
