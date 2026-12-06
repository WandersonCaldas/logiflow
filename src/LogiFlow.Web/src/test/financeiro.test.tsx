import type { ReactNode } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router';
import { authStore } from '../auth/runtime';
import { queryClient } from '../lib/queryClient';
import type { Context, SessionView } from '../api/types';
import type { AdjustmentView, ClientInvoiceDetail, InvoiceDetail, InvoiceView, SettlementDetail } from '../api/financeiro';
import { InvoiceDetailPage, InvoicesPage } from '../pages/admin/financeiro/BillingPages';
import { SettlementDetailPage, checkPolicy } from '../pages/admin/financeiro/CommissionPages';
import { ClientInvoicePage, ClientFinancePage } from '../pages/client/FinanceiroPages';
import { exclusiveEnd, formatPeriod, isMoney, isPct, monthBounds, sumMoney } from '../pages/admin/financeiro/billingShared';
import { adminNav, clientNav, filterNav } from '../layouts/nav';
import { ToastProvider } from '../components/toast';

const adminCtx: Context = { membershipId: 'm1', tenantId: 't1', tenantName: 'Transportes Exemplo', portal: 'admin', branches: [], allBranches: true };
const clientCtx: Context = { membershipId: 'mc1', tenantId: 't1', tenantName: 'Transportes Exemplo', portal: 'client', branches: [], allBranches: false, clientId: 'c1', clientName: 'Loja Fictícia' };

function signIn(permissions: string[], ctx: Context = adminCtx) {
  authStore.apply({ stage: 'ready', accessToken: 'tok', expiresIn: 600, context: ctx });
  const session: SessionView = { context: ctx, user: { id: 'u1', name: 'Ana Exemplo', email: 'ana@exemplo.test' }, stage: 'ready', permissions, mfaEnabled: true, sessions: [] };
  queryClient.setQueryData(['auth', 'session', 'ready', ctx.membershipId], session);
}

function renderAt(path: string, pattern: string, element: ReactNode) {
  return render(
    <QueryClientProvider client={queryClient}>
      <ToastProvider>
        <MemoryRouter initialEntries={[path]}>
          <Routes>
            <Route path={pattern} element={element} />
          </Routes>
        </MemoryRouter>
      </ToastProvider>
    </QueryClientProvider>,
  );
}

const ts = '2026-12-01T12:00:00Z';
const page = <T,>(items: T[]) => ({ items, page: 1, pageSize: 25, total: items.length });
const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
const problem = (status: number, code: string, extra: Record<string, unknown> = {}) =>
  new Response(JSON.stringify({ status, code, title: code, ...extra }), { status, headers: { 'Content-Type': 'application/problem+json' } });
const header = (init: RequestInit, name: string) => new Headers(init.headers).get(name);
type Handler = (url: URL, init: RequestInit) => Response | undefined;

function mockFetch(handler: Handler) {
  const fn = vi.fn(async (input: RequestInfo | URL, init: RequestInit = {}) => {
    const url = new URL(String(input), 'http://localhost');
    return handler(url, init) ?? json({ items: [], page: 1, pageSize: 25, total: 0 });
  });
  vi.stubGlobal('fetch', fn);
  return fn;
}

afterEach(() => {
  vi.unstubAllGlobals();
  queryClient.clear();
  authStore.clear();
});

const invoiceBase: InvoiceView = {
  id: 'i1',
  version: 4,
  createdAt: ts,
  updatedAt: ts,
  branchId: 'b1',
  clientId: 'c1',
  number: 'FAT-CEN-2026-000001',
  period: { from: '2026-11-01', to: '2026-12-01' },
  dueDate: '2026-12-15',
  issuedAt: ts,
  status: 'issued',
  billedTotal: '100.00',
  balance: '100.00',
  overdue: false,
  clientName: 'Loja Fictícia',
  branchCode: 'CEN',
  lastPaymentAt: null,
};

