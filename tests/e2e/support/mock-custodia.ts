import type { Page, Route } from '@playwright/test';
import { basePermissions, mockBranchViews, type MockState } from './mock-api';
import { PK03_ADMIN_PERMS } from './mock-cadastros';
import { PK04_ADMIN_PERMS } from './mock-operacao';
import { MANIFEST_CLOSED, PK08_ADMIN_PERMS } from './mock-roteirizacao';

/**
 * PK-07 · camada de mocks de M12 (custódia, conciliação, compensação) e M13 (expedição e transferências) com dados
 * fictícios e estado em memória. Registrada DEPOIS de `mockRoteirizacao`, tem precedência: responde `/auth/sessao`
 * com as capacidades do PK-07 (além das de PK-03/PK-04/PK-08), a resolução de códigos dos volumes fictícios e as rotas
 * de custódia, expedição e transferência; o resto segue por `route.fallback()`.
 */

export const PK07_ADMIN_PERMS = [
  'custodia.read',
  'custodia.receive',
  'custodia.batch',
  'custodia.reconcile',
  'custodia.resolve',
  'custodia.reverse',
  'expedicao.read',
  'expedicao.open',
  'expedicao.check',
  'expedicao.release',
  'expedicao.batch',
  'expedicao.cancel',
  'expedicao.read-transfer',
  'expedicao.create-transfer',
  'expedicao.ship-transfer',
  'expedicao.receive-transfer',
  'expedicao.cancel-transfer',
  'expedicao.download-transfer',
];

const T = '2026-12-05T12:00:00Z';
const [CTR, ZN] = mockBranchViews.map((b) => b.id) as [string, string];
const DEPOT_CTR = 'd0000000-0000-4000-8000-000000000001';
const DEPOT_ZN = 'd0000000-0000-4000-8000-000000000002';
const COURIER = 'f0000000-0000-4000-8000-000000000001';
const VEHICLE = 'f1000000-0000-4000-8000-000000000001';
export const VOLUME_A = 'a7000000-0000-4000-8000-000000000001';
export const RECONCILIATION = 'c7000000-0000-4000-8000-000000000001';
export const TRANSFER = 't7000000-0000-4000-8000-000000000001';
const DISPATCH = 'e7000000-0000-4000-8000-000000000001';

type Rec = Record<string, unknown> & { id: string; version: number };
interface Vol extends Rec {
  code: string;
  state: string;
  holder: Record<string, unknown>;
  blocked: boolean;
}
interface Item {
  volumeId: string;
  code: string;
  status: string;
  receivedAt?: string | null;
  resolution?: string | null;
}
interface DispatchRec extends Rec {
  status: string;
  items: Item[];
  discrepancies: unknown[];
  checked: number;
}
interface TransferRec extends Rec {
  status: string;
  items: Item[];
  discrepancies: unknown[];
  sent: number;
  received: number;
  fileReady: boolean;
}

const base = (id: string) => ({ id, version: 1, createdAt: T, updatedAt: T });

function vol(n: number, code: string, over: Partial<Vol> = {}): Vol {
  return {
    ...base(`a7000000-0000-4000-8000-00000000000${n}`),
    branchId: CTR,
    clientId: 'c3000000-0000-4000-8000-000000000001',
    shipmentId: `57000000-0000-4000-8000-00000000000${n}`,
    ordinal: 1,
    code,
    weightKg: '1.5',
    lengthCm: '30',
    widthCm: '20',
    heightCm: '10',
    state: 'at-depot',
    holder: { kind: 'depot', id: DEPOT_CTR, branchId: CTR, locationLabel: 'Box 3' },
    lastMovementAt: T,
    blocked: false,
    depotId: DEPOT_CTR,
    sortingLabel: 'Box 3',
    blockReason: null,
    shipmentTrackingCode: `LF7TRK00000${n}`,
    ...over,
  };
}

export interface CustodiaMock {
  volumes: Vol[];
  dispatches: DispatchRec[];
  transfers: TransferRec[];
  calls: { method: string; path: string; headers: Record<string, string>; body?: unknown }[];
}

