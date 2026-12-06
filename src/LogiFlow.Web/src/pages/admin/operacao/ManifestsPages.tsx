import { useState } from 'react';
import { Link, useParams } from 'react-router';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { jobsApi } from '../../../api/endpoints';
import { manifestsApi, type ManifestDetail, type ManifestView } from '../../../api/roteirizacao';
import type { JobRef } from '../../../api/types';
import { usePermissions } from '../../../auth/session';
import { Button, ButtonLink } from '../../../components/Button';
import { DataTable, type Column } from '../../../components/DataTable';
import { ConfirmDialog } from '../../../components/Dialog';
import { Alert, ErrorState, LoadingState, StatusBadge } from '../../../components/feedback';
import { Checkbox, ErrorSummary, TextField, TextareaField } from '../../../components/form';
import { FilterSelect, ListBody, PageHeader } from '../../../components/Page';
import { Icon } from '../../../components/Icon';
import { useToast } from '../../../components/toast';
import { formatDateTime } from '../../../lib/format';
import { useListParams } from '../../../lib/listParams';
import { useFormErrors } from '../../../lib/useFormErrors';
import { uuidv4 } from '../../../lib/uuid';
import { MutationError } from '../../shared/common';
import { branchLabel, fromLocalInput, toLocalInput, useBranches } from '../cadastros/shared';
import { formatWindow, holderKind, shortId, volumeState } from '../../operacao/shared';
import { ActionDialog, useFleetOptions } from './common';
import { courierLabel, FilterDate, formatDay, formatDecimal, manifestStatus, manifestStatusOptions, stopKind, stopStatus, vehicleLabel } from './routingShared';

const LIST_KEY = ['admin', 'manifests'] as const;

/** Acompanha um processamento (202) até concluir. */
function useJob(job: JobRef | undefined) {
  return useQuery({
    queryKey: ['admin', 'jobs', 'watch', job?.id],
    queryFn: () => jobsApi.get('admin', job?.id ?? '', { pageSize: 25 }),
    enabled: !!job,
    refetchInterval: (q) => (q.state.data && !['queued', 'running'].includes(q.state.data.status) ? false : 1500),
  });
}

// ================================================================================================ TL-15-01

