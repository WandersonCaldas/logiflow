import type { Page, Route } from '@playwright/test';
import { basePermissions, mockBranchViews, type MockState } from './mock-api';
import { PK03_ADMIN_PERMS, PK03_CLIENT_PERMS } from './mock-cadastros';

/**
 * PK-11 · camada de mocks do M20 (prazos, painéis, relatórios e exportações) com dados fictícios e estado em memória.
 * Registrada depois de `mockApi`/`mockCadastros`, tem precedência: responde `/auth/sessao` com as capacidades do PK-11
 * e as rotas de indicadores; o resto segue por `route.fallback()`.
 */

export const PK11_ADMIN_PERMS = [
  'indicadores.read-sla',
  'indicadores.pause',
  'indicadores.read-dashboard',
  'indicadores.read-report',
  'indicadores.export',
  'coletas.read',
  'entregas.read',
  'custodia.read',
];
export const PK11_CLIENT_PERMS = ['indicadores.read-client-dashboard', 'indicadores.read-client-report', 'indicadores.export-client', 'coletas.read-client', 'encomendas.read-client'];

const T = '2026-11-30T12:00:00Z';
const [CTR] = mockBranchViews.map((b) => b.id) as [string];
const CLIENT = 'c1000000-0000-4000-8000-000000000001';
export const CLOCK = '5c000000-0000-4000-8000-000000000001';
const JOB = 'j0000000-0000-4000-8000-0000000000f1';

const page = <X>(items: X[]) => ({ items, page: 1, pageSize: 25, total: items.length });
function json(route: Route, status: number, body?: unknown) {
  return route.fulfill({ status, contentType: status >= 400 ? 'application/problem+json' : 'application/json', body: body === undefined ? '' : JSON.stringify(body) });
}
const problem = (status: number, code: string, detail: string) => ({ type: `https://logiflow.dev/problemas/${code.toLowerCase()}`, title: 'Erro', status, code, detail, traceId: '00-e2e' });

export interface IndicadoresMock {
  calls: { method: string; path: string; headers: Record<string, string>; body?: Record<string, unknown> }[];
}

