import { useId, useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { keepPreviousData, useMutation, useQuery } from '@tanstack/react-query';
import { auditApi } from '../../api/endpoints';
import type { AuditFilter, AuditView, Id, JobRef } from '../../api/types';
import { useAuth, usePermissions } from '../../auth/session';
import { Button } from '../../components/Button';
import type { Column } from '../../components/DataTable';
import { Dialog } from '../../components/Dialog';
import { Alert, ErrorState, LoadingState, StatusBadge } from '../../components/feedback';
import { FilterSelect, ListBody, PageHeader } from '../../components/Page';
import { Icon } from '../../components/Icon';
import { formatDateTime } from '../../lib/format';
import { auditOutcome, lookup, resourceTypeLabel, resourceTypes } from '../../lib/labels';
import { useListParams } from '../../lib/listParams';
import { MutationError } from '../shared/common';

/** Identificador curto para exibição pseudonimizada (nunca nome ou e-mail). */
export const shortId = (id: string | undefined) => (id ? id.replace(/-/g, '').slice(-6).toUpperCase() : '—');

/** Ator pseudonimizado: rotina de serviço ou referência curta do vínculo. */
export function actorLabel(a: Pick<AuditView, 'actorId' | 'serviceActor'>): string {
  if (a.serviceActor) return `Serviço: ${a.serviceActor}`;
  if (a.actorId) return `Membro ${shortId(a.actorId)}`;
  return 'Sistema';
}

const DAY = 86_400_000;
const isoDate = (d: Date) => {
  const local = new Date(d.getTime() - d.getTimezoneOffset() * 60_000);
  return local.toISOString().slice(0, 10);
};

/** Intervalo efetivo da exportação: datas locais do filtro ou os últimos 30 dias. */
export function exportRange(from?: string, to?: string, now = new Date()): Pick<AuditFilter, 'from' | 'to'> {
  const end = to ? new Date(new Date(`${to}T00:00:00`).getTime() + DAY) : now;
  const start = from ? new Date(`${from}T00:00:00`) : new Date(end.getTime() - 30 * DAY);
  return { from: start.toISOString(), to: end.toISOString() };
}

/** Campo de filtro com rótulo embutido (texto ou data), confirmado ao sair do campo ou com Enter. */
export function FilterInput({
  label,
  value,
  onCommit,
  type = 'text',
  placeholder,
  max,
}: {
  label: string;
  value: string;
  onCommit: (v: string) => void;
  type?: 'text' | 'date';
  placeholder?: string;
  max?: number;
}) {
  const id = useId();
  const [draft, setDraft] = useState(value);
  const [prev, setPrev] = useState(value);
  if (value !== prev) {
    setPrev(value);
    setDraft(value);
  }
  const commit = () => {
    if (draft.trim() !== value) onCommit(draft.trim());
  };
  return (
    <div className={`lf-fselect lf-finput${value ? ' lf-fselect--active' : ''}`}>
      <label htmlFor={id}>{label}</label>
      <input
        id={id}
        type={type}
        value={draft}
        placeholder={placeholder}
        maxLength={max}
        onChange={(e) => {
          setDraft(e.target.value);
          if (type === 'date') onCommit(e.target.value);
        }}
        onBlur={commit}
        onKeyDown={(e) => {
          if (e.key === 'Enter') commit();
        }}
      />
    </div>
  );
}

function ChangesTable({ entry }: { entry: AuditView }) {
  if (entry.changes.length === 0) return <p className="lf-muted">Sem alterações de campo registradas.</p>;
  return (
    <div className="lf-table-wrap" role="region" aria-label="Alterações registradas" tabIndex={0}>
      <table className="lf-table lf-table--stack">
        <caption className="lf-visually-hidden">Alterações registradas (valores mascarados)</caption>
        <thead>
          <tr>
            <th scope="col">Campo</th>
            <th scope="col">Antes</th>
            <th scope="col">Depois</th>
          </tr>
        </thead>
        <tbody>
          {entry.changes.map((c, i) => (
            <tr key={`${c.field}-${i}`}>
              <td data-label="Campo">
                <code>{c.field}</code>
              </td>
              <td data-label="Antes" className="lf-wrap">
                {c.before ?? '—'}
              </td>
              <td data-label="Depois" className="lf-wrap">
                {c.after ?? '—'}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function AuditDetail({ id, onClose }: { id: Id; onClose: () => void }) {
  const q = useQuery({ queryKey: ['admin', 'audit', 'detail', id], queryFn: () => auditApi.get(id) });
  const e = q.data;
  return (
    <Dialog open onClose={onClose} variant="drawer" title={e ? e.action : 'Registro de auditoria'} description={e ? formatDateTime(e.occurredAt) : undefined}>
      {q.isPending ? (
        <LoadingState />
      ) : q.isError ? (
        <ErrorState error={q.error} onRetry={() => void q.refetch()} />
      ) : e ? (
        <div className="lf-stack">
          <dl className="lf-dl">
            <dt>Resultado</dt>
            <dd>
              <StatusBadge {...lookup(auditOutcome, e.outcome)} />
            </dd>
            <dt>Ator</dt>
            <dd>{actorLabel(e)}</dd>
            <dt>Recurso</dt>
            <dd>
              {resourceTypeLabel(e.resourceType)} {e.resourceId ? <code>{shortId(e.resourceId)}</code> : null}
            </dd>
            <dt>Correlação</dt>
            <dd>{e.correlationId ? <code>{e.correlationId}</code> : '—'}</dd>
            <dt>Requisição</dt>
            <dd>{e.requestId ? <code>{e.requestId}</code> : '—'}</dd>
            <dt>Motivo</dt>
            <dd>{e.reason ?? '—'}</dd>
          </dl>
          <h3>Alterações</h3>
          <p className="lf-hint">Dados pessoais aparecem parcialmente e segredos nunca são exibidos.</p>
          <ChangesTable entry={e} />
        </div>
      ) : null}
    </Dialog>
  );
}

const FILTERS = ['from', 'to', 'branchId', 'entity', 'action', 'correlationId'] as const;

/** TL-24-01 · Trilha de auditoria (`/admin/administracao/auditoria`). */
export function AuditTrailPage() {
  const perms = usePermissions();
  const auth = useAuth();
  const branches = auth.context?.branches ?? [];
  const list = useListParams(FILTERS, { sort: '-occurredAt' });
  const [sp, setSp] = useSearchParams();
  const openId = sp.get('detalhe');
  const [exported, setExported] = useState<JobRef>();
  const f = list.filters;
  const query = useQuery({
    queryKey: ['admin', 'audit', list.page, list.pageSize, list.sort, list.q, f],
    queryFn: ({ signal }) =>
      auditApi.list(
        {
          page: list.page,
          pageSize: list.pageSize,
          sort: list.sort,
          q: list.q,
          from: f.from,
          to: f.to,
          branchId: f.branchId,
          entity: f.entity,
          action: f.action,
          correlationId: f.correlationId,
        },
        signal,
      ),
    placeholderData: keepPreviousData,
  });
  const exportJob = useMutation({
    mutationFn: () =>
      auditApi.export({
        ...exportRange(f.from, f.to),
        branchId: f.branchId,
        entity: f.entity,
        action: f.action,
        correlationId: f.correlationId,
      }),
    onSuccess: (job) => setExported(job),
  });
  const open = (id: Id | null) =>
    setSp((prev) => {
      const n = new URLSearchParams(prev);
      if (id) n.set('detalhe', id);
      else n.delete('detalhe');
      return n;
    });

  const columns: Column<AuditView>[] = [
    { key: 'when', header: 'Horário', sortKey: 'occurredAt', render: (a) => formatDateTime(a.occurredAt) },
    { key: 'type', header: 'Tipo', sortKey: 'resourceType', render: (a) => resourceTypeLabel(a.resourceType) },
    { key: 'actor', header: 'Ator', render: (a) => actorLabel(a) },
    { key: 'origin', header: 'Origem', muted: true, render: (a) => (a.serviceActor ? 'Rotina' : a.actorId ? 'Usuário' : 'Sistema') },
    {
      key: 'action',
      header: 'Ação',
      sortKey: 'action',
      wrap: true,
      render: (a) => (
        <button type="button" className="lf-btn lf-btn--ghost lf-btn--sm" style={{ padding: 0, minHeight: 24 }} onClick={() => open(a.id)}>
          {a.action}
          <span className="lf-visually-hidden"> — ver detalhe</span>
        </button>
      ),
    },
    { key: 'target', header: 'Alvo', render: (a) => (a.resourceId ? <code>{shortId(a.resourceId)}</code> : '—') },
    { key: 'outcome', header: 'Resultado', sortKey: 'outcome', render: (a) => <StatusBadge {...lookup(auditOutcome, a.outcome)} /> },
  ];

  return (
    <div className="lf-page">
      <PageHeader
        title="Trilha de auditoria"
        crumbs={[{ label: 'Administração' }, { label: 'Auditoria' }]}
        description="Quem fez o quê, quando e com qual resultado. Valores sensíveis aparecem mascarados."
        count={query.data?.total}
        actions={
          perms.has('auditoria.export') ? (
            <Button variant="primary" onClick={() => exportJob.mutate()} loading={exportJob.isPending}>
              <Icon name="download" />
              Exportar
            </Button>
          ) : null
        }
      />
      {exported ? (
        <Alert tone="success" role="status" title="Exportação solicitada.">
          O arquivo será gerado em segundo plano. Acompanhe e baixe em <Link to={`/admin/processamentos?detalhe=${exported.id}`}>Processamentos</Link>.
        </Alert>
      ) : null}
      <MutationError error={exportJob.error} />
      <ListBody
        filters={
          <>
            <FilterInput label="De" type="date" value={f.from ?? ''} onCommit={(v) => list.update({ from: v })} />
            <FilterInput label="Até" type="date" value={f.to ?? ''} onCommit={(v) => list.update({ to: v })} />
            {branches.length > 1 ? (
              <FilterSelect
                label="Filial"
                value={f.branchId ?? ''}
                onChange={(e) => list.update({ branchId: e.target.value })}
                placeholder="Todas"
                options={branches.map((b) => ({ value: b.id, label: b.name }))}
              />
            ) : null}
            <FilterSelect
              label="Recurso"
              value={f.entity ?? ''}
              onChange={(e) => list.update({ entity: e.target.value })}
              placeholder="Todos"
              options={Object.entries(resourceTypes).map(([value, label]) => ({ value, label }))}
            />
            <FilterInput label="Ação" value={f.action ?? ''} max={100} placeholder="ex.: acesso.perfil" onCommit={(v) => list.update({ action: v })} />
            <FilterInput label="Correlação" value={f.correlationId ?? ''} max={100} onCommit={(v) => list.update({ correlationId: v })} />
          </>
        }
        activeFilters={Object.keys(f).length}
        query={query}
        table={{ caption: 'Trilha de auditoria', columns, rowKey: (a) => a.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum registro no período."
        emptyText="Sem filtro de datas, a trilha mostra os últimos 30 dias."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      {openId ? <AuditDetail key={openId} id={openId} onClose={() => open(null)} /> : null}
    </div>
  );
}

/** Data local (AAAA-MM-DD) de hoje, usada por formulários de privacidade. */
export const todayIso = () => isoDate(new Date());
