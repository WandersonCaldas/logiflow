import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  custodyApi,
  reconciliationsApi,
  type CustodyView,
  type Decision,
  type MovementView,
  type ReconciliationItemView,
  type ReconciliationView,
} from '../../../api/custodia';
import { documentsApi, type VolumeState } from '../../../api/operacao';
import { isApiError, problemMessage } from '../../../api/problem';
import type { Id, JobRef } from '../../../api/types';
import { usePermissions } from '../../../auth/session';
import { Attachments } from '../../../components/Attachments';
import { Button, ButtonLink } from '../../../components/Button';
import { DataTable, type Column } from '../../../components/DataTable';
import { Alert, ErrorState, LoadingState, StatusBadge } from '../../../components/feedback';
import { Checkbox, ErrorSummary, SelectField, TextField, TextareaField } from '../../../components/form';
import { FilterSearch, FilterSelect, ListBody, PageHeader } from '../../../components/Page';
import { Icon } from '../../../components/Icon';
import { useToast } from '../../../components/toast';
import { formatDateTime } from '../../../lib/format';
import { useDebouncedSearch, useListParams } from '../../../lib/listParams';
import { useFormErrors } from '../../../lib/useFormErrors';
import { uuidv4 } from '../../../lib/uuid';
import { MutationError } from '../../shared/common';
import { branchLabel, fromLocalInput, toLocalInput, useBranches } from '../cadastros/shared';
import { shortId, volumeState } from '../../operacao/shared';
import { ActionDialog, clientLabel, useClientOptions } from './common';
import { depotLabel } from './routingShared';
import {
  blockReason,
  decisionLabel,
  decisionsFor,
  holderText,
  movementAction,
  reconciliationStatus,
  reconciliationStatusOptions,
  ScanCollector,
  scanResult,
  since,
  splitReads,
  useJob,
  useScopeDepots,
  type ScanRead,
} from './custodiaShared';

const KEY = ['admin', 'custody'] as const;
const RKEY = ['admin', 'reconciliations'] as const;

const custodyStates: VolumeState[] = ['at-depot', 'with-courier', 'in-transfer', 'no-custody', 'delivered', 'returned', 'lost'];
const stateOptions = custodyStates.map((s) => ({ value: s, label: volumeState[s].label }));

/** Horário local atual para campos datetime-local. */
const nowLocal = () => toLocalInput(new Date().toISOString());
const isFuture = (local: string) => new Date(fromLocalInput(local)) > new Date(Date.now() + 5 * 60_000);

// ================================================================================================ TL-12-01

