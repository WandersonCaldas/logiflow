import type { ReactNode } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router';
import { authStore } from '../auth/runtime';
import { queryClient } from '../lib/queryClient';
import type { Context, SessionView } from '../api/types';
import type { CustodyView, DispatchDetail, MovementView, ReconciliationView, TransferDetail } from '../api/custodia';
import { adminNav, filterNav } from '../layouts/nav';
import { decisionsFor, since, splitReads } from '../pages/admin/operacao/custodiaShared';
import { CustodyStationPage, CustodyVolumePage, ReconciliationDetailPage } from '../pages/admin/operacao/CustodyPages';
import { DispatchDetailPage } from '../pages/admin/operacao/DispatchPages';
import { TransferDetailPage } from '../pages/admin/operacao/TransferPages';

const BRANCH_A = 'b1';
const BRANCH_B = 'b2';

function signIn(permissions: string[], branches: string[] | 'all' = 'all') {
  const ctx: Context = {
    membershipId: 'm1',
    tenantId: 't1',
    tenantName: 'Transportes Exemplo',
    portal: 'admin',
    branches: branches === 'all' ? [] : branches.map((id) => ({ id, name: id })),
    allBranches: branches === 'all',
  };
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
const problem = (status: number, code: string, detail: string) =>
  new Response(JSON.stringify({ status, code, title: code, detail }), { status, headers: { 'Content-Type': 'application/problem+json' } });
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

const bodyOf = (init: RequestInit) => JSON.parse(String(init.body)) as Record<string, unknown>;

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
  queryClient.clear();
  authStore.clear();
});

const depots = page([{ id: 'd1', version: 1, createdAt: ts, updatedAt: ts, branchId: BRANCH_A, code: 'DCTR', name: 'Depósito Centro', address: {}, sortingLabel: '', active: true }]);

describe('apoio de custódia', () => {
  it('decisões por resultado, tempo desde o movimento e separação das leituras', () => {
    expect(decisionsFor('ok', true)).toEqual([]);
    expect(decisionsFor('missing', true)).toEqual(['keep-blocked', 'release']);
    expect(decisionsFor('unexpected', false)).toEqual(['accept-count']);
    expect(since('2026-12-06T11:30:00Z', new Date('2026-12-06T12:00:00Z').getTime())).toBe('30 min');
    expect(since('2026-12-04T12:00:00Z', new Date('2026-12-06T12:00:00Z').getTime())).toBe('2 d');
    expect(splitReads([{ code: 'VA1111', damaged: false }, { code: 'VB2222', damaged: true }])).toEqual({ scannedCodes: ['VA1111'], damagedCodes: ['VB2222'] });
  });

  it('mostra Custódia, Expedição e Transferências conforme as capacidades', () => {
    const labels = (caps: string[]) => filterNav(adminNav, (c) => caps.includes(c)).flatMap((g) => g.items.map((i) => i.label));
    expect(labels(['custodia.read', 'expedicao.read', 'expedicao.read-transfer'])).toEqual(expect.arrayContaining(['Custódia', 'Expedição', 'Transferências']));
    // PL lê expedição e transferências, mas não a posição de custódia.
    const pl = labels(['expedicao.read', 'expedicao.read-transfer']);
    expect(pl).not.toContain('Custódia');
    expect(pl).toContain('Expedição');
  });
});

