import type { ReactNode } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router';
import { authStore } from '../auth/runtime';
import { queryClient } from '../lib/queryClient';
import type { Context, SessionView } from '../api/types';
import { clientImportsApi, templateName, type ClientImportDetail, type ImportDetail } from '../api/importacoes';
import { adminNav, clientNav, filterNav } from '../layouts/nav';
import { fileError, periodFrom } from '../pages/importacoes/shared';
import { ImportDetailPage, ImportsPage } from '../pages/admin/operacao/ImportsPages';
import { ClientImportDetailPage, ClientImportsPage } from '../pages/client/ImportsPages';
import { jobKindLabel } from '../lib/labels';

const adminCtx: Context = { membershipId: 'm1', tenantId: 't1', tenantName: 'Transportes Exemplo', portal: 'admin', branches: [], allBranches: true };
const clientCtx: Context = { membershipId: 'm2', tenantId: 't1', tenantName: 'Transportes Exemplo', portal: 'client', clientId: 'c1', clientName: 'Loja Fictícia', branches: [], allBranches: false };

function signIn(permissions: string[], ctx: Context = adminCtx) {
  authStore.apply({ stage: 'ready', accessToken: 'tok', expiresIn: 600, context: ctx });
  const session: SessionView = { context: ctx, user: { id: 'u1', name: 'Ana Exemplo', email: 'ana@exemplo.test' }, stage: 'ready', permissions, mfaEnabled: true, sessions: [] };
  queryClient.setQueryData(['auth', 'session', 'ready', ctx.membershipId], session);
}

