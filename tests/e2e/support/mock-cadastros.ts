import type { Page, Route } from '@playwright/test';
import { basePermissions, mockBranchViews, type MockState } from './mock-api';

/**
 * PK-03 · camada de mocks de cadastros (M04/M05/M06/M25/M20) com dados fictícios. Registrada DEPOIS de `mockApi`,
 * tem precedência: responde `/auth/sessao` com as capacidades do PK-03 e as rotas de cadastros; o resto segue para
 * `mockApi` por `route.fallback()`.
 */

export const PK03_ADMIN_PERMS = [
  'clientes.read',
  'clientes.manage',
  'clientes.read-recipients',
  'clientes.manage-recipients',
  'frota.read',
  'frota.manage',
  'frota.read-availability',
  'frota.manage-availability',
  'frota.read-vehicles',
  'frota.manage-vehicles',
  'servicos.read-areas',
  'servicos.manage-areas',
  'servicos.check',
  'servicos.read',
  'servicos.manage',
  'configuracoes.read',
  'configuracoes.manage',
  'configuracoes.read-calendar',
  'configuracoes.manage-calendar',
  'configuracoes.read-reasons',
  'configuracoes.manage-reasons',
  'indicadores.read-policy',
  'indicadores.manage-policy',
];
export const PK03_CLIENT_PERMS = ['clientes.read-book', 'clientes.manage-book', 'servicos.check-client', 'servicos.read-client'];

const T = '2026-11-30T12:00:00Z';
const V = (id: string, version = 1) => ({ id, version, createdAt: T, updatedAt: T });
const [CTR, ZN] = mockBranchViews.map((b) => b.id) as [string, string];
const CAL = 'ca000000-0000-4000-8000-000000000001';
const address = (street: string) => ({ cep: '01001000', uf: 'SP', municipality: 'São Paulo', street, number: '100', district: 'Centro' });

/** Data local (America/Sao_Paulo) de hoje e o ISO com deslocamento de um horário local. */
function localToday(): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'America/Sao_Paulo', year: 'numeric', month: '2-digit', day: '2-digit' }).format(new Date());
}
const at = (date: string, time: string) => `${date}T${time}:00-03:00`;

interface Store {
  clients: Record<string, unknown>[];
  recipients: Record<string, unknown>[];
  book: Record<string, unknown>[];
  couriers: Record<string, unknown>[];
  vehicles: Record<string, unknown>[];
  availability: Record<string, unknown>[];
  areas: Record<string, unknown>[];
  services: Record<string, unknown>[];
  policies: Record<string, unknown>[];
  calendars: Record<string, unknown>[];
  reasons: Record<string, unknown>[];
}

