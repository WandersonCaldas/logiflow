import type { Page, Route } from '@playwright/test';
import { basePermissions, mockBranchViews, type MockState } from './mock-api';
import { PK03_ADMIN_PERMS, PK03_CLIENT_PERMS } from './mock-cadastros';

/**
 * PK-04 · camada de mocks de M09 (coletas), M10 (encomendas) e M11 (minutas, etiquetas e leitura) com dados
 * fictícios e estado em memória (transições como no servidor). Registrada DEPOIS de `mockCadastros`, tem precedência:
 * responde `/auth/sessao` com as capacidades do PK-04 e as rotas de operação; o resto segue por `route.fallback()`.
 */

export const PK04_ADMIN_PERMS = [
  'coletas.read',
  'coletas.create',
  'coletas.schedule',
  'coletas.execute',
  'coletas.cancel',
  'coletas.batch',
  'encomendas.read',
  'encomendas.create',
  'encomendas.edit',
  'encomendas.accept',
  'encomendas.cancel',
  'encomendas.batch',
  'minutas-etiquetas.read',
  'minutas-etiquetas.issue',
  'minutas-etiquetas.download',
  'minutas-etiquetas.batch',
  'minutas-etiquetas.scan',
  'tarifas.quote',
];
export const PK04_CLIENT_PERMS = ['coletas.read-client', 'coletas.create-client', 'coletas.cancel-client', 'encomendas.read-client', 'encomendas.create-client', 'encomendas.cancel-client'];

const T = '2026-11-30T12:00:00Z';
const [CTR] = mockBranchViews.map((b) => b.id) as [string];
const LOJA = 'c1000000-0000-4000-8000-000000000001';
const EXP = 'b0000000-0000-4000-8000-000000000001';
const COURIER = 'f0000000-0000-4000-8000-000000000001';
const VEHICLE = 'f1000000-0000-4000-8000-000000000001';
const addr = (street: string) => ({ cep: '01001000', uf: 'SP', municipality: 'São Paulo', street, number: '100', district: 'Centro' });
const contact = (name: string, street: string) => ({ name, phone: '+5511912345678', email: 'contato@exemplo.test', address: addr(street) });
const future = (hours: number) => new Date(Date.now() + hours * 3_600_000).toISOString();

type Rec = Record<string, unknown> & { id: string; version: number };
interface Shipment extends Rec {
  ref: string;
  trackingCode: string;
  trackingState: string;
  volumes: (Rec & { code: string; ordinal: number; state: string; holder: { kind: string; id?: string } })[];
  events: { id: string; sequence: number; eventType: string; occurredAt: string; recordedAt: string; summary: string; publicLabel?: string }[];
  acceptedAt: string | null;
  dueAt: string | null;
}
interface Pickup extends Rec {
  ref: string;
  status: string;
  timeline: { id: string; sequence: number; eventType: string; occurredAt: string; recordedAt: string; summary: string; publicLabel?: string }[];
}

export interface OperacaoMock {
  shipments: Shipment[];
  pickups: Pickup[];
  documents: Rec[];
  calls: { method: string; path: string; headers: Record<string, string>; body?: unknown }[];
}

function json(route: Route, status: number, body?: unknown) {
  return route.fulfill({ status, contentType: status >= 400 ? 'application/problem+json' : 'application/json', body: body === undefined ? '' : JSON.stringify(body) });
}
const problem = (status: number, code: string, detail: string, extra: Record<string, unknown> = {}) => ({ type: `https://logiflow.dev/problemas/${code.toLowerCase()}`, title: 'Erro', status, code, detail, traceId: '00-e2e', ...extra });
const page = <T>(items: T[]) => ({ items, page: 1, pageSize: 25, total: items.length });

let seq = 100;
const nid = (prefix: string) => `${prefix}${String(++seq).padStart(8, '0')}-0000-4000-8000-000000000000`.slice(0, 36);

