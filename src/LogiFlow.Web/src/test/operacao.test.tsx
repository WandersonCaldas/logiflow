import type { ReactNode } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router';
import { authStore } from '../auth/runtime';
import { queryClient } from '../lib/queryClient';
import type { Context, SessionView } from '../api/types';
import type { ClientShipmentDetail, PickupDetail, ShipmentDetail } from '../api/operacao';
import { adminNav, clientNav, filterNav } from '../layouts/nav';
import { checkContact, checkVolumes, checkWindow, toContact, toVolumes } from '../pages/operacao/shared';
import { isScannable, normalizeScan, ScanPage } from '../pages/admin/operacao/ScanPage';
import { PickupDetailPage } from '../pages/admin/operacao/PickupsPages';
import { ShipmentDetailPage, ShipmentNewPage } from '../pages/admin/operacao/ShipmentsPages';
import { ClientShipmentDetailPage } from '../pages/client/OperacaoPages';
import { jobKindLabel } from '../lib/labels';

const adminCtx: Context = { membershipId: 'm1', tenantId: 't1', tenantName: 'Transportes Exemplo', portal: 'admin', branches: [], allBranches: true };
const clientCtx: Context = { membershipId: 'm2', tenantId: 't1', tenantName: 'Transportes Exemplo', portal: 'client', clientId: 'c1', clientName: 'Loja Fictícia', branches: [], allBranches: false };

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
const problem = (status: number, code: string, extra: Record<string, unknown> = {}) =>
  new Response(JSON.stringify({ status, code, title: code, detail: 'Falha fictícia.', ...extra }), { status, headers: { 'Content-Type': 'application/problem+json' } });
const header = (init: RequestInit, name: string) => new Headers(init.headers).get(name);
type Handler = (url: URL, init: RequestInit) => Response | undefined;

