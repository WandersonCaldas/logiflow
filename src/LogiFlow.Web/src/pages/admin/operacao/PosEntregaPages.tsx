import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  deliveriesApi,
  incidentsApi,
  proofsApi,
  reverseApi,
  type CorrectionView,
  type DeliveryDetail,
  type IncidentAction,
  type IncidentDetail,
  type IncidentView,
  type ReverseDetail,
  type ReverseView,
} from '../../../api/entregas';
import { reasonsApi } from '../../../api/cadastros';
import { isApiError, isStale } from '../../../api/problem';
import type { Address, Id } from '../../../api/types';
import { usePermissions } from '../../../auth/session';
import { Attachments } from '../../../components/Attachments';
import { Button } from '../../../components/Button';
import type { Column } from '../../../components/DataTable';
import { ConfirmDialog } from '../../../components/Dialog';
import { Alert, ErrorState, LoadingState, StatusBadge } from '../../../components/feedback';
import { Checkbox, ErrorSummary, SelectField, TextField, TextareaField } from '../../../components/form';
import { FilterSelect, ListBody, PageHeader } from '../../../components/Page';
import { useToast } from '../../../components/toast';
import { formatDateTime } from '../../../lib/format';
import { useListParams } from '../../../lib/listParams';
import { useFormErrors } from '../../../lib/useFormErrors';
import { MutationError } from '../../shared/common';
import { addressLabels, AddressFieldset, branchLabel, checkAddress, decimalInput, emptyAddr, formatAddress, fromLocalInput, toAddress, useBranches } from '../cadastros/shared';
import {
  checkContact,
  checkWindow,
  contactLabels,
  ContactFieldset,
  defaultWindow,
  emptyContact,
  formatWindow,
  shortId,
  Timeline,
  toContact,
  toWindow,
  useIdempotencyKey,
  windowFromView,
  WindowFields,
  type ContactForm,
  type WindowForm,
} from '../../operacao/shared';
import {
  checkOccurred,
  correctionStatus,
  incidentStatus,
  nowLocal,
  options,
  proofMethod,
  reverseKind,
  reverseStatus,
  reverseVolumeState,
  severityLabel,
  volumeCodes,
  VolumePicker,
  type PickableVolume,
} from '../../operacao/entregasShared';
import { ActionDialog, clientLabel, useClientOptions } from './common';
import { ProofCreateDialog } from './EntregasPages';

const INCIDENTS_KEY = ['admin', 'incidents'] as const;
const REVERSE_KEY = ['admin', 'reverse'] as const;
const DELIVERIES_KEY = ['admin', 'deliveries'] as const;

function StaleAware({ error, onReload }: { error: unknown; onReload?: () => void }) {
  return <MutationError error={isStale(error) ? error : null} onReload={onReload} />;
}

const terminal = (v: PickableVolume) => (['delivered', 'returned', 'lost'].includes(v.state) ? 'Volume em estado terminal.' : undefined);

function useInvalidate() {
  const qc = useQueryClient();
  return () => {
    void qc.invalidateQueries({ queryKey: INCIDENTS_KEY });
    void qc.invalidateQueries({ queryKey: REVERSE_KEY });
    void qc.invalidateQueries({ queryKey: DELIVERIES_KEY });
  };
}

// ================================================================================================ diálogos a partir da entrega

const OPEN_LABELS = { volumeIds: 'Volumes', reasonCode: 'Motivo', occurredAt: 'Momento', notes: 'Observações internas', evidenceIds: 'Evidências' };

