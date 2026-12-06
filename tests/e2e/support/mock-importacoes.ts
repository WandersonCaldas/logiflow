import type { Page, Route } from '@playwright/test';
import { basePermissions, mockBranchViews, type MockState } from './mock-api';
import { PK03_ADMIN_PERMS, PK03_CLIENT_PERMS } from './mock-cadastros';
import { PK04_ADMIN_PERMS, PK04_CLIENT_PERMS } from './mock-operacao';

/**
 * PK-06 · camada de mocks do M08 (importações) com dados fictícios e estado em memória. Registrada DEPOIS de
 * `mockOperacao`, tem precedência: responde `/auth/sessao` com as capacidades do PK-06 e as rotas de importação; o
 * resto segue por `route.fallback()`. Cada consulta da ficha avança um passo do processamento em segundo plano
 * (validando → pronto; aplicando → concluído), como o worker faria.
 */

export const PK06_ADMIN_PERMS = ['importacoes.read', 'importacoes.start', 'importacoes.apply', 'importacoes.download-model'];
export const PK06_CLIENT_PERMS = ['importacoes.read-client', 'importacoes.start-client', 'importacoes.apply-client', 'importacoes.download-client-model'];

const T = '2026-11-30T12:00:00Z';
const [CTR] = mockBranchViews.map((b) => b.id) as [string];
const LOJA = 'c1000000-0000-4000-8000-000000000001';

interface Row {
  line: number;
  groupKey: string;
  reference: string;
  volumeIndex: number | null;
  errors: { field: string; code: string; message: string; line: number; value?: string }[];
  result: string;
  failureCode: string | null;
  createdId: string | null;
}

interface Batch {
  id: string;
  version: number;
  createdAt: string;
  updatedAt: string;
  branchId: string;
  clientId: string;
  kind: 'shipments' | 'pickups';
  status: string;
  mode: string | null;
  total: number;
  valid: number;
  applied: number;
  failed: number;
  failureCode: string | null;
  format: string;
  fileName: string;
  templateVersion: string;
  channel: 'admin' | 'client';
  jobId: string;
  confirmedAt: string | null;
  finishedAt: string | null;
  actorId: string;
  actorName: string;
  clientName: string;
  branchName: string;
  rows: Row[];
}

export interface ImportacoesMock {
  batches: Batch[];
  calls: { method: string; path: string; headers: Record<string, string>; body?: string }[];
}

function json(route: Route, status: number, body?: unknown) {
  return route.fulfill({ status, contentType: status >= 400 ? 'application/problem+json' : 'application/json', body: body === undefined ? '' : JSON.stringify(body) });
}
const problem = (status: number, code: string, detail: string, extra: Record<string, unknown> = {}) => ({ type: `https://logiflow.dev/problemas/${code.toLowerCase()}`, title: 'Erro', status, code, detail, traceId: '00-e2e', ...extra });
const page = <T>(items: T[]) => ({ items, page: 1, pageSize: 25, total: items.length });

let seq = 0;
const nid = (prefix: string) => `${prefix}${String(++seq).padStart(6, '0')}-0000-4000-8000-000000000000`;

/** Prévia fictícia: dois volumes do mesmo pedido válidos e uma linha com CEP inválido. */
function previewRows(kind: Batch['kind']): Row[] {
  const ref = kind === 'pickups' ? 'COL' : 'PED';
  const ok = (line: number, reference: string, volumeIndex: number | null): Row => ({ line, groupKey: reference, reference, volumeIndex, errors: [], result: 'valid', failureCode: null, createdId: null });
  return [
    ok(2, `${ref}-501`, kind === 'pickups' ? null : 1),
    ...(kind === 'pickups' ? [] : [ok(3, `${ref}-501`, 2)]),
    {
      line: kind === 'pickups' ? 3 : 4,
      groupKey: `${ref}-502`,
      reference: `${ref}-502`,
      volumeIndex: kind === 'pickups' ? null : 1,
      errors: [{ field: '/cep', code: 'invalido', message: 'Informe o CEP com 8 dígitos (formate a célula como texto para manter o zero inicial).', line: kind === 'pickups' ? 3 : 4, value: '123' }],
      result: 'invalid',
      failureCode: null,
      createdId: null,
    },
  ];
}

