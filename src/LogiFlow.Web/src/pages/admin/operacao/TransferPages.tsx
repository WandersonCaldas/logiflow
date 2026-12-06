import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { adminAccessApi } from '../../../api/endpoints';
import { custodyApi, transfersApi, type CustodyView, type TransferDetail, type TransferDepotView, type TransferItemView, type TransferView } from '../../../api/custodia';
import type { Id } from '../../../api/types';
import { useAuth, usePermissions } from '../../../auth/session';
import { Button, ButtonLink } from '../../../components/Button';
import { DataTable, type Column } from '../../../components/DataTable';
import { ConfirmDialog } from '../../../components/Dialog';
import { Alert, ErrorState, LoadingState, StatusBadge } from '../../../components/feedback';
import { Checkbox, ErrorSummary, SelectField, TextField } from '../../../components/form';
import { FilterSelect, ListBody, PageHeader } from '../../../components/Page';
import { Icon } from '../../../components/Icon';
import { useToast } from '../../../components/toast';
import { formatDateTime } from '../../../lib/format';
import { useListParams } from '../../../lib/listParams';
import { useFormErrors } from '../../../lib/useFormErrors';
import { MutationError } from '../../shared/common';
import { fromLocalInput, toLocalInput, useBranches } from '../cadastros/shared';
import { useIdempotencyKey } from '../../operacao/shared';
import { ActionDialog } from './common';
import { FilterDate } from './routingShared';
import {
  DiscrepancyList,
  ScanCollector,
  splitReads,
  transferItemStatus,
  transferStatus,
  transferStatusOptions,
  useInScope,
  useScopeDepots,
  type ScanRead,
} from './custodiaShared';

const KEY = ['admin', 'transfers'] as const;

function useTransferDepots() {
  const perms = usePermissions();
  return useQuery({
    queryKey: [...KEY, 'depots'],
    queryFn: ({ signal }) => transfersApi.depots(signal),
    enabled: perms.has('expedicao.create-transfer'),
    staleTime: 60_000,
  });
}

const depotText = (list: TransferDepotView[] | undefined, id: Id) => {
  const d = list?.find((x) => x.depotId === id);
  return d ? `${d.branchCode} · ${d.depotCode} ${d.depotName}` : id.slice(0, 8);
};

/** Rótulo de depósito: catálogo de destinos quando disponível, senão os depósitos do alcance. */
function useDepotText() {
  const all = useTransferDepots();
  const scope = useScopeDepots();
  return (id: Id) => {
    if (all.data?.some((d) => d.depotId === id)) return depotText(all.data, id);
    const d = scope.data?.find((x) => x.id === id);
    return d ? `${d.code} · ${d.name}` : id.slice(0, 8);
  };
}

// ================================================================================================ TL-13-03