/** EP-17-03 · abertura manual (uma ocorrência ativa por motivo e conjunto de volumes). */
export function IncidentOpenDialog({ d, onClose }: { d: DeliveryDetail; onClose: () => void }) {
  const toast = useToast();
  const navigate = useNavigate();
  const invalidate = useInvalidate();
  const errors = useFormErrors('abrir-ocorrencia', Object.keys(OPEN_LABELS));
  const [key, renewKey] = useIdempotencyKey();
  const [volumes, setVolumes] = useState<Id[]>([]);
  const [reasonCode, setReasonCode] = useState('');
  const [occurred, setOccurred] = useState(nowLocal);
  const [notes, setNotes] = useState('');
  const [evidence, setEvidence] = useState<Id[]>([]);
  const reasons = useQuery({
    queryKey: ['admin', 'reasons', 'incident'],
    queryFn: ({ signal }) => reasonsApi.list({ pageSize: 100, active: true, sort: 'code' }, signal),
    select: (p) => p.items.filter((r) => r.category !== 'pickup' && r.category !== 'sla'),
    staleTime: 60_000,
  });
  const reason = reasons.data?.find((r) => r.code === reasonCode);
  const m = useMutation({
    mutationFn: () => incidentsApi.open({ shipmentId: d.id, volumeIds: volumes, reasonCode, occurredAt: fromLocalInput(occurred), notes: notes.trim() || undefined, evidenceIds: evidence }, key),
    onSuccess: (i) => {
      renewKey();
      invalidate();
      toast.success('Ocorrência aberta.');
      onClose();
      void navigate(`/admin/operacao/ocorrencias/${i.id}`);
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = checkOccurred(occurred);
    if (volumes.length === 0) e.volumeIds = 'Escolha os volumes afetados.';
    if (!reasonCode) e.reasonCode = 'Escolha o motivo.';
    if (reason?.requiresEvidence && evidence.length === 0) e.evidenceIds = 'O motivo exige evidência anexada.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Abrir ocorrência" description={`${d.ref} · ${d.trackingCode}`} confirm="Abrir ocorrência" busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={OPEN_LABELS} />
      <VolumePicker id={errors.id('volumeIds')} legend="Volumes afetados" volumes={d.volumes} value={volumes} onChange={setVolumes} error={errors.error('volumeIds')} />
      <div className="lf-grid-2">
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
        <TextField id={errors.id('occurredAt')} label="Momento" type="datetime-local" required value={occurred} onChange={(e) => setOccurred(e.target.value)} error={errors.error('occurredAt')} />
      </div>
      <div id={errors.id('evidenceIds')} tabIndex={-1}>
        <Attachments purpose="incident" branchId={d.branchId} clientId={d.clientId} value={evidence} onChange={setEvidence} label={reason?.requiresEvidence ? 'Evidências (obrigatórias)' : 'Evidências'} />
        {errors.error('evidenceIds') ? <p className="lf-field-error">{errors.error('evidenceIds')}</p> : null}
      </div>
      <TextareaField id={errors.id('notes')} label="Observações internas" hint="Nunca são exibidas ao cliente." maxLength={1000} value={notes} onChange={(e) => setNotes(e.target.value)} error={errors.error('notes')} />
    </ActionDialog>
  );
}

const REDELIVERY_LABELS = { volumeIds: 'Volumes', reason: 'Motivo', 'window.startAt': 'Janela: início', 'window.endAt': 'Janela: fim' };

/** EP-19-03 · reentrega vinculada à tentativa sem sucesso vigente de cada volume. */
export function RedeliveryRequestDialog({ d, onClose }: { d: DeliveryDetail; onClose: () => void }) {
  const toast = useToast();
  const navigate = useNavigate();
  const invalidate = useInvalidate();
  const errors = useFormErrors('pedir-reentrega', Object.keys(REDELIVERY_LABELS));
  const [key, renewKey] = useIdempotencyKey();
  const [volumes, setVolumes] = useState<Id[]>([]);
  const [reason, setReason] = useState('');
  const [withWindow, setWithWindow] = useState(false);
  const [win, setWin] = useState<WindowForm>(() => defaultWindow(24, 4));
  const m = useMutation({
    mutationFn: () => reverseApi.requestRedelivery({ shipmentId: d.id, volumeIds: volumes, reason: reason.trim(), window: withWindow ? toWindow(win) : null }, key),
    onSuccess: (c) => {
      renewKey();
      invalidate();
      toast.success('Reentrega solicitada.');
      onClose();
      void navigate(`/admin/operacao/reversa/${c.id}`);
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = withWindow ? checkWindow(win, 'window', { future: true }) : {};
    if (volumes.length === 0) e.volumeIds = 'Escolha os volumes da reentrega.';
    if (!reason.trim()) e.reason = 'Informe o motivo.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Solicitar reentrega" description={`${d.ref} · exige tentativa sem sucesso anterior`} confirm="Solicitar reentrega" busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={REDELIVERY_LABELS} />
      <VolumePicker id={errors.id('volumeIds')} legend="Volumes" volumes={d.volumes} value={volumes} onChange={setVolumes} blocked={terminal} error={errors.error('volumeIds')} />
      <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
      <Checkbox label="Sugerir janela" hint="A janela definitiva é aprovada pelo supervisor." checked={withWindow} onChange={(e) => setWithWindow(e.target.checked)} />
      {withWindow ? <WindowFields value={win} onChange={setWin} errors={errors} prefix="window" legend="Janela sugerida" /> : null}
    </ActionDialog>
  );
}

const RETURN_LABELS = { volumeIds: 'Volumes', reason: 'Motivo', ...contactLabels('destination', 'Destino da devolução') };

/** EP-19-09 · devolução ao remetente (destino padrão: origem da encomenda, editável). */
export function ReturnRequestDialog({ d, onClose }: { d: DeliveryDetail; onClose: () => void }) {
  const toast = useToast();
  const navigate = useNavigate();
  const invalidate = useInvalidate();
  const errors = useFormErrors('pedir-devolucao', Object.keys(RETURN_LABELS));
  const [key, renewKey] = useIdempotencyKey();
  const [volumes, setVolumes] = useState<Id[]>([]);
  const [reason, setReason] = useState('');
  const [dest, setDest] = useState<ContactForm>(emptyContact);
  const m = useMutation({
    mutationFn: () => reverseApi.requestReturn({ shipmentId: d.id, volumeIds: volumes, destination: toContact(dest), reason: reason.trim() }, key),
    onSuccess: (c) => {
      renewKey();
      invalidate();
      toast.success('Devolução solicitada.');
      onClose();
      void navigate(`/admin/operacao/reversa/${c.id}`);
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = checkContact(dest, 'destination');
    if (volumes.length === 0) e.volumeIds = 'Escolha os volumes a devolver.';
    if (!reason.trim()) e.reason = 'Informe o motivo.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Solicitar devolução" description={`${d.ref} · ${d.trackingCode}`} confirm="Solicitar devolução" busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={RETURN_LABELS} />
      <VolumePicker id={errors.id('volumeIds')} legend="Volumes a devolver" volumes={d.volumes} value={volumes} onChange={setVolumes} blocked={terminal} error={errors.error('volumeIds')} />
      <ContactFieldset value={dest} onChange={setDest} errors={errors} prefix="destination" legend="Destino da devolução" />
      <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
    </ActionDialog>
  );
}

const LOSS_LABELS = { volumeIds: 'Volumes', evidenceId: 'Evidência', reason: 'Motivo' };

/** EP-19-13 · proposta de perda (aprovação por outra pessoa com a mesma permissão). */
export function LossCreateDialog({ d, onClose }: { d: DeliveryDetail; onClose: () => void }) {
  const toast = useToast();
  const navigate = useNavigate();
  const invalidate = useInvalidate();
  const errors = useFormErrors('propor-perda', Object.keys(LOSS_LABELS));
  const [key, renewKey] = useIdempotencyKey();
  const [volumes, setVolumes] = useState<Id[]>([]);
  const [evidence, setEvidence] = useState<Id[]>([]);
  const [reason, setReason] = useState('');
  const m = useMutation({
    mutationFn: () => reverseApi.createLoss({ shipmentId: d.id, volumeIds: volumes, evidenceId: evidence[0] ?? '', reason: reason.trim() }, key),
    onSuccess: (c) => {
      renewKey();
      invalidate();
      toast.success('Perda proposta; aguarda aprovação de outra pessoa.');
      onClose();
      void navigate(`/admin/operacao/reversa/${c.id}`);
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = {};
    if (volumes.length === 0) e.volumeIds = 'Escolha os volumes extraviados.';
    if (evidence.length === 0) e.evidenceId = 'Anexe a evidência.';
    if (!reason.trim()) e.reason = 'Informe o motivo.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Propor perda" description={`${d.ref} · ${d.trackingCode}`} confirm="Propor perda" danger busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={LOSS_LABELS} />
      <Alert tone="warning">A perda só é registrada após a aprovação de outra pessoa; até lá, a posse não muda.</Alert>
      <VolumePicker id={errors.id('volumeIds')} legend="Volumes extraviados" volumes={d.volumes} value={volumes} onChange={setVolumes} blocked={terminal} error={errors.error('volumeIds')} />
      <div id={errors.id('evidenceId')} tabIndex={-1}>
        <Attachments purpose="incident" branchId={d.branchId} clientId={d.clientId} value={evidence} onChange={setEvidence} label="Evidência (obrigatória)" max={1} />
        {errors.error('evidenceId') ? <p className="lf-field-error">{errors.error('evidenceId')}</p> : null}
      </div>
      <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
    </ActionDialog>
  );
}

// ================================================================================================ ocorrências

/** TL-17-01 · Ocorrências (`/admin/operacao/ocorrencias`). */
export function IncidentsPage() {
  const list = useListParams(['status', 'branchId', 'clientId'], { sort: '-occurredAt' });
  const branches = useBranches();
  const clients = useClientOptions();
  const query = useQuery({
    queryKey: [...INCIDENTS_KEY, list.page, list.pageSize, list.sort, list.filters],
    queryFn: ({ signal }) => incidentsApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, ...list.filters }, signal),
    placeholderData: keepPreviousData,
  });
  const columns: Column<IncidentView>[] = [
    { key: 'reason', header: 'Motivo', wrap: true, render: (i) => <Link to={`/admin/operacao/ocorrencias/${i.id}`}>{`${i.reasonCode} · ${i.reasonLabel}`}</Link> },
    { key: 'tracking', header: 'Rastreio', render: (i) => <span className="lf-code">{i.trackingCode}</span> },
    { key: 'client', header: 'Cliente', wrap: true, render: (i) => clientLabel(clients.data, i.clientId) },
    { key: 'branch', header: 'Filial', render: (i) => branchLabel(branches.data, i.branchId) },
    { key: 'severity', header: 'Severidade', sortKey: 'severity', render: (i) => severityLabel(i.severity) },
    { key: 'occurred', header: 'Ocorrida em', sortKey: 'occurredAt', muted: true, render: (i) => formatDateTime(i.occurredAt) },
    {
      key: 'status',
      header: 'Situação',
      sortKey: 'status',
      wrap: true,
      render: (i) => (
        <span className="lf-row">
          <StatusBadge {...incidentStatus[i.status]} />
          {i.publishedAt ? <StatusBadge label="Publicada" tone="info" /> : null}
        </span>
      ),
    },
  ];
  return (
    <div className="lf-page">
      <PageHeader title="Ocorrências" crumbs={[{ label: 'Operação' }, { label: 'Ocorrências' }]} count={query.data?.total} description="Exceções da execução: análise, publicação ao cliente, correção de endereço e resolução." />
      <ListBody
        query={query}
        filters={
          <>
            <FilterSelect label="Situação" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={options(incidentStatus)} />
            <FilterSelect label="Filial" value={list.filters.branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={(branches.data ?? []).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} />
            <FilterSelect label="Cliente" value={list.filters.clientId ?? ''} onChange={(e) => list.update({ clientId: e.target.value })} placeholder="Todos" options={(clients.data ?? []).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Ocorrências', columns, rowKey: (i) => i.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhuma ocorrência encontrada."
        emptyText="Tentativas sem sucesso e aberturas manuais aparecem aqui."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
    </div>
  );
}

const ACTION_COPY: Record<IncidentAction, { title: string; confirm: string; success: string }> = {
  assign: { title: 'Assumir análise', confirm: 'Assumir', success: 'Ocorrência em análise.' },
  publish: { title: 'Publicar ao cliente', confirm: 'Publicar', success: 'Mensagem publicada ao cliente.' },
  resolve: { title: 'Resolver ocorrência', confirm: 'Resolver', success: 'Ocorrência resolvida.' },
  reopen: { title: 'Reabrir ocorrência', confirm: 'Reabrir', success: 'Ocorrência reaberta.' },
  'await-client': { title: 'Aguardar cliente', confirm: 'Aguardar cliente', success: 'Ocorrência aguardando o cliente.' },
};

function IncidentActionDialog({ i, action, onClose, onReload }: { i: IncidentDetail; action: IncidentAction; onClose: () => void; onReload: () => void }) {
  const toast = useToast();
  const invalidate = useInvalidate();
  const labels = { publicMessage: 'Mensagem ao cliente', resolution: 'Resolução', reason: 'Motivo', note: 'Nota interna' };
  const errors = useFormErrors('acao-ocorrencia', Object.keys(labels));
  const [text, setText] = useState(action === 'publish' ? (i.publicMessage ?? '') : '');
  const [note, setNote] = useState('');
  const copy = ACTION_COPY[action];
  const field = action === 'publish' || action === 'await-client' ? 'publicMessage' : action === 'resolve' ? 'resolution' : action === 'reopen' ? 'reason' : undefined;
  const m = useMutation({
    mutationFn: () =>
      incidentsApi.action(i.id, i.version, {
        action,
        ...(field ? { [field]: text.trim() } : {}),
        note: note.trim() || undefined,
      }),
    onSuccess: () => {
      invalidate();
      toast.success(copy.success);
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = {};
    if (field && field !== 'publicMessage' && !text.trim()) e[field] = 'Campo obrigatório.';
    if (action === 'publish' && !text.trim()) e.publicMessage = 'Escreva a mensagem que o cliente verá.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title={copy.title} description={`${i.reasonCode} · ${i.trackingCode}`} confirm={copy.confirm} busy={m.isPending} onClose={onClose} onConfirm={submit}>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={labels} />
      <StaleAware error={m.error} onReload={onReload} />
      {field ? (
        <TextareaField
          id={errors.id(field)}
          label={labels[field]}
          required={field !== 'publicMessage' || action === 'publish'}
          hint={field === 'publicMessage' ? 'Texto sanitizado exibido no portal do cliente; não inclua dados internos.' : undefined}
          maxLength={1000}
          value={text}
          onChange={(e) => setText(e.target.value)}
          error={errors.error(field)}
        />
      ) : null}
      <TextareaField id={errors.id('note')} label="Nota interna" maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} error={errors.error('note')} />
    </ActionDialog>
  );
}

const CORRECTION_LABELS = { reason: 'Motivo', ...addressLabels('address', 'Novo endereço') };

function CorrectionRequestDialog({ i, onClose }: { i: IncidentDetail; onClose: () => void }) {
  const toast = useToast();
  const invalidate = useInvalidate();
  const errors = useFormErrors('pedir-correcao', Object.keys(CORRECTION_LABELS));
  const [key, renewKey] = useIdempotencyKey();
  const [addr, setAddr] = useState<Address>(emptyAddr);
  const [reason, setReason] = useState('');
  const m = useMutation({
    mutationFn: () => incidentsApi.requestCorrection(i.shipmentId, { address: toAddress(addr), reason: reason.trim() }, key),
    onSuccess: () => {
      renewKey();
      invalidate();
      toast.success('Correção de endereço registrada para decisão.');
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e = checkAddress(addr, 'address');
    if (!reason.trim()) e.reason = 'Informe o motivo.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Solicitar correção de endereço" description={i.trackingCode} confirm="Registrar correção" busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={CORRECTION_LABELS} />
      <AddressFieldset value={addr} onChange={setAddr} errors={errors} prefix="address" legend="Novo endereço" />
      <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
    </ActionDialog>
  );
}

/** EP-17-09 · decisão da correção: reprecificação reconhecida e exceção de cobertura quando admitida. */
function CorrectionDecisionDialog({ c, onClose, onReload }: { c: CorrectionView; onClose: () => void; onReload: () => void }) {
  const toast = useToast();
  const invalidate = useInvalidate();
  const labels = { decision: 'Decisão', reason: 'Motivo', repriceAcknowledged: 'Reprecificação', 'exception.reason': 'Motivo da exceção', 'exception.dueAt': 'Prazo da exceção' };
  const errors = useFormErrors('decidir-correcao', Object.keys(labels));
  const [decision, setDecision] = useState<'approve' | 'reject'>('approve');
  const [reason, setReason] = useState('');
  const [ack, setAck] = useState(false);
  const [exception, setException] = useState(false);
  const [exReason, setExReason] = useState('');
  const [exDue, setExDue] = useState('');
  const m = useMutation({
    mutationFn: () =>
      incidentsApi.decideCorrection(c.id, c.version, {
        decision,
        reason: reason.trim(),
        repriceAcknowledged: decision === 'approve' ? ack : undefined,
        exception: decision === 'approve' && exception ? { reason: exReason.trim(), dueAt: fromLocalInput(exDue) } : undefined,
      }),
    onSuccess: () => {
      invalidate();
      toast.success(decision === 'approve' ? 'Correção aprovada; endereço atualizado e documentos reemitíveis.' : 'Correção recusada.');
      onClose();
    },
    onError: (e) => {
      if (isApiError(e) && e.errors.some((f) => f.code === 'excecao-disponivel')) setException(true);
      errors.fromError(e);
    },
  });
  const submit = () => {
    const e: Record<string, string> = {};
    if (!reason.trim()) e.reason = 'Informe o motivo da decisão.';
    if (decision === 'approve' && !ack) e.repriceAcknowledged = 'Confirme que a alteração pode gerar ajuste de preço.';
    if (decision === 'approve' && exception) {
      if (!exReason.trim()) e['exception.reason'] = 'Informe o motivo da exceção.';
      if (!exDue) e['exception.dueAt'] = 'Informe o prazo da exceção.';
    }
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Decidir correção de endereço" description={formatAddress(c.proposedAddress)} confirm={decision === 'approve' ? 'Aprovar correção' : 'Recusar correção'} danger={decision === 'reject'} busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={labels} />
      <StaleAware error={m.error} onReload={onReload} />
      <dl className="lf-dl">
        <div>
          <dt>Endereço atual</dt>
          <dd>{formatAddress(c.oldAddress)}</dd>
        </div>
        <div>
          <dt>Endereço proposto</dt>
          <dd>{formatAddress(c.proposedAddress)}</dd>
        </div>
        <div>
          <dt>Justificativa</dt>
          <dd>{c.reason}</dd>
        </div>
      </dl>
      <SelectField id={errors.id('decision')} label="Decisão" required value={decision} onChange={(e) => setDecision(e.target.value as 'approve' | 'reject')} options={[{ value: 'approve', label: 'Aprovar' }, { value: 'reject', label: 'Recusar' }]} />
      {decision === 'approve' ? (
        <>
          <div id={errors.id('repriceAcknowledged')} tabIndex={-1}>
            <Checkbox label="Estou ciente de que a correção pode gerar ajuste de preço (apurado no faturamento)." checked={ack} onChange={(e) => setAck(e.target.checked)} />
            {errors.error('repriceAcknowledged') ? <p className="lf-field-error">{errors.error('repriceAcknowledged')}</p> : null}
          </div>
          <p className="lf-hint">A aprovação é recusada com volume em rota ou em transferência; a elegibilidade e a cobertura do novo endereço são conferidas novamente.</p>
          {exception ? (
            <div className="lf-grid-2">
              <TextField id={errors.id('exception.reason')} label="Motivo da exceção de cobertura" required maxLength={1000} value={exReason} onChange={(e) => setExReason(e.target.value)} error={errors.error('exception.reason')} />
              <TextField id={errors.id('exception.dueAt')} label="Prazo da exceção" type="datetime-local" required value={exDue} onChange={(e) => setExDue(e.target.value)} error={errors.error('exception.dueAt')} />
            </div>
          ) : null}
        </>
      ) : null}
      <TextareaField id={errors.id('reason')} label="Motivo da decisão" required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
    </ActionDialog>
  );
}

/** TL-17-02 · detalhe da ocorrência: histórico, publicação sanitizada, correção de endereço e resolução. */
export function IncidentDetailPage() {
  const { id = '' } = useParams();
  const perms = usePermissions();
  const branches = useBranches();
  const [action, setAction] = useState<IncidentAction>();
  const [correcting, setCorrecting] = useState(false);
  const [deciding, setDeciding] = useState<CorrectionView>();
  const query = useQuery({ queryKey: [...INCIDENTS_KEY, 'detail', id], queryFn: ({ signal }) => incidentsApi.get(id, signal) });
  if (query.isPending) return <LoadingState rows={6} />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  const i = query.data;
  const reload = () => void query.refetch();
  const manage = perms.has('ocorrencias.manage');
  const open = i.status !== 'resolved';
  const can: Partial<Record<IncidentAction, boolean>> = {
    assign: manage && open && i.status !== 'in-analysis',
    publish: manage && open,
    'await-client': manage && open && i.status !== 'awaiting-client',
    resolve: manage && open,
    reopen: manage && !open,
  };
  const canCorrect = perms.has('ocorrencias.request') && open && !i.pendingCorrection;
  return (
    <div className="lf-page">
      <PageHeader
        title={`Ocorrência ${i.reasonCode}`}
        crumbs={[{ label: 'Operação' }, { label: 'Ocorrências', to: '/admin/operacao/ocorrencias' }, { label: `${i.reasonCode} · ${i.trackingCode}` }]}
        description={
          <span className="lf-row">
            <StatusBadge {...incidentStatus[i.status]} />
            <span>
              {i.reasonLabel} · severidade {severityLabel(i.severity).toLowerCase()} · {branchLabel(branches.data, i.branchId)}
            </span>
          </span>
        }
      />
      <div className="lf-detail">
        <div className="lf-detail-main">
          <section className="lf-panel" aria-labelledby="ocorrencia-resumo">
            <div className="lf-panel-header">
              <h2 id="ocorrencia-resumo">Resumo</h2>
            </div>
            <div className="lf-panel-body">
              <dl className="lf-dl lf-dl--grid">
                <div>
                  <dt>Encomenda</dt>
                  <dd>
                    <Link to={`/admin/operacao/entregas/${i.shipmentId}`}>{i.trackingCode}</Link>
                  </dd>
                </div>
                <div>
                  <dt>Ocorrida em</dt>
                  <dd>{formatDateTime(i.occurredAt)}</dd>
                </div>
                <div>
                  <dt>Volumes</dt>
                  <dd>{i.volumeIds.length}</dd>
                </div>
                <div>
                  <dt>Responsável</dt>
                  <dd>{i.assigneeId ? shortId(i.assigneeId) : 'Sem responsável'}</dd>
                </div>
                <div>
                  <dt>Publicada em</dt>
                  <dd>{formatDateTime(i.publishedAt)}</dd>
                </div>
                <div>
                  <dt>Evidências</dt>
                  <dd>
                    {i.evidenceIds.length === 0
                      ? '—'
                      : i.evidenceIds.map((f, n) => (
                          <span key={f}>
                            {n > 0 ? ', ' : ''}
                            {perms.has('notificacoes.read-file') ? <Link to={`/admin/arquivos/${f}`}>{`Arquivo ${n + 1}`}</Link> : `Arquivo ${n + 1}`}
                          </span>
                        ))}
                  </dd>
                </div>
              </dl>
              {i.notes ? <p className="lf-muted">Notas internas: {i.notes}</p> : null}
              {i.publicMessage ? (
                <Alert tone="info" title="Mensagem ao cliente">
                  {i.publicMessage}
                </Alert>
              ) : null}
              {i.resolution ? <Alert tone="success" title="Resolução">{i.resolution}</Alert> : null}
            </div>
          </section>
          <section className="lf-panel" aria-labelledby="ocorrencia-correcoes">
            <div className="lf-panel-header">
              <h2 id="ocorrencia-correcoes">Correção de endereço</h2>
            </div>
            <div className="lf-panel-body lf-stack">
              {i.corrections.length === 0 ? <p className="lf-hint">Nenhuma correção solicitada.</p> : null}
              {i.corrections.map((c) => (
                <div key={c.id} className="lf-stack-sm">
                  <p className="lf-row">
                    <StatusBadge {...correctionStatus[c.status]} />
                    <span>
                      {formatAddress(c.proposedAddress)} · {c.channel === 'client' ? 'pedido do cliente' : 'operação'} · {formatDateTime(c.createdAt)}
                    </span>
                  </p>
                  <p className="lf-hint">Motivo: {c.reason}</p>
                  {c.decisionReason ? <p className="lf-hint">Decisão: {c.decisionReason}</p> : null}
                  {c.status === 'pending' && perms.has('ocorrencias.decide') ? (
                    <div>
                      <Button size="sm" variant="primary" onClick={() => setDeciding(c)}>
                        Decidir correção
                      </Button>
                    </div>
                  ) : null}
                </div>
              ))}
              {canCorrect ? (
                <div>
                  <Button size="sm" variant="secondary" onClick={() => setCorrecting(true)}>
                    Solicitar correção de endereço
                  </Button>
                </div>
              ) : null}
            </div>
          </section>
          <section className="lf-panel" aria-labelledby="ocorrencia-historico">
            <div className="lf-panel-header">
              <h2 id="ocorrencia-historico">Linha do tempo</h2>
            </div>
            <div className="lf-panel-body">
              <Timeline events={i.timeline} />
            </div>
          </section>
        </div>
        <aside className="lf-detail-side" aria-label="Ações da ocorrência">
          {Object.values(can).some(Boolean) ? (
            <section className="lf-panel lf-actions-panel" aria-labelledby="ocorrencia-acoes">
              <div className="lf-panel-header">
                <h2 id="ocorrencia-acoes">Ações</h2>
              </div>
              <div className="lf-panel-body">
                {(Object.keys(ACTION_COPY) as IncidentAction[])
                  .filter((a) => can[a])
                  .map((a) => (
                    <Button key={a} variant={a === 'resolve' ? 'primary' : 'secondary'} onClick={() => setAction(a)}>
                      {ACTION_COPY[a].title}
                    </Button>
                  ))}
              </div>
            </section>
          ) : (
            <Alert tone="info">Nenhuma ação disponível para a situação atual ou para o seu perfil.</Alert>
          )}
        </aside>
      </div>
      {action ? <IncidentActionDialog i={i} action={action} onClose={() => setAction(undefined)} onReload={reload} /> : null}
      {correcting ? <CorrectionRequestDialog i={i} onClose={() => setCorrecting(false)} /> : null}
      {deciding ? <CorrectionDecisionDialog c={deciding} onClose={() => setDeciding(undefined)} onReload={reload} /> : null}
    </div>
  );
}

// ================================================================================================ reversa

/** TL-19-01 · Reversa (`/admin/operacao/reversa`): reentregas, devoluções e perdas. */
export function ReversePage() {
  const list = useListParams(['status', 'kind', 'branchId', 'clientId', 'shipmentId'], { sort: '-createdAt' });
  const branches = useBranches();
  const clients = useClientOptions();
  const query = useQuery({
    queryKey: [...REVERSE_KEY, list.page, list.pageSize, list.sort, list.filters],
    queryFn: ({ signal }) => reverseApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, ...list.filters }, signal),
    placeholderData: keepPreviousData,
  });
  const columns: Column<ReverseView>[] = [
    { key: 'kind', header: 'Tratativa', wrap: true, render: (c) => <Link to={`/admin/operacao/reversa/${c.id}`}>{`${reverseKind[c.kind]} · ${c.trackingCode}`}</Link> },
    { key: 'client', header: 'Cliente', wrap: true, render: (c) => clientLabel(clients.data, c.clientId) },
    { key: 'window', header: 'Janela', sortKey: 'windowStart', wrap: true, muted: true, render: (c) => formatWindow(c.window) },
    { key: 'volumes', header: 'Volumes', align: 'right', render: (c) => `${c.counts.resolved}/${c.counts.pending + c.counts.resolved}` },
    { key: 'created', header: 'Criada em', sortKey: 'createdAt', muted: true, render: (c) => formatDateTime(c.createdAt) },
    { key: 'status', header: 'Situação', sortKey: 'status', render: (c) => <StatusBadge {...reverseStatus[c.status]} /> },
  ];
  return (
    <div className="lf-page">
      <PageHeader title="Reversa" crumbs={[{ label: 'Operação' }, { label: 'Reversa' }]} count={query.data?.total} description="Reentregas, devoluções ao remetente e perdas com dupla aprovação." />
      {list.filters.shipmentId ? (
        <Alert tone="info">
          Filtrando por encomenda {shortId(list.filters.shipmentId)}. <Link to={`/admin/operacao/entregas/${list.filters.shipmentId}`}>Voltar à entrega</Link>
        </Alert>
      ) : null}
      <ListBody
        query={query}
        filters={
          <>
            <FilterSelect label="Tipo" value={list.filters.kind ?? ''} onChange={(e) => list.update({ kind: e.target.value })} placeholder="Todos" options={options(reverseKind)} />
            <FilterSelect label="Situação" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={options(reverseStatus)} />
            <FilterSelect label="Filial" value={list.filters.branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={(branches.data ?? []).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} />
            <FilterSelect label="Cliente" value={list.filters.clientId ?? ''} onChange={(e) => list.update({ clientId: e.target.value })} placeholder="Todos" options={(clients.data ?? []).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Tratativas de reversa', columns, rowKey: (c) => c.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhuma tratativa encontrada."
        emptyText="Reentregas, devoluções e perdas são abertas a partir da entrega."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
    </div>
  );
}

type ReverseAction = 'decide' | 'schedule' | 'confirm' | 'loss' | 'cancel' | 'compensate';

function DecideDialog({ c, onClose, onReload }: { c: ReverseDetail; onClose: () => void; onReload: () => void }) {
  const toast = useToast();
  const invalidate = useInvalidate();
  const labels = { decision: 'Decisão', reason: 'Motivo', extraCharge: 'Cobrança adicional', attemptsGranted: 'Tentativas concedidas', 'window.startAt': 'Janela: início', 'window.endAt': 'Janela: fim' };
  const errors = useFormErrors('decidir-reversa', Object.keys(labels));
  const [decision, setDecision] = useState<'approve' | 'reject'>('approve');
  const [reason, setReason] = useState('');
  const [charge, setCharge] = useState('');
  const [attempts, setAttempts] = useState('1');
  const [withWindow, setWithWindow] = useState(c.kind === 'redelivery');
  const [win, setWin] = useState<WindowForm>(() => (c.window ? windowFromView(c.window) : defaultWindow(24, 4)));
  const redelivery = c.kind === 'redelivery';
  const m = useMutation({
    mutationFn: () =>
      reverseApi.decide(c.id, c.version, {
        decision,
        reason: reason.trim(),
        window: decision === 'approve' && redelivery && withWindow ? toWindow(win) : null,
        extraCharge: decision === 'approve' && charge.trim() ? charge.trim() : undefined,
        attemptsGranted: decision === 'approve' && redelivery ? Number(attempts) : undefined,
      }),
    onSuccess: () => {
      invalidate();
      toast.success(decision === 'approve' ? 'Tratativa aprovada.' : 'Tratativa recusada.');
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = decision === 'approve' && redelivery && withWindow ? checkWindow(win, 'window', { future: true }) : {};
    if (!reason.trim()) e.reason = 'Informe o motivo da decisão.';
    if (charge.trim() && !/^\d{1,10}(\.\d{1,2})?$/.test(charge.trim())) e.extraCharge = 'Use valor com até 2 casas decimais (ex.: 15.00).';
    if (redelivery && decision === 'approve' && !/^[0-9]$/.test(attempts)) e.attemptsGranted = 'Informe de 0 a 9 tentativas.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title={`Decidir ${reverseKind[c.kind].toLowerCase()}`} description={`${c.trackingCode} · ${c.reason}`} confirm={decision === 'approve' ? 'Aprovar' : 'Recusar'} danger={decision === 'reject'} busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={labels} />
      <StaleAware error={m.error} onReload={onReload} />
      <SelectField id={errors.id('decision')} label="Decisão" required value={decision} onChange={(e) => setDecision(e.target.value as 'approve' | 'reject')} options={[{ value: 'approve', label: 'Aprovar' }, { value: 'reject', label: 'Recusar' }]} />
      {decision === 'approve' ? (
        <>
          <div className="lf-grid-2">
            {redelivery ? (
              <TextField id={errors.id('attemptsGranted')} label="Tentativas adicionais" required inputMode="numeric" hint="Limite pela configuração operacional." value={attempts} onChange={(e) => setAttempts(e.target.value.replace(/\D/g, '').slice(0, 1))} error={errors.error('attemptsGranted')} />
            ) : null}
            <TextField id={errors.id('extraCharge')} label="Cobrança adicional (R$)" inputMode="decimal" hint="Opcional; lançada pelo faturamento." value={charge} onChange={(e) => setCharge(decimalInput(e.target.value))} error={errors.error('extraCharge')} />
          </div>
          {redelivery ? (
            <>
              <Checkbox label="Programar agora com nova janela" checked={withWindow} onChange={(e) => setWithWindow(e.target.checked)} />
              {withWindow ? <WindowFields value={win} onChange={setWin} errors={errors} prefix="window" legend="Nova janela" hint="O prazo original da encomenda é preservado." /> : null}
            </>
          ) : null}
        </>
      ) : null}
      <TextareaField id={errors.id('reason')} label="Motivo da decisão" required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
    </ActionDialog>
  );
}

function ScheduleDialog({ c, onClose, onReload }: { c: ReverseDetail; onClose: () => void; onReload: () => void }) {
  const toast = useToast();
  const invalidate = useInvalidate();
  const labels = { 'window.startAt': 'Janela: início', 'window.endAt': 'Janela: fim' };
  const errors = useFormErrors('programar-reentrega', Object.keys(labels));
  const [win, setWin] = useState<WindowForm>(() => defaultWindow(24, 4));
  const m = useMutation({
    mutationFn: () => reverseApi.schedule(c.id, c.version, toWindow(win)),
    onSuccess: () => {
      invalidate();
      toast.success('Reentrega programada; disponível para o planejamento.');
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    if (errors.setLocal(checkWindow(win, 'window', { future: true }))) m.mutate();
  };
  return (
    <ActionDialog title="Programar reentrega" description={c.trackingCode} confirm="Programar" busy={m.isPending} onClose={onClose} onConfirm={submit}>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={labels} />
      <StaleAware error={m.error} onReload={onReload} />
      <WindowFields value={win} onChange={setWin} errors={errors} prefix="window" legend="Nova janela" hint="Os volumes precisam estar no depósito." />
    </ActionDialog>
  );
}

function ConfirmReturnDialog({ c, onClose, onReload }: { c: ReverseDetail; onClose: () => void; onReload: () => void }) {
  const toast = useToast();
  const perms = usePermissions();
  const invalidate = useInvalidate();
  const labels = { volumeIds: 'Volumes', proofId: 'Comprovante de devolução', occurredAt: 'Momento' };
  const errors = useFormErrors('confirmar-devolucao', Object.keys(labels));
  const pending = c.volumes.filter((v) => v.state === 'pending' || v.state === 'scheduled');
  const [volumes, setVolumes] = useState<Id[]>(pending.map((v) => v.volumeId));
  const [proofId, setProofId] = useState('');
  const [occurred, setOccurred] = useState(nowLocal);
  const [creating, setCreating] = useState(false);
  const proofs = useQuery({
    queryKey: ['admin', 'proofs', 'return', c.shipmentId],
    queryFn: ({ signal }) => proofsApi.list({ shipmentId: c.shipmentId, status: 'validated', pageSize: 50 }, signal),
    select: (p) => p.items.filter((x) => x.kind === 'return'),
  });
  const m = useMutation({
    mutationFn: () => reverseApi.confirmReturn(c.id, c.version, { volumeIds: volumes, proofId, occurredAt: fromLocalInput(occurred) }),
    onSuccess: () => {
      invalidate();
      toast.success('Devolução confirmada.');
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = checkOccurred(occurred);
    if (volumes.length === 0) e.volumeIds = 'Escolha os volumes devolvidos.';
    if (!proofId) e.proofId = 'Escolha o comprovante de devolução validado.';
    if (errors.setLocal(e)) m.mutate();
  };
  const vols: PickableVolume[] = c.volumes.map((v) => ({ id: v.volumeId, code: v.code, ordinal: v.ordinal, state: 'with-courier' }));
  return (
    <ActionDialog title="Confirmar devolução" description={c.trackingCode} confirm="Confirmar devolução" busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={labels} />
      <StaleAware error={m.error} onReload={onReload} />
      <VolumePicker id={errors.id('volumeIds')} legend="Volumes devolvidos" volumes={vols} value={volumes} onChange={setVolumes} blocked={(v) => (pending.some((p) => p.volumeId === v.id) ? undefined : 'Já resolvido nesta tratativa.')} error={errors.error('volumeIds')} />
      <p className="lf-hint">Cada volume precisa estar com o entregador da devolução.</p>
      <div className="lf-grid-2">
        <SelectField
          id={errors.id('proofId')}
          label="Comprovante de devolução"
          required
          value={proofId}
          onChange={(e) => setProofId(e.target.value)}
          placeholder={proofs.isPending ? 'Carregando…' : proofs.data?.length ? 'Selecione' : 'Nenhum comprovante validado'}
          options={(proofs.data ?? []).map((p) => ({ value: p.id, label: `${p.receiverName} · ${proofMethod[p.method]} · ${formatDateTime(p.occurredAt)}` }))}
          error={errors.error('proofId')}
        />
        <TextField id={errors.id('occurredAt')} label="Momento" type="datetime-local" required value={occurred} onChange={(e) => setOccurred(e.target.value)} error={errors.error('occurredAt')} />
      </div>
      {perms.has('comprovantes.create') ? (
        <div>
          <Button size="sm" variant="secondary" onClick={() => setCreating(true)}>
            Novo comprovante de devolução
          </Button>
        </div>
      ) : null}
      {creating ? (
        <ProofCreateDialog
          shipmentId={c.shipmentId}
          trackingCode={c.trackingCode}
          kind="return"
          onClose={() => setCreating(false)}
          onCreated={(p) => {
            if (p.status === 'validated') setProofId(p.id);
            void proofs.refetch();
          }}
        />
      ) : null}
    </ActionDialog>
  );
}

function LossDialog({ c, stage, onClose, onReload }: { c: ReverseDetail; stage: 'propose' | 'approve'; onClose: () => void; onReload: () => void }) {
  const toast = useToast();
  const invalidate = useInvalidate();
  const labels = { volumeIds: 'Volumes', evidenceId: 'Evidência', reason: 'Motivo' };
  const errors = useFormErrors('perda-reversa', Object.keys(labels));
  const proposed = stage === 'approve' ? c.lossVolumeIds : [];
  const [volumes, setVolumes] = useState<Id[]>(proposed);
  const [evidence, setEvidence] = useState<Id[]>(stage === 'approve' && c.evidenceId ? [c.evidenceId] : []);
  const [reason, setReason] = useState('');
  const m = useMutation({
    mutationFn: () => reverseApi.recordLoss(c.id, c.version, { volumeIds: volumes, evidenceId: evidence[0] ?? '', reason: reason.trim(), stage }),
    onSuccess: () => {
      invalidate();
      toast.success(stage === 'approve' ? 'Perda aprovada e registrada.' : 'Perda proposta; aguarda aprovação de outra pessoa.');
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = {};
    if (volumes.length === 0) e.volumeIds = 'Escolha os volumes.';
    if (evidence.length === 0) e.evidenceId = 'Anexe a evidência.';
    if (!reason.trim()) e.reason = 'Informe o motivo.';
    if (errors.setLocal(e)) m.mutate();
  };
  const vols: PickableVolume[] = c.volumes.map((v) => ({ id: v.volumeId, code: v.code, ordinal: v.ordinal, state: 'with-courier' }));
  const open = c.volumes.filter((v) => v.state === 'pending' || v.state === 'scheduled').map((v) => v.volumeId);
  return (
    <ActionDialog title={stage === 'approve' ? 'Aprovar perda' : 'Propor perda'} description={c.trackingCode} confirm={stage === 'approve' ? 'Aprovar perda' : 'Propor perda'} danger busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={labels} />
      <StaleAware error={m.error} onReload={onReload} />
      {stage === 'approve' ? (
        <Alert tone="warning" title="Dupla aprovação">
          Proposta: {c.lossReason ?? '—'}. A aprovação precisa ser feita por outra pessoa e registra o extravio definitivo.
        </Alert>
      ) : null}
      <VolumePicker id={errors.id('volumeIds')} legend="Volumes extraviados" volumes={vols} value={volumes} onChange={setVolumes} blocked={(v) => (stage === 'approve' ? (proposed.includes(v.id) ? undefined : 'Fora da proposta.') : open.includes(v.id) ? undefined : 'Já resolvido.')} error={errors.error('volumeIds')} />
      {stage === 'propose' ? (
        <div id={errors.id('evidenceId')} tabIndex={-1}>
          <Attachments purpose="incident" branchId={c.branchId} clientId={c.clientId} value={evidence} onChange={setEvidence} label="Evidência (obrigatória)" max={1} />
          {errors.error('evidenceId') ? <p className="lf-field-error">{errors.error('evidenceId')}</p> : null}
        </div>
      ) : null}
      <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
    </ActionDialog>
  );
}

function CompensateReturnDialog({ c, onClose, onReload }: { c: ReverseDetail; onClose: () => void; onReload: () => void }) {
  const toast = useToast();
  const invalidate = useInvalidate();
  const labels = { volumeIds: 'Volumes', occurredAt: 'Momento', evidenceId: 'Evidência', reason: 'Motivo' };
  const errors = useFormErrors('compensar-devolucao', Object.keys(labels));
  const returned = c.volumes.filter((v) => v.state === 'returned').map((v) => v.volumeId);
  const [volumes, setVolumes] = useState<Id[]>(returned);
  const [occurred, setOccurred] = useState(nowLocal);
  const [evidence, setEvidence] = useState<Id[]>([]);
  const [reason, setReason] = useState('');
  const m = useMutation({
    mutationFn: () => reverseApi.compensateReturn(c.id, c.version, { volumeIds: volumes, occurredAt: fromLocalInput(occurred), evidenceId: evidence[0] ?? '', reason: reason.trim() }),
    onSuccess: () => {
      invalidate();
      toast.success('Devolução compensada; posse restaurada ao entregador.');
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = checkOccurred(occurred);
    if (volumes.length === 0) e.volumeIds = 'Escolha os volumes.';
    if (evidence.length === 0) e.evidenceId = 'Anexe a evidência.';
    if (!reason.trim()) e.reason = 'Informe o motivo.';
    if (errors.setLocal(e)) m.mutate();
  };
  const vols: PickableVolume[] = c.volumes.map((v) => ({ id: v.volumeId, code: v.code, ordinal: v.ordinal, state: v.state === 'returned' ? 'returned' : 'with-courier' }));
  return (
    <ActionDialog title="Compensar devolução" description={c.trackingCode} confirm="Compensar" danger busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={labels} />
      <StaleAware error={m.error} onReload={onReload} />
      <VolumePicker id={errors.id('volumeIds')} legend="Volumes devolvidos" volumes={vols} value={volumes} onChange={setVolumes} blocked={(v) => (returned.includes(v.id) ? undefined : 'Não devolvido.')} error={errors.error('volumeIds')} />
      <TextField id={errors.id('occurredAt')} label="Momento" type="datetime-local" required value={occurred} onChange={(e) => setOccurred(e.target.value)} error={errors.error('occurredAt')} />
      <div id={errors.id('evidenceId')} tabIndex={-1}>
        <Attachments purpose="incident" branchId={c.branchId} clientId={c.clientId} value={evidence} onChange={setEvidence} label="Evidência (obrigatória)" max={1} />
        {errors.error('evidenceId') ? <p className="lf-field-error">{errors.error('evidenceId')}</p> : null}
      </div>
      <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
    </ActionDialog>
  );
}

/** TL-19-02 · detalhe da tratativa reversa: volumes, decisão, programação, devolução e perda. */
export function ReverseDetailPage() {
  const { id = '' } = useParams();
  const perms = usePermissions();
  const toast = useToast();
  const invalidate = useInvalidate();
  const [action, setAction] = useState<ReverseAction>();
  const query = useQuery({ queryKey: [...REVERSE_KEY, 'detail', id], queryFn: ({ signal }) => reverseApi.get(id, signal) });
  const delivery = useQuery({
    queryKey: [...DELIVERIES_KEY, 'detail', query.data?.shipmentId],
    queryFn: ({ signal }) => deliveriesApi.get(query.data?.shipmentId ?? '', signal),
    enabled: !!query.data && perms.has('entregas.read'),
  });
  const cancel = useMutation({
    mutationFn: ({ c, reason }: { c: ReverseDetail; reason: string }) => reverseApi.cancel(c.id, c.version, reason),
    onSuccess: () => {
      invalidate();
      toast.success('Tratativa cancelada.');
      setAction(undefined);
    },
  });
  if (query.isPending) return <LoadingState rows={6} />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  const c = query.data;
  const reload = () => void query.refetch();
  const live = !['completed', 'canceled', 'rejected'].includes(c.status);
  const lossPending = c.lossVolumeIds.length > 0 && !!c.lossProposedBy;
  const can = {
    decide: perms.has('reversa.decide') && c.status === 'requested' && c.kind !== 'loss',
    schedule: perms.has('reversa.schedule') && c.kind === 'redelivery' && c.status === 'approved',
    confirm: perms.has('reversa.confirm-return') && c.kind === 'return' && ['approved', 'scheduled', 'executing', 'partial'].includes(c.status),
    loss: perms.has('reversa.record-loss') && live && c.status !== 'requested',
    compensate: perms.has('reversa.compensate-return') && c.kind === 'return' && c.volumes.some((v) => v.state === 'returned'),
    cancel: perms.has('reversa.cancel') && ['requested', 'approved', 'scheduled'].includes(c.status),
  };
  return (
    <div className="lf-page">
      <PageHeader
        title={`${reverseKind[c.kind]} · ${c.trackingCode}`}
        crumbs={[{ label: 'Operação' }, { label: 'Reversa', to: '/admin/operacao/reversa' }, { label: `${reverseKind[c.kind]} ${c.trackingCode}` }]}
        description={
          <span className="lf-row">
            <StatusBadge {...reverseStatus[c.status]} />
            <span>{c.channel === 'client' ? 'Solicitada pelo cliente' : 'Aberta pela operação'}</span>
          </span>
        }
      />
      <div className="lf-detail">
        <div className="lf-detail-main">
          <section className="lf-panel" aria-labelledby="reversa-resumo">
            <div className="lf-panel-header">
              <h2 id="reversa-resumo">Resumo</h2>
            </div>
            <div className="lf-panel-body">
              <dl className="lf-dl lf-dl--grid">
                <div>
                  <dt>Encomenda</dt>
                  <dd>
                    <Link to={`/admin/operacao/entregas/${c.shipmentId}`}>{c.trackingCode}</Link>
                  </dd>
                </div>
                <div>
                  <dt>Motivo</dt>
                  <dd>{c.reason}</dd>
                </div>
                <div>
                  <dt>Janela</dt>
                  <dd>{formatWindow(c.window)}</dd>
                </div>
                <div>
                  <dt>Tentativas concedidas</dt>
                  <dd>{c.attemptsGranted ?? '—'}</dd>
                </div>
                <div>
                  <dt>Cobrança adicional</dt>
                  <dd>{c.extraCharge ? `R$ ${c.extraCharge.replace('.', ',')}` : '—'}</dd>
                </div>
                <div>
                  <dt>Decidida em</dt>
                  <dd>{formatDateTime(c.decidedAt)}</dd>
                </div>
              </dl>
              {c.decisionReason ? <p className="lf-muted">Decisão: {c.decisionReason}</p> : null}
              {c.destination ? (
                <p>
                  Destino da devolução: <strong>{c.destination.name}</strong> · {formatAddress(c.destination.address)}
                </p>
              ) : null}
              {lossPending ? (
                <Alert tone="warning" title="Perda proposta">
                  {volumeCodes(c.lossVolumeIds, c.volumes.map((v) => ({ id: v.volumeId, code: v.code, ordinal: v.ordinal })))} · {c.lossReason}. Aguarda aprovação de outra pessoa.
                </Alert>
              ) : null}
              {c.cancelReason ? <Alert tone="info" title="Cancelada">{c.cancelReason}</Alert> : null}
            </div>
          </section>
          <section className="lf-panel" aria-labelledby="reversa-volumes">
            <div className="lf-panel-header">
              <h2 id="reversa-volumes">Volumes</h2>
            </div>
            <ul className="lf-panel-body lf-stack-sm">
              {c.volumes.map((v) => (
                <li key={v.volumeId} className="lf-row">
                  <span>
                    Volume {v.ordinal} · <span className="lf-code">{v.code}</span>
                  </span>
                  <StatusBadge {...reverseVolumeState[v.state]} />
                  {v.resolvedAt ? <span className="lf-hint">{formatDateTime(v.resolvedAt)}</span> : null}
                  {v.proofId ? <Link to={`/admin/operacao/comprovantes/${v.proofId}`}>Comprovante</Link> : null}
                </li>
              ))}
            </ul>
          </section>
          <section className="lf-panel" aria-labelledby="reversa-historico">
            <div className="lf-panel-header">
              <h2 id="reversa-historico">Linha do tempo</h2>
            </div>
            <div className="lf-panel-body">
              <Timeline events={c.timeline} />
            </div>
          </section>
        </div>
        <aside className="lf-detail-side" aria-label="Ações da tratativa">
          {Object.values(can).some(Boolean) ? (
            <section className="lf-panel lf-actions-panel" aria-labelledby="reversa-acoes">
              <div className="lf-panel-header">
                <h2 id="reversa-acoes">Ações</h2>
              </div>
              <div className="lf-panel-body">
                {can.decide ? (
                  <Button variant="primary" onClick={() => setAction('decide')}>
                    Decidir
                  </Button>
                ) : null}
                {can.schedule ? (
                  <Button variant="primary" onClick={() => setAction('schedule')}>
                    Programar reentrega
                  </Button>
                ) : null}
                {can.confirm ? (
                  <Button variant="primary" onClick={() => setAction('confirm')}>
                    Confirmar devolução
                  </Button>
                ) : null}
                {can.loss ? (
                  <Button variant="danger" onClick={() => setAction('loss')}>
                    {lossPending ? 'Aprovar perda' : 'Propor perda'}
                  </Button>
                ) : null}
                {can.compensate ? (
                  <Button variant="secondary" onClick={() => setAction('compensate')}>
                    Compensar devolução
                  </Button>
                ) : null}
                {can.cancel ? (
                  <Button variant="danger" onClick={() => { cancel.reset(); setAction('cancel'); }}>
                    Cancelar tratativa
                  </Button>
                ) : null}
              </div>
            </section>
          ) : (
            <Alert tone="info">Nenhuma ação disponível para a situação atual ou para o seu perfil.</Alert>
          )}
          {delivery.data ? (
            <p className="lf-hint">
              Encomenda: tentativas {delivery.data.attempts} de {delivery.data.attemptLimit}.
            </p>
          ) : null}
        </aside>
      </div>
      {action === 'decide' ? <DecideDialog c={c} onClose={() => setAction(undefined)} onReload={reload} /> : null}
      {action === 'schedule' ? <ScheduleDialog c={c} onClose={() => setAction(undefined)} onReload={reload} /> : null}
      {action === 'confirm' ? <ConfirmReturnDialog c={c} onClose={() => setAction(undefined)} onReload={reload} /> : null}
      {action === 'loss' ? <LossDialog c={c} stage={lossPending ? 'approve' : 'propose'} onClose={() => setAction(undefined)} onReload={reload} /> : null}
      {action === 'compensate' ? <CompensateReturnDialog c={c} onClose={() => setAction(undefined)} onReload={reload} /> : null}
      <ConfirmDialog
        open={action === 'cancel'}
        onCancel={() => setAction(undefined)}
        onConfirm={(reason) => cancel.mutate({ c, reason })}
        title="Cancelar tratativa"
        confirmLabel="Cancelar tratativa"
        danger
        requireReason
        busy={cancel.isPending}
        error={cancel.error ? <MutationError error={cancel.error} onReload={reload} /> : undefined}
      >
        <p>
          A {reverseKind[c.kind].toLowerCase()} de <strong>{c.trackingCode}</strong> será cancelada e os volumes liberados. Tratativas em execução ou parciais não podem ser canceladas.
        </p>
      </ConfirmDialog>
    </div>
  );
}
