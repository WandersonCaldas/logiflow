import { useMemo, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  commissionsApi,
  type CommissionPolicyInput,
  type CommissionPolicyView,
  type CommissionQuote,
  type CommissionView,
  type SettlementDetail,
  type SettlementView,
} from '../../../api/financeiro';
import type { Id } from '../../../api/types';
import { useAuth, usePermissions } from '../../../auth/session';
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
import { uuidv4 } from '../../../lib/uuid';
import { MutationError } from '../../shared/common';
import { branchLabel, decimalInput, fromLocalInput, todayIn, toLocalInput, useBranches } from '../cadastros/shared';
import { useIdempotencyKey } from '../../operacao/shared';
import { options } from '../../operacao/entregasShared';
import { ActionDialog } from '../operacao/common';
import { formatMoney } from './shared';
import {
  commissionEvent,
  commissionPending,
  commissionStatus,
  courierLabel,
  exclusiveEnd,
  formatPeriod,
  isMoney,
  isPct,
  monthBounds,
  paymentMethods,
  policyEvents,
  policySituation,
  settlementStatus,
  sumMoney,
  useCourierOptions,
} from './billingShared';

/** PK-10 · M22 no portal administrativo: políticas (TL-22-01), lançamentos (TL-22-02) e acertos (TL-22-03/04). */

const COMMISSION_KEY = ['admin', 'commissions'] as const;
const ZONE = 'America/Sao_Paulo';

function useInvalidateCommissions() {
  const qc = useQueryClient();
  return () => void qc.invalidateQueries({ queryKey: COMMISSION_KEY });
}

const opts = (list: { id: Id; code: string; name: string }[] | undefined) => (list ?? []).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }));

const unitLabels = { shipment: 'Por encomenda', volume: 'Por volume' } as const;
const modeLabels = { fixed: 'Valor fixo', percentage: 'Percentual do frete' } as const;

function rateLabel(p: { mode: string; amount: string | null; pct: string | null }): string {
  return p.mode === 'fixed' ? formatMoney(p.amount) : `${(p.pct ?? '').replace('.', ',')}%`;
}

// ================================================================================================ políticas

interface PolicyForm {
  branchId: string;
  courierId: string;
  eventType: CommissionPolicyInput['eventType'];
  unit: CommissionPolicyInput['unit'];
  mode: CommissionPolicyInput['mode'];
  amount: string;
  pct: string;
  includeExtras: boolean;
  from: string;
  until: string;
}

const POLICY_LABELS = {
  branchId: 'Filial',
  courierId: 'Entregador',
  eventType: 'Evento',
  unit: 'Base',
  mode: 'Modo',
  amount: 'Valor',
  pct: 'Percentual',
  from: 'Início da vigência',
  until: 'Fim da vigência',
};

export function checkPolicy(f: PolicyForm, editing: boolean): Record<string, string> {
  const e: Record<string, string> = {};
  if (f.mode === 'fixed' && !isMoney(f.amount)) e.amount = 'Informe um valor positivo com até 2 casas.';
  if (f.mode === 'percentage' && !isPct(f.pct)) e.pct = 'Informe um percentual entre 0 e 100 (até 4 casas).';
  if (!f.from) e.from = 'Informe o início da vigência.';
  else if (!editing && new Date(f.from).getTime() < Date.now() - 60_000) e.from = 'A vigência não pode começar no passado.';
  if (f.until && f.from && new Date(f.until) <= new Date(f.from)) e.until = 'O fim deve ser posterior ao início.';
  return e;
}