/** TL-13-03 · Transferências (`/admin/operacao/transferencias`): origem, destino, expedidos e recebidos. */
export function TransfersPage() {
  const perms = usePermissions();
  const branches = useBranches();
  const depotOf = useDepotText();
  const list = useListParams(['branchId', 'status', 'from', 'to'], { sort: '-createdAt' });
  const f = list.filters;
  const query = useQuery({
    queryKey: [...KEY, list.page, list.pageSize, list.sort, f],
    queryFn: ({ signal }) => transfersApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, branchId: f.branchId, status: f.status, from: f.from, to: f.to }, signal),
    placeholderData: keepPreviousData,
  });
  const columns: Column<TransferView>[] = [
    { key: 'number', header: 'Protocolo', sortKey: 'number', wrap: true, render: (t) => <Link to={`/admin/operacao/transferencias/${t.id}`}>{t.number}</Link> },
    { key: 'from', header: 'Origem', wrap: true, render: (t) => depotOf(t.fromDepotId) },
    { key: 'to', header: 'Destino', wrap: true, render: (t) => depotOf(t.toDepotId) },
    { key: 'sent', header: 'Expedidos', align: 'right', render: (t) => `${t.sent} de ${t.expected}` },
    { key: 'received', header: 'Recebidos', align: 'right', render: (t) => t.received },
    { key: 'sentAt', header: 'Saída', sortKey: 'sentAt', muted: true, render: (t) => formatDateTime(t.sentAt) },
    { key: 'status', header: 'Situação', sortKey: 'status', render: (t) => <StatusBadge {...transferStatus[t.status]} /> },
  ];
  return (
    <div className="lf-page">
      <PageHeader
        title="Transferências"
        crumbs={[{ label: 'Operação' }, { label: 'Transferências' }]}
        count={query.data?.total}
        description="Movimentação de volumes entre depósitos: a origem embarca e a filial de destino recebe."
        actions={
          perms.has('expedicao.create-transfer') ? (
            <ButtonLink variant="primary" to="/admin/operacao/transferencias/novo">
              <Icon name="plus" />
              Nova transferência
            </ButtonLink>
          ) : null
        }
      />
      <ListBody
        query={query}
        filters={
          <>
            <FilterSelect label="Filial (origem ou destino)" value={f.branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={(branches.data ?? []).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} />
            <FilterSelect label="Situação" value={f.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={transferStatusOptions} />
            <FilterDate label="De" value={f.from ?? ''} onChange={(v) => list.update({ from: v })} />
            <FilterDate label="Até" value={f.to ?? ''} onChange={(v) => list.update({ to: v })} />
          </>
        }
        activeFilters={Object.keys(f).length}
        table={{ caption: 'Transferências', columns, rowKey: (t) => t.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhuma transferência."
        emptyText="Crie uma transferência para mover volumes de um depósito para outro."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(ch) => list.update(ch, false)}
      />
    </div>
  );
}

// ================================================================================================ TL-13-04 /novo

const NEW_LABELS = { fromDepotId: 'Depósito de origem', toDepotId: 'Depósito de destino', responsibleId: 'Responsável', volumeIds: 'Volumes' };

/** TL-13-04 · nova transferência: depósitos, responsável e volumes (seleção ou leitura). */
export function TransferNewPage() {
  const perms = usePermissions();
  const auth = useAuth();
  const navigate = useNavigate();
  const qc = useQueryClient();
  const scope = useScopeDepots();
  const destinations = useTransferDepots();
  const errors = useFormErrors('nova-transferencia', Object.keys(NEW_LABELS));
  const [key, renewKey] = useIdempotencyKey();
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const me = auth.context?.membershipId ?? '';
  const [responsible, setResponsible] = useState(me);
  const [selected, setSelected] = useState<Id[]>([]);
  const [reads, setReads] = useState<ScanRead[]>([]);
  const users = useQuery({
    queryKey: ['admin', 'users', 'options'],
    queryFn: ({ signal }) => adminAccessApi.listUsers({ pageSize: 100, status: 'active' }, signal),
    select: (p) => p.items,
    enabled: perms.has('acesso.read'),
  });
  const available = useQuery({
    queryKey: [...KEY, 'available', from],
    queryFn: ({ signal }) => custodyApi.list({ depotId: from, state: 'at-depot', blocked: false, pageSize: 100, sort: 'code' }, signal),
    enabled: !!from,
  });
  const create = useMutation({
    mutationFn: () => transfersApi.create({ fromDepotId: from, toDepotId: to, responsibleId: responsible, volumeIds: selected }, key),
    onSuccess: (t) => {
      renewKey();
      void qc.invalidateQueries({ queryKey: KEY });
      navigate(`/admin/operacao/transferencias/${t.id}`);
    },
    onError: (e) => errors.fromError(e),
  });
  const rows = available.data?.items ?? [];
  const onReads = (next: ScanRead[]) => {
    // Leitura seleciona o volume da lista do depósito de origem.
    const added = next.length > reads.length ? next[0] : undefined;
    if (added) {
      const v = rows.find((r) => r.code === added.code);
      if (v && !selected.includes(v.id)) setSelected([...selected, v.id]);
    }
    setReads(next);
  };
  const unknown = reads.filter((r) => !rows.some((v) => v.code === r.code)).map((r) => r.code);
  const submit = () => {
    const e: Record<string, string> = {};
    if (!from) e.fromDepotId = 'Selecione o depósito de origem.';
    if (!to) e.toDepotId = 'Selecione o depósito de destino.';
    else if (to === from) e.toDepotId = 'O destino deve ser diferente da origem.';
    if (!responsible) e.responsibleId = 'Informe o responsável.';
    if (selected.length === 0) e.volumeIds = 'Selecione ao menos um volume.';
    if (errors.setLocal(e)) create.mutate();
  };
  const columns: Column<CustodyView>[] = [
    {
      key: 'select',
      header: 'Selecionar',
      hideHeader: true,
      render: (v) => (
        <Checkbox
          label={<span className="lf-visually-hidden">Incluir {v.code}</span>}
          checked={selected.includes(v.id)}
          onChange={(e) => setSelected(e.target.checked ? [...selected, v.id] : selected.filter((x) => x !== v.id))}
        />
      ),
    },
    { key: 'code', header: 'Volume', render: (v) => <span className="lf-code">{v.code}</span> },
    { key: 'shipment', header: 'Encomenda', render: (v) => v.shipmentTrackingCode ?? v.shipmentId.slice(0, 8) },
    { key: 'label', header: 'Posição', muted: true, render: (v) => v.sortingLabel ?? '—' },
  ];
  const userOptions = users.data
    ? users.data.filter((u) => u.active).map((u) => ({ value: u.id, label: u.id === me ? `${u.name} (você)` : u.name }))
    : [{ value: me, label: 'Você' }];
  return (
    <div className="lf-page">
      <PageHeader
        title="Nova transferência"
        crumbs={[{ label: 'Operação' }, { label: 'Transferências', to: '/admin/operacao/transferencias' }, { label: 'Nova' }]}
        description="Os volumes ficam reservados até o embarque; a relação A4 é emitida na saída."
      />
      <section className="lf-panel" aria-labelledby="transferencia-dados">
        <div className="lf-panel-body lf-stack">
          <h2 id="transferencia-dados" className="lf-section-title">
            Origem, destino e responsável
          </h2>
          <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={NEW_LABELS} />
          <div className="lf-grid-2">
            <SelectField
              id={errors.id('fromDepotId')}
              label="Depósito de origem"
              required
              placeholder="Selecione"
              value={from}
              onChange={(e) => {
                setFrom(e.target.value);
                setSelected([]);
                setReads([]);
              }}
              options={(scope.data ?? []).map((d) => ({ value: d.id, label: `${d.code} · ${d.name}` }))}
              error={errors.error('fromDepotId')}
            />
            <SelectField
              id={errors.id('toDepotId')}
              label="Depósito de destino"
              required
              placeholder="Selecione"
              value={to}
              onChange={(e) => setTo(e.target.value)}
              options={(destinations.data ?? []).filter((d) => d.depotId !== from).map((d) => ({ value: d.depotId, label: `${d.branchName} · ${d.depotCode} ${d.depotName}` }))}
              error={errors.error('toDepotId')}
            />
          </div>
          <SelectField id={errors.id('responsibleId')} label="Responsável" required value={responsible} onChange={(e) => setResponsible(e.target.value)} options={userOptions} error={errors.error('responsibleId')} />
        </div>
      </section>
      <section className="lf-panel" aria-labelledby="transferencia-volumes">
        <div className="lf-panel-body lf-stack">
          <h2 id="transferencia-volumes" className="lf-section-title">
            Volumes ({selected.length} selecionado(s))
          </h2>
          {!from ? (
            <p className="lf-hint">Selecione o depósito de origem para listar os volumes disponíveis.</p>
          ) : available.isPending ? (
            <LoadingState rows={3} />
          ) : available.isError ? (
            <ErrorState error={available.error} onRetry={() => void available.refetch()} />
          ) : (
            <>
              <ScanCollector reads={reads} onChange={onReads} allowDamaged={false} label="Ler código para incluir" />
              {unknown.length > 0 ? <Alert tone="warning">Fora do depósito de origem ou bloqueado: {unknown.join(', ')}.</Alert> : null}
              {rows.length === 0 ? (
                <p className="lf-hint">Nenhum volume disponível neste depósito.</p>
              ) : (
                <div id={errors.id('volumeIds')}>
                  <DataTable caption="Volumes disponíveis no depósito de origem" rowKey={(v) => v.id} rows={rows} columns={columns} />
                </div>
              )}
              {errors.error('volumeIds') ? <span className="lf-field-error">{errors.error('volumeIds')}</span> : null}
            </>
          )}
          <div>
            <Button variant="primary" onClick={submit} loading={create.isPending}>
              Criar transferência
            </Button>
          </div>
        </div>
      </section>
    </div>
  );
}

// ================================================================================================ TL-13-04 ficha

/** TL-13-04 · ficha: embarque e chegada com leitura, divergências, relação A4 e cancelamento antes da saída. */
export function TransferDetailPage() {
  const { id = '' } = useParams();
  const perms = usePermissions();
  const qc = useQueryClient();
  const toast = useToast();
  const inScope = useInScope();
  const depotOf = useDepotText();
  const [action, setAction] = useState<'ship' | 'receive' | 'resolve' | 'cancel'>();
  const query = useQuery({ queryKey: [...KEY, 'detail', id], queryFn: ({ signal }) => transfersApi.get(id, signal) });
  const set = (t: TransferDetail) => {
    qc.setQueryData([...KEY, 'detail', id], t);
    void qc.invalidateQueries({ queryKey: KEY });
  };
  const cancel = useMutation({
    mutationFn: ({ t, reason }: { t: TransferDetail; reason: string }) => transfersApi.cancel(t.id, t.version, reason),
    onSuccess: (t) => {
      set(t);
      setAction(undefined);
      toast.success('Transferência cancelada; os volumes voltaram a ficar livres.');
    },
  });
  const download = useMutation({ mutationFn: (t: TransferDetail) => transfersApi.download(t) });
  if (query.isPending) return <LoadingState rows={6} />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  const t = query.data;
  const origin = inScope(t.fromBranchId);
  const destination = inScope(t.toBranchId);
  const arriving = t.status === 'in-transit' || t.status === 'partial';
  const can = {
    ship: perms.has('expedicao.ship-transfer') && origin && t.status === 'prepared',
    receive: perms.has('expedicao.receive-transfer') && destination && arriving,
    resolve: perms.has('expedicao.receive-transfer') && perms.has('custodia.resolve') && destination && arriving,
    cancel: perms.has('expedicao.cancel-transfer') && origin && t.status === 'prepared',
    download: perms.has('expedicao.download-transfer') && t.fileReady,
  };
  const columns: Column<TransferItemView>[] = [
    { key: 'code', header: 'Volume', render: (i) => <Link className="lf-code" to={`/admin/operacao/custodia/volumes/${i.volumeId}`}>{i.code}</Link> },
    { key: 'status', header: 'Situação', render: (i) => <StatusBadge {...transferItemStatus[i.status]} /> },
    { key: 'receivedAt', header: 'Chegada', muted: true, render: (i) => formatDateTime(i.receivedAt) },
    { key: 'resolution', header: 'Tratativa', wrap: true, muted: true, render: (i) => i.resolution ?? '—' },
  ];
  const reload = () => void query.refetch();
  return (
    <div className="lf-page">
      <PageHeader
        title={`Transferência ${t.number}`}
        crumbs={[{ label: 'Operação' }, { label: 'Transferências', to: '/admin/operacao/transferencias' }, { label: t.number }]}
        description={
          <span className="lf-row">
            <StatusBadge {...transferStatus[t.status]} />
            <span>
              {depotOf(t.fromDepotId)} → {depotOf(t.toDepotId)}
            </span>
          </span>
        }
      />
      {t.status === 'canceled' && t.reason ? <Alert tone="info" title="Transferência cancelada">{t.reason}</Alert> : null}
      {t.discrepancies.length > 0 ? (
        <Alert tone="warning" title="Divergências da última leitura">
          <DiscrepancyList items={t.discrepancies} />
        </Alert>
      ) : null}
      {download.error ? <MutationError error={download.error} onReload={reload} /> : null}
      <div className="lf-detail">
        <div className="lf-detail-main">
          <section className="lf-panel" aria-labelledby="transferencia-itens">
            <div className="lf-panel-header">
              <h2 id="transferencia-itens">Relação de volumes</h2>
            </div>
            <div className="lf-panel-body">
              <DataTable caption="Volumes da transferência" rowKey={(i) => i.volumeId} rows={t.items} columns={columns} />
            </div>
          </section>
        </div>
        <aside className="lf-detail-side" aria-label="Resumo e ações da transferência">
          <section className="lf-panel lf-actions-panel" aria-labelledby="transferencia-acoes">
            <div className="lf-panel-header">
              <h2 id="transferencia-acoes">Ações</h2>
            </div>
            <div className="lf-panel-body">
              {can.ship ? (
                <Button variant="primary" onClick={() => setAction('ship')}>
                  <Icon name="scan" />
                  Embarcar
                </Button>
              ) : null}
              {can.receive ? (
                <Button variant="primary" onClick={() => setAction('receive')}>
                  <Icon name="scan" />
                  Receber chegada
                </Button>
              ) : null}
              {can.resolve ? (
                <Button variant="secondary" onClick={() => setAction('resolve')}>
                  Tratar faltantes
                </Button>
              ) : null}
              {can.download ? (
                <Button variant="secondary" onClick={() => download.mutate(t)} loading={download.isPending}>
                  <Icon name="printer" />
                  Imprimir relação
                </Button>
              ) : null}
              {can.cancel ? (
                <Button variant="danger" onClick={() => { cancel.reset(); setAction('cancel'); }}>
                  Cancelar transferência
                </Button>
              ) : null}
              {!can.ship && !can.receive && !can.resolve && !can.download && !can.cancel ? <p className="lf-hint">Nenhuma ação disponível para a situação atual, a sua filial ou o seu perfil.</p> : null}
            </div>
          </section>
          <section className="lf-panel" aria-labelledby="transferencia-resumo">
            <div className="lf-panel-header">
              <h2 id="transferencia-resumo">Resumo</h2>
            </div>
            <div className="lf-panel-body">
              <dl className="lf-dl">
                <div>
                  <dt>Expedidos</dt>
                  <dd>
                    {t.sent} de {t.expected}
                  </dd>
                </div>
                <div>
                  <dt>Recebidos</dt>
                  <dd>{t.received}</dd>
                </div>
                <div>
                  <dt>Saída</dt>
                  <dd>{formatDateTime(t.sentAt)}</dd>
                </div>
                <div>
                  <dt>Encerramento</dt>
                  <dd>{formatDateTime(t.closedAt)}</dd>
                </div>
              </dl>
            </div>
          </section>
        </aside>
      </div>
      {action === 'ship' || action === 'receive' ? <ReadDialog transfer={t} mode={action} onClose={() => setAction(undefined)} onDone={set} /> : null}
      {action === 'resolve' ? <ResolveMissingDialog transfer={t} onClose={() => setAction(undefined)} onDone={set} /> : null}
      <ConfirmDialog
        open={action === 'cancel'}
        onCancel={() => setAction(undefined)}
        onConfirm={(reason) => cancel.mutate({ t, reason })}
        title="Cancelar transferência"
        confirmLabel="Cancelar transferência"
        danger
        requireReason
        busy={cancel.isPending}
        error={cancel.error ? <MutationError error={cancel.error} onReload={reload} /> : undefined}
      >
        <p>A reserva dos volumes é liberada. A transferência permanece no histórico como cancelada.</p>
      </ConfirmDialog>
    </div>
  );
}

const READ_LABELS = { scannedCodes: 'Leituras', occurredAt: 'Momento' };

/** EP-13-11 (embarque, leitura exata) e EP-13-12 (chegada, parcial válida). */
function ReadDialog({ transfer, mode, onClose, onDone }: { transfer: TransferDetail; mode: 'ship' | 'receive'; onClose: () => void; onDone: (t: TransferDetail) => void }) {
  const toast = useToast();
  const errors = useFormErrors(`transferencia-${mode}`, Object.keys(READ_LABELS));
  const [reads, setReads] = useState<ScanRead[]>([]);
  const [occurred, setOccurred] = useState(() => toLocalInput(new Date().toISOString()));
  const expected = transfer.items.filter((i) => (mode === 'ship' ? i.status === 'planned' : i.status === 'in-transit')).map((i) => i.code);
  const m = useMutation({
    mutationFn: () => {
      const body = { scannedCodes: splitReads(reads).scannedCodes, occurredAt: fromLocalInput(occurred) };
      return mode === 'ship' ? transfersApi.ship(transfer.id, transfer.version, body) : transfersApi.receive(transfer.id, transfer.version, body);
    },
    onSuccess: (t) => {
      onDone(t);
      toast.success(mode === 'ship' ? 'Embarque registrado; relação A4 emitida.' : `${t.received} volume(s) recebido(s) no destino.`);
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = {};
    if (reads.length === 0) e.scannedCodes = 'Leia ao menos um código.';
    if (!fromLocalInput(occurred)) e.occurredAt = 'Informe o momento.';
    else if (new Date(fromLocalInput(occurred)) > new Date(Date.now() + 5 * 60_000)) e.occurredAt = 'O momento não pode estar no futuro.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog
      title={mode === 'ship' ? 'Embarcar transferência' : 'Receber chegada'}
      description={transfer.number}
      confirm={mode === 'ship' ? 'Confirmar embarque' : 'Registrar chegada'}
      busy={m.isPending}
      onClose={onClose}
      onConfirm={submit}
      wide
    >
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={READ_LABELS} />
      <p className="lf-hint">
        {mode === 'ship' ? 'O embarque exige a leitura exata da relação: nem faltante, nem excedente.' : 'A chegada pode ser parcial; o excedente não ganha posse e aparece como divergência.'}
      </p>
      <div id={errors.id('scannedCodes')}>
        <ScanCollector reads={reads} onChange={setReads} allowDamaged={false} expected={expected} disabled={m.isPending} />
        {errors.error('scannedCodes') ? <span className="lf-field-error">{errors.error('scannedCodes')}</span> : null}
      </div>
      <TextField id={errors.id('occurredAt')} label={mode === 'ship' ? 'Momento do embarque' : 'Momento da chegada'} type="datetime-local" required value={occurred} onChange={(e) => setOccurred(e.target.value)} error={errors.error('occurredAt')} />
    </ActionDialog>
  );
}

const RESOLVE_LABELS = { discrepancies: 'Faltantes', note: 'Observação' };

/** EP-13-12 · faltante tratado por supervisor: o item encerra com divergência e o volume fica bloqueado. */
function ResolveMissingDialog({ transfer, onClose, onDone }: { transfer: TransferDetail; onClose: () => void; onDone: (t: TransferDetail) => void }) {
  const toast = useToast();
  const errors = useFormErrors('transferencia-faltantes', Object.keys(RESOLVE_LABELS));
  const pending = transfer.items.filter((i) => i.status === 'in-transit');
  const [chosen, setChosen] = useState<Id[]>([]);
  const [note, setNote] = useState('');
  const m = useMutation({
    mutationFn: () =>
      transfersApi.receive(transfer.id, transfer.version, {
        scannedCodes: [],
        occurredAt: new Date().toISOString(),
        discrepancies: chosen.map((volumeId) => ({ volumeId, decision: 'keep-blocked', note: note.trim() })),
      }),
    onSuccess: (t) => {
      onDone(t);
      toast.success('Faltantes tratados: volumes mantidos bloqueados para apuração.');
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = {};
    if (chosen.length === 0) e.discrepancies = 'Selecione ao menos um volume faltante.';
    if (!note.trim()) e.note = 'Descreva a apuração.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Tratar faltantes" description={transfer.number} confirm="Manter bloqueados e encerrar" busy={m.isPending} onClose={onClose} onConfirm={submit} danger>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={RESOLVE_LABELS} />
      <p>Os volumes escolhidos encerram a transferência com divergência e ficam bloqueados. A baixa por perda segue o módulo de devoluções e perdas.</p>
      <fieldset className="lf-fieldset" id={errors.id('discrepancies')}>
        <legend>Faltantes</legend>
        {pending.map((i) => (
          <Checkbox key={i.volumeId} label={<span className="lf-code">{i.code}</span>} checked={chosen.includes(i.volumeId)} onChange={(e) => setChosen(e.target.checked ? [...chosen, i.volumeId] : chosen.filter((x) => x !== i.volumeId))} />
        ))}
        {errors.error('discrepancies') ? <span className="lf-field-error">{errors.error('discrepancies')}</span> : null}
      </fieldset>
      <TextField id={errors.id('note')} label="Observação" required maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} error={errors.error('note')} />
    </ActionDialog>
  );
}
