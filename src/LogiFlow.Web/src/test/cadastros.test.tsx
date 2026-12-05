import type { ReactNode } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router';
import { authStore } from '../auth/runtime';
import { queryClient } from '../lib/queryClient';
import type { Context, SessionView } from '../api/types';
import type { AreaView, CalendarInput, EligibilityView, RecipientView, ServiceView, SettingsInput } from '../api/cadastros-types';
import { ClientsPage, validateClient } from '../pages/admin/cadastros/ClientsPage';
import { validateRecipient } from '../pages/admin/cadastros/RecipientEditor';
import { BookPage } from '../pages/admin/cadastros/RecipientsPage';
import { AreasPage, overlapPreview } from '../pages/admin/cadastros/AreasPage';
import { ServicesPage } from '../pages/admin/cadastros/ServicesPage';
import { businessDayPreview, CalendarsPage, validateCalendar } from '../pages/admin/config/CalendarsPage';
import { SettingsPage, validateSettings } from '../pages/admin/config/SettingsPage';
import { EligibilityResult } from '../components/EligibilityPanel';
import { emptyAddr, localToIso } from '../pages/admin/cadastros/shared';

const adminCtx: Context = { membershipId: 'm1', tenantId: 't1', tenantName: 'Transportes Exemplo', portal: 'admin', branches: [], allBranches: true };
const clientCtx: Context = { membershipId: 'm2', tenantId: 't1', tenantName: 'Transportes Exemplo', portal: 'client', clientId: 'c1', clientName: 'Loja Fictícia', branches: [], allBranches: false } as Context;