/** TL-12-01 · Posição de custódia (`/admin/operacao/custodia`): contadores, filtros e lote de triagem. */
export function CustodyPositionPage() {
  const perms = usePermissions();
  const toast = useToast();
  const branches = useBranches();
  const depots = useScopeDepots();
  const clients = useClientOptions();
  const list = useListParams(['branchId', 'depotId', 'state', 'blocked'], { sort: '-lastMovementAt' });
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const [selected, setSelected] = useState<CustodyView[]>([]);
  const [sorting, setSorting] = useState(false);
  const [job, setJob] = useState<JobRef>();
  const watch = useJob(job);
  const f = list.filters;
  const scope = { branchId: f.branchId, depotId: f.depotId };
  const query = useQuery({
    queryKey: [...KEY, list.page, list.pageSize, list.sort, list.q, f],
    queryFn: ({ signal }) =>
      custodyApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, q: list.q, ...scope, state: f.state, blocked: f.blocked ? f.blocked === 'true' : undefined }, signal),
    placeholderData: keepPreviousData,
  });
  const counters = useQuery({ queryKey: [...KEY, 'counters', scope], queryFn: ({ signal }) => custodyApi.counters(scope, signal) });
  const canBatch = perms.has('custodia.batch');
  const sortable = (v: CustodyView) => v.holder.kind === 'depot' && !v.blocked;
  const columns: Column<CustodyView>[] = [
    ...(canBatch
      ? [
          {
            key: 'select',
            header: 'Selecionar',
            hideHeader: true,
            render: (v: CustodyView) =>
              sortable(v) ? (
                <Checkbox
                  label={<span className="lf-visually-hidden">Selecionar {v.code} para triagem</span>}
                  checked={selected.some((x) => x.id === v.id)}
                  onChange={(e) => setSelected(e.target.checked ? [...selected, v] : selected.filter((x) => x.id !== v.id))}
                />
              ) : null,
          } satisfies Column<CustodyView>,
        ]
      : []),
    { key: 'code', header: 'Volume', sortKey: 'code', wrap: true, render: (v) => <Link to={`/admin/operacao/custodia/volumes/${v.id}`} className="lf-code">{v.code}</Link> },
    { key: 'client', header: 'Cliente', wrap: true, render: (v) => clientLabel(clients.data, v.clientId) },
    {
      key: 'shipment',
      header: 'Encomenda',
      render: (v) => (perms.has('encomendas.read') ? <Link to={`/admin/operacao/encomendas/${v.shipmentId}`}>{v.shipmentTrackingCode ?? shortId(v.shipmentId)}</Link> : (v.shipmentTrackingCode ?? shortId(v.shipmentId))),
    },
    { key: 'holder', header: 'Local e portador', wrap: true, render: (v) => holderText(v.holder, depots.data) },
    { key: 'since', header: 'Desde o movimento', sortKey: 'lastMovementAt', muted: true, render: (v) => since(v.lastMovementAt) },
    {
      key: 'state',
      header: 'Situação',
      sortKey: 'state',
      render: (v) => (
        <span className="lf-row">
          <StatusBadge {...volumeState[v.state]} />
          {v.blocked ? <StatusBadge label={`Bloqueado · ${v.blockReason ? blockReason[v.blockReason] : 'disputa'}`} tone="danger" /> : null}
        </span>
      ),
    },
  ];
  const c = counters.data;
  const jobDone = watch.data && !['queued', 'running'].includes(watch.data.status);
  return (
    <div className="lf-page">
      <PageHeader
        title="Posição de custódia"
        crumbs={[{ label: 'Operação' }, { label: 'Custódia' }]}
        count={query.data?.total}
        description="Quem detém cada volume agora: depósito, entregador ou transferência entre unidades."
        actions={
          <span className="lf-row">
            {perms.has('custodia.receive') || perms.has('custodia.reconcile') ? (
              <ButtonLink variant="primary" to="/admin/operacao/custodia/estacao">
                <Icon name="scan" />
                Estação de leitura
              </ButtonLink>
            ) : null}
            <ButtonLink variant="secondary" to="/admin/operacao/custodia/conciliacoes">
              Conciliações
            </ButtonLink>
            {canBatch ? (
              <Button variant="secondary" disabled={selected.length === 0} onClick={() => setSorting(true)}>
                Triar selecionados{selected.length > 0 ? ` (${selected.length})` : ''}
              </Button>
            ) : null}
          </span>
        }
      />
      <section aria-label="Contadores por tipo de posse">
        <ul className="lf-counters">
          {(['at-depot', 'with-courier', 'in-transfer'] as const).map((s) => (
            <li key={s}>
              <strong>{c ? (c.states[s] ?? 0) : '—'}</strong>
              <span>{volumeState[s].label}</span>
            </li>
          ))}
          <li>
            <strong>{c ? c.blocked : '—'}</strong>
            <span>Bloqueados em disputa</span>
          </li>
        </ul>
      </section>
      {job ? (
        <div role="status" aria-live="polite">
          {!jobDone ? (
            <Alert tone="info">Triando os volumes selecionados…</Alert>
          ) : (
            <Alert tone={watch.data?.status === 'completed' ? 'success' : 'warning'} title={watch.data?.status === 'completed' ? 'Lote concluído.' : 'Lote concluído com pendências.'}>
              <Link to={`/admin/processamentos/${job.id}`}>Ver o resultado de cada volume</Link>
            </Alert>
          )}
        </div>
      ) : null}
      <ListBody
        query={query}
        search={<FilterSearch placeholder="Início do código do volume" value={search} onChange={setSearch} />}
        filters={
          <>
            <FilterSelect label="Filial" value={f.branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={(branches.data ?? []).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} />
            <FilterSelect label="Depósito" value={f.depotId ?? ''} onChange={(e) => list.update({ depotId: e.target.value })} placeholder="Todos" options={(depots.data ?? []).map((d) => ({ value: d.id, label: `${d.code} · ${d.name}` }))} />
            <FilterSelect label="Situação" value={f.state ?? ''} onChange={(e) => list.update({ state: e.target.value })} placeholder="Sob posse operacional" options={stateOptions} />
            <FilterSelect label="Bloqueio" value={f.blocked ?? ''} onChange={(e) => list.update({ blocked: e.target.value })} placeholder="Todos" options={[{ value: 'true', label: 'Bloqueados' }, { value: 'false', label: 'Sem bloqueio' }]} />
          </>
        }
        activeFilters={Object.keys(f).length}
        table={{ caption: 'Posição de custódia', columns, rowKey: (v) => v.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum volume sob custódia."
        emptyText="Volumes aparecem aqui ao serem recebidos no depósito, coletados ou embarcados."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(ch) => list.update(ch, false)}
      />
      {sorting ? (
        <BatchSortDialog
          volumes={selected}
          onClose={() => setSorting(false)}
          onQueued={(j) => {
            setJob(j);
            setSelected([]);
            setSorting(false);
            toast.success('Lote de triagem em processamento.');
          }}
        />
      ) : null}
    </div>
  );
}

const SORT_LABELS = { sortingLabel: 'Posição de triagem', occurredAt: 'Momento da triagem' };

/** EP-12-04 · triagem em lote: um item por volume, cada um na sua transação. */
function BatchSortDialog({ volumes, onClose, onQueued }: { volumes: CustodyView[]; onClose: () => void; onQueued: (j: JobRef) => void }) {
  const errors = useFormErrors('triagem-lote', Object.keys(SORT_LABELS));
  const [label, setLabel] = useState('');
  const [occurred, setOccurred] = useState(nowLocal);
  const m = useMutation({
    mutationFn: () =>
      custodyApi.batch(
        volumes.map((v) => ({
          itemKey: uuidv4(),
          id: v.id,
          version: v.version,
          action: 'triar',
          payload: { depotId: v.depotId ?? v.holder.id, sortingLabel: label.trim(), occurredAt: fromLocalInput(occurred) },
        })),
      ),
    onSuccess: onQueued,
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = {};
    if (!label.trim()) e.sortingLabel = 'Informe a posição de triagem.';
    if (!fromLocalInput(occurred)) e.occurredAt = 'Informe o momento.';
    else if (isFuture(occurred)) e.occurredAt = 'O momento não pode estar no futuro.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Triar volumes em lote" description={`${volumes.length} volume(s) no depósito`} confirm="Enviar lote" busy={m.isPending} onClose={onClose} onConfirm={submit}>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={SORT_LABELS} />
      <TextField id={errors.id('sortingLabel')} label="Posição de triagem" required maxLength={60} hint="Rua, box ou rota de saída, como sinalizado no depósito." value={label} onChange={(e) => setLabel(e.target.value)} error={errors.error('sortingLabel')} />
      <TextField id={errors.id('occurredAt')} label="Momento da triagem" type="datetime-local" required value={occurred} onChange={(e) => setOccurred(e.target.value)} error={errors.error('occurredAt')} />
    </ActionDialog>
  );
}

// ================================================================================================ TL-12-02

type StationOp = 'receive' | 'sort' | 'reconcile';

interface StationResult {
  key: string;
  code: string;
  tone: 'success' | 'warning' | 'danger';
  text: string;
}

const STATION_LABELS = { depotId: 'Depósito', sortingLabel: 'Posição de triagem', occurredAt: 'Momento' };

/**
 * TL-12-02 · Estação de recebimento e triagem (`/admin/operacao/custodia/estacao`). Recebimento e triagem aplicam
 * cada leitura na hora (resultado por código); a conciliação junta as leituras e confronta com a posição do depósito.
 */
export function CustodyStationPage() {
  const perms = usePermissions();
  const navigate = useNavigate();
  const qc = useQueryClient();
  const depots = useScopeDepots();
  const errors = useFormErrors('estacao', Object.keys(STATION_LABELS));
  const ops: { value: StationOp; label: string }[] = [
    ...(perms.has('custodia.receive') ? [{ value: 'receive' as const, label: 'Recebimento' }, { value: 'sort' as const, label: 'Triagem' }] : []),
    ...(perms.has('custodia.reconcile') ? [{ value: 'reconcile' as const, label: 'Conciliação física' }] : []),
  ];
  const [op, setOp] = useState<StationOp>(ops[0]?.value ?? 'receive');
  const [depotId, setDepotId] = useState('');
  const [label, setLabel] = useState('');
  const [expectedText, setExpectedText] = useState('');
  const [reads, setReads] = useState<ScanRead[]>([]);
  const [results, setResults] = useState<StationResult[]>([]);
  const [occurred, setOccurred] = useState(nowLocal);
  const expectedCodes = expectedText
    .split(/[\s,;]+/)
    .map((c) => c.trim().toUpperCase())
    .filter(Boolean);
  const position = useQuery({
    queryKey: [...KEY, 'station-position', depotId],
    queryFn: ({ signal }) => custodyApi.list({ depotId, state: 'at-depot', pageSize: 100, sort: 'code' }, signal),
    enabled: op === 'reconcile' && !!depotId,
  });

  const apply = useMutation({
    mutationFn: async (read: ScanRead) => {
      const v = await documentsApi.scan(read.code);
      const at = new Date().toISOString();
      if (op === 'sort') return { read, move: await custodyApi.sort(v.id, v.version, { depotId, sortingLabel: label.trim(), occurredAt: at }) };
      return { read, move: await custodyApi.receive(v.id, v.version, { depotId, occurredAt: at, condition: read.damaged ? 'damaged' : 'ok' }) };
    },
    onSuccess: ({ read, move }) => {
      const text =
        op === 'sort'
          ? `Triado em ${move.toHolder.locationLabel ?? label.trim()}.`
          : read.damaged
            ? 'Recebido com avaria: volume bloqueado para tratativa.'
            : move.fromHolder.kind === 'transfer'
              ? 'Recebido da transferência.'
              : 'Recebido no depósito.';
      const row: StationResult = { key: uuidv4(), code: read.code, tone: read.damaged ? 'warning' : 'success', text };
      setResults((r) => [row, ...r].slice(0, 50));
      void qc.invalidateQueries({ queryKey: KEY });
    },
    onError: (e, read) => {
      const text = isApiError(e) && e.status === 404 ? 'Código não encontrado no seu alcance.' : problemMessage(e);
      const row: StationResult = { key: uuidv4(), code: read.code, tone: 'danger', text };
      setResults((r) => [row, ...r].slice(0, 50));
    },
  });

  const reconcile = useMutation({
    mutationFn: () => {
      const { scannedCodes, damagedCodes } = splitReads(reads);
      return reconciliationsApi.create({
        depotId,
        expectedVolumeIds: (position.data?.items ?? []).map((v) => v.id),
        scannedCodes,
        damagedCodes,
        occurredAt: fromLocalInput(occurred),
      });
    },
    onSuccess: (r) => {
      void qc.invalidateQueries({ queryKey: RKEY });
      navigate(`/admin/operacao/custodia/conciliacoes/${r.id}`);
    },
    onError: (e) => errors.fromError(e),
  });

  const onReads = (next: ScanRead[]) => {
    // Recebimento/triagem: aplica a leitura recém-adicionada na hora.
    if (op !== 'reconcile' && next.length > reads.length) {
      const e: Record<string, string> = {};
      if (!depotId) e.depotId = 'Selecione o depósito antes de ler.';
      if (op === 'sort' && !label.trim()) e.sortingLabel = 'Informe a posição de triagem.';
      if (!errors.setLocal(e)) return;
      const added = next[0];
      if (added) apply.mutate(added);
    }
    setReads(next);
  };

  const finishReconcile = () => {
    const e: Record<string, string> = {};
    if (!depotId) e.depotId = 'Selecione o depósito.';
    if (!fromLocalInput(occurred)) e.occurredAt = 'Informe o momento da contagem.';
    else if (isFuture(occurred)) e.occurredAt = 'O momento não pode estar no futuro.';
    if (errors.setLocal(e)) reconcile.mutate();
  };

  const expectedForSummary = op === 'reconcile' ? (position.data?.items ?? []).map((v) => v.code) : expectedCodes.length > 0 ? expectedCodes : undefined;
  return (
    <div className="lf-page">
      <PageHeader
        title="Estação de leitura"
        crumbs={[{ label: 'Operação' }, { label: 'Custódia', to: '/admin/operacao/custodia' }, { label: 'Estação' }]}
        description="Selecione o depósito e a operação e leia as etiquetas com o leitor ou pelo teclado."
      />
      <section className="lf-panel" aria-labelledby="estacao-config">
        <div className="lf-panel-body lf-stack">
          <h2 id="estacao-config" className="lf-section-title">
            Operação
          </h2>
          <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={STATION_LABELS} />
          <div className="lf-grid-2">
            <SelectField
              id={errors.id('depotId')}
              label="Depósito"
              required
              placeholder="Selecione"
              value={depotId}
              onChange={(e) => {
                setDepotId(e.target.value);
                setReads([]);
              }}
              options={(depots.data ?? []).map((d) => ({ value: d.id, label: `${d.code} · ${d.name}` }))}
              error={errors.error('depotId')}
            />
            <SelectField
              label="Operação"
              value={op}
              onChange={(e) => {
                setOp(e.target.value as StationOp);
                setReads([]);
                setResults([]);
              }}
              options={ops}
            />
          </div>
          {op === 'sort' ? (
            <TextField id={errors.id('sortingLabel')} label="Posição de triagem" required maxLength={60} hint="Rua, box ou rota de saída." value={label} onChange={(e) => setLabel(e.target.value)} error={errors.error('sortingLabel')} />
          ) : null}
          {op === 'receive' ? (
            <TextareaField
              label="Lista esperada (opcional)"
              hint="Cole os códigos esperados, separados por espaço ou linha, para ver os faltantes ao final."
              rows={3}
              value={expectedText}
              onChange={(e) => setExpectedText(e.target.value)}
            />
          ) : null}
          {op === 'reconcile' ? (
            depotId ? (
              <p className="lf-hint" role="status">
                {position.isPending ? 'Carregando a posição do depósito…' : `${position.data?.items.length ?? 0} volume(s) esperados no depósito pela posição atual.`}
              </p>
            ) : null
          ) : null}
        </div>
      </section>
      <section className="lf-panel" aria-labelledby="estacao-leitura">
        <div className="lf-panel-body lf-stack">
          <h2 id="estacao-leitura" className="lf-section-title">
            Leitura
          </h2>
          <ScanCollector reads={reads} onChange={onReads} allowDamaged={op !== 'sort'} disabled={apply.isPending || reconcile.isPending} expected={expectedForSummary} />
          {op === 'reconcile' ? (
            <div className="lf-stack-sm">
              <TextField id={errors.id('occurredAt')} label="Momento da contagem" type="datetime-local" required value={occurred} onChange={(e) => setOccurred(e.target.value)} error={errors.error('occurredAt')} />
              <div>
                <Button variant="primary" onClick={finishReconcile} loading={reconcile.isPending} disabled={!depotId || position.isPending}>
                  Encerrar e confrontar
                </Button>
              </div>
            </div>
          ) : null}
        </div>
      </section>
      {op !== 'reconcile' ? (
        <section className="lf-panel" aria-labelledby="estacao-resultado">
          <div className="lf-panel-header">
            <h2 id="estacao-resultado">Resultado por código</h2>
          </div>
          <div className="lf-panel-body" aria-live="polite">
            {results.length === 0 ? (
              <p className="lf-hint">Nenhuma leitura aplicada nesta sessão.</p>
            ) : (
              <ul className="lf-station-results">
                {results.map((r) => (
                  <li key={r.key}>
                    <span className="lf-code">{r.code}</span>
                    <StatusBadge label={r.tone === 'danger' ? 'Recusado' : r.tone === 'warning' ? 'Com pendência' : 'Aplicado'} tone={r.tone} />
                    <span>{r.text}</span>
                  </li>
                ))}
              </ul>
            )}
          </div>
        </section>
      ) : null}
    </div>
  );
}

// ================================================================================================ TL-12-03

/** TL-12-03 · Extrato de movimentações (`/admin/operacao/custodia/volumes/:id`) com compensação autorizada. */
export function CustodyVolumePage() {
  const { id = '' } = useParams();
  const perms = usePermissions();
  const depots = useScopeDepots();
  const clients = useClientOptions();
  const [compensating, setCompensating] = useState<MovementView>();
  const volume = useQuery({ queryKey: [...KEY, 'volume', id], queryFn: ({ signal }) => custodyApi.get(id, signal) });
  const movements = useQuery({ queryKey: [...KEY, 'movements', id], queryFn: ({ signal }) => custodyApi.movements(id, { pageSize: 100 }, signal) });
  if (volume.isPending) return <LoadingState rows={6} />;
  if (volume.isError) return <ErrorState error={volume.error} onRetry={() => void volume.refetch()} />;
  const v = volume.data;
  const items = movements.data?.items ?? [];
  const last = items[0];
  const reversible = new Set(['depot-receive', 'depot-sort', 'reconciliation-accept']);
  const canCompensate = (m: MovementView) => perms.has('custodia.reverse') && m === last && !m.reversed && !m.reversesId && reversible.has(m.action);
  return (
    <div className="lf-page">
      <PageHeader
        title={`Volume ${v.code}`}
        crumbs={[{ label: 'Operação' }, { label: 'Custódia', to: '/admin/operacao/custodia' }, { label: v.code }]}
        description={
          <span className="lf-row">
            <StatusBadge {...volumeState[v.state]} />
            {v.blocked ? <StatusBadge label={`Bloqueado · ${v.blockReason ? blockReason[v.blockReason] : 'disputa'}`} tone="danger" /> : null}
            <span>{holderText(v.holder, depots.data)}</span>
          </span>
        }
      />
      <div className="lf-detail">
        <div className="lf-detail-main">
          <section className="lf-panel" aria-labelledby="extrato-titulo">
            <div className="lf-panel-header">
              <h2 id="extrato-titulo">Extrato de movimentações</h2>
            </div>
            <div className="lf-panel-body">
              {movements.isPending ? (
                <LoadingState rows={4} />
              ) : movements.isError ? (
                <ErrorState error={movements.error} onRetry={() => void movements.refetch()} />
              ) : items.length === 0 ? (
                <p className="lf-hint">Nenhuma movimentação registrada.</p>
              ) : (
                <ol className="lf-ledger" aria-label="Movimentações, da mais recente para a mais antiga">
                  {items.map((m) => (
                    <li key={m.id} className={m.reversed ? 'lf-ledger-reversed' : undefined}>
                      <div className="lf-stack-sm">
                        <span className="lf-row">
                          <strong>{movementAction[m.action] ?? m.action}</strong>
                          {m.reversed ? <StatusBadge label="Compensado" tone="neutral" /> : null}
                          {m.reversesId ? <StatusBadge label="Compensação" tone="warning" /> : null}
                        </span>
                        <span className="lf-ledger-move">
                          {holderText(m.fromHolder, depots.data)} → {holderText(m.toHolder, depots.data)}
                        </span>
                        <span className="lf-ledger-meta">
                          Ocorrido {formatDateTime(m.occurredAt)} · gravado {formatDateTime(m.recordedAt)} · ator {m.actorId ? shortId(m.actorId) : 'sistema'} · origem {m.sourceType}
                          {m.sourceId ? ` ${shortId(m.sourceId)}` : ''} · sequência {m.sequence}
                        </span>
                        {m.reason ? <span className="lf-ledger-meta">Motivo: {m.reason}</span> : null}
                      </div>
                      {canCompensate(m) ? (
                        <Button size="sm" variant="secondary" onClick={() => setCompensating(m)} aria-label={`Compensar ${movementAction[m.action] ?? m.action} de ${formatDateTime(m.occurredAt)}`}>
                          Compensar
                        </Button>
                      ) : null}
                    </li>
                  ))}
                </ol>
              )}
            </div>
          </section>
        </div>
        <aside className="lf-detail-side" aria-label="Dados do volume">
          <section className="lf-panel" aria-labelledby="volume-dados">
            <div className="lf-panel-header">
              <h2 id="volume-dados">Volume</h2>
            </div>
            <div className="lf-panel-body">
              <dl className="lf-dl">
                <div>
                  <dt>Encomenda</dt>
                  <dd>{perms.has('encomendas.read') ? <Link to={`/admin/operacao/encomendas/${v.shipmentId}`}>{v.shipmentTrackingCode ?? shortId(v.shipmentId)}</Link> : (v.shipmentTrackingCode ?? shortId(v.shipmentId))}</dd>
                </div>
                <div>
                  <dt>Cliente</dt>
                  <dd>{clientLabel(clients.data, v.clientId)}</dd>
                </div>
                <div>
                  <dt>Depósito</dt>
                  <dd>{v.depotId ? depotLabel(depots.data, v.depotId) : '—'}</dd>
                </div>
                <div>
                  <dt>Posição de triagem</dt>
                  <dd>{v.sortingLabel ?? '—'}</dd>
                </div>
                <div>
                  <dt>Último movimento</dt>
                  <dd>{formatDateTime(v.lastMovementAt)}</dd>
                </div>
              </dl>
              {perms.has('custodia.reverse') ? (
                <p className="lf-hint">Só o último movimento local (recebimento, triagem ou aceite) pode ser compensado, com motivo e evidência.</p>
              ) : null}
            </div>
          </section>
        </aside>
      </div>
      {compensating ? <CompensateDialog volume={v} movement={compensating} onClose={() => setCompensating(undefined)} /> : null}
    </div>
  );
}

const COMP_LABELS = { occurredAt: 'Momento da compensação', reason: 'Motivo', evidenceId: 'Evidência' };

/** EP-12-09 · lançamento compensatório: preserva o original e restaura a posse anterior. */
function CompensateDialog({ volume, movement, onClose }: { volume: CustodyView; movement: MovementView; onClose: () => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  const errors = useFormErrors('compensar', Object.keys(COMP_LABELS));
  const [occurred, setOccurred] = useState(nowLocal);
  const [reason, setReason] = useState('');
  const [evidence, setEvidence] = useState<Id[]>([]);
  const m = useMutation({
    mutationFn: () => custodyApi.compensate(volume.id, volume.version, { movementId: movement.id, occurredAt: fromLocalInput(occurred), evidenceId: evidence[0] ?? '', reason: reason.trim() }),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: KEY });
      toast.success('Compensação registrada; o movimento original foi preservado.');
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = {};
    if (!reason.trim()) e.reason = 'Informe o motivo.';
    if (evidence.length === 0) e.evidenceId = 'Anexe a evidência (foto ou documento).';
    if (!fromLocalInput(occurred)) e.occurredAt = 'Informe o momento.';
    else if (isFuture(occurred)) e.occurredAt = 'O momento não pode estar no futuro.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Compensar movimento" description={`${movementAction[movement.action] ?? movement.action} · ${formatDateTime(movement.occurredAt)}`} confirm="Registrar compensação" busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={COMP_LABELS} />
      <p>
        A posse volta para <strong>{holderText(movement.fromHolder)}</strong>. O movimento original continua no extrato, marcado como compensado.
      </p>
      <TextField id={errors.id('occurredAt')} label="Momento da compensação" type="datetime-local" required value={occurred} onChange={(e) => setOccurred(e.target.value)} error={errors.error('occurredAt')} />
      <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
      <div id={errors.id('evidenceId')}>
        <Attachments purpose="custody" label="Evidência" value={evidence} onChange={setEvidence} max={1} />
        {errors.error('evidenceId') ? <span className="lf-field-error">{errors.error('evidenceId')}</span> : null}
      </div>
    </ActionDialog>
  );
}

// ================================================================================================ TL-12-04

/** TL-12-04 · Conciliação física (`/admin/operacao/custodia/conciliacoes`): sessões por depósito e status. */
export function ReconciliationsPage() {
  const perms = usePermissions();
  const depots = useScopeDepots();
  const list = useListParams(['depotId', 'status'], { sort: '-occurredAt' });
  const f = list.filters;
  const query = useQuery({
    queryKey: [...RKEY, list.page, list.pageSize, list.sort, f],
    queryFn: ({ signal }) => reconciliationsApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, depotId: f.depotId, status: f.status }, signal),
    placeholderData: keepPreviousData,
  });
  const count = (r: ReconciliationView, pred: (i: ReconciliationItemView) => boolean) => r.items.filter(pred).length;
  const columns: Column<ReconciliationView>[] = [
    { key: 'occurredAt', header: 'Contagem', sortKey: 'occurredAt', render: (r) => <Link to={`/admin/operacao/custodia/conciliacoes/${r.id}`}>{formatDateTime(r.occurredAt)}</Link> },
    { key: 'depot', header: 'Depósito', wrap: true, render: (r) => depotLabel(depots.data, r.depotId) },
    { key: 'expected', header: 'Esperados', align: 'right', render: (r) => count(r, (i) => i.result === 'ok' || i.result === 'missing' || (i.result === 'damaged' && !!i.volumeId)) },
    { key: 'read', header: 'Lidos', align: 'right', render: (r) => count(r, (i) => i.result !== 'missing') + r.unknownCount - count(r, (i) => i.result === 'unexpected' && !i.volumeId) },
    { key: 'divergent', header: 'Divergências', align: 'right', render: (r) => count(r, (i) => i.result !== 'ok') },
    { key: 'status', header: 'Situação', sortKey: 'status', render: (r) => <StatusBadge {...reconciliationStatus[r.status]} /> },
  ];
  return (
    <div className="lf-page">
      <PageHeader
        title="Conciliação física"
        crumbs={[{ label: 'Operação' }, { label: 'Custódia', to: '/admin/operacao/custodia' }, { label: 'Conciliações' }]}
        count={query.data?.total}
        description="Contagens do depósito confrontadas com a posição registrada. Divergências bloqueiam os volumes até a tratativa."
        actions={
          perms.has('custodia.reconcile') ? (
            <ButtonLink variant="primary" to="/admin/operacao/custodia/estacao">
              <Icon name="scan" />
              Nova contagem
            </ButtonLink>
          ) : null
        }
      />
      <ListBody
        query={query}
        filters={
          <>
            <FilterSelect label="Depósito" value={f.depotId ?? ''} onChange={(e) => list.update({ depotId: e.target.value })} placeholder="Todos" options={(depots.data ?? []).map((d) => ({ value: d.id, label: `${d.code} · ${d.name}` }))} />
            <FilterSelect label="Situação" value={f.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={reconciliationStatusOptions} />
          </>
        }
        activeFilters={Object.keys(f).length}
        table={{ caption: 'Sessões de conciliação', columns, rowKey: (r) => r.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhuma conciliação."
        emptyText="Abra uma contagem pela estação de leitura, na operação Conciliação física."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(ch) => list.update(ch, false)}
      />
    </div>
  );
}

interface ResolutionDraft {
  decision: Decision | '';
  note: string;
}

/** TL-12-04 · detalhe da sessão: confronto por código e tratativa (supervisor). */
export function ReconciliationDetailPage() {
  const { id = '' } = useParams();
  const perms = usePermissions();
  const qc = useQueryClient();
  const toast = useToast();
  const depots = useScopeDepots();
  const branches = useBranches();
  const [drafts, setDrafts] = useState<Record<Id, ResolutionDraft>>({});
  const [reason, setReason] = useState('');
  const errors = useFormErrors('tratativa', ['reason', 'items']);
  const query = useQuery({ queryKey: [...RKEY, 'detail', id], queryFn: ({ signal }) => reconciliationsApi.get(id, signal) });
  const resolve = useMutation({
    mutationFn: (r: ReconciliationView) =>
      reconciliationsApi.resolve(r.id, r.version, {
        items: Object.entries(drafts)
          .filter(([, d]) => d.decision)
          .map(([itemId, d]) => ({ itemId, decision: d.decision as Decision, note: d.note.trim() || decisionLabel[d.decision as Decision] })),
        reason: reason.trim(),
      }),
    onSuccess: (r) => {
      qc.setQueryData([...RKEY, 'detail', id], r);
      void qc.invalidateQueries({ queryKey: RKEY });
      void qc.invalidateQueries({ queryKey: KEY });
      setDrafts({});
      setReason('');
      toast.success(r.status === 'resolved' ? 'Tratativa registrada; conciliação encerrada.' : 'Tratativa registrada.');
    },
    onError: (e) => errors.fromError(e),
  });
  if (query.isPending) return <LoadingState rows={6} />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  const r = query.data;
  const canResolve = perms.has('custodia.resolve') && r.status === 'open';
  const pending = r.items.filter((i) => i.result !== 'ok' && !i.decision);
  const columns: Column<ReconciliationItemView>[] = [
    { key: 'code', header: 'Código', wrap: true, render: (i) => (i.volumeId ? <Link className="lf-code" to={`/admin/operacao/custodia/volumes/${i.volumeId}`}>{i.scannedCode ?? 'volume esperado'}</Link> : <span className="lf-code">{i.scannedCode ?? '—'}</span>) },
    { key: 'result', header: 'Resultado', render: (i) => <StatusBadge {...scanResult[i.result]} /> },
    { key: 'decision', header: 'Tratativa', wrap: true, render: (i) => (i.decision ? `${decisionLabel[i.decision]}${i.resolution ? ` · ${i.resolution}` : ''}` : i.result === 'ok' ? '—' : 'Pendente') },
  ];
  const submit = () => {
    const e: Record<string, string> = {};
    if (!Object.values(drafts).some((d) => d.decision)) e.items = 'Escolha a tratativa de ao menos um item.';
    if (!reason.trim()) e.reason = 'Informe o motivo da tratativa.';
    if (errors.setLocal(e)) resolve.mutate(r);
  };
  return (
    <div className="lf-page">
      <PageHeader
        title={`Conciliação de ${formatDateTime(r.occurredAt)}`}
        crumbs={[{ label: 'Operação' }, { label: 'Conciliações', to: '/admin/operacao/custodia/conciliacoes' }, { label: 'Sessão' }]}
        description={
          <span className="lf-row">
            <StatusBadge {...reconciliationStatus[r.status]} />
            <span>
              {depotLabel(depots.data, r.depotId)} · {branchLabel(branches.data, r.branchId)}
            </span>
          </span>
        }
      />
      {r.unknownCount > 0 ? <Alert tone="warning">{r.unknownCount} leitura(s) não correspondem a nenhum volume conhecido.</Alert> : null}
      <section className="lf-panel" aria-labelledby="conciliacao-itens">
        <div className="lf-panel-header">
          <h2 id="conciliacao-itens">Confronto por código</h2>
        </div>
        <div className="lf-panel-body">
          <DataTable caption="Itens da conciliação" rowKey={(i) => i.id} rows={r.items} columns={columns} />
        </div>
      </section>
      {canResolve && pending.length > 0 ? (
        <section className="lf-panel" aria-labelledby="conciliacao-tratativa">
          <div className="lf-panel-header">
            <h2 id="conciliacao-tratativa">Tratativa ({pending.length} pendente(s))</h2>
          </div>
          <div className="lf-panel-body lf-stack">
            <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={{ reason: 'Motivo', items: 'Itens' }} />
            <p className="lf-hint">A baixa por perda depende do módulo de devoluções e perdas: mantenha o volume bloqueado até lá.</p>
            <div id={errors.id('items')} className="lf-stack-sm">
              {pending.map((i) => {
                const d = drafts[i.id] ?? { decision: '', note: '' };
                const set = (patch: Partial<ResolutionDraft>) => setDrafts({ ...drafts, [i.id]: { ...d, ...patch } });
                const name = i.scannedCode ?? (i.volumeId ? `volume ${shortId(i.volumeId)}` : 'leitura');
                return (
                  <fieldset key={i.id} className="lf-resolve-item">
                    <legend>
                      <span className="lf-code">{name}</span> · {scanResult[i.result].label}
                    </legend>
                    <SelectField
                      label={`Decisão para ${name}`}
                      placeholder="Sem tratativa agora"
                      value={d.decision}
                      onChange={(e) => set({ decision: e.target.value as Decision | '' })}
                      options={decisionsFor(i.result, !!i.volumeId).map((x) => ({ value: x, label: decisionLabel[x] }))}
                    />
                    <TextField label={`Observação para ${name}`} maxLength={500} value={d.note} onChange={(e) => set({ note: e.target.value })} />
                  </fieldset>
                );
              })}
              {errors.error('items') ? <span className="lf-field-error">{errors.error('items')}</span> : null}
            </div>
            <TextareaField id={errors.id('reason')} label="Motivo da tratativa" required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
            <div>
              <Button variant="primary" onClick={submit} loading={resolve.isPending}>
                Registrar tratativa
              </Button>
            </div>
            {resolve.error && !isApiError(resolve.error) ? <MutationError error={resolve.error} /> : null}
          </div>
        </section>
      ) : null}
      {r.status === 'open' && !perms.has('custodia.resolve') ? <p className="lf-hint">A tratativa das divergências é feita por supervisor.</p> : null}
      {r.reason ? <Alert tone="info" title="Motivo registrado">{r.reason}</Alert> : null}
    </div>
  );
}
