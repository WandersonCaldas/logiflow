import type { ReactNode } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router';
import { authStore } from '../auth/runtime';
import { queryClient } from '../lib/queryClient';
import type { Context, SessionView } from '../api/types';
import type { QuoteView, TariffInput, TariffView } from '../api/tarifas';
import { TariffsPage } from '../pages/admin/financeiro/TariffsPage';
import { SimulatorPage } from '../pages/admin/financeiro/SimulatorPage';
import { formatMoney, fromBands, isDecimal, sumParts, toBands, validateTariff } from '../pages/admin/financeiro/shared';
import { adminNav, filterNav } from '../layouts/nav';

const adminCtx: Context = { membershipId: 'm1', tenantId: 't1', tenantName: 'Transportes Exemplo', portal: 'admin', branches: [], allBranches: true };

function signIn(permissions: string[]) {
  authStore.apply({ stage: 'ready', accessToken: 'tok', expiresIn: 600, context: adminCtx });
  const session: SessionView = { context: adminCtx, user: { id: 'u1', name: 'Ana Exemplo', email: 'ana@exemplo.test' }, stage: 'ready', permissions, mfaEnabled: true, sessions: [] };
  queryClient.setQueryData(['auth', 'session', 'ready', adminCtx.membershipId], session);
}

function renderAt(path: string, element: ReactNode) {
  return render(
    <QueryClientProvider client={queryClient}>
      <MemoryRouter initialEntries={[path]}>
        <Routes>
          <Route path="*" element={element} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

const ts = '2026-01-01T00:00:00Z';
const page = <T,>(items: T[]) => ({ items, page: 1, pageSize: 25, total: items.length });
const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
const problem = (status: number, code: string, extra: Record<string, unknown> = {}) =>
  new Response(JSON.stringify({ status, code, title: code, ...extra }), { status, headers: { 'Content-Type': 'application/problem+json' } });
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
  queryClient.clear();
  authStore.clear();
});

const addr = { cep: '01001000', uf: 'SP', municipality: 'São Paulo', street: 'Praça Exemplo', number: '1', district: 'Centro' };
const branches = [{ id: 'b1', version: 1, createdAt: ts, updatedAt: ts, code: 'CEN', name: 'Centro', timezone: 'America/Sao_Paulo', address: addr, calendarId: 'cal1', active: true }];
const clients = [{ id: 'c1', version: 1, createdAt: ts, updatedAt: ts, code: 'LOJA', name: 'Loja Fictícia', branchIds: ['b1'], defaultBranchId: 'b1', portalEnabled: true, active: true }];
const services = [{ id: 's1', version: 1, createdAt: ts, updatedAt: ts, code: 'EXPRESSO', name: 'Expresso', revision: 1, status: 'current', kind: 'delivery', active: true }];

const bands = [
  { fromKg: '0', toKg: '10', base: '12.00', minimum: '12.00', allowanceKg: '2', ratePerKg: '2.00' },
  { fromKg: '10', toKg: null, base: '30.00', minimum: '0', allowanceKg: '10', ratePerKg: '1.50' },
];

const tariff = (over: Partial<TariffView> = {}): TariffView => ({
  id: 't1',
  version: 3,
  createdAt: ts,
  updatedAt: ts,
  name: 'Geral Expresso',
  serviceId: 's1',
  serviceCode: 'EXPRESSO',
  branchId: null,
  clientId: null,
  areaId: null,
  from: '2027-01-01T03:00:00Z',
  until: null,
  volumetricFactor: '300',
  bands,
  extras: [{ code: 'SEGURO', label: 'Seguro', amount: '1.00' }],
  status: 'draft',
  revision: 2,
  situation: 'draft',
  publishedAt: null,
  publishReason: null,
  ...over,
});

const base = (): TariffInput => ({ name: 'Tabela', serviceId: 's1', from: '2027-01-01T03:00:00Z', until: null, volumetricFactor: '300', bands, extras: [] });