function seed(): CustodiaMock {
  const transferItems: Item[] = [
    { volumeId: 'a7000000-0000-4000-8000-000000000003', code: 'VT7K2M9QW4X1', status: 'planned' },
    { volumeId: 'a7000000-0000-4000-8000-000000000004', code: 'VT7K2M9QW4X2', status: 'planned' },
  ];
  return {
    volumes: [
      vol(1, 'VC7K2M9QW4X1'),
      vol(2, 'VC7K2M9QW4X2', { blocked: true, blockReason: 'damaged', holder: { kind: 'depot', id: DEPOT_CTR, branchId: CTR } }),
      vol(5, 'VC7K2M9QW4X5', { state: 'no-custody', holder: { kind: 'none' }, depotId: null, sortingLabel: null }),
    ],
    dispatches: [],
    transfers: [
      {
        ...base(TRANSFER),
        fromBranchId: CTR,
        toBranchId: ZN,
        fromDepotId: DEPOT_CTR,
        toDepotId: DEPOT_ZN,
        status: 'prepared',
        sentAt: null,
        closedAt: null,
        number: 'TRF-CTR-2026-000001',
        expected: 2,
        sent: 0,
        received: 0,
        responsibleId: 'u0000000-0000-4000-8000-000000000001',
        reason: null,
        items: transferItems,
        fileReady: false,
        discrepancies: [],
      },
    ],
    calls: [],
  };
}

const reconciliation = {
  ...base(RECONCILIATION),
  version: 2,
  branchId: CTR,
  depotId: DEPOT_CTR,
  status: 'open',
  occurredAt: T,
  actorId: 'm0000000-0000-4000-8000-000000000001',
  reason: null,
  items: [
    { id: 'i7000000-0000-4000-8000-000000000001', volumeId: 'a7000000-0000-4000-8000-000000000001', scannedCode: 'VC7K2M9QW4X1', result: 'ok' },
    { id: 'i7000000-0000-4000-8000-000000000002', volumeId: 'a7000000-0000-4000-8000-000000000002', scannedCode: null, result: 'missing' },
    { id: 'i7000000-0000-4000-8000-000000000003', volumeId: null, scannedCode: 'VZ9X8C7V6B5N', result: 'unexpected' },
  ],
  unknownCount: 1,
};

const movements = [
  { id: 'b7000000-0000-4000-8000-000000000002', volumeId: VOLUME_A, fromHolder: { kind: 'depot', id: DEPOT_CTR }, toHolder: { kind: 'depot', id: DEPOT_CTR, locationLabel: 'Box 3' }, action: 'depot-sort', occurredAt: T, recordedAt: T, actorId: null, sequence: 2, sourceType: 'custody-sort', reversed: false },
  { id: 'b7000000-0000-4000-8000-000000000001', volumeId: VOLUME_A, fromHolder: { kind: 'none' }, toHolder: { kind: 'depot', id: DEPOT_CTR }, action: 'depot-receive', occurredAt: '2026-12-05T10:00:00Z', recordedAt: '2026-12-05T10:00:00Z', actorId: null, sequence: 1, sourceType: 'custody-receive', reversed: false },
];

function json(route: Route, status: number, body?: unknown) {
  return route.fulfill({ status, contentType: status >= 400 ? 'application/problem+json' : 'application/json', body: body === undefined ? '' : JSON.stringify(body) });
}
const problem = (status: number, code: string, detail: string) => ({ type: `https://logiflow.dev/problemas/${code.toLowerCase()}`, title: 'Erro', status, code, detail, traceId: '00-e2e' });
const page = <T>(items: T[]) => ({ items, page: 1, pageSize: 25, total: items.length });
const notFound = (route: Route) => json(route, 404, problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));

