import type { Page, Route } from '@playwright/test';
import { basePermissions, mockBranchViews, type MockState } from './mock-api';
import { PK03_ADMIN_PERMS } from './mock-cadastros';

/**
 * PK-05 · camada de mocks do M07 (tabelas de preço, simulação e ajuste por encomenda) com dados fictícios. Registrada
 * DEPOIS de `mockCadastros`, tem precedência: responde `/auth/sessao` com as capacidades `tarifas.*` e as rotas do
 * M07; o resto segue por `route.fallback()`.
 */

export const PK05_ADMIN_PERMS = ['tarifas.read', 'tarifas.edit', 'tarifas.publish', 'tarifas.quote', 'tarifas.adjust'];

const T = '2026-11-30T12:00:00Z';
const V = (id: string, version = 1) => ({ id, version, createdAt: T, updatedAt: T });
const [CTR] = mockBranchViews.map((b) => b.id) as [string];
const EXP = 'b0000000-0000-4000-8000-000000000001';
export const SHIPMENT_ID = 'e5000000-0000-4000-8000-000000000001';

const bands = [
  { fromKg: '0', toKg: '10', base: '12.00', minimum: '12.00', allowanceKg: '2', ratePerKg: '2.00' },
  { fromKg: '10', toKg: '30', base: '30.00', minimum: '0', allowanceKg: '10', ratePerKg: '1.50' },
  { fromKg: '30', toKg: null, base: '55.00', minimum: '0', allowanceKg: '30', ratePerKg: '1.20' },
];
const extras = [
  { code: 'SEGURO', label: 'Seguro adicional', amount: '1.00' },
  { code: 'AGENDADA', label: 'Entrega agendada', amount: '5.00' },
];

function json(route: Route, status: number, body?: unknown) {
  return route.fulfill({ status, contentType: status >= 400 ? 'application/problem+json' : 'application/json', body: body === undefined ? '' : JSON.stringify(body) });
}
const problem = (status: number, code: string, detail: string, extra: Record<string, unknown> = {}) => ({ type: `https://logiflow.dev/problemas/${code.toLowerCase()}`, title: 'Erro', status, code, detail, traceId: '00-e2e', ...extra });
const page = <T>(items: T[]) => ({ items, page: 1, pageSize: 25, total: items.length });

export interface TarifasMock {
  tariffs: Record<string, unknown>[];
  adjustments: Record<string, unknown>[];
  calls: { method: string; path: string; headers: Record<string, string>; body?: unknown }[];
}

/** Cálculo simplificado do mock (mesmas regras do TE-07-01: faixa, franquia, mínimo e cubagem com fator 300). */
function quote(body: { volumes: { weightKg: string; lengthCm: string; widthCm: string; heightCm: string }[]; extraCodes?: string[] }) {
  const actual = body.volumes.reduce((s, v) => s + Number(v.weightKg), 0);
  const cubic = body.volumes.reduce((s, v) => s + (Number(v.lengthCm) * Number(v.widthCm) * Number(v.heightCm)) / 1_000_000, 0);
  const volumetric = Math.round(cubic * 300 * 1000) / 1000;
  const billable = Math.max(actual, volumetric);
  const index = bands.findIndex((b) => billable >= Number(b.fromKg) && (b.toKg === null || billable < Number(b.toKg)));
  const band = bands[index]!;
  const excess = Math.round(Math.max(0, billable - Number(band.allowanceKg)) * Number(band.ratePerKg) * 100) / 100;
  const parts: { kind: string; label: string; amount: string; code?: string }[] = [{ kind: 'base', label: 'Frete base', amount: band.base }];
  if (excess) parts.push({ kind: 'excess', label: 'Excedente', amount: excess.toFixed(2) });
  const freight = Number(band.base) + excess;
  if (freight < Number(band.minimum)) parts.push({ kind: 'minimum', label: 'Complemento ao mínimo', amount: (Number(band.minimum) - freight).toFixed(2) });
  for (const code of body.extraCodes ?? []) {
    const x = extras.find((e) => e.code === code);
    if (x) parts.push({ kind: 'extra', label: x.label, amount: x.amount, code });
  }
  const total = parts.reduce((s, p) => s + Math.round(Number(p.amount) * 100), 0) / 100;
  return {
    id: 'q0000000-0000-4000-8000-000000000001',
    tariffId: 'f0000000-0000-4000-8000-000000000001',
    parts,
    actualKg: String(actual),
    billableKg: String(billable),
    cubicM: cubic.toFixed(6),
    total: total.toFixed(2),
    expiresAt: '2099-01-01T12:15:00Z',
    volumetricKg: String(volumetric),
    tariff: { id: 'f0000000-0000-4000-8000-000000000001', name: 'Tabela geral Expresso', revision: 1, serviceCode: 'EXP', branchId: null, clientId: null, areaId: null, from: T, until: null, volumetricFactor: '300' },
    band: { index, ...band },
    availableExtras: extras,
  };
}