describe('M07 · regras locais do editor', () => {
  it('faixas contíguas: início derivado do fim da anterior, última aberta', () => {
    const rows = fromBands(bands);
    expect(rows.map((r) => r.toKg)).toEqual(['10', '']);
    expect(toBands(rows).map((b) => [b.fromKg, b.toKg])).toEqual([
      ['0', '10'],
      ['10', null],
    ]);
    const grown = toBands([{ ...rows[0]! }, { ...rows[1]!, toKg: '30' }, { toKg: '', base: '55', minimum: '0', allowanceKg: '30', ratePerKg: '1.2' }]);
    expect(grown.map((b) => [b.fromKg, b.toKg])).toEqual([
      ['0', '10'],
      ['10', '30'],
      ['30', null],
    ]);
  });

  it('valida nome, serviço, área sem filial, vigência, faixas e extras', () => {
    expect(validateTariff(base())).toEqual({});
    const e = validateTariff({
      ...base(),
      name: ' ',
      serviceId: '',
      areaId: 'a1',
      until: '2026-12-01T00:00:00Z',
      volumetricFactor: 'x',
      bands: [{ ...bands[0]!, toKg: '0' }, { ...bands[1]!, fromKg: '0', base: '' }],
      extras: [
        { code: 'SEGURO', label: 'Seguro', amount: '-1.50' },
        { code: 'seguro', label: '', amount: '1.234' },
      ],
    });
    expect(Object.keys(e).sort()).toEqual(['areaId', 'bands.0.toKg', 'bands.1.base', 'extras.1.amount', 'extras.1.code', 'extras.1.label', 'name', 'serviceId', 'until', 'volumetricFactor']);
    expect(e['extras.1.code']).toMatch(/repetido/);
    expect(validateTariff({ ...base(), bands: [] }).bands).toBeDefined();
  });

  it('decimais, soma em centavos e formato BRL', () => {
    expect(isDecimal('12.50', 2)).toBe(true);
    expect(isDecimal('12.505', 2)).toBe(false);
    expect(isDecimal('-1', 2)).toBe(false);
    expect(isDecimal('-1', 2, true)).toBe(true);
    expect(sumParts([{ kind: 'base', label: 'b', amount: '0.10' }, { kind: 'extra', label: 'e', amount: '0.20' }])).toBe(0.3);
    expect(formatMoney('15.00').replace(/\s/g, ' ')).toBe('R$ 15,00');
  });

  it('navegação: grupo Financeiro só com a capacidade', () => {
    expect(filterNav(adminNav, (c) => c === 'tarifas.quote').find((g) => g.id === 'financeiro')?.items.map((i) => i.label)).toEqual(['Simulador']);
    expect(filterNav(adminNav, () => false).find((g) => g.id === 'financeiro')).toBeUndefined();
  });
});