const counts = (b: Batch) => ({
  valid: b.rows.filter((r) => r.result === 'valid').length,
  invalid: b.rows.filter((r) => r.result === 'invalid').length,
  applied: b.rows.filter((r) => r.result === 'applied').length,
  skipped: b.rows.filter((r) => r.result === 'skipped').length,
  failed: b.rows.filter((r) => r.result === 'failed').length,
});

function view(b: Batch, client: boolean) {
  const { rows: _rows, ...v } = b;
  if (!client) return v;
  const { branchId: _b, clientId: _c, channel: _ch, actorId: _a, actorName: _an, clientName: _cn, branchName: _bn, ...c } = v;
  return c;
}

function detail(b: Batch, client: boolean, result: string | null) {
  const rows = b.rows.filter((r) => !result || r.result === result);
  return { ...view(b, client), rows: page(rows), counts: counts(b), retryable: false };
}

/** Um passo do worker por consulta. */
function advance(b: Batch) {
  const touch = () => {
    b.version += 1;
    b.updatedAt = new Date().toISOString();
  };
  if (b.status === 'validating') {
    b.rows = previewRows(b.kind);
    b.total = b.rows.length;
    b.valid = b.rows.filter((r) => r.result === 'valid').length;
    b.status = 'ready';
    touch();
  } else if (b.status === 'applying') {
    const groups = new Map<string, string>();
    for (const r of b.rows.filter((x) => x.result === 'valid')) {
      if (!groups.has(r.groupKey)) groups.set(r.groupKey, nid('e7'));
      r.result = 'applied';
      r.createdId = groups.get(r.groupKey)!;
    }
    b.applied = b.rows.filter((r) => r.result === 'applied').length;
    b.status = 'completed';
    b.finishedAt = new Date().toISOString();
    touch();
  }
}

