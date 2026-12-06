import type { Page, Route } from '@playwright/test';

/**
 * API simulada com dados fictícios para a demo dos três shells. Segue os contratos EP-* e projeções de
 * docs/fundacao/projecoes.md. Intercepta apenas `/api/v1/**`; o frontend real é servido pelo Nginx/Vite.
 */

export type Persona = 'admin' | 'restricted';

const T = '2026-11-30T12:00:00Z';
const V = (id: string, version = 1) => ({ id, version, createdAt: T, updatedAt: T });

const branches = [
  { id: '0b6f8d2a-0000-4000-8000-000000000001', name: 'Centro' },
  { id: '0b6f8d2a-0000-4000-8000-000000000002', name: 'Zona Norte' },
];

const adminContext = {
  membershipId: '9a1c0000-0000-4000-8000-0000000000a1',
  tenantId: '7e000000-0000-4000-8000-000000000001',
  tenantName: 'Transportes Exemplo Ltda.',
  portal: 'admin',
  branches,
  allBranches: true,
};

const clientContext = {
  membershipId: '9a1c0000-0000-4000-8000-0000000000c1',
  tenantId: adminContext.tenantId,
  tenantName: adminContext.tenantName,
  portal: 'client',
  clientId: 'c1000000-0000-4000-8000-000000000001',
  clientName: 'Loja Fictícia Comércio S.A.',
  branches: [],
  allBranches: false,
};

const ADMIN_PERMS = [
  'acesso.invite',
  'acesso.manage',
  'acesso.manage-roles',
  'acesso.manual-reset',
  'acesso.provision-client',
  'acesso.read',
  'acesso.read-roles',
  'notificacoes.download-jobs',
  'notificacoes.mark',
  'notificacoes.preferences',
  'notificacoes.read',
  'notificacoes.read-file',
  'notificacoes.read-jobs',
  'notificacoes.upload',
  'organizacao.manage-branches',
  'organizacao.manage-depots',
  'organizacao.read',
  'organizacao.read-branches',
  'organizacao.read-depots',
];
const RESTRICTED_PERMS = ['notificacoes.read', 'notificacoes.read-jobs', 'organizacao.read-branches'];
const CLIENT_PERMS = [
  'acesso.invite-team',
  'acesso.manage-team',
  'acesso.manual-reset-team',
  'acesso.read-team',
  'notificacoes.download-client-jobs',
  'notificacoes.mark-client',
  'notificacoes.preferences-client',
  'notificacoes.read-client',
  'notificacoes.read-client-jobs',
];

const address = (municipality: string, uf: string) => ({
  cep: '01001000',
  uf,
  municipality,
  street: 'Rua das Amostras',
  number: '100',
  district: 'Centro',
});

const page = <T>(items: T[]) => ({ items, page: 1, pageSize: 25, total: items.length });

const roles = [
  { ...V('r0000000-0000-4000-8000-000000000001'), name: 'Administrador da empresa', realm: 'admin', permissions: ADMIN_PERMS, active: true, builtIn: true },
  { ...V('r0000000-0000-4000-8000-000000000002'), name: 'Operador logístico', realm: 'admin', permissions: ['notificacoes.read'], active: true, builtIn: true },
  { ...V('r0000000-0000-4000-8000-000000000003'), name: 'Conferente noturno', realm: 'admin', permissions: ['organizacao.read-depots'], active: true, builtIn: false },
];
const clientRoles = [
  { ...V('r1000000-0000-4000-8000-000000000001'), name: 'Administrador do cliente', realm: 'client', permissions: CLIENT_PERMS, active: true, builtIn: true },
  { ...V('r1000000-0000-4000-8000-000000000002'), name: 'Operador do cliente', realm: 'client', permissions: [], active: true, builtIn: true },
];

const users = [
  { ...V('u0000000-0000-4000-8000-000000000001'), accountId: 'a1', name: 'Ana Exemplo', email: 'ana@exemplo.test', roleId: roles[0]!.id, roleName: roles[0]!.name, active: true },
  { ...V('u0000000-0000-4000-8000-000000000002'), accountId: 'a2', name: 'Bruno Fictício', email: 'bruno@exemplo.test', roleId: roles[1]!.id, roleName: roles[1]!.name, branchIds: [branches[0]!.id], active: true },
  { ...V('u0000000-0000-4000-8000-000000000003'), accountId: 'a3', name: 'Carla Amostra', email: 'carla@exemplo.test', roleId: roles[2]!.id, roleName: roles[2]!.name, branchIds: [branches[1]!.id], active: false },
];