function mockFetch(handler: Handler) {
  const fn = vi.fn(async (input: RequestInfo | URL, init: RequestInit = {}) => {
    const url = new URL(String(input), 'http://localhost');
    return handler(url, init) ?? json({ status: 404, code: 'NAO_ENCONTRADO' }, 404);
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

const addr = { cep: '01310100', uf: 'SP', municipality: 'São Paulo', street: 'Avenida Fictícia', number: '100', district: 'Bela Vista' };
const contact = { name: 'Contato Fictício', phone: '+5511911112222', email: 'contato@exemplo.test', address: addr };
const volume = (ordinal: number, over: Record<string, unknown> = {}) => ({
  id: `v${ordinal}`,
  version: 1,
  createdAt: ts,
  updatedAt: ts,
  branchId: 'b1',
  clientId: 'c1',
  shipmentId: 's1',
  ordinal,
  code: `V00000000000${ordinal}`,
  weightKg: '1.5',
  lengthCm: '10',
  widthCm: '10',
  heightCm: '100',
  state: 'no-custody',
  holder: { kind: 'none' },
  ...over,
});

const shipment = (over: Partial<ShipmentDetail> = {}): ShipmentDetail =>
  ({
    id: 's1',
    version: 3,
    createdAt: ts,
    updatedAt: ts,
    branchId: 'b1',
    clientId: 'c1',
    ref: 'PED-1',
    trackingCode: 'LFABCDEFGHJK',
    serviceId: 'sv1',
    window: null,
    acceptedAt: null,
    dueAt: null,
    trackingState: 'requested',
    destinationCity: 'São Paulo',
    counts: { expected: 2, delivered: 0, returned: 0, lost: 0, pending: 2 },
    flags: [],
    origin: contact,
    destination: { ...contact, name: 'Destinatária Fictícia' },
    recipientId: null,
    notes: null,
    extraCodes: ['SEGURO'],
    areaId: null,
    volumes: [volume(1), volume(2)],
    pickupId: null,
    ...over,
  }) as ShipmentDetail;

const pickup = (over: Partial<PickupDetail> = {}): PickupDetail => ({
  id: 'p1',
  version: 3,
  createdAt: ts,
  updatedAt: ts,
  branchId: 'b1',
  clientId: 'c1',
  ref: 'COL-1',
  serviceId: 'sv1',
  window: { startAt: '2099-01-01T11:00:00Z', endAt: '2099-01-01T15:00:00Z' },
  expectedVolumes: 2,
  courierId: null,
  status: 'requested',
  collectedAt: null,
  originCity: 'São Paulo',
  origin: contact,
  notes: 'Portão lateral',
  vehicleId: null,
  exception: null,
  shipmentIds: [],
  timeline: [{ id: 'e1', sequence: 1, eventType: 'pickup.created', occurredAt: ts, recordedAt: ts, actorId: 'u1', sourceId: null, summary: 'Coleta solicitada', changes: [] }],
  collectedVolumes: null,
  discrepancyReason: null,
  failureReasonCode: null,
  ...over,
});

// ------------------------------------------------------------------------------------------------ regras locais

describe('PK-04 · regras locais e navegação', () => {
  it('mostra Operação conforme capacidades nos dois portais', () => {
    const admin = filterNav(adminNav, (c) => ['coletas.read', 'minutas-etiquetas.scan'].includes(c));
    const ops = admin.find((g) => g.id === 'operacao');
    expect(ops?.items.map((i) => i.label)).toEqual(['Coletas', 'Leitura de volumes']);
    expect(filterNav(adminNav, () => false).find((g) => g.id === 'operacao')).toBeUndefined();
    const client = filterNav(clientNav, (c) => c === 'encomendas.read-client');
    expect(client.find((g) => g.id === 'operacao')?.items.map((i) => i.to)).toEqual(['/cliente/encomendas']);
    expect(jobKindLabel('documentos.emissao')).toBe('Emissão de minutas e etiquetas');
  });

  it('valida janela, volumes e contato como o servidor', () => {
    expect(checkWindow({ start: '2099-01-02T10:00', end: '2099-01-02T09:00' }, 'window')).toHaveProperty(['window.endAt']);
    expect(checkWindow({ start: '2099-01-01T10:00', end: '2099-03-01T10:00' }, 'window')['window.endAt']).toMatch(/31 dias/);
    expect(checkWindow({ start: '2000-01-01T10:00', end: '2000-01-01T12:00' }, 'window', { future: true })['window.endAt']).toMatch(/futuro/);
    expect(checkWindow({ start: '', end: '' }, 'window', { optional: true })).toEqual({});
    expect(checkVolumes([{ weightKg: '0', lengthCm: '10', widthCm: 'x', heightCm: '1' }])).toEqual({
      'volumes.0.weightKg': expect.any(String),
      'volumes.0.widthCm': expect.any(String),
    });
    expect(toVolumes([{ weightKg: '1.5', lengthCm: '10', widthCm: '10', heightCm: '100' }])).toEqual([{ ordinal: 1, weightKg: '1.5', lengthCm: '10', widthCm: '10', heightCm: '100' }]);
    const errs = checkContact({ name: '', phone: '11 9999', email: 'x', address: { ...addr, cep: '123' } }, 'origin');
    expect(Object.keys(errs).sort()).toEqual(['origin.address.cep', 'origin.email', 'origin.name', 'origin.phone']);
    expect(toContact({ name: ' Ana ', phone: '+55 (11) 91111-2222', email: '', address: { ...addr, cep: '01310-100' } })).toEqual({
      name: 'Ana',
      phone: '+5511911112222',
      email: null,
      address: addr,
    });
  });

  it('normaliza o código lido por teclado ou QR', () => {
    expect(normalizeScan('  v0001abc ')).toBe('V0001ABC');
    expect(isScannable('V0001ABC')).toBe(true);
    expect(isScannable('V-1')).toBe(false);
  });
});

// ------------------------------------------------------------------------------------------------ leitura

describe('PK-04 · estação de leitura', () => {
  it('consulta o código normalizado, mostra o volume e trata não encontrado', async () => {
    signIn(['minutas-etiquetas.scan']);
    const fetch = mockFetch((url) => {
      if (url.pathname === '/api/v1/admin/volumes/por-codigo/V000000000001') return json({ ...volume(1, { state: 'with-courier', holder: { kind: 'courier', id: 'k1' } }), shipmentState: 'in-operation', shipmentTrackingCode: 'LFABCDEFGHJK', shipmentVolumes: 2 });
      if (url.pathname.startsWith('/api/v1/admin/volumes/por-codigo/')) return problem(404, 'NAO_ENCONTRADO');
      return undefined;
    });
    renderAt('/', '/', <ScanPage />);
    const user = userEvent.setup();
    const input = screen.getByLabelText('Código lido ou digitado');
    expect(input).toHaveFocus();
    await user.type(input, ' v000000000001{Enter}');
    const result = await screen.findByTestId('scan-result');
    expect(within(result).getByText('V000000000001')).toBeInTheDocument();
    expect(within(result).getByText('1 de 2')).toBeInTheDocument();
    expect(within(result).getByText('Com entregador')).toBeInTheDocument();
    expect(within(result).getByRole('link', { name: 'LFABCDEFGHJK' })).toHaveAttribute('href', '/admin/operacao/encomendas/s1');
    expect(fetch.mock.calls[0]![0]).toBe('/api/v1/admin/volumes/por-codigo/V000000000001');
    await waitFor(() => expect(input).toHaveValue(''));

    await user.type(input, 'NAOEXISTE1{Enter}');
    expect(await screen.findByText('Volume não encontrado.')).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Leituras recentes' })).toBeInTheDocument();

    await user.type(input, 'a;b{Enter}');
    expect(screen.getByText(/Código inválido/)).toBeInTheDocument();
    expect(fetch).toHaveBeenCalledTimes(2);
  });
});

// ------------------------------------------------------------------------------------------------ coleta

describe('PK-04 · ficha da coleta', () => {
  it('oferece só as ações do estado e do perfil e aceita com If-Match', async () => {
    signIn(['coletas.read', 'coletas.schedule', 'coletas.cancel']);
    let current = pickup();
    const fetch = mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/coletas/p1' && (init.method ?? 'GET') === 'GET') return json(current);
      if (url.pathname === '/api/v1/admin/coletas/p1/aceitar') {
        current = pickup({ status: 'scheduled', version: 4 });
        return json(current);
      }
      return undefined;
    });
    renderAt('/admin/operacao/coletas/p1', '/admin/operacao/coletas/:id', <PickupDetailPage />);
    expect(await screen.findByRole('heading', { level: 1, name: 'Coleta COL-1' })).toBeInTheDocument();
    expect(screen.getByText('Coleta solicitada')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Registrar recolhimento' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Atribuir/ })).not.toBeInTheDocument();
    expect(screen.queryByLabelText('Valor (R$)')).not.toBeInTheDocument();
    const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: 'Aceitar e agendar' }));
    const dialog = await screen.findByRole('dialog', { name: 'Aceitar e agendar coleta' });
    expect(within(dialog).queryByText('Preço explícito (supervisor)')).not.toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Aceitar e agendar' }));
    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Aceitar e agendar coleta' })).not.toBeInTheDocument());
    const call = fetch.mock.calls.find(([u]) => String(u).endsWith('/aceitar'))!;
    expect(header(call[1]!, 'If-Match')).toBe('"v3"');
    expect(header(call[1]!, 'Idempotency-Key')).toBeTruthy();
    expect(JSON.parse(String(call[1]!.body))).toEqual({ window: { startAt: '2099-01-01T11:00:00.000Z', endAt: '2099-01-01T15:00:00.000Z' } });
    expect(await screen.findByRole('button', { name: 'Reagendar' })).toBeInTheDocument();
  });

  it('mostra versão desatualizada com opção de recarregar', async () => {
    signIn(['coletas.read', 'coletas.cancel']);
    mockFetch((url) => {
      if (url.pathname === '/api/v1/admin/coletas/p1/cancelar') return problem(412, 'VERSAO_DESATUALIZADA', { currentVersion: 4 });
      if (url.pathname === '/api/v1/admin/coletas/p1') return json(pickup({ status: 'scheduled' }));
      return undefined;
    });
    renderAt('/admin/operacao/coletas/p1', '/admin/operacao/coletas/:id', <PickupDetailPage />);
    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: 'Cancelar coleta' }));
    const dialog = await screen.findByRole('dialog', { name: 'Cancelar coleta' });
    await user.type(within(dialog).getByLabelText(/Motivo/), 'Cliente desistiu');
    await user.click(within(dialog).getAllByRole('button', { name: 'Cancelar coleta' }).at(-1)!);
    expect(await within(dialog).findByText('Versão desatualizada.')).toBeInTheDocument();
    expect(within(dialog).getByRole('button', { name: 'Carregar versão atual' })).toBeInTheDocument();
  });
});