const detail = (over: Partial<InvoiceDetail> = {}): InvoiceDetail => ({
  ...invoiceBase,
  items: [{ id: 'it1', chargeId: 'ch1', amount: '100.00', description: 'Frete da encomenda PED-1', kind: 'freight', competence: '2026-11-20', sourceLabel: 'PED-1' }],
  ledger: [],
  pending: [],
  pdfAvailable: true,
  documentVersion: 1,
  due: '100.00',
  netPayments: '0.00',
  cancelDependencies: [],
  cancelReason: null,
  ...over,
});

const FI = ['faturamento.read', 'faturamento.create', 'faturamento.issue', 'faturamento.download', 'faturamento.receive', 'faturamento.propose-adjust', 'faturamento.approve-adjust', 'faturamento.read-charges', 'faturamento.read-receivables', 'clientes.read', 'organizacao.read-branches'];

describe('PK-10 · apoio do faturamento', () => {
  it('soma em centavos, valores, percentuais e períodos [início, fim)', () => {
    expect(sumMoney(['0.10', '0.20'])).toBe('0.30');
    expect(sumMoney(['3.00', '-5.50'])).toBe('-2.50');
    expect(isMoney('10.5')).toBe(true);
    expect(isMoney('0')).toBe(false);
    expect(isMoney('0', { allowZero: true })).toBe(true);
    expect(isMoney('-1', { signed: true })).toBe(true);
    expect(isMoney('1.234')).toBe(false);
    expect(isPct('12.5')).toBe(true);
    expect(isPct('101')).toBe(false);
    expect(exclusiveEnd('2026-11-30')).toBe('2026-12-01');
    expect(formatPeriod({ from: '2026-11-01', to: '2026-12-01' })).toBe('01/11/2026 a 30/11/2026');
    expect(monthBounds('2028-02-10')).toEqual({ from: '2028-02-01', to: '2028-02-29' });
  });

  it('política: valor ou percentual conforme o modo, vigência futura e fim posterior', () => {
    const base = { branchId: '', courierId: '', eventType: 'delivery' as const, unit: 'shipment' as const, mode: 'fixed' as const, amount: '', pct: '', includeExtras: false, from: '2020-01-01T10:00', until: '2019-01-01T10:00' };
    const e = checkPolicy(base, false);
    expect(Object.keys(e).sort()).toEqual(['amount', 'from', 'until']);
    expect(checkPolicy({ ...base, mode: 'percentage', pct: '5', until: '' }, true)).toEqual({});
  });

  it('navegação: itens financeiros por capacidade, e área do cliente', () => {
    const fin = filterNav(adminNav, (c) => FI.includes(c) || c === 'comissoes.read').find((g) => g.id === 'financeiro');
    expect(fin?.items.map((i) => i.label)).toEqual(['Encargos', 'Faturas', 'Contas a receber', 'Comissões']);
    expect(filterNav(adminNav, (c) => c === 'encomendas.read').find((g) => g.id === 'financeiro')).toBeUndefined();
    expect(filterNav(clientNav, (c) => c === 'faturamento.read-client').find((g) => g.id === 'financeiro')?.items[0]?.to).toBe('/cliente/financeiro');
    expect(filterNav(clientNav, () => false).find((g) => g.id === 'financeiro')).toBeUndefined();
  });
});