function seed(): Store {
  const today = localToday();
  const loja = {
    ...V('c1000000-0000-4000-8000-000000000001'),
    code: 'LOJA-01',
    name: 'Loja Fictícia Comércio S.A.',
    billingEmail: 'financeiro@loja.exemplo.test',
    billingAddress: address('Rua das Amostras'),
    defaultBranchId: CTR,
    branchIds: [CTR],
    portalEnabled: true,
    active: true,
  };
  const recipient = (id: string, name: string, clientId?: string) => ({
    ...V(id),
    clientId,
    name,
    phone: '+5511912345678',
    email: 'contato@destino.exemplo.test',
    defaultAddressId: `${id.slice(0, 8)}-0000-4000-8000-0000000000aa`,
    active: true,
    addresses: [{ id: `${id.slice(0, 8)}-0000-4000-8000-0000000000aa`, label: 'Loja', address: address('Avenida Fictícia'), active: true }],
  });
  return {
    clients: [loja, { ...V('c1000000-0000-4000-8000-000000000002'), code: 'MERC-02', name: 'Mercado Exemplo', branchIds: [ZN], defaultBranchId: ZN, billingAddress: address('Rua Dois'), portalEnabled: false, active: true }],
    recipients: [recipient('e0000000-0000-4000-8000-000000000001', 'Maria Destinatária', loja.id)],
    book: [recipient('e1000000-0000-4000-8000-000000000001', 'João Recebedor')],
    couriers: [
      { ...V('f0000000-0000-4000-8000-000000000001'), code: 'E01', name: 'Paulo Entregador', phone: '+5511998765432', branchIds: [CTR], active: true },
      { ...V('f0000000-0000-4000-8000-000000000002'), code: 'E02', name: 'Rita Motoboy', phone: '+5511987654321', branchIds: [CTR, ZN], active: true },
    ],
    vehicles: [{ ...V('f1000000-0000-4000-8000-000000000001'), branchId: CTR, code: 'MOTO-01', kind: 'motorcycle', plate: 'ABC1D23', kg: '25.000', cubicM: '0.150000', packages: 8, active: true }],
    availability: [
      { ...V('f2000000-0000-4000-8000-000000000001'), branchId: CTR, courierId: 'f0000000-0000-4000-8000-000000000001', startAt: at(today, '08:00'), endAt: at(today, '17:00'), kind: 'available', active: true },
      { ...V('f2000000-0000-4000-8000-000000000002'), branchId: CTR, courierId: 'f0000000-0000-4000-8000-000000000001', startAt: at(today, '12:00'), endAt: at(today, '13:00'), kind: 'blocked', reason: 'Manutenção fictícia', active: true },
    ],
    areas: [
      { ...V('a0000000-0000-4000-8000-000000000001'), branchId: CTR, uf: 'SP', municipality: 'São Paulo', firstCep: '01000000', lastCep: '01099999', active: true },
      { ...V('a0000000-0000-4000-8000-000000000002'), branchId: CTR, uf: 'SP', municipality: 'São Paulo', firstCep: '01050000', lastCep: '01059999', active: true },
    ],
    services: [
      {
        ...V('b0000000-0000-4000-8000-000000000001'),
        code: 'EXP',
        name: 'Expresso',
        kind: 'delivery',
        maxVolumeKg: '30.000',
        maxShipmentKg: '300.000',
        maxCubicM: '0.500000',
        maxVolumes: 10,
        contactRequired: true,
        proofKinds: ['signature', 'photo'],
        maxAttempts: 3,
        slaPolicyId: 'b1000000-0000-4000-8000-000000000001',
        effectiveAt: T,
        active: true,
        revision: 1,
        status: 'current',
      },
      {
        ...V('b0000000-0000-4000-8000-000000000002'),
        code: 'ECO',
        name: 'Econômico',
        kind: 'both',
        maxVolumeKg: '20.000',
        maxShipmentKg: '200.000',
        maxCubicM: '0.300000',
        maxVolumes: 20,
        contactRequired: false,
        proofKinds: ['signature'],
        maxAttempts: 2,
        slaPolicyId: 'b1000000-0000-4000-8000-000000000001',
        effectiveAt: T,
        active: true,
        revision: 1,
        status: 'current',
      },
    ],
    policies: [{ ...V('b1000000-0000-4000-8000-000000000001'), code: 'SLA-24H', calendarId: CAL, minutes: 1440, mode: 'business', alertMinutes: 120, pauseCodes: ['AGUARD-CLI'], effectiveAt: T, revision: 1, status: 'current' }],
    calendars: [
      {
        ...V(CAL),
        code: 'PADRAO',
        name: 'Calendário padrão',
        revision: 1,
        weekdays: [1, 2, 3, 4, 5].map((weekday) => ({ weekday, windows: [{ opensAt: '08:00', closesAt: '18:00' }] })),
        holidays: ['2026-12-25'],
        effectiveAt: T,
        status: 'current',
        branchIds: [CTR, ZN],
      },
    ],
    reasons: [
      { ...V('b2000000-0000-4000-8000-000000000001'), code: 'AUSENTE', revision: 1, category: 'delivery', severity: 2, label: 'Destinatário ausente', publicLabel: 'Ninguém para receber', requiresEvidence: true, blocksProgress: false, active: true },
      { ...V('b2000000-0000-4000-8000-000000000002'), code: 'AGUARD-CLI', revision: 1, category: 'sla', severity: 1, label: 'Aguardando cliente', requiresEvidence: false, blocksProgress: true, active: true },
    ],
  };
}