const team = [
  { ...V('u1000000-0000-4000-8000-000000000001'), accountId: 'a9', name: 'Diego Cliente', email: 'diego@loja.exemplo.test', roleId: clientRoles[0]!.id, roleName: clientRoles[0]!.name, active: true },
  { ...V('u1000000-0000-4000-8000-000000000002'), accountId: 'a8', name: 'Elisa Pedidos', email: 'elisa@loja.exemplo.test', roleId: clientRoles[1]!.id, roleName: clientRoles[1]!.name, active: true },
];

const branchViews = [
  { ...V(branches[0]!.id), code: 'CTR', name: 'Centro', timezone: 'America/Sao_Paulo', address: address('São Paulo', 'SP'), calendarId: 'ca000000-0000-4000-8000-000000000001', active: true },
  { ...V(branches[1]!.id), code: 'ZN', name: 'Zona Norte', timezone: 'America/Sao_Paulo', address: address('São Paulo', 'SP'), calendarId: 'ca000000-0000-4000-8000-000000000001', active: true },
];
const depots = [
  { ...V('d0000000-0000-4000-8000-000000000001'), branchId: branches[0]!.id, code: 'DEP-01', name: 'Depósito Centro', address: address('São Paulo', 'SP'), sortingLabel: 'Triagem A', active: true },
  { ...V('d0000000-0000-4000-8000-000000000002'), branchId: branches[1]!.id, code: 'DEP-02', name: 'Depósito Norte', address: address('São Paulo', 'SP'), sortingLabel: 'Triagem B', active: true },
];
const invitations = [
  { id: 'i0000000-0000-4000-8000-000000000001', email: 'novo.operador@exemplo.test', roleId: roles[1]!.id, status: 'pending', expiresAt: '2026-12-07T12:00:00Z' },
  { id: 'i0000000-0000-4000-8000-000000000002', email: 'antigo@exemplo.test', roleId: roles[1]!.id, status: 'revoked', expiresAt: '2026-11-20T12:00:00Z' },
];
const notifications = [
  { id: 'n0000000-0000-4000-8000-000000000001', category: 'job', title: 'Importação concluída', body: 'Planilha fictícia com 120 linhas processada.', resourceType: 'job', resourceId: 'j0000000-0000-4000-8000-000000000001', deliveredAt: T },
  { id: 'n0000000-0000-4000-8000-000000000002', category: 'incident', title: 'Ocorrência publicada', body: 'Destinatário ausente na encomenda ENC-0001.', deliveredAt: T, readAt: T },
];
const jobs = [
  { ...V('j0000000-0000-4000-8000-000000000001'), kind: 'import', status: 'completed', progress: 120, total: 120, expiresAt: '2026-12-30T12:00:00Z', resultAvailable: true },
  { ...V('j0000000-0000-4000-8000-000000000002'), kind: 'report', status: 'running', progress: 40, total: 100, resultAvailable: false },
];

export interface MockState {
  persona: Persona;
  stage: 'anonymous' | 'context-required' | 'ready';
  context?: typeof adminContext | typeof clientContext;
  calls: { method: string; path: string; headers: Record<string, string> }[];
}

function json(route: Route, status: number, body?: unknown) {
  return route.fulfill({
    status,
    contentType: status >= 400 ? 'application/problem+json' : 'application/json',
    body: body === undefined ? '' : JSON.stringify(body),
  });
}

const problem = (status: number, code: string, detail: string) => ({ type: `https://logiflow.dev/problemas/${code.toLowerCase()}`, title: 'Erro', status, code, detail, traceId: '00-e2e' });

