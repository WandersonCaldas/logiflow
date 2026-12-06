import { useState } from 'react';
import { Link, useParams } from 'react-router';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { deliveriesApi, proofsApi, type AttemptView, type DeliveryDetail, type DeliveryView, type ProofKind, type ProofMethod, type ProofView } from '../../../api/entregas';
import { reasonsApi } from '../../../api/cadastros';
import { isStale } from '../../../api/problem';
import type { Id } from '../../../api/types';
import { usePermissions } from '../../../auth/session';
import { Attachments } from '../../../components/Attachments';
import { Button, ButtonLink } from '../../../components/Button';
import type { Column } from '../../../components/DataTable';
import { ConfirmDialog } from '../../../components/Dialog';
import { Alert, ErrorState, LoadingState, StatusBadge } from '../../../components/feedback';
import { ErrorSummary, SelectField, TextField, TextareaField } from '../../../components/form';
import { FilterSelect, ListBody, PageHeader } from '../../../components/Page';
import { Icon } from '../../../components/Icon';
import { useToast } from '../../../components/toast';
import { formatDateTime } from '../../../lib/format';
import { useListParams } from '../../../lib/listParams';
import { useFormErrors } from '../../../lib/useFormErrors';
import { MutationError } from '../../shared/common';
import { branchLabel, fromLocalInput, useBranches } from '../cadastros/shared';
import { flagLabels, formatWindow, holderKind, shortId, trackingState, trackingStateOptions, useIdempotencyKey } from '../../operacao/shared';
import {
  attemptOutcome,
  checkOccurred,
  nowLocal,
  options,
  proofKind,
  proofMethod,
  proofStatus,
  volumeCodes,
  VolumePicker,
  VolumeStateBadge,
  type PickableVolume,
} from '../../operacao/entregasShared';
import { ActionDialog, clientLabel, useClientOptions, useFleetOptions } from './common';
import { IncidentOpenDialog, LossCreateDialog, RedeliveryRequestDialog, ReturnRequestDialog } from './PosEntregaPages';

const LIST_KEY = ['admin', 'deliveries'] as const;
const PROOFS_KEY = ['admin', 'proofs'] as const;

function StaleAware({ error, onReload }: { error: unknown; onReload: () => void }) {
  return <MutationError error={isStale(error) ? error : null} onReload={onReload} />;
}

// ================================================================================================ lista

const statusOptions = [{ value: 'pending', label: 'Pendentes' }, ...trackingStateOptions.filter((o) => o.value !== 'requested' && o.value !== 'canceled')];

/** TL-16-01 · Entregas (`/admin/operacao/entregas`): encomendas aceitas com execução, posse e tentativas. */
export function DeliveriesPage() {
  const list = useListParams(['status', 'branchId', 'clientId', 'courierId'], { sort: 'dueAt' });
  const branches = useBranches();
  const clients = useClientOptions();
  const { couriers } = useFleetOptions(list.filters.branchId, !!list.filters.branchId);
  const query = useQuery({
    queryKey: [...LIST_KEY, list.page, list.pageSize, list.sort, list.filters],
    queryFn: ({ signal }) => deliveriesApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, ...list.filters }, signal),
    placeholderData: keepPreviousData,
  });
  const columns: Column<DeliveryView>[] = [
    { key: 'ref', header: 'Pedido', sortKey: 'ref', wrap: true, render: (d) => <Link to={`/admin/operacao/entregas/${d.id}`}>{d.ref}</Link> },
    { key: 'tracking', header: 'Rastreio', render: (d) => <span className="lf-code">{d.trackingCode}</span> },
    { key: 'client', header: 'Cliente', wrap: true, render: (d) => clientLabel(clients.data, d.clientId) },
    { key: 'city', header: 'Destino', wrap: true, render: (d) => d.destinationCity },
    { key: 'due', header: 'Prazo', sortKey: 'dueAt', muted: true, render: (d) => formatDateTime(d.dueAt) },
    { key: 'volumes', header: 'Volumes', align: 'right', render: (d) => `${d.counts.delivered}/${d.counts.expected}` },
    { key: 'attempts', header: 'Tentativas', align: 'right', render: (d) => d.attempts },
    {
      key: 'status',
      header: 'Situação',
      sortKey: 'trackingState',
      wrap: true,
      render: (d) => (
        <span className="lf-row">
          <StatusBadge {...trackingState[d.trackingState]} />
          {d.flags.map((f) => (flagLabels[f] ? <StatusBadge key={f} {...flagLabels[f]} /> : null))}
        </span>
      ),
    },
  ];
  return (
    <div className="lf-page">
      <PageHeader title="Entregas" crumbs={[{ label: 'Operação' }, { label: 'Entregas' }]} count={query.data?.total} description="Resultado por volume, comprovante, tentativas sem sucesso e compensações." />
      <ListBody
        query={query}
        filters={
          <>
            <FilterSelect label="Situação" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={statusOptions} />
            <FilterSelect label="Filial" value={list.filters.branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value, courierId: undefined })} placeholder="Todas" options={(branches.data ?? []).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} />
            <FilterSelect label="Cliente" value={list.filters.clientId ?? ''} onChange={(e) => list.update({ clientId: e.target.value })} placeholder="Todos" options={(clients.data ?? []).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))} />
            {list.filters.branchId ? (
              <FilterSelect label="Entregador" value={list.filters.courierId ?? ''} onChange={(e) => list.update({ courierId: e.target.value })} placeholder="Todos" options={(couriers.data ?? []).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))} />
            ) : null}
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Entregas', columns, rowKey: (d) => d.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhuma entrega encontrada."
        emptyText="Encomendas aceitas aparecem aqui para registro do resultado."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
    </div>
  );
}

// ================================================================================================ diálogos de entrega

const FINISH_LABELS = { volumeIds: 'Volumes entregues', courierId: 'Entregador', occurredAt: 'Momento da entrega', proofId: 'Comprovante', directReason: 'Motivo da entrega direta' };