export async function mockIndicadores(p: Page, state: MockState): Promise<IndicadoresMock> {
  const mock: IndicadoresMock = { calls: [] };
  const clock = {
    id: CLOCK,
    version: 3,
    createdAt: T,
    updatedAt: T,
    branchId: CTR,
    clientId: CLIENT,
    shipmentId: '59000000-0000-4000-8000-000000000001',
    pickupId: null,
    policyId: 'p0000000-0000-4000-8000-000000000001',
    startsAt: T,
    originalDueAt: '2026-11-30T20:00:00Z',
    effectiveDueAt: '2026-11-30T20:00:00Z',
    completedAt: null,
    timezone: 'America/Sao_Paulo',
    status: 'overdue',
    pauseReason: null as string | null,
    remainingMinutes: -35,
    kind: 'delivery',
    code: 'LF9K2M9QW4XA',
    serviceId: 's0000000-0000-4000-8000-000000000001',
    pausedAt: null as string | null,
    pauseReasonCode: null as string | null,
    pausedMinutes: 0,
    pauseMinutes: null as number | null,
    canceledAt: null,
  };
  const exports: Record<string, unknown>[] = [];
  const range = { from: '2026-11-01', to: '2026-12-01' };
  const metric = (key: string, label: string, value: number | null, extra: Record<string, unknown> = {}) => ({ key, label, value, unit: 'count', detailUrl: `/admin/indicadores/relatorios?type=sla&status=${key}`, ...extra });

  await p.route('**/api/v1/**', async (route) => {
    const req = route.request();
    const url = new URL(req.url());
    const path = url.pathname.replace('/api/v1', '');
    const method = req.method();

    if (path === '/auth/sessao') {
      if (state.stage !== 'ready') return route.fallback();
      const client = state.context?.portal === 'client';
      return json(route, 200, {
        context: state.context,
        user: { id: 'a1', name: 'Ana Exemplo', email: 'ana@exemplo.test' },
        stage: 'ready',
        permissions: client ? [...basePermissions.client, ...PK03_CLIENT_PERMS, ...PK11_CLIENT_PERMS] : [...basePermissions.admin, ...PK03_ADMIN_PERMS, ...PK11_ADMIN_PERMS],
        mfaEnabled: false,
        sessions: [{ id: 's0000000-0000-4000-8000-000000000001', lastSeenAt: T, expiresAt: '2026-12-01T00:00:00Z', current: true }],
      });
    }
    const mine =
      /^\/(admin|cliente)\/(painel|relatorios)(\/|$)/.test(path) ||
      /^\/admin\/sla(\/|$)/.test(path) ||
      (path === '/admin/motivos' && url.searchParams.get('category') === 'sla') ||
      (path === '/cliente/processamentos' && url.searchParams.get('kind') === 'indicadores.exportacao');
    if (!mine) return route.fallback();
    const body = method === 'POST' ? ((req.postDataJSON() as Record<string, unknown> | null) ?? undefined) : undefined;
    const headers = req.headers();
    mock.calls.push({ method, path, headers, body });

    if (path === '/admin/painel')
      return json(route, 200, {
        updatedAt: T,
        ...range,
        metrics: [
          metric('onTimeOriginal', 'Entregas no prazo (prazo original)', null, { unit: 'ratio', numerator: 0, denominator: 0 }),
          metric('slaOverdue', 'Prazos atrasados em aberto', clock.status === 'overdue' ? 1 : 0),
          metric('slaPaused', 'Prazos pausados', clock.status === 'paused' ? 1 : 0),
          { key: 'pickups', label: 'Coletas no período', value: 12, unit: 'count', detailUrl: '/admin/indicadores/relatorios?type=pickups' },
        ],
        pending: [{ kind: 'sla-overdue', count: clock.status === 'overdue' ? 1 : 0, url: '/admin/indicadores/sla?status=overdue' }],
        recent: [{ id: 'e0000000-0000-4000-8000-000000000001', sequence: 3, eventType: 'delivery.failed', occurredAt: T, recordedAt: T, summary: 'Tentativa sem sucesso: destinatário ausente.' }],
      });
    if (path === '/cliente/painel')
      return json(route, 200, {
        updatedAt: T,
        ...range,
        metrics: [
          { key: 'requests', label: 'Pedidos no período', value: 8, unit: 'count', detailUrl: '/cliente/encomendas' },
          { key: 'delivered', label: 'Entregues no período', value: 5, unit: 'count', detailUrl: '/cliente/relatorios?type=deliveries&status=delivered' },
          { key: 'onTime', label: 'Entregues no prazo', value: 0.8, numerator: 4, denominator: 5, unit: 'ratio', detailUrl: '/cliente/relatorios?type=sla&status=completed' },
        ],
        pending: [{ kind: 'actions-required', count: 1, url: '/cliente/ocorrencias?needsAction=true' }],
        recent: [{ eventType: 'shipment.in-operation', occurredAt: T, municipality: 'São Paulo', label: 'Em rota de entrega' }],
      });

    if (path === '/admin/sla' && method === 'GET') return json(route, 200, page([clock]));
    if (path === '/admin/motivos')
      return json(route, 200, page([{ id: 'r0000000-0000-4000-8000-0000000000s1', version: 1, createdAt: T, updatedAt: T, code: 'AGUARDA-CLIENTE', revision: 1, category: 'sla', severity: 1, label: 'Aguardando retorno do cliente', publicLabel: 'Aguardando seu retorno', requiresEvidence: false, blocksProgress: true, active: true }]));
    const action = path.match(/^\/admin\/sla\/[^/]+\/(pausar|retomar)$/)?.[1];
    if (action && method === 'POST') {
      if (headers['if-match'] !== `"v${clock.version}"`) return json(route, 412, { ...problem(412, 'VERSAO_DESATUALIZADA', 'Alguém alterou o registro.'), currentVersion: clock.version });
      if (action === 'pausar') {
        if (clock.status === 'paused') return json(route, 409, problem(409, 'ESTADO_INVALIDO', 'O prazo já está pausado.'));
        Object.assign(clock, { status: 'paused', pauseReason: 'Aguardando retorno do cliente', pauseReasonCode: String(body?.reasonCode), pausedAt: T, pauseMinutes: 0 });
      } else {
        Object.assign(clock, { status: 'active', pauseReason: null, pauseReasonCode: null, pausedAt: null, pauseMinutes: null, pausedMinutes: 60, effectiveDueAt: '2026-11-30T21:00:00Z', remainingMinutes: 25 });
      }
      clock.version += 1;
      return json(route, 200, clock);
    }

    const report = path.match(/^\/(admin|cliente)\/relatorios\/([^/]+)(\/exportacoes)?$/);
    if (report) {
      const [, portal, type, exp] = report;
      if (exp && method === 'POST') {
        const job = { id: JOB, version: 1, createdAt: T, updatedAt: T, kind: 'indicadores.exportacao', status: 'completed', progress: 1, total: 1, expiresAt: '2026-12-07T12:00:00Z', resultAvailable: true };
        exports.unshift(job);
        return json(route, 202, { id: JOB, status: 'queued' });
      }
      const client = portal === 'cliente';
      if (type === 'pickups')
        return json(route, 200, page([
          { type, id: 'p1000000-0000-4000-8000-000000000001', ref: 'COL-9001', windowStart: T, windowEnd: '2026-11-30T18:00:00Z', status: 'collected', volumes: 3, municipality: 'São Paulo', ...(client ? {} : { branchId: CTR, clientId: CLIENT }) },
          { type, id: 'p1000000-0000-4000-8000-000000000002', ref: 'COL-9002', windowStart: T, windowEnd: '2026-11-30T18:00:00Z', status: 'requested', volumes: 1, municipality: 'Guarulhos', ...(client ? {} : { branchId: CTR, clientId: CLIENT }) },
        ]));
      if (type === 'sla')
        return json(route, 200, page([{ type, id: clock.shipmentId, ref: 'PED-9001', kind: 'delivery', startsAt: T, originalDueAt: clock.originalDueAt, effectiveDueAt: clock.effectiveDueAt, status: 'completed', completedAt: '2026-11-30T19:00:00Z', onTimeOriginal: true, onTimeEffective: true, ...(client ? {} : { branchId: CTR, clientId: CLIENT }) }]));
      return json(route, 200, page([]));
    }
    if (path === '/cliente/processamentos') return json(route, 200, page(exports));
    return json(route, 404, problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));
  });
  return mock;
}