function volumes(shipmentId: string, n: number, codeBase: string) {
  return Array.from({ length: n }, (_, i) => ({
    id: `${shipmentId.slice(0, 8)}-0000-4000-8000-00000000000${i + 1}`,
    version: 1,
    createdAt: T,
    updatedAt: T,
    branchId: CTR,
    clientId: LOJA,
    shipmentId,
    ordinal: i + 1,
    code: `${codeBase}${i + 1}`,
    weightKg: '1.5',
    lengthCm: '20',
    widthCm: '20',
    heightCm: '15',
    state: 'no-custody',
    holder: { kind: 'none' },
  }));
}

function event(list: { sequence: number }[], eventType: string, summary: string, publicLabel?: string) {
  return { id: nid('ev'), sequence: list.length + 1, eventType, occurredAt: new Date().toISOString(), recordedAt: new Date().toISOString(), actorId: 'a1', sourceId: null, summary, changes: [], publicLabel };
}

function seed(): OperacaoMock {
  const s1 = 'e4000000-0000-4000-8000-000000000001';
  const s2 = 'e4000000-0000-4000-8000-000000000002';
  const shipment = (id: string, ref: string, tracking: string, state: string, n: number, codeBase: string): Shipment => ({
    id,
    version: state === 'requested' ? 1 : 2,
    createdAt: T,
    updatedAt: T,
    branchId: CTR,
    clientId: LOJA,
    ref,
    trackingCode: tracking,
    serviceId: EXP,
    window: null,
    acceptedAt: state === 'requested' ? null : T,
    dueAt: state === 'requested' ? null : future(30),
    trackingState: state,
    destinationCity: 'São Paulo',
    flags: [],
    origin: contact('Loja Fictícia Comércio S.A.', 'Rua das Amostras'),
    destination: contact('Maria Destinatária', 'Avenida Fictícia'),
    recipientId: null,
    notes: null,
    extraCodes: [],
    areaId: null,
    pickupId: null,
    volumes: volumes(id, n, codeBase),
    events: [
      { id: `${id.slice(0, 8)}-e1`, sequence: 1, eventType: 'shipment.created', occurredAt: T, recordedAt: T, summary: 'Pedido registrado', publicLabel: 'Pedido recebido' },
      ...(state === 'requested' ? [] : [{ id: `${id.slice(0, 8)}-e2`, sequence: 2, eventType: 'shipment.accepted', occurredAt: T, recordedAt: T, summary: 'Pedido aceito', publicLabel: 'Pedido aceito' }]),
    ],
  });
  return {
    shipments: [shipment(s1, 'PED-1001', 'LF7K2M9QW4XA', 'requested', 2, 'VA7K2M9QW4XB'), shipment(s2, 'PED-1002', 'LF3N8P5RT6YC', 'accepted', 1, 'VB3N8P5RT6YD')],
    pickups: [
      {
        id: 'e5000000-0000-4000-8000-000000000001',
        version: 1,
        createdAt: T,
        updatedAt: T,
        branchId: CTR,
        clientId: LOJA,
        ref: 'COL-2001',
        serviceId: EXP,
        window: { startAt: future(26), endAt: future(30) },
        expectedVolumes: 1,
        courierId: null,
        status: 'requested',
        collectedAt: null,
        originCity: 'São Paulo',
        origin: contact('Expedição Loja Fictícia', 'Rua das Amostras'),
        notes: 'Portão lateral',
        vehicleId: null,
        exception: null,
        shipmentIds: [],
        collectedVolumes: null,
        discrepancyReason: null,
        failureReasonCode: null,
        timeline: [{ id: 'e5-e1', sequence: 1, eventType: 'pickup.created', occurredAt: T, recordedAt: T, summary: 'Coleta solicitada', publicLabel: 'Coleta solicitada' }],
      },
    ],
    documents: [],
    calls: [],
  };
}