export async function mockApi(p: Page, persona: Persona = 'admin'): Promise<MockState> {
  const state: MockState = { persona, stage: 'anonymous', calls: [] };
  const pk12 = pk12Handlers(); // PK-12 · M24
  const token = () => `e2e-${state.stage}-${state.context?.membershipId ?? 'pre'}`;
  const auth = (stage: string, context?: unknown) => ({ stage, accessToken: token(), tokenType: 'Bearer', expiresIn: 600, ...(context ? { context } : {}) });

  await p.route('**/api/v1/**', async (route) => {
    const req = route.request();
    const url = new URL(req.url());
    const path = url.pathname.replace('/api/v1', '');
    const method = req.method();
    state.calls.push({ method, path, headers: req.headers() });
    const authed = (req.headers()['authorization'] ?? '').startsWith('Bearer ');

    // ---------- Conta e sessão ----------
    if (path === '/auth/login' && method === 'POST') {
      state.stage = 'context-required';
      return json(route, 200, auth('context-required'));
    }
    if (path === '/auth/refresh') return state.stage === 'anonymous' ? json(route, 401, problem(401, 'SESSAO_INVALIDA', 'Sessão inválida ou expirada.')) : json(route, 200, auth(state.stage, state.context));
    if (path === '/auth/logout') {
      state.stage = 'anonymous';
      state.context = undefined;
      return route.fulfill({ status: 204 });
    }
    if (!authed) return json(route, 401, problem(401, 'SESSAO_INVALIDA', 'Sessão inválida ou expirada.'));
    if (path === '/auth/contextos') return json(route, 200, persona === 'restricted' ? [adminContext] : [adminContext, clientContext]);
    if (path === '/auth/contexto' && method === 'POST') {
      const body = req.postDataJSON() as { membershipId: string };
      state.context = body.membershipId === clientContext.membershipId ? clientContext : adminContext;
      state.stage = 'ready';
      return json(route, 200, auth('ready', state.context));
    }
    if (path === '/auth/sessao') {
      const perms = state.context?.portal === 'client' ? CLIENT_PERMS : persona === 'restricted' ? RESTRICTED_PERMS : ADMIN_PERMS;
      return json(route, 200, {
        context: state.context,
        user: { id: 'a1', name: 'Ana Exemplo', email: 'ana@exemplo.test' },
        stage: state.stage,
        permissions: state.stage === 'ready' ? perms : [],
        mfaEnabled: false,
        sessions: [
          { id: 's0000000-0000-4000-8000-000000000001', lastSeenAt: T, expiresAt: '2026-12-01T00:00:00Z', current: true },
          { id: 's0000000-0000-4000-8000-000000000002', lastSeenAt: T, expiresAt: '2026-12-01T00:00:00Z', current: false },
        ],
      });
    }

    // ---------- Administrativo ----------
    if (path === '/admin/empresa') return json(route, 200, { id: adminContext.tenantId, slug: 'transportes-exemplo', legalName: 'Transportes Exemplo Ltda.', displayName: 'Transportes Exemplo', active: true });
    if (path === '/admin/filiais') return json(route, 200, page(branchViews));
    if (path === '/admin/depositos') return json(route, 200, page(depots));
    if (path === '/admin/usuarios') return json(route, 200, page(users));
    if (path.startsWith('/admin/usuarios/')) return json(route, 200, users.find((u) => path.endsWith(u.id)) ?? users[0]);
    if (path === '/admin/convites') return json(route, 200, page(invitations));
    if (path === '/admin/perfis') return json(route, 200, page(roles));
    if (path.startsWith('/admin/perfis/')) return json(route, 200, roles.find((r) => path.endsWith(r.id)) ?? roles[2]);
    if (/^\/(admin|cliente)\/notificacoes$/.test(path)) {
      const unread = url.searchParams.get('unread') === 'true';
      return json(route, 200, page(unread ? notifications.filter((n) => !n.readAt) : notifications));
    }
    if (/^\/(admin|cliente)\/notificacoes\/preferencias$/.test(path)) return json(route, 200, { version: 1, emailEvents: ['job'], smtpAvailable: false });
    if (/^\/(admin|cliente)\/notificacoes\/ler$/.test(path)) return route.fulfill({ status: 204 });
    if (/^\/(admin|cliente)\/processamentos$/.test(path)) return json(route, 200, page(jobs));
    if (/^\/(admin|cliente)\/processamentos\/[^/]+$/.test(path)) {
      const job = jobs.find((j) => path.endsWith(j.id)) ?? jobs[0]!;
      return json(route, 200, { ...job, items: page([{ itemKey: '1', status: 'completed' }, { itemKey: '2', status: 'failed', code: 'cep_invalido' }]) });
    }

    // ---------- Cliente ----------
    if (path === '/cliente/equipe') return json(route, 200, page(team));
    if (path === '/cliente/equipe/convites') return json(route, 200, page([]));
    if (path === '/cliente/equipe/perfis') return json(route, 200, clientRoles);
    if (path.startsWith('/cliente/equipe/')) return json(route, 200, team[0]);

    if (await pk12(route, path, method, url)) return; // PK-12 · M24
    return json(route, 404, problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));
  });
  return state;
}