describe('estação de leitura (TL-12-02)', () => {
  it('aplica o recebimento a cada leitura com If-Match e mostra o resultado por código', async () => {
    signIn(['custodia.read', 'custodia.receive', 'organizacao.read-depots']);
    const fetchMock = mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/depositos') return json(depots);
      if (url.pathname === '/api/v1/admin/volumes/por-codigo/VAAAA1111') return json({ id: 'v1', version: 4, code: 'VAAAA1111', state: 'no-custody', holder: { kind: 'none' } });
      if (url.pathname === '/api/v1/admin/volumes/por-codigo/VZZZZ0000') return problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.');
      if (url.pathname === '/api/v1/admin/custodia/volumes/v1/receber' && init.method === 'POST') {
        return json({ id: 'mv1', volumeId: 'v1', action: 'depot-receive', fromHolder: { kind: 'none' }, toHolder: { kind: 'depot', id: 'd1' } });
      }
      return undefined;
    });
    const user = userEvent.setup();
    renderAt('/admin/operacao/custodia/estacao', '/admin/operacao/custodia/estacao', <CustodyStationPage />);
    await screen.findByRole('option', { name: /DCTR/ });
    await user.selectOptions(screen.getByLabelText(/^Depósito/), 'd1');
    const input = screen.getByLabelText('Código lido ou digitado');
    await user.type(input, ' vaaaa1111{Enter}');
    expect(await screen.findByText('Recebido no depósito.')).toBeInTheDocument();
    const call = fetchMock.mock.calls.find(([u]) => String(u).endsWith('/custodia/volumes/v1/receber'));
    expect(call).toBeTruthy();
    const init = call?.[1] as RequestInit;
    expect(header(init, 'If-Match')).toBe('"v4"');
    expect(header(init, 'Idempotency-Key')).toBeTruthy();
    expect(bodyOf(init)).toMatchObject({ depotId: 'd1', condition: 'ok' });
    await user.type(input, 'VZZZZ0000{Enter}');
    expect(await screen.findByText('Código não encontrado no seu alcance.')).toBeInTheDocument();
  });

  it('exige depósito antes de aplicar a leitura', async () => {
    signIn(['custodia.receive', 'organizacao.read-depots']);
    const fetchMock = mockFetch((url) => (url.pathname === '/api/v1/admin/depositos' ? json(depots) : undefined));
    const user = userEvent.setup();
    renderAt('/admin/operacao/custodia/estacao', '/admin/operacao/custodia/estacao', <CustodyStationPage />);
    await user.type(await screen.findByLabelText('Código lido ou digitado'), 'VAAAA1111{Enter}');
    expect((await screen.findAllByText('Selecione o depósito antes de ler.')).length).toBeGreaterThan(0);
    expect(fetchMock.mock.calls.some(([u]) => String(u).includes('/receber'))).toBe(false);
  });
});

const volume: CustodyView = {
  id: 'v1',
  version: 5,
  createdAt: ts,
  updatedAt: ts,
  branchId: BRANCH_A,
  clientId: 'c1',
  shipmentId: 's1',
  ordinal: 1,
  code: 'VAAAA1111',
  weightKg: '1',
  lengthCm: '10',
  widthCm: '10',
  heightCm: '10',
  state: 'at-depot',
  holder: { kind: 'depot', id: 'd1', branchId: BRANCH_A, locationLabel: 'Box 3' },
  lastMovementAt: ts,
  blocked: true,
  depotId: 'd1',
  sortingLabel: 'Box 3',
  blockReason: 'damaged',
  shipmentTrackingCode: 'LFTRACK0001',
};

const movement = (id: string, action: string, over: Partial<MovementView> = {}): MovementView => ({
  id,
  volumeId: 'v1',
  fromHolder: { kind: 'none' },
  toHolder: { kind: 'depot', id: 'd1' },
  action,
  occurredAt: ts,
  recordedAt: ts,
  actorId: 'm1',
  sequence: 1,
  sourceType: 'custody-receive',
  reversed: false,
  ...over,
});

describe('extrato (TL-12-03)', () => {
  it('oferece compensar só o último movimento local a quem tem custodia.reverse', async () => {
    signIn(['custodia.read', 'custodia.reverse']);
    mockFetch((url) => {
      if (url.pathname === '/api/v1/admin/custodia/volumes/v1') return json(volume);
      if (url.pathname === '/api/v1/admin/custodia/volumes/v1/movimentos') {
        return json(page([movement('mv2', 'depot-sort', { sequence: 2, fromHolder: { kind: 'depot', id: 'd1' }, toHolder: { kind: 'depot', id: 'd1', locationLabel: 'Box 3' } }), movement('mv1', 'depot-receive')]));
      }
      return undefined;
    });
    const user = userEvent.setup();
    renderAt('/admin/operacao/custodia/volumes/v1', '/admin/operacao/custodia/volumes/:id', <CustodyVolumePage />);
    expect(await screen.findByRole('heading', { level: 1, name: 'Volume VAAAA1111' })).toBeInTheDocument();
    const buttons = await screen.findAllByRole('button', { name: /^Compensar/ });
    expect(buttons).toHaveLength(1);
    expect(buttons[0]).toHaveAccessibleName(/Triagem/);
    await user.click(buttons[0] as HTMLElement);
    const dialog = await screen.findByRole('dialog', { name: 'Compensar movimento' });
    await user.click(within(dialog).getByRole('button', { name: 'Registrar compensação' }));
    expect((await within(dialog).findAllByText('Anexe a evidência (foto ou documento).')).length).toBeGreaterThan(0);
    expect((await within(dialog).findAllByText('Informe o motivo.')).length).toBeGreaterThan(0);
  });

  it('sem custodia.reverse não mostra compensação', async () => {
    signIn(['custodia.read']);
    mockFetch((url) => {
      if (url.pathname === '/api/v1/admin/custodia/volumes/v1') return json(volume);
      if (url.pathname === '/api/v1/admin/custodia/volumes/v1/movimentos') return json(page([movement('mv1', 'depot-receive')]));
      return undefined;
    });
    renderAt('/admin/operacao/custodia/volumes/v1', '/admin/operacao/custodia/volumes/:id', <CustodyVolumePage />);
    expect(await screen.findByText('Recebimento no depósito')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /^Compensar/ })).not.toBeInTheDocument();
  });
});

