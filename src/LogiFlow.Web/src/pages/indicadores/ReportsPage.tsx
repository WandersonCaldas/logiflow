import { useMemo } from 'react';
import { keepPreviousData, useMutation, useQuery } from '@tanstack/react-query';
import { reportsApi, type ReportFilter, type ReportRow } from '../../api/indicadores';
import { jobsApi } from '../../api/endpoints';
import type { JobView } from '../../api/types';
import { usePermissions } from '../../auth/session';
import { Button } from '../../components/Button';
import type { Column } from '../../components/DataTable';
import { Alert, StatusBadge } from '../../components/feedback';
import { Icon } from '../../components/Icon';
import { FilterSelect, ListBody, PageHeader } from '../../components/Page';
import { formatCount, formatDateTime } from '../../lib/format';
import { jobStatus } from '../../lib/labels';
import { useListParams } from '../../lib/listParams';
import { MutationError } from '../shared/common';
import { useServiceOptions } from '../operacao/shared';
import { branchLabel, branchOptions, useBranches } from '../admin/cadastros/shared';
import { clientLabel, useClientOptions } from '../admin/operacao/common';
import { apiPeriod, defaultPeriod, ExportActions, formatCell, PeriodFields, REPORT_TYPES, reportType, type ReportTypeDef } from './shared';

const FILTERS = ['type', 'from', 'to', 'branchId', 'clientId', 'serviceId', 'status', 'courierId', 'dateBasis', 'kind'] as const;
const EXPORT_KIND = 'indicadores.exportacao';

/**
 * TL-20-05 (admin) e TL-20-06 (cliente): relatórios do catálogo v1 com recorte por data local, filtros da família do
 * tipo, colunas na ordem da exportação e exportação CSV/XLSX pelo M23. O cliente só vê tipos e colunas do portal.
 */
