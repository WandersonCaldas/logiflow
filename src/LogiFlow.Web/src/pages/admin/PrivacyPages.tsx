import { useState } from 'react';
import { Link, useParams } from 'react-router';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { privacyApi, type LegalHoldCreateInput, type PrivacyCreateInput } from '../../api/endpoints';
import { clientsApi } from '../../api/cadastros'; // PK-03 · seletor de clientes
import { isStale } from '../../api/problem';
import type { LegalHoldView, PrivacyActionKind, PrivacyCaseType, PrivacyDetail, PrivacyStatus, PrivacyView } from '../../api/types';
import { usePermissions } from '../../auth/session';
import { Button } from '../../components/Button';
import { DataTable, type Column } from '../../components/DataTable';
import { Dialog } from '../../components/Dialog';
import { Alert, EmptyState, ErrorState, LoadingState, StatusBadge } from '../../components/feedback';
import { ErrorSummary, SelectField, TextareaField, TextField } from '../../components/form';
import { Icon } from '../../components/Icon';
import { FilterSelect, ListBody, PageHeader } from '../../components/Page';
import { useToast } from '../../components/toast';
import { formatDate, formatDateTime } from '../../lib/format';
import { legalHoldScope, privacyActionLabel, privacyStatus, privacyType } from '../../lib/labels';
import { useListParams } from '../../lib/listParams';
import { useFormErrors } from '../../lib/useFormErrors';
import { MutationError } from '../shared/common';
import { FilterInput, shortId, todayIso } from './AuditPages';

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export const isOverdue = (c: Pick<PrivacyView, 'dueDate' | 'status'>, today = todayIso()) =>
  c.dueDate < today && !['responded', 'closed'].includes(c.status);

/** Ações permitidas por situação (espelho de PrivacyRules.Next no servidor, que é decisivo). */
export function allowedActions(status: PrivacyStatus, legalHold: boolean): PrivacyActionKind[] {
  const byStatus: Record<PrivacyStatus, PrivacyActionKind[]> = {
    received: ['verify'],
    verified: ['propose', 'reject'],
    'in-analysis': ['approve', 'reject'],
    approved: ['execute'],
    denied: ['respond'],
    executed: ['respond'],
    responded: ['respond'],
    closed: [],
  };
  const out = [...byStatus[status]];
  if (status !== 'closed') out.push(legalHold ? 'release-hold' : 'hold');
  return out;
}

// ---------- TL-24-02 · Solicitações de titulares ----------
const CREATE_FIELDS = ['type', 'clientId', 'subjectRef', 'channel', 'dueDate', 'reason'] as const;
const CREATE_LABELS = { type: 'Tipo', clientId: 'Cliente', subjectRef: 'Referência do titular', channel: 'Canal', dueDate: 'Prazo', reason: 'Motivo' };