function signIn(ctx: Context, permissions: string[]) {
  authStore.apply({ stage: 'ready', accessToken: 'tok', expiresIn: 600, context: ctx });
  const session: SessionView = {
    context: ctx,
    user: { id: 'u1', name: 'Ana Exemplo', email: 'ana@exemplo.test' },
    stage: 'ready',
    permissions,
    mfaEnabled: true,
    sessions: [],
  };
  queryClient.setQueryData(['auth', 'session', 'ready', ctx.membershipId], session);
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
const addr = { cep: '01001000', uf: 'SP', municipality: 'São Paulo', street: 'Praça Exemplo', number: '1', district: 'Centro' };
const branches = [
  { id: 'b1', version: 1, createdAt: ts, updatedAt: ts, code: 'CEN', name: 'Centro', timezone: 'America/Sao_Paulo', address: addr, calendarId: 'cal1', active: true },
  { id: 'b2', version: 1, createdAt: ts, updatedAt: ts, code: 'ZN', name: 'Zona Norte', timezone: 'America/Sao_Paulo', address: addr, calendarId: 'cal1', active: true },
];

type Handler = (url: URL, init: RequestInit) => Response | undefined;

/** fetch simulado por método + caminho; registra as chamadas para inspeção. */
function mockFetch(handler: Handler) {
  const fn = vi.fn(async (input: RequestInfo | URL, init: RequestInit = {}) => {
    const url = new URL(String(input), 'http://localhost');
    return handler(url, init) ?? json({ status: 404, code: 'NAO_ENCONTRADO' }, 404);
  });
  vi.stubGlobal('fetch', fn);
  return fn;
}

const header = (init: RequestInit, name: string) => new Headers(init.headers).get(name);

afterEach(() => {
  vi.unstubAllGlobals();
  queryClient.clear();
  authStore.clear();
});

describe('TL-04-01 · Clientes', () => {
  it('validação local: filial padrão precisa estar entre as filiais do cliente', () => {
    const base = { code: 'C1', name: 'Cliente', billingAddress: addr, branchIds: ['b2'], defaultBranchId: 'b1', active: true, portalEnabled: false };
    expect(validateClient(base, false).defaultBranchId).toMatch(/precisa estar entre as filiais/);
    expect(validateClient({ ...base, branchIds: [] }, false).branchIds).toBeDefined();
    expect(validateClient({ ...base, defaultBranchId: 'b2' }, false)).toEqual({});
    expect(validateClient({ ...base, defaultBranchId: 'b2' }, true).reason).toBeDefined();
  });

  it('lista clientes e o editor só oferece como padrão as filiais escolhidas', async () => {
    signIn(adminCtx, ['clientes.read', 'clientes.manage', 'organizacao.read-branches']);
    mockFetch((url) => {
      if (url.pathname === '/api/v1/admin/clientes') return json(page([{ id: 'c1', version: 1, createdAt: ts, updatedAt: ts, code: 'LOJA', name: 'Loja Fictícia', branchIds: ['b1'], defaultBranchId: 'b1', portalEnabled: true, active: true }]));
      if (url.pathname === '/api/v1/admin/filiais') return json(page(branches));
      return undefined;
    });
    renderAt('/admin/cadastros/clientes', <ClientsPage />);
    expect(await screen.findByText('Loja Fictícia')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Novo cliente' }));
    const dialog = await screen.findByRole('dialog', { name: 'Novo cliente' });
    await userEvent.click(within(dialog).getByRole('button', { name: 'Cadastrar cliente' }));
    expect(await within(dialog).findByText('Escolha ao menos uma filial.', { selector: '.lf-field-error' })).toBeInTheDocument();

    await userEvent.click(within(dialog).getByLabelText('CEN · Centro'));
    await userEvent.click(within(dialog).getByLabelText('ZN · Zona Norte'));
    const select = within(dialog).getByLabelText(/Filial padrão/) as HTMLSelectElement;
    expect(select.value).toBe('b1');
    expect(within(select).getAllByRole('option').map((o) => o.textContent)).toEqual(['Selecione', 'CEN · Centro', 'ZN · Zona Norte']);
    await userEvent.click(within(dialog).getByLabelText('CEN · Centro'));
    expect(select.value).toBe('b2');
    expect(within(select).queryByRole('option', { name: 'CEN · Centro' })).not.toBeInTheDocument();
  });
});

describe('TL-04-02/03 · Destinatários', () => {
  const entry = (id: string, active: boolean) => ({ id, label: id, address: addr, active });

  it('endereço padrão precisa existir e estar ativo', () => {
    const base = { name: 'Maria Exemplo', addresses: [entry('a1', true), entry('a2', false)], defaultAddressId: 'a2', active: true };
    expect(validateRecipient(base).defaultAddressId).toMatch(/precisa estar ativo/);
    expect(validateRecipient({ ...base, defaultAddressId: 'a1' })).toEqual({});
    expect(validateRecipient({ ...base, addresses: [], defaultAddressId: '' }).addresses).toBeDefined();
    expect(validateRecipient({ ...base, defaultAddressId: 'a1', phone: '11999' }).phone).toBeDefined();
    expect(validateRecipient({ ...base, defaultAddressId: 'a1', addresses: [{ ...entry('a1', true), address: emptyAddr }] })['addresses.0.address.cep']).toBeDefined();
  });

  it('agenda do cliente lista destinatários e bloqueia padrão inativo no editor', async () => {
    signIn(clientCtx, ['clientes.read-book', 'clientes.manage-book']);
    const r: RecipientView = {
      id: 'r1',
      version: 2,
      createdAt: ts,
      updatedAt: ts,
      name: 'Maria Exemplo',
      email: 'maria@exemplo.test',
      defaultAddressId: 'a1',
      active: true,
      addresses: [entry('a1', true)],
    };
    const fetch = mockFetch((url) => (url.pathname === '/api/v1/cliente/destinatarios' ? json(page([r])) : undefined));
    renderAt('/cliente/destinatarios', <BookPage />);
    await userEvent.click(await screen.findByRole('button', { name: /Editar\s*Maria Exemplo/ }));
    expect(String(fetch.mock.calls[0]?.[0])).toContain('/cliente/destinatarios');
    const dialog = await screen.findByRole('dialog', { name: /Editar destinatário/ });
    await userEvent.click(within(dialog).getByLabelText('Ativo'));
    expect(within(dialog).getByRole('radio', { name: 'Endereço padrão' })).toBeDisabled();
    await userEvent.click(within(dialog).getByRole('button', { name: 'Salvar' }));
    expect(await within(dialog).findByText('O endereço padrão precisa estar ativo.')).toBeInTheDocument();
    expect(fetch.mock.calls.filter(([, init]) => init?.method === 'PUT')).toHaveLength(0);
  });
});

describe('TL-06-01 · Áreas: prévia de sobreposição', () => {
  const area = (id: string, firstCep: string, lastCep: string): AreaView => ({ id, version: 1, createdAt: ts, updatedAt: ts, branchId: 'b1', uf: 'SP', municipality: 'São Paulo', firstCep, lastCep, active: true });

  it('empate de comprimento é erro; faixa aninhada é permitida', () => {
    const others = [area('x', '01000000', '01099999'), area('y', '01050000', '01059999')];
    const tie = overlapPreview({ firstCep: '01050000', lastCep: '01149999' }, others);
    expect(tie.find((o) => o.area.id === 'x')?.kind).toBe('tie');
    const nested = overlapPreview({ firstCep: '01000000', lastCep: '01199999' }, others);
    expect(nested.map((o) => o.kind)).toEqual(['nested', 'nested']);
    expect(overlapPreview({ firstCep: '02000000', lastCep: '02099999' }, others)).toEqual([]);
  });

  it('editor mostra empate como erro e aninhamento como informação', async () => {
    signIn(adminCtx, ['servicos.read-areas', 'servicos.manage-areas', 'organizacao.read-branches']);
    const fetch = mockFetch((url) => {
      if (url.pathname === '/api/v1/admin/areas') return json(page([area('x', '01000000', '01099999')]));
      if (url.pathname === '/api/v1/admin/filiais') return json(page(branches));
      return undefined;
    });
    renderAt('/admin/cadastros/areas', <AreasPage />);
    await screen.findByText('São Paulo/SP');
    await userEvent.click(screen.getByRole('button', { name: 'Nova faixa' }));
    const dialog = await screen.findByRole('dialog', { name: 'Nova faixa de CEP' });
    await userEvent.selectOptions(within(dialog).getByLabelText(/Filial/), 'b1');
    await userEvent.type(within(dialog).getByLabelText(/CEP inicial/), '01050000');
    await userEvent.type(within(dialog).getByLabelText(/CEP final/), '01149999');
    expect(await within(dialog).findByText('Empate')).toBeInTheDocument();
    await userEvent.clear(within(dialog).getByLabelText(/CEP final/));
    await userEvent.type(within(dialog).getByLabelText(/CEP final/), '01059999');
    expect(await within(dialog).findByText(/a menor faixa vence/)).toBeInTheDocument();
    expect(within(dialog).getByText('Permitida')).toBeInTheDocument();
    expect(fetch.mock.calls.some(([u]) => String(u).includes('active=true'))).toBe(true);
  });
});

describe('TL-25-02 · Calendários', () => {
  const cal = (weekdays: CalendarInput['weekdays'], holidays: string[] = []): CalendarInput => ({
    code: 'PADRAO',
    name: 'Padrão',
    weekdays,
    holidays,
    effectiveAt: '2999-01-01T00:00:00Z',
    reason: 'Ajuste',
  });

  it('rejeita fechamento antes da abertura e janelas sobrepostas; aceita 24:00', () => {
    const e = validateCalendar(
      cal([
        { weekday: 1, windows: [{ opensAt: '10:00', closesAt: '09:00' }] },
        { weekday: 2, windows: [{ opensAt: '08:00', closesAt: '12:00' }, { opensAt: '11:00', closesAt: '14:00' }] },
        { weekday: 3, windows: [{ opensAt: '18:00', closesAt: '24:00' }] },
      ]),
    );
    expect(e['weekdays.0.windows.0.closesAt']).toMatch(/posterior à abertura/);
    expect(e['weekdays.1.windows.1.opensAt']).toMatch(/sobrepor/);
    expect(Object.keys(e).some((k) => k.startsWith('weekdays.2'))).toBe(false);
    expect(validateCalendar({ ...cal([]), holidays: ['2027-01-01', '2027-01-01'] }).holidays).toBeDefined();
  });

  it('prévia marca dias úteis, feriados e fechados', () => {
    // 2027-01-04 é segunda-feira.
    const days = businessDayPreview(cal([{ weekday: 1, windows: [{ opensAt: '08:00', closesAt: '18:00' }] }, { weekday: 2, windows: [{ opensAt: '08:00', closesAt: '18:00' }] }], ['2027-01-05']), '2027-01-04', 7);
    expect(days.map((d) => d.kind)).toEqual(['work', 'holiday', 'closed', 'closed', 'closed', 'closed', 'closed']);
    expect(days[0]?.windows).toBe('08:00–18:00');
  });

  it('editor exibe erro por janela e a prévia de 14 dias', async () => {
    signIn(adminCtx, ['configuracoes.read-calendar', 'configuracoes.manage-calendar']);
    mockFetch((url) => (url.pathname === '/api/v1/admin/calendarios' ? json(page([])) : undefined));
    renderAt('/admin/configuracoes/calendarios', <CalendarsPage />);
    await userEvent.click((await screen.findAllByRole('button', { name: 'Novo calendário' }))[0]!);
    const dialog = await screen.findByRole('dialog', { name: 'Novo calendário' });
    expect(within(dialog).getAllByRole('listitem').length).toBeGreaterThanOrEqual(14);
    const close = within(dialog).getAllByLabelText(/Fechamento 1/)[0]!;
    await userEvent.clear(close);
    await userEvent.type(close, '07:00');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Publicar versão' }));
    expect(await within(dialog).findByRole('link', { name: /Segunda, janela 1: fechamento/ })).toBeInTheDocument();
  });
});

describe('TL-06-02 · Serviços', () => {
  const svc: ServiceView = {
    id: 's1',
    version: 3,
    createdAt: ts,
    updatedAt: ts,
    code: 'EXPRESSO',
    name: 'Expresso',
    kind: 'delivery',
    maxVolumeKg: '30',
    maxShipmentKg: '300',
    maxCubicM: '0.5',
    maxVolumes: 10,
    contactRequired: true,
    proofKinds: ['signature'],
    maxAttempts: 3,
    slaPolicyId: 'p1',
    effectiveAt: ts,
    active: true,
    revision: 1,
    status: 'current',
  };

  it('publicar nova versão usa UUID novo com If-None-Match: *', async () => {
    signIn(adminCtx, ['servicos.read', 'servicos.manage', 'indicadores.read-policy']);
    const fetch = mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/servicos' && (init.method ?? 'GET') === 'GET') return json(page([svc]));
      if (url.pathname === '/api/v1/admin/politicas-sla') return json(page([{ id: 'p1', version: 1, createdAt: ts, updatedAt: ts, code: 'SLA24', calendarId: 'cal1', minutes: 1440, mode: 'business', alertMinutes: 60, pauseCodes: [], effectiveAt: ts, revision: 1, status: 'current' }]));
      if (url.pathname.startsWith('/api/v1/admin/servicos/') && init.method === 'PUT') return json({ ...svc, id: url.pathname.split('/').pop(), revision: 2, status: 'scheduled' }, 201);
      return undefined;
    });
    renderAt('/admin/cadastros/servicos', <ServicesPage />);
    await userEvent.click(await screen.findByRole('button', { name: /Nova versão\s*de EXPRESSO/ }));
    const dialog = await screen.findByRole('dialog', { name: 'Nova versão de EXPRESSO' });
    await userEvent.click(within(dialog).getByRole('tab', { name: 'Prazos' }));
    await userEvent.type(within(dialog).getByLabelText(/Vigência a partir de/), '2999-01-01T08:00');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Publicar versão' }));
    await waitFor(() => expect(fetch.mock.calls.some(([, init]) => init?.method === 'PUT')).toBe(true));
    const [url, init] = fetch.mock.calls.find(([, i]) => i?.method === 'PUT')!;
    expect(String(url)).not.toContain('/admin/servicos/s1');
    expect(header(init!, 'If-None-Match')).toBe('*');
    expect(header(init!, 'If-Match')).toBeNull();
    expect(JSON.parse(init!.body as string)).toMatchObject({ code: 'EXPRESSO', slaPolicyId: 'p1', maxShipmentKg: '300' });
  });

  it('erro local em outra aba leva o editor à aba do campo', async () => {
    signIn(adminCtx, ['servicos.read', 'servicos.manage']);
    mockFetch((url) => (url.pathname === '/api/v1/admin/servicos' || url.pathname === '/api/v1/admin/politicas-sla' ? json(page([])) : undefined));
    renderAt('/admin/cadastros/servicos', <ServicesPage />);
    await userEvent.click((await screen.findAllByRole('button', { name: 'Novo serviço' }))[0]!);
    const dialog = await screen.findByRole('dialog', { name: 'Novo serviço' });
    await userEvent.type(within(dialog).getByLabelText(/Código/), 'NOVO');
    await userEvent.type(within(dialog).getByLabelText(/^Nome/), 'Novo serviço');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Publicar versão' }));
    expect(within(dialog).getByRole('tab', { name: /Restrições/ })).toHaveAttribute('aria-selected', 'true');
  });
});