describe('TL-07-01 · Tabelas de preços', () => {
  const caps = ['tarifas.read', 'tarifas.edit', 'tarifas.publish', 'servicos.read', 'clientes.read', 'organizacao.read-branches'];
  const common: Handler = (url) => {
    if (url.pathname === '/api/v1/admin/filiais') return json(page(branches));
    if (url.pathname === '/api/v1/admin/clientes') return json(page(clients));
    if (url.pathname === '/api/v1/admin/servicos') return json(page(services));
    return undefined;
  };

  it('lista versões e publica rascunho com motivo, If-Match e Idempotency-Key', async () => {
    signIn(caps);
    const fetch = mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/tarifas') return json(page([tariff(), tariff({ id: 't0', version: 1, revision: 1, status: 'published', situation: 'current', publishedAt: ts, publishReason: 'Inicial' })]));
      if (url.pathname === '/api/v1/admin/tarifas/t1/publicar' && init.method === 'POST') return json(tariff({ status: 'published', situation: 'scheduled' }));
      return common(url, init);
    });
    renderAt('/admin/financeiro/tarifas', <TariffsPage />);
    const table = await screen.findByRole('table', { name: /Versões de tabelas de preço/ });
    expect(within(table).getByText('Rascunho')).toBeInTheDocument();
    expect(within(table).getByText('Vigente')).toBeInTheDocument();
    // Publicada: só "Nova versão"; rascunho: editar e publicar.
    expect(within(table).getAllByRole('button', { name: /^Editar/ })).toHaveLength(1);
    expect(within(table).getAllByRole('button', { name: /^Nova versão/ })).toHaveLength(1);

    await userEvent.click(within(table).getByRole('button', { name: /^Publicar/ }));
    const dialog = await screen.findByRole('dialog', { name: 'Publicar versão da tabela' });
    await userEvent.click(within(dialog).getByRole('button', { name: 'Publicar' }));
    expect(await within(dialog).findByText('Informe o motivo.')).toBeInTheDocument();
    await userEvent.type(within(dialog).getByLabelText(/Motivo da aprovação/), 'Reajuste anual aprovado');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Publicar' }));
    await waitFor(() => expect(fetch.mock.calls.some(([u]) => String(u).endsWith('/publicar'))).toBe(true));
    const [, init] = fetch.mock.calls.find(([u]) => String(u).endsWith('/publicar'))!;
    expect(header(init!, 'If-Match')).toBe('"v3"');
    expect(header(init!, 'Idempotency-Key')).toBeTruthy();
    expect(JSON.parse(init!.body as string)).toEqual({ reason: 'Reajuste anual aprovado' });
  });

  it('sobreposição de vigência mostra as dependências no diálogo', async () => {
    signIn(caps);
    mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/tarifas') return json(page([tariff()]));
      if (url.pathname.endsWith('/publicar'))
        return problem(409, 'DEPENDENCIA_ATIVA', { detail: 'Vigência sobreposta.', dependencies: [{ type: 'tarifa', id: 't9', label: 'Geral Expresso v1', count: 1 }] });
      return common(url, init);
    });
    renderAt('/admin/financeiro/tarifas', <TariffsPage />);
    await userEvent.click(await screen.findByRole('button', { name: /^Publicar/ }));
    const dialog = await screen.findByRole('dialog', { name: 'Publicar versão da tabela' });
    await userEvent.type(within(dialog).getByLabelText(/Motivo da aprovação/), 'Aprovação');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Publicar' }));
    expect(await within(dialog).findByRole('alert')).toBeInTheDocument();
    expect(screen.getByRole('dialog', { name: 'Publicar versão da tabela' })).toBeInTheDocument();
  });

  it('nova versão cria rascunho com UUID novo, If-None-Match e faixas contíguas', async () => {
    signIn(caps);
    const fetch = mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/tarifas') return json(page([tariff({ status: 'published', situation: 'current', revision: 1 })]));
      if (url.pathname.startsWith('/api/v1/admin/tarifas/') && init.method === 'PUT') return json(tariff({ id: url.pathname.split('/').pop()! }), 201);
      return common(url, init);
    });
    renderAt('/admin/financeiro/tarifas', <TariffsPage />);
    await userEvent.click(await screen.findByRole('button', { name: /^Nova versão/ }));
    const dialog = await screen.findByRole('dialog', { name: /Nova versão de Geral Expresso/ });
    // Sem início de vigência, a validação local leva à aba com erro.
    await userEvent.click(within(dialog).getByRole('button', { name: 'Salvar rascunho' }));
    expect(await within(dialog).findByText('Informe o início da vigência.', { selector: '.lf-field-error' })).toBeInTheDocument();
    await userEvent.type(within(dialog).getByLabelText(/Início da vigência/), '2999-01-01T08:00');
    await userEvent.click(within(dialog).getByRole('tab', { name: /Faixas de peso/ }));
    await userEvent.click(within(dialog).getByRole('button', { name: 'Adicionar faixa' }));
    await userEvent.type(within(dialog).getAllByLabelText(/Até \(kg/)[1]!, '30');
    const rows = within(dialog).getAllByRole('group', { name: /^Faixa \d/ });
    expect(rows).toHaveLength(3);
    for (const [label, v] of [['Frete base', '55'], ['Mínimo', '0'], ['Franquia', '30'], ['Valor por kg', '1.2']] as const) {
      const input = within(rows[2]!).getByLabelText(new RegExp(label));
      await userEvent.clear(input);
      await userEvent.type(input, v);
    }
    await userEvent.click(within(dialog).getByRole('button', { name: 'Salvar rascunho' }));
    await waitFor(() => expect(fetch.mock.calls.some(([, i]) => i?.method === 'PUT')).toBe(true));
    const [url, init] = fetch.mock.calls.find(([, i]) => i?.method === 'PUT')!;
    expect(String(url)).not.toContain('/admin/tarifas/t1');
    expect(header(init!, 'If-None-Match')).toBe('*');
    const body = JSON.parse(init!.body as string) as TariffInput;
    expect(body.bands.map((b) => [b.fromKg, b.toKg])).toEqual([
      ['0', '10'],
      ['10', '30'],
      ['30', null],
    ]);
    expect(body.extras).toEqual([{ code: 'SEGURO', label: 'Seguro', amount: '1.00' }]);
  });

  it('sem tarifas.edit não oferece criação nem edição', async () => {
    signIn(['tarifas.read']);
    mockFetch((url, init) => (url.pathname === '/api/v1/admin/tarifas' ? json(page([tariff()])) : common(url, init)));
    renderAt('/admin/financeiro/tarifas', <TariffsPage />);
    expect(await screen.findByRole('button', { name: /^Detalhes/ })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Nova tabela' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /^Editar/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /^Publicar/ })).not.toBeInTheDocument();
  });
});

