import type { Page, Route } from '@playwright/test';
import { basePermissions, mockBranchViews, type MockState } from './mock-api';
import { PK03_ADMIN_PERMS } from './mock-cadastros';
import { PK04_ADMIN_PERMS } from './mock-operacao';

/**
 * PK-08 · camada de mocks de M14 (rotas e roteirização) e M15 (romaneios) com dados fictícios e estado em memória.
 * Registrada DEPOIS de `mockOperacao`, tem precedência: responde `/auth/sessao` com as capacidades do PK-08 (além das
 * de PK-03/PK-04) e as rotas de roteirização; o resto segue por `route.fallback()`.
 */

export const PK08_ADMIN_PERMS = [
  'roteirizacao.read',
  'roteirizacao.edit',
  'roteirizacao.validate',
  'roteirizacao.publish',
  'roteirizacao.unpublish',
  'roteirizacao.optimize',
  'roteirizacao.read-proposals',
  'romaneios.read',
  'romaneios.create',
  'romaneios.close',
  'romaneios.download',
  'romaneios.download-batch',
  'romaneios.reopen',
  'romaneios.finish',
];

const T = '2026-11-30T12:00:00Z';
const DATE = '2026-12-10';
const [CTR] = mockBranchViews.map((b) => b.id) as [string];
const COURIER = 'f0000000-0000-4000-8000-000000000001';
const VEHICLE = 'f1000000-0000-4000-8000-000000000001';
const DEPOT = 'd0000000-0000-4000-8000-000000000001';
export const ROUTE_DRAFT = 'r8000000-0000-4000-8000-000000000001';
export const ROUTE_PUBLISHED = 'r8000000-0000-4000-8000-000000000002';
export const OPTIMIZATION = 'o8000000-0000-4000-8000-000000000001';
export const MANIFEST_CLOSED = 'm8000000-0000-4000-8000-000000000001';
const PRINT_JOB = 'e8000000-0000-4000-8000-000000000001';
const win = { startAt: `${DATE}T11:00:00Z`, endAt: `${DATE}T21:00:00Z` };

type Rec = Record<string, unknown> & { id: string; version: number };
interface Stop {
  id: string;
  ordinal: number;
  kind: string;
  targetId: string;
  volumeIds: string[];
  window: typeof win;
  travelMinutes: number;
  serviceMinutes: number;
  eta: string;
  status: string;
  label: string;
  coordinates: null;
  kmEstimate: null;
  travelEstimated: boolean;
}
interface RouteRec extends Rec {
  status: string;
  stops: Stop[];
  manifestId: string | null;
}
interface ManifestRec extends Rec {
  status: string;
  number: string;
  currentRevision: number;
  revisions: { revision: number; closedAt: string; supersededAt: string | null; fileReady: boolean; reason: string | null }[];
}

const stop = (n: number, tracking: string, city: string): Stop => ({
  id: `5e800000-0000-4000-8000-00000000000${n}`,
  ordinal: n,
  kind: 'delivery',
  targetId: `e5800000-0000-4000-8000-00000000000${n}`,
  volumeIds: [`ae800000-0000-4000-8000-00000000000${n}`],
  window: win,
  travelMinutes: 20,
  serviceMinutes: 5,
  eta: `${DATE}T11:${String(20 * n).padStart(2, '0')}:00Z`,
  status: 'planned',
  label: `${tracking} · ${city}`,
  coordinates: null,
  kmEstimate: null,
  travelEstimated: false,
});

function route(id: string, status: string, stops: Stop[], manifestId: string | null = null): RouteRec {
  return {
    id,
    version: 1,
    createdAt: T,
    updatedAt: T,
    branchId: CTR,
    startDepotId: DEPOT,
    endDepotId: DEPOT,
    courierId: COURIER,
    vehicleId: VEHICLE,
    window: win,
    status,
    stopsCount: stops.length,
    volumeCount: stops.length,
    totalMinutes: 75,
    date: DATE,
    manifestId,
    breaks: [],
    returnTravelMinutes: 15,
    publishedAt: status === 'published' ? T : null,
    engineVersion: null,
    stops,
    returnTravelEstimated: false,
    returnKmEstimate: null,
    peakKg: '3',
    peakCubicM: '0.02',
    peakVolumes: stops.length,
    estimate: { travelFactor: '1.3', travelSpeedKmh: '30', engineVersion: 'pk08-insercao-v1' },
    statusReason: null,
  };
}