/** EP-22-03 · versão nova (If-None-Match) ou alteração (If-Match): versões vigentes ou usadas só podem ser encerradas. */
function PolicyDialog({ policy, onClose }: { policy?: CommissionPolicyView; onClose: () => void }) {
  const toast = useToast();
  const invalidate = useInvalidateCommissions();
  const branches = useBranches();
  const couriers = useCourierOptions();
  const errors = useFormErrors('politica-comissao', Object.keys(POLICY_LABELS));
  const [id] = useState(() => policy?.id ?? uuidv4());
  const locked = !!policy && policy.situation !== 'scheduled';
  const [f, setF] = useState<PolicyForm>(() =>
    policy
      ? {
          branchId: policy.branchId ?? '',
          courierId: policy.courierId ?? '',
          eventType: policy.eventType,
          unit: policy.unit,
          mode: policy.mode,
          amount: policy.amount ?? '',
          pct: policy.pct ?? '',
          includeExtras: policy.includeExtras,
          from: toLocalInput(policy.from),
          until: policy.until ? toLocalInput(policy.until) : '',
        }
      : { branchId: '', courierId: '', eventType: 'delivery', unit: 'shipment', mode: 'fixed', amount: '', pct: '', includeExtras: false, from: toLocalInput(undefined), until: '' },
  );
  const set = (patch: Partial<PolicyForm>) => setF((x) => ({ ...x, ...patch }));
  const m = useMutation({
    mutationFn: () =>
      commissionsApi.savePolicy(id, policy?.version, {
        branchId: f.branchId || null,
        courierId: f.courierId || null,
        eventType: f.eventType,
        unit: f.unit,
        mode: f.mode,
        amount: f.mode === 'fixed' ? f.amount.trim() : null,
        pct: f.mode === 'percentage' ? f.pct.trim() : null,
        includeExtras: f.includeExtras,
        from: fromLocalInput(f.from),
        until: f.until ? fromLocalInput(f.until) : null,
      }),
    onSuccess: () => {
      invalidate();
      toast.success(policy ? 'Política atualizada.' : 'Versão da política criada.');
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    if (errors.setLocal(checkPolicy(f, !!policy))) m.mutate();
  };
  const courierChoices = (couriers.data ?? []).filter((c) => !f.branchId || c.branchIds.includes(f.branchId));
  return (
    <ActionDialog
      title={policy ? `Política · revisão ${policy.revision}` : 'Nova versão de política'}
      description={policy ? undefined : 'A versão anterior do mesmo escopo é encerrada no início desta.'}
      confirm={policy ? 'Salvar política' : 'Criar versão'}
      busy={m.isPending}
      onClose={onClose}
      onConfirm={submit}
      wide
    >
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={POLICY_LABELS} />
      <MutationError error={m.error && !errors.general.length && !Object.keys(errors.fields).length ? m.error : null} />
      {locked ? <Alert tone="info">Versão vigente ou já usada em lançamentos: só o fim da vigência pode ser informado.</Alert> : null}
      <div className="lf-grid-2">
        <SelectField id={errors.id('branchId')} label="Filial" value={f.branchId} disabled={!!policy} onChange={(e) => set({ branchId: e.target.value, courierId: '' })} placeholder="Todas (geral)" options={opts(branches.data)} error={errors.error('branchId')} />
        <SelectField id={errors.id('courierId')} label="Entregador" value={f.courierId} disabled={!!policy} onChange={(e) => set({ courierId: e.target.value })} placeholder="Todos da filial" options={opts(courierChoices)} error={errors.error('courierId')} />
        <SelectField id={errors.id('eventType')} label="Evento" required value={f.eventType} disabled={!!policy} onChange={(e) => set({ eventType: e.target.value as PolicyForm['eventType'] })} options={options(policyEvents)} error={errors.error('eventType')} />
        <SelectField id={errors.id('unit')} label="Base" required value={f.unit} disabled={locked} onChange={(e) => set({ unit: e.target.value as PolicyForm['unit'] })} options={options(unitLabels)} error={errors.error('unit')} />
        <SelectField id={errors.id('mode')} label="Modo" required value={f.mode} disabled={locked} onChange={(e) => set({ mode: e.target.value as PolicyForm['mode'] })} options={options(modeLabels)} error={errors.error('mode')} />
        {f.mode === 'fixed' ? (
          <TextField id={errors.id('amount')} label="Valor (R$)" inputMode="decimal" required disabled={locked} value={f.amount} onChange={(e) => set({ amount: decimalInput(e.target.value) })} error={errors.error('amount')} />
        ) : (
          <TextField id={errors.id('pct')} label="Percentual (%)" inputMode="decimal" required disabled={locked} value={f.pct} onChange={(e) => set({ pct: decimalInput(e.target.value) })} error={errors.error('pct')} />
        )}
        <TextField id={errors.id('from')} label="Início da vigência" type="datetime-local" required disabled={locked} value={f.from} onChange={(e) => set({ from: e.target.value })} error={errors.error('from')} />
        <TextField id={errors.id('until')} label="Fim da vigência" type="datetime-local" hint="Vazio: sem fim previsto." value={f.until} onChange={(e) => set({ until: e.target.value })} error={errors.error('until')} />
      </div>
      {f.mode === 'percentage' ? <Checkbox label="Incluir extras do frete na base" checked={f.includeExtras} disabled={locked} onChange={(e) => set({ includeExtras: e.target.checked })} /> : null}
    </ActionDialog>
  );
}

/** TL-22-01 · Políticas de comissão (`/admin/financeiro/politicas-comissao`). */
export function PoliciesPage() {
  const perms = usePermissions();
  const [editing, setEditing] = useState<CommissionPolicyView | 'new'>();
  const list = useListParams(['branchId', 'courierId', 'eventType'], { sort: '-from' });
  const branches = useBranches();
  const couriers = useCourierOptions();
  const query = useQuery({
    queryKey: [...COMMISSION_KEY, 'policies', list.page, list.pageSize, list.sort, list.filters],
    queryFn: ({ signal }) => commissionsApi.policies({ page: list.page, pageSize: list.pageSize, sort: list.sort, ...list.filters }, signal),
    placeholderData: keepPreviousData,
  });
  const columns: Column<CommissionPolicyView>[] = [
    {
      key: 'scope',
      header: 'Recurso',
      wrap: true,
      render: (p) => (p.courierId ? courierLabel(couriers.data, p.courierId) : p.branchId ? `Filial ${branchLabel(branches.data, p.branchId)}` : 'Geral'),
    },
    { key: 'event', header: 'Evento', sortKey: 'eventType', render: (p) => commissionEvent[p.eventType] },
    { key: 'mode', header: 'Modo', render: (p) => `${rateLabel(p)} · ${unitLabels[p.unit]}` },
    { key: 'from', header: 'Vigência', sortKey: 'from', wrap: true, render: (p) => `${formatDateTime(p.from)} → ${p.until ? formatDateTime(p.until) : 'sem fim'}` },
    { key: 'revision', header: 'Versão', sortKey: 'revision', align: 'right', render: (p) => p.revision },
    { key: 'situation', header: 'Situação', render: (p) => <StatusBadge {...(policySituation[p.situation] ?? { label: p.situation, tone: 'neutral' })} /> },
    {
      key: 'actions',
      header: 'Ações',
      hideHeader: true,
      actions: true,
      render: (p) =>
        perms.has('comissoes.manage-policy') && p.situation !== 'ended' ? (
          <Button size="sm" variant="ghost" onClick={() => setEditing(p)}>
            {p.situation === 'scheduled' ? 'Editar' : 'Encerrar'}
          </Button>
        ) : null,
    },
  ];
  return (
    <div className="lf-page">
      <PageHeader
        title="Políticas de comissão"
        crumbs={[{ label: 'Financeiro' }, { label: 'Políticas de comissão' }]}
        count={query.data?.total}
        description="Regras versionadas por evento: a mais específica (entregador, filial, geral) vigente na data do desfecho calcula o lançamento."
        actions={
          perms.has('comissoes.manage-policy') ? (
            <Button variant="primary" onClick={() => setEditing('new')}>
              Nova versão
            </Button>
          ) : null
        }
      />
      <ListBody
        query={query}
        filters={
          <>
            <FilterSelect label="Evento" value={list.filters.eventType ?? ''} onChange={(e) => list.update({ eventType: e.target.value })} placeholder="Todos" options={options(policyEvents)} />
            <FilterSelect label="Filial" value={list.filters.branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={opts(branches.data)} />
            <FilterSelect label="Entregador" value={list.filters.courierId ?? ''} onChange={(e) => list.update({ courierId: e.target.value })} placeholder="Todos" options={opts(couriers.data)} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Políticas de comissão', columns, rowKey: (p) => p.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhuma política cadastrada."
        emptyText="Sem política vigente, os desfechos geram lançamentos pendentes."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      {editing ? <PolicyDialog policy={editing === 'new' ? undefined : editing} onClose={() => setEditing(undefined)} /> : null}
    </div>
  );
}

// ================================================================================================ lançamentos

const SIM_LABELS = { branchId: 'Filial', courierId: 'Entregador', eventType: 'Evento', occurredAt: 'Data do evento', base: 'Base (frete)', unitCount: 'Unidades' };

/** EP-22-05 · simulação sem gravar. */
function SimulationDialog({ onClose }: { onClose: () => void }) {
  const branches = useBranches();
  const couriers = useCourierOptions();
  const errors = useFormErrors('simular-comissao', Object.keys(SIM_LABELS));
  const [branchId, setBranchId] = useState('');
  const [courierId, setCourierId] = useState('');
  const [eventType, setEventType] = useState('delivery');
  const [occurredAt, setOccurredAt] = useState(() => toLocalInput(new Date().toISOString()));
  const [base, setBase] = useState('');
  const [unitCount, setUnitCount] = useState('1');
  const [quote, setQuote] = useState<CommissionQuote>();
  const m = useMutation({
    mutationFn: () => commissionsApi.simulate({ branchId, courierId, eventType, occurredAt: fromLocalInput(occurredAt), base: base.trim() || '0', unitCount: Number(unitCount) }),
    onSuccess: setQuote,
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = {};
    if (!branchId) e.branchId = 'Escolha a filial.';
    if (!courierId) e.courierId = 'Escolha o entregador.';
    if (!occurredAt) e.occurredAt = 'Informe a data.';
    if (base.trim() && !isMoney(base, { allowZero: true })) e.base = 'Informe um valor com até 2 casas.';
    if (!/^\d{1,4}$/.test(unitCount) || Number(unitCount) < 1) e.unitCount = 'Informe ao menos 1 unidade.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Simular comissão" description="Calcula com a política vigente, sem gravar lançamento." confirm="Simular" busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={SIM_LABELS} />
      <div className="lf-grid-2">
        <SelectField id={errors.id('branchId')} label="Filial" required value={branchId} onChange={(e) => setBranchId(e.target.value)} placeholder="Selecione" options={opts(branches.data)} error={errors.error('branchId')} />
        <SelectField
          id={errors.id('courierId')}
          label="Entregador"
          required
          value={courierId}
          onChange={(e) => setCourierId(e.target.value)}
          placeholder="Selecione"
          options={opts((couriers.data ?? []).filter((c) => !branchId || c.branchIds.includes(branchId)))}
          error={errors.error('courierId')}
        />
        <SelectField id={errors.id('eventType')} label="Evento" required value={eventType} onChange={(e) => setEventType(e.target.value)} options={options(policyEvents)} error={errors.error('eventType')} />
        <TextField id={errors.id('occurredAt')} label="Data do evento" type="datetime-local" required value={occurredAt} onChange={(e) => setOccurredAt(e.target.value)} error={errors.error('occurredAt')} />
        <TextField id={errors.id('base')} label="Base (frete, R$)" inputMode="decimal" hint="Usada nas políticas percentuais." value={base} onChange={(e) => setBase(decimalInput(e.target.value))} error={errors.error('base')} />
        <TextField id={errors.id('unitCount')} label="Unidades" inputMode="numeric" required value={unitCount} onChange={(e) => setUnitCount(e.target.value.replace(/\D/g, ''))} error={errors.error('unitCount')} />
      </div>
      {quote ? (
        <div role="status" aria-live="polite">
          {quote.amount !== null ? (
            <Alert tone="success" title={`Comissão simulada: ${formatMoney(quote.amount)}`}>
              {quote.formula ?? ''}
            </Alert>
          ) : (
            <Alert tone="warning" title="Sem valor calculado">
              {commissionPending[quote.pendingReason ?? ''] ?? quote.pendingReason}
            </Alert>
          )}
        </div>
      ) : null}
    </ActionDialog>
  );
}

const COMP_LABELS = { amount: 'Valor', reason: 'Motivo' };

/** EP-22-12 · compensação com motivo (lançamento negativo; o original é preservado). */
function CompensationDialog({ row, onClose }: { row: CommissionView; onClose: () => void }) {
  const toast = useToast();
  const invalidate = useInvalidateCommissions();
  const errors = useFormErrors('compensar-comissao', Object.keys(COMP_LABELS));
  const [key, renewKey] = useIdempotencyKey();
  const open = sumMoney([row.amount, row.compensated]);
  const [amount, setAmount] = useState(open);
  const [reason, setReason] = useState('');
  const m = useMutation({
    mutationFn: () => commissionsApi.compensate(row.id, { amount: amount.trim(), reason: reason.trim() }, key),
    onSuccess: () => {
      renewKey();
      invalidate();
      toast.success('Compensação registrada; entra no próximo acerto do entregador.');
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = {};
    if (!isMoney(amount)) e.amount = 'Informe um valor positivo com até 2 casas.';
    else if (Number(amount) > Number(open)) e.amount = `A compensação não pode passar de ${formatMoney(open)}.`;
    if (!reason.trim()) e.reason = 'Informe o motivo.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Compensar comissão" description={`${commissionEvent[row.eventType]} de ${formatMoney(row.amount)} em ${formatDateTime(row.occurredAt)}`} confirm="Compensar" danger busy={m.isPending} onClose={onClose} onConfirm={submit}>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={COMP_LABELS} />
      <TextField id={errors.id('amount')} label="Valor a compensar (R$)" inputMode="decimal" required value={amount} onChange={(e) => setAmount(decimalInput(e.target.value))} error={errors.error('amount')} />
      <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
    </ActionDialog>
  );
}

/** TL-22-02 · Lançamentos de comissão (`/admin/financeiro/comissoes`). */
export function CommissionsPage() {
  const perms = usePermissions();
  const [simulating, setSimulating] = useState(false);
  const [compensating, setCompensating] = useState<CommissionView>();
  const list = useListParams(['status', 'eventType', 'branchId', 'courierId'], { sort: '-occurredAt' });
  const branches = useBranches();
  const couriers = useCourierOptions();
  const query = useQuery({
    queryKey: [...COMMISSION_KEY, 'list', list.page, list.pageSize, list.sort, list.filters],
    queryFn: ({ signal }) => commissionsApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, ...list.filters }, signal),
    placeholderData: keepPreviousData,
  });
  const columns: Column<CommissionView>[] = [
    { key: 'occurred', header: 'Data', sortKey: 'occurredAt', muted: true, render: (c) => formatDateTime(c.occurredAt) },
    { key: 'courier', header: 'Entregador', wrap: true, render: (c) => courierLabel(couriers.data, c.courierId) },
    {
      key: 'event',
      header: 'Evento',
      wrap: true,
      render: (c) => (
        <span className="lf-stack-sm">
          <span>{commissionEvent[c.eventType]}</span>
          {c.shipmentId && perms.has('encomendas.read') ? (
            <Link className="lf-hint" to={`/admin/operacao/encomendas/${c.shipmentId}`}>
              Encomenda
            </Link>
          ) : null}
        </span>
      ),
    },
    { key: 'base', header: 'Base', align: 'right', render: (c) => formatMoney(c.base) },
    { key: 'rate', header: 'Regra', wrap: true, muted: true, render: (c) => c.formula || '—' },
    { key: 'amount', header: 'Valor', sortKey: 'amount', align: 'right', render: (c) => formatMoney(c.amount) },
    {
      key: 'lot',
      header: 'Acerto',
      render: (c) => (c.settlementId && perms.has('comissoes.read-lots') ? <Link to={`/admin/financeiro/acertos/${c.settlementId}`}>Abrir acerto</Link> : '—'),
    },
    {
      key: 'status',
      header: 'Situação',
      sortKey: 'status',
      wrap: true,
      render: (c) => (
        <span className="lf-stack-sm">
          <StatusBadge {...commissionStatus[c.status]} />
          {c.status === 'pending' && c.reason ? <span className="lf-hint">{commissionPending[c.reason] ?? c.reason}</span> : null}
        </span>
      ),
    },
    {
      key: 'actions',
      header: 'Ações',
      hideHeader: true,
      actions: true,
      render: (c) =>
        perms.has('comissoes.reverse') && (c.status === 'committed' || c.status === 'paid') && c.amount.charAt(0) !== '-' && Number(sumMoney([c.amount, c.compensated])) > 0 ? (
          <Button size="sm" variant="ghost" onClick={() => setCompensating(c)}>
            Compensar
          </Button>
        ) : null,
    },
  ];
  return (
    <div className="lf-page">
      <PageHeader
        title="Lançamentos de comissão"
        crumbs={[{ label: 'Financeiro' }, { label: 'Comissões' }]}
        count={query.data?.total}
        description="Um lançamento por desfecho elegível e entregador; compensações preservam o original."
        actions={
          perms.has('comissoes.simulate') ? (
            <Button variant="secondary" onClick={() => setSimulating(true)}>
              Simular
            </Button>
          ) : null
        }
      />
      <ListBody
        query={query}
        filters={
          <>
            <FilterSelect label="Situação" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={options(commissionStatus)} />
            <FilterSelect label="Tipo" value={list.filters.eventType ?? ''} onChange={(e) => list.update({ eventType: e.target.value })} placeholder="Todos" options={options(commissionEvent)} />
            <FilterSelect label="Filial" value={list.filters.branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={opts(branches.data)} />
            <FilterSelect label="Entregador" value={list.filters.courierId ?? ''} onChange={(e) => list.update({ courierId: e.target.value })} placeholder="Todos" options={opts(couriers.data)} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Lançamentos de comissão', columns, rowKey: (c) => c.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum lançamento encontrado."
        emptyText="Entregas, tentativas, coletas e devoluções concluídas geram lançamentos conforme as políticas."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      {simulating ? <SimulationDialog onClose={() => setSimulating(false)} /> : null}
      {compensating ? <CompensationDialog row={compensating} onClose={() => setCompensating(undefined)} /> : null}
    </div>
  );
}

// ================================================================================================ acertos

const LOT_LABELS = { branchId: 'Filial', courierId: 'Entregador', 'period.from': 'Período: início', 'period.to': 'Período: fim', commissionIds: 'Lançamentos' };

/** EP-22-08 · rascunho com os lançamentos elegíveis do entregador no período. */
function SettlementDraftDialog({ onClose }: { onClose: () => void }) {
  const toast = useToast();
  const navigate = useNavigate();
  const invalidate = useInvalidateCommissions();
  const branches = useBranches();
  const couriers = useCourierOptions();
  const errors = useFormErrors('novo-acerto', Object.keys(LOT_LABELS));
  const [key, renewKey] = useIdempotencyKey();
  const month = monthBounds(todayIn(ZONE));
  const [branchId, setBranchId] = useState('');
  const [courierId, setCourierId] = useState('');
  const [from, setFrom] = useState(month.from);
  const [to, setTo] = useState(month.to);
  const [selected, setSelected] = useState<Id[]>([]);
  const eligible = useQuery({
    queryKey: [...COMMISSION_KEY, 'eligible', branchId, courierId, from, to],
    queryFn: ({ signal }) => commissionsApi.list({ branchId, courierId, status: 'eligible', from, to: exclusiveEnd(to), pageSize: 100, sort: 'occurredAt' }, signal),
    select: (p) => p.items.filter((c) => !c.settlementId),
    enabled: !!branchId && !!courierId && !!from && !!to && to >= from,
  });
  const rows = useMemo(() => eligible.data ?? [], [eligible.data]);
  const total = sumMoney(rows.filter((c) => selected.includes(c.id)).map((c) => c.amount));
  const m = useMutation({
    mutationFn: () => commissionsApi.createSettlement({ branchId, courierId, period: { from, to: exclusiveEnd(to) }, commissionIds: selected }, key),
    onSuccess: (d) => {
      renewKey();
      invalidate();
      toast.success('Acerto aberto em rascunho.');
      onClose();
      void navigate(`/admin/financeiro/acertos/${d.id}`);
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = {};
    if (!branchId) e.branchId = 'Escolha a filial.';
    if (!courierId) e.courierId = 'Escolha o entregador.';
    if (!from) e['period.from'] = 'Informe o início.';
    if (!to || to < from) e['period.to'] = 'O fim deve ser igual ou posterior ao início.';
    if (selected.length === 0) e.commissionIds = 'Selecione ao menos um lançamento elegível.';
    if (errors.setLocal(e)) m.mutate();
  };
  const all = rows.length > 0 && rows.every((c) => selected.includes(c.id));
  return (
    <ActionDialog title="Novo acerto" description="Os lançamentos ficam reservados ao acerto até o descarte." confirm="Abrir acerto" busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={LOT_LABELS} />
      <div className="lf-grid-2">
        <SelectField id={errors.id('branchId')} label="Filial" required value={branchId} onChange={(e) => { setBranchId(e.target.value); setCourierId(''); setSelected([]); }} placeholder="Selecione" options={opts(branches.data)} error={errors.error('branchId')} />
        <SelectField
          id={errors.id('courierId')}
          label="Entregador"
          required
          value={courierId}
          onChange={(e) => { setCourierId(e.target.value); setSelected([]); }}
          placeholder="Selecione"
          options={opts((couriers.data ?? []).filter((c) => !branchId || c.branchIds.includes(branchId)))}
          error={errors.error('courierId')}
        />
        <TextField id={errors.id('period.from')} label="Período: início" type="date" required value={from} onChange={(e) => setFrom(e.target.value)} error={errors.error('period.from')} />
        <TextField id={errors.id('period.to')} label="Período: fim" type="date" required hint="Data incluída no período." value={to} onChange={(e) => setTo(e.target.value)} error={errors.error('period.to')} />
      </div>
      <fieldset className="lf-fieldset" id={errors.id('commissionIds')} tabIndex={-1}>
        <legend>Lançamentos elegíveis</legend>
        {!branchId || !courierId ? (
          <p className="lf-hint">Escolha a filial e o entregador.</p>
        ) : eligible.isFetching && !eligible.data ? (
          <p className="lf-hint">Carregando lançamentos…</p>
        ) : rows.length === 0 ? (
          <p className="lf-hint">Nenhum lançamento elegível no período.</p>
        ) : (
          <div className="lf-stack-sm">
            <Checkbox label={`Selecionar todos (${rows.length})`} checked={all} onChange={(e) => setSelected(e.target.checked ? rows.map((c) => c.id) : [])} />
            <ul className="lf-charge-picker">
              {rows.map((c) => (
                <li key={c.id}>
                  <Checkbox
                    label={
                      <span className="lf-row-between">
                        <span>
                          {commissionEvent[c.eventType]} <span className="lf-hint">· {formatDateTime(c.occurredAt)}</span>
                        </span>
                        <strong>{formatMoney(c.amount)}</strong>
                      </span>
                    }
                    checked={selected.includes(c.id)}
                    onChange={(e) => setSelected(e.target.checked ? [...selected, c.id] : selected.filter((x) => x !== c.id))}
                  />
                </li>
              ))}
            </ul>
            <p className="lf-row-between">
              <span>{selected.length} selecionados</span>
              <strong>Total {formatMoney(total)}</strong>
            </p>
          </div>
        )}
        {errors.error('commissionIds') ? <p className="lf-field-error">{errors.error('commissionIds')}</p> : null}
      </fieldset>
    </ActionDialog>
  );
}

/** TL-22-03 · Acertos (`/admin/financeiro/acertos`). */
export function SettlementsPage() {
  const perms = usePermissions();
  const [creating, setCreating] = useState(false);
  const list = useListParams(['status', 'branchId', 'courierId'], { sort: '-createdAt' });
  const branches = useBranches();
  const couriers = useCourierOptions();
  const query = useQuery({
    queryKey: [...COMMISSION_KEY, 'settlements', list.page, list.pageSize, list.sort, list.filters],
    queryFn: ({ signal }) => commissionsApi.settlements({ page: list.page, pageSize: list.pageSize, sort: list.sort, ...list.filters }, signal),
    placeholderData: keepPreviousData,
  });
  const columns: Column<SettlementView>[] = [
    { key: 'period', header: 'Período', sortKey: 'period', render: (s) => <Link to={`/admin/financeiro/acertos/${s.id}`}>{formatPeriod(s.period)}</Link> },
    { key: 'courier', header: 'Entregador', wrap: true, render: (s) => courierLabel(couriers.data, s.courierId, s.courierName) },
    { key: 'branch', header: 'Filial', render: (s) => branchLabel(branches.data, s.branchId) },
    { key: 'items', header: 'Itens', align: 'right', render: (s) => s.itemsCount },
    { key: 'total', header: 'Valor', sortKey: 'total', align: 'right', render: (s) => formatMoney(s.total) },
    { key: 'status', header: 'Situação', sortKey: 'status', render: (s) => <StatusBadge {...settlementStatus[s.status]} /> },
    { key: 'ref', header: 'Referência', muted: true, render: (s) => s.externalRef ?? '—' },
  ];
  return (
    <div className="lf-page">
      <PageHeader
        title="Acertos de comissão"
        crumbs={[{ label: 'Financeiro' }, { label: 'Acertos' }]}
        count={query.data?.total}
        description="Lotes por entregador e período: fechamento, aprovação por outra pessoa e registro do pagamento."
        actions={
          perms.has('comissoes.create') ? (
            <Button variant="primary" onClick={() => setCreating(true)}>
              Novo acerto
            </Button>
          ) : null
        }
      />
      <ListBody
        query={query}
        filters={
          <>
            <FilterSelect label="Situação" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={options(settlementStatus)} />
            <FilterSelect label="Filial" value={list.filters.branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={opts(branches.data)} />
            <FilterSelect label="Entregador" value={list.filters.courierId ?? ''} onChange={(e) => list.update({ courierId: e.target.value })} placeholder="Todos" options={opts(couriers.data)} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Acertos de comissão', columns, rowKey: (s) => s.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum acerto encontrado."
        emptyText="Abra um acerto com os lançamentos elegíveis de um entregador."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      {creating ? <SettlementDraftDialog onClose={() => setCreating(false)} /> : null}
    </div>
  );
}

const PAY_LABELS = { paidAt: 'Pago em', method: 'Forma', externalRef: 'Referência externa', fileId: 'Comprovante' };

/** EP-22-11 · registro do pagamento do acerto aprovado. */
function PayDialog({ s, onClose }: { s: SettlementDetail; onClose: () => void }) {
  const toast = useToast();
  const invalidate = useInvalidateCommissions();
  const errors = useFormErrors('pagar-acerto', Object.keys(PAY_LABELS));
  const [key, renewKey] = useIdempotencyKey();
  const [paidAt, setPaidAt] = useState(() => toLocalInput(new Date().toISOString()));
  const [method, setMethod] = useState('');
  const [externalRef, setExternalRef] = useState('');
  const [files, setFiles] = useState<Id[]>([]);
  const m = useMutation({
    mutationFn: () => commissionsApi.pay(s.id, s.version, { paidAt: fromLocalInput(paidAt), method, externalRef: externalRef.trim(), fileId: files[0] ?? null }, key),
    onSuccess: () => {
      renewKey();
      invalidate();
      toast.success('Pagamento do acerto registrado.');
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = {};
    if (!paidAt || new Date(paidAt).getTime() > Date.now() + 5 * 60_000) e.paidAt = 'Informe quando o pagamento ocorreu (não no futuro).';
    if (!method) e.method = 'Escolha a forma de pagamento.';
    if (!externalRef.trim()) e.externalRef = 'Informe a referência do pagamento.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Registrar pagamento" description={`Total ${formatMoney(s.total)}`} confirm="Registrar pagamento" busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={PAY_LABELS} />
      <MutationError error={m.error && !errors.general.length && !Object.keys(errors.fields).length ? m.error : null} />
      <div className="lf-grid-2">
        <TextField id={errors.id('paidAt')} label="Pago em" type="datetime-local" required value={paidAt} onChange={(e) => setPaidAt(e.target.value)} error={errors.error('paidAt')} />
        <SelectField id={errors.id('method')} label="Forma" required value={method} onChange={(e) => setMethod(e.target.value)} placeholder="Selecione" options={Object.entries(paymentMethods).map(([value, label]) => ({ value, label }))} error={errors.error('method')} />
        <TextField id={errors.id('externalRef')} label="Referência externa" required maxLength={120} value={externalRef} onChange={(e) => setExternalRef(e.target.value)} error={errors.error('externalRef')} />
      </div>
      <div id={errors.id('fileId')} tabIndex={-1}>
        <Attachments purpose="finance" branchId={s.branchId} value={files} onChange={setFiles} label="Comprovante (opcional)" max={1} />
        {errors.error('fileId') ? <p className="lf-field-error">{errors.error('fileId')}</p> : null}
      </div>
    </ActionDialog>
  );
}

type LotAction = 'close' | 'approve' | 'pay' | 'discard';

/** TL-22-04 · Acerto do entregador (`/admin/financeiro/acertos/:id`). */
export function SettlementDetailPage() {
  const { id = '' } = useParams();
  const perms = usePermissions();
  const auth = useAuth();
  const toast = useToast();
  const invalidate = useInvalidateCommissions();
  const couriers = useCourierOptions();
  const branches = useBranches();
  const [action, setAction] = useState<LotAction>();
  const [closeKey, renewClose] = useIdempotencyKey();
  const [approveKey, renewApprove] = useIdempotencyKey();
  const [discardKey] = useIdempotencyKey();
  const query = useQuery({ queryKey: [...COMMISSION_KEY, 'settlement', id], queryFn: ({ signal }) => commissionsApi.settlement(id, signal) });
  const done = (msg: string) => {
    invalidate();
    toast.success(msg);
    setAction(undefined);
  };
  const close = useMutation({
    mutationFn: (s: SettlementDetail) => commissionsApi.close(s.id, s.version, closeKey),
    onSuccess: () => {
      renewClose();
      done('Acerto fechado; aguarda aprovação de outra pessoa.');
    },
  });
  const approve = useMutation({
    mutationFn: ({ s, reason }: { s: SettlementDetail; reason: string }) => commissionsApi.approve(s.id, s.version, reason, approveKey),
    onSuccess: (d) => {
      renewApprove();
      done(d.status === 'balance-carried' ? 'Acerto aprovado; o saldo negativo foi transportado para o próximo acerto.' : 'Acerto aprovado.');
    },
  });
  const discard = useMutation({
    mutationFn: ({ s, reason }: { s: SettlementDetail; reason: string }) => commissionsApi.discard(s.id, s.version, reason, discardKey),
    onSuccess: () => done('Rascunho descartado; os lançamentos voltaram a ficar elegíveis.'),
  });
  if (query.isPending) return <LoadingState rows={6} />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  const s = query.data;
  const reload = () => void query.refetch();
  const closedByMe = !!s.closedBy && s.closedBy === auth.context?.membershipId;
  const can = {
    close: s.status === 'draft' && perms.has('comissoes.close'),
    approve: s.status === 'closed' && perms.has('comissoes.approve'),
    pay: s.status === 'approved' && perms.has('comissoes.pay'),
    discard: s.status === 'draft' && perms.has('comissoes.create'),
  };
  const courier = courierLabel(couriers.data, s.courierId, s.courierName);
  return (
    <div className="lf-page">
      <PageHeader
        title={`Acerto · ${courier}`}
        crumbs={[{ label: 'Financeiro' }, { label: 'Acertos', to: '/admin/financeiro/acertos' }, { label: formatPeriod(s.period) }]}
        description={
          <span className="lf-row">
            <StatusBadge {...settlementStatus[s.status]} />
            <span>{formatPeriod(s.period)}</span>
          </span>
        }
      />
      <div className="lf-detail">
        <div className="lf-detail-main">
          <section className="lf-panel" aria-labelledby="acerto-resumo">
            <div className="lf-panel-header">
              <h2 id="acerto-resumo">Resumo</h2>
            </div>
            <div className="lf-panel-body">
              <dl className="lf-dl lf-dl--grid">
                <div>
                  <dt>Filial</dt>
                  <dd>{branchLabel(branches.data, s.branchId)}</dd>
                </div>
                <div>
                  <dt>Itens</dt>
                  <dd>{s.itemsCount}</dd>
                </div>
                <div>
                  <dt>Total</dt>
                  <dd>
                    <strong>{formatMoney(s.total)}</strong>
                  </dd>
                </div>
                <div>
                  <dt>Fechado em</dt>
                  <dd>{formatDateTime(s.closedAt)}</dd>
                </div>
                <div>
                  <dt>Aprovado em</dt>
                  <dd>{formatDateTime(s.approvedAt)}</dd>
                </div>
                <div>
                  <dt>Pago em</dt>
                  <dd>{formatDateTime(s.paidAt)}</dd>
                </div>
                <div>
                  <dt>Forma e referência</dt>
                  <dd>{s.paymentMethod ? `${paymentMethods[s.paymentMethod as keyof typeof paymentMethods] ?? s.paymentMethod} · ${s.externalRef ?? ''}` : '—'}</dd>
                </div>
              </dl>
              {s.pendingCount > 0 ? (
                <Alert tone="warning" title="Pendências do entregador">
                  {s.pendingCount} lançamento(s) pendente(s) no período ficam fora deste acerto até serem resolvidos.
                </Alert>
              ) : null}
              {s.approvalReason ? <p className="lf-muted">Aprovação: {s.approvalReason}</p> : null}
              {s.status === 'balance-carried' ? <Alert tone="info">O total negativo foi transportado como saldo para o próximo acerto do entregador.</Alert> : null}
              {s.cancelReason ? <Alert tone="info" title="Descartado">{s.cancelReason}</Alert> : null}
            </div>
          </section>
          <section className="lf-panel" aria-labelledby="acerto-itens">
            <div className="lf-panel-header">
              <h2 id="acerto-itens">Itens</h2>
              <span className="lf-panel-count">{s.items.length}</span>
            </div>
            <div className="lf-table-wrap lf-table-wrap--flush" role="region" aria-label="Itens do acerto" tabIndex={0}>
              <table className="lf-table lf-table--stack">
                <caption className="lf-visually-hidden">Itens do acerto</caption>
                <thead>
                  <tr>
                    <th scope="col">Data</th>
                    <th scope="col">Evento</th>
                    <th scope="col">Regra</th>
                    <th scope="col" className="lf-num">
                      Valor
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {s.items.map((c) => (
                    <tr key={c.id}>
                      <td data-label="Data">{formatDateTime(c.occurredAt)}</td>
                      <td data-label="Evento">{commissionEvent[c.eventType]}</td>
                      <td data-label="Regra">{c.formula || '—'}</td>
                      <td data-label="Valor" className="lf-num">
                        {formatMoney(c.amount)}
                      </td>
                    </tr>
                  ))}
                </tbody>
                <tfoot>
                  <tr>
                    <th scope="row" colSpan={3}>
                      Total
                    </th>
                    <td data-label="Total" className="lf-num">
                      <strong>{formatMoney(s.total)}</strong>
                    </td>
                  </tr>
                </tfoot>
              </table>
            </div>
          </section>
        </div>
        <aside className="lf-detail-side" aria-label="Ações do acerto">
          {Object.values(can).some(Boolean) ? (
            <section className="lf-panel lf-actions-panel" aria-labelledby="acerto-acoes">
              <div className="lf-panel-header">
                <h2 id="acerto-acoes">Ações</h2>
              </div>
              <div className="lf-panel-body">
                {can.close ? (
                  <Button variant="primary" onClick={() => setAction('close')}>
                    Fechar acerto
                  </Button>
                ) : null}
                {can.approve ? (
                  closedByMe ? (
                    <p className="lf-hint">Você fechou este acerto: a aprovação exige outra pessoa.</p>
                  ) : (
                    <Button variant="primary" onClick={() => setAction('approve')}>
                      Aprovar acerto
                    </Button>
                  )
                ) : null}
                {can.pay ? (
                  <Button variant="primary" onClick={() => setAction('pay')}>
                    Registrar pagamento
                  </Button>
                ) : null}
                {can.discard ? (
                  <Button variant="ghost" onClick={() => setAction('discard')}>
                    Descartar rascunho
                  </Button>
                ) : null}
              </div>
            </section>
          ) : null}
        </aside>
      </div>
      <ConfirmDialog
        open={action === 'close'}
        title="Fechar acerto"
        confirmLabel="Fechar"
        busy={close.isPending}
        onCancel={() => setAction(undefined)}
        onConfirm={() => close.mutate(s)}
        error={<MutationError error={close.error} onReload={reload} />}
      >
        <p>Fechado, o acerto não aceita novos itens e segue para a aprovação de outra pessoa. Total {formatMoney(s.total)}.</p>
      </ConfirmDialog>
      <ConfirmDialog
        open={action === 'approve'}
        title="Aprovar acerto"
        confirmLabel="Aprovar"
        requireReason
        busy={approve.isPending}
        onCancel={() => setAction(undefined)}
        onConfirm={(reason) => approve.mutate({ s, reason })}
        error={<MutationError error={approve.error} onReload={reload} />}
      >
        <p>
          {Number(s.total) < 0
            ? 'O total é negativo: a aprovação transporta o saldo para o próximo acerto do entregador.'
            : `Aprovado, o acerto de ${formatMoney(s.total)} fica pronto para o registro do pagamento.`}
        </p>
      </ConfirmDialog>
      <ConfirmDialog
        open={action === 'discard'}
        title="Descartar rascunho"
        confirmLabel="Descartar"
        danger
        requireReason
        busy={discard.isPending}
        onCancel={() => setAction(undefined)}
        onConfirm={(reason) => discard.mutate({ s, reason })}
        error={<MutationError error={discard.error} onReload={reload} />}
      >
        <p>Os lançamentos voltam a ficar elegíveis para outro acerto.</p>
      </ConfirmDialog>
      {action === 'pay' ? <PayDialog s={s} onClose={() => setAction(undefined)} /> : null}
    </div>
  );
}