export const credentials = { email: 'ana@exemplo.test', password: 'senha-ficticia-123' };

// ---- PK-03 · base exportada para a camada de mocks de cadastros (support/mock-cadastros.ts) ----
export const basePermissions = { admin: ADMIN_PERMS, restricted: RESTRICTED_PERMS, client: CLIENT_PERMS };
export const mockContexts = { admin: adminContext, client: clientContext };
export const mockBranchViews = branchViews;
// ---- fim PK-03 ----
// ---------- PK-12 · M24 · Auditoria e privacidade ----------
ADMIN_PERMS.push('auditoria.read', 'auditoria.export', 'auditoria.read-privacy', 'auditoria.create-privacy', 'auditoria.act-privacy');

const auditEntries = [
  {
    id: 'ae000000-0000-4000-8000-000000000001',
    actorId: users[0]!.id,
    resourceType: 'iam.membership',
    resourceId: users[1]!.id,
    action: 'acesso.membro.reduzir',
    outcome: 'success',
    occurredAt: T,
    correlationId: 'corr-ficticia-0001',
    requestId: 'req-ficticia-0001',
    changes: [
      { field: 'email', before: 'b***@exemplo.test', after: 'b***@exemplo.test' },
      { field: 'branchIds', before: `${branches[0]!.id},${branches[1]!.id}`, after: branches[0]!.id },
    ],
    reason: 'Ajuste de alcance da equipe',
  },
  {
    id: 'ae000000-0000-4000-8000-000000000002',
    serviceActor: 'retencao',
    resourceType: 'retention_policy',
    action: 'privacidade.retencao.expurgo',
    outcome: 'success',
    occurredAt: T,
    changes: [{ field: 'category', after: 'arquivos.resultado-job' }, { field: 'purged', after: '3' }],
    reason: 'Expurgo por política de retenção',
  },
];

const caseTransitions: Record<string, Record<string, string>> = {
  verify: { received: 'verified' },
  propose: { verified: 'in-analysis' },
  approve: { 'in-analysis': 'approved' },
  reject: { verified: 'denied', 'in-analysis': 'denied' },
  execute: { approved: 'executed' },
  respond: { executed: 'responded', denied: 'responded', responded: 'closed' },
};