const settingsView = {
  ...V('b3000000-0000-4000-8000-000000000001'),
  revision: 2,
  settings: {
    allowCoverageException: true,
    redeliveryRequestHours: 48,
    maxExtraAttempts: 2,
    maxBackdateHours: 24,
    billingTrigger: 'completion',
    bulkLimit: 200,
    travelFactor: '1.30',
    travelSpeedKmh: '25.00',
    defaultStopMinutes: 5,
  },
  effectiveAt: T,
  reason: 'Implantação fictícia',
  changes: [{ field: 'bulkLimit', before: '100', after: '200' }],
};

function json(route: Route, status: number, body?: unknown) {
  return route.fulfill({ status, contentType: status >= 400 ? 'application/problem+json' : 'application/json', body: body === undefined ? '' : JSON.stringify(body) });
}
const problem = (status: number, code: string, detail: string, extra: Record<string, unknown> = {}) => ({ type: `https://logiflow.dev/problemas/${code.toLowerCase()}`, title: 'Erro', status, code, detail, traceId: '00-e2e', ...extra });
const page = <T>(items: T[]) => ({ items, page: 1, pageSize: 25, total: items.length });

export interface CadastrosMock {
  store: Store;
  calls: { method: string; path: string; headers: Record<string, string>; body?: unknown }[];
}

/** Coleção e caminho base de cada recurso editável por PUT. */
const COLLECTIONS: [RegExp, keyof Store][] = [
  [/^\/admin\/clientes/, 'clients'],
  [/^\/admin\/destinatarios/, 'recipients'],
  [/^\/cliente\/destinatarios/, 'book'],
  [/^\/admin\/entregadores/, 'couriers'],
  [/^\/admin\/veiculos/, 'vehicles'],
  [/^\/admin\/disponibilidades/, 'availability'],
  [/^\/admin\/areas/, 'areas'],
  [/^\/admin\/servicos/, 'services'],
  [/^\/admin\/politicas-sla/, 'policies'],
  [/^\/admin\/calendarios/, 'calendars'],
  [/^\/admin\/motivos/, 'reasons'],
];