const counts = (s: Shipment) => {
  const st = s.volumes.map((v) => v.state);
  const delivered = st.filter((x) => x === 'delivered').length;
  const returned = st.filter((x) => x === 'returned').length;
  const lost = st.filter((x) => x === 'lost').length;
  return { expected: st.length, delivered, returned, lost, pending: st.length - delivered - returned - lost };
};
const shipmentView = (s: Shipment) => {
  const { volumes: _v, events: _e, origin: _o, destination: _d, recipientId: _r, notes: _n, extraCodes: _x, areaId: _a, pickupId: _p, ...view } = s;
  return { ...view, counts: counts(s) };
};
const shipmentDetail = (s: Shipment) => {
  const { events: _e, ...rest } = s;
  return { ...rest, counts: counts(s) };
};
const clientShipment = (s: Shipment) => {
  const v: Record<string, unknown> = { ...shipmentView(s) };
  delete v.branchId;
  delete v.clientId;
  return v;
};
const pickupView = (p: Pickup) => {
  const { timeline: _t, origin: _o, notes: _n, vehicleId: _v, exception: _e, shipmentIds: _s, collectedVolumes: _cv, discrepancyReason: _dr, failureReasonCode: _f, ...view } = p;
  return view;
};
const pickupDetail = (p: Pickup) => ({ ...p, timeline: p.timeline.map(({ publicLabel: _l, ...e }) => e) });
const publicEvents = (list: { eventType: string; occurredAt: string; publicLabel?: string }[]) =>
  list.filter((e) => e.publicLabel).map((e) => ({ eventType: e.eventType, occurredAt: e.occurredAt, municipality: 'São Paulo', label: e.publicLabel, detail: null, action: null }));

const PDF = '%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj 2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj 3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 283.46 425.2]>>endobj\ntrailer<</Root 1 0 R>>\n%%EOF\n';