export async function mockTarifas(p: Page, state: MockState): Promise<TarifasMock> {
  const mock: TarifasMock = {
    tariffs: [
      {
        ...V('f0000000-0000-4000-8000-000000000001', 2),
        name: 'Tabela geral Expresso',
        serviceId: EXP,
        serviceCode: 'EXP',
        branchId: null,
        clientId: null,
        areaId: null,
        from: T,
        until: null,
        volumetricFactor: '300',
        bands,
        extras,
        status: 'published',
        revision: 1,
        situation: 'current',
        publishedAt: T,
        publishReason: 'Tabela inicial aprovada',
      },
    ],
    adjustments: [],
    calls: [],
  };
  await p.route('**/api/v1/**', async (route) => {
    const req = route.request();
    const url = new URL(req.url());
    const path = url.pathname.replace('/api/v1', '');
    const method = req.method();

    if (path === '/auth/sessao') {
      if (state.stage !== 'ready' || state.context?.portal === 'client') return route.fallback();
      return json(route, 200, {
        context: state.context,
        user: { id: 'a1', name: 'Ana Exemplo', email: 'ana@exemplo.test' },
        stage: 'ready',
        permissions: [...basePermissions.admin, ...PK03_ADMIN_PERMS, ...PK05_ADMIN_PERMS],
        mfaEnabled: false,
        sessions: [{ id: 's0000000-0000-4000-8000-000000000001', lastSeenAt: T, expiresAt: '2026-12-01T00:00:00Z', current: true }],
      });
    }
    const mine = path.startsWith('/admin/tarifas') || path === '/admin/cotacoes' || /^\/admin\/encomendas\/[^/]+\/(preco|ajustes-de-preco)$/.test(path);
    if (!mine) return route.fallback();
    const body = method === 'PUT' || method === 'POST' ? (req.postDataJSON() as Record<string, unknown>) : undefined;
    mock.calls.push({ method, path, headers: req.headers(), body });

    if (path === '/admin/tarifas' && method === 'GET') {
      const status = url.searchParams.get('status');
      return json(route, 200, page(status ? mock.tariffs.filter((t) => t.situation === status) : mock.tariffs));
    }
    const pub = /^\/admin\/tarifas\/([^/]+)\/publicar$/.exec(path);
    if (pub && method === 'POST') {
      const t = mock.tariffs.find((x) => x.id === pub[1]);
      if (!t) return json(route, 404, problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));
      Object.assign(t, { status: 'published', situation: 'scheduled', publishedAt: T, publishReason: body?.reason, version: Number(t.version) + 1 });
      // A versão anterior aberta na mesma chave é encerrada no início da nova.
      const prev = mock.tariffs.find((x) => x !== t && x.serviceId === t.serviceId && x.clientId === t.clientId && x.branchId === t.branchId && x.status === 'published' && !x.until);
      if (prev) prev.until = t.from;
      return json(route, 200, t);
    }
    const one = /^\/admin\/tarifas\/([^/]+)$/.exec(path);
    if (one && method === 'GET') {
      const t = mock.tariffs.find((x) => x.id === one[1]);
      return t ? json(route, 200, t) : json(route, 404, problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));
    }
    if (one && method === 'PUT' && body) {
      const existing = mock.tariffs.find((x) => x.id === one[1]);
      if (existing) {
        Object.assign(existing, body, { version: Number(existing.version) + 1 });
        return json(route, 200, existing);
      }
      const same = mock.tariffs.filter((x) => x.serviceId === body.serviceId && x.clientId === (body.clientId ?? null) && x.branchId === (body.branchId ?? null));
      const created = { branchId: null, clientId: null, areaId: null, until: null, ...body, ...V(one[1]!), serviceCode: 'EXP', status: 'draft', situation: 'draft', revision: same.length + 1, publishedAt: null, publishReason: null };
      mock.tariffs.unshift(created);
      return json(route, 201, created);
    }
    if (path === '/admin/cotacoes' && method === 'POST') {
      if (body?.branchId !== CTR) return json(route, 422, problem(422, 'TARIFA_AUSENTE', 'Não há tabela de preço vigente para este serviço.'));
      return json(route, 201, quote(body as Parameters<typeof quote>[0]));
    }
    if (path === `/admin/encomendas/${SHIPMENT_ID}/preco` && method === 'GET') {
      const total = 15 + mock.adjustments.reduce((s, a) => s + Number(a.amount), 0);
      return json(route, 200, {
        shipmentId: SHIPMENT_ID,
        shipmentVersion: 4 + mock.adjustments.length,
        invoiced: false,
        snapshot: { id: 'ps000000-0000-4000-8000-000000000001', shipmentId: SHIPMENT_ID, branchId: CTR, clientId: 'c1000000-0000-4000-8000-000000000001', serviceId: EXP, serviceCode: 'EXP', tariffId: 'f0000000-0000-4000-8000-000000000001', tariffRevision: 1, quoteId: null, parts: [{ kind: 'base', label: 'Frete base', amount: '15.00' }], actualKg: '3', billableKg: '3', cubicM: '0.006', total: '15.00', acceptedAt: T, explicitReason: null },
        adjustments: mock.adjustments,
        currentTotal: total.toFixed(2),
      });
    }
    if (path === `/admin/encomendas/${SHIPMENT_ID}/ajustes-de-preco` && method === 'POST') {
      const created = { ...V(`ad000000-0000-4000-8000-00000000000${mock.adjustments.length + 1}`), branchId: CTR, clientId: 'c1000000-0000-4000-8000-000000000001', shipmentId: SHIPMENT_ID, pickupId: null, sourceId: 'ps000000-0000-4000-8000-000000000001', kind: 'adjustment', amount: body?.delta, competence: '2026-11', status: 'pending', previousId: null, reason: body?.reason, createdBy: 'a1' };
      mock.adjustments.push(created);
      return json(route, 201, created);
    }
    return json(route, 404, problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));
  });
  return mock;
}