export function ReportsPage({ portal }: { portal: 'admin' | 'client' }) {
  const perms = usePermissions();
  const admin = portal === 'admin';
  const seg = admin ? 'admin' : 'cliente';
  const types = REPORT_TYPES.filter((t) => (admin ? perms.has(t.admin) : t.client !== undefined && perms.has(t.client)));
  const list = useListParams(FILTERS);
  const t: ReportTypeDef | undefined = reportType(list.filters.type) ?? types[0];
  const allowed = (f: string) => Boolean(t?.filters.includes(f)) && (admin || !['branchId', 'clientId', 'courierId'].includes(f));
  const def = defaultPeriod();
  const from = list.filters.from ?? def.from;
  const to = list.filters.to ?? def.to;
  const snapshot = t?.key === 'custody';
  const filters: ReportFilter = useMemo(() => {
    const f: ReportFilter = snapshot ? {} : apiPeriod(from, to);
    for (const k of ['branchId', 'clientId', 'serviceId', 'status', 'courierId', 'dateBasis', 'kind'] as const) {
      const v = list.filters[k];
      if (v && allowed(k)) f[k] = v;
    }
    return f;
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [list.filters, from, to, t?.key]);
  const valid = snapshot || !from || !to || from <= to;
  const typeOk = Boolean(t) && types.some((x) => x.key === t?.key);
  const query = useQuery({
    queryKey: [seg, 'reports', t?.key, list.page, list.pageSize, list.sort, filters],
    queryFn: ({ signal }) => reportsApi.list(seg, t?.key ?? 'pickups', { page: list.page, pageSize: list.pageSize, sort: list.sort, ...filters }, signal),
    placeholderData: keepPreviousData,
    enabled: typeOk && valid,
    retry: false,
  });
  const branches = useBranches();
  const clients = useClientOptions();
  const services = useServiceOptions(admin ? 'admin' : 'client');
  const canExport = perms.has(admin ? 'indicadores.export' : 'indicadores.export-client');

  if (!t || !typeOk) {
    return (
      <div className="lf-page">
        <PageHeader title="Relatórios" crumbs={[{ label: admin ? 'Indicadores' : 'Acompanhamento' }, { label: 'Relatórios' }]} />
        <Alert tone="info">Nenhum relatório disponível para o seu perfil neste contexto.</Alert>
      </div>
    );
  }

  const labelId = (key: string, id: string) => (key === 'branchId' ? branchLabel(branches.data, id) : key === 'clientId' ? clientLabel(clients.data, id) : <span className="lf-code">{id.slice(0, 8)}</span>);
  const columns: Column<ReportRow>[] = t.columns
    .filter((col) => admin || !col.internal)
    .map((col) => ({
      key: col.key,
      header: col.header,
      align: col.kind === 'int' || col.kind === 'money' ? 'right' : undefined,
      wrap: col.kind === 'text',
      muted: col.kind === 'timestamp',
      sortKey: col.key === t.cut || col.key === 'ref' || (snapshot && col.key === 'lastMovedAt') ? col.key : undefined,
      render: (r: ReportRow) => formatCell(col, r, t, labelId),
    }));
  const statusOptions = Object.entries(t.statuses).map(([value, label]) => ({ value, label }));
  const activeFilters = FILTERS.filter((k) => k !== 'type' && list.filters[k]).length;

  return (
    <div className="lf-page">
      <PageHeader
        title="Relatórios"
        crumbs={[{ label: admin ? 'Indicadores' : 'Acompanhamento' }, { label: 'Relatórios' }, { label: t.label }]}
        count={query.data?.total}
        description={`${t.description} ${snapshot ? 'Retrato do momento atual.' : 'Período em datas locais da filial (início e fim inclusivos).'}`}
        actions={canExport ? <ExportActions portal={seg} type={t.key} filters={filters} disabled={!valid || query.isError} /> : undefined}
      />
      <nav aria-label="Tipos de relatório">
        <ul className="lf-report-types">
          {types.map((x) => (
            <li key={x.key}>
              <Button size="sm" variant={x.key === t.key ? 'primary' : 'secondary'} aria-current={x.key === t.key ? 'page' : undefined} onClick={() => list.update({ type: x.key, status: undefined, sort: undefined, dateBasis: undefined, kind: undefined })}>
                {x.label}
              </Button>
            </li>
          ))}
        </ul>
      </nav>
      <ListBody
        query={query}
        filters={
          <>
            {snapshot ? null : <PeriodFields from={from} to={to} onChange={(p) => list.update({ from: p.from, to: p.to })} />}
            <FilterSelect label="Situação" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={statusOptions} />
            {allowed('branchId') && perms.has('organizacao.read-branches') ? (
              <FilterSelect label="Filial" value={list.filters.branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={branchOptions(branches.data, list.filters.branchId ? [list.filters.branchId] : [])} />
            ) : null}
            {allowed('clientId') && perms.has('clientes.read') ? (
              <FilterSelect label="Cliente" value={list.filters.clientId ?? ''} onChange={(e) => list.update({ clientId: e.target.value })} placeholder="Todos" options={(clients.data ?? []).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))} />
            ) : null}
            {allowed('serviceId') ? (
              <FilterSelect label="Serviço" value={list.filters.serviceId ?? ''} onChange={(e) => list.update({ serviceId: e.target.value })} placeholder="Todos" options={(services.data ?? []).map((s) => ({ value: s.id, label: `${s.code} · ${s.name}` }))} />
            ) : null}
            {allowed('dateBasis') ? (
              <FilterSelect label="Data de corte" value={list.filters.dateBasis ?? ''} onChange={(e) => list.update({ dateBasis: e.target.value })} placeholder="Início do prazo" options={[{ value: 'completed', label: 'Conclusão' }]} />
            ) : null}
            {allowed('kind') ? (
              <FilterSelect label="Tipo" value={list.filters.kind ?? ''} onChange={(e) => list.update({ kind: e.target.value })} placeholder="Coletas e entregas" options={[{ value: 'pickup', label: 'Coletas' }, { value: 'delivery', label: 'Entregas' }]} />
            ) : null}
          </>
        }
        activeFilters={activeFilters}
        table={{ caption: `Relatório de ${t.label.toLowerCase()}`, columns, rowKey: (r) => `${r.type}-${r.id}`, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle={snapshot ? 'Nenhum volume sob custódia.' : 'Sem registros no período.'}
        emptyText={snapshot ? undefined : 'Amplie o período ou ajuste os filtros.'}
        filtered={activeFilters > 0}
        onClearFilters={() => list.update({ from: undefined, to: undefined, branchId: undefined, clientId: undefined, serviceId: undefined, status: undefined, courierId: undefined, dateBasis: undefined, kind: undefined })}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      {!admin && perms.has('notificacoes.read-client-jobs') ? <ExportHistory /> : null}
    </div>
  );
}

/** Histórico das exportações do cliente (M23): situação, validade e download do arquivo. */
function ExportHistory() {
  const perms = usePermissions();
  const q = useQuery({
    queryKey: ['jobs', 'cliente', 'exports'],
    queryFn: ({ signal }) => jobsApi.list('cliente', { kind: EXPORT_KIND, pageSize: 25, sort: '-createdAt' }, signal),
    refetchInterval: (query) => (query.state.data?.items.some((j) => j.status === 'queued' || j.status === 'running') ? 5_000 : false),
  });
  const items = q.data?.items ?? [];
  return (
    <section className="lf-panel" aria-labelledby="exportacoes">
      <div className="lf-panel-header">
        <h2 id="exportacoes">
          <span className="lf-panel-icon lf-panel-icon--info" aria-hidden="true">
            <Icon name="download" />
          </span>
          Minhas exportações
          {items.length > 0 ? <span className="lf-panel-count">{formatCount(items.length)}</span> : null}
        </h2>
        <span className="lf-hint">Arquivos ficam disponíveis por 7 dias</span>
      </div>
      {q.isError ? (
        <MutationError error={q.error} />
      ) : items.length === 0 ? (
        <p className="lf-queue-empty lf-muted">{q.isPending ? 'Carregando…' : 'Nenhuma exportação solicitada ainda.'}</p>
      ) : (
        <ul className="lf-recent-list">
          {items.map((j) => (
            <ExportItem key={j.id} job={j} canDownload={perms.has('notificacoes.download-client-jobs')} />
          ))}
        </ul>
      )}
    </section>
  );
}

function ExportItem({ job, canDownload }: { job: JobView; canDownload: boolean }) {
  const dl = useMutation({ mutationFn: () => jobsApi.downloadResult('cliente', job.id) });
  return (
    <li>
      <span className="lf-row">
        <StatusBadge {...jobStatus[job.status]} />
        <span>{`Solicitada em ${formatDateTime(job.createdAt)}`}</span>
        {job.expiresAt ? <span className="lf-hint">{`· expira em ${formatDateTime(job.expiresAt)}`}</span> : null}
        {canDownload && job.resultAvailable ? (
          <Button size="sm" variant="secondary" onClick={() => dl.mutate()} loading={dl.isPending}>
            Baixar<span className="lf-visually-hidden"> exportação de {formatDateTime(job.createdAt)}</span>
          </Button>
        ) : null}
      </span>
      {dl.isError ? <MutationError error={dl.error} /> : null}
    </li>
  );
}
