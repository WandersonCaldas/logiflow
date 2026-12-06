import type { Page, Route } from '@playwright/test';
import { basePermissions, mockBranchViews, type MockState } from './mock-api';
import { PK03_ADMIN_PERMS, PK03_CLIENT_PERMS } from './mock-cadastros';

/**
 * PK-10 · camada de mocks do M21/M22 (encargos, faturas, recebimentos, ajustes, contas a receber, políticas, lançamentos
 * e acertos de comissão; área financeira do cliente) com dados fictícios e estado em memória. Registrada DEPOIS de
 * `mockCadastros`, tem precedência: responde `/auth/sessao` com as capacidades do PK-10 e as rotas financeiras; o resto
 * segue por `route.fallback()`.
 */

export const PK10_ADMIN_PERMS = [
  'faturamento.read-charges',
  'faturamento.read',
  'faturamento.create',
  'faturamento.issue',
  'faturamento.download',
  'faturamento.receive',
  'faturamento.propose-adjust',
  'faturamento.approve-adjust',
  'faturamento.read-receivables',
  'comissoes.read-policy',
  'comissoes.manage-policy',
  'comissoes.read',
  'comissoes.simulate',
  'comissoes.reverse',
  'comissoes.read-lots',
  'comissoes.create',
  'comissoes.close',
  'comissoes.approve',
  'comissoes.pay',
];
export const PK10_CLIENT_PERMS = ['faturamento.read-client', 'faturamento.download-client'];

const T = '2026-11-30T12:00:00Z';
const V = (id: string, version = 1) => ({ id, version, createdAt: T, updatedAt: T });
const [CTR] = mockBranchViews.map((b) => b.id) as [string];
const LOJA = 'c1000000-0000-4000-8000-000000000001';
const PAULO = 'f0000000-0000-4000-8000-000000000001';
const OTHER = '9a1c0000-0000-4000-8000-0000000000b2';
export const ISSUED_ID = '1f000000-0000-4000-8000-000000000001';
export const LOT_ID = '5e000000-0000-4000-8000-000000000001';

const today = new Intl.DateTimeFormat('en-CA', { timeZone: 'America/Sao_Paulo' }).format(new Date());
const monthStart = `${today.slice(0, 8)}01`;
const nextMonth = (() => {
  const [y, m] = today.split('-').map(Number) as [number, number];
  return m === 12 ? `${y + 1}-01-01` : `${y}-${String(m + 1).padStart(2, '0')}-01`;
})();

function json(route: Route, status: number, body?: unknown) {
  return route.fulfill({ status, contentType: status >= 400 ? 'application/problem+json' : 'application/json', body: body === undefined ? '' : JSON.stringify(body) });
}
const problem = (status: number, code: string, detail: string) => ({ type: `https://logiflow.dev/problemas/${code.toLowerCase()}`, title: 'Erro', status, code, detail, traceId: '00-e2e' });
const page = <T>(items: T[]) => ({ items, page: 1, pageSize: 25, total: items.length });
const money = (n: number) => n.toFixed(2);

type Row = Record<string, unknown>;

export interface FinanceiroMock {
  charges: Row[];
  invoices: Row[];
  calls: { method: string; path: string; headers: Record<string, string>; body?: unknown }[];
}

function charge(id: string, ref: string, amount: string): Row {
  return {
    ...V(id),
    branchId: CTR,
    clientId: LOJA,
    shipmentId: `e5000000-0000-4000-8000-0000000000${id.slice(-2)}`,
    pickupId: null,
    sourceId: id,
    kind: 'freight',
    amount,
    competence: today,
    status: 'eligible',
    previousId: null,
    description: `Frete da encomenda ${ref}`,
    reason: null,
    pendingReason: null,
    invoiceId: null,
    occurredAt: T,
    sourceLabel: ref,
  };
}

function invoiceDetail(inv: Row, charges: Row[]): Row {
  const items = (inv.chargeIds as string[]).map((cid) => {
    const c = charges.find((x) => x.id === cid)!;
    return { id: `it-${cid}`, chargeId: cid, amount: c.amount, description: c.description, kind: c.kind, competence: c.competence, sourceLabel: c.sourceLabel };
  });
  const ledger = inv.ledger as Row[];
  const approved = ledger.filter((e) => e.status === 'approved');
  const sum = (k: string) => approved.filter((e) => e.kind === k).reduce((s, e) => s + Number(e.amount), 0);
  const billed = inv.status === 'draft' ? items.reduce((s, i) => s + Number(i.amount), 0) : Number(inv.billedTotal);
  const due = billed + sum('debit') - sum('credit');
  const net = sum('payment') - sum('payment-reversal');
  const balance = due - net;
  return {
    ...inv,
    billedTotal: money(billed),
    balance: money(balance),
    items,
    ledger: ledger.filter((e) => e.status !== 'proposed').map((e) => ({ ...e, reversible: e.kind === 'payment' && e.status === 'approved' ? e.amount : null })),
    pending: ledger.filter((e) => e.status === 'proposed').map((e) => ({ ...V(e.id as string), ...e })),
    due: money(due),
    netPayments: money(net),
    cancelDependencies: net > 0 ? [{ type: 'payment', label: 'Recebimento aprovado', amount: money(net) }] : [],
  };
}