function manifest(id: string, routeRec: RouteRec, seq: number, status: string): ManifestRec {
  const closed = status !== 'draft';
  return {
    id,
    version: 1,
    createdAt: T,
    updatedAt: T,
    branchId: CTR,
    routeId: routeRec.id,
    number: `ROM-CTR-2026-${String(seq).padStart(6, '0')}`,
    currentRevision: 1,
    status,
    closedAt: closed ? T : null,
    finishedAt: null,
    courierId: COURIER,
    vehicleId: VEHICLE,
    stopsCount: routeRec.stops.length,
    volumeCount: routeRec.stops.length,
    date: DATE,
    stops: routeRec.stops.map((s) => ({ ordinal: s.ordinal, kind: s.kind, targetId: s.targetId, status: s.status, window: s.window, volumeIds: s.volumeIds, stopId: s.id, label: s.label, eta: s.eta })),
    revisions: closed ? [{ revision: 1, closedAt: T, supersededAt: null, fileReady: true, reason: null }] : [],
    remainingVolumeIds: [],
    volumes: routeRec.stops.map((s, i) => ({ id: s.volumeIds[0], code: `VR8K2M9QW4X${i + 1}`, shipmentId: s.targetId, stopOrdinal: s.ordinal, state: 'at-depot', holderKind: 'depot' })),
    totals: { kg: '3', cubicM: '0.02', volumes: routeRec.stops.length, stops: routeRec.stops.length },
    releasedAt: null,
    cancelReason: null,
    outcome: null,
  };
}

export interface RoteirizacaoMock {
  routes: RouteRec[];
  manifests: ManifestRec[];
  optimization: Rec & { routes: (Rec & { applied: boolean })[] };
  calls: { method: string; path: string; headers: Record<string, string>; body?: unknown }[];
}

function seed(): RoteirizacaoMock {
  const published = route(ROUTE_PUBLISHED, 'published', [stop(3, 'LF5Q2W8E4R6T', 'Osasco')], MANIFEST_CLOSED);
  return {
    routes: [route(ROUTE_DRAFT, 'draft', [stop(1, 'LF7K2M9QW4XA', 'São Paulo'), stop(2, 'LF3N8P5RT6YC', 'Guarulhos')]), published],
    manifests: [manifest(MANIFEST_CLOSED, published, 1, 'closed')],
    optimization: {
      id: OPTIMIZATION,
      version: 2,
      createdAt: T,
      updatedAt: T,
      branchId: CTR,
      requestedAt: T,
      policyVersion: 'm25-r1',
      engineVersion: 'pk08-insercao-v1',
      state: 'completed',
      date: DATE,
      durationMs: 120,
      routes: [
        {
          id: 'p8000000-0000-4000-8000-000000000001',
          version: 1,
          resource: { courierId: COURIER, vehicleId: VEHICLE, startDepotId: DEPOT, endDepotId: DEPOT, window: win, breaks: [], returnTravelMinutes: null },
          stops: [{ id: 's8000000-0000-4000-8000-000000000009', kind: 'delivery', targetId: 'e5800000-0000-4000-8000-000000000009', volumeIds: [], window: win, coordinates: { lat: -23.56, lng: -46.65 }, travelMinutes: null, serviceMinutes: 5, eta: `${DATE}T11:20:00Z` }],
          validation: { valid: true, errors: [], estimatedMinutes: 50, peakKg: '3', peakCubicM: '0.02', peakVolumes: 1 },
          applied: false,
        },
      ],
      unassigned: [{ stopId: 's8000000-0000-4000-8000-000000000010', code: 'SEM_COORDENADA', detail: 'Parada sem coordenadas: a estimativa não é possível.' }],
    },
    calls: [],
  };
}

