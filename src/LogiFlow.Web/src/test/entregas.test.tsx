import type { ReactNode } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router';
import { authStore } from '../auth/runtime';
import { queryClient } from '../lib/queryClient';
import type { Context, SessionView } from '../api/types';
import type { AttemptView, CorrectionView, DeliveryDetail, IncidentDetail, ProofView } from '../api/entregas';
import { adminNav, clientNav, filterNav } from '../layouts/nav';
import { volumeCodes } from '../pages/operacao/entregasShared';
import { DeliveryDetailPage } from '../pages/admin/operacao/EntregasPages';
import { IncidentDetailPage } from '../pages/admin/operacao/PosEntregaPages';
import { ClientProofsPage, ClientRedeliveryNewPage } from '../pages/client/EntregasPages';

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
const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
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

const holder = (kind: 'courier' | 'depot', id: string) => ({ kind, id, branchId: 'b1' });
const volume = (n: number, state: 'with-courier' | 'at-depot' | 'delivered' = 'with-courier') => ({
  id: `v${n}`,
  version: 1,
  createdAt: ts,
  updatedAt: ts,
  branchId: 'b1',
  clientId: 'c1',
  shipmentId: 's1',
  ordinal: n,
  code: `V00000000000${n}`,
  weightKg: '1.000',
  lengthCm: '10.0',
  widthCm: '10.0',
  heightCm: '10.0',
  state,
  holder: state === 'at-depot' ? holder('depot', 'd1') : holder('courier', 'k1'),
});

const delivery = (over: Partial<DeliveryDetail> = {}): DeliveryDetail => ({
  id: 's1',
  version: 7,
  createdAt: ts,
  updatedAt: ts,
  branchId: 'b1',
  clientId: 'c1',
  ref: 'PED-0001',
  trackingCode: 'LF7K2M9Q4X',
  serviceId: 'sv1',
  window: { startAt: ts, endAt: '2026-12-06T18:00:00Z' },
  acceptedAt: ts,
  dueAt: '2026-12-07T18:00:00Z',
  trackingState: 'in-operation',
  destinationCity: 'São Paulo',
  counts: { expected: 2, delivered: 0, returned: 0, lost: 0, pending: 2 },
  flags: [],
  attempts: 1,
  manifestId: 'mf1',
  courierId: 'k1',
  stopId: 'st1',
  volumes: [volume(1), volume(2)],
  requiredProofKinds: ['signature'],
  directAllowed: true,
  attemptLimit: 3,
  activeStop: { stopId: 'st1', manifestId: 'mf1', manifestNumber: 'ROM-0001', ordinal: 2, courierId: 'k1', window: { startAt: ts, endAt: ts }, volumeIds: ['v1', 'v2'], status: 'planned' },
  openIncidents: 1,
  destinationName: 'Destinatária Fictícia',
  destinationLine: 'Rua Exemplo, 100 · Centro · São Paulo/SP',
  ...over,
});

const attempt: AttemptView = {
  id: 'a1',
  shipmentId: 's1',
  stopId: 'st1',
  courierId: 'k1',
  attemptNo: 1,
  occurredAt: ts,
  outcome: 'failure',
  reasonCode: 'AUSENTE',
  notes: 'Portão fechado',
  proofId: null,
  reversesId: null,
  volumeIds: ['v1', 'v2'],
  direct: false,
  evidenceIds: [],
  compensatedVolumeIds: [],
  actorId: 'm1',
  recordedAt: ts,
};

const proof: ProofView = {
  id: 'p1',
  version: 2,
  createdAt: ts,
  updatedAt: ts,
  shipmentId: 's1',
  kind: 'delivery',
  revision: 1,
  receiverName: 'Recebedora Fictícia',
  relation: 'Portaria',
  method: 'signature',
  occurredAt: ts,
  internalNotes: null,
  status: 'validated',
  publishedAt: null,
  invalidationReason: null,
  files: [],
  branchId: 'b1',
  clientId: 'c1',
  trackingCode: 'LF7K2M9Q4X',
  attemptId: null,
  caseId: null,
  supersedesId: null,
  supersededById: null,
  filesRemoved: false,
};