describe('PK-10 · faturas (admin)', () => {
  it('lista com saldo, vencida e filtro de situação', async () => {
    signIn(FI);
    const fetch = mockFetch((url) => (url.pathname === '/api/v1/admin/faturas' ? json(page([{ ...invoiceBase, overdue: true, balance: '60.00' }])) : undefined));
    renderAt('/admin/financeiro/faturas', '*', <InvoicesPage />);
    const table = await screen.findByRole('table', { name: 'Faturas' });
    expect(within(table).getByRole('link', { name: 'FAT-CEN-2026-000001' })).toHaveAttribute('href', '/admin/financeiro/faturas/i1');
    expect(within(table).getByText('Vencida')).toBeInTheDocument();
    expect(within(table).getByText(/60,00/)).toBeInTheDocument();
    await userEvent.selectOptions(screen.getByLabelText('Situação'), 'overdue');
    await waitFor(() => expect(fetch.mock.calls.some(([u]) => String(u).includes('status=overdue'))).toBe(true));
  });

  it('emite o rascunho com confirmação, If-Match e Idempotency-Key', async () => {
    signIn(FI);
    let current = detail({ status: 'draft', number: null, issuedAt: null, version: 2, pdfAvailable: false });
    const fetch = mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/faturas/i1/emitir' && init.method === 'POST') {
        current = detail({ version: 3 });
        return json(current);
      }
      if (url.pathname === '/api/v1/admin/faturas/i1') return json(current);
      return undefined;
    });
    renderAt('/admin/financeiro/faturas/i1', '/admin/financeiro/faturas/:id', <InvoiceDetailPage />);
    await userEvent.click(await screen.findByRole('button', { name: 'Emitir fatura' }));
    const dialog = await screen.findByRole('dialog', { name: 'Emitir fatura' });
    await userEvent.click(within(dialog).getByRole('button', { name: 'Emitir' }));
    await waitFor(() => expect(fetch.mock.calls.some(([u]) => String(u).endsWith('/emitir'))).toBe(true));
    const [, init] = fetch.mock.calls.find(([u]) => String(u).endsWith('/emitir'))!;
    expect(header(init!, 'If-Match')).toBe('"v2"');
    expect(header(init!, 'Idempotency-Key')).toMatch(/^[0-9a-f-]{36}$/);
    expect(await screen.findByRole('heading', { level: 1, name: 'Fatura FAT-CEN-2026-000001' })).toBeInTheDocument();
  });

  it('recebimento acima do saldo é barrado localmente; dentro do saldo envia com chave', async () => {
    signIn(FI);
    const fetch = mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/faturas/i1/recebimentos' && init.method === 'POST') return json({ id: 'l1' }, 201);
      if (url.pathname === '/api/v1/admin/faturas/i1') return json(detail());
      return undefined;
    });
    renderAt('/admin/financeiro/faturas/i1', '/admin/financeiro/faturas/:id', <InvoiceDetailPage />);
    await userEvent.click(await screen.findByRole('button', { name: 'Registrar recebimento' }));
    const dialog = await screen.findByRole('dialog', { name: 'Registrar recebimento' });
    const amount = within(dialog).getByLabelText(/Valor/);
    await userEvent.clear(amount);
    await userEvent.type(amount, '150');
    await userEvent.selectOptions(within(dialog).getByLabelText(/Forma/), 'pix');
    await userEvent.type(within(dialog).getByLabelText(/Referência externa/), 'PIX-0001');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Registrar recebimento' }));
    expect((await within(dialog).findAllByText(/excede o saldo/)).length).toBeGreaterThan(0);
    expect(fetch.mock.calls.some(([u]) => String(u).endsWith('/recebimentos'))).toBe(false);
    await userEvent.clear(amount);
    await userEvent.type(amount, '40');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Registrar recebimento' }));
    await waitFor(() => expect(fetch.mock.calls.some(([u]) => String(u).endsWith('/recebimentos'))).toBe(true));
    const [, init] = fetch.mock.calls.find(([u]) => String(u).endsWith('/recebimentos'))!;
    expect(JSON.parse(String(init!.body))).toMatchObject({ amount: '40', method: 'pix', externalRef: 'PIX-0001' });
    expect(header(init!, 'Idempotency-Key')).toBeTruthy();
  });

  it('dupla decisão: quem propôs não aprova; recusa da API aparece no diálogo', async () => {
    signIn(FI);
    const proposal: AdjustmentView = {
      id: 'a1', version: 1, createdAt: ts, updatedAt: ts, invoiceId: 'i1', kind: 'credit', amount: '10.00', occurredAt: ts, previousId: null, reason: 'Desconto fictício',
      status: 'proposed', proposerId: 'm1', approverId: null, chargeId: null, documentRef: null, decisionReason: null, decidedAt: null,
    };
    mockFetch((url, init) => {
      if (url.pathname.endsWith('/decidir') && init.method === 'POST') return problem(422, 'REGRA_VIOLADA', { detail: 'A aprovação exige outra pessoa.' });
      if (url.pathname === '/api/v1/admin/faturas/i1') return json(detail({ pending: [proposal] }));
      return undefined;
    });
    renderAt('/admin/financeiro/faturas/i1', '/admin/financeiro/faturas/:id', <InvoiceDetailPage />);
    await userEvent.click(await screen.findByRole('button', { name: 'Decidir' }));
    const dialog = await screen.findByRole('dialog', { name: 'Decidir proposta' });
    expect(within(dialog).getByText(/a aprovação exige outra pessoa/i)).toBeInTheDocument();
    expect(within(dialog).getByRole('option', { name: 'Aprovar' })).toBeDisabled();
    await userEvent.type(within(dialog).getByLabelText(/Motivo da decisão/), 'Recusa fictícia');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Registrar decisão' }));
    expect(await within(dialog).findByText('A aprovação exige outra pessoa.')).toBeInTheDocument();
  });

  it('cancelamento mostra as dependências e PDF pendente avisa a geração', async () => {
    signIn(FI);
    mockFetch((url) =>
      url.pathname === '/api/v1/admin/faturas/i1'
        ? json(detail({ pdfAvailable: false, cancelDependencies: [{ type: 'payment', label: 'Recebimento aprovado', amount: '40.00' }] }))
        : undefined,
    );
    renderAt('/admin/financeiro/faturas/i1', '/admin/financeiro/faturas/:id', <InvoiceDetailPage />);
    expect(await screen.findByText(/PDF em geração/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Propor ajuste ou cancelamento' }));
    const dialog = await screen.findByRole('dialog', { name: 'Propor ajuste' });
    await userEvent.selectOptions(within(dialog).getByLabelText(/Tipo/), 'cancel');
    expect(within(dialog).getByText(/Recebimento aprovado/)).toBeInTheDocument();
  });
});