function json(route: Route, status: number, body?: unknown) {
  return route.fulfill({ status, contentType: status >= 400 ? 'application/problem+json' : 'application/json', body: body === undefined ? '' : JSON.stringify(body) });
}
const problem = (status: number, code: string, detail: string) => ({ type: `https://logiflow.dev/problemas/${code.toLowerCase()}`, title: 'Erro', status, code, detail, traceId: '00-e2e' });
const page = <T>(items: T[]) => ({ items, page: 1, pageSize: 25, total: items.length });
const notFound = (route: Route) => json(route, 404, problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));

export async function mockRoteirizacao(p: Page, state: MockState): Promise<RoteirizacaoMock> {
  const mock = seed();
  const stale = (headers: Record<string, string>, rec: Rec) => headers['if-match'] !== `"v${rec.version}"`;
  const bump = (rec: Rec) => {
    rec.version += 1;
    rec.updatedAt = new Date().toISOString();
  };
  let manifestSeq = 1;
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
        permissions: [...basePermissions.admin, ...PK03_ADMIN_PERMS, ...PK04_ADMIN_PERMS, ...PK08_ADMIN_PERMS],
        mfaEnabled: false,
        sessions: [{ id: 's0000000-0000-4000-8000-000000000001', lastSeenAt: T, expiresAt: '2026-12-01T00:00:00Z', current: true }],
      });
    }
    const mine = /^\/admin\/(rotas|roteirizacoes|romaneios)(\/|$)/.test(path) || path.startsWith(`/admin/processamentos/${PRINT_JOB}`);
    if (!mine) return route.fallback();
    const body = ['POST', 'PUT'].includes(method) ? ((req.postDataJSON() as Record<string, unknown> | null) ?? undefined) : undefined;
    const headers = req.headers();
    mock.calls.push({ method, path, headers, body });

    // ================================================================== rotas (EP-14-01 a EP-14-06, EP-14-10)
    if (path === '/admin/rotas' && method === 'GET') {
      const status = url.searchParams.get('status');
      return json(route, 200, page(mock.routes.filter((r) => !status || r.status === status)));
    }
    const r = /^\/admin\/rotas\/([^/]+)(?:\/([a-z]+))?$/.exec(path);
    if (r) {
      const rec = mock.routes.find((x) => x.id === r[1]);
      if (!rec) return notFound(route);
      const cmd = r[2];
      if (!cmd && method === 'GET') return json(route, 200, rec);
      if (cmd === 'validar') return json(route, 200, { valid: true, errors: [], estimatedMinutes: rec.totalMinutes, peakKg: rec.peakKg, peakCubicM: rec.peakCubicM, peakVolumes: rec.peakVolumes });
      if (!headers['if-match']) return json(route, 428, problem(428, 'PRECONDICAO_OBRIGATORIA', 'Informe If-Match.'));
      if (stale(headers, rec)) return json(route, 412, problem(412, 'VERSAO_DESATUALIZADA', 'O registro mudou desde a leitura.'));
      if (!cmd && method === 'PUT') {
        if (rec.status !== 'draft') return json(route, 409, problem(409, 'ESTADO_INVALIDO', 'Só rascunhos podem ser alterados.'));
        const ids = ((body?.stops as { id: string }[] | undefined) ?? []).map((s) => s.id);
        rec.stops = ids.map((id, i) => ({ ...(rec.stops.find((s) => s.id === id) as Stop), ordinal: i + 1 }));
        rec.stopsCount = rec.stops.length;
        bump(rec);
        return json(route, 200, rec);
      }
      const next: Record<string, string> = { publicar: 'published', despublicar: 'draft', arquivar: 'canceled' };
      if (cmd && next[cmd]) {
        rec.status = next[cmd];
        rec.publishedAt = rec.status === 'published' ? new Date().toISOString() : null;
        rec.statusReason = (body?.reason as string | undefined) ?? null;
        bump(rec);
        return json(route, 200, rec);
      }
      return route.fallback();
    }

    // ================================================================== roteirização (EP-14-07 a EP-14-09)
    if (path === '/admin/roteirizacoes' && method === 'POST') return json(route, 202, { id: OPTIMIZATION, status: 'queued' });
    if (path === `/admin/roteirizacoes/${OPTIMIZATION}` && method === 'GET') return json(route, 200, mock.optimization);
    if (path === `/admin/roteirizacoes/${OPTIMIZATION}/aplicar` && method === 'POST') {
      if (stale(headers, mock.optimization)) return json(route, 412, problem(412, 'VERSAO_DESATUALIZADA', 'A proposta mudou desde a leitura.'));
      const ids = (body?.proposalRouteIds as string[] | undefined) ?? [];
      const created = mock.optimization.routes
        .filter((x) => ids.includes(x.id))
        .map((x, i) => {
          x.applied = true;
          const draft = route2(`r8000000-0000-4000-8000-00000000010${i}`);
          mock.routes.push(draft);
          return draft;
        });
      bump(mock.optimization);
      return json(route, 201, created);
    }

    // ================================================================== romaneios (EP-15-01 a EP-15-08)
    if (path === '/admin/romaneios' && method === 'GET') {
      const status = url.searchParams.get('status');
      return json(route, 200, page(mock.manifests.filter((m) => !status || m.status === status)));
    }
    if (path === '/admin/romaneios' && method === 'POST') {
      const rec = mock.routes.find((x) => x.id === body?.routeId);
      if (!rec || rec.status !== 'published') return json(route, 409, problem(409, 'ESTADO_INVALIDO', 'A rota precisa estar publicada.'));
      manifestSeq += 1;
      const m = manifest(`m8000000-0000-4000-8000-00000000000${manifestSeq}`, rec, manifestSeq, 'draft');
      mock.manifests.unshift(m);
      rec.manifestId = m.id;
      return json(route, 201, m);
    }
    if (path === '/admin/romaneios/impressao' && method === 'POST') return json(route, 202, { id: PRINT_JOB, status: 'queued' });
    const m = /^\/admin\/romaneios\/([^/]+)(?:\/([a-z]+))?$/.exec(path);
    if (m) {
      const rec = mock.manifests.find((x) => x.id === m[1]);
      if (!rec) return notFound(route);
      const cmd = m[2];
      if (!cmd && method === 'GET') return json(route, 200, rec);
      if (cmd === 'arquivo') {
        return route.fulfill({ status: 200, contentType: 'application/pdf', headers: { 'Content-Disposition': `attachment; filename="romaneio-${rec.number}-r${rec.currentRevision}.pdf"` }, body: '%PDF-1.4\n% romaneio ficticio\n' });
      }
      if (stale(headers, rec)) return json(route, 412, problem(412, 'VERSAO_DESATUALIZADA', 'O registro mudou desde a leitura.'));
      if (cmd === 'fechar') {
        rec.status = 'closed';
        rec.closedAt = new Date().toISOString();
        rec.revisions = [{ revision: rec.currentRevision, closedAt: String(rec.closedAt), supersededAt: null, fileReady: true, reason: null }, ...rec.revisions];
        bump(rec);
        return json(route, 200, rec);
      }
      if (cmd === 'reabrir') {
        rec.status = 'draft';
        rec.revisions = rec.revisions.map((x) => (x.supersededAt ? x : { ...x, supersededAt: new Date().toISOString(), reason: String(body?.reason ?? '') }));
        rec.currentRevision += 1;
        bump(rec);
        return json(route, 200, rec);
      }
      return route.fallback();
    }

    // ================================================================== processamento do lote de impressão
    if (path === `/admin/processamentos/${PRINT_JOB}`) {
      return json(route, 200, {
        id: PRINT_JOB,
        version: 2,
        createdAt: T,
        updatedAt: T,
        kind: 'romaneios.impressao',
        status: 'completed',
        progress: 1,
        total: 1,
        resultAvailable: true,
        expiresAt: '2026-12-30T12:00:00Z',
        items: page([{ itemKey: '1', status: 'completed' }]),
      });
    }
    if (path === `/admin/processamentos/${PRINT_JOB}/resultado`) {
      return route.fulfill({ status: 200, contentType: 'application/pdf', headers: { 'Content-Disposition': 'attachment; filename="romaneios-lote.pdf"' }, body: '%PDF-1.4\n% lote ficticio\n' });
    }
    return route.fallback();
  });

  function route2(id: string): RouteRec {
    return route(id, 'draft', [stop(9, 'LF9Z1X3C5V7B', 'São Paulo')]);
  }
  return mock;
}