function pk12Handlers() {
  const privacyCase = {
    ...V('pc000000-0000-4000-8000-000000000001', 1),
    caseType: 'elimination',
    receivedAt: T,
    dueDate: '2099-12-15',
    status: 'received',
    legalHold: false,
    protocol: 'PRV-20261130-A1B2C3',
    reviewerId: undefined as string | undefined,
    approverId: undefined as string | undefined,
    subjectHint: 't***@exemplo.test',
    timeline: [{ action: 'receive', occurredAt: T, reason: 'Pedido recebido pelo canal do encarregado', actorId: users[0]!.id }],
  };
  const legalHolds: Array<ReturnType<typeof V> & { scope: string; clientId?: string; category?: string; reason: string; placedBy: string; placedAt: string; active: boolean }> = [
    {
      ...V('lh000000-0000-4000-8000-000000000001', 1),
      scope: 'company',
      category: 'arquivos.resultado-job',
      reason: 'Perícia fictícia em andamento',
      placedBy: users[0]!.id,
      placedAt: T,
      active: true,
    },
  ];
  const view = () => {
    const { timeline: _t, subjectHint: _s, approverId: _a, ...v } = privacyCase;
    return v;
  };
  return async (route: Route, path: string, method: string, url: URL): Promise<boolean> => {
    if (path === '/admin/auditoria' && method === 'GET') {
      const entity = url.searchParams.get('entity');
      await json(route, 200, page(auditEntries.filter((e) => !entity || e.resourceType === entity)));
      return true;
    }
    if (path.startsWith('/admin/auditoria/') && path !== '/admin/auditoria/exportacoes' && method === 'GET') {
      const e = auditEntries.find((x) => path.endsWith(x.id));
      await json(route, e ? 200 : 404, e ?? problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));
      return true;
    }
    if (path === '/admin/auditoria/exportacoes' && method === 'POST') {
      await json(route, 202, { id: 'j0000000-0000-4000-8000-0000000000e1', status: 'queued' });
      return true;
    }
    if (path === '/admin/privacidade/inventario') {
      await json(route, 200, {
        sources: [{ category: 'iam.membro', label: 'Conta e vínculos de acesso', module: 'M02', supports: ['extract', 'restrict', 'anonymize'] }],
        retention: [
          { category: 'arquivos.resultado-job', label: 'Resultados de processamentos', module: 'M23', retentionDays: 7, effect: 'Remove o arquivo gerado.', active: true, lastRunAt: T, lastPurged: 3, lastHeld: 1 },
        ],
        activeLegalHolds: privacyCase.legalHold ? 1 : 0,
      });
      return true;
    }
    if (path === '/admin/privacidade/solicitacoes' && method === 'GET') {
      await json(route, 200, page([view()]));
      return true;
    }
    if (path === '/admin/privacidade/solicitacoes' && method === 'POST') {
      await json(route, 201, { ...view(), id: 'pc000000-0000-4000-8000-000000000002', protocol: 'PRV-20261130-NOVO01', status: 'received' });
      return true;
    }
    if (path === `/admin/privacidade/solicitacoes/${privacyCase.id}` && method === 'GET') {
      await json(route, 200, privacyCase);
      return true;
    }
    if (path === `/admin/privacidade/solicitacoes/${privacyCase.id}/acoes` && method === 'POST') {
      const req = route.request();
      if (req.headers()['if-match'] !== `"v${privacyCase.version}"`) {
        await json(route, 412, { ...problem(412, 'VERSAO_DESATUALIZADA', 'Alguém alterou o registro.'), currentVersion: privacyCase.version });
        return true;
      }
      const body = req.postDataJSON() as { action: string; reason: string };
      if (body.action === 'hold' || body.action === 'release-hold') privacyCase.legalHold = body.action === 'hold';
      else {
        const next = caseTransitions[body.action]?.[privacyCase.status];
        if (!next) {
          await json(route, 409, problem(409, 'ESTADO_INVALIDO', 'Ação não permitida no estado atual do caso.'));
          return true;
        }
        if (body.action === 'verify') privacyCase.reviewerId = users[0]!.id;
        if (body.action === 'approve') privacyCase.approverId = users[1]!.id;
        privacyCase.status = next;
      }
      privacyCase.version += 1;
      privacyCase.timeline.push({ action: body.action, occurredAt: T, reason: body.reason, actorId: users[0]!.id });
      await json(route, 200, view());
      return true;
    }
    // PK-12 (fechamento) · retenções legais da empresa, de cliente e por categoria.
    if (path === '/admin/privacidade/retencoes-legais' && method === 'GET') {
      await json(route, 200, page(legalHolds.filter((h) => h.active)));
      return true;
    }
    if (path === '/admin/privacidade/retencoes-legais' && method === 'POST') {
      const body = route.request().postDataJSON() as { clientId?: string; category?: string; reason: string };
      const h = {
        ...V(`lh000000-0000-4000-8000-00000000000${legalHolds.length + 1}`, 1),
        scope: body.clientId ? 'client' : 'company',
        clientId: body.clientId,
        category: body.category,
        reason: body.reason,
        placedBy: users[0]!.id,
        placedAt: T,
        active: true,
      };
      legalHolds.push(h);
      await json(route, 201, h);
      return true;
    }
    const release = /^\/admin\/privacidade\/retencoes-legais\/([^/]+)\/liberar$/.exec(path);
    if (release && method === 'POST') {
      const h = legalHolds.find((x) => x.id === release[1]);
      if (!h) {
        await json(route, 404, problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));
        return true;
      }
      if (route.request().headers()['if-match'] !== `"v${h.version}"`) {
        await json(route, 412, { ...problem(412, 'VERSAO_DESATUALIZADA', 'Alguém alterou o registro.'), currentVersion: h.version });
        return true;
      }
      h.active = false;
      h.version += 1;
      await json(route, 200, h);
      return true;
    }
    return false;
  };
}