describe('PK-10 · acertos (admin)', () => {
  const lot = (over: Partial<SettlementDetail> = {}): SettlementDetail => ({
    id: 's1', version: 5, createdAt: ts, updatedAt: ts, branchId: 'b1', courierId: 'k1', period: { from: '2026-11-01', to: '2026-12-01' }, status: 'closed', total: '3.00',
    paidAt: null, externalRef: null, itemsCount: 1, courierName: 'Entregador Fictício', closedBy: 'm2', approvedBy: null, paymentMethod: null, pendingCount: 0,
    approvalReason: null, cancelReason: null, closedAt: ts, approvedAt: null, carryCommissionId: null, fileId: null,
    items: [{ id: 'cm1', version: 1, createdAt: ts, updatedAt: ts, branchId: 'b1', courierId: 'k1', policyId: 'p1', sourceId: 'x', eventType: 'delivery', sourceUnitId: 'x', base: '15.00', amount: '3.00', competence: '2026-11-20', status: 'committed', previousId: null, reason: null, settlementId: 's1', shipmentId: 'sh1', unit: 'shipment', formula: 'R$ 3,00 por encomenda', occurredAt: ts, compensated: '0.00' }],
    ...over,
  });
  const caps = ['comissoes.read-lots', 'comissoes.approve', 'comissoes.close', 'comissoes.pay', 'comissoes.create'];

  it('quem fechou não vê a aprovação', async () => {
    signIn(caps);
    mockFetch((url) => (url.pathname === '/api/v1/admin/acertos/s1' ? json(lot({ closedBy: 'm1' })) : undefined));
    renderAt('/admin/financeiro/acertos/s1', '/admin/financeiro/acertos/:id', <SettlementDetailPage />);
    expect(await screen.findByText(/a aprovação exige outra pessoa/i)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Aprovar acerto' })).not.toBeInTheDocument();
  });

  it('aprova com motivo, If-Match e Idempotency-Key', async () => {
    signIn(caps);
    let current = lot();
    const fetch = mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/acertos/s1/aprovar' && init.method === 'POST') {
        current = lot({ status: 'approved', version: 6, approvedBy: 'm1' });
        return json(current);
      }
      if (url.pathname === '/api/v1/admin/acertos/s1') return json(current);
      return undefined;
    });
    renderAt('/admin/financeiro/acertos/s1', '/admin/financeiro/acertos/:id', <SettlementDetailPage />);
    await userEvent.click(await screen.findByRole('button', { name: 'Aprovar acerto' }));
    const dialog = await screen.findByRole('dialog', { name: 'Aprovar acerto' });
    await userEvent.type(within(dialog).getByLabelText(/Motivo/), 'Conferido');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Aprovar' }));
    await waitFor(() => expect(fetch.mock.calls.some(([u]) => String(u).endsWith('/aprovar'))).toBe(true));
    const [, init] = fetch.mock.calls.find(([u]) => String(u).endsWith('/aprovar'))!;
    expect(header(init!, 'If-Match')).toBe('"v5"');
    expect(JSON.parse(String(init!.body))).toEqual({ reason: 'Conferido' });
    expect(await screen.findByRole('button', { name: 'Registrar pagamento' })).toBeInTheDocument();
  });
});