export async function mockOperacao(p: Page, state: MockState): Promise<OperacaoMock> {
  const mock = seed();
  const stale = (headers: Record<string, string>, rec: Rec) => headers['if-match'] !== `"v${rec.version}"`;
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
      if (state.stage !== 'ready') return route.fallback();
      const client = state.context?.portal === 'client';
      return json(route, 200, {
        context: state.context,
        user: { id: 'a1', name: 'Ana Exemplo', email: 'ana@exemplo.test' },
        stage: 'ready',
        permissions: client ? [...basePermissions.client, ...PK03_CLIENT_PERMS, ...PK04_CLIENT_PERMS] : [...basePermissions.admin, ...PK03_ADMIN_PERMS, ...PK04_ADMIN_PERMS],
        mfaEnabled: false,
        sessions: [{ id: 's0000000-0000-4000-8000-000000000001', lastSeenAt: T, expiresAt: '2026-12-01T00:00:00Z', current: true }],
      });
    }
    const mine =
      /^\/(admin|cliente)\/(coletas|encomendas)(\/|$)/.test(path) ||
      path.startsWith('/admin/documentos') ||
      path.startsWith('/admin/volumes/por-codigo/') ||
      path === '/admin/cotacoes' ||
      /^\/admin\/processamentos\/e9/.test(path);
    if (!mine || /\/(preco|ajustes-de-preco)$/.test(path)) return route.fallback();
    const body = ['POST', 'PUT', 'PATCH'].includes(method) ? (req.postDataJSON() as Record<string, unknown>) : undefined;
    const headers = req.headers();
    mock.calls.push({ method, path, headers, body });

    // ================================================================== encomendas (administração)
    if (path === '/admin/encomendas' && method === 'GET') {
      const status = url.searchParams.get('status');
      const clientId = url.searchParams.get('clientId');
      const q = url.searchParams.get('q')?.toUpperCase();
      let list = mock.shipments;
      if (status) list = list.filter((s) => s.trackingState === status);
      if (clientId) list = list.filter((s) => s.clientId === clientId);
      if (q) list = list.filter((s) => s.ref.toUpperCase().includes(q) || s.trackingCode.includes(q));
      return json(route, 200, page(list.map(shipmentView)));
    }
    if ((path === '/admin/encomendas' || path === '/cliente/encomendas') && method === 'POST' && body) {
      const id = nid('e4');
      const n = (body.volumes as unknown[]).length;
      const s: Shipment = {
        id,
        version: 1,
        createdAt: new Date().toISOString(),
        updatedAt: new Date().toISOString(),
        branchId: (body.branchId as string) ?? CTR,
        clientId: (body.clientId as string) ?? LOJA,
        ref: String(body.ref),
        trackingCode: `LFN${String(seq).padStart(9, '0')}`,
        serviceId: String(body.serviceId),
        window: body.window ?? null,
        acceptedAt: null,
        dueAt: null,
        trackingState: 'requested',
        destinationCity: (body.destination as { address: { municipality: string } }).address.municipality,
        flags: [],
        origin: body.origin,
        destination: body.destination,
        recipientId: null,
        notes: body.notes ?? null,
        extraCodes: body.extraCodes ?? [],
        areaId: null,
        pickupId: null,
        volumes: volumes(id, n, `VN${String(seq).padStart(10, '0')}`),
        events: [],
      };
      s.events.push(event(s.events, 'shipment.created', 'Pedido registrado', 'Pedido recebido'));
      mock.shipments.unshift(s);
      return json(route, 201, path.startsWith('/cliente') ? clientShipment(s) : shipmentView(s));
    }
    const sm = /^\/(admin|cliente)\/encomendas\/([^/]+)(?:\/([a-z-]+))?$/.exec(path);
    if (sm) {
      const [, portal, id, action] = sm;
      const s = mock.shipments.find((x) => x.id === id);
      if (!s) return json(route, 404, problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));
      if (portal === 'admin') {
        if (!action && method === 'GET') return json(route, 200, shipmentDetail(s));
        if (action === 'eventos') return json(route, 200, page(s.events.map(({ publicLabel: _l, ...e }) => ({ ...e, actorId: 'a1', sourceId: null, changes: [] }))));
        if (action === 'aceitar' && method === 'POST') {
          if (stale(headers, s)) return json(route, 412, problem(412, 'VERSAO_DESATUALIZADA', 'Alguém alterou o registro.', { currentVersion: s.version }));
          if (s.trackingState !== 'requested') return json(route, 409, problem(409, 'ESTADO_INVALIDO', 'O pedido já foi aceito.'));
          Object.assign(s, { trackingState: 'accepted', acceptedAt: new Date().toISOString(), dueAt: future(30) });
          bump(s);
          s.events.push(event(s.events, 'shipment.accepted', 'Pedido aceito · total R$ 15,00', 'Pedido aceito'));
          return json(route, 200, shipmentDetail(s));
        }
        if (action === 'cancelar' && method === 'POST') {
          if (stale(headers, s)) return json(route, 412, problem(412, 'VERSAO_DESATUALIZADA', 'Alguém alterou o registro.', { currentVersion: s.version }));
          s.trackingState = 'canceled';
          bump(s);
          s.events.push(event(s.events, 'shipment.canceled', 'Pedido cancelado', 'Pedido cancelado'));
          return json(route, 200, shipmentView(s));
        }
        if (action === 'documentos' && method === 'POST' && body) {
          const kind = String(body.kind);
          const targets = kind === 'waybill' ? [undefined] : s.volumes.filter((v) => !body.volumeIds || (body.volumeIds as string[]).includes(v.id));
          for (const v of targets) {
            const exists = mock.documents.find((d) => d.shipmentId === s.id && d.kind === kind && d.volumeId === (v?.id ?? null) && d.status === 'active');
            if (exists && !body.reason) continue;
            if (exists) exists.status = 'superseded';
            mock.documents.push({
              id: nid('d0'),
              version: 2,
              createdAt: new Date().toISOString(),
              updatedAt: new Date().toISOString(),
              shipmentId: s.id,
              volumeId: v?.id ?? null,
              kind,
              format: body.format,
              number: v ? v.code : 'MIN-CTR-2026-000001',
              revision: exists ? Number(exists.revision) + 1 : 1,
              status: 'active',
              templateVersion: 'pk04-v1',
              fileReady: true,
              issuedAt: new Date().toISOString(),
              reason: body.reason ?? null,
              createdBy: 'a1',
            });
          }
          return json(route, 202, { id: 'e9000000-0000-4000-8000-000000000001', status: 'queued' });
        }
      } else {
        if (!action && method === 'GET') {
          return json(route, 200, {
            ...clientShipment(s),
            destination: (s.destination as { address: Record<string, string> }).address,
            volumes: s.volumes.map((v) => ({ ordinal: v.ordinal, state: v.state })),
            eligibleActions: s.trackingState === 'requested' ? ['cancel'] : [],
          });
        }
        if (action === 'eventos') return json(route, 200, page(publicEvents(s.events)));
        if (action === 'cancelar' && method === 'POST') {
          if (s.trackingState !== 'requested') return json(route, 409, problem(409, 'ESTADO_INVALIDO', 'Após o aceite, o cancelamento é feito pela transportadora.'));
          s.trackingState = 'canceled';
          bump(s);
          s.events.push(event(s.events, 'shipment.canceled', 'Pedido cancelado', 'Pedido cancelado'));
          return json(route, 200, clientShipment(s));
        }
      }
    }
    if (path === '/cliente/encomendas' && method === 'GET') return json(route, 200, page(mock.shipments.filter((s) => s.clientId === LOJA).map(clientShipment)));

    // ================================================================== cotação
    if (path === '/admin/cotacoes' && method === 'POST') {
      return json(route, 201, {
        id: 'q0000000-0000-4000-8000-000000000004',
        tariffId: 'f0000000-0000-4000-8000-000000000001',
        parts: [{ kind: 'base', label: 'Frete base', amount: '15.00' }],
        actualKg: '3',
        billableKg: '3',
        cubicM: '0.012',
        total: '15.00',
        expiresAt: future(0.25),
        volumetricKg: '3.6',
        tariff: { id: 'f0000000-0000-4000-8000-000000000001', name: 'Tabela geral Expresso', revision: 1, serviceCode: 'EXP', branchId: null, clientId: null, areaId: null, from: T, until: null, volumetricFactor: '300' },
        band: { index: 0, fromKg: '0', toKg: null, base: '15.00', minimum: '0', allowanceKg: '5', ratePerKg: '2.00' },
        availableExtras: [],
      });
    }

    // ================================================================== documentos e leitura
    if (path === '/admin/documentos' && method === 'GET') {
      const sid = url.searchParams.get('shipmentId');
      return json(route, 200, page(mock.documents.filter((d) => !sid || d.shipmentId === sid)));
    }
    const file = /^\/admin\/documentos\/([^/]+)\/arquivo$/.exec(path);
    if (file) return route.fulfill({ status: 200, contentType: 'application/pdf', headers: { 'Content-Disposition': 'attachment; filename="etiqueta.pdf"', 'Cache-Control': 'private, no-store' }, body: PDF });
    if (/^\/admin\/processamentos\/e9/.test(path)) {
      return json(route, 200, { id: 'e9000000-0000-4000-8000-000000000001', version: 2, createdAt: T, updatedAt: T, kind: 'documentos.emissao', status: 'completed', progress: 1, total: 1, resultAvailable: false, items: page([]) });
    }
    const scan = /^\/admin\/volumes\/por-codigo\/([^/]+)$/.exec(path);
    if (scan) {
      const code = decodeURIComponent(scan[1] ?? '').toUpperCase();
      for (const s of mock.shipments) {
        const v = s.volumes.find((x) => x.code === code);
        if (v) return json(route, 200, { ...v, shipmentState: s.trackingState, shipmentTrackingCode: s.trackingCode, shipmentVolumes: s.volumes.length });
      }
      return json(route, 404, problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));
    }

    // ================================================================== coletas
    if ((path === '/admin/coletas' || path === '/cliente/coletas') && method === 'GET') {
      const list = path.startsWith('/cliente') ? mock.pickups.map((x) => { const { branchId: _b, clientId: _c, courierId: _k, ...v } = pickupView(x); return v; }) : mock.pickups.map(pickupView);
      return json(route, 200, page(list));
    }
    if ((path === '/admin/coletas' || path === '/cliente/coletas') && method === 'POST' && body) {
      const pk: Pickup = {
        id: nid('e5'),
        version: 1,
        createdAt: new Date().toISOString(),
        updatedAt: new Date().toISOString(),
        branchId: (body.branchId as string) ?? CTR,
        clientId: (body.clientId as string) ?? LOJA,
        ref: String(body.ref),
        serviceId: String(body.serviceId),
        window: body.window,
        expectedVolumes: Number(body.expectedVolumes),
        courierId: null,
        status: 'requested',
        collectedAt: null,
        originCity: (body.origin as { address: { municipality: string } }).address.municipality,
        origin: body.origin,
        notes: body.notes ?? null,
        vehicleId: null,
        exception: null,
        shipmentIds: [],
        collectedVolumes: null,
        discrepancyReason: null,
        failureReasonCode: null,
        timeline: [],
      };
      pk.timeline.push(event(pk.timeline, 'pickup.created', 'Coleta solicitada', 'Coleta solicitada'));
      mock.pickups.unshift(pk);
      return json(route, 201, pickupView(pk));
    }
    const pm = /^\/(admin|cliente)\/coletas\/([^/]+)(?:\/([a-z]+))?$/.exec(path);
    if (pm) {
      const [, portal, id, action] = pm;
      const pk = mock.pickups.find((x) => x.id === id);
      if (!pk) return json(route, 404, problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));
      if (!action && method === 'GET') {
        if (portal === 'admin') return json(route, 200, pickupDetail(pk));
        const { branchId: _b, clientId: _c, courierId: _k, ...v } = pickupView(pk);
        return json(route, 200, { ...v, origin: pk.origin, notes: pk.notes, timeline: publicEvents(pk.timeline) });
      }
      if (method === 'POST' && body) {
        if (stale(headers, pk)) return json(route, 412, problem(412, 'VERSAO_DESATUALIZADA', 'Alguém alterou o registro.', { currentVersion: pk.version }));
        if (action === 'aceitar') {
          Object.assign(pk, { status: 'scheduled', window: body.window });
          pk.timeline.push(event(pk.timeline, 'pickup.scheduled', 'Coleta agendada', 'Coleta agendada'));
        } else if (action === 'atribuir') {
          if (body.courierId !== COURIER || body.vehicleId !== VEHICLE) return json(route, 409, problem(409, 'RECURSO_RESERVADO', 'Entregador ou veículo já reservado no período.'));
          Object.assign(pk, { status: 'assigned', courierId: body.courierId, vehicleId: body.vehicleId });
          pk.timeline.push(event(pk.timeline, 'pickup.assigned', 'Coleta atribuída a E01 · MOTO-01'));
        } else if (action === 'recolher') {
          const ids = body.volumeIds as string[];
          for (const s of mock.shipments.filter((x) => (body.shipmentIds as string[]).includes(x.id))) {
            for (const v of s.volumes.filter((x) => ids.includes(x.id))) Object.assign(v, { state: 'with-courier', holder: { kind: 'courier', id: COURIER } });
            Object.assign(s, { trackingState: 'in-operation', pickupId: pk.id });
            bump(s);
            s.events.push(event(s.events, 'pickup-collect', `Coletado (${ids.length} volume(s))`, 'Coletado'));
          }
          Object.assign(pk, { status: 'collected', collectedAt: body.occurredAt, shipmentIds: body.shipmentIds, collectedVolumes: ids.length, discrepancyReason: body.discrepancyReason ?? null });
          pk.timeline.push(event(pk.timeline, 'pickup.collected', `Coletados ${ids.length} volume(s)`, 'Coletada'));
        } else if (action === 'cancelar') {
          if (portal === 'cliente' && pk.status !== 'requested') return json(route, 409, problem(409, 'ESTADO_INVALIDO', 'A coleta já foi agendada.'));
          pk.status = 'canceled';
          pk.timeline.push(event(pk.timeline, 'pickup.canceled', 'Coleta cancelada', 'Coleta cancelada'));
        } else if (action === 'reagendar') {
          Object.assign(pk, { status: 'scheduled', window: body.window, courierId: null, vehicleId: null });
          pk.timeline.push(event(pk.timeline, 'pickup.rescheduled', 'Coleta reagendada', 'Coleta reagendada'));
        } else return json(route, 404, problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));
        bump(pk);
        return json(route, 200, action === 'recolher' ? pickupDetail(pk) : pickupView(pk));
      }
    }
    return json(route, 404, problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));
  });
  return mock;
}
