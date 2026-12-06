import type { Page, Route } from '@playwright/test';
import { basePermissions, mockBranchViews, type MockState } from './mock-api';
import { PK03_ADMIN_PERMS, PK03_CLIENT_PERMS } from './mock-cadastros';
import { PK04_ADMIN_PERMS, PK04_CLIENT_PERMS } from './mock-operacao';

/**
 * PK-09 · camada de mocks de M16 (entregas), M17 (ocorrências), M18 (comprovantes) e M19 (reversa) com dados fictícios e
 * estado em memória. Registrada DEPOIS das camadas de cadastros e operação, tem precedência: responde `/auth/sessao` com
 * as capacidades do PK-09 (além das de PK-03/PK-04) e as rotas de pós-entrega; o resto segue por `route.fallback()`.
 */

export const PK09_ADMIN_PERMS = [
  'entregas.read',
  'entregas.finish',
  'entregas.fail',
  'entregas.reverse',
  'entregas.batch',
  'ocorrencias.read',
  'ocorrencias.open',
  'ocorrencias.manage',
  'ocorrencias.request',
  'ocorrencias.decide',
  'comprovantes.read',
  'comprovantes.create',
  'comprovantes.validate',
  'comprovantes.publish',
  'comprovantes.invalidate',
  'comprovantes.download',
  'reversa.read',
  'reversa.request',
  'reversa.decide',
  'reversa.schedule',
  'reversa.request-return',
  'reversa.confirm-return',
  'reversa.record-loss',
  'reversa.cancel',
  'reversa.compensate-return',
];

export const PK09_CLIENT_PERMS = [
  'ocorrencias.read-client',
  'ocorrencias.request-client',
  'ocorrencias.read-corrections',
  'comprovantes.read-client',
  'comprovantes.download-client',
  'reversa.read-client',
  'reversa.request-client',
];

const T = '2026-11-30T12:00:00Z';
const [CTR] = mockBranchViews.map((b) => b.id) as [string];
const CLIENT = 'c1000000-0000-4000-8000-000000000001';
const COURIER = 'f0000000-0000-4000-8000-000000000001';
export const SHIPMENT = '59000000-0000-4000-8000-000000000001';
export const INCIDENT = '19000000-0000-4000-8000-000000000001';
export const PROOF = 'b9000000-0000-4000-8000-000000000001';
export const REVERSE = 'a9000000-0000-4000-8000-000000000001';
const CORRECTION = 'c9000000-0000-4000-8000-000000000001';
const win = { startAt: '2026-11-30T13:00:00Z', endAt: '2026-11-30T21:00:00Z' };
const address = (street: string) => ({ cep: '01001000', uf: 'SP', municipality: 'São Paulo', street, number: '100', district: 'Centro' });

type Rec = Record<string, unknown> & { id: string; version: number };

const volume = (n: number) => ({
  id: `a7900000-0000-4000-8000-00000000000${n}`,
  version: 1,
  createdAt: T,
  updatedAt: T,
  branchId: CTR,
  clientId: CLIENT,
  shipmentId: SHIPMENT,
  ordinal: n,
  code: `V9000000000${n}`,
  weightKg: '1.500',
  lengthCm: '20.0',
  widthCm: '15.0',
  heightCm: '10.0',
  state: 'with-courier',
  holder: { kind: 'courier', id: COURIER, branchId: CTR },
});