describe('PK-10 · financeiro do cliente', () => {
  it('lista faturas publicadas e abre o detalhe com créditos e saldo discriminado', async () => {
    signIn(['faturamento.read-client', 'faturamento.download-client'], clientCtx);
    const d: ClientInvoiceDetail = {
      id: 'i1', version: 4, createdAt: ts, updatedAt: ts, number: 'FAT-CEN-2026-000001', period: { from: '2026-11-01', to: '2026-12-01' }, dueDate: '2026-12-15', issuedAt: ts,
      status: 'partially-paid', billedTotal: '100.00', balance: '50.00', overdue: false, items: [{ description: 'Frete da encomenda PED-1', amount: '100.00' }],
      ledger: [{ id: 'l1', invoiceId: 'i1', kind: 'payment', amount: '40.00', occurredAt: ts, method: 'pix', invoiceNumber: 'FAT-CEN-2026-000001' }], pdfAvailable: true,
      debits: '0.00', credits: '10.00', netPayments: '40.00',
    };
    mockFetch((url) => {
      if (url.pathname === '/api/v1/cliente/faturas') return json(page([{ ...invoiceBase, status: 'partially-paid', balance: '50.00' }]));
      if (url.pathname === '/api/v1/cliente/faturas/i1') return json(d);
      return undefined;
    });
    const { unmount } = renderAt('/cliente/financeiro', '*', <ClientFinancePage />);
    const table = await screen.findByRole('table', { name: 'Faturas' });
    expect(within(table).getByRole('link', { name: 'FAT-CEN-2026-000001' })).toHaveAttribute('href', '/cliente/financeiro/faturas/i1');
    expect(screen.getByRole('link', { name: 'Extrato' })).toBeInTheDocument();
    unmount();
    renderAt('/cliente/financeiro/faturas/i1', '/cliente/financeiro/faturas/:id', <ClientInvoicePage />);
    expect(await screen.findByRole('button', { name: 'Baixar PDF' })).toBeInTheDocument();
    expect(screen.getByText('Créditos aplicados')).toBeInTheDocument();
    expect(screen.getByText(/10,00/)).toBeInTheDocument();
    expect(screen.getByText('Pix', { exact: false })).toBeInTheDocument();
  });
});