const courier = { id: 'k1', code: 'E01', name: 'Entregador Exemplo', active: true };

describe('PK-09 · entregas, ocorrências, comprovantes e reversa', () => {
  it('mostra os itens de pós-entrega conforme as capacidades em cada portal', () => {
    const admin = (caps: string[]) => filterNav(adminNav, (c) => caps.includes(c)).flatMap((g) => g.items.map((i) => i.label));
    const client = (caps: string[]) => filterNav(clientNav, (c) => caps.includes(c)).flatMap((g) => g.items.map((i) => i.label));
    expect(admin(['entregas.read', 'ocorrencias.read', 'comprovantes.read', 'reversa.read'])).toEqual(expect.arrayContaining(['Entregas', 'Ocorrências', 'Comprovantes', 'Reversa']));
    expect(admin(['entregas.read'])).not.toContain('Reversa');
    expect(client(['comprovantes.read-client'])).toContain('Comprovantes');
    expect(client(['comprovantes.read-client'])).not.toContain('Reentregas');
    expect(volumeCodes(['v2', 'v1', 'x'], [volume(1), volume(2)])).toBe('V000000000001, V000000000002, +1');
  });

  it('registra a entrega na parada em execução com If-Match da encomenda e o comprovante validado', async () => {
    signIn(['entregas.read', 'entregas.finish', 'entregas.fail', 'frota.read']);
    let body: Record<string, unknown> | undefined;
    const fetch = mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/entregas/s1' && (init.method ?? 'GET') === 'GET') return json(delivery());
      if (url.pathname === '/api/v1/admin/entregas/s1/tentativas') return json(page([attempt]));
      if (url.pathname === '/api/v1/admin/entregadores') return json(page([courier]));
      if (url.pathname === '/api/v1/admin/comprovantes') return json(page([proof]));
      if (url.pathname === '/api/v1/admin/entregas/s1/concluir') {
        body = JSON.parse(String(init.body)) as Record<string, unknown>;
        return json(delivery({ version: 8, counts: { expected: 2, delivered: 2, returned: 0, lost: 0, pending: 0 } }));
      }
      return undefined;
    });
    const user = userEvent.setup();
    renderAt('/admin/operacao/entregas/s1', '/admin/operacao/entregas/:id', <DeliveryDetailPage />);
    expect(await screen.findByRole('heading', { name: 'Entrega PED-0001' })).toBeInTheDocument();
    expect(screen.getByText(/ROM-0001/)).toBeInTheDocument();
    expect(await screen.findByText(/motivo AUSENTE/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Registrar entrega' }));
    const dialog = await screen.findByRole('dialog', { name: 'Registrar entrega' });
    // Sem comprovante: validação local, nenhuma chamada de conclusão.
    await user.click(within(dialog).getByRole('button', { name: 'Registrar entrega' }));
    expect(await within(dialog).findAllByText('Escolha o comprovante validado.')).not.toHaveLength(0);
    const proofSelect = within(dialog).getByLabelText(/Comprovante validado/);
    await waitFor(() => expect(within(proofSelect).getAllByRole('option').length).toBeGreaterThan(1));
    await user.selectOptions(proofSelect, 'p1');
    expect(within(dialog).getByText(/Parada 2 do romaneio ROM-0001/)).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Registrar entrega' }));
    await waitFor(() => expect(body).toBeDefined());
    expect(body).toMatchObject({ volumeIds: ['v1', 'v2'], courierId: 'k1', stopId: 'st1', proofId: 'p1', directDepotId: null });
    const call = fetch.mock.calls.find((c) => String(c[0]).endsWith('/concluir'));
    expect(header(call?.[1] ?? {}, 'If-Match')).toBe('"v7"');
    expect(header(call?.[1] ?? {}, 'Idempotency-Key')).toBeTruthy();
  });

  it('exige motivo da entrega direta fora da parada e usa o depósito do volume como origem da posse', async () => {
    signIn(['entregas.read', 'entregas.finish', 'entregas.reverse', 'frota.read']);
    let body: Record<string, unknown> | undefined;
    mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/entregas/s1' && (init.method ?? 'GET') === 'GET') return json(delivery({ activeStop: null, volumes: [volume(1, 'at-depot'), volume(2, 'delivered')] }));
      if (url.pathname === '/api/v1/admin/entregadores') return json(page([courier]));
      if (url.pathname === '/api/v1/admin/comprovantes') return json(page([proof]));
      if (url.pathname === '/api/v1/admin/entregas/s1/concluir') {
        body = JSON.parse(String(init.body)) as Record<string, unknown>;
        return json(delivery());
      }
      return undefined;
    });
    const user = userEvent.setup();
    renderAt('/admin/operacao/entregas/s1', '/admin/operacao/entregas/:id', <DeliveryDetailPage />);
    await user.click(await screen.findByRole('button', { name: 'Registrar entrega' }));
    const dialog = await screen.findByRole('dialog', { name: 'Registrar entrega' });
    expect(within(dialog).getByRole('checkbox', { name: /Volume 2/ })).toBeDisabled();
    await user.click(within(dialog).getByRole('checkbox', { name: /Volume 1/ }));
    const proofSelect = within(dialog).getByLabelText(/Comprovante validado/);
    await waitFor(() => expect(within(proofSelect).getAllByRole('option').length).toBeGreaterThan(1));
    await user.selectOptions(proofSelect, 'p1');
    await user.click(within(dialog).getByRole('button', { name: 'Registrar entrega' }));
    expect(await within(dialog).findAllByText(/informe o motivo da entrega direta/)).not.toHaveLength(0);
    await user.type(within(dialog).getByLabelText(/Motivo da entrega direta/), 'Retirada no balcão');
    await user.click(within(dialog).getByRole('button', { name: 'Registrar entrega' }));
    await waitFor(() => expect(body).toBeDefined());
    expect(body).toMatchObject({ volumeIds: ['v1'], stopId: null, directReason: 'Retirada no balcão', directDepotId: 'd1' });
  });

  it('só aprova a correção de endereço com a reprecificação reconhecida', async () => {
    signIn(['ocorrencias.read', 'ocorrencias.decide', 'ocorrencias.manage']);
    const correction: CorrectionView = {
      id: 'cr1',
      version: 1,
      createdAt: ts,
      updatedAt: ts,
      shipmentId: 's1',
      incidentId: 'i1',
      oldAddress: { cep: '01001000', uf: 'SP', municipality: 'São Paulo', street: 'Rua Antiga', number: '1', district: 'Centro' },
      proposedAddress: { cep: '01002000', uf: 'SP', municipality: 'São Paulo', street: 'Rua Nova', number: '2', district: 'Sé' },
      status: 'pending',
      requesterId: 'm9',
      approverId: null,
      reason: 'Número trocado',
      decisionReason: null,
      decidedAt: null,
      channel: 'client',
    };
    const incident: IncidentDetail = {
      id: 'i1',
      version: 3,
      createdAt: ts,
      updatedAt: ts,
      branchId: 'b1',
      clientId: 'c1',
      shipmentId: 's1',
      reasonCode: 'CORRECAO-ENDERECO',
      assigneeId: null,
      occurredAt: ts,
      severity: 2,
      status: 'open',
      publicMessage: null,
      reasonLabel: 'Correção de endereço',
      publishedAt: null,
      volumeIds: ['v1'],
      trackingCode: 'LF7K2M9Q4X',
      notes: 'Nota interna sigilosa',
      evidenceIds: [],
      resolution: null,
      timeline: [],
      pendingCorrection: correction,
      corrections: [correction],
      publicLabel: null,
      category: 'delivery',
    };
    let body: Record<string, unknown> | undefined;
    const fetch = mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/ocorrencias/i1') return json(incident);
      if (url.pathname === '/api/v1/admin/correcoes-de-endereco/cr1/decidir') {
        body = JSON.parse(String(init.body)) as Record<string, unknown>;
        return json({ ...correction, status: 'approved', version: 2 });
      }
      return undefined;
    });
    const user = userEvent.setup();
    renderAt('/admin/operacao/ocorrencias/i1', '/admin/operacao/ocorrencias/:id', <IncidentDetailPage />);
    expect(await screen.findByText(/Nota interna sigilosa/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Decidir correção' }));
    const dialog = await screen.findByRole('dialog', { name: 'Decidir correção de endereço' });
    await user.type(within(dialog).getByLabelText(/Motivo da decisão/), 'Confirmado com o cliente');
    await user.click(within(dialog).getByRole('button', { name: 'Aprovar correção' }));
    expect(await within(dialog).findAllByText(/pode gerar ajuste de preço\./)).not.toHaveLength(0);
    expect(body).toBeUndefined();
    await user.click(within(dialog).getByRole('checkbox', { name: /ajuste de preço/ }));
    await user.click(within(dialog).getByRole('button', { name: 'Aprovar correção' }));
    await waitFor(() => expect(body).toMatchObject({ decision: 'approve', repriceAcknowledged: true, reason: 'Confirmado com o cliente' }));
    const call = fetch.mock.calls.find((c) => String(c[0]).endsWith('/decidir'));
    expect(header(call?.[1] ?? {}, 'If-Match')).toBe('"v1"');
  });

  it('lista comprovantes publicados ao cliente com download e pede reentrega de todos os volumes com insucesso', async () => {
    signIn(['comprovantes.read-client', 'comprovantes.download-client', 'reversa.request-client', 'encomendas.read-client'], clientCtx);
    let body: Record<string, unknown> | undefined;
    mockFetch((url, init) => {
      if (url.pathname === '/api/v1/cliente/comprovantes')
        return json(page([{ id: 'p1', version: 3, createdAt: ts, updatedAt: ts, shipmentId: 's1', kind: 'delivery', revision: 1, occurredAt: ts, publishedAt: ts, pdfAvailable: true, trackingCode: 'LF7K2M9Q4X', shipmentRef: 'PED-0001' }]));
      if (url.pathname === '/api/v1/cliente/encomendas') return json(page([{ id: 's1', version: 1, createdAt: ts, updatedAt: ts, ref: 'PED-0001', trackingCode: 'LF7K2M9Q4X', serviceId: 'sv1', trackingState: 'in-operation', destinationCity: 'São Paulo', counts: { expected: 1, delivered: 0, returned: 0, lost: 0, pending: 1 }, flags: [] }]));
      if (url.pathname === '/api/v1/cliente/reentregas') {
        body = JSON.parse(String(init.body)) as Record<string, unknown>;
        return json({ id: 'r1', version: 1, createdAt: ts, updatedAt: ts, shipmentId: 's1', kind: 'redelivery', status: 'requested', publicReason: 'x', counts: { pending: 1, resolved: 0 }, timeline: [], trackingCode: 'LF7K2M9Q4X', shipmentRef: 'PED-0001' }, 201);
      }
      return undefined;
    });
    const user = userEvent.setup();
    const view = renderAt('/cliente/comprovantes', '/cliente/comprovantes', <ClientProofsPage />);
    expect(await screen.findByRole('button', { name: 'Baixar comprovante de PED-0001' })).toBeInTheDocument();
    expect(screen.queryByText(/Observação interna/)).not.toBeInTheDocument();
    view.unmount();

    renderAt('/cliente/reentregas/nova?shipmentId=s1', '/cliente/reentregas/nova', <ClientRedeliveryNewPage />);
    await user.type(await screen.findByLabelText(/Motivo/), 'Estarei em casa amanhã');
    await user.click(screen.getByRole('button', { name: 'Solicitar reentrega' }));
    await waitFor(() => expect(body).toMatchObject({ shipmentId: 's1', volumeIds: [], reason: 'Estarei em casa amanhã', window: null }));
    expect(await screen.findByText('outra rota')).toBeInTheDocument();
  });
});