const reconciliation: ReconciliationView = {
  id: 'rc1',
  version: 2,
  createdAt: ts,
  updatedAt: ts,
  branchId: BRANCH_A,
  depotId: 'd1',
  status: 'open',
  occurredAt: ts,
  actorId: 'm1',
  items: [
    { id: 'i1', volumeId: 'v1', scannedCode: 'VAAAA1111', result: 'ok' },
    { id: 'i2', volumeId: 'v2', scannedCode: null, result: 'missing' },
    { id: 'i3', volumeId: null, scannedCode: 'VZZZZ0000', result: 'unexpected' },
  ],
  unknownCount: 1,
};

describe('conciliação (TL-12-04)', () => {
  it('supervisor registra a tratativa com decisões, motivo e If-Match', async () => {
    signIn(['custodia.read', 'custodia.resolve']);
    const fetchMock = mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/custodia/conciliacoes/rc1' && (init.method ?? 'GET') === 'GET') return json(reconciliation);
      if (url.pathname === '/api/v1/admin/custodia/conciliacoes/rc1/resolver') return json({ ...reconciliation, version: 3, status: 'resolved' });
      return undefined;
    });
    const user = userEvent.setup();
    renderAt('/admin/operacao/custodia/conciliacoes/rc1', '/admin/operacao/custodia/conciliacoes/:id', <ReconciliationDetailPage />);
    expect(await screen.findByText('1 leitura(s) não correspondem a nenhum volume conhecido.')).toBeInTheDocument();
    const missing = screen.getByLabelText('Decisão para volume v2');
    expect(within(missing).queryByRole('option', { name: 'Aceitar a contagem' })).not.toBeInTheDocument();
    await user.selectOptions(missing, 'keep-blocked');
    await user.selectOptions(screen.getByLabelText('Decisão para VZZZZ0000'), 'accept-count');
    await user.click(screen.getByRole('button', { name: 'Registrar tratativa' }));
    expect((await screen.findAllByText('Informe o motivo da tratativa.')).length).toBeGreaterThan(0);
    await user.type(screen.getByLabelText(/^Motivo da tratativa/), 'Contagem conferida pelo supervisor');
    await user.click(screen.getByRole('button', { name: 'Registrar tratativa' }));
    await waitFor(() => expect(fetchMock.mock.calls.some(([u]) => String(u).endsWith('/resolver'))).toBe(true));
    const init = fetchMock.mock.calls.find(([u]) => String(u).endsWith('/resolver'))?.[1] as RequestInit;
    expect(header(init, 'If-Match')).toBe('"v2"');
    expect(bodyOf(init)).toMatchObject({
      reason: 'Contagem conferida pelo supervisor',
      items: [expect.objectContaining({ itemId: 'i2', decision: 'keep-blocked' }), expect.objectContaining({ itemId: 'i3', decision: 'accept-count' })],
    });
  });

  it('operador sem custodia.resolve só consulta', async () => {
    signIn(['custodia.read']);
    mockFetch((url) => (url.pathname === '/api/v1/admin/custodia/conciliacoes/rc1' ? json(reconciliation) : undefined));
    renderAt('/admin/operacao/custodia/conciliacoes/rc1', '/admin/operacao/custodia/conciliacoes/:id', <ReconciliationDetailPage />);
    expect(await screen.findByText('A tratativa das divergências é feita por supervisor.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Registrar tratativa' })).not.toBeInTheDocument();
  });
});