export async function mockCadastros(p: Page, state: MockState): Promise<CadastrosMock> {
  const mock: CadastrosMock = { store: seed(), calls: [] };
  await p.route('**/api/v1/**', async (route) => {
    const req = route.request();
    const url = new URL(req.url());
    const path = url.pathname.replace('/api/v1', '');
    const method = req.method();

    if (path === '/auth/sessao') {
      if (state.stage !== 'ready') return route.fallback();
      const client = state.context?.portal === 'client';
      const perms = client ? [...basePermissions.client, ...PK03_CLIENT_PERMS] : [...basePermissions.admin, ...PK03_ADMIN_PERMS];
      return json(route, 200, {
        context: state.context,
        user: { id: 'a1', name: 'Ana Exemplo', email: 'ana@exemplo.test' },
        stage: 'ready',
        permissions: perms,
        mfaEnabled: false,
        sessions: [{ id: 's0000000-0000-4000-8000-000000000001', lastSeenAt: T, expiresAt: '2026-12-01T00:00:00Z', current: true }],
      });
    }

    const body = method === 'PUT' || method === 'POST' ? (req.postDataJSON() as Record<string, unknown>) : undefined;
    const match = COLLECTIONS.find(([re]) => re.test(path));
    const special = /^\/admin\/clientes\/[^/]+\/convites-de-acesso/.test(path) || path === '/admin/elegibilidade' || path === '/cliente/elegibilidade' || path.startsWith('/admin/configuracoes') || path === '/cliente/servicos';
    if (!match && !special) return route.fallback();
    mock.calls.push({ method, path, headers: req.headers(), body });

    // ---------- Específicos ----------
    if (/^\/admin\/clientes\/[^/]+\/convites-de-acesso$/.test(path)) return json(route, 200, page([]));
    if (path === '/admin/configuracoes/operacao') return json(route, 200, settingsView);
    if (path === '/admin/configuracoes/operacao/versoes' && method === 'POST') return json(route, 201, { ...settingsView, revision: 3, ...body });
    if (path === '/cliente/servicos') return json(route, 200, page(mock.store.services.map(({ id, code, name, kind, maxVolumeKg, maxShipmentKg, maxCubicM, maxVolumes, contactRequired, proofKinds }) => ({ id, code, name, kind, maxVolumeKg, maxShipmentKg, maxCubicM, maxVolumes, contactRequired, proofKinds }))));
    if (path === '/admin/elegibilidade' || path === '/cliente/elegibilidade') {
      const cep = String((body?.address as { cep?: string } | undefined)?.cep ?? '');
      if (cep.startsWith('010')) return json(route, 200, { eligible: true, areaId: 'a0000000-0000-4000-8000-000000000002', fields: [], alternatives: [] });
      return json(route, 200, {
        eligible: false,
        code: 'FORA_COBERTURA',
        fields: [
          { field: '/address/cep', code: 'fora_cobertura', message: 'CEP sem área de cobertura ativa.' },
          ...(path === '/admin/elegibilidade' ? [{ field: '/address/cep', code: 'excecao-disponivel', message: 'Exceção de cobertura permitida.' }] : []),
        ],
        alternatives: [{ id: 'b0000000-0000-4000-8000-000000000002', name: 'Econômico' }],
      });
    }
    if (!match) return route.fallback();

    // ---------- Coleções (GET lista, GET item, PUT criação/edição) ----------
    const [re, key] = match;
    const items = mock.store[key];
    const rest = path.replace(re, '');
    const id = rest.startsWith('/') ? decodeURIComponent(rest.slice(1)) : '';
    if (!id && method === 'GET') {
      let list = items;
      const clientId = url.searchParams.get('clientId');
      if (clientId) list = list.filter((i) => i.clientId === clientId);
      const branchId = url.searchParams.get('branchId');
      if (branchId) list = list.filter((i) => i.branchId === branchId || (Array.isArray(i.branchIds) && i.branchIds.includes(branchId)));
      const active = url.searchParams.get('active');
      if (active) list = list.filter((i) => String(i.active) === active);
      const resourceId = url.searchParams.get('resourceId');
      if (resourceId) list = list.filter((i) => i.courierId === resourceId || i.vehicleId === resourceId);
      return json(route, 200, page(list));
    }
    const existing = items.find((i) => i.id === id);
    if (method === 'GET') return existing ? json(route, 200, existing) : json(route, 404, problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));
    if (method === 'PUT' && body) {
      // Bloqueio que colide com rota publicada (RN-05-02): 409 DEPENDENCIA_ATIVA com a rota a replanejar.
      if (key === 'availability' && body.kind === 'blocked' && String(body.reason ?? '').includes('rota')) {
        return json(route, 409, problem(409, 'DEPENDENCIA_ATIVA', 'O bloqueio colide com rota publicada. Replaneje a rota antes de confirmar.', { dependencies: [{ type: 'route', id: 'r0', label: 'Rota RT-0001', count: 1 }] }));
      }
      if (existing) {
        Object.assign(existing, body, { version: Number(existing.version) + 1, updatedAt: T });
        return json(route, 200, existing);
      }
      const created: Record<string, unknown> = { ...body, ...V(id) };
      if (key === 'services' || key === 'calendars' || key === 'policies') {
        const same = items.filter((i) => i.code === body.code);
        created.revision = same.length + 1;
        created.status = 'scheduled';
        if (key === 'calendars') created.branchIds = [];
      }
      if (key === 'reasons') created.revision = 1;
      items.push(created);
      return json(route, 201, created);
    }
    return route.fallback();
  });
  return mock;
}