// ------------------------------------------------------------------------------------------------ encomenda

describe('PK-04 · encomenda administrativa', () => {
  it('aceita com a cotação apresentada e emite etiquetas acompanhando o processamento', async () => {
    signIn(['encomendas.read', 'encomendas.accept', 'tarifas.quote', 'minutas-etiquetas.read', 'minutas-etiquetas.issue', 'minutas-etiquetas.download']);
    let current = shipment();
    let jobPolls = 0;
    const fetch = mockFetch((url, init) => {
      const method = init.method ?? 'GET';
      if (url.pathname === '/api/v1/admin/encomendas/s1' && method === 'GET') return json(current);
      if (url.pathname === '/api/v1/admin/cotacoes')
        return json({ id: 'q1', total: '15.00', parts: [{ kind: 'base', label: 'Frete base', amount: '14.00' }, { kind: 'extra', label: 'Seguro', amount: '1.00', code: 'SEGURO' }], tariff: { name: 'Tabela fictícia', revision: 1 } }, 201);
      if (url.pathname === '/api/v1/admin/encomendas/s1/aceitar') {
        current = shipment({ version: 4, trackingState: 'accepted', acceptedAt: ts, dueAt: '2026-12-08T19:00:00Z' });
        return json(current);
      }
      if (url.pathname === '/api/v1/admin/documentos') return json(page(jobPolls >= 1 ? [{ id: 'd1', version: 2, createdAt: ts, updatedAt: ts, shipmentId: 's1', volumeId: 'v1', kind: 'label', format: 'label100x150', number: 'V000000000001', revision: 1, status: 'active', templateVersion: 'pk04-v1', fileReady: true, issuedAt: ts }] : []));
      if (url.pathname === '/api/v1/admin/encomendas/s1/documentos') return json({ id: 'j1', status: 'queued' }, 202);
      if (url.pathname === '/api/v1/admin/processamentos/j1') {
        jobPolls++;
        return json({ id: 'j1', version: 1, createdAt: ts, updatedAt: ts, kind: 'documentos.emissao', status: 'completed', progress: 2, total: 2, resultAvailable: false, items: page([]) });
      }
      return undefined;
    });
    renderAt('/admin/operacao/encomendas/s1', '/admin/operacao/encomendas/:id', <ShipmentDetailPage />);
    expect(await screen.findByRole('heading', { level: 1, name: 'Encomenda PED-1' })).toBeInTheDocument();
    expect(screen.getByRole('table', { name: /Volumes da encomenda/ })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Emitir etiquetas' })).not.toBeInTheDocument();
    const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: 'Aceitar encomenda' }));
    const dialog = await screen.findByRole('dialog', { name: 'Aceitar encomenda' });
    expect(await within(dialog).findByTestId('accept-quote-total')).toHaveTextContent(/15,00/);
    await user.click(within(dialog).getByRole('button', { name: 'Aceitar e capturar preço' }));
    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Aceitar encomenda' })).not.toBeInTheDocument());
    const accept = fetch.mock.calls.find(([u]) => String(u).endsWith('/aceitar'))!;
    expect(JSON.parse(String(accept[1]!.body))).toEqual({ quoteId: 'q1' });
    expect(header(accept[1]!, 'If-Match')).toBe('"v3"');

    await user.click(await screen.findByRole('button', { name: 'Emitir etiquetas' }));
    const issue = await screen.findByRole('dialog', { name: 'Emitir etiquetas (100 × 150 mm)' });
    await user.click(within(issue).getByRole('button', { name: 'Emitir' }));
    const post = fetch.mock.calls.find(([u]) => String(u).endsWith('/encomendas/s1/documentos'))!;
    expect(JSON.parse(String(post[1]!.body))).toEqual({ kind: 'label', format: 'label100x150' });
    expect(await screen.findByRole('table', { name: 'Documentos operacionais' }, { timeout: 4000 })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Baixar PDF\s*Etiqueta V000000000001 revisão 1/ })).toBeInTheDocument();
  });

  it('recusa nova encomenda sem campos obrigatórios e mostra erros do servidor por campo', async () => {
    signIn(['encomendas.create', 'clientes.read', 'organizacao.read-branches', 'servicos.read']);
    mockFetch((url) => {
      if (url.pathname === '/api/v1/admin/clientes') return json(page([{ id: 'c1', version: 1, createdAt: ts, updatedAt: ts, code: 'LOJA', name: 'Loja Fictícia', branchIds: ['b1'], defaultBranchId: 'b1', portalEnabled: true, active: true }]));
      if (url.pathname === '/api/v1/admin/filiais') return json(page([{ id: 'b1', version: 1, createdAt: ts, updatedAt: ts, code: 'CTR', name: 'Centro', timezone: 'America/Sao_Paulo', address: addr, calendarId: 'cal', active: true }]));
      if (url.pathname === '/api/v1/admin/servicos') return json(page([{ id: 'sv1', version: 1, createdAt: ts, updatedAt: ts, code: 'EXPRESSO', name: 'Expresso', revision: 1, status: 'current', kind: 'delivery', active: true }]));
      if (url.pathname === '/api/v1/admin/encomendas') return problem(409, 'REFERENCIA_DUPLICADA', { errors: [{ field: '/ref', code: 'duplicada', message: 'Referência já usada com outro conteúdo.' }] });
      return undefined;
    });
    renderAt('/admin/operacao/encomendas/nova', '/admin/operacao/encomendas/nova', <ShipmentNewPage />);
    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: 'Registrar encomenda' }));
    const summary = await screen.findByRole('alert');
    expect(summary).toHaveTextContent('Cliente: Escolha o cliente.');
    expect(summary).toHaveTextContent('Volume 1: peso');

    await user.selectOptions(await screen.findByLabelText(/^Cliente/), 'c1');
    expect(screen.getByLabelText(/^Filial comercial/)).toHaveValue('b1');
    await user.type(screen.getByLabelText(/^Referência/), 'PED-9');
    await user.selectOptions(screen.getByLabelText(/^Serviço/), 'sv1');
    for (const group of ['Remetente', 'Destinatário']) {
      const fs = screen.getByRole('group', { name: group });
      await user.type(within(fs).getAllByLabelText(/^Nome/)[0]!, `${group} Fictício`);
      await user.type(within(fs).getByLabelText(/^CEP/), '01310100');
      await user.selectOptions(within(fs).getByLabelText(/^UF/), 'SP');
      await user.type(within(fs).getByLabelText(/^Município/), 'São Paulo');
      await user.type(within(fs).getByLabelText(/^Bairro/), 'Centro');
      await user.type(within(fs).getByLabelText(/^Logradouro/), 'Rua Exemplo');
      await user.type(within(fs).getByLabelText(/^Número/), '10');
    }
    const vol = screen.getByRole('group', { name: 'Volume 1' });
    await user.type(within(vol).getByLabelText(/^Peso/), '1,5');
    await user.type(within(vol).getByLabelText(/^Compr/), '10');
    await user.type(within(vol).getByLabelText(/^Largura/), '10');
    await user.type(within(vol).getByLabelText(/^Altura/), '10');
    await user.click(screen.getByRole('button', { name: 'Registrar encomenda' }));
    expect(await screen.findByText(/Referência: Referência já usada com outro conteúdo/)).toBeInTheDocument();
  });
});

