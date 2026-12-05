import { useState } from 'react';
import { useSearchParams } from 'react-router';
import { keepPreviousData, useMutation, useQuery } from '@tanstack/react-query';
import { jobsApi, type PortalSegment } from '../../api/endpoints';
import type { Id, JobItem, JobView, Portal } from '../../api/types';
import { usePermissions } from '../../auth/session';
import { Button } from '../../components/Button';
import { DataTable, Pagination, type Column } from '../../components/DataTable';
import { Dialog } from '../../components/Dialog';
import { EmptyState, ErrorState, LoadingState, Progress, StatusBadge } from '../../components/feedback';
import { FilterSelect, ListBody, PageHeader } from '../../components/Page';
import { formatDateTime } from '../../lib/format';
import { jobItemStatus, jobKindLabel, jobStatus, lookup } from '../../lib/labels';
import { useListParams } from '../../lib/listParams';
import { MutationError } from './common';

const seg = (p: Portal): PortalSegment => (p === 'admin' ? 'admin' : 'cliente');
const FINAL = new Set(['completed', 'partial', 'failed', 'canceled', 'expired']);

function DownloadButton({ portal, job, size = 'sm' }: { portal: Portal; job: JobView; size?: 'sm' | 'md' }) {
  const perms = usePermissions();
  const can = perms.has(portal === 'admin' ? 'notificacoes.download-jobs' : 'notificacoes.download-client-jobs');
  const dl = useMutation({ mutationFn: () => jobsApi.downloadResult(seg(portal), job.id) });
  if (!can || !job.resultAvailable) return null;
  return (
    <span className="lf-stack-sm" style={{ gap: 2 }}>
      <Button size={size} variant="secondary" onClick={() => dl.mutate()} loading={dl.isPending}>
        Baixar resultado<span className="lf-visually-hidden"> de {jobKindLabel(job.kind)}</span>
      </Button>
      {dl.isError ? <MutationError error={dl.error} /> : null}
    </span>
  );
}

function JobPanel({ portal, id, onClose }: { portal: Portal; id: Id; onClose: () => void }) {
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(25);
  const q = useQuery({
    queryKey: ['jobs', seg(portal), id, page, pageSize],
    queryFn: () => jobsApi.get(seg(portal), id, { page, pageSize }),
    placeholderData: keepPreviousData,
    refetchInterval: (query) => (query.state.data && !FINAL.has(query.state.data.status) ? 5_000 : false),
  });
  const job = q.data;
  const columns: Column<JobItem>[] = [
    { key: 'item', header: portal === 'admin' ? 'Item' : 'Linha', render: (i) => <code>{i.itemKey}</code> },
    { key: 'status', header: 'Situação', render: (i) => <StatusBadge {...lookup(jobItemStatus, i.status)} /> },
    {
      key: 'code',
      header: portal === 'admin' ? 'Código' : 'Observação',
      render: (i) => (i.code ? portal === 'admin' ? <code>{i.code}</code> : 'Revise a linha na origem.' : '—'),
    },
  ];
  return (
    <Dialog open onClose={onClose} variant="drawer" title={job ? jobKindLabel(job.kind) : 'Processamento'} description={job ? `Iniciado em ${formatDateTime(job.createdAt)}` : undefined}>
      {q.isPending ? (
        <LoadingState />
      ) : q.isError ? (
        <ErrorState error={q.error} onRetry={() => void q.refetch()} />
      ) : job ? (
        <div className="lf-stack">
          <dl className="lf-dl">
            <dt>Situação</dt>
            <dd>
              <StatusBadge {...jobStatus[job.status]} />
            </dd>
            <dt>Progresso</dt>
            <dd>
              <Progress value={job.progress} max={job.total} label="Progresso do processamento" />
            </dd>
            <dt>Resultado</dt>
            <dd>{job.status === 'expired' ? 'Expirado' : job.resultAvailable ? `Disponível${job.expiresAt ? ` até ${formatDateTime(job.expiresAt)}` : ''}` : 'Indisponível'}</dd>
          </dl>
          <DownloadButton portal={portal} job={job} size="md" />
          <h3>Itens</h3>
          {job.items.items.length === 0 ? (
            <EmptyState title="Nenhum item registrado." />
          ) : (
            <>
              <DataTable caption="Itens do processamento" columns={columns} rows={job.items.items} rowKey={(i) => i.itemKey} />
              <Pagination
                page={page}
                pageSize={pageSize}
                total={job.items.total}
                onChange={(c) => {
                  if (c.pageSize) setPageSize(c.pageSize);
                  setPage(c.page ?? 1);
                }}
              />
            </>
          )}
        </div>
      ) : null}
    </Dialog>
  );
}