describe('TL-06-03 · Painel de elegibilidade', () => {
  it('mostra motivos por campo, alternativas e a dica de exceção apenas na administração', () => {
    const result: EligibilityView = {
      eligible: false,
      code: 'FORA_COBERTURA',
      fields: [
        { field: '/address/cep', code: 'fora_cobertura', message: 'CEP sem área ativa.' },
        { field: '/volumes/0/weightKg', code: 'limite', message: 'Peso acima do limite do serviço.' },
        { field: '/address/cep', code: 'excecao-disponivel', message: 'Exceção permitida.' },
      ],
      alternatives: [{ id: 's2', name: 'Econômico' }],
    };
    const { unmount } = render(<EligibilityResult result={result} portal="admin" />);
    expect(screen.getByText('Não elegível.')).toBeInTheDocument();
    expect(screen.getByText('Endereço fora da área de cobertura.')).toBeInTheDocument();
    expect(screen.getByText(/CEP sem área ativa/).closest('li')).toHaveTextContent('Endereço: CEP');
    expect(screen.getByText(/Peso acima/).closest('li')).toHaveTextContent('Volume 1: peso');
    expect(screen.getByText('Econômico')).toBeInTheDocument();
    expect(screen.getByText('Exceção de cobertura disponível.')).toBeInTheDocument();
    unmount();
    render(<EligibilityResult result={result} portal="client" />);
    expect(screen.queryByText('Exceção de cobertura disponível.')).not.toBeInTheDocument();
  });

  it('resultado elegível', () => {
    render(<EligibilityResult result={{ eligible: true, areaId: 'a1', fields: [], alternatives: [] }} portal="client" />);
    expect(screen.getByText('Elegível.')).toBeInTheDocument();
  });
});