export function CreatePrivacyCase({ onClose }: { onClose: () => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  const errors = useFormErrors('privacidade', CREATE_FIELDS);
  const [form, setForm] = useState({ type: '', clientId: '', subjectRef: '', channel: '', dueDate: '', reason: '' });
  const set = (k: keyof typeof form) => (e: { target: { value: string } }) => setForm({ ...form, [k]: e.target.value });
  // PK-03 · seletor de clientes (M04) para quem lê clientes; sem a capacidade, segue o identificador digitado.
  const { has } = usePermissions();
  const canPickClient = has('clientes.read');
  const clients = useQuery({
    queryKey: ['admin', 'clientes', 'opcoes-privacidade'],
    queryFn: ({ signal }) => clientsApi.list({ pageSize: 100, sort: 'name' }, signal),
    enabled: canPickClient,
    staleTime: 60_000,
  });
  const save = useMutation({
    mutationFn: () => {
      const body: PrivacyCreateInput = {
        type: form.type as PrivacyCaseType,
        subjectRef: form.subjectRef.trim(),
        channel: form.channel.trim(),
        dueDate: form.dueDate,
        reason: form.reason.trim(),
      };
      if (form.clientId.trim()) body.clientId = form.clientId.trim();
      return privacyApi.create(body);
    },
    onSuccess: (v) => {
      toast.success(`Solicitação ${v.protocol} registrada.`);
      void qc.invalidateQueries({ queryKey: ['admin', 'privacy'] });
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const local: Record<string, string> = {};
    if (!form.type) local.type = 'Escolha o tipo.';
    if (form.clientId.trim() && !UUID.test(form.clientId.trim())) local.clientId = 'Use o identificador do cliente.';
    if (form.subjectRef.trim().length < 3) local.subjectRef = 'Informe a referência do titular.';
    if (form.channel.trim().length < 2) local.channel = 'Informe o canal de recebimento.';
    if (!form.dueDate) local.dueDate = 'Informe o prazo.';
    else if (form.dueDate < todayIso()) local.dueDate = 'O prazo não pode estar no passado.';
    if (!form.reason.trim()) local.reason = 'Informe o motivo.';
    if (errors.setLocal(local)) save.mutate();
  };
  return (
    <Dialog
      open
      onClose={onClose}
      variant="wide"
      title="Registrar solicitação de titular"
      description="Registre casos recebidos nos canais do controlador. A identidade é verificada fora do sistema."
      busy={save.isPending}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={save.isPending}>
            Cancelar
          </Button>
          <Button variant="primary" onClick={submit} loading={save.isPending}>
            Registrar
          </Button>
        </>
      }
    >
      <form className="lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); submit(); }}>
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={CREATE_LABELS} />
        <div className="lf-grid-2">
          <SelectField id={errors.id('type')} label="Tipo" required value={form.type} onChange={set('type')} placeholder="Selecione" options={Object.entries(privacyType).map(([value, label]) => ({ value, label }))} error={errors.error('type')} />
          <TextField id={errors.id('dueDate')} label="Prazo" type="date" required min={todayIso()} value={form.dueDate} onChange={set('dueDate')} error={errors.error('dueDate')} />
          <TextField id={errors.id('subjectRef')} label="Referência do titular" hint="E-mail ou documento informado pelo titular. Fica cifrada e é exibida mascarada." required maxLength={200} autoComplete="off" value={form.subjectRef} onChange={set('subjectRef')} error={errors.error('subjectRef')} />
          <TextField id={errors.id('channel')} label="Canal" hint="Ex.: e-mail do encarregado, formulário, presencial." required maxLength={60} value={form.channel} onChange={set('channel')} error={errors.error('channel')} />
          {canPickClient ? (
            <SelectField
              id={errors.id('clientId')}
              label="Cliente (opcional)"
              hint={clients.isError ? 'Não foi possível carregar os clientes.' : 'Cliente ao qual o titular está ligado, se houver.'}
              value={form.clientId}
              onChange={set('clientId')}
              placeholder={clients.isPending ? 'Carregando clientes…' : 'Nenhum (titular sem cliente)'}
              disabled={clients.isPending}
              options={(clients.data?.items ?? []).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}${c.active ? '' : ' (inativo)'}` }))}
              error={errors.error('clientId')}
            />
          ) : (
            <TextField id={errors.id('clientId')} label="Cliente (opcional)" hint="Identificador do cliente quando o titular é ligado a ele." className="lf-input--mono" maxLength={36} value={form.clientId} onChange={set('clientId')} error={errors.error('clientId')} />
          )}
        </div>
        <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} hint="Não inclua documentos nem dados do titular." value={form.reason} onChange={set('reason')} error={errors.error('reason')} />
        <button type="submit" hidden />
      </form>
    </Dialog>
  );
}

// ---------- PK-12 · Retenção legal da empresa, de cliente ou por categoria ----------
const HOLD_FIELDS = ['clientId', 'category', 'reason'] as const;

export function CreateLegalHold({ onClose }: { onClose: () => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  const errors = useFormErrors('retencao', HOLD_FIELDS);
  const [form, setForm] = useState({ clientId: '', category: '', reason: '' });
  const set = (k: keyof typeof form) => (e: { target: { value: string } }) => setForm({ ...form, [k]: e.target.value });
  const { has } = usePermissions();
  const canPickClient = has('clientes.read');
  const clients = useQuery({
    queryKey: ['admin', 'clientes', 'opcoes-privacidade'],
    queryFn: ({ signal }) => clientsApi.list({ pageSize: 100, sort: 'name' }, signal),
    enabled: canPickClient,
    staleTime: 60_000,
  });
  const inventory = useQuery({ queryKey: ['admin', 'privacy', 'inventory'], queryFn: privacyApi.inventory, staleTime: 60_000 });
  const save = useMutation({
    mutationFn: () => {
      const body: LegalHoldCreateInput = { reason: form.reason.trim() };
      if (form.clientId.trim()) body.clientId = form.clientId.trim();
      if (form.category) body.category = form.category;
      return privacyApi.createHold(body);
    },
    onSuccess: () => {
      toast.success('Retenção legal aplicada.');
      void qc.invalidateQueries({ queryKey: ['admin', 'privacy'] });
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const local: Record<string, string> = {};
    if (form.clientId.trim() && !UUID.test(form.clientId.trim())) local.clientId = 'Use o identificador do cliente.';
    if (!form.reason.trim()) local.reason = 'Informe o motivo.';
    if (errors.setLocal(local)) save.mutate();
  };
  return (
    <Dialog
      open
      onClose={onClose}
      title="Aplicar retenção legal"
      description="Impede descarte e expurgo dos dados alcançados até ser liberada. A ação fica registrada na trilha."
      busy={save.isPending}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={save.isPending}>
            Cancelar
          </Button>
          <Button variant="primary" onClick={submit} loading={save.isPending}>
            Aplicar retenção
          </Button>
        </>
      }
    >
      <form className="lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); submit(); }}>
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={{ clientId: 'Cliente', category: 'Categoria', reason: 'Motivo' }} />
        <Alert tone="info">Sem cliente, a retenção vale para a empresa toda. Sem categoria, alcança todas as categorias e bloqueia também a eliminação de titulares.</Alert>
        <div className="lf-grid-2">
          {canPickClient ? (
            <SelectField
              id={errors.id('clientId')}
              label="Cliente (opcional)"
              value={form.clientId}
              onChange={set('clientId')}
              placeholder={clients.isPending ? 'Carregando clientes…' : 'Empresa toda'}
              disabled={clients.isPending}
              options={(clients.data?.items ?? []).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))}
              error={errors.error('clientId')}
            />
          ) : (
            <TextField id={errors.id('clientId')} label="Cliente (opcional)" hint="Identificador do cliente. Vazio: empresa toda." className="lf-input--mono" maxLength={36} value={form.clientId} onChange={set('clientId')} error={errors.error('clientId')} />
          )}
          <SelectField
            id={errors.id('category')}
            label="Categoria de retenção (opcional)"
            value={form.category}
            onChange={set('category')}
            placeholder={inventory.isPending ? 'Carregando categorias…' : 'Todas as categorias'}
            disabled={inventory.isPending}
            options={(inventory.data?.retention ?? []).map((p) => ({ value: p.category, label: `${p.label} (${p.module})` }))}
            error={errors.error('category')}
          />
        </div>
        <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} hint="Ex.: processo, auditoria ou requisição de autoridade. Não inclua dados pessoais." value={form.reason} onChange={set('reason')} error={errors.error('reason')} />
        <button type="submit" hidden />
      </form>
    </Dialog>
  );
}

function ReleaseLegalHold({ hold, onClose }: { hold: LegalHoldView; onClose: () => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  const errors = useFormErrors('liberar-retencao', ['reason'] as const);
  const [reason, setReason] = useState('');
  const m = useMutation({
    mutationFn: () => privacyApi.releaseHold(hold.id, hold.version, reason.trim()),
    onSuccess: () => {
      toast.success('Retenção legal liberada.');
      void qc.invalidateQueries({ queryKey: ['admin', 'privacy'] });
      onClose();
    },
    onError: (e) => (isStale(e) ? errors.clear() : errors.fromError(e)),
  });
  const submit = () => {
    if (errors.setLocal(reason.trim() ? {} : { reason: 'Informe o motivo.' })) m.mutate();
  };
  return (
    <Dialog
      open
      onClose={onClose}
      title="Liberar retenção legal"
      description={`${legalHoldScope[hold.scope]} · ${hold.category ?? 'todas as categorias'}`}
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={m.isPending}>
            Cancelar
          </Button>
          <Button variant="primary" onClick={submit} loading={m.isPending}>
            Liberar retenção
          </Button>
        </>
      }
    >
      <form className="lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); submit(); }}>
        <Alert tone="warning">Depois de liberada, a próxima execução da retenção pode expurgar os dados que estavam retidos.</Alert>
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={{ reason: 'Motivo' }} />
        <MutationError error={isStale(m.error) ? m.error : null} onReload={() => { m.reset(); void qc.invalidateQueries({ queryKey: ['admin', 'privacy'] }); onClose(); }} />
        <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
        <button type="submit" hidden />
      </form>
    </Dialog>
  );
}

export function LegalHoldsPanel() {
  const perms = usePermissions();
  const canAct = perms.has('auditoria.act-privacy');
  const [creating, setCreating] = useState(false);
  const [releasing, setReleasing] = useState<LegalHoldView>();
  const q = useQuery({
    queryKey: ['admin', 'privacy', 'holds'],
    queryFn: ({ signal }) => privacyApi.holds({ active: true, pageSize: 100 }, signal),
  });
  const columns: Column<LegalHoldView>[] = [
    { key: 'scope', header: 'Escopo', render: (h) => legalHoldScope[h.scope] ?? h.scope },
    {
      key: 'target',
      header: 'Alcance',
      render: (h) =>
        h.scope === 'case' && h.caseId ? (
          <Link to={`/admin/administracao/privacidade/${h.caseId}`}>Solicitação {shortId(h.caseId)}</Link>
        ) : h.clientId ? (
          <span>Cliente <code>{shortId(h.clientId)}</code></span>
        ) : (
          'Todos os clientes'
        ),
    },
    { key: 'category', header: 'Categoria', render: (h) => (h.category ? <code>{h.category}</code> : 'Todas') },
    { key: 'reason', header: 'Motivo', render: (h) => h.reason },
    { key: 'placedAt', header: 'Aplicada em', muted: true, render: (h) => formatDateTime(h.placedAt) },
    {
      key: 'actions',
      header: 'Ações',
      render: (h) =>
        canAct && h.scope !== 'case' ? (
          <Button size="sm" variant="secondary" onClick={() => setReleasing(h)}>
            Liberar
          </Button>
        ) : h.scope === 'case' ? (
          <span className="lf-hint">Liberar na solicitação</span>
        ) : null,
    },
  ];
  return (
    <section className="lf-panel" aria-labelledby="retencoes-titulo">
      <div className="lf-panel-header lf-row" style={{ justifyContent: 'space-between', gap: 8 }}>
        <h2 id="retencoes-titulo">Retenções legais ativas</h2>
        {canAct ? (
          <Button size="sm" variant="primary" onClick={() => setCreating(true)}>
            <Icon name="plus" />
            Aplicar retenção legal
          </Button>
        ) : null}
      </div>
      <div className="lf-panel-body lf-stack">
        {q.isPending ? (
          <LoadingState />
        ) : q.isError ? (
          <ErrorState error={q.error} onRetry={() => void q.refetch()} />
        ) : q.data.items.length === 0 ? (
          <EmptyState title="Nenhuma retenção legal ativa.">Aplique uma retenção da empresa toda, de um cliente ou de uma categoria quando houver processo ou auditoria.</EmptyState>
        ) : (
          <DataTable caption="Retenções legais ativas" columns={columns} rows={q.data.items} rowKey={(h) => h.id} flush />
        )}
      </div>
      {creating ? <CreateLegalHold onClose={() => setCreating(false)} /> : null}
      {releasing ? <ReleaseLegalHold hold={releasing} onClose={() => setReleasing(undefined)} /> : null}
    </section>
  );
}

function InventoryPanel() {
  const q = useQuery({ queryKey: ['admin', 'privacy', 'inventory'], queryFn: privacyApi.inventory, staleTime: 60_000 });
  return (
    <section className="lf-panel" aria-labelledby="inventario-titulo">
      <div className="lf-panel-header">
        <h2 id="inventario-titulo">Inventário e retenção</h2>
      </div>
      <div className="lf-panel-body lf-stack">
        {q.isPending ? (
          <LoadingState />
        ) : q.isError ? (
          <ErrorState error={q.error} onRetry={() => void q.refetch()} />
        ) : (
          <>
            <p>
              Retenções legais ativas: <strong>{q.data.activeLegalHolds}</strong>
            </p>
            <h3>Fontes de dados pessoais</h3>
            <ul className="lf-plain-list">
              {q.data.sources.map((s) => (
                <li key={s.category}>
                  <strong>{s.label}</strong> <span className="lf-muted">({s.module} · <code>{s.category}</code>)</span>
                  <span className="lf-hint" style={{ display: 'block' }}>
                    Suporta: {s.supports.map((x) => ({ extract: 'extrato', restrict: 'bloqueio', anonymize: 'anonimização' })[x] ?? x).join(', ')}
                  </span>
                </li>
              ))}
            </ul>
            <h3>Políticas de retenção</h3>
            <ul className="lf-plain-list">
              {q.data.retention.map((p) => (
                <li key={p.category}>
                  <strong>{p.label}</strong> <span className="lf-muted">({p.module} · {p.active ? `${p.retentionDays} dias` : 'desativada'})</span>
                  <span className="lf-hint" style={{ display: 'block' }}>
                    {p.effect}{' '}
                    {p.lastRunAt
                      ? `Última execução em ${formatDateTime(p.lastRunAt)}: ${p.lastPurged ?? 0} expurgados, ${p.lastHeld ?? 0} retidos.`
                      : 'Sem execução registrada.'}
                  </span>
                </li>
              ))}
            </ul>
          </>
        )}
      </div>
    </section>
  );
}

const LIST_FILTERS = ['type', 'status', 'from', 'to', 'legalHold'] as const;

export function PrivacyCasesPage() {
  const perms = usePermissions();
  const list = useListParams(LIST_FILTERS);
  const [creating, setCreating] = useState(false);
  const f = list.filters;
  const query = useQuery({
    queryKey: ['admin', 'privacy', 'list', list.page, list.pageSize, list.sort, list.q, f],
    queryFn: ({ signal }) =>
      privacyApi.list(
        {
          page: list.page,
          pageSize: list.pageSize,
          sort: list.sort,
          q: list.q,
          type: f.type,
          status: f.status,
          from: f.from,
          to: f.to,
          legalHold: f.legalHold === undefined ? undefined : f.legalHold === 'true',
        },
        signal,
      ),
    placeholderData: keepPreviousData,
  });
  const columns: Column<PrivacyView>[] = [
    { key: 'protocol', header: 'Protocolo', sortKey: 'protocol', render: (c) => <Link to={`/admin/administracao/privacidade/${c.id}`}>{c.protocol}</Link> },
    { key: 'type', header: 'Tipo', sortKey: 'caseType', render: (c) => privacyType[c.caseType] },
    {
      key: 'due',
      header: 'Prazo',
      sortKey: 'dueDate',
      render: (c) => (isOverdue(c) ? <StatusBadge label={`Vencido em ${formatDate(`${c.dueDate}T12:00:00`)}`} tone="danger" /> : formatDate(`${c.dueDate}T12:00:00`)),
    },
    { key: 'owner', header: 'Responsável', muted: true, render: (c) => (c.reviewerId ? `Membro ${shortId(c.reviewerId)}` : 'Não atribuído') },
    {
      key: 'status',
      header: 'Situação',
      sortKey: 'status',
      render: (c) => (
        <span className="lf-row" style={{ gap: 4 }}>
          <StatusBadge {...privacyStatus[c.status]} />
          {c.legalHold ? <StatusBadge label="Retenção legal" tone="warning" /> : null}
        </span>
      ),
    },
  ];
  return (
    <div className="lf-page">
      <PageHeader
        title="Solicitações de titulares"
        crumbs={[{ label: 'Administração' }, { label: 'Privacidade' }]}
        description="Acesso, correção, portabilidade, bloqueio e eliminação, com prazo, retenção legal e decisões registradas."
        count={query.data?.total}
        actions={
          perms.has('auditoria.create-privacy') ? (
            <Button variant="primary" onClick={() => setCreating(true)}>
              <Icon name="plus" />
              Registrar solicitação
            </Button>
          ) : null
        }
      />
      <ListBody
        filters={
          <>
            <FilterSelect label="Tipo" value={f.type ?? ''} onChange={(e) => list.update({ type: e.target.value })} options={Object.entries(privacyType).map(([value, label]) => ({ value, label }))} />
            <FilterSelect label="Situação" value={f.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={Object.entries(privacyStatus).map(([value, s]) => ({ value, label: s.label }))} />
            <FilterSelect
              label="Impedimento"
              value={f.legalHold ?? ''}
              onChange={(e) => list.update({ legalHold: e.target.value })}
              options={[
                { value: 'true', label: 'Com retenção legal' },
                { value: 'false', label: 'Sem retenção legal' },
              ]}
            />
            <FilterInput label="Recebida de" type="date" value={f.from ?? ''} onCommit={(v) => list.update({ from: v })} />
            <FilterInput label="até" type="date" value={f.to ?? ''} onCommit={(v) => list.update({ to: v })} />
          </>
        }
        activeFilters={Object.keys(f).length}
        query={query}
        table={{ caption: 'Solicitações de titulares', columns, rowKey: (c) => c.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhuma solicitação registrada."
        emptyText="Casos recebidos pelos canais do controlador aparecem aqui com prazo e situação."
        emptyAction={
          perms.has('auditoria.create-privacy') ? (
            <Button variant="primary" onClick={() => setCreating(true)}>
              Registrar solicitação
            </Button>
          ) : undefined
        }
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      <LegalHoldsPanel />
      <InventoryPanel />
      {creating ? <CreatePrivacyCase onClose={() => setCreating(false)} /> : null}
    </div>
  );
}

// ---------- TL-24-03 · Tratativa de privacidade ----------
const ACTION_TEXT: Record<PrivacyActionKind, { title: string; confirm: string; danger?: boolean }> = {
  verify: { title: 'Registrar verificação de identidade', confirm: 'Registrar verificação' },
  propose: { title: 'Propor decisão', confirm: 'Propor decisão' },
  approve: { title: 'Aprovar decisão', confirm: 'Aprovar' },
  reject: { title: 'Recusar solicitação', confirm: 'Recusar', danger: true },
  execute: { title: 'Executar decisão', confirm: 'Executar' },
  respond: { title: 'Registrar resposta ao solicitante', confirm: 'Registrar resposta' },
  hold: { title: 'Aplicar retenção legal', confirm: 'Aplicar retenção' },
  'release-hold': { title: 'Liberar retenção legal', confirm: 'Liberar retenção' },
};

const ACTION_FIELDS = ['reason', 'evidenceRef', 'resolution'] as const;

/** Aviso padronizado da resposta ao titular (decisão provisória D18/D21; mesmo texto do extrato gerado pelo servidor). */
export const PRESERVED_NOTICE =
  'Documentos já emitidos em PDF (minutas e etiquetas, romaneios, comprovantes e faturas) são preservados como emitidos, por decisão provisória do controlador. A anonimização alcança cadastros, registros e snapshots, mas não reescreve esses arquivos, que seguem a política de retenção de arquivos.';

function ActionDialog({ detail, action, onClose }: { detail: PrivacyDetail; action: PrivacyActionKind; onClose: () => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  const errors = useFormErrors('acao', ACTION_FIELDS);
  const [reason, setReason] = useState('');
  const [evidenceRef, setEvidence] = useState('');
  const [resolution, setResolution] = useState('');
  const irreversible = detail.caseType === 'elimination';
  const needsEvidence = action === 'verify';
  const needsResolution = action === 'propose' || action === 'respond';
  const showResolution = needsResolution || action === 'reject';
  const text = ACTION_TEXT[action];
  const closing = action === 'respond' && detail.status === 'responded';
  const m = useMutation({
    mutationFn: () =>
      privacyApi.act(detail.id, detail.version, {
        action,
        reason: reason.trim(),
        ...(evidenceRef.trim() ? { evidenceRef: evidenceRef.trim() } : {}),
        ...(resolution.trim() ? { resolution: resolution.trim() } : {}),
      }),
    onSuccess: () => {
      toast.success('Tratativa atualizada.');
      void qc.invalidateQueries({ queryKey: ['admin', 'privacy'] });
      onClose();
    },
    onError: (e) => (isStale(e) ? errors.clear() : errors.fromError(e)),
  });
  const submit = () => {
    const local: Record<string, string> = {};
    if (!reason.trim()) local.reason = 'Informe o motivo.';
    if (needsEvidence && !evidenceRef.trim()) local.evidenceRef = 'Informe a referência da verificação.';
    if (needsResolution && !resolution.trim()) local.resolution = action === 'propose' ? 'Descreva a decisão proposta.' : 'Registre a resposta.';
    if (errors.setLocal(local)) m.mutate();
  };
  return (
    <Dialog
      open
      onClose={onClose}
      title={closing ? 'Encerrar solicitação' : text.title}
      description={`${detail.protocol} · ${privacyType[detail.caseType]}`}
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={m.isPending}>
            Cancelar
          </Button>
          <Button variant={text.danger || (action === 'execute' && irreversible) ? 'danger' : 'primary'} onClick={submit} loading={m.isPending}>
            {closing ? 'Encerrar' : text.confirm}
          </Button>
        </>
      }
    >
      <form className="lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); submit(); }}>
        {irreversible && (action === 'propose' || action === 'approve') ? (
          <Alert tone="info" title="Dupla validação.">
            A anonimização é irreversível: a aprovação precisa ser feita por outra pessoa, diferente de quem propôs.
          </Alert>
        ) : null}
        {action === 'execute' && irreversible ? (
          <Alert tone="warning" title="Ação irreversível.">
            Os dados de contato do titular serão anonimizados nas fontes registradas. As chaves de integridade e a trilha permanecem.
            {detail.legalHold ? ' Há retenção legal ativa: a eliminação será recusada; use o bloqueio e documente.' : ''}
          </Alert>
        ) : null}
        {action === 'execute' && (detail.caseType === 'access' || detail.caseType === 'portability') ? (
          <Alert tone="info">O extrato será gerado em segundo plano e ficará disponível em Processamentos por 7 dias.</Alert>
        ) : null}
        {action === 'hold' ? <Alert tone="info">A retenção legal impede descarte e expurgo dos dados alcançados até ser liberada.</Alert> : null}
        {action === 'respond' && !closing && (detail.caseType === 'elimination' || detail.caseType === 'block') ? (
          <Alert tone="info" title="Informe ao titular.">
            {PRESERVED_NOTICE}
          </Alert>
        ) : null}
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={{ reason: 'Motivo', evidenceRef: 'Referência da verificação', resolution: 'Decisão ou resposta' }} />
        <MutationError error={isStale(m.error) ? m.error : null} onReload={() => { m.reset(); void qc.invalidateQueries({ queryKey: ['admin', 'privacy'] }); onClose(); }} />
        {needsEvidence ? (
          <TextField id={errors.id('evidenceRef')} label="Referência da verificação" hint="Protocolo do atendimento onde a identidade foi conferida. Não anexe documento." required maxLength={200} autoComplete="off" value={evidenceRef} onChange={(e) => setEvidence(e.target.value)} error={errors.error('evidenceRef')} />
        ) : null}
        {showResolution ? (
          <TextareaField id={errors.id('resolution')} label={action === 'propose' ? 'Decisão proposta' : action === 'reject' ? 'Fundamento da recusa' : 'Resposta ao solicitante'} required={needsResolution} maxLength={1000} value={resolution} onChange={(e) => setResolution(e.target.value)} error={errors.error('resolution')} />
        ) : null}
        <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
        <button type="submit" hidden />
      </form>
    </Dialog>
  );
}

const GROUPS: { title: string; actions: PrivacyActionKind[]; hint: string }[] = [
  { title: 'Verificação e decisão', actions: ['verify', 'propose', 'approve', 'reject'], hint: 'Eliminação exige dupla decisão por pessoas diferentes.' },
  { title: 'Execução', actions: ['execute'], hint: 'Aplica a decisão vigente nas fontes de dados registradas.' },
  { title: 'Resposta ao solicitante', actions: ['respond'], hint: 'Registra a resposta e, depois, o encerramento.' },
  { title: 'Retenção legal', actions: ['hold', 'release-hold'], hint: 'Marca independente da situação; impede descarte.' },
];

export function PrivacyCasePage() {
  const { id = '' } = useParams();
  const perms = usePermissions();
  const [action, setAction] = useState<PrivacyActionKind>();
  const q = useQuery({ queryKey: ['admin', 'privacy', 'detail', id], queryFn: () => privacyApi.get(id) });
  const d = q.data;
  const canAct = perms.has('auditoria.act-privacy');
  const allowed = d ? allowedActions(d.status, d.legalHold) : [];
  return (
    <div className="lf-page">
      <PageHeader
        title={d ? `Solicitação ${d.protocol}` : 'Tratativa de privacidade'}
        crumbs={[{ label: 'Administração' }, { label: 'Privacidade', to: '/admin/administracao/privacidade' }, { label: d?.protocol ?? 'Tratativa' }]}
      />
      {q.isPending ? (
        <LoadingState />
      ) : q.isError ? (
        <ErrorState error={q.error} onRetry={() => void q.refetch()} />
      ) : d ? (
        <div className="lf-stack">
          <section className="lf-panel lf-record" aria-label="Resumo da solicitação">
            <div className="lf-record-section">
              <div className="lf-row" style={{ gap: 6 }}>
                <StatusBadge {...privacyStatus[d.status]} />
                {d.legalHold ? <StatusBadge label="Retenção legal" tone="warning" /> : null}
                {isOverdue(d) ? <StatusBadge label="Prazo vencido" tone="danger" /> : null}
              </div>
              <dl className="lf-dl lf-dl--grid">
                <div>
                  <dt>Tipo</dt>
                  <dd>{privacyType[d.caseType]}</dd>
                </div>
                <div>
                  <dt>Prazo</dt>
                  <dd>{formatDate(`${d.dueDate}T12:00:00`)}</dd>
                </div>
                <div>
                  <dt>Recebida em</dt>
                  <dd>{formatDateTime(d.receivedAt)}</dd>
                </div>
                <div>
                  <dt>Referência do titular</dt>
                  <dd>
                    <code>{d.subjectHint}</code>
                  </dd>
                </div>
                <div>
                  <dt>Responsável</dt>
                  <dd>{d.reviewerId ? `Membro ${shortId(d.reviewerId)}` : 'Não atribuído'}</dd>
                </div>
                <div>
                  <dt>Aprovação</dt>
                  <dd>{d.approverId ? `Membro ${shortId(d.approverId)}` : '—'}</dd>
                </div>
                {d.clientId ? (
                  <div>
                    <dt>Cliente</dt>
                    <dd>
                      <code>{shortId(d.clientId)}</code>
                    </dd>
                  </div>
                ) : null}
              </dl>
            </div>
          </section>

          {canAct && allowed.length > 0 ? (
            <section className="lf-panel" aria-labelledby="acoes-titulo">
              <div className="lf-panel-header">
                <h2 id="acoes-titulo">Ações</h2>
              </div>
              <div className="lf-panel-body lf-privacy-actions">
                {GROUPS.map((g) => {
                  const items = g.actions.filter((a) => allowed.includes(a));
                  if (items.length === 0) return null;
                  return (
                    <div key={g.title} className="lf-privacy-group">
                      <h3>{g.title}</h3>
                      <p className="lf-hint">{g.hint}</p>
                      <div className="lf-row" style={{ gap: 8 }}>
                        {items.map((a) => (
                          <Button key={a} size="sm" variant={a === 'reject' ? 'secondary' : a === 'execute' && d.caseType === 'elimination' ? 'danger' : 'primary'} onClick={() => setAction(a)}>
                            {a === 'respond' && d.status === 'responded' ? 'Encerrar' : ACTION_TEXT[a].confirm}
                          </Button>
                        ))}
                      </div>
                    </div>
                  );
                })}
              </div>
            </section>
          ) : null}

          <section className="lf-panel" aria-labelledby="linha-titulo">
            <div className="lf-panel-header">
              <h2 id="linha-titulo">Linha do tempo</h2>
            </div>
            <div className="lf-panel-body">
              <ol className="lf-timeline">
                {d.timeline.map((t, i) => (
                  <li key={`${t.action}-${i}`}>
                    <strong>{privacyActionLabel[t.action] ?? t.action}</strong>
                    <span className="lf-hint">
                      {formatDateTime(t.occurredAt)} · Membro {shortId(t.actorId)}
                    </span>
                    <span>{t.reason}</span>
                  </li>
                ))}
              </ol>
            </div>
          </section>
          {action ? <ActionDialog key={action} detail={d} action={action} onClose={() => setAction(undefined)} /> : null}
        </div>
      ) : null}
    </div>
  );
}
