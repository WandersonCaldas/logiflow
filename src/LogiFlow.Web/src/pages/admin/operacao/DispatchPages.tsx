import { useEffect, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { dispatchesApi, type DispatchDetail, type DispatchItemView, type DispatchView } from '../../../api/custodia';
import { manifestsApi, type ManifestView } from '../../../api/roteirizacao';
import type { JobRef } from '../../../api/types';
import { usePermissions } from '../../../auth/session';
import { Button } from '../../../components/Button';
import { DataTable, type Column } from '../../../components/DataTable';
import { ConfirmDialog } from '../../../components/Dialog';
import { Alert, ErrorState, LoadingState, StatusBadge } from '../../../components/feedback';
import { Checkbox, ErrorSummary, TextField } from '../../../components/form';
import { FilterSelect, ListBody, PageHeader } from '../../../components/Page';
import { Icon } from '../../../components/Icon';
import { useToast } from '../../../components/toast';
import { formatDateTime } from '../../../lib/format';
import { useListParams } from '../../../lib/listParams';
import { useFormErrors } from '../../../lib/useFormErrors';
import { uuidv4 } from '../../../lib/uuid';
import { MutationError } from '../../shared/common';
import { branchLabel, fromLocalInput, toLocalInput, useBranches } from '../cadastros/shared';
import { ActionDialog, useFleetOptions } from './common';
import { courierLabel, depotLabel, FilterDate, formatDay, vehicleLabel } from './routingShared';
import { DiscrepancyList, dispatchStatus, dispatchStatusOptions, ScanCollector, splitReads, useJob, useScopeDepots, type ScanRead } from './custodiaShared';

const KEY = ['admin', 'dispatches'] as const;

// ================================================================================================ TL-13-01

/** TL-13-01 · Fila de expedição (`/admin/operacao/expedicao`): romaneios fechados aguardando saída e expedições. */
export function DispatchQueuePage() {
  const perms = usePermissions();
  const navigate = useNavigate();
  const qc = useQueryClient();
  const toast = useToast();
  const branches = useBranches();
  const depots = useScopeDepots();
  const list = useListParams(['branchId', 'depotId', 'status', 'from', 'to'], { sort: '-createdAt' });
  const f = list.filters;
  const { couriers, vehicles } = useFleetOptions(f.branchId, !!f.branchId);
  const [selected, setSelected] = useState<ManifestView[]>([]);
  const [job, setJob] = useState<JobRef>();
  const watch = useJob(job);
  const query = useQuery({
    queryKey: [...KEY, list.page, list.pageSize, list.sort, f],
    queryFn: ({ signal }) => dispatchesApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, branchId: f.branchId, depotId: f.depotId, status: f.status, from: f.from, to: f.to }, signal),
    placeholderData: keepPreviousData,
  });
  const canSeeManifests = perms.has('romaneios.read');
  const waiting = useQuery({
    queryKey: [...KEY, 'waiting', f.branchId],
    queryFn: ({ signal }) => manifestsApi.list({ status: 'closed', branchId: f.branchId, pageSize: 50, sort: 'date' }, signal),
    enabled: canSeeManifests,
  });
  const active = useQuery({
    queryKey: [...KEY, 'active'],
    queryFn: ({ signal }) => dispatchesApi.list({ pageSize: 100, sort: '-createdAt' }, signal),
    select: (p) => new Map(p.items.filter((d) => d.status !== 'canceled').map((d) => [d.manifestId, d])),
  });
  const open = useMutation({
    mutationFn: (m: ManifestView) => dispatchesApi.open({ manifestId: m.id }),
    onSuccess: (d) => {
      void qc.invalidateQueries({ queryKey: KEY });
      navigate(`/admin/operacao/expedicao/${d.id}`);
    },
  });
  const batch = useMutation({
    mutationFn: () => dispatchesApi.batch(selected.map((m) => ({ itemKey: uuidv4(), id: m.id, version: m.version, action: 'abrir', payload: {} }))),
    onSuccess: (j) => {
      setJob(j);
      setSelected([]);
      toast.success('Abertura em lote em processamento.');
    },
  });
  const canOpen = perms.has('expedicao.open');
  const canBatch = perms.has('expedicao.batch');
  const jobDone = !!watch.data && !['queued', 'running'].includes(watch.data.status);
  useEffect(() => {
    if (jobDone) void qc.invalidateQueries({ queryKey: KEY });
  }, [jobDone, qc]);
  const manifestColumns: Column<ManifestView>[] = [
    ...(canBatch
      ? [
          {
            key: 'select',
            header: 'Selecionar',
            hideHeader: true,
            render: (m: ManifestView) =>
              active.data?.has(m.id) ? null : (
                <Checkbox
                  label={<span className="lf-visually-hidden">Selecionar {m.number} para abrir a expedição</span>}
                  checked={selected.some((x) => x.id === m.id)}
                  onChange={(e) => setSelected(e.target.checked ? [...selected, m] : selected.filter((x) => x.id !== m.id))}
                />
              ),
          } satisfies Column<ManifestView>,
        ]
      : []),
    { key: 'number', header: 'Romaneio', wrap: true, render: (m) => <Link to={`/admin/operacao/romaneios/${m.id}`}>{m.number}</Link> },
    { key: 'date', header: 'Data', render: (m) => formatDay(m.date) },
    { key: 'branch', header: 'Filial', wrap: true, render: (m) => branchLabel(branches.data, m.branchId) },
    { key: 'courier', header: 'Entregador', wrap: true, render: (m) => courierLabel(couriers.data, m.courierId) },
    { key: 'vehicle', header: 'Veículo', wrap: true, render: (m) => vehicleLabel(vehicles.data, m.vehicleId) },
    { key: 'volumes', header: 'Volumes', align: 'right', render: (m) => m.volumeCount },
    {
      key: 'actions',
      header: 'Ações',
      hideHeader: true,
      actions: true,
      render: (m) => {
        const d = active.data?.get(m.id);
        if (d) return <Link to={`/admin/operacao/expedicao/${d.id}`}>Continuar conferência</Link>;
        return canOpen ? (
          <Button size="sm" variant="secondary" onClick={() => open.mutate(m)} loading={open.isPending && open.variables?.id === m.id} aria-label={`Abrir expedição do ${m.number}`}>
            Abrir expedição
          </Button>
        ) : null;
      },
    },
  ];
  const columns: Column<DispatchView>[] = [
    { key: 'manifestNumber', header: 'Romaneio', sortKey: 'manifestNumber', wrap: true, render: (d) => <Link to={`/admin/operacao/expedicao/${d.id}`}>{d.manifestNumber}</Link> },
    { key: 'revision', header: 'Revisão', align: 'right', render: (d) => d.manifestRevision },
    { key: 'depot', header: 'Depósito', wrap: true, render: (d) => depotLabel(depots.data, d.depotId) },
    { key: 'vehicle', header: 'Veículo', wrap: true, render: (d) => vehicleLabel(vehicles.data, d.vehicleId) },
    { key: 'courier', header: 'Entregador', wrap: true, render: (d) => courierLabel(couriers.data, d.courierId) },
    { key: 'count', header: 'Lidos · esperados', align: 'right', render: (d) => `${d.checked} · ${d.expected}` },
    { key: 'status', header: 'Situação', sortKey: 'status', render: (d) => <StatusBadge {...dispatchStatus[d.status]} /> },
    { key: 'releasedAt', header: 'Saída', sortKey: 'releasedAt', muted: true, render: (d) => formatDateTime(d.releasedAt) },
  ];
  const rows = (waiting.data?.items ?? []).filter((m) => !f.branchId || m.branchId === f.branchId);
  return (
    <div className="lf-page">
      <PageHeader
        title="Fila de expedição"
        crumbs={[{ label: 'Operação' }, { label: 'Expedição' }]}
        count={query.data?.total}
        description="Romaneio fechado autoriza a conferência de saída; a liberação passa a posse dos volumes ao entregador."
        actions={
          canBatch ? (
            <Button variant="primary" disabled={selected.length === 0} onClick={() => batch.mutate()} loading={batch.isPending}>
              Abrir selecionadas{selected.length > 0 ? ` (${selected.length})` : ''}
            </Button>
          ) : null
        }
      />
      {open.error ? <MutationError error={open.error} /> : null}
      {batch.error ? <MutationError error={batch.error} /> : null}
      {job ? (
        <div role="status" aria-live="polite">
          {!jobDone ? (
            <Alert tone="info">Abrindo as expedições selecionadas…</Alert>
          ) : (
            <Alert tone={watch.data?.status === 'completed' ? 'success' : 'warning'} title={watch.data?.status === 'completed' ? 'Expedições abertas.' : 'Abertura concluída com pendências.'}>
              <Link to={`/admin/processamentos/${job.id}`}>Ver o resultado de cada romaneio</Link>
            </Alert>
          )}
        </div>
      ) : null}
      {canSeeManifests ? (
        <section className="lf-panel" aria-labelledby="fila-romaneios">
          <div className="lf-panel-header">
            <h2 id="fila-romaneios">Romaneios fechados aguardando saída</h2>
          </div>
          <div className="lf-panel-body">
            {waiting.isPending ? (
              <LoadingState rows={3} />
            ) : waiting.isError ? (
              <ErrorState error={waiting.error} onRetry={() => void waiting.refetch()} />
            ) : rows.length === 0 ? (
              <p className="lf-hint">Nenhum romaneio fechado aguardando expedição.</p>
            ) : (
              <DataTable caption="Romaneios fechados" rowKey={(m) => m.id} rows={rows} columns={manifestColumns} />
            )}
          </div>
        </section>
      ) : null}
      <ListBody
        query={query}
        filters={
          <>
            <FilterSelect label="Filial" value={f.branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={(branches.data ?? []).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} />
            <FilterSelect label="Depósito" value={f.depotId ?? ''} onChange={(e) => list.update({ depotId: e.target.value })} placeholder="Todos" options={(depots.data ?? []).map((d) => ({ value: d.id, label: `${d.code} · ${d.name}` }))} />
            <FilterSelect label="Situação" value={f.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={dispatchStatusOptions} />
            <FilterDate label="De" value={f.from ?? ''} onChange={(v) => list.update({ from: v })} />
            <FilterDate label="Até" value={f.to ?? ''} onChange={(v) => list.update({ to: v })} />
          </>
        }
        activeFilters={Object.keys(f).length}
        table={{ caption: 'Expedições', columns, rowKey: (d) => d.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhuma expedição."
        emptyText="Abra a expedição a partir de um romaneio fechado."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(ch) => list.update(ch, false)}
      />
    </div>
  );
}

// ================================================================================================ TL-13-02

const itemStatus: Record<DispatchItemView['status'], { label: string; tone: 'success' | 'neutral' | 'danger' | 'warning' }> = {
  pending: { label: 'Pendente', tone: 'neutral' },
  checked: { label: 'Conferido', tone: 'success' },
  damaged: { label: 'Avariado', tone: 'danger' },
  ineligible: { label: 'Inelegível', tone: 'warning' },
};

/** TL-13-02 · Conferência de expedição (`/admin/operacao/expedicao/:id`): leitura, divergências, liberação. */
export function DispatchDetailPage() {
  const { id = '' } = useParams();
  const perms = usePermissions();
  const qc = useQueryClient();
  const toast = useToast();
  const depots = useScopeDepots();
  const [reads, setReads] = useState<ScanRead[]>([]);
  const [action, setAction] = useState<'release' | 'cancel'>();
  const query = useQuery({ queryKey: [...KEY, 'detail', id], queryFn: ({ signal }) => dispatchesApi.get(id, signal) });
  const d = query.data;
  const { couriers, vehicles } = useFleetOptions(d?.branchId, !!d);
  const set = (next: DispatchDetail) => {
    qc.setQueryData([...KEY, 'detail', id], next);
    void qc.invalidateQueries({ queryKey: KEY });
  };
  const check = useMutation({
    mutationFn: (x: DispatchDetail) => dispatchesApi.check(x.id, x.version, splitReads(reads)),
    onSuccess: (next) => {
      set(next);
      setReads([]);
      if (next.status === 'checked') toast.success('Conferência exata: a expedição pode ser liberada.');
    },
  });
  const cancel = useMutation({
    mutationFn: ({ x, reason }: { x: DispatchDetail; reason: string }) => dispatchesApi.cancel(x.id, x.version, reason),
    onSuccess: () => {
      setAction(undefined);
      void qc.invalidateQueries({ queryKey: KEY });
      toast.success('Expedição cancelada; a posse dos volumes não mudou.');
    },
  });
  if (query.isPending) return <LoadingState rows={6} />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  const x = query.data;
  const editable = x.status === 'open' || x.status === 'checked';
  const can = {
    check: perms.has('expedicao.check') && editable,
    release: perms.has('expedicao.release') && x.status === 'checked',
    cancel: perms.has('expedicao.cancel') && editable,
  };
  const reload = () => void query.refetch();
  return (
    <div className="lf-page">
      <PageHeader
        title={`Expedição ${x.manifestNumber}`}
        crumbs={[{ label: 'Operação' }, { label: 'Expedição', to: '/admin/operacao/expedicao' }, { label: x.manifestNumber }]}
        description={
          <span className="lf-row">
            <StatusBadge {...dispatchStatus[x.status]} />
            <span>
              Revisão {x.manifestRevision} · {depotLabel(depots.data, x.depotId)} · {x.checked} de {x.expected} conferido(s)
            </span>
          </span>
        }
      />
      {x.status === 'canceled' && x.reason ? <Alert tone="info" title="Expedição cancelada">{x.reason}</Alert> : null}
      {x.status === 'released' ? <Alert tone="success" title="Expedição liberada">Saída em {formatDateTime(x.releasedAt)}: os volumes estão com o entregador.</Alert> : null}
      <div className="lf-detail">
        <div className="lf-detail-main">
          {can.check ? (
            <section className="lf-panel" aria-labelledby="expedicao-leitura">
              <div className="lf-panel-body lf-stack">
                <h2 id="expedicao-leitura" className="lf-section-title">
                  Leitura da carga
                </h2>
                <p className="lf-hint">Leia todos os volumes que vão no veículo. Uma nova conferência substitui a anterior.</p>
                <ScanCollector reads={reads} onChange={setReads} expected={x.items.map((i) => i.code)} disabled={check.isPending} />
                {check.error ? <MutationError error={check.error} onReload={reload} /> : null}
                <div>
                  <Button variant="primary" onClick={() => check.mutate(x)} loading={check.isPending} disabled={reads.length === 0}>
                    Conferir leituras
                  </Button>
                </div>
              </div>
            </section>
          ) : null}
          {x.discrepancies.length > 0 ? (
            <Alert tone="warning" title="Divergências da última conferência">
              <DiscrepancyList items={x.discrepancies} />
            </Alert>
          ) : null}
          <section className="lf-panel" aria-labelledby="expedicao-volumes">
            <div className="lf-panel-header">
              <h2 id="expedicao-volumes">Volumes esperados</h2>
            </div>
            <div className="lf-panel-body">
              <DataTable
                caption="Volumes esperados na expedição"
                rowKey={(i) => i.volumeId}
                rows={x.items}
                columns={[
                  { key: 'code', header: 'Volume', render: (i) => <Link className="lf-code" to={`/admin/operacao/custodia/volumes/${i.volumeId}`}>{i.code}</Link> },
                  { key: 'status', header: 'Conferência', render: (i) => <StatusBadge {...itemStatus[i.status]} /> },
                ]}
              />
            </div>
          </section>
        </div>
        <aside className="lf-detail-side" aria-label="Recursos e ações da expedição">
          <section className="lf-panel lf-actions-panel" aria-labelledby="expedicao-acoes">
            <div className="lf-panel-header">
              <h2 id="expedicao-acoes">Ações</h2>
            </div>
            <div className="lf-panel-body">
              {can.release ? (
                <Button variant="primary" onClick={() => setAction('release')}>
                  Liberar saída
                </Button>
              ) : null}
              {x.status === 'open' && perms.has('expedicao.release') ? <p className="lf-hint">A liberação exige conferência exata e volumes elegíveis.</p> : null}
              {can.cancel ? (
                <Button variant="danger" onClick={() => { cancel.reset(); setAction('cancel'); }}>
                  Cancelar abertura
                </Button>
              ) : null}
              {!can.release && !can.cancel && !can.check ? <p className="lf-hint">Nenhuma ação disponível para a situação atual ou para o seu perfil.</p> : null}
              <Link to={`/admin/operacao/romaneios/${x.manifestId}`}>Abrir romaneio</Link>
            </div>
          </section>
          <section className="lf-panel" aria-labelledby="expedicao-recursos">
            <div className="lf-panel-header">
              <h2 id="expedicao-recursos">Recursos</h2>
            </div>
            <div className="lf-panel-body">
              <dl className="lf-dl">
                <div>
                  <dt>Entregador</dt>
                  <dd>{courierLabel(couriers.data, x.courierId)}</dd>
                </div>
                <div>
                  <dt>Veículo</dt>
                  <dd>{vehicleLabel(vehicles.data, x.vehicleId)}</dd>
                </div>
                <div>
                  <dt>Aberta em</dt>
                  <dd>{formatDateTime(x.createdAt)}</dd>
                </div>
              </dl>
            </div>
          </section>
        </aside>
      </div>
      {action === 'release' ? <ReleaseDialog dispatch={x} courier={courierLabel(couriers.data, x.courierId)} onClose={() => setAction(undefined)} onDone={set} /> : null}
      <ConfirmDialog
        open={action === 'cancel'}
        onCancel={() => setAction(undefined)}
        onConfirm={(reason) => cancel.mutate({ x, reason })}
        title="Cancelar abertura"
        confirmLabel="Cancelar abertura"
        danger
        requireReason
        busy={cancel.isPending}
        error={cancel.error ? <MutationError error={cancel.error} onReload={reload} /> : undefined}
      >
        <p>A conferência é descartada e os volumes continuam no depósito. O romaneio poderá ser aberto de novo.</p>
      </ConfirmDialog>
    </div>
  );
}

const RELEASE_LABELS = { occurredAt: 'Momento da saída' };

/** EP-13-05 · confirmação mostra total e entregador; posse e ativação do romaneio no mesmo commit. */
function ReleaseDialog({ dispatch, courier, onClose, onDone }: { dispatch: DispatchDetail; courier: string; onClose: () => void; onDone: (d: DispatchDetail) => void }) {
  const toast = useToast();
  const errors = useFormErrors('liberar-expedicao', Object.keys(RELEASE_LABELS));
  const [occurred, setOccurred] = useState(() => toLocalInput(new Date().toISOString()));
  const m = useMutation({
    mutationFn: () => dispatchesApi.release(dispatch.id, dispatch.version, fromLocalInput(occurred)),
    onSuccess: (d) => {
      onDone(d);
      toast.success('Saída liberada: volumes com o entregador e romaneio em execução.');
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = {};
    if (!fromLocalInput(occurred)) e.occurredAt = 'Informe o momento da saída.';
    else if (new Date(fromLocalInput(occurred)) > new Date(Date.now() + 5 * 60_000)) e.occurredAt = 'A saída não pode estar no futuro.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Liberar saída" description={`${dispatch.manifestNumber} · revisão ${dispatch.manifestRevision}`} confirm="Liberar" busy={m.isPending} onClose={onClose} onConfirm={submit}>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={RELEASE_LABELS} />
      <p>
        <strong>{dispatch.expected}</strong> volume(s) passam à posse de <strong>{courier}</strong> e o romaneio entra em execução.
      </p>
      <TextField id={errors.id('occurredAt')} label="Momento da saída" type="datetime-local" required value={occurred} onChange={(e) => setOccurred(e.target.value)} error={errors.error('occurredAt')} />
      <p className="lf-hint">
        <Icon name="info" /> Se o romaneio tiver sido reaberto, a liberação é recusada e nada muda.
      </p>
    </ActionDialog>
  );
}