describe('TL-25-01 · Configurações', () => {
  const settings: SettingsInput = {
    allowCoverageException: false,
    redeliveryRequestHours: 48,
    maxExtraAttempts: 2,
    maxBackdateHours: 24,
    billingTrigger: 'completion',
    bulkLimit: 100,
    travelFactor: '1.30',
    travelSpeedKmh: '25.00',
    defaultStopMinutes: 5,
  };

  it('valida os limites de cada parâmetro, a vigência e o motivo', () => {
    const future = '2999-01-01T00:00:00Z';
    expect(validateSettings(settings, future, 'Ajuste')).toEqual({});
    const e = validateSettings({ ...settings, redeliveryRequestHours: 721, maxExtraAttempts: 6, maxBackdateHours: 169, bulkLimit: 0, travelFactor: '3.01', travelSpeedKmh: '0.99', defaultStopMinutes: 121 }, '2000-01-01T00:00:00Z', ' ');
    expect(Object.keys(e).sort()).toEqual(
      ['effectiveAt', 'reason', 'settings.bulkLimit', 'settings.defaultStopMinutes', 'settings.maxBackdateHours', 'settings.maxExtraAttempts', 'settings.redeliveryRequestHours', 'settings.travelFactor', 'settings.travelSpeedKmh'].sort(),
    );
    expect(e['settings.travelFactor']).toMatch(/1,00 e 3,00/);
    expect(validateSettings({ ...settings, travelFactor: '1.234' }, future, 'x')['settings.travelFactor']).toBeDefined();
  });

  it('exibe valores vigentes por grupo e publica com Idempotency-Key', async () => {
    signIn(adminCtx, ['configuracoes.read', 'configuracoes.manage']);
    const fetch = mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/configuracoes/operacao') return json({ id: 'v1', version: 1, createdAt: ts, updatedAt: ts, revision: 1, settings, effectiveAt: ts, reason: 'Implantação', changes: [] });
      if (url.pathname === '/api/v1/admin/configuracoes/operacao/versoes' && init.method === 'POST') return json({ id: 'v2', version: 1, createdAt: ts, updatedAt: ts, revision: 2, settings, effectiveAt: ts, reason: 'Ajuste', changes: [] }, 201);
      return undefined;
    });
    renderAt('/admin/configuracoes', <SettingsPage />);
    expect(await screen.findByText('48 horas')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('tab', { name: 'Roteirização' }));
    expect(screen.getByText('1,30')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Publicar nova versão' }));
    const dialog = await screen.findByRole('dialog');
    const bulk = within(dialog).getByLabelText(/Limite de itens por lote/);
    await userEvent.clear(bulk);
    await userEvent.type(bulk, '501');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Publicar versão' }));
    expect(await within(dialog).findByText('Use um número inteiro entre 1 e 500.', { selector: '.lf-field-error' })).toBeInTheDocument();
    await userEvent.clear(bulk);
    await userEvent.type(bulk, '200');
    await userEvent.type(within(dialog).getByLabelText(/^Motivo/), 'Ajuste de lote');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Publicar versão' }));
    await waitFor(() => expect(fetch.mock.calls.some(([, i]) => i?.method === 'POST')).toBe(true));
    const [, init] = fetch.mock.calls.find(([, i]) => i?.method === 'POST')!;
    expect(header(init!, 'Idempotency-Key')).toBeTruthy();
    expect(JSON.parse(init!.body as string)).toMatchObject({ settings: { bulkLimit: 200 }, reason: 'Ajuste de lote' });
  });
});

describe('fuso da filial', () => {
  it('converte data e hora locais para ISO com o deslocamento do fuso', () => {
    expect(localToIso('2027-03-10', '08:30', 'America/Sao_Paulo')).toBe('2027-03-10T08:30:00-03:00');
    expect(localToIso('2027-03-10', '08:30', 'America/Manaus')).toBe('2027-03-10T08:30:00-04:00');
  });
});