export async function mockCustodia(p: Page, state: MockState): Promise<CustodiaMock> {
  const mock = seed();
  const stale = (headers: Record<string, string>, rec: { version: number }) => headers['if-match'] !== `"v${rec.version}"`;
  const bump = (rec: Rec) => {
    rec.version += 1;
    rec.updatedAt = new Date().toISOString();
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
        permissions: [...basePermissions.admin, ...PK03_ADMIN_PERMS, ...PK04_ADMIN_PERMS, ...PK08_ADMIN_PERMS, ...PK07_ADMIN_PERMS],
        mfaEnabled: false,
        sessions: [{ id: 's0000000-0000-4000-8000-000000000001', lastSeenAt: T, expiresAt: '2026-12-31T00:00:00Z', current: true }],
      });
    }
    const scan = /^\/admin\/volumes\/por-codigo\/([^/]+)$/.exec(path);
    if (scan) {
      const v = mock.volumes.find((x) => x.code === decodeURIComponent(scan[1] ?? '').toUpperCase());
      return v ? json(route, 200, v) : route.fallback();
    }
    if (!/^\/admin\/(custodia|expedicoes|transferencias)(\/|$)/.test(path)) return route.fallback();
    const body = method === 'POST' ? ((req.postDataJSON() as Record<string, unknown> | null) ?? undefined) : undefined;
    const headers = req.headers();
    mock.calls.push({ method, path, headers, body });

    // ================================================================== custódia (EP-12-01 a EP-12-09)
    if (path === '/admin/custodia/volumes' && method === 'GET') {
      const blocked = url.searchParams.get('blocked');
      const list = mock.volumes.filter((v) => v.state !== 'no-custody' && (!blocked || String(v.blocked) === blocked));
      return json(route, 200, page(list));
    }
    if (path === '/admin/custodia/volumes/contadores') {
      return json(route, 200, { states: { 'at-depot': mock.volumes.filter((v) => v.state === 'at-depot').length, 'with-courier': 0, 'in-transfer': 0 }, blocked: mock.volumes.filter((v) => v.blocked).length });
    }
    const v = /^\/admin\/custodia\/volumes\/([^/]+)(?:\/([a-z]+))?$/.exec(path);
    if (v) {
      const rec = mock.volumes.find((x) => x.id === v[1]);
      if (!rec) return notFound(route);
      const cmd = v[2];
      if (!cmd) return json(route, 200, rec);
      if (cmd === 'movimentos') return json(route, 200, page(rec.id === VOLUME_A ? movements : []));
      if (stale(headers, rec)) return json(route, 412, problem(412, 'VERSAO_DESATUALIZADA', 'O registro mudou desde a leitura.'));
      if (cmd === 'receber') {
        Object.assign(rec, { state: 'at-depot', holder: { kind: 'depot', id: body?.depotId, branchId: CTR }, depotId: body?.depotId, blocked: body?.condition === 'damaged' });
        bump(rec);
        return json(route, 201, { ...movements[1], id: 'b7000000-0000-4000-8000-000000000009', volumeId: rec.id });
      }
      return route.fallback();
    }
    if (path === '/admin/custodia/conciliacoes' && method === 'GET') return json(route, 200, page([reconciliation]));
    if (path === `/admin/custodia/conciliacoes/${RECONCILIATION}` && method === 'GET') return json(route, 200, reconciliation);
    if (path === `/admin/custodia/conciliacoes/${RECONCILIATION}/resolver`) {
      if (stale(headers, reconciliation)) return json(route, 412, problem(412, 'VERSAO_DESATUALIZADA', 'O registro mudou desde a leitura.'));
      Object.assign(reconciliation, { status: 'resolved', version: reconciliation.version + 1 });
      return json(route, 200, reconciliation);
    }

    // ================================================================== expedição (EP-13-01 a EP-13-07)
    if (path === '/admin/expedicoes' && method === 'GET') return json(route, 200, page(mock.dispatches));
    if (path === '/admin/expedicoes' && method === 'POST') {
      if (body?.manifestId !== MANIFEST_CLOSED) return json(route, 409, problem(409, 'ESTADO_INVALIDO', 'O romaneio precisa estar fechado.'));
      const d: DispatchRec = {
        ...base(DISPATCH),
        branchId: CTR,
        manifestId: MANIFEST_CLOSED,
        depotId: DEPOT_CTR,
        status: 'open',
        releasedAt: null,
        expected: 1,
        checked: 0,
        manifestNumber: 'ROM-CTR-2026-000001',
        manifestRevision: 1,
        courierId: COURIER,
        vehicleId: VEHICLE,
        items: [{ volumeId: 'ae800000-0000-4000-8000-000000000003', code: 'VR8K2M9QW4X1', status: 'pending' }],
        discrepancies: [],
        reason: null,
      };
      mock.dispatches.unshift(d);
      return json(route, 201, d);
    }
    const d = /^\/admin\/expedicoes\/([^/]+)(?:\/([a-z]+))?$/.exec(path);
    if (d) {
      const rec = mock.dispatches.find((x) => x.id === d[1]);
      if (!rec) return notFound(route);
      const cmd = d[2];
      if (!cmd) return json(route, 200, rec);
      if (stale(headers, rec)) return json(route, 412, problem(412, 'VERSAO_DESATUALIZADA', 'O registro mudou desde a leitura.'));
      if (cmd === 'conferir') {
        const read = new Set((body?.scannedCodes as string[] | undefined) ?? []);
        rec.items = rec.items.map((i) => ({ ...i, status: read.has(i.code) ? 'checked' : 'pending' }));
        rec.checked = rec.items.filter((i) => i.status === 'checked').length;
        rec.discrepancies = rec.items.filter((i) => i.status === 'pending').map((i) => ({ code: i.code, reason: 'missing', count: 1 }));
        rec.status = rec.discrepancies.length === 0 ? 'checked' : 'open';
        bump(rec);
        return json(route, 200, rec);
      }
      if (cmd === 'liberar') {
        if (rec.status !== 'checked') return json(route, 409, problem(409, 'ESTADO_INVALIDO', 'Confira os volumes antes de liberar.'));
        Object.assign(rec, { status: 'released', releasedAt: body?.occurredAt });
        bump(rec);
        return json(route, 200, rec);
      }
      return route.fallback();
    }

    // ================================================================== transferências (EP-13-08 a EP-13-14)
    if (path === '/admin/transferencias' && method === 'GET') return json(route, 200, page(mock.transfers));
    if (path === '/admin/transferencias/depositos') {
      return json(route, 200, [
        { depotId: DEPOT_CTR, depotCode: 'DEP-01', depotName: 'Depósito Centro', branchId: CTR, branchCode: 'CTR', branchName: 'Centro' },
        { depotId: DEPOT_ZN, depotCode: 'DEP-02', depotName: 'Depósito Norte', branchId: ZN, branchCode: 'ZN', branchName: 'Zona Norte' },
      ]);
    }
    const t = /^\/admin\/transferencias\/([^/]+)(?:\/([a-z]+))?$/.exec(path);
    if (t) {
      const rec = mock.transfers.find((x) => x.id === t[1]);
      if (!rec) return notFound(route);
      const cmd = t[2];
      if (!cmd) return json(route, 200, rec);
      if (cmd === 'arquivo') {
        return route.fulfill({ status: 200, contentType: 'application/pdf', headers: { 'Content-Disposition': `attachment; filename="transferencia-${String(rec.number)}.pdf"`, 'Cache-Control': 'private, no-store' }, body: '%PDF-1.4\n% transferencia ficticia\n' });
      }
      if (stale(headers, rec)) return json(route, 412, problem(412, 'VERSAO_DESATUALIZADA', 'O registro mudou desde a leitura.'));
      const read = new Set((body?.scannedCodes as string[] | undefined) ?? []);
      if (cmd === 'embarcar') {
        if (read.size !== rec.items.length || rec.items.some((i) => !read.has(i.code))) return json(route, 422, problem(422, 'REGRA_VIOLADA', 'O embarque exige a leitura exata da relação.'));
        rec.items = rec.items.map((i) => ({ ...i, status: 'in-transit' }));
        Object.assign(rec, { status: 'in-transit', sent: rec.items.length, sentAt: body?.occurredAt, fileReady: true });
        bump(rec);
        return json(route, 200, rec);
      }
      if (cmd === 'receber') {
        rec.items = rec.items.map((i) => (read.has(i.code) ? { ...i, status: 'received', receivedAt: String(body?.occurredAt) } : i));
        rec.received = rec.items.filter((i) => i.status === 'received').length;
        rec.status = rec.received === rec.items.length ? 'received' : 'partial';
        rec.discrepancies = rec.items.filter((i) => i.status === 'in-transit').map((i) => ({ code: i.code, reason: 'missing', count: 1 }));
        bump(rec);
        return json(route, 200, rec);
      }
      return route.fallback();
    }
    return route.fallback();
  });
  return mock;
}