/** EP-16-03 · resultado de sucesso por volume, com comprovante validado e posse do entregador. */
function FinishDialog({ d, onClose, onReload }: { d: DeliveryDetail; onClose: () => void; onReload: () => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  const perms = usePermissions();
  const errors = useFormErrors('concluir-entrega', Object.keys(FINISH_LABELS));
  const [key, renewKey] = useIdempotencyKey();
  const { couriers } = useFleetOptions(d.branchId, true);
  const stop = d.activeStop ?? undefined;
  const [volumes, setVolumes] = useState<Id[]>(() => d.volumes.filter((v) => v.state === 'with-courier').map((v) => v.id));
  const [courierId, setCourierId] = useState(stop?.courierId ?? d.courierId ?? '');
  const [occurred, setOccurred] = useState(nowLocal);
  const [proofId, setProofId] = useState('');
  const [directReason, setDirectReason] = useState('');
  const [creatingProof, setCreatingProof] = useState(false);
  const proofs = useQuery({
    queryKey: [...PROOFS_KEY, 'linkable', d.id],
    queryFn: ({ signal }) => proofsApi.list({ shipmentId: d.id, status: 'validated', pageSize: 50, sort: '-createdAt' }, signal),
    select: (p) => p.items.filter((x) => x.kind === 'delivery'),
  });
  const picked = d.volumes.filter((v) => volumes.includes(v.id));
  const onStop = !!stop && courierId === stop.courierId && picked.length > 0 && picked.every((v) => stop.volumeIds.includes(v.id));
  const atDepot = picked.find((v) => v.state === 'at-depot');
  const direct = !onStop;
  const m = useMutation({
    mutationFn: () =>
      deliveriesApi.finish(
        d.id,
        d.version,
        {
          volumeIds: volumes,
          courierId,
          stopId: onStop ? stop.stopId : null,
          occurredAt: fromLocalInput(occurred),
          proofId: proofId || null,
          directReason: direct ? directReason.trim() || undefined : undefined,
          directDepotId: direct && atDepot?.holder.id ? atDepot.holder.id : null,
        },
        key,
      ),
    onSuccess: (r) => {
      renewKey();
      toast.success(r.counts.pending === 0 ? 'Entrega concluída.' : 'Entrega parcial registrada.');
      void qc.invalidateQueries({ queryKey: LIST_KEY });
      void qc.invalidateQueries({ queryKey: PROOFS_KEY });
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const blocked = (v: PickableVolume) => {
    if (v.state === 'with-courier') return undefined;
    if (v.state === 'at-depot' && d.directAllowed && perms.has('entregas.reverse')) return undefined;
    if (v.state === 'at-depot') return 'No depósito: entrega direta exige supervisão.';
    return `Sem posse para entrega (${v.holder ? holderKind[v.holder.kind] : v.state}).`;
  };
  const submit = () => {
    const e: Record<string, string> = checkOccurred(occurred);
    if (volumes.length === 0) e.volumeIds = 'Escolha os volumes entregues.';
    if (!courierId) e.courierId = 'Escolha o entregador.';
    if (!proofId) e.proofId = 'Escolha o comprovante validado.';
    if (direct && !directReason.trim()) e.directReason = 'Fora da parada em execução: informe o motivo da entrega direta.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Registrar entrega" description={`${d.ref} · ${d.destinationName}`} confirm="Registrar entrega" busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={FINISH_LABELS} />
      <StaleAware error={m.error} onReload={onReload} />
      <VolumePicker id={errors.id('volumeIds')} legend="Volumes entregues" volumes={d.volumes} value={volumes} onChange={setVolumes} blocked={blocked} error={errors.error('volumeIds')} />
      <div className="lf-grid-2">
        <SelectField id={errors.id('courierId')} label="Entregador" required value={courierId} onChange={(e) => setCourierId(e.target.value)} placeholder={couriers.isPending ? 'Carregando…' : 'Selecione'} options={(couriers.data ?? []).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))} error={errors.error('courierId')} />
        <TextField id={errors.id('occurredAt')} label="Momento da entrega" type="datetime-local" required value={occurred} onChange={(e) => setOccurred(e.target.value)} error={errors.error('occurredAt')} />
      </div>
      <SelectField
        id={errors.id('proofId')}
        label="Comprovante validado"
        required
        value={proofId}
        onChange={(e) => setProofId(e.target.value)}
        placeholder={proofs.isPending ? 'Carregando…' : proofs.data?.length ? 'Selecione' : 'Nenhum comprovante validado'}
        options={(proofs.data ?? []).map((p) => ({ value: p.id, label: `Revisão ${p.revision} · ${p.receiverName} · ${proofMethod[p.method]} · ${formatDateTime(p.occurredAt)}` }))}
        hint={`Exigido pelo serviço: ${d.requiredProofKinds.map((k) => proofMethod[k as ProofMethod] ?? k).join(', ') || 'qualquer método'}.`}
        error={errors.error('proofId')}
      />
      {perms.has('comprovantes.create') ? (
        <div>
          <Button size="sm" variant="secondary" onClick={() => setCreatingProof(true)}>
            <Icon name="plus" />
            Novo comprovante
          </Button>
        </div>
      ) : null}
      {onStop ? (
        <Alert tone="info">Parada {stop.ordinal} do romaneio {stop.manifestNumber}: o resultado também fecha a parada quando todos os volumes tiverem desfecho.</Alert>
      ) : (
        <>
          <Alert tone="warning">
            Sem parada em execução que cubra estes volumes com este entregador: é uma entrega direta, que exige supervisão{atDepot ? ' e transfere a posse do depósito ao entregador antes da entrega' : ''}.
          </Alert>
          <TextareaField id={errors.id('directReason')} label="Motivo da entrega direta" required maxLength={1000} value={directReason} onChange={(e) => setDirectReason(e.target.value)} error={errors.error('directReason')} />
        </>
      )}
      {creatingProof ? (
        <ProofCreateDialog
          shipmentId={d.id}
          trackingCode={d.trackingCode}
          kind="delivery"
          onClose={() => setCreatingProof(false)}
          onCreated={(p) => {
            if (p.status === 'validated') setProofId(p.id);
            void proofs.refetch();
          }}
        />
      ) : null}
    </ActionDialog>
  );
}

const FAIL_LABELS = { volumeIds: 'Volumes', courierId: 'Entregador', occurredAt: 'Momento da tentativa', reasonCode: 'Motivo', evidenceIds: 'Evidências', notes: 'Observações' };

/** EP-16-05 · tentativa sem sucesso (motivo do M25; abre ou atualiza a ocorrência do mesmo motivo e volumes). */
function FailDialog({ d, onClose, onReload }: { d: DeliveryDetail; onClose: () => void; onReload: () => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  const errors = useFormErrors('insucesso-entrega', Object.keys(FAIL_LABELS));
  const [key, renewKey] = useIdempotencyKey();
  const { couriers } = useFleetOptions(d.branchId, true);
  const stop = d.activeStop ?? undefined;
  const [volumes, setVolumes] = useState<Id[]>(() => d.volumes.filter((v) => v.state === 'with-courier').map((v) => v.id));
  const [courierId, setCourierId] = useState(stop?.courierId ?? d.courierId ?? '');
  const [occurred, setOccurred] = useState(nowLocal);
  const [reasonCode, setReasonCode] = useState('');
  const [evidence, setEvidence] = useState<Id[]>([]);
  const [notes, setNotes] = useState('');
  const reasons = useQuery({
    queryKey: ['admin', 'reasons', 'delivery-failure'],
    queryFn: ({ signal }) => reasonsApi.list({ pageSize: 100, active: true, sort: 'code' }, signal),
    select: (p) => p.items.filter((r) => r.category === 'delivery' || r.category === 'return'),
    staleTime: 60_000,
  });
  const reason = reasons.data?.find((r) => r.code === reasonCode);
  const picked = d.volumes.filter((v) => volumes.includes(v.id));
  const onStop = !!stop && courierId === stop.courierId && picked.length > 0 && picked.every((v) => stop.volumeIds.includes(v.id));
  const m = useMutation({
    mutationFn: () =>
      deliveriesApi.fail(
        d.id,
        d.version,
        { volumeIds: volumes, courierId, stopId: onStop ? stop.stopId : null, occurredAt: fromLocalInput(occurred), reasonCode, evidenceIds: evidence, notes: notes.trim() || undefined },
        key,
      ),
    onSuccess: () => {
      renewKey();
      toast.success('Tentativa sem sucesso registrada; ocorrência aberta ou atualizada.');
      void qc.invalidateQueries({ queryKey: LIST_KEY });
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const blocked = (v: PickableVolume) =>
    v.state === 'with-courier' || (v.state === 'at-depot' && v.holder?.kind === 'depot') ? undefined : `Sem posse do entregador (${v.holder ? holderKind[v.holder.kind] : v.state}).`;
  const submit = () => {
    const e: Record<string, string> = checkOccurred(occurred);
    if (volumes.length === 0) e.volumeIds = 'Escolha os volumes da tentativa.';
    if (!courierId) e.courierId = 'Escolha o entregador.';
    if (!reasonCode) e.reasonCode = 'Escolha o motivo.';
    if (reason?.requiresEvidence && evidence.length === 0) e.evidenceIds = 'O motivo exige evidência anexada.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Registrar tentativa sem sucesso" description={`${d.ref} · tentativas ${d.attempts} de ${d.attemptLimit}`} confirm="Registrar insucesso" busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={FAIL_LABELS} />
      <StaleAware error={m.error} onReload={onReload} />
      <VolumePicker id={errors.id('volumeIds')} legend="Volumes da tentativa" volumes={d.volumes} value={volumes} onChange={setVolumes} blocked={blocked} error={errors.error('volumeIds')} />
      <div className="lf-grid-2">
        <SelectField id={errors.id('courierId')} label="Entregador" required value={courierId} onChange={(e) => setCourierId(e.target.value)} placeholder={couriers.isPending ? 'Carregando…' : 'Selecione'} options={(couriers.data ?? []).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))} error={errors.error('courierId')} />
        <TextField id={errors.id('occurredAt')} label="Momento da tentativa" type="datetime-local" required value={occurred} onChange={(e) => setOccurred(e.target.value)} error={errors.error('occurredAt')} />
      </div>
      <SelectField
        id={errors.id('reasonCode')}
        label="Motivo"
        required
        value={reasonCode}
        onChange={(e) => setReasonCode(e.target.value)}
        placeholder={reasons.isPending ? 'Carregando…' : 'Selecione'}
        options={(reasons.data ?? []).map((r) => ({ value: r.code, label: `${r.code} · ${r.label}${r.requiresEvidence ? ' (exige evidência)' : ''}` }))}
        error={errors.error('reasonCode')}
      />
      <div id={errors.id('evidenceIds')} tabIndex={-1}>
        <Attachments purpose="incident" branchId={d.branchId} clientId={d.clientId} value={evidence} onChange={setEvidence} label={reason?.requiresEvidence ? 'Evidências (obrigatórias)' : 'Evidências'} />
        {errors.error('evidenceIds') ? <p className="lf-field-error">{errors.error('evidenceIds')}</p> : null}
      </div>
      <TextareaField id={errors.id('notes')} label="Observações internas" maxLength={1000} value={notes} onChange={(e) => setNotes(e.target.value)} error={errors.error('notes')} />
      <p className="lf-hint">Ao atingir o limite de tentativas, novas tentativas são recusadas até a decisão de reentrega ou devolução.</p>
    </ActionDialog>
  );
}

const COMP_LABELS = { volumeIds: 'Volumes', occurredAt: 'Momento', evidenceId: 'Evidência', reason: 'Motivo' };

/** EP-16-07 · compensação (supervisor): novo registro inverso; o original permanece no histórico. */
function CompensateDialog({ d, attempt, onClose, onReload }: { d: DeliveryDetail; attempt: AttemptView; onClose: () => void; onReload: () => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  const errors = useFormErrors('compensar-tentativa', Object.keys(COMP_LABELS));
  const open = attempt.volumeIds.filter((v) => !attempt.compensatedVolumeIds.includes(v));
  const [volumes, setVolumes] = useState<Id[]>(open);
  const [occurred, setOccurred] = useState(nowLocal);
  const [evidence, setEvidence] = useState<Id[]>([]);
  const [reason, setReason] = useState('');
  const m = useMutation({
    mutationFn: () => deliveriesApi.compensate(d.id, attempt.id, d.version, { volumeIds: volumes, occurredAt: fromLocalInput(occurred), evidenceId: evidence[0] ?? '', reason: reason.trim() }),
    onSuccess: () => {
      toast.success('Compensação registrada; o registro original foi preservado.');
      void qc.invalidateQueries({ queryKey: LIST_KEY });
      void qc.invalidateQueries({ queryKey: PROOFS_KEY });
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = checkOccurred(occurred);
    if (volumes.length === 0) e.volumeIds = 'Escolha os volumes a compensar.';
    if (evidence.length === 0) e.evidenceId = 'Anexe a evidência da compensação.';
    if (!reason.trim()) e.reason = 'Informe o motivo.';
    if (errors.setLocal(e)) m.mutate();
  };
  const vols = d.volumes.filter((v) => attempt.volumeIds.includes(v.id));
  return (
    <ActionDialog title={`Compensar tentativa ${attempt.attemptNo}`} description={`${attemptOutcome[attempt.outcome].label} · ${formatDateTime(attempt.occurredAt)}`} confirm="Registrar compensação" danger busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={COMP_LABELS} />
      <StaleAware error={m.error} onReload={onReload} />
      <Alert tone="warning">
        {attempt.outcome === 'success'
          ? 'A posse volta ao entregador, o comprovante vinculado é invalidado e o relógio de prazo é reaberto. Cobrança emitida, devolução ou perda ativas bloqueiam a compensação.'
          : 'A tentativa deixa de contar para o limite e a reentrega associada volta a pendente.'}
      </Alert>
      <VolumePicker id={errors.id('volumeIds')} legend="Volumes a compensar" volumes={vols} value={volumes} onChange={setVolumes} blocked={(v) => (open.includes(v.id) ? undefined : 'Já compensado.')} error={errors.error('volumeIds')} />
      <TextField id={errors.id('occurredAt')} label="Momento" type="datetime-local" required value={occurred} onChange={(e) => setOccurred(e.target.value)} error={errors.error('occurredAt')} />
      <div id={errors.id('evidenceId')} tabIndex={-1}>
        <Attachments purpose="incident" branchId={d.branchId} clientId={d.clientId} value={evidence} onChange={setEvidence} label="Evidência (obrigatória)" max={1} />
        {errors.error('evidenceId') ? <p className="lf-field-error">{errors.error('evidenceId')}</p> : null}
      </div>
      <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
    </ActionDialog>
  );
}

// ================================================================================================ detalhe

type DeliveryAction = 'finish' | 'fail' | 'proof' | 'incident' | 'redelivery' | 'return' | 'loss';

/** TL-16-02 · detalhe da entrega: posse por volume, parada em execução, tentativas e ações. */
export function DeliveryDetailPage() {
  const { id = '' } = useParams();
  const perms = usePermissions();
  const branches = useBranches();
  const [action, setAction] = useState<DeliveryAction>();
  const [compensating, setCompensating] = useState<AttemptView>();
  const query = useQuery({ queryKey: [...LIST_KEY, 'detail', id], queryFn: ({ signal }) => deliveriesApi.get(id, signal) });
  const attempts = useQuery({
    queryKey: [...LIST_KEY, 'detail', id, 'attempts', query.data?.version],
    queryFn: ({ signal }) => deliveriesApi.attempts(id, { pageSize: 100 }, signal),
    enabled: !!query.data,
  });
  const { couriers } = useFleetOptions(query.data?.branchId, !!query.data);
  if (query.isPending) return <LoadingState rows={8} />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  const d = query.data;
  const reload = () => void query.refetch();
  const active = d.trackingState === 'accepted' || d.trackingState === 'in-operation';
  const pending = d.volumes.some((v) => !['delivered', 'returned', 'lost'].includes(v.state));
  const can = {
    finish: perms.has('entregas.finish') && active,
    fail: perms.has('entregas.fail') && active,
    proof: perms.has('comprovantes.create'),
    incident: perms.has('ocorrencias.open') && pending,
    redelivery: perms.has('reversa.request') && active,
    return: perms.has('reversa.request-return') && active,
    loss: perms.has('reversa.record-loss') && pending,
  };
  const courierName = (cid: Id | null | undefined) => {
    if (!cid) return '—';
    const c = couriers.data?.find((x) => x.id === cid);
    return c ? `${c.code} · ${c.name}` : shortId(cid);
  };
  const close = () => setAction(undefined);
  return (
    <div className="lf-page">
      <PageHeader
        title={`Entrega ${d.ref}`}
        crumbs={[{ label: 'Operação' }, { label: 'Entregas', to: '/admin/operacao/entregas' }, { label: d.ref }]}
        description={
          <span className="lf-row">
            <StatusBadge {...trackingState[d.trackingState]} />
            {d.flags.map((f) => (flagLabels[f] ? <StatusBadge key={f} {...flagLabels[f]} /> : null))}
            <span>
              Rastreio <span className="lf-code">{d.trackingCode}</span> · {branchLabel(branches.data, d.branchId)}
            </span>
          </span>
        }
        actions={
          perms.has('encomendas.read') ? (
            <ButtonLink variant="secondary" to={`/admin/operacao/encomendas/${d.id}`}>
              Ver encomenda
            </ButtonLink>
          ) : null
        }
      />
      <div className="lf-detail">
        <div className="lf-detail-main">
          <section className="lf-panel" aria-labelledby="entrega-resumo">
            <div className="lf-panel-header">
              <h2 id="entrega-resumo">Resumo</h2>
            </div>
            <div className="lf-panel-body">
              <dl className="lf-dl lf-dl--grid">
                <div>
                  <dt>Destinatário</dt>
                  <dd>{d.destinationName}</dd>
                </div>
                <div>
                  <dt>Endereço</dt>
                  <dd>{d.destinationLine}</dd>
                </div>
                <div>
                  <dt>Janela</dt>
                  <dd>{formatWindow(d.window)}</dd>
                </div>
                <div>
                  <dt>Prazo</dt>
                  <dd>{formatDateTime(d.dueAt)}</dd>
                </div>
                <div>
                  <dt>Tentativas</dt>
                  <dd>
                    {d.attempts} de {d.attemptLimit}
                  </dd>
                </div>
                <div>
                  <dt>Volumes entregues</dt>
                  <dd>
                    {d.counts.delivered} de {d.counts.expected}
                  </dd>
                </div>
                <div>
                  <dt>Ocorrências abertas</dt>
                  <dd>{d.openIncidents > 0 ? <Link to="/admin/operacao/ocorrencias">{d.openIncidents}</Link> : 0}</dd>
                </div>
                <div>
                  <dt>Entregador</dt>
                  <dd>{courierName(d.courierId)}</dd>
                </div>
              </dl>
              {d.activeStop ? (
                <Alert tone="info" title="Parada em execução">
                  Romaneio{' '}
                  {perms.has('romaneios.read') ? <Link to={`/admin/operacao/romaneios/${d.activeStop.manifestId}`}>{d.activeStop.manifestNumber}</Link> : d.activeStop.manifestNumber} · parada{' '}
                  {d.activeStop.ordinal} · {formatWindow(d.activeStop.window)} · {d.activeStop.volumeIds.length} volume(s) · {courierName(d.activeStop.courierId)}
                </Alert>
              ) : (
                <p className="lf-hint">Sem parada em execução: o registro de resultado é direto e exige supervisão.</p>
              )}
            </div>
          </section>
          <section className="lf-panel" aria-labelledby="entrega-volumes">
            <div className="lf-panel-header">
              <h2 id="entrega-volumes">Volumes e posse</h2>
            </div>
            <div className="lf-panel-body">
              <div className="lf-table-wrap" role="region" aria-label="Volumes e posse" tabIndex={0}>
              <table className="lf-table lf-table--stack">
                <caption className="lf-visually-hidden">Volumes da encomenda e posse atual</caption>
                <thead>
                  <tr>
                    <th scope="col">Volume</th>
                    <th scope="col">Situação</th>
                    <th scope="col">Posse</th>
                  </tr>
                </thead>
                <tbody>
                  {d.volumes.map((v) => (
                    <tr key={v.id}>
                      <td data-label="Volume">
                        {v.ordinal} · <span className="lf-code">{v.code}</span>
                      </td>
                      <td data-label="Situação">
                        <VolumeStateBadge state={v.state} />
                      </td>
                      <td data-label="Posse">
                        {holderKind[v.holder.kind]}
                        {v.holder.kind === 'courier' ? ` · ${courierName(v.holder.id)}` : v.holder.locationLabel ? ` · ${v.holder.locationLabel}` : ''}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
              </div>
            </div>
          </section>
          <section className="lf-panel" aria-labelledby="entrega-tentativas">
            <div className="lf-panel-header">
              <h2 id="entrega-tentativas">Tentativas e resultados</h2>
            </div>
            <div className="lf-panel-body">
              {attempts.isPending ? (
                <LoadingState rows={3} />
              ) : attempts.isError ? (
                <ErrorState error={attempts.error} onRetry={() => void attempts.refetch()} />
              ) : attempts.data.items.length === 0 ? (
                <p className="lf-hint">Nenhum resultado registrado.</p>
              ) : (
                <ol className="lf-timeline">
                  {attempts.data.items.map((a) => {
                    const compensable = perms.has('entregas.reverse') && a.outcome !== 'reversal' && a.compensatedVolumeIds.length < a.volumeIds.length;
                    return (
                      <li key={a.id} className="lf-timeline-item">
                        <span className="lf-timeline-dot" aria-hidden="true" />
                        <div className="lf-timeline-body">
                          <p className="lf-timeline-title lf-row">
                            <span>Tentativa {a.attemptNo}</span>
                            <StatusBadge {...attemptOutcome[a.outcome]} />
                            {a.direct ? <StatusBadge label="Direta" tone="warning" /> : null}
                            {a.compensatedVolumeIds.length > 0 ? <StatusBadge label={`${a.compensatedVolumeIds.length} compensado(s)`} tone="neutral" /> : null}
                          </p>
                          <p className="lf-hint">
                            <time dateTime={a.occurredAt}>{formatDateTime(a.occurredAt)}</time> · {courierName(a.courierId)} · volumes {volumeCodes(a.volumeIds, d.volumes)}
                            {a.reasonCode ? ` · motivo ${a.reasonCode}` : ''}
                          </p>
                          {a.notes ? <p>{a.notes}</p> : null}
                          <p className="lf-row">
                            {a.proofId ? <Link to={`/admin/operacao/comprovantes/${a.proofId}`}>Comprovante</Link> : null}
                            {compensable ? (
                              <Button size="sm" variant="secondary" onClick={() => setCompensating(a)}>
                                Compensar
                              </Button>
                            ) : null}
                          </p>
                        </div>
                      </li>
                    );
                  })}
                </ol>
              )}
            </div>
          </section>
        </div>
        <aside className="lf-detail-side" aria-label="Ações da entrega">
          {Object.values(can).some(Boolean) ? (
            <section className="lf-panel lf-actions-panel" aria-labelledby="entrega-acoes">
              <div className="lf-panel-header">
                <h2 id="entrega-acoes">Ações</h2>
              </div>
              <div className="lf-panel-body">
                {can.finish ? (
                  <Button variant="primary" onClick={() => setAction('finish')}>
                    Registrar entrega
                  </Button>
                ) : null}
                {can.fail ? (
                  <Button variant="secondary" onClick={() => setAction('fail')}>
                    Registrar insucesso
                  </Button>
                ) : null}
                {can.proof ? (
                  <Button variant="secondary" onClick={() => setAction('proof')}>
                    Novo comprovante
                  </Button>
                ) : null}
                {can.incident ? (
                  <Button variant="secondary" onClick={() => setAction('incident')}>
                    Abrir ocorrência
                  </Button>
                ) : null}
                {can.redelivery ? (
                  <Button variant="secondary" onClick={() => setAction('redelivery')}>
                    Solicitar reentrega
                  </Button>
                ) : null}
                {can.return ? (
                  <Button variant="secondary" onClick={() => setAction('return')}>
                    Solicitar devolução
                  </Button>
                ) : null}
                {can.loss ? (
                  <Button variant="danger" onClick={() => setAction('loss')}>
                    Propor perda
                  </Button>
                ) : null}
              </div>
            </section>
          ) : (
            <Alert tone="info">Nenhuma ação disponível para a situação atual ou para o seu perfil.</Alert>
          )}
          <p>
            <Link to={`/admin/operacao/comprovantes?shipmentId=${d.id}`}>Comprovantes desta encomenda</Link>
          </p>
          <p>
            <Link to={`/admin/operacao/reversa?shipmentId=${d.id}`}>Tratativas de reversa</Link>
          </p>
        </aside>
      </div>
      {action === 'finish' ? <FinishDialog d={d} onClose={close} onReload={reload} /> : null}
      {action === 'fail' ? <FailDialog d={d} onClose={close} onReload={reload} /> : null}
      {action === 'proof' ? <ProofCreateDialog shipmentId={d.id} trackingCode={d.trackingCode} kind="delivery" onClose={close} /> : null}
      {action === 'incident' ? <IncidentOpenDialog d={d} onClose={close} /> : null}
      {action === 'redelivery' ? <RedeliveryRequestDialog d={d} onClose={close} /> : null}
      {action === 'return' ? <ReturnRequestDialog d={d} onClose={close} /> : null}
      {action === 'loss' ? <LossCreateDialog d={d} onClose={close} /> : null}
      {compensating ? <CompensateDialog d={d} attempt={compensating} onClose={() => setCompensating(undefined)} onReload={reload} /> : null}
    </div>
  );
}

// ================================================================================================ comprovantes

const PROOF_LABELS = { kind: 'Tipo', receiverName: 'Recebedor', relation: 'Relação com o destinatário', method: 'Método', fileIds: 'Arquivos', occurredAt: 'Momento', internalNotes: 'Observação interna' };

const METHOD_FILES: Record<ProofMethod, Record<string, number> | null> = {
  manual: null,
  photo: { 'image/jpeg': 10 * 1024 * 1024, 'image/png': 10 * 1024 * 1024 },
  signature: { 'image/png': 10 * 1024 * 1024, 'image/jpeg': 10 * 1024 * 1024 },
  document: { 'image/jpeg': 10 * 1024 * 1024, 'image/png': 10 * 1024 * 1024, 'application/pdf': 15 * 1024 * 1024 },
};

/** EP-18-03/04 · novo comprovante (arquivos do M23 com verificação) e validação imediata quando permitido. */
export function ProofCreateDialog({
  shipmentId,
  trackingCode,
  kind: initialKind,
  onClose,
  onCreated,
}: {
  shipmentId: Id;
  trackingCode: string;
  kind: ProofKind;
  onClose: () => void;
  onCreated?: (p: ProofView) => void;
}) {
  const qc = useQueryClient();
  const toast = useToast();
  const perms = usePermissions();
  const errors = useFormErrors('novo-comprovante', Object.keys(PROOF_LABELS));
  const [key, renewKey] = useIdempotencyKey();
  const [kind, setKind] = useState<ProofKind>(initialKind);
  const [receiverName, setReceiverName] = useState('');
  const [relation, setRelation] = useState('');
  const [method, setMethod] = useState<ProofMethod>('signature');
  const [files, setFiles] = useState<Id[]>([]);
  const [occurred, setOccurred] = useState(nowLocal);
  const [notes, setNotes] = useState('');
  const accept = METHOD_FILES[method];
  const m = useMutation({
    mutationFn: async () => {
      const p = await proofsApi.create(
        { shipmentId, kind, receiverName: receiverName.trim(), relation: relation.trim(), method, fileIds: accept ? files : [], occurredAt: fromLocalInput(occurred), internalNotes: notes.trim() || undefined },
        key,
      );
      if (!perms.has('comprovantes.validate')) return p;
      try {
        return await proofsApi.validate(p.id, p.version);
      } catch {
        // Arquivo ainda em verificação: o comprovante fica em rascunho para validação posterior.
        return p;
      }
    },
    onSuccess: (p) => {
      renewKey();
      toast.success(p.status === 'validated' ? 'Comprovante criado e validado.' : 'Comprovante salvo em rascunho; valide após a verificação dos arquivos.');
      void qc.invalidateQueries({ queryKey: PROOFS_KEY });
      onCreated?.(p);
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = checkOccurred(occurred);
    if (!receiverName.trim()) e.receiverName = 'Informe quem recebeu.';
    if (!relation.trim()) e.relation = 'Informe a relação com o destinatário (ex.: próprio, portaria).';
    if (accept && files.length === 0) e.fileIds = 'Anexe ao menos um arquivo do método escolhido.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Novo comprovante" description={`Rastreio ${trackingCode}`} confirm={perms.has('comprovantes.validate') ? 'Salvar e validar' : 'Salvar rascunho'} busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={PROOF_LABELS} />
      <div className="lf-grid-2">
        <SelectField id={errors.id('kind')} label="Tipo" required value={kind} onChange={(e) => setKind(e.target.value as ProofKind)} options={options(proofKind)} error={errors.error('kind')} />
        <SelectField id={errors.id('method')} label="Método" required value={method} onChange={(e) => setMethod(e.target.value as ProofMethod)} options={options(proofMethod)} error={errors.error('method')} />
        <TextField id={errors.id('receiverName')} label="Recebedor" required maxLength={200} value={receiverName} onChange={(e) => setReceiverName(e.target.value)} error={errors.error('receiverName')} />
        <TextField id={errors.id('relation')} label="Relação com o destinatário" required maxLength={200} value={relation} onChange={(e) => setRelation(e.target.value)} error={errors.error('relation')} />
        <TextField id={errors.id('occurredAt')} label="Momento" type="datetime-local" required value={occurred} onChange={(e) => setOccurred(e.target.value)} error={errors.error('occurredAt')} />
      </div>
      {accept ? (
        <div id={errors.id('fileIds')} tabIndex={-1}>
          <Attachments key={method} purpose="proof" value={files} onChange={setFiles} accept={accept} label={`Arquivos (${proofMethod[method].toLowerCase()})`} max={5} />
          {errors.error('fileIds') ? <p className="lf-field-error">{errors.error('fileIds')}</p> : null}
        </div>
      ) : (
        <p className="lf-hint">Registro manual sem arquivo: aceito apenas quando o serviço admite esse método.</p>
      )}
      <TextareaField id={errors.id('internalNotes')} label="Observação interna" hint="Não aparece para o cliente nem no PDF publicado." maxLength={1000} value={notes} onChange={(e) => setNotes(e.target.value)} error={errors.error('internalNotes')} />
    </ActionDialog>
  );
}

/** TL-18-01 · Comprovantes (`/admin/operacao/comprovantes`). */
export function ProofsPage() {
  const list = useListParams(['status', 'clientId', 'shipmentId'], { sort: '-createdAt' });
  const clients = useClientOptions();
  const query = useQuery({
    queryKey: [...PROOFS_KEY, list.page, list.pageSize, list.sort, list.filters],
    queryFn: ({ signal }) => proofsApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, ...list.filters }, signal),
    placeholderData: keepPreviousData,
  });
  const columns: Column<ProofView>[] = [
    { key: 'tracking', header: 'Rastreio', wrap: true, render: (p) => <Link to={`/admin/operacao/comprovantes/${p.id}`}>{p.trackingCode}</Link> },
    { key: 'kind', header: 'Tipo', render: (p) => `${proofKind[p.kind]} · rev. ${p.revision}` },
    { key: 'receiver', header: 'Recebedor', wrap: true, render: (p) => p.receiverName },
    { key: 'method', header: 'Método', render: (p) => proofMethod[p.method] },
    { key: 'client', header: 'Cliente', wrap: true, render: (p) => clientLabel(clients.data, p.clientId) },
    { key: 'occurred', header: 'Momento', sortKey: 'occurredAt', muted: true, render: (p) => formatDateTime(p.occurredAt) },
    { key: 'status', header: 'Situação', sortKey: 'status', render: (p) => <StatusBadge {...proofStatus[p.status]} /> },
  ];
  return (
    <div className="lf-page">
      <PageHeader title="Comprovantes" crumbs={[{ label: 'Operação' }, { label: 'Comprovantes' }]} count={query.data?.total} description="Provas de entrega e devolução: validação, vínculo, publicação e substituição." />
      {list.filters.shipmentId ? (
        <Alert tone="info">
          Filtrando por encomenda {shortId(list.filters.shipmentId)}.{' '}
          <Link to={`/admin/operacao/entregas/${list.filters.shipmentId}`}>Voltar à entrega</Link>
        </Alert>
      ) : null}
      <ListBody
        query={query}
        filters={
          <>
            <FilterSelect label="Situação" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={options(proofStatus)} />
            <FilterSelect label="Cliente" value={list.filters.clientId ?? ''} onChange={(e) => list.update({ clientId: e.target.value })} placeholder="Todos" options={(clients.data ?? []).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Comprovantes', columns, rowKey: (p) => p.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum comprovante encontrado."
        emptyText="Comprovantes são criados na tela da entrega ou da devolução."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
    </div>
  );
}

type ProofAction = 'invalidate' | 'replace';

/** TL-18-02 · detalhe do comprovante: arquivos verificados, revisão, PDF interno e ciclo de vida. */
export function ProofDetailPage() {
  const { id = '' } = useParams();
  const qc = useQueryClient();
  const toast = useToast();
  const perms = usePermissions();
  const [action, setAction] = useState<ProofAction>();
  const [newProofId, setNewProofId] = useState('');
  const query = useQuery({ queryKey: [...PROOFS_KEY, 'detail', id], queryFn: ({ signal }) => proofsApi.get(id, signal) });
  const p = query.data;
  const replacements = useQuery({
    queryKey: [...PROOFS_KEY, 'replacements', p?.shipmentId],
    queryFn: ({ signal }) => proofsApi.list({ shipmentId: p?.shipmentId, status: 'validated', pageSize: 50 }, signal),
    select: (r) => r.items.filter((x) => x.id !== id && x.kind === p?.kind),
    enabled: action === 'replace' && !!p,
  });
  const done = (msg: string) => () => {
    toast.success(msg);
    setAction(undefined);
    void qc.invalidateQueries({ queryKey: PROOFS_KEY });
  };
  const validate = useMutation({ mutationFn: (x: ProofView) => proofsApi.validate(x.id, x.version), onSuccess: done('Comprovante validado.') });
  const publish = useMutation({ mutationFn: (x: ProofView) => proofsApi.publish(x.id, x.version), onSuccess: done('Comprovante publicado ao cliente.') });
  const invalidate = useMutation({ mutationFn: ({ x, reason }: { x: ProofView; reason: string }) => proofsApi.invalidate(x.id, x.version, reason), onSuccess: done('Comprovante invalidado.') });
  const replace = useMutation({ mutationFn: ({ x, reason }: { x: ProofView; reason: string }) => proofsApi.replace(x.id, x.version, newProofId, reason), onSuccess: done('Comprovante substituído pela nova revisão.') });
  const pdf = useMutation({ mutationFn: (x: ProofView) => proofsApi.download(x) });
  if (query.isPending) return <LoadingState rows={6} />;
  if (query.isError || !p) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  const reload = () => void query.refetch();
  const can = {
    validate: perms.has('comprovantes.validate') && p.status === 'draft',
    publish: perms.has('comprovantes.publish') && p.status === 'linked',
    invalidate: perms.has('comprovantes.invalidate') && (p.status === 'draft' || p.status === 'validated'),
    replace: perms.has('comprovantes.invalidate') && (p.status === 'linked' || p.status === 'published'),
    pdf: perms.has('comprovantes.download') && p.status !== 'draft',
  };
  const cmdError = validate.error ?? publish.error ?? pdf.error;
  return (
    <div className="lf-page">
      <PageHeader
        title={`Comprovante ${p.trackingCode} · rev. ${p.revision}`}
        crumbs={[{ label: 'Operação' }, { label: 'Comprovantes', to: '/admin/operacao/comprovantes' }, { label: `${p.trackingCode} r${p.revision}` }]}
        description={
          <span className="lf-row">
            <StatusBadge {...proofStatus[p.status]} />
            <span>
              {proofKind[p.kind]} · {proofMethod[p.method]}
            </span>
          </span>
        }
      />
      {cmdError ? <MutationError error={cmdError} onReload={reload} /> : null}
      <div className="lf-detail">
        <div className="lf-detail-main">
          <section className="lf-panel" aria-labelledby="prova-dados">
            <div className="lf-panel-header">
              <h2 id="prova-dados">Dados da prova</h2>
            </div>
            <div className="lf-panel-body">
              <dl className="lf-dl lf-dl--grid">
                <div>
                  <dt>Recebedor</dt>
                  <dd>{p.receiverName}</dd>
                </div>
                <div>
                  <dt>Relação</dt>
                  <dd>{p.relation}</dd>
                </div>
                <div>
                  <dt>Momento</dt>
                  <dd>{formatDateTime(p.occurredAt)}</dd>
                </div>
                <div>
                  <dt>Publicado em</dt>
                  <dd>{formatDateTime(p.publishedAt)}</dd>
                </div>
                <div>
                  <dt>Encomenda</dt>
                  <dd>
                    <Link to={`/admin/operacao/entregas/${p.shipmentId}`}>{p.trackingCode}</Link>
                  </dd>
                </div>
                <div>
                  <dt>Revisão anterior</dt>
                  <dd>{p.supersedesId ? <Link to={`/admin/operacao/comprovantes/${p.supersedesId}`}>{shortId(p.supersedesId)}</Link> : '—'}</dd>
                </div>
                {p.supersededById ? (
                  <div>
                    <dt>Substituído por</dt>
                    <dd>
                      <Link to={`/admin/operacao/comprovantes/${p.supersededById}`}>{shortId(p.supersededById)}</Link>
                    </dd>
                  </div>
                ) : null}
              </dl>
              {p.internalNotes ? <p className="lf-muted">Observação interna: {p.internalNotes}</p> : null}
              {p.invalidationReason ? <Alert tone="danger" title="Invalidado">{p.invalidationReason}</Alert> : null}
            </div>
          </section>
          <section className="lf-panel" aria-labelledby="prova-arquivos">
            <div className="lf-panel-header">
              <h2 id="prova-arquivos">Arquivos</h2>
            </div>
            <div className="lf-panel-body">
              {p.filesRemoved ? (
                <Alert tone="info">Imagens removidas pela política de retenção; o registro e o hash permanecem.</Alert>
              ) : p.files.length === 0 ? (
                <p className="lf-hint">Registro manual, sem arquivos.</p>
              ) : (
                <ul className="lf-stack-sm">
                  {p.files.map((f) => (
                    <li key={f.id} className="lf-row">
                      <Icon name="file" />
                      {perms.has('notificacoes.read-file') ? <Link to={`/admin/arquivos/${f.id}`}>{f.safeName}</Link> : <span>{f.safeName}</span>}
                      <span className="lf-hint">
                        {f.mime} · SHA-256 <code>{f.sha256.slice(0, 12)}…</code> · {f.state === 'clean' ? 'verificado' : f.state === 'quarantined' ? 'em verificação' : f.state}
                      </span>
                    </li>
                  ))}
                </ul>
              )}
            </div>
          </section>
        </div>
        <aside className="lf-detail-side" aria-label="Ações do comprovante">
          {Object.values(can).some(Boolean) ? (
            <section className="lf-panel lf-actions-panel" aria-labelledby="prova-acoes">
              <div className="lf-panel-header">
                <h2 id="prova-acoes">Ações</h2>
              </div>
              <div className="lf-panel-body">
                {can.validate ? (
                  <Button variant="primary" loading={validate.isPending} onClick={() => validate.mutate(p)}>
                    Validar
                  </Button>
                ) : null}
                {can.publish ? (
                  <Button variant="primary" loading={publish.isPending} onClick={() => publish.mutate(p)}>
                    Publicar ao cliente
                  </Button>
                ) : null}
                {can.pdf ? (
                  <Button variant="secondary" loading={pdf.isPending} onClick={() => pdf.mutate(p)}>
                    <Icon name="download" />
                    Baixar PDF interno
                  </Button>
                ) : null}
                {can.replace ? (
                  <Button variant="secondary" onClick={() => { replace.reset(); setAction('replace'); }}>
                    Substituir por nova revisão
                  </Button>
                ) : null}
                {can.invalidate ? (
                  <Button variant="danger" onClick={() => { invalidate.reset(); setAction('invalidate'); }}>
                    Invalidar
                  </Button>
                ) : null}
              </div>
            </section>
          ) : (
            <Alert tone="info">Nenhuma ação disponível para a situação atual ou para o seu perfil.</Alert>
          )}
        </aside>
      </div>
      <ConfirmDialog
        open={action === 'invalidate'}
        onCancel={() => setAction(undefined)}
        onConfirm={(reason) => invalidate.mutate({ x: p, reason })}
        title="Invalidar comprovante"
        confirmLabel="Invalidar"
        danger
        requireReason
        busy={invalidate.isPending}
        error={invalidate.error ? <MutationError error={invalidate.error} onReload={reload} /> : undefined}
      >
        <p>O comprovante deixa de poder ser vinculado. Comprovantes vinculados ou publicados são trocados por substituição.</p>
      </ConfirmDialog>
      <ConfirmDialog
        open={action === 'replace'}
        onCancel={() => setAction(undefined)}
        onConfirm={(reason) => (newProofId ? replace.mutate({ x: p, reason }) : undefined)}
        title="Substituir comprovante"
        confirmLabel="Substituir"
        requireReason
        busy={replace.isPending}
        error={replace.error ? <MutationError error={replace.error} onReload={reload} /> : undefined}
      >
        <p>A nova revisão validada assume o vínculo com a entrega na mesma operação; esta revisão é invalidada e o cliente é avisado.</p>
        <SelectField
          id="substituir-nova-revisao"
          label="Nova revisão validada"
          required
          value={newProofId}
          onChange={(e) => setNewProofId(e.target.value)}
          placeholder={replacements.isPending ? 'Carregando…' : replacements.data?.length ? 'Selecione' : 'Nenhum comprovante validado da encomenda'}
          options={(replacements.data ?? []).map((x) => ({ value: x.id, label: `${x.receiverName} · ${proofMethod[x.method]} · ${formatDateTime(x.occurredAt)}` }))}
        />
      </ConfirmDialog>
    </div>
  );
}