/** TL-23-03/04 · Processamentos (`/admin/processamentos`, `/cliente/processamentos`). */
export function JobsPage({ portal }: { portal: Portal }) {
  const list = useListParams(['status', 'kind']);
  const [sp, setSp] = useSearchParams();
  const openId = sp.get('detalhe');
  const query = useQuery({
    queryKey: ['jobs', seg(portal), 'list', list.page, list.pageSize, list.sort, list.filters],
    queryFn: ({ signal }) => jobsApi.list(seg(portal), { page: list.page, pageSize: list.pageSize, sort: list.sort, ...list.filters }, signal),
    placeholderData: keepPreviousData,
    refetchInterval: (q) => (q.state.data?.items.some((j) => !FINAL.has(j.status)) ? 10_000 : false),
  });
  const open = (id: Id | null) =>
    setSp((prev) => {
      const n = new URLSearchParams(prev);
      if (id) n.set('detalhe', id);
      else n.delete('detalhe');
      return n;
    });

  const columns: Column<JobView>[] = [
    {
      key: 'kind',
      header: 'Tipo',
      render: (j) => (
        <button type="button" className="lf-btn lf-btn--ghost lf-btn--sm" style={{ padding: 0, minHeight: 24 }} onClick={() => open(j.id)}>
          {jobKindLabel(j.kind)}
        </button>
      ),
    },
    { key: 'progress', header: portal === 'admin' ? 'Progresso' : 'Linhas processadas', render: (j) => <Progress value={j.progress} max={j.total} label={`Progresso de ${jobKindLabel(j.kind)}`} /> },
    { key: 'status', header: 'Situação', render: (j) => <StatusBadge {...jobStatus[j.status]} /> },
    { key: 'date', header: 'Data', sortKey: 'createdAt', render: (j) => formatDateTime(j.createdAt) },
    {
      key: 'result',
      header: 'Resultado',
      render: (j) =>
        j.status === 'expired' ? (
          <span className="lf-muted">Expirado</span>
        ) : j.resultAvailable ? (
          <span className="lf-stack-sm" style={{ gap: 2 }}>
            <DownloadButton portal={portal} job={j} />
            {j.expiresAt ? <span className="lf-hint">Até {formatDateTime(j.expiresAt)}</span> : null}
          </span>
        ) : (
          <span className="lf-muted">—</span>
        ),
    },
  ];

  return (
    <div className="lf-page">
      <PageHeader
        title={portal === 'admin' ? 'Processamentos' : 'Meus processamentos'}
        description="Importações, relatórios, documentos e demais tarefas em segundo plano."
        count={query.data?.total}
      />
      <ListBody
        filters={
          <FilterSelect
            label="Situação"
            value={list.filters.status ?? ''}
            onChange={(e) => list.update({ status: e.target.value })}
            placeholder="Todas"
            options={Object.entries(jobStatus).map(([value, s]) => ({ value, label: s.label }))}
          />
        }
        activeFilters={Object.keys(list.filters).length}
        query={query}
        table={{ caption: 'Processamentos', columns, rowKey: (j) => j.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum processamento ainda."
        emptyText="Importações, relatórios e lotes iniciados por você aparecem aqui com progresso e resultado."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      {openId ? <JobPanel key={openId} portal={portal} id={openId} onClose={() => open(null)} /> : null}
    </div>
  );
}