export async function mockFinanceiro(p: Page, state: MockState): Promise<FinanceiroMock> {
  const issuedCharge: Row = { ...charge('ch000000-0000-4000-8000-000000000009', 'PED-0009', '100.00'), status: 'invoiced', invoiceId: ISSUED_ID };
  const mock: FinanceiroMock = {
    charges: [charge('ch000000-0000-4000-8000-000000000001', 'PED-0001', '15.00'), charge('ch000000-0000-4000-8000-000000000002', 'PED-0002', '25.00'), issuedCharge],
    invoices: [
      {
        ...V(ISSUED_ID, 3),
        branchId: CTR,
        clientId: LOJA,
        number: 'FAT-CTR-2026-000001',
        period: { from: monthStart, to: nextMonth },
        dueDate: today,
        issuedAt: T,
        status: 'partially-paid',
        billedTotal: '100.00',
        overdue: false,
        clientName: 'Loja Fictícia Comércio S.A.',
        branchCode: 'CTR',
        lastPaymentAt: T,
        chargeIds: [issuedCharge.id as string],
        pdfAvailable: true,
        documentVersion: 1,
        cancelReason: null,
        ledger: [
          { id: 'le000000-0000-4000-8000-000000000001', invoiceId: ISSUED_ID, kind: 'payment', amount: '40.00', occurredAt: T, method: 'pix', externalRef: 'PIX-E2E-1', previousId: null, status: 'approved', reason: null, documentRef: null, fileId: null, proposerId: OTHER, approverId: null, decidedAt: null, decisionReason: null, chargeId: null },
          { id: 'le000000-0000-4000-8000-000000000002', invoiceId: ISSUED_ID, kind: 'credit', amount: '10.00', occurredAt: T, method: null, externalRef: null, previousId: null, status: 'proposed', reason: 'Desconto comercial fictício', documentRef: null, fileId: null, proposerId: OTHER, approverId: null, decidedAt: null, decisionReason: null, chargeId: null },
        ],
      },
    ],
    calls: [],
  };
  const commission = {
    ...V('cm000000-0000-4000-8000-000000000001'), branchId: CTR, courierId: PAULO, policyId: 'po000000-0000-4000-8000-000000000001', sourceId: 'x', eventType: 'delivery',
    sourceUnitId: 'x', base: '15.00', amount: '3.00', competence: today, status: 'committed', previousId: null, reason: null, settlementId: LOT_ID, shipmentId: null,
    unit: 'shipment', formula: 'R$ 3,00 por encomenda', occurredAt: T, compensated: '0.00',
  };
  const lot: Row = {
    ...V(LOT_ID, 2), branchId: CTR, courierId: PAULO, period: { from: monthStart, to: nextMonth }, status: 'closed', total: '3.00', paidAt: null, externalRef: null,
    itemsCount: 1, courierName: 'Paulo Entregador', closedBy: OTHER, approvedBy: null, paymentMethod: null, items: [commission], pendingCount: 0, approvalReason: null,
    cancelReason: null, closedAt: T, approvedAt: null, carryCommissionId: null, fileId: null,
  };
  const policy = {
    ...V('po000000-0000-4000-8000-000000000001'), branchId: CTR, courierId: null, eventType: 'delivery', unit: 'shipment', mode: 'fixed', amount: '3.00', pct: null,
    includeExtras: false, from: T, until: null, revision: 1, situation: 'current',
  };
  const policies: Row[] = [policy];
  const view = (inv: Row) => {
    const d = invoiceDetail(inv, mock.charges);
    const { items: _i, ledger: _l, pending: _p, chargeIds: _c, ...rest } = d;
    return rest;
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
        permissions: client ? [...basePermissions.client, ...PK03_CLIENT_PERMS, ...PK10_CLIENT_PERMS] : [...basePermissions.admin, ...PK03_ADMIN_PERMS, ...PK10_ADMIN_PERMS],
        mfaEnabled: false,
        sessions: [{ id: 's0000000-0000-4000-8000-000000000001', lastSeenAt: T, expiresAt: '2026-12-01T00:00:00Z', current: true }],
      });
    }
    const mine =
      /^\/admin\/(encargos|faturas|recebiveis|politicas-comissao|comissoes|acertos)(\/|$)/.test(path) || /^\/cliente\/(faturas|extrato)(\/|$)/.test(path);
    if (!mine) return route.fallback();
    const body = ['PUT', 'POST', 'PATCH'].includes(method) ? (req.postDataJSON() as Row | null) ?? undefined : undefined;
    mock.calls.push({ method, path, headers: req.headers(), body });

    // ------------------------------------------------------------------ M21 · admin
    if (path === '/admin/encargos' && method === 'GET') {
      const status = url.searchParams.get('status');
      return json(route, 200, page(status ? mock.charges.filter((c) => c.status === status) : mock.charges));
    }
    if (path === '/admin/encargos/sincronizar' && method === 'POST') return json(route, 200, { shipments: 3, pickups: 0, created: 0, updated: 0 });
    if (path === '/admin/faturas' && method === 'GET') {
      const status = url.searchParams.get('status');
      const rows = mock.invoices.map(view).filter((i) => !status || (status === 'overdue' ? i.overdue : i.status === status));
      return json(route, 200, page(rows));
    }
    if (path === '/admin/faturas' && method === 'POST' && body) {
      const id = `1f000000-0000-4000-8000-00000000000${mock.invoices.length + 1}`;
      const ids = body.chargeIds as string[];
      for (const c of mock.charges.filter((x) => ids.includes(x.id as string))) c.invoiceId = id;
      const inv = {
        ...V(id),
        branchId: body.branchId,
        clientId: body.clientId,
        number: null,
        period: body.period,
        dueDate: body.dueDate,
        issuedAt: null,
        status: 'draft',
        billedTotal: '0.00',
        overdue: false,
        clientName: 'Loja Fictícia Comércio S.A.',
        branchCode: 'CTR',
        lastPaymentAt: null,
        chargeIds: ids,
        pdfAvailable: false,
        documentVersion: 1,
        cancelReason: null,
        ledger: [],
      };
      mock.invoices.unshift(inv);
      return json(route, 201, invoiceDetail(inv, mock.charges));
    }
    const inv = /^\/admin\/faturas\/([^/]+)/.exec(path);
    if (inv) {
      const i = mock.invoices.find((x) => x.id === inv[1]);
      if (!i) return json(route, 404, problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));
      const rest = path.slice(inv[0].length);
      if (rest === '' && method === 'GET') return json(route, 200, invoiceDetail(i, mock.charges));
      if (rest === '/emitir' && method === 'POST') {
        if (req.headers()['if-match'] !== `"v${String(i.version)}"`) return json(route, 412, problem(412, 'VERSAO_DESATUALIZADA', 'O registro mudou.'));
        const d = invoiceDetail(i, mock.charges);
        Object.assign(i, { status: 'issued', number: `FAT-CTR-2026-00000${mock.invoices.length}`, issuedAt: T, billedTotal: d.billedTotal, pdfAvailable: true, version: Number(i.version) + 1 });
        for (const c of mock.charges.filter((x) => (i.chargeIds as string[]).includes(x.id as string))) c.status = 'invoiced';
        return json(route, 200, invoiceDetail(i, mock.charges));
      }
      if (rest === '/recebimentos' && method === 'POST' && body) {
        const e = { id: `le000000-0000-4000-8000-00000000010${(i.ledger as Row[]).length}`, invoiceId: i.id, kind: 'payment', amount: body.amount, occurredAt: body.paidAt, method: body.method, externalRef: body.externalRef, previousId: null, status: 'approved', reason: null, documentRef: null, fileId: null, proposerId: state.context?.membershipId, approverId: null, decidedAt: null, decisionReason: null, chargeId: null };
        (i.ledger as Row[]).push(e);
        const d = invoiceDetail(i, mock.charges);
        Object.assign(i, { status: Number(d.balance) === 0 ? 'paid' : 'partially-paid', lastPaymentAt: body.paidAt, version: Number(i.version) + 1 });
        return json(route, 201, e);
      }
      const decide = /^\/ajustes\/([^/]+)\/decidir$/.exec(rest);
      if (decide && method === 'POST' && body) {
        const e = (i.ledger as Row[]).find((x) => x.id === decide[1]);
        if (!e) return json(route, 404, problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));
        Object.assign(e, { status: body.decision === 'approve' ? 'approved' : 'rejected', approverId: state.context?.membershipId, decidedAt: T, decisionReason: body.reason, documentRef: body.decision === 'approve' ? `${String(i.number)}/A01` : null });
        i.version = Number(i.version) + 1;
        return json(route, 200, invoiceDetail(i, mock.charges));
      }
      if (rest === '/arquivo' && method === 'GET') return route.fulfill({ status: 200, contentType: 'application/pdf', headers: { 'Content-Disposition': 'attachment; filename="fatura.pdf"' }, body: '%PDF-1.4 ficticio' });
      return json(route, 404, problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));
    }
    if (path === '/admin/recebiveis' && method === 'GET') {
      return json(route, 200, page([{ clientId: LOJA, branchId: CTR, openAmount: '60.00', overdueAmount: '0.00', lastPaymentAt: T, clientName: 'Loja Fictícia Comércio S.A.', branchCode: 'CTR', invoices: 1, dueAmount: '60.00' }]));
    }

    // ------------------------------------------------------------------ M22 · admin
    if (path === '/admin/politicas-comissao' && method === 'GET') return json(route, 200, page(policies));
    const pol = /^\/admin\/politicas-comissao\/([^/]+)$/.exec(path);
    if (pol && method === 'PUT' && body) {
      const created = { ...body, ...V(pol[1]!), revision: 2, situation: 'scheduled' };
      policies.unshift(created);
      return json(route, 201, created);
    }
    if (path === '/admin/comissoes' && method === 'GET') return json(route, 200, page(url.searchParams.get('status') === 'eligible' ? [] : [commission]));
    if (path === '/admin/comissoes/simular' && method === 'POST') {
      return json(route, 200, { policyId: policy.id, base: body?.base ?? '0', amount: money(3 * Number(body?.unitCount ?? 1)), unitCount: body?.unitCount ?? 1, mode: 'fixed', pendingReason: null, formula: 'R$ 3,00 por encomenda', unit: 'shipment' });
    }
    if (path === '/admin/acertos' && method === 'GET') {
      const { items: _x, ...row } = lot;
      return json(route, 200, page([row]));
    }
    if (path === `/admin/acertos/${LOT_ID}` && method === 'GET') return json(route, 200, lot);
    if (path === `/admin/acertos/${LOT_ID}/aprovar` && method === 'POST') {
      Object.assign(lot, { status: 'approved', approvedBy: state.context?.membershipId, approvalReason: body?.reason, approvedAt: T, version: Number(lot.version) + 1 });
      return json(route, 200, lot);
    }

    // ------------------------------------------------------------------ M21 · cliente
    const published = mock.invoices.filter((i) => i.status !== 'draft');
    if (path === '/cliente/faturas' && method === 'GET') {
      return json(route, 200, page(published.map((i) => {
        const v = view(i);
        return { id: v.id, version: v.version, createdAt: T, updatedAt: T, number: v.number, period: v.period, dueDate: v.dueDate, issuedAt: v.issuedAt, status: v.status, billedTotal: v.billedTotal, balance: v.balance, overdue: v.overdue };
      })));
    }
    const ci = /^\/cliente\/faturas\/([^/]+)$/.exec(path);
    if (ci && method === 'GET') {
      const i = published.find((x) => x.id === ci[1]);
      if (!i) return json(route, 404, problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));
      const d = invoiceDetail(i, mock.charges);
      const approved = (i.ledger as Row[]).filter((e) => e.status === 'approved');
      return json(route, 200, {
        id: d.id, version: d.version, createdAt: T, updatedAt: T, number: d.number, period: d.period, dueDate: d.dueDate, issuedAt: d.issuedAt, status: d.status,
        billedTotal: d.billedTotal, balance: d.balance, overdue: d.overdue, items: (d.items as Row[]).map((x) => ({ description: x.description, amount: x.amount })),
        ledger: approved.map((e) => ({ id: e.id, invoiceId: i.id, kind: e.kind, amount: e.amount, occurredAt: e.occurredAt, method: e.method, invoiceNumber: i.number })),
        pdfAvailable: true, debits: '0.00', credits: money(approved.filter((e) => e.kind === 'credit').reduce((s, e) => s + Number(e.amount), 0)), netPayments: d.netPayments,
      });
    }
    if (path === '/cliente/extrato' && method === 'GET') {
      const rows = published.flatMap((i) => [
        { id: i.id, invoiceId: i.id, kind: 'invoice', amount: i.billedTotal, occurredAt: i.issuedAt, method: null, invoiceNumber: i.number },
        ...(i.ledger as Row[]).filter((e) => e.status === 'approved').map((e) => ({ id: e.id, invoiceId: i.id, kind: e.kind, amount: e.amount, occurredAt: e.occurredAt, method: e.method, invoiceNumber: i.number })),
      ]);
      return json(route, 200, page(rows));
    }
    return json(route, 404, problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));
  });
  return mock;
}