// ------------------------------------------------------------------------------------------------ cliente

describe('PK-04 · rastreamento do cliente', () => {
  const detail = (over: Partial<ClientShipmentDetail> = {}): ClientShipmentDetail => ({
    id: 's1',
    version: 2,
    createdAt: ts,
    updatedAt: ts,
    ref: 'PED-1',
    trackingCode: 'LFABCDEFGHJK',
    serviceId: 'sv1',
    window: null,
    acceptedAt: ts,
    dueAt: '2026-12-08T19:00:00Z',
    trackingState: 'in-operation',
    destinationCity: 'São Paulo',
    counts: { expected: 2, delivered: 0, returned: 0, lost: 0, pending: 2 },
    flags: ['late'],
    destination: { municipality: 'São Paulo', uf: 'SP', cep: '01310100', street: 'Avenida Fictícia', number: '100', district: 'Bela Vista' },
    volumes: [
      { ordinal: 1, state: 'with-courier' },
      { ordinal: 2, state: 'no-custody' },
    ],
    eligibleActions: [],
    ...over,
  });

  it('mostra etapas, eventos publicados e imprime o comprovante', async () => {
    signIn(['encomendas.read-client', 'encomendas.cancel-client'], clientCtx);
    mockFetch((url) => {
      if (url.pathname === '/api/v1/cliente/encomendas/s1') return json(detail());
      if (url.pathname === '/api/v1/cliente/encomendas/s1/eventos')
        return json(page([{ eventType: 'shipment.accepted', occurredAt: ts, municipality: 'São Paulo', label: 'Pedido aceito' }, { eventType: 'pickup-collect', occurredAt: ts, municipality: 'São Paulo', label: 'Coletado', detail: '1 volume(s)' }]));
      if (url.pathname === '/api/v1/cliente/servicos') return json(page([]));
      return undefined;
    });
    const print = vi.spyOn(window, 'print').mockImplementation(() => {});
    renderAt('/cliente/encomendas/s1', '/cliente/encomendas/:id', <ClientShipmentDetailPage />);
    expect(await screen.findByRole('heading', { level: 1, name: 'Pedido PED-1' })).toBeInTheDocument();
    const steps = screen.getByRole('list', { name: 'Etapas do pedido' });
    expect(within(steps).getByText(/Em operação/).closest('li')).toHaveAttribute('aria-current', 'step');
    expect(screen.getByText('Atrasada')).toBeInTheDocument();
    expect(await screen.findByText('Coletado')).toBeInTheDocument();
    expect(screen.getByText('Com entregador')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Cancelar pedido' })).not.toBeInTheDocument();
    await userEvent.setup().click(screen.getByRole('button', { name: 'Imprimir comprovante' }));
    expect(print).toHaveBeenCalled();
  });

  it('cancela pedido ainda solicitado com motivo e If-Match', async () => {
    signIn(['encomendas.read-client', 'encomendas.cancel-client'], clientCtx);
    const fetch = mockFetch((url) => {
      if (url.pathname === '/api/v1/cliente/encomendas/s1') return json(detail({ trackingState: 'requested', acceptedAt: null, dueAt: null, flags: [], eligibleActions: ['cancel'] }));
      if (url.pathname === '/api/v1/cliente/encomendas/s1/eventos') return json(page([]));
      if (url.pathname === '/api/v1/cliente/encomendas/s1/cancelar') return json({ id: 's1', version: 3 });
      if (url.pathname === '/api/v1/cliente/servicos') return json(page([]));
      return undefined;
    });
    renderAt('/cliente/encomendas/s1', '/cliente/encomendas/:id', <ClientShipmentDetailPage />);
    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: 'Cancelar pedido' }));
    const dialog = await screen.findByRole('dialog', { name: 'Cancelar pedido' });
    await user.type(within(dialog).getByLabelText(/Motivo/), 'Pedido duplicado');
    await user.click(within(dialog).getAllByRole('button', { name: 'Cancelar pedido' }).at(-1)!);
    await waitFor(() => expect(fetch.mock.calls.some(([u]) => String(u).endsWith('/cancelar'))).toBe(true));
    const call = fetch.mock.calls.find(([u]) => String(u).endsWith('/cancelar'))!;
    expect(header(call[1]!, 'If-Match')).toBe('"v2"');
    expect(JSON.parse(String(call[1]!.body))).toEqual({ reason: 'Pedido duplicado' });
  });
});