function renderAt(path: string, routes: Record<string, ReactNode>) {
  return render(
    <QueryClientProvider client={queryClient}>
      <MemoryRouter initialEntries={[path]}>
        <Routes>
          {Object.entries(routes).map(([pattern, el]) => (
            <Route key={pattern} path={pattern} element={el} />
          ))}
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

const counts = { valid: 2, invalid: 1, applied: 0, skipped: 0, failed: 0 };

const detail = (over: Partial<ImportDetail> = {}): ImportDetail => ({
  id: 'i1',
  version: 4,
  createdAt: ts,
  updatedAt: ts,
  branchId: 'b1',
  clientId: 'c1',
  kind: 'shipments',
  status: 'ready',
  mode: null,
  total: 3,
  valid: 2,
  applied: 0,
  failed: 0,
  failureCode: null,
  format: 'csv',
  fileName: 'pedidos.csv',
  templateVersion: 'v1',
  channel: 'admin',
  jobId: 'j1',
  confirmedAt: null,
  finishedAt: null,
  actorId: 'm1',
  actorName: 'Ana Exemplo',
  clientName: 'Loja Fictícia',
  branchName: 'Filial Centro',
  rows: page([
    { line: 2, groupKey: 'PED-1', reference: 'PED-1', volumeIndex: 1, errors: [], result: 'valid' },
    { line: 3, groupKey: 'PED-1', reference: 'PED-1', volumeIndex: 2, errors: [], result: 'valid' },
    {
      line: 4,
      groupKey: 'PED-2',
      reference: 'PED-2',
      volumeIndex: 1,
      errors: [{ field: '/cep', code: 'invalido', message: 'Informe o CEP com 8 dígitos.', line: 4, value: '123' }],
      result: 'invalid',
    },
  ]),
  counts,
  retryable: false,
  ...over,
});

describe('PK-06 · navegação e regras locais', () => {
  it('mostra Importações e Importar conforme as capacidades', () => {
    const admin = filterNav(adminNav, (c) => c === 'importacoes.read');
    expect(admin.flatMap((g) => g.items).map((i) => i.to)).toContain('/admin/operacao/importacoes');
    const client = filterNav(clientNav, (c) => c === 'importacoes.read-client');
    expect(client.flatMap((g) => g.items).map((i) => i.to)).toContain('/cliente/importacoes');
    expect(filterNav(adminNav, () => false).flatMap((g) => g.items).map((i) => i.to)).not.toContain('/admin/operacao/importacoes');
    expect(jobKindLabel('importacoes.validar')).toBe('Validação de planilha');
  });

  it('confere formato e tamanho antes de enviar', () => {
    expect(fileError(new File(['a'], 'pedidos.pdf'))).toMatch(/CSV ou XLSX/);
    expect(fileError(new File([], 'vazio.csv'))).toMatch(/vazio/);
    expect(fileError(new File(['a;b'], 'pedidos.CSV'))).toBeUndefined();
    const big = new File(['x'], 'grande.xlsx');
    Object.defineProperty(big, 'size', { value: 11 * 1024 * 1024 });
    expect(fileError(big)).toMatch(/limite/);
  });

  it('converte período em data inicial e nomeia os modelos', () => {
    const now = new Date('2026-12-06T12:00:00Z');
    expect(periodFrom('7', now)).toBe('2026-11-29T12:00:00.000Z');
    expect(periodFrom(undefined, now)).toBeUndefined();
    expect(periodFrom('x', now)).toBeUndefined();
    expect(templateName('pickups', 'xlsx')).toBe('modelo-coletas-v1.xlsx');
  });
});

describe('PK-06 · TL-08-01 e TL-08-02', () => {
  it('lista importações com autor, modelo e válidas/erros', async () => {
    signIn(['importacoes.read']);
    const fetch = mockFetch((url) => (url.pathname === '/api/v1/admin/importacoes' ? json(page([detail({ status: 'invalid', valid: 0 })])) : undefined));
    renderAt('/admin/operacao/importacoes?status=invalid', { '/admin/operacao/importacoes': <ImportsPage /> });
    const table = await screen.findByRole('table', { name: 'Importações' });
    expect(within(table).getByText('Loja Fictícia')).toBeInTheDocument();
    expect(within(table).getByText('Encomendas · CSV v1')).toBeInTheDocument();
    expect(within(table).getByText('0/3')).toBeInTheDocument();
    expect(within(table).getByText('Com erros')).toBeInTheDocument();
    const listCall = fetch.mock.calls.map(([u]) => new URL(String(u), 'http://localhost')).find((u) => u.pathname === '/api/v1/admin/importacoes');
    expect(listCall?.searchParams.get('status')).toBe('invalid');
    // Sem importacoes.start nem download-model: sem painel de envio.
    expect(screen.queryByRole('heading', { name: 'Nova importação' })).not.toBeInTheDocument();
  });

  it('exibe linhas com campo, valor seguro e mensagem, filtra por resultado e aplica somente válidas com If-Match', async () => {
    signIn(['importacoes.read', 'importacoes.apply']);
    let confirmed: RequestInit | undefined;
    const fetch = mockFetch((url, init) => {
      if (url.pathname === '/api/v1/admin/importacoes/i1') return json(detail());
      if (url.pathname === '/api/v1/admin/importacoes/i1/confirmar') {
        confirmed = init;
        return json({ id: 'j2', status: 'queued', importId: 'i1' }, 202);
      }
      return undefined;
    });
    renderAt('/admin/operacao/importacoes/i1', { '/admin/operacao/importacoes/:id': <ImportDetailPage /> });
    const table = await screen.findByRole('table', { name: 'Linhas do arquivo' });
    expect(within(table).getByText('cep')).toBeInTheDocument();
    expect(within(table).getByText('123')).toBeInTheDocument();
    expect(within(table).getByText('Informe o CEP com 8 dígitos.')).toBeInTheDocument();
    expect(screen.getByText('Há linhas com erro.')).toBeInTheDocument();
    // Tudo válido não é oferecido com linhas inválidas.
    expect(screen.queryByRole('button', { name: 'Aplicar tudo' })).not.toBeInTheDocument();

    const user = userEvent.setup();
    await user.selectOptions(screen.getByLabelText('Resultado'), 'invalid');
    await waitFor(() =>
      expect(fetch.mock.calls.some(([u]) => new URL(String(u), 'http://localhost').searchParams.get('result') === 'invalid')).toBe(true),
    );

    await user.click(screen.getByRole('button', { name: 'Aplicar somente válidas (2)' }));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText(/linhas com erro serão ignoradas/)).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Aplicar' }));
    await waitFor(() => expect(confirmed).toBeDefined());
    expect(header(confirmed!, 'If-Match')).toBe('"v4"');
    expect(header(confirmed!, 'Idempotency-Key')).toMatch(/^[0-9a-f-]{36}$/);
    expect(JSON.parse(String(confirmed!.body))).toEqual({ mode: 'only-valid' });
  });

  it('sem importacoes.apply apenas consulta e baixa erros', async () => {
    signIn(['importacoes.read']);
    mockFetch((url) => (url.pathname === '/api/v1/admin/importacoes/i1' ? json(detail()) : undefined));
    renderAt('/admin/operacao/importacoes/i1', { '/admin/operacao/importacoes/:id': <ImportDetailPage /> });
    expect(await screen.findByRole('button', { name: /Baixar erros/ })).toBeEnabled();
    expect(screen.queryByRole('button', { name: /Aplicar/ })).not.toBeInTheDocument();
    expect(screen.getByText('Seu perfil pode consultar o lote, mas não aplicá-lo.')).toBeInTheDocument();
  });
});

describe('PK-06 · TL-08-03 e TL-08-04', () => {
  it('assistente recusa formato errado e envia o arquivo válido, abrindo a prévia', async () => {
    signIn(['importacoes.read-client', 'importacoes.start-client', 'importacoes.download-client-model'], clientCtx);
    mockFetch((url) => (url.pathname === '/api/v1/cliente/importacoes' ? json(page([])) : undefined));
    const start = vi.spyOn(clientImportsApi, 'start').mockResolvedValue({ id: 'j1', status: 'queued', importId: 'i9' });
    const { container } = renderAt('/cliente/importacoes', {
      '/cliente/importacoes': <ClientImportsPage />,
      '/cliente/importacoes/:id': <p>prévia aberta</p>,
    });
    expect(await screen.findByText('Nenhuma planilha enviada.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Modelo XLSX/ })).toBeInTheDocument();
    const user = userEvent.setup({ applyAccept: false });
    const input = container.querySelector<HTMLInputElement>('input[type="file"]')!;
    await user.selectOptions(screen.getByLabelText(/O que você vai importar/), 'pickups');
    await user.upload(input, new File(['x'], 'coletas.pdf', { type: 'application/pdf' }));
    expect(screen.getByText(/Envie um arquivo CSV ou XLSX/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Enviar e validar' }));
    expect(start).not.toHaveBeenCalled();

    await user.upload(input, new File(['referencia;servico'], 'coletas.csv', { type: 'text/csv' }));
    await user.click(screen.getByRole('button', { name: 'Enviar e validar' }));
    expect(await screen.findByText('prévia aberta')).toBeInTheDocument();
    expect(start).toHaveBeenCalledTimes(1);
    const [input0, key] = start.mock.calls[0]!;
    expect(input0.kind).toBe('pickups');
    expect(input0.file.name).toBe('coletas.csv');
    expect(input0.clientId).toBeUndefined();
    expect(key).toMatch(/^[0-9a-f-]{36}$/);
  });

  it('resultado exibe IDs operacionais vinculados e oferece retentativa', async () => {
    signIn(['importacoes.read-client', 'importacoes.apply-client'], clientCtx);
    const base = detail();
    const client: ClientImportDetail = {
      id: base.id,
      version: 7,
      createdAt: ts,
      updatedAt: ts,
      kind: 'shipments',
      status: 'partial',
      mode: 'all-valid',
      total: 2,
      valid: 2,
      applied: 1,
      failed: 1,
      failureCode: 'ERRO_TRANSITORIO',
      format: 'xlsx',
      fileName: 'pedidos.xlsx',
      templateVersion: 'v1',
      jobId: 'j1',
      confirmedAt: ts,
      finishedAt: ts,
      rows: page([
        { line: 2, groupKey: 'PED-1', reference: 'PED-1', volumeIndex: 1, errors: [], result: 'applied', createdId: 'aaaaaaaa-0000-4000-8000-000000000001' },
        { line: 3, groupKey: 'PED-2', reference: 'PED-2', volumeIndex: 1, errors: [{ field: '/linha', code: 'erro-transitorio', message: 'Falha temporária.' }], result: 'failed', failureCode: 'ERRO_TRANSITORIO' },
      ]),
      counts: { valid: 0, invalid: 0, applied: 1, skipped: 0, failed: 1 },
      retryable: true,
    };
    let retried: RequestInit | undefined;
    mockFetch((url, init) => {
      if (url.pathname === '/api/v1/cliente/importacoes/i1') return json(client);
      if (url.pathname === '/api/v1/cliente/importacoes/i1/retentar') {
        retried = init;
        return json({ id: 'j3', status: 'queued', importId: 'i1' }, 202);
      }
      return undefined;
    });
    renderAt('/cliente/importacoes/i1', { '/cliente/importacoes/:id': <ClientImportDetailPage /> });
    const link = await screen.findByRole('link', { name: 'Encomenda aaaaaaaa' });
    expect(link).toHaveAttribute('href', '/cliente/encomendas/aaaaaaaa-0000-4000-8000-000000000001');
    expect(screen.getByText(/Você pode retentar sem duplicar/)).toBeInTheDocument();
    const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: 'Retentar falhas temporárias' }));
    await user.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Retentar' }));
    await waitFor(() => expect(retried).toBeDefined());
    expect(header(retried!, 'If-Match')).toBe('"v7"');
  });
});