describe('TL-07-02 · Simulador', () => {
  const quote: QuoteView = {
    id: 'q1',
    tariffId: 't0',
    parts: [
      { kind: 'base', label: 'Frete base', amount: '12.00' },
      { kind: 'excess', label: 'Excedente', amount: '2.00' },
      { kind: 'extra', label: 'Seguro', amount: '1.00', code: 'SEGURO' },
    ],
    actualKg: '3',
    billableKg: '3',
    cubicM: '0.006',
    total: '15.00',
    expiresAt: '2027-01-01T03:15:00Z',
    volumetricKg: '1.8',
    tariff: { id: 't0', name: 'Geral Expresso', revision: 1, serviceCode: 'EXPRESSO', branchId: null, clientId: null, areaId: null, from: ts, until: null, volumetricFactor: '300' },
    band: { index: 0, ...bands[0]!, toKg: '10' },
    availableExtras: [
      { code: 'SEGURO', label: 'Seguro', amount: '1.00' },
      { code: 'AGENDADA', label: 'Entrega agendada', amount: '5.00' },
    ],
  };
  const common: Handler = (url) => {
    if (url.pathname === '/api/v1/admin/filiais') return json(page(branches));
    if (url.pathname === '/api/v1/admin/clientes') return json(page(clients));
    if (url.pathname === '/api/v1/admin/servicos') return json(page(services));
    return undefined;
  };

  it('simula com volumes e extras e mostra a composição', async () => {
    signIn(['tarifas.quote', 'servicos.read', 'clientes.read', 'organizacao.read-branches']);
    const fetch = mockFetch((url, init) => (url.pathname === '/api/v1/admin/cotacoes' ? json(quote, 201) : common(url, init)));
    renderAt('/admin/financeiro/simulador', <SimulatorPage />);
    const form = await screen.findByRole('form', { name: 'Simulação de preço' });
    await userEvent.click(within(form).getByRole('button', { name: 'Simular preço' }));
    expect(await within(form).findByText('Escolha o serviço.', { selector: '.lf-field-error' })).toBeInTheDocument();
    await waitFor(() => expect(within(form).getByRole('option', { name: 'EXPRESSO · Expresso' })).toBeInTheDocument());
    await userEvent.selectOptions(within(form).getByLabelText(/Serviço/), 's1');
    await waitFor(() => expect(within(form).getByRole('option', { name: 'LOJA · Loja Fictícia' })).toBeInTheDocument());
    await userEvent.selectOptions(within(form).getByLabelText(/Cliente/), 'c1');
    await userEvent.selectOptions(within(form).getByLabelText(/Filial/), 'b1');
    await userEvent.type(within(form).getByLabelText(/Peso/), '3');
    await userEvent.type(within(form).getByLabelText(/Compr/), '20');
    await userEvent.type(within(form).getByLabelText(/Largura/), '20');
    await userEvent.type(within(form).getByLabelText(/Altura/), '15');
    await userEvent.type(within(form).getByLabelText(/Códigos de extras/), 'seguro');
    await userEvent.click(within(form).getByRole('button', { name: 'Simular preço' }));
    expect(await screen.findByTestId('quote-total')).toHaveTextContent(/15,00/);
    const [, init] = fetch.mock.calls.find(([u]) => String(u).endsWith('/admin/cotacoes'))!;
    expect(JSON.parse(init!.body as string)).toEqual({
      serviceId: 's1',
      clientId: 'c1',
      branchId: 'b1',
      volumes: [{ ordinal: 1, weightKg: '3', lengthCm: '20', widthCm: '20', heightCm: '15' }],
      extraCodes: ['SEGURO'],
    });
    expect(screen.getByRole('table', { name: /Composição do preço/ })).toBeInTheDocument();
    // Após a primeira simulação os extras da tabela aplicada viram caixas de seleção.
    expect(screen.getByRole('checkbox', { name: /Entrega agendada/ })).toBeInTheDocument();
  });

  it('sem tabela aplicável avisa TARIFA_AUSENTE', async () => {
    signIn(['tarifas.quote', 'servicos.read', 'clientes.read', 'organizacao.read-branches']);
    mockFetch((url, init) => (url.pathname === '/api/v1/admin/cotacoes' ? problem(422, 'TARIFA_AUSENTE', { detail: 'Sem tarifa.' }) : common(url, init)));
    renderAt('/admin/financeiro/simulador', <SimulatorPage />);
    const form = await screen.findByRole('form', { name: 'Simulação de preço' });
    await waitFor(() => expect(within(form).getByRole('option', { name: 'EXPRESSO · Expresso' })).toBeInTheDocument());
    await userEvent.selectOptions(within(form).getByLabelText(/Serviço/), 's1');
    await waitFor(() => expect(within(form).getByRole('option', { name: 'LOJA · Loja Fictícia' })).toBeInTheDocument());
    await userEvent.selectOptions(within(form).getByLabelText(/Cliente/), 'c1');
    await userEvent.selectOptions(within(form).getByLabelText(/Filial/), 'b1');
    for (const [l, v] of [[/Peso/, '1'], [/Compr/, '1'], [/Largura/, '1'], [/Altura/, '1']] as const) await userEvent.type(within(form).getByLabelText(l), v);
    await userEvent.click(within(form).getByRole('button', { name: 'Simular preço' }));
    expect(await screen.findByText('Sem tabela de preço.')).toBeInTheDocument();
  });

  it('ajuste por encomenda usa If-Match da encomenda e chave estável na repetição', async () => {
    signIn(['tarifas.adjust']);
    const shipmentId = '7f1c1a52-0f53-4f7e-9d47-1c1c5c1b0a01';
    const price = {
      shipmentId,
      shipmentVersion: 4,
      invoiced: false,
      snapshot: { id: 'p1', shipmentId, branchId: 'b1', clientId: 'c1', serviceId: 's1', serviceCode: 'EXPRESSO', tariffId: 't0', tariffRevision: 1, quoteId: null, parts: quote.parts, actualKg: '3', billableKg: '3', cubicM: '0.006', total: '15.00', acceptedAt: ts, explicitReason: null },
      adjustments: [],
      currentTotal: '15.00',
    };
    let attempts = 0;
    const fetch = mockFetch((url, init) => {
      if (url.pathname === `/api/v1/admin/encomendas/${shipmentId}/preco`) return json(price);
      if (url.pathname.endsWith('/ajustes-de-preco') && init.method === 'POST') {
        attempts++;
        return attempts === 1 ? problem(503, 'INDISPONIVEL', { detail: 'Tente novamente.' }) : json({ id: 'a1' }, 201);
      }
      return undefined;
    });
    renderAt('/admin/financeiro/simulador', <SimulatorPage />);
    expect(screen.queryByRole('form', { name: 'Simulação de preço' })).not.toBeInTheDocument();
    await userEvent.type(screen.getByLabelText(/Encomenda/), shipmentId);
    await userEvent.click(screen.getByRole('button', { name: 'Consultar preço' }));
    expect(await screen.findByTestId('shipment-current-total')).toHaveTextContent(/15,00/);
    const form = screen.getByRole('form', { name: 'Registrar ajuste' });
    await userEvent.type(within(form).getByLabelText(/Valor do ajuste/), '-2,50');
    await userEvent.type(within(form).getByLabelText(/Motivo/), 'Avaria parcial');
    await userEvent.click(within(form).getByRole('button', { name: 'Registrar ajuste' }));
    await waitFor(() => expect(attempts).toBe(1));
    await userEvent.click(within(form).getByRole('button', { name: 'Registrar ajuste' }));
    await waitFor(() => expect(attempts).toBe(2));
    const posts = fetch.mock.calls.filter(([u, i]) => String(u).endsWith('/ajustes-de-preco') && i?.method === 'POST');
    expect(header(posts[0]![1]!, 'If-Match')).toBe('"v4"');
    expect(header(posts[0]![1]!, 'Idempotency-Key')).toBe(header(posts[1]![1]!, 'Idempotency-Key'));
    expect(JSON.parse(posts[1]![1]!.body as string)).toEqual({ delta: '-2.50', reason: 'Avaria parcial' });
  });
});