export async function mockImportacoes(p: Page, state: MockState): Promise<ImportacoesMock> {
  const mock: ImportacoesMock = {
    batches: [
      {
        id: 'e6000000-0000-4000-8000-000000000001',
        version: 3,
        createdAt: T,
        updatedAt: T,
        branchId: CTR,
        clientId: LOJA,
        kind: 'shipments',
        status: 'completed',
        mode: 'all-valid',
        total: 2,
        valid: 2,
        applied: 2,
        failed: 0,
        failureCode: null,
        format: 'xlsx',
        fileName: 'pedidos-novembro.xlsx',
        templateVersion: 'v1',
        channel: 'client',
        jobId: 'e9100000-0000-4000-8000-000000000001',
        confirmedAt: T,
        finishedAt: T,
        actorId: 'a2',
        actorName: 'Carlos Cliente',
        clientName: 'Loja Fictícia Comércio S.A.',
        branchName: 'Centro',
        rows: [
          { line: 2, groupKey: 'PED-401', reference: 'PED-401', volumeIndex: 1, errors: [], result: 'applied', failureCode: null, createdId: 'e4000000-0000-4000-8000-000000000001' },
          { line: 3, groupKey: 'PED-402', reference: 'PED-402', volumeIndex: 1, errors: [], result: 'applied', failureCode: null, createdId: 'e4000000-0000-4000-8000-000000000002' },
        ],
      },
    ],
    calls: [],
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
        permissions: client
          ? [...basePermissions.client, ...PK03_CLIENT_PERMS, ...PK04_CLIENT_PERMS, ...PK06_CLIENT_PERMS]
          : [...basePermissions.admin, ...PK03_ADMIN_PERMS, ...PK04_ADMIN_PERMS, ...PK06_ADMIN_PERMS],
        mfaEnabled: false,
        sessions: [{ id: 's0000000-0000-4000-8000-000000000001', lastSeenAt: T, expiresAt: '2026-12-01T00:00:00Z', current: true }],
      });
    }
    const m = /^\/(admin|cliente)\/importacoes(?:\/([^/]+))?(?:\/([a-z]+))?$/.exec(path);
    if (!m) return route.fallback();
    const [, portal, idOrModel, action] = m;
    const client = portal === 'cliente';
    const headers = req.headers();
    mock.calls.push({ method, path, headers, body: method === 'POST' ? (req.postData() ?? undefined) : undefined });

    if (idOrModel === 'modelo') {
      const kind = url.searchParams.get('kind') === 'pickups' ? 'coletas' : 'encomendas';
      const format = url.searchParams.get('format') === 'csv' ? 'csv' : 'xlsx';
      return route.fulfill({
        status: 200,
        contentType: format === 'csv' ? 'text/csv; charset=utf-8' : 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
        headers: { 'Content-Disposition': `attachment; filename="modelo-${kind}-v1.${format}"`, 'Cache-Control': 'private, no-store' },
        body: '﻿referencia;servico\r\n',
      });
    }

    if (!idOrModel) {
      if (method === 'GET') {
        const status = url.searchParams.get('status');
        const kind = url.searchParams.get('kind');
        const list = mock.batches.filter((b) => (!client || b.channel === 'client') && (!status || b.status === status) && (!kind || b.kind === kind));
        return json(route, 200, page(list.map((b) => view(b, client))));
      }
      if (method === 'POST') {
        if (!headers['idempotency-key']) return json(route, 428, problem(428, 'PRECONDICAO_OBRIGATORIA', 'Informe o cabeçalho Idempotency-Key.'));
        const body = req.postData() ?? '';
        const field = (name: string) => new RegExp(`name="${name}"\\r\\n\\r\\n([^\\r]*)`).exec(body)?.[1];
        const fileName = /name="file"; filename="([^"]+)"/.exec(body)?.[1] ?? 'arquivo.csv';
        if (body.includes('coluna_errada')) {
          return json(route, 400, problem(400, 'MODELO_INVALIDO', 'O cabeçalho não segue o modelo.', { errors: [{ field: '/peso_kg', code: 'ausente', message: 'Coluna obrigatória ausente.', line: 1 }] }));
        }
        const kind = field('kind') === 'pickups' ? 'pickups' : 'shipments';
        const b: Batch = {
          id: nid('e6'),
          version: 1,
          createdAt: new Date().toISOString(),
          updatedAt: new Date().toISOString(),
          branchId: field('branchId') ?? CTR,
          clientId: field('clientId') ?? LOJA,
          kind,
          status: 'validating',
          mode: null,
          total: 0,
          valid: 0,
          applied: 0,
          failed: 0,
          failureCode: null,
          format: fileName.endsWith('.xlsx') ? 'xlsx' : 'csv',
          fileName,
          templateVersion: 'v1',
          channel: client ? 'client' : 'admin',
          jobId: nid('e9'),
          confirmedAt: null,
          finishedAt: null,
          actorId: 'a1',
          actorName: 'Ana Exemplo',
          clientName: 'Loja Fictícia Comércio S.A.',
          branchName: 'Centro',
          rows: [],
        };
        mock.batches.unshift(b);
        return json(route, 202, { id: b.jobId, status: 'queued', importId: b.id });
      }
    }

    const b = mock.batches.find((x) => x.id === idOrModel && (!client || x.channel === 'client'));
    if (!b) return json(route, 404, problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));
    if (!action && method === 'GET') {
      const out = detail(b, client, url.searchParams.get('result'));
      advance(b);
      return route.fulfill({ status: 200, contentType: 'application/json', headers: { ETag: `"v${out.version}"` }, body: JSON.stringify(out) });
    }
    if (action === 'erros' && method === 'GET') {
      return route.fulfill({
        status: 200,
        contentType: 'text/csv; charset=utf-8',
        headers: { 'Content-Disposition': `attachment; filename="erros-${b.id.slice(0, 8)}.csv"`, 'Cache-Control': 'private, no-store' },
        body: '﻿linha;referencia;volume;campo;valor;codigo;mensagem\r\n4;PED-502;1;cep;123;invalido;Informe o CEP com 8 dígitos.\r\n',
      });
    }
    if (action === 'confirmar' && method === 'POST') {
      if (headers['if-match'] !== `"v${b.version}"`) return json(route, 412, problem(412, 'VERSAO_DESATUALIZADA', 'Alguém alterou o registro.', { currentVersion: b.version }));
      if (b.status !== 'ready') return json(route, 409, problem(409, 'ESTADO_INVALIDO', 'O lote não está pronto.'));
      const mode = (JSON.parse(req.postData() ?? '{}') as { mode?: string }).mode ?? '';
      if (mode === 'all-valid' && b.valid !== b.total) return json(route, 409, problem(409, 'ESTADO_INVALIDO', 'Há linhas inválidas.'));
      if (mode === 'only-valid') for (const r of b.rows.filter((x) => x.result === 'invalid')) r.result = 'skipped';
      Object.assign(b, { status: 'applying', mode, confirmedAt: new Date().toISOString() });
      b.version += 1;
      return json(route, 202, { id: b.jobId, status: 'queued', importId: b.id });
    }
    return json(route, 404, problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));
  });
  return mock;
}