const dispatch = (over: Partial<DispatchDetail> = {}): DispatchDetail => ({
  id: 'dp1',
  version: 3,
  createdAt: ts,
  updatedAt: ts,
  branchId: BRANCH_A,
  manifestId: 'mf1',
  depotId: 'd1',
  status: 'open',
  releasedAt: null,
  expected: 2,
  checked: 0,
  manifestNumber: 'ROM-CTR-2026-000001',
  manifestRevision: 1,
  courierId: 'c1',
  vehicleId: 'vh1',
  items: [
    { volumeId: 'v1', code: 'VAAAA1111', status: 'pending' },
    { volumeId: 'v2', code: 'VBBBB2222', status: 'pending' },
  ],
  discrepancies: [],
  reason: null,
  ...over,
});

describe('conferência de expedição (TL-13-02)', () => {
  it('confere as leituras (avaria separada) e libera mostrando total e entregador', async () => {
    signIn(['expedicao.read', 'expedicao.check', 'expedicao.release', 'expedicao.cancel', 'frota.read']);
    let current = dispatch();
    const fetchMock = mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/expedicoes/dp1' && (init.method ?? 'GET') === 'GET') return json(current);
      if (url.pathname === '/api/v1/admin/entregadores') return json(page([{ id: 'c1', code: 'E1', name: 'Entregador Fictício' }]));
      if (url.pathname === '/api/v1/admin/expedicoes/dp1/conferir') {
        current = dispatch({ version: 4, status: 'checked', checked: 2, items: current.items.map((i) => ({ ...i, status: 'checked' })) });
        return json(current);
      }
      if (url.pathname === '/api/v1/admin/expedicoes/dp1/liberar') {
        current = dispatch({ version: 5, status: 'released', releasedAt: ts, checked: 2 });
        return json(current);
      }
      return undefined;
    });
    const user = userEvent.setup();
    renderAt('/admin/operacao/expedicao/dp1', '/admin/operacao/expedicao/:id', <DispatchDetailPage />);
    expect(await screen.findByRole('heading', { level: 1, name: 'Expedição ROM-CTR-2026-000001' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Liberar saída' })).not.toBeInTheDocument();
    const input = screen.getByLabelText('Código lido ou digitado');
    await user.type(input, 'VAAAA1111{Enter}');
    await user.click(screen.getByLabelText('Próxima leitura com avaria'));
    await user.type(input, 'VBBBB2222{Enter}');
    await user.click(screen.getByRole('button', { name: 'Conferir leituras' }));
    await screen.findByRole('button', { name: 'Liberar saída' });
    const check = fetchMock.mock.calls.find(([u]) => String(u).endsWith('/conferir'))?.[1] as RequestInit;
    expect(header(check, 'If-Match')).toBe('"v3"');
    expect(bodyOf(check)).toEqual({ scannedCodes: ['VAAAA1111'], damagedCodes: ['VBBBB2222'] });

    await user.click(screen.getByRole('button', { name: 'Liberar saída' }));
    const dialog = await screen.findByRole('dialog', { name: 'Liberar saída' });
    expect(within(dialog).getByText('2')).toBeInTheDocument();
    expect(within(dialog).getByText('E1 · Entregador Fictício')).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Liberar' }));
    expect(await screen.findByText('Expedição liberada')).toBeInTheDocument();
    const release = fetchMock.mock.calls.find(([u]) => String(u).endsWith('/liberar'))?.[1] as RequestInit;
    expect(header(release, 'If-Match')).toBe('"v4"');
    expect(bodyOf(release).occurredAt).toBeTruthy();
  });

  it('mostra as divergências e quem só lê não confere', async () => {
    signIn(['expedicao.read']);
    mockFetch((url) =>
      url.pathname === '/api/v1/admin/expedicoes/dp1'
        ? json(dispatch({ discrepancies: [{ code: 'VAAAA1111', reason: 'missing', count: 1 }, { code: null, reason: 'unexpected', count: 2 }] }))
        : undefined,
    );
    renderAt('/admin/operacao/expedicao/dp1', '/admin/operacao/expedicao/:id', <DispatchDetailPage />);
    expect(await screen.findByText('Divergências da última conferência')).toBeInTheDocument();
    expect(screen.getByText(/2 código\(s\) não reconhecido\(s\)/)).toBeInTheDocument();
    expect(screen.queryByLabelText('Código lido ou digitado')).not.toBeInTheDocument();
    expect(screen.getByText('Nenhuma ação disponível para a situação atual ou para o seu perfil.')).toBeInTheDocument();
  });
});

const transfer = (over: Partial<TransferDetail> = {}): TransferDetail => ({
  id: 'tr1',
  version: 2,
  createdAt: ts,
  updatedAt: ts,
  fromBranchId: BRANCH_A,
  toBranchId: BRANCH_B,
  fromDepotId: 'd1',
  toDepotId: 'd2',
  status: 'prepared',
  sentAt: null,
  closedAt: null,
  number: 'TRF-CTR-2026-000001',
  expected: 2,
  sent: 0,
  received: 0,
  responsibleId: 'm1',
  reason: null,
  items: [
    { volumeId: 'v1', code: 'VAAAA1111', status: 'planned' },
    { volumeId: 'v2', code: 'VBBBB2222', status: 'planned' },
  ],
  fileReady: false,
  discrepancies: [],
  ...over,
});

const transferCaps = ['expedicao.read-transfer', 'expedicao.ship-transfer', 'expedicao.receive-transfer', 'expedicao.cancel-transfer', 'expedicao.download-transfer'];

describe('transferência (TL-13-04)', () => {
  it('a origem embarca com leitura exata e If-Match; o destino não vê o embarque', async () => {
    signIn(transferCaps, [BRANCH_A]);
    let current = transfer();
    const fetchMock = mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/transferencias/tr1' && (init.method ?? 'GET') === 'GET') return json(current);
      if (url.pathname === '/api/v1/admin/transferencias/tr1/embarcar') {
        current = transfer({ version: 3, status: 'in-transit', sent: 2, fileReady: true });
        return json(current);
      }
      return undefined;
    });
    const user = userEvent.setup();
    renderAt('/admin/operacao/transferencias/tr1', '/admin/operacao/transferencias/:id', <TransferDetailPage />);
    await user.click(await screen.findByRole('button', { name: 'Embarcar' }));
    expect(screen.queryByRole('button', { name: 'Receber chegada' })).not.toBeInTheDocument();
    const dialog = await screen.findByRole('dialog', { name: 'Embarcar transferência' });
    const input = within(dialog).getByLabelText('Código lido ou digitado');
    await user.type(input, 'VAAAA1111{Enter}');
    await user.type(input, 'VBBBB2222{Enter}');
    expect(within(dialog).getByText(/0 faltante\(s\) de 2 esperado\(s\)/)).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Confirmar embarque' }));
    expect(await screen.findByRole('button', { name: 'Imprimir relação' })).toBeInTheDocument();
    const ship = fetchMock.mock.calls.find(([u]) => String(u).endsWith('/embarcar'))?.[1] as RequestInit;
    expect(header(ship, 'If-Match')).toBe('"v2"');
    expect(bodyOf(ship).scannedCodes).toEqual(['VBBBB2222', 'VAAAA1111']);
  });

  it('o destino recebe a chegada parcial e não embarca nem cancela', async () => {
    signIn(transferCaps, [BRANCH_B]);
    mockFetch((url, init) => (url.pathname === '/api/v1/admin/transferencias/tr1' && (init.method ?? 'GET') === 'GET' ? json(transfer({ status: 'in-transit', sent: 2, fileReady: true, items: transfer().items.map((i) => ({ ...i, status: 'in-transit' })) })) : undefined));
    renderAt('/admin/operacao/transferencias/tr1', '/admin/operacao/transferencias/:id', <TransferDetailPage />);
    expect(await screen.findByRole('button', { name: 'Receber chegada' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Embarcar' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Cancelar transferência' })).not.toBeInTheDocument();
    // Sem custodia.resolve, não trata faltantes.
    expect(screen.queryByRole('button', { name: 'Tratar faltantes' })).not.toBeInTheDocument();
  });
});