function seed() {
  const delivery: Rec = {
    id: SHIPMENT,
    version: 5,
    createdAt: T,
    updatedAt: T,
    branchId: CTR,
    clientId: CLIENT,
    ref: 'PED-9001',
    trackingCode: 'LF9K2M9QW4XA',
    serviceId: 's0000000-0000-4000-8000-000000000001',
    window: win,
    acceptedAt: T,
    dueAt: '2026-12-01T21:00:00Z',
    trackingState: 'in-operation',
    destinationCity: 'São Paulo',
    counts: { expected: 2, delivered: 0, returned: 0, lost: 0, pending: 2 },
    flags: [],
    attempts: 1,
    manifestId: null,
    courierId: COURIER,
    stopId: null,
    volumes: [volume(1), volume(2)],
    requiredProofKinds: ['signature'],
    directAllowed: true,
    attemptLimit: 3,
    activeStop: null,
    openIncidents: 1,
    destinationName: 'Maria Destinatária',
    destinationLine: 'Rua Exemplo, 100 · Centro · São Paulo/SP',
  };
  const attempts: Record<string, unknown>[] = [
    {
      id: 'a8900000-0000-4000-8000-000000000001',
      shipmentId: SHIPMENT,
      stopId: null,
      courierId: COURIER,
      attemptNo: 1,
      occurredAt: '2026-11-30T14:00:00Z',
      outcome: 'failure',
      reasonCode: 'AUSENTE',
      notes: 'Portão fechado',
      proofId: null,
      reversesId: null,
      volumeIds: [volume(1).id, volume(2).id],
      direct: false,
      evidenceIds: [],
      compensatedVolumeIds: [],
      actorId: null,
      recordedAt: '2026-11-30T14:01:00Z',
    },
  ];
  const proof: Rec = {
    id: PROOF,
    version: 2,
    createdAt: T,
    updatedAt: T,
    shipmentId: SHIPMENT,
    kind: 'delivery',
    revision: 1,
    receiverName: 'Recebedora Fictícia',
    relation: 'Portaria',
    method: 'signature',
    occurredAt: '2026-11-30T15:00:00Z',
    internalNotes: 'Observação interna fictícia',
    status: 'validated',
    publishedAt: null,
    invalidationReason: null,
    files: [{ id: 'f9000000-0000-4000-8000-000000000001', version: 1, createdAt: T, updatedAt: T, purpose: 'proof', sha256: 'b'.repeat(64), sizeBytes: 2048, mime: 'image/png', safeName: 'assinatura.png', state: 'clean' }],
    branchId: CTR,
    clientId: CLIENT,
    trackingCode: 'LF9K2M9QW4XA',
    attemptId: null,
    caseId: null,
    supersedesId: null,
    supersededById: null,
    filesRemoved: false,
  };
  const correction = {
    id: CORRECTION,
    version: 1,
    createdAt: T,
    updatedAt: T,
    shipmentId: SHIPMENT,
    incidentId: INCIDENT,
    oldAddress: address('Rua Exemplo'),
    proposedAddress: address('Rua Correta'),
    status: 'pending',
    requesterId: '9a1c0000-0000-4000-8000-0000000000c1',
    approverId: null,
    reason: 'Número do prédio trocado',
    decisionReason: null,
    decidedAt: null,
    channel: 'client',
  };
  const incident: Rec = {
    id: INCIDENT,
    version: 3,
    createdAt: T,
    updatedAt: T,
    branchId: CTR,
    clientId: CLIENT,
    shipmentId: SHIPMENT,
    reasonCode: 'AUSENTE',
    assigneeId: null,
    occurredAt: '2026-11-30T14:00:00Z',
    severity: 2,
    status: 'open',
    publicMessage: null,
    reasonLabel: 'Destinatário ausente',
    publishedAt: null,
    volumeIds: [volume(1).id, volume(2).id],
    trackingCode: 'LF9K2M9QW4XA',
    notes: 'Portão fechado',
    evidenceIds: [],
    resolution: null,
    timeline: [{ id: 'e9000000-0000-4000-8000-000000000001', sequence: 4, eventType: 'incident.opened', occurredAt: '2026-11-30T14:00:00Z', recordedAt: '2026-11-30T14:01:00Z', summary: 'Ocorrência aberta: Destinatário ausente (2 volume(s)).', changes: [] }],
    pendingCorrection: correction,
    corrections: [correction],
    publicLabel: 'Destinatário ausente',
    category: 'delivery',
  };
  const reverse: Rec = {
    id: REVERSE,
    version: 1,
    createdAt: T,
    updatedAt: T,
    branchId: CTR,
    clientId: CLIENT,
    shipmentId: SHIPMENT,
    kind: 'redelivery',
    status: 'requested',
    window: null,
    reason: 'Estarei em casa amanhã',
    attemptsGranted: null,
    counts: { pending: 2, resolved: 0 },
    trackingCode: 'LF9K2M9QW4XA',
    destination: null,
    decisionReason: null,
    decisionBy: null,
    lossProposedBy: null,
    evidenceId: null,
    chargeId: null,
    volumes: [1, 2].map((n) => ({ volumeId: volume(n).id, state: 'pending', resolvedAt: null, proofId: null, code: volume(n).code, ordinal: n })),
    extraCharge: null,
    channel: 'client',
    sourceAttemptId: attempts[0]?.id,
    lossVolumeIds: [],
    lossReason: null,
    decidedAt: null,
    cancelReason: null,
    timeline: [],
  };
  return { delivery, attempts, proof, incident, reverse, calls: [] as { method: string; path: string; headers: Record<string, string>; body?: unknown }[] };
}

export type EntregasMock = ReturnType<typeof seed>;

const page = <X>(items: X[]) => ({ items, page: 1, pageSize: 25, total: items.length });
function json(route: Route, status: number, body?: unknown) {
  return route.fulfill({ status, contentType: status >= 400 ? 'application/problem+json' : 'application/json', body: body === undefined ? '' : JSON.stringify(body) });
}
const problem = (status: number, code: string, detail: string) => ({ type: `https://logiflow.dev/problemas/${code.toLowerCase()}`, title: 'Erro', status, code, detail, traceId: '00-e2e' });