/** TL-15-01 · Romaneios (`/admin/operacao/romaneios`): tabela, filtros e seleção para imprimir o lote. */
export function ManifestsPage() {
  const perms = usePermissions();
  const toast = useToast();
  const branches = useBranches();
  const list = useListParams(['branchId', 'status', 'from', 'to'], { sort: '-createdAt' });
  const [selected, setSelected] = useState<ManifestView[]>([]);
  const [job, setJob] = useState<JobRef>();
  const watch = useJob(job);
  const branchId = list.filters.branchId;
  const { couriers, vehicles } = useFleetOptions(branchId, !!branchId);
  const query = useQuery({
    queryKey: [...LIST_KEY, list.page, list.pageSize, list.sort, list.filters],
    queryFn: ({ signal }) =>
      manifestsApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, branchId, status: list.filters.status, from: list.filters.from, to: list.filters.to }, signal),
    placeholderData: keepPreviousData,
  });
  const print = useMutation({
    mutationFn: () => manifestsApi.print(selected.map((m) => ({ itemKey: uuidv4(), id: m.id, version: m.version, action: 'imprimir', payload: { revision: null } }))),
    onSuccess: (j) => {
      setJob(j);
      setSelected([]);
      toast.success('Lote de impressão em processamento.');
    },
  });
  const canPrint = perms.has('romaneios.download-batch');
  const printable = (m: ManifestView) => m.status !== 'draft' && m.status !== 'canceled';
  const columns: Column<ManifestView>[] = [
    ...(canPrint
      ? [
          {
            key: 'select',
            header: 'Selecionar',
            hideHeader: true,
            render: (m: ManifestView) =>
              printable(m) ? (
                <Checkbox
                  label={<span className="lf-visually-hidden">Selecionar {m.number} para impressão</span>}
                  checked={selected.some((x) => x.id === m.id)}
                  onChange={(e) => setSelected(e.target.checked ? [...selected, m] : selected.filter((x) => x.id !== m.id))}
                />
              ) : null,
          } satisfies Column<ManifestView>,
        ]
      : []),
    { key: 'number', header: 'Número', sortKey: 'number', wrap: true, render: (m) => <Link to={`/admin/operacao/romaneios/${m.id}`}>{m.number}</Link> },
    { key: 'revision', header: 'Revisão', align: 'right', render: (m) => m.currentRevision },
    { key: 'date', header: 'Data', sortKey: 'date', render: (m) => formatDay(m.date) },
    { key: 'route', header: 'Rota', render: (m) => <Link to={`/admin/operacao/rotas/${m.routeId}`}>Rota {shortId(m.routeId)}</Link> },
    { key: 'courier', header: 'Entregador', wrap: true, render: (m) => courierLabel(couriers.data, m.courierId) },
    { key: 'vehicle', header: 'Veículo', wrap: true, render: (m) => vehicleLabel(vehicles.data, m.vehicleId) },
    { key: 'counts', header: 'Paradas · volumes', align: 'right', render: (m) => `${m.stopsCount} · ${m.volumeCount}` },
    { key: 'status', header: 'Situação', sortKey: 'status', render: (m) => <StatusBadge {...manifestStatus[m.status]} /> },
  ];
  const jobDone = watch.data && !['queued', 'running'].includes(watch.data.status);
  return (
    <div className="lf-page">
      <PageHeader
        title="Romaneios"
        crumbs={[{ label: 'Operação' }, { label: 'Romaneios' }]}
        count={query.data?.total}
        description="Documento operacional versionado de cada rota publicada: sequência, volumes, totais e conferência."
        actions={
          canPrint ? (
            <Button variant="primary" onClick={() => print.mutate()} disabled={selected.length === 0} loading={print.isPending}>
              <Icon name="printer" />
              Imprimir selecionados{selected.length > 0 ? ` (${selected.length})` : ''}
            </Button>
          ) : null
        }
      />
      {print.error ? <MutationError error={print.error} /> : null}
      {job ? (
        <div role="status" aria-live="polite">
          {!jobDone ? (
            <Alert tone="info">Gerando o PDF único do lote…</Alert>
          ) : watch.data?.resultAvailable ? (
            <Alert tone={watch.data.status === 'completed' ? 'success' : 'warning'} title={watch.data.status === 'completed' ? 'Lote pronto.' : 'Lote concluído com pendências.'}>
              <span className="lf-row">
                <Button size="sm" variant="secondary" onClick={() => void jobsApi.downloadResult('admin', job.id)}>
                  <Icon name="download" />
                  Baixar PDF do lote
                </Button>
                <Link to={`/admin/processamentos/${job.id}`}>Ver itens do processamento</Link>
              </span>
            </Alert>
          ) : (
            <Alert tone="danger" title="Não foi possível gerar o lote.">
              Veja os itens em <Link to={`/admin/processamentos/${job.id}`}>Processamentos</Link>.
            </Alert>
          )}
        </div>
      ) : null}
      <ListBody
        query={query}
        filters={
          <>
            <FilterSelect label="Filial" value={branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={(branches.data ?? []).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} />
            <FilterSelect label="Situação" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={manifestStatusOptions} />
            <FilterDate label="De" value={list.filters.from ?? ''} onChange={(v) => list.update({ from: v })} />
            <FilterDate label="Até" value={list.filters.to ?? ''} onChange={(v) => list.update({ to: v })} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Romaneios', columns, rowKey: (m) => m.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum romaneio."
        emptyText="Romaneios são criados a partir de uma rota publicada."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
    </div>
  );
}

// ================================================================================================ TL-15-02

type Tab = 'conference' | 'return';
type ManifestAction = 'close' | 'reopen' | 'finish';

/** TL-15-02 · Ficha do romaneio (`/admin/operacao/romaneios/:id`). */
export function ManifestDetailPage() {
  const { id = '' } = useParams();
  const perms = usePermissions();
  const qc = useQueryClient();
  const toast = useToast();
  const branches = useBranches();
  const [tab, setTab] = useState<Tab>('conference');
  const [action, setAction] = useState<ManifestAction>();
  const query = useQuery({
    queryKey: [...LIST_KEY, 'detail', id],
    queryFn: ({ signal }) => manifestsApi.get(id, signal),
    // PDF da revisão em geração: atualiza até ficar disponível.
    refetchInterval: (q) => (q.state.data && q.state.data.status === 'closed' && q.state.data.revisions.some((r) => !r.supersededAt && !r.fileReady) ? 2000 : false),
  });
  const m = query.data;
  const { couriers, vehicles } = useFleetOptions(m?.branchId, !!m);
  const reload = () => {
    setAction(undefined);
    void qc.invalidateQueries({ queryKey: [...LIST_KEY, 'detail', id] });
  };
  const command = useMutation({
    mutationFn: ({ d, kind, reason }: { d: ManifestDetail; kind: 'close' | 'reopen'; reason?: string }) =>
      kind === 'close' ? manifestsApi.close(d.id, d.version) : manifestsApi.reopen(d.id, d.version, reason ?? ''),
    onSuccess: (d, v) => {
      qc.setQueryData([...LIST_KEY, 'detail', id], d);
      void qc.invalidateQueries({ queryKey: LIST_KEY });
      setAction(undefined);
      toast.success(v.kind === 'close' ? `Romaneio fechado na revisão ${d.currentRevision}; PDF em geração.` : `Romaneio reaberto; a revisão ${d.currentRevision - 1} foi substituída.`);
    },
  });
  const download = useMutation({ mutationFn: ({ d, revision }: { d: ManifestDetail; revision?: number }) => manifestsApi.download(d, revision) });
  if (query.isPending) return <LoadingState rows={8} />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  const d = query.data;
  const current = d.revisions.find((r) => r.revision === d.currentRevision);
  const can = {
    close: perms.has('romaneios.close') && d.status === 'draft',
    reopen: perms.has('romaneios.reopen') && d.status === 'closed',
    finish: perms.has('romaneios.finish') && d.status === 'executing',
    download: perms.has('romaneios.download') && !!current?.fileReady,
  };
  const remaining = new Set(d.remainingVolumeIds);
  const volumeColumns: Column<ManifestDetail['volumes'][number]>[] = [
    { key: 'code', header: 'Volume', render: (v) => <span className="lf-code">{v.code}</span> },
    { key: 'stop', header: 'Parada', align: 'right', render: (v) => v.stopOrdinal },
    { key: 'shipment', header: 'Encomenda', render: (v) => <Link to={`/admin/operacao/encomendas/${v.shipmentId}`}>{shortId(v.shipmentId)}</Link> },
    { key: 'state', header: 'Situação', render: (v) => <StatusBadge {...volumeState[v.state]} /> },
    { key: 'holder', header: 'Posse', render: (v) => holderKind[v.holderKind] },
  ];
  const returnRows = d.volumes.filter((v) => remaining.has(v.id) || v.holderKind === 'depot' || v.state === 'returned' || v.state === 'lost');
  return (
    <div className="lf-page">
      <PageHeader
        title={`Romaneio ${d.number}`}
        crumbs={[{ label: 'Operação' }, { label: 'Romaneios', to: '/admin/operacao/romaneios' }, { label: d.number }]}
        description={
          <span className="lf-row">
            <StatusBadge {...manifestStatus[d.status]} />
            <span>
              Revisão {d.currentRevision} · {branchLabel(branches.data, d.branchId)} · {formatDay(d.date)}
            </span>
          </span>
        }
      />
      {d.cancelReason ? <Alert tone="info" title="Romaneio cancelado">{d.cancelReason}</Alert> : null}
      {download.error ? <MutationError error={download.error} onReload={reload} /> : null}
      <div className="lf-detail">
        <div className="lf-detail-main">
          <section className="lf-panel" aria-labelledby="romaneio-resumo">
            <div className="lf-panel-header">
              <h2 id="romaneio-resumo">Recursos e totais</h2>
            </div>
            <div className="lf-panel-body lf-stack-sm">
              <dl className="lf-dl lf-dl--grid">
                <div>
                  <dt>Entregador</dt>
                  <dd>{courierLabel(couriers.data, d.courierId)}</dd>
                </div>
                <div>
                  <dt>Veículo</dt>
                  <dd>{vehicleLabel(vehicles.data, d.vehicleId)}</dd>
                </div>
                <div>
                  <dt>Rota</dt>
                  <dd>
                    <Link to={`/admin/operacao/rotas/${d.routeId}`}>Abrir rota</Link>
                  </dd>
                </div>
                <div>
                  <dt>Paradas</dt>
                  <dd>{d.totals.stops}</dd>
                </div>
                <div>
                  <dt>Volumes</dt>
                  <dd>{d.totals.volumes}</dd>
                </div>
                <div>
                  <dt>Peso · cubagem</dt>
                  <dd>
                    {formatDecimal(d.totals.kg)} kg · {formatDecimal(d.totals.cubicM)} m³
                  </dd>
                </div>
                <div>
                  <dt>Fechado em</dt>
                  <dd>{formatDateTime(d.closedAt)}</dd>
                </div>
                <div>
                  <dt>Saída</dt>
                  <dd>{formatDateTime(d.releasedAt)}</dd>
                </div>
              </dl>
              {d.outcome ? (
                <Alert tone="success" title="Desfecho no encerramento">
                  {d.outcome.delivered} entregue(s) · {d.outcome.atDepot} no depósito · {d.outcome.returned} devolvido(s) · {d.outcome.lost} extraviado(s) · {d.outcome.stopsExecuted} parada(s) executada(s) ·{' '}
                  {d.outcome.stopsFailed} sem sucesso.
                </Alert>
              ) : null}
            </div>
          </section>
          <section className="lf-panel" aria-labelledby="romaneio-paradas">
            <div className="lf-panel-header">
              <h2 id="romaneio-paradas">Sequência de paradas</h2>
            </div>
            <div className="lf-panel-body">
              <DataTable
                caption="Paradas do romaneio"
                rowKey={(s) => s.stopId}
                rows={d.stops}
                columns={[
                  { key: 'ordinal', header: 'Nº', align: 'right', render: (s) => s.ordinal },
                  { key: 'kind', header: 'Tipo', render: (s) => stopKind[s.kind] },
                  { key: 'label', header: 'Parada', wrap: true, render: (s) => s.label },
                  { key: 'window', header: 'Janela', wrap: true, muted: true, render: (s) => formatWindow(s.window) },
                  { key: 'eta', header: 'Chegada estimada', render: (s) => formatDateTime(s.eta) },
                  { key: 'volumes', header: 'Volumes', align: 'right', render: (s) => s.volumeIds.length },
                  { key: 'status', header: 'Situação', render: (s) => <StatusBadge {...stopStatus[s.status]} /> },
                ]}
              />
            </div>
          </section>
          <section className="lf-panel" aria-label="Conferência e retorno">
            <div className="lf-panel-body lf-stack">
              <div className="lf-subtabs" role="tablist" aria-label="Conferência e retorno">
                {(
                  [
                    ['conference', `Conferência (${d.volumes.length})`],
                    ['return', `Retorno (${d.remainingVolumeIds.length} com o entregador)`],
                  ] as const
                ).map(([t, label]) => (
                  <button key={t} type="button" role="tab" id={`romaneio-tab-${t}`} aria-controls={`romaneio-panel-${t}`} aria-selected={tab === t} onClick={() => setTab(t)}>
                    {label}
                  </button>
                ))}
              </div>
              <div role="tabpanel" id={`romaneio-panel-${tab}`} aria-labelledby={`romaneio-tab-${tab}`} className="lf-stack-sm">
                {tab === 'conference' ? (
                  <>
                    <p className="lf-hint">Volumes previstos na revisão corrente. A conferência física de saída é feita na estação de custódia.</p>
                    <DataTable caption="Volumes para conferência" rowKey={(v) => v.id} rows={d.volumes} columns={volumeColumns} />
                    {perms.has('minutas-etiquetas.scan') ? (
                      <p>
                        <Link to="/admin/operacao/leitura">Ir para a estação de leitura</Link>
                      </p>
                    ) : null}
                  </>
                ) : (
                  <>
                    <p className="lf-hint">
                      O encerramento exige que nenhum volume continue com o entregador: registre a entrega ou receba-o de volta no depósito.
                    </p>
                    {returnRows.length === 0 ? <p className="lf-hint">Nenhum volume pendente de retorno.</p> : <DataTable caption="Volumes do retorno" rowKey={(v) => v.id} rows={returnRows} columns={volumeColumns} />}
                  </>
                )}
              </div>
            </div>
          </section>
        </div>
        <aside className="lf-detail-side" aria-label="Revisões e ações do romaneio">
          <section className="lf-panel lf-actions-panel" aria-labelledby="romaneio-acoes">
            <div className="lf-panel-header">
              <h2 id="romaneio-acoes">Ações</h2>
            </div>
            <div className="lf-panel-body">
              {can.close ? (
                <Button variant="primary" onClick={() => { command.reset(); setAction('close'); }}>
                  Fechar e gerar PDF
                </Button>
              ) : null}
              {d.status !== 'draft' && current && !current.fileReady && !current.supersededAt ? (
                <p className="lf-hint" role="status">
                  PDF da revisão {current.revision} em geração…
                </p>
              ) : null}
              {can.download ? (
                <Button variant="secondary" onClick={() => download.mutate({ d })} loading={download.isPending}>
                  <Icon name="download" />
                  Baixar PDF (revisão {d.currentRevision})
                </Button>
              ) : null}
              {can.reopen ? (
                <Button variant="danger" onClick={() => { command.reset(); setAction('reopen'); }}>
                  Reabrir
                </Button>
              ) : null}
              {can.finish ? (
                <Button variant="primary" onClick={() => setAction('finish')}>
                  Encerrar romaneio
                </Button>
              ) : null}
              {d.status === 'executing' && perms.has('romaneios.reopen') ? <p className="lf-hint">Após a saída, a reabertura ordinária é recusada; use ocorrência e retorno.</p> : null}
              {!can.close && !can.download && !can.reopen && !can.finish ? <p className="lf-hint">Nenhuma ação disponível para a situação atual ou para o seu perfil.</p> : null}
              {d.status === 'draft' ? (
                <ButtonLink variant="ghost" to={`/admin/operacao/rotas/${d.routeId}`}>
                  Voltar à rota
                </ButtonLink>
              ) : null}
            </div>
          </section>
          <section className="lf-panel" aria-labelledby="romaneio-revisoes">
            <div className="lf-panel-header">
              <h2 id="romaneio-revisoes">Revisões</h2>
            </div>
            <div className="lf-panel-body">
              {d.revisions.length === 0 ? (
                <p className="lf-hint">Ainda não fechado.</p>
              ) : (
                <ul className="lf-demand-list">
                  {d.revisions.map((r) => (
                    <li key={r.revision}>
                      <span className="lf-row">
                        <strong>Revisão {r.revision}</strong>
                        {r.supersededAt ? <StatusBadge label="Substituída" tone="neutral" /> : <StatusBadge label="Vigente" tone="info" />}
                      </span>
                      <span className="lf-muted">
                        Fechada em {formatDateTime(r.closedAt)}
                        {r.reason ? ` · motivo: ${r.reason}` : ''}
                      </span>
                      {r.fileReady && perms.has('romaneios.download') ? (
                        <Button size="sm" variant="ghost" onClick={() => download.mutate({ d, revision: r.revision })} aria-label={`Baixar PDF da revisão ${r.revision}`}>
                          Baixar PDF
                        </Button>
                      ) : null}
                    </li>
                  ))}
                </ul>
              )}
            </div>
          </section>
        </aside>
      </div>
      <ConfirmDialog
        open={action === 'close'}
        onCancel={() => setAction(undefined)}
        onConfirm={() => command.mutate({ d, kind: 'close' })}
        title="Fechar romaneio"
        confirmLabel="Fechar e gerar PDF"
        busy={command.isPending}
        error={command.error ? <MutationError error={command.error} onReload={reload} /> : undefined}
      >
        <p>
          A rota é revalidada e o conteúdo fica congelado na revisão {d.currentRevision}: sequência, volumes e totais. O PDF é gerado em seguida.
        </p>
      </ConfirmDialog>
      <ConfirmDialog
        open={action === 'reopen'}
        onCancel={() => setAction(undefined)}
        onConfirm={(reason) => command.mutate({ d, kind: 'reopen', reason })}
        title="Reabrir romaneio"
        confirmLabel="Reabrir"
        danger
        requireReason
        busy={command.isPending}
        error={command.error ? <MutationError error={command.error} onReload={reload} /> : undefined}
      >
        <p>A revisão {d.currentRevision} deixa de valer e a liberação dela é bloqueada. Feche de novo para gerar a revisão {d.currentRevision + 1}.</p>
      </ConfirmDialog>
      {action === 'finish' ? <FinishDialog manifest={d} onClose={() => setAction(undefined)} /> : null}
    </div>
  );
}

const FINISH_LABELS = { occurredAt: 'Momento do encerramento', notes: 'Observações' };

/** EP-15-08 · encerramento: sem volume com o entregador; desfecho fixado e reservas liberadas. */
function FinishDialog({ manifest, onClose }: { manifest: ManifestDetail; onClose: () => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  const errors = useFormErrors('encerrar-romaneio', Object.keys(FINISH_LABELS));
  const [occurred, setOccurred] = useState(() => toLocalInput(new Date().toISOString()));
  const [notes, setNotes] = useState('');
  const m = useMutation({
    mutationFn: () => manifestsApi.finish(manifest.id, manifest.version, { occurredAt: fromLocalInput(occurred), notes: notes.trim() || undefined }),
    onSuccess: (d) => {
      qc.setQueryData([...LIST_KEY, 'detail', manifest.id], d);
      void qc.invalidateQueries({ queryKey: LIST_KEY });
      toast.success('Romaneio encerrado; rota concluída e reservas liberadas.');
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = {};
    if (!fromLocalInput(occurred)) e.occurredAt = 'Informe o momento do encerramento.';
    else if (new Date(fromLocalInput(occurred)) > new Date(Date.now() + 5 * 60_000)) e.occurredAt = 'O encerramento não pode estar no futuro.';
    if (errors.setLocal(e)) m.mutate();
  };
  const pending = manifest.remainingVolumeIds.length;
  return (
    <ActionDialog title="Encerrar romaneio" description={`${manifest.number} · revisão ${manifest.currentRevision}`} confirm="Encerrar" busy={m.isPending} onClose={onClose} onConfirm={submit}>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={FINISH_LABELS} />
      {pending > 0 ? (
        <Alert tone="warning" title={`${pending} volume(s) ainda com o entregador.`}>
          O encerramento será recusado até que todos sejam entregues ou recebidos de volta no depósito.
        </Alert>
      ) : null}
      <div className="lf-stack">
        <TextField id={errors.id('occurredAt')} label="Momento do encerramento" type="datetime-local" required value={occurred} onChange={(e) => setOccurred(e.target.value)} error={errors.error('occurredAt')} />
        <TextareaField id={errors.id('notes')} label="Observações" maxLength={1000} value={notes} onChange={(e) => setNotes(e.target.value)} error={errors.error('notes')} />
      </div>
      <p className="lf-hint">Cada parada de entrega precisa do resultado registrado em Entregas para todos os volumes; paradas de coleta usam a situação da coleta.</p>
    </ActionDialog>
  );
}

