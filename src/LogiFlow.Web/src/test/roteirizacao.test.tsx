import type { ReactNode } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router';
import { authStore } from '../auth/runtime';
import { queryClient } from '../lib/queryClient';
import type { Context, SessionView } from '../api/types';
import type { ManifestDetail, OptimizationView, RouteDetail } from '../api/roteirizacao';
import { adminNav, filterNav } from '../layouts/nav';
import { coordInput, formatDay, formatMinutes } from '../pages/admin/operacao/routingShared';
import { OptimizationPage, RouteEditorPage } from '../pages/admin/operacao/RoutesPages';
import { ManifestDetailPage, ManifestsPage } from '../pages/admin/operacao/ManifestsPages';

const ctx: Context = { membershipId: 'm1', tenantId: 't1', tenantName: 'Transportes Exemplo', portal: 'admin', branches: [], allBranches: true };

function signIn(permissions: string[]) {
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
const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
const problem = (status: number, code: string, detail: string, extra: Record<string, unknown> = {}) =>
  new Response(JSON.stringify({ status, code, title: code, detail, ...extra }), { status, headers: { 'Content-Type': 'application/problem+json' } });
const header = (init: RequestInit, name: string) => new Headers(init.headers).get(name);
type Handler = (url: URL, init: RequestInit) => Response | undefined;

function mockFetch(handler: Handler) {
  const fn = vi.fn(async (input: RequestInfo | URL, init: RequestInit = {}) => {
    const url = new URL(String(input), 'http://localhost');
    return handler(url, init) ?? json({ items: [], page: 1, pageSize: 25, total: 0 });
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

const win = { startAt: '2099-01-10T11:00:00Z', endAt: '2099-01-10T21:00:00Z' };
const stop = (n: number, over: Partial<RouteDetail['stops'][number]> = {}): RouteDetail['stops'][number] => ({
  id: `st${n}`,
  ordinal: n,
  kind: 'delivery',
  targetId: `s${n}`,
  volumeIds: [`v${n}`],
  window: win,
  travelMinutes: 20,
  serviceMinutes: 5,
  eta: '2099-01-10T11:20:00Z',
  status: 'planned',
  label: `LFTRACK000${n} · São Paulo`,
  coordinates: null,
  kmEstimate: null,
  travelEstimated: false,
  ...over,
});

const route = (over: Partial<RouteDetail> = {}): RouteDetail => ({
  id: 'r1',
  version: 3,
  createdAt: ts,
  updatedAt: ts,
  branchId: 'b1',
  startDepotId: 'd1',
  endDepotId: 'd1',
  courierId: 'c1',
  vehicleId: 'vh1',
  window: win,
  status: 'draft',
  stopsCount: 2,
  volumeCount: 2,
  totalMinutes: 75,
  date: '2099-01-10',
  manifestId: null,
  breaks: [],
  returnTravelMinutes: 15,
  publishedAt: null,
  engineVersion: null,
  stops: [stop(1), stop(2)],
  returnTravelEstimated: false,
  returnKmEstimate: null,
  peakKg: '3',
  peakCubicM: '0.02',
  peakVolumes: 2,
  estimate: { travelFactor: '1.3', travelSpeedKmh: '30', engineVersion: 'pk08-insercao-v1' },
  statusReason: null,
  ...over,
});

const manifest = (over: Partial<ManifestDetail> = {}): ManifestDetail => ({
  id: 'mf1',
  version: 2,
  createdAt: ts,
  updatedAt: ts,
  branchId: 'b1',
  routeId: 'r1',
  number: 'ROM-CTR-2099-000001',
  currentRevision: 1,
  status: 'draft',
  closedAt: null,
  finishedAt: null,
  courierId: 'c1',
  vehicleId: 'vh1',
  stopsCount: 1,
  volumeCount: 2,
  date: '2099-01-10',
  stops: [{ ordinal: 1, kind: 'delivery', targetId: 's1', status: 'planned', window: win, volumeIds: ['v1', 'v2'], stopId: 'st1', label: 'LFTRACK0001 · São Paulo', eta: '2099-01-10T11:20:00Z' }],
  revisions: [],
  remainingVolumeIds: [],
  volumes: [
    { id: 'v1', code: 'V000000000001', shipmentId: 's1', stopOrdinal: 1, state: 'no-custody', holderKind: 'none' },
    { id: 'v2', code: 'V000000000002', shipmentId: 's1', stopOrdinal: 1, state: 'no-custody', holderKind: 'none' },
  ],
  totals: { kg: '3', cubicM: '0.02', volumes: 2, stops: 1 },
  releasedAt: null,
  cancelReason: null,
  outcome: null,
  ...over,
});

describe('apoio de roteirização', () => {
  it('formata minutos, datas e coordenadas', () => {
    expect(formatMinutes(45)).toBe('45 min');
    expect(formatMinutes(125)).toBe('2 h 05 min');
    expect(formatMinutes(120)).toBe('2 h');
    expect(formatDay('2099-01-10')).toBe('10/01/2099');
    expect(coordInput('-23,5505')).toBe('-23.5505');
    expect(coordInput('-23.1234567')).toBeUndefined();
    expect(coordInput('abc')).toBeUndefined();
  });

  it('mostra Rotas e Romaneios na operação conforme as capacidades', () => {
    const items = (perms: string[]) => filterNav(adminNav, (c) => perms.includes(c)).flatMap((g) => g.items.map((i) => i.label));
    expect(items(['roteirizacao.read', 'romaneios.read'])).toEqual(expect.arrayContaining(['Rotas', 'Romaneios']));
    expect(items(['romaneios.read'])).not.toContain('Rotas');
  });
});

describe('editor de rota (TL-14-02)', () => {
  it('move parada com o teclado, mantém o foco e salva a nova ordem com If-Match', async () => {
    signIn(['roteirizacao.read', 'roteirizacao.edit', 'roteirizacao.validate', 'roteirizacao.publish', 'roteirizacao.unpublish']);
    let saved: { stops: { id: string }[] } | undefined;
    let current = route();
    const fetch = mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/rotas/r1' && init.method === 'PUT') {
        saved = JSON.parse(String(init.body)) as { stops: { id: string }[] };
        current = route({ version: 4, stops: [stop(2, { ordinal: 1 }), stop(1, { ordinal: 2 })] });
        return json(current);
      }
      if (url.pathname === '/api/v1/admin/rotas/r1') return json(current);
      return undefined;
    });
    const user = userEvent.setup();
    renderAt('/admin/operacao/rotas/r1', '/admin/operacao/rotas/:id', <RouteEditorPage />);
    expect(await screen.findByRole('heading', { name: 'Rota de 10/01/2099' })).toBeInTheDocument();
    const list = screen.getByRole('list', { name: 'Sequência de paradas' });
    const down = within(list).getByRole('button', { name: /Descer parada 1/ });
    down.focus();
    await user.keyboard('{Enter}');
    const items = within(list).getAllByRole('listitem');
    expect(items[0]).toHaveTextContent('LFTRACK0002');
    expect(document.activeElement?.textContent).toMatch(/Subir/);
    expect(screen.getByRole('status')).toHaveTextContent('movida para a posição 2 de 2');
    // Publicar exige salvar antes.
    expect(screen.getByRole('button', { name: 'Publicar' })).toBeDisabled();
    await user.click(screen.getByRole('button', { name: 'Salvar rascunho' }));
    await waitFor(() => expect(saved).toBeDefined());
    expect(saved?.stops.map((s) => s.id)).toEqual(['st2', 'st1']);
    const put = fetch.mock.calls.find(([, init]) => init?.method === 'PUT');
    expect(header(put?.[1] ?? {}, 'If-Match')).toBe('"v3"');
    await waitFor(() => expect(screen.getByRole('button', { name: 'Publicar' })).toBeEnabled());
    expect(within(screen.getByRole('list', { name: 'Sequência de paradas' })).getAllByRole('listitem')[0]).toHaveTextContent('LFTRACK0002');
  });

  it('mostra as pendências da validação e o conflito de recurso na publicação', async () => {
    signIn(['roteirizacao.read', 'roteirizacao.edit', 'roteirizacao.validate', 'roteirizacao.publish']);
    mockFetch((url, init) => {
      if (url.pathname.endsWith('/validar'))
        return json({ valid: false, errors: [{ field: '/courierId', code: 'reservado', message: 'O entregador já está reservado em intervalo sobreposto.' }], estimatedMinutes: 75, peakKg: '3', peakCubicM: '0.02', peakVolumes: 2 });
      if (url.pathname.endsWith('/publicar')) return problem(409, 'RECURSO_RESERVADO', 'Recurso ou item já reservado em intervalo sobreposto.');
      if (url.pathname === '/api/v1/admin/rotas/r1' && (!init.method || init.method === 'GET')) return json(route());
      return undefined;
    });
    const user = userEvent.setup();
    renderAt('/admin/operacao/rotas/r1', '/admin/operacao/rotas/:id', <RouteEditorPage />);
    await user.click(await screen.findByRole('button', { name: 'Validar' }));
    expect(await screen.findByText(/O entregador já está reservado em intervalo sobreposto\. \(Recurso já reservado\)/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Publicar' }));
    const dialog = await screen.findByRole('dialog', { name: 'Publicar rota' });
    await user.click(within(dialog).getByRole('button', { name: 'Publicar e reservar' }));
    expect(await within(dialog).findByText(/já reservado/)).toBeInTheDocument();
  });

  it('rota publicada fica somente leitura e oferece criar romaneio', async () => {
    signIn(['roteirizacao.read', 'romaneios.create', 'romaneios.read']);
    mockFetch((url) => (url.pathname === '/api/v1/admin/rotas/r1' ? json(route({ status: 'published', publishedAt: ts })) : undefined));
    renderAt('/admin/operacao/rotas/r1', '/admin/operacao/rotas/:id', <RouteEditorPage />);
    expect(await screen.findByRole('button', { name: 'Criar romaneio' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Salvar rascunho' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Descer/ })).not.toBeInTheDocument();
  });
});

describe('proposta de rotas (TL-14-03)', () => {
  it('lista recusas e aplica as rotas escolhidas com If-Match', async () => {
    signIn(['roteirizacao.read-proposals', 'roteirizacao.edit']);
    const view: OptimizationView = {
      id: 'o1',
      version: 2,
      createdAt: ts,
      updatedAt: ts,
      branchId: 'b1',
      requestedAt: ts,
      policyVersion: 'm25-r1',
      engineVersion: 'pk08-insercao-v1',
      state: 'completed',
      date: '2099-01-10',
      durationMs: 120,
      routes: [
        {
          id: 'pr1',
          resource: { courierId: 'c1', vehicleId: 'vh1', startDepotId: 'd1', endDepotId: 'd1', window: win, breaks: [], returnTravelMinutes: null },
          stops: [{ id: 'st1', kind: 'delivery', targetId: 's1', volumeIds: [], window: win, coordinates: { lat: -23.56, lng: -46.65 }, travelMinutes: null, serviceMinutes: 5, eta: '2099-01-10T11:20:00Z' }],
          validation: { valid: true, errors: [], estimatedMinutes: 50, peakKg: '3', peakCubicM: '0.02', peakVolumes: 2 },
          applied: false,
        },
      ],
      unassigned: [{ stopId: 'st9', code: 'SEM_COORDENADA', detail: 'Parada sem coordenadas: a estimativa não é possível.' }],
    };
    const fetch = mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/roteirizacoes/o1/aplicar') return json([{ ...route(), id: 'r9', stopsCount: 1 }], 201);
      if (url.pathname === '/api/v1/admin/roteirizacoes/o1' && init.method !== 'POST') return json(view);
      return undefined;
    });
    const user = userEvent.setup();
    renderAt('/admin/operacao/roteirizacao/o1', '/admin/operacao/roteirizacao/:id', <OptimizationPage />);
    expect(await screen.findByText('Sem coordenadas')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Aplicar 1 rota(s) como rascunho' }));
    expect(await screen.findByText('Rascunhos criados.')).toBeInTheDocument();
    const call = fetch.mock.calls.find(([u]) => String(u).endsWith('/aplicar'));
    expect(header(call?.[1] ?? {}, 'If-Match')).toBe('"v2"');
    expect(JSON.parse(String(call?.[1]?.body))).toEqual({ proposalRouteIds: ['pr1'] });
    expect(header(call?.[1] ?? {}, 'Idempotency-Key')).toBeTruthy();
  });
});

describe('romaneios (TL-15-01, TL-15-02)', () => {
  it('fecha o romaneio em rascunho com confirmação', async () => {
    signIn(['romaneios.read', 'romaneios.close', 'romaneios.download']);
    let current = manifest();
    const fetch = mockFetch((url, init) => {
      if (url.pathname.endsWith('/fechar')) {
        current = manifest({ status: 'closed', version: 3, closedAt: ts, revisions: [{ revision: 1, closedAt: ts, supersededAt: null, fileReady: true, reason: null }] });
        return json(current);
      }
      if (url.pathname === '/api/v1/admin/romaneios/mf1' && init.method !== 'POST') return json(current);
      return undefined;
    });
    const user = userEvent.setup();
    renderAt('/admin/operacao/romaneios/mf1', '/admin/operacao/romaneios/:id', <ManifestDetailPage />);
    await user.click(await screen.findByRole('button', { name: 'Fechar e gerar PDF' }));
    const dialog = await screen.findByRole('dialog', { name: 'Fechar romaneio' });
    await user.click(within(dialog).getByRole('button', { name: 'Fechar e gerar PDF' }));
    expect(await screen.findByRole('button', { name: /Baixar PDF \(revisão 1\)/ })).toBeInTheDocument();
    const call = fetch.mock.calls.find(([u]) => String(u).endsWith('/fechar'));
    expect(header(call?.[1] ?? {}, 'If-Match')).toBe('"v2"');
  });

  it('encerramento avisa sobre volumes com o entregador e mostra a aba Retorno', async () => {
    signIn(['romaneios.read', 'romaneios.finish']);
    mockFetch((url) =>
      url.pathname === '/api/v1/admin/romaneios/mf1'
        ? json(
            manifest({
              status: 'executing',
              releasedAt: ts,
              remainingVolumeIds: ['v1'],
              volumes: [
                { id: 'v1', code: 'V000000000001', shipmentId: 's1', stopOrdinal: 1, state: 'with-courier', holderKind: 'courier' },
                { id: 'v2', code: 'V000000000002', shipmentId: 's1', stopOrdinal: 1, state: 'delivered', holderKind: 'recipient' },
              ],
            }),
          )
        : url.pathname.endsWith('/encerrar')
          ? problem(409, 'ESTADO_INVALIDO', '1 volume(s) ainda em posse do entregador (V000000000001).')
          : undefined,
    );
    const user = userEvent.setup();
    renderAt('/admin/operacao/romaneios/mf1', '/admin/operacao/romaneios/:id', <ManifestDetailPage />);
    await user.click(await screen.findByRole('tab', { name: /Retorno \(1 com o entregador\)/ }));
    expect(within(screen.getByRole('tabpanel')).getByText('V000000000001')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Encerrar romaneio' }));
    const dialog = await screen.findByRole('dialog', { name: 'Encerrar romaneio' });
    expect(within(dialog).getByText('1 volume(s) ainda com o entregador.')).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Encerrar' }));
    expect(await within(dialog).findByText(/ainda em posse do entregador/)).toBeInTheDocument();
  });

  it('seleciona romaneios fechados e envia o lote de impressão', async () => {
    signIn(['romaneios.read', 'romaneios.download-batch']);
    const listItem = { ...manifest({ status: 'closed', version: 5 }) };
    const fetch = mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/romaneios/impressao' && init.method === 'POST') return json({ id: 'j1', status: 'queued' }, 202);
      if (url.pathname === '/api/v1/admin/romaneios') return json(page([listItem, { ...manifest({ id: 'mf2', number: 'ROM-CTR-2099-000002' }) }]));
      if (url.pathname.startsWith('/api/v1/admin/processamentos/j1')) return json({ id: 'j1', version: 1, createdAt: ts, updatedAt: ts, kind: 'romaneios.impressao', status: 'running', progress: 0, total: 1, resultAvailable: false, items: page([]) });
      return undefined;
    });
    const user = userEvent.setup();
    renderAt('/admin/operacao/romaneios', '/admin/operacao/romaneios', <ManifestsPage />);
    const print = await screen.findByRole('button', { name: /Imprimir selecionados/ });
    expect(print).toBeDisabled();
    // Rascunho não é selecionável.
    expect(screen.queryByRole('checkbox', { name: /ROM-CTR-2099-000002/ })).not.toBeInTheDocument();
    await user.click(await screen.findByRole('checkbox', { name: /Selecionar ROM-CTR-2099-000001/ }));
    await user.click(screen.getByRole('button', { name: /Imprimir selecionados \(1\)/ }));
    expect(await screen.findByText('Gerando o PDF único do lote…')).toBeInTheDocument();
    const call = fetch.mock.calls.find(([u, init]) => String(u).endsWith('/romaneios/impressao') && init?.method === 'POST');
    const body = JSON.parse(String(call?.[1]?.body)) as { items: { id: string; version: number; action: string }[] };
    expect(body.items).toEqual([expect.objectContaining({ id: 'mf1', version: 5, action: 'imprimir' })]);
  });
});