export async function mockEntregas(p: Page, state: MockState): Promise<EntregasMock> {
  const mock = seed();
  const stale = (headers: Record<string, string>, rec: Rec) => headers['if-match'] !== `"v${rec.version}"`;
  const bump = (rec: Rec) => {
    rec.version += 1;
    rec.updatedAt = new Date().toISOString();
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
          ? [...basePermissions.client, ...PK03_CLIENT_PERMS, ...PK04_CLIENT_PERMS, ...PK09_CLIENT_PERMS]
          : [...basePermissions.admin, ...PK03_ADMIN_PERMS, ...PK04_ADMIN_PERMS, ...PK09_ADMIN_PERMS],
        mfaEnabled: false,
        sessions: [{ id: 's0000000-0000-4000-8000-000000000001', lastSeenAt: T, expiresAt: '2026-12-01T00:00:00Z', current: true }],
      });
    }
    const mine =
      /^\/admin\/(entregas|ocorrencias|comprovantes|reversa|reentregas|devolucoes|perdas|correcoes-de-endereco)(\/|$)/.test(path) ||
      /^\/cliente\/(ocorrencias|comprovantes|reversa|reentregas)(\/|$)/.test(path) ||
      /^\/(admin|cliente)\/encomendas\/[^/]+\/correcoes-de-endereco$/.test(path) ||
      (path === '/cliente/encomendas' && url.searchParams.get('status') === 'in-operation');
    if (!mine) return route.fallback();
    const body = method === 'POST' ? ((req.postDataJSON() as Record<string, unknown> | null) ?? undefined) : undefined;
    const headers = req.headers();
    mock.calls.push({ method, path, headers, body });
    const { delivery, proof, incident, reverse } = mock;

    // ---------- M16 ----------
    if (path === '/admin/entregas' && method === 'GET') return json(route, 200, page([delivery]));
    if (path === `/admin/entregas/${SHIPMENT}` && method === 'GET') return json(route, 200, delivery);
    if (path === `/admin/entregas/${SHIPMENT}/tentativas` && method === 'GET') return json(route, 200, page(mock.attempts));
    if (path === `/admin/entregas/${SHIPMENT}/concluir` && method === 'POST') {
      if (stale(headers, delivery)) return json(route, 412, problem(412, 'VERSAO_DESATUALIZADA', 'O registro mudou desde a leitura.'));
      if (body?.proofId !== PROOF) return json(route, 422, problem(422, 'PROVA_OBRIGATORIA', 'Informe o comprovante validado.'));
      const ids = (body.volumeIds as string[] | undefined) ?? [];
      const vols = delivery.volumes as ReturnType<typeof volume>[];
      for (const v of vols) if (ids.includes(v.id)) Object.assign(v, { state: 'delivered', holder: { kind: 'recipient' } });
      const delivered = vols.filter((v) => v.state === 'delivered').length;
      delivery.counts = { expected: 2, delivered, returned: 0, lost: 0, pending: 2 - delivered };
      if (delivered === 2) delivery.trackingState = 'delivered';
      delivery.attempts = 2;
      bump(delivery);
      proof.status = 'linked';
      mock.attempts.unshift({ ...mock.attempts[mock.attempts.length - 1], id: 'a8900000-0000-4000-8000-000000000002', attemptNo: 2, outcome: 'success', reasonCode: null, notes: null, proofId: PROOF, volumeIds: ids, direct: true });
      return json(route, 200, delivery);
    }

    // ---------- M18 ----------
    if (path === '/admin/comprovantes' && method === 'GET') {
      const status = url.searchParams.get('status');
      return json(route, 200, page([proof].filter((x) => !status || x.status === status)));
    }
    if (path === `/admin/comprovantes/${PROOF}` && method === 'GET') return json(route, 200, proof);
    if (path === `/admin/comprovantes/${PROOF}/publicar` && method === 'POST') {
      if (stale(headers, proof)) return json(route, 412, problem(412, 'VERSAO_DESATUALIZADA', 'O registro mudou desde a leitura.'));
      Object.assign(proof, { status: 'published', publishedAt: new Date().toISOString() });
      bump(proof);
      return json(route, 200, proof);
    }

    // ---------- M17 ----------
    if (path === '/admin/ocorrencias' && method === 'GET') return json(route, 200, page([incident]));
    if (path === `/admin/ocorrencias/${INCIDENT}` && method === 'GET') return json(route, 200, incident);
    if (path === `/admin/correcoes-de-endereco/${CORRECTION}/decidir` && method === 'POST') {
      if (body?.repriceAcknowledged !== true && body?.decision === 'approve') return json(route, 422, problem(422, 'REGRA_VIOLADA', 'Confirme a reprecificação.'));
      const c = { ...(incident.pendingCorrection as Record<string, unknown>), status: body?.decision === 'approve' ? 'approved' : 'rejected', decisionReason: body?.reason, decidedAt: new Date().toISOString(), version: 2 };
      incident.pendingCorrection = null;
      incident.corrections = [c];
      bump(incident);
      return json(route, 200, c);
    }

    // ---------- M19 ----------
    if (path === '/admin/reversa' && method === 'GET') return json(route, 200, page([reverse]));
    if (path === `/admin/reversa/${REVERSE}` && method === 'GET') return json(route, 200, reverse);
    if (path === `/admin/reversa/${REVERSE}/decidir` && method === 'POST') {
      if (stale(headers, reverse)) return json(route, 412, problem(412, 'VERSAO_DESATUALIZADA', 'O registro mudou desde a leitura.'));
      Object.assign(reverse, {
        status: body?.decision === 'approve' ? (body.window ? 'scheduled' : 'approved') : 'rejected',
        decisionReason: body?.reason,
        attemptsGranted: body?.attemptsGranted ?? null,
        window: body?.window ?? null,
        decidedAt: new Date().toISOString(),
      });
      bump(reverse);
      return json(route, 200, reverse);
    }

    // ---------- Portal do cliente ----------
    const clientRef = { trackingCode: 'LF9K2M9QW4XA', shipmentRef: 'PED-9001' };
    if (path === '/cliente/encomendas')
      return json(route, 200, page([{ id: SHIPMENT, version: 5, createdAt: T, updatedAt: T, ref: 'PED-9001', trackingCode: 'LF9K2M9QW4XA', serviceId: delivery.serviceId, window: win, acceptedAt: T, dueAt: delivery.dueAt, trackingState: 'in-operation', destinationCity: 'São Paulo', counts: delivery.counts, flags: [] }]));
    if (path === '/cliente/comprovantes' && method === 'GET')
      return json(route, 200, page([{ id: PROOF, version: 3, createdAt: T, updatedAt: T, shipmentId: SHIPMENT, kind: 'delivery', revision: 1, occurredAt: proof.occurredAt, publishedAt: T, pdfAvailable: true, ...clientRef }]));
    if (path === '/cliente/ocorrencias' && method === 'GET')
      return json(route, 200, page([{ id: INCIDENT, version: 3, createdAt: T, updatedAt: T, shipmentId: SHIPMENT, occurredAt: incident.occurredAt, status: 'awaiting-client', publicReason: 'Destinatário ausente', publicMessage: 'Confirme o endereço para a nova tentativa.', needsAction: true, timeline: [], ...clientRef }]));
    if (path === `/cliente/ocorrencias/${INCIDENT}` && method === 'GET')
      return json(route, 200, { id: INCIDENT, version: 3, createdAt: T, updatedAt: T, shipmentId: SHIPMENT, occurredAt: incident.occurredAt, status: 'awaiting-client', publicReason: 'Destinatário ausente', publicMessage: 'Confirme o endereço para a nova tentativa.', needsAction: true, timeline: [{ eventType: 'incident.published', occurredAt: T, municipality: 'São Paulo', label: 'Ocorrência na entrega', detail: 'Destinatário ausente' }], ...clientRef });
    const clientCase = { id: REVERSE, version: 1, createdAt: T, updatedAt: T, shipmentId: SHIPMENT, kind: 'redelivery', status: reverse.status, window: reverse.window, publicReason: 'Nova tentativa de entrega', destinationCity: null, counts: reverse.counts, timeline: [], ...clientRef };
    if (path === '/cliente/reversa' && method === 'GET') return json(route, 200, page([clientCase]));
    if (path === `/cliente/reversa/${REVERSE}` && method === 'GET') return json(route, 200, clientCase);
    if (path === '/cliente/reentregas' && method === 'POST') {
      if (!body?.shipmentId) return json(route, 400, { ...problem(400, 'MODELO_INVALIDO', 'Revise os campos.'), errors: [{ field: '/shipmentId', code: 'obrigatorio', message: 'Informe o pedido.' }] });
      return json(route, 201, clientCase);
    }
    if (/^\/cliente\/encomendas\/[^/]+\/correcoes-de-endereco$/.test(path) && method === 'GET') return json(route, 200, page([]));
    return json(route, 404, problem(404, 'NAO_ENCONTRADO', 'Registro não encontrado.'));
  });
  return mock;
}
