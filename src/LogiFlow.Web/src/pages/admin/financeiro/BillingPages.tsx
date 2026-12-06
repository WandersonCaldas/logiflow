import { useMemo, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  billingApi,
  type AdjustmentView,
  type BillingChargeView,
  type InvoiceDetail,
  type InvoiceView,
  type LedgerView,
  type PaymentMethod,
  type ReceivableView,
} from '../../../api/financeiro';
import { isStale } from '../../../api/problem';
import type { Id } from '../../../api/types';
import { useAuth, usePermissions } from '../../../auth/session';
import { Attachments } from '../../../components/Attachments';
import { Button, ButtonLink } from '../../../components/Button';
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
import { addDays, branchLabel, decimalInput, fromLocalInput, todayIn, useBranches } from '../cadastros/shared';
import { useIdempotencyKey } from '../../operacao/shared';
import { options } from '../../operacao/entregasShared';
import { ActionDialog, clientLabel, useClientOptions } from '../operacao/common';
import { formatMoney } from './shared';
import {
  chargeKind,
  chargeStatus,
  exclusiveEnd,
  formatLocalDate,
  formatPeriod,
  invoiceStatus,
  isMoney,
  ledgerKind,
  ledgerStatus,
  monthBounds,
  overdueBadge,
  paymentMethods,
  pendingReasons,
  sumMoney,
} from './billingShared';

/** PK-10 · M21 no portal administrativo: encargos (TL-21-01), faturas (TL-21-02/03) e contas a receber (TL-21-04). */

const BILLING_KEY = ['admin', 'billing'] as const;
const ZONE = 'America/Sao_Paulo';

function useInvalidateBilling() {
  const qc = useQueryClient();
  return () => void qc.invalidateQueries({ queryKey: BILLING_KEY });
}

const branchOpts = (list: { id: Id; code: string; name: string }[] | undefined) => (list ?? []).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }));

// ================================================================================================ encargos

/** TL-21-01 · Encargos operacionais (`/admin/financeiro/encargos`). */
export function ChargesPage() {
  const perms = usePermissions();
  const toast = useToast();
  const invalidate = useInvalidateBilling();
  const list = useListParams(['status', 'type', 'branchId', 'clientId'], { sort: '-competence' });
  const branches = useBranches();
  const clients = useClientOptions();
  const query = useQuery({
    queryKey: [...BILLING_KEY, 'charges', list.page, list.pageSize, list.sort, list.filters],
    queryFn: ({ signal }) => billingApi.charges({ page: list.page, pageSize: list.pageSize, sort: list.sort, ...list.filters }, signal),
    placeholderData: keepPreviousData,
  });
  const sync = useMutation({
    mutationFn: () => billingApi.sync({ branchId: list.filters.branchId, clientId: list.filters.clientId }),
    onSuccess: (r) => {
      invalidate();
      toast.success(`Encargos reavaliados: ${r.created} novos e ${r.updated} atualizados.`);
    },
  });
  const columns: Column<BillingChargeView>[] = [
    {
      key: 'description',
      header: 'Encargo',
      wrap: true,
      render: (c) => (
        <span className="lf-stack-sm">
          <span>{c.description}</span>
          {c.shipmentId && perms.has('encomendas.read') ? (
            <Link to={`/admin/operacao/encomendas/${c.shipmentId}`} className="lf-hint">
              {c.sourceLabel ?? 'Abrir encomenda'}
            </Link>
          ) : c.sourceLabel ? (
            <span className="lf-hint">{c.sourceLabel}</span>
          ) : null}
        </span>
      ),
    },
    { key: 'client', header: 'Cliente', wrap: true, render: (c) => clientLabel(clients.data, c.clientId) },
    { key: 'kind', header: 'Tipo', sortKey: 'kind', render: (c) => chargeKind[c.kind] ?? c.kind },
    { key: 'competence', header: 'Competência', sortKey: 'competence', muted: true, render: (c) => formatLocalDate(c.competence) },
    { key: 'amount', header: 'Valor', sortKey: 'amount', align: 'right', render: (c) => formatMoney(c.amount) },
    {
      key: 'status',
      header: 'Situação',
      sortKey: 'status',
      wrap: true,
      render: (c) => (
        <span className="lf-stack-sm">
          <StatusBadge {...chargeStatus[c.status]} />
          {c.status === 'pending' && c.pendingReason ? <span className="lf-hint">{pendingReasons[c.pendingReason] ?? c.pendingReason}</span> : null}
          {c.invoiceId && perms.has('faturamento.read') ? <Link to={`/admin/financeiro/faturas/${c.invoiceId}`}>Ver fatura</Link> : null}
        </span>
      ),
    },
  ];
  return (
    <div className="lf-page">
      <PageHeader
        title="Encargos"
        crumbs={[{ label: 'Financeiro' }, { label: 'Encargos' }]}
        count={query.data?.total}
        description="Fretes, coletas, reentregas, devoluções e ajustes gerados pela operação, prontos para faturar conforme o gatilho do cliente."
        actions={
          perms.has('faturamento.create') ? (
            <Button variant="secondary" onClick={() => sync.mutate()} loading={sync.isPending}>
              Reavaliar encargos
            </Button>
          ) : null
        }
      />
      <MutationError error={sync.error} />
      <ListBody
        query={query}
        filters={
          <>
            <FilterSelect label="Situação" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={options(chargeStatus)} />
            <FilterSelect label="Tipo" value={list.filters.type ?? ''} onChange={(e) => list.update({ type: e.target.value })} placeholder="Todos" options={options(chargeKind)} />
            <FilterSelect label="Filial" value={list.filters.branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={branchOpts(branches.data)} />
            <FilterSelect label="Cliente" value={list.filters.clientId ?? ''} onChange={(e) => list.update({ clientId: e.target.value })} placeholder="Todos" options={branchOpts(clients.data)} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Encargos', columns, rowKey: (c) => c.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum encargo encontrado."
        emptyText="Encomendas aceitas, coletas concluídas e cobranças de reversa geram encargos automaticamente."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
    </div>
  );
}

// ================================================================================================ seleção de encargos

function ChargePicker({
  id,
  charges,
  value,
  onChange,
  error,
  loading,
}: {
  id: string;
  charges: { id: Id; description: string; amount: string; competence: string; kind: string }[];
  value: Id[];
  onChange: (ids: Id[]) => void;
  error?: string;
  loading?: boolean;
}) {
  const total = sumMoney(charges.filter((c) => value.includes(c.id)).map((c) => c.amount));
  const all = charges.length > 0 && charges.every((c) => value.includes(c.id));
  return (
    <fieldset className="lf-fieldset" id={id} tabIndex={-1} aria-describedby={error ? `${id}-error` : undefined}>
      <legend>Encargos da fatura</legend>
      {loading ? (
        <p className="lf-hint">Carregando encargos elegíveis…</p>
      ) : charges.length === 0 ? (
        <p className="lf-hint">Nenhum encargo elegível para a filial, o cliente e o período.</p>
      ) : (
        <div className="lf-stack-sm">
          <Checkbox label={`Selecionar todos (${charges.length})`} checked={all} onChange={(e) => onChange(e.target.checked ? charges.map((c) => c.id) : [])} />
          <ul className="lf-charge-picker">
            {charges.map((c) => (
              <li key={c.id}>
                <Checkbox
                  label={
                    <span className="lf-row-between">
                      <span>
                        {c.description} <span className="lf-hint">· {chargeKind[c.kind as keyof typeof chargeKind] ?? c.kind} · {formatLocalDate(c.competence)}</span>
                      </span>
                      <strong>{formatMoney(c.amount)}</strong>
                    </span>
                  }
                  checked={value.includes(c.id)}
                  onChange={(e) => onChange(e.target.checked ? [...value, c.id] : value.filter((x) => x !== c.id))}
                />
              </li>
            ))}
          </ul>
          <p className="lf-row-between">
            <span>{value.length} selecionados</span>
            <strong>Total {formatMoney(total)}</strong>
          </p>
        </div>
      )}
      {error ? (
        <p className="lf-field-error" id={`${id}-error`}>
          {error}
        </p>
      ) : null}
    </fieldset>
  );
}

function useEligibleCharges(branchId: string, clientId: string, enabled = true) {
  return useQuery({
    queryKey: [...BILLING_KEY, 'charges', 'eligible', branchId, clientId],
    queryFn: ({ signal }) => billingApi.charges({ branchId, clientId, status: 'eligible', pageSize: 100, sort: 'competence' }, signal),
    select: (p) => p.items,
    enabled: enabled && !!branchId && !!clientId,
  });
}

const DRAFT_LABELS = { branchId: 'Filial', clientId: 'Cliente', 'period.from': 'Período: início', 'period.to': 'Período: fim', dueDate: 'Vencimento', chargeIds: 'Encargos' };

/** EP-21-04 · rascunho com filial, cliente, competência, vencimento e encargos elegíveis. */
export function InvoiceDraftDialog({ onClose }: { onClose: () => void }) {
  const toast = useToast();
  const navigate = useNavigate();
  const invalidate = useInvalidateBilling();
  const errors = useFormErrors('nova-fatura', Object.keys(DRAFT_LABELS));
  const [key, renewKey] = useIdempotencyKey();
  const branches = useBranches();
  const clients = useClientOptions();
  const today = todayIn(ZONE);
  const month = monthBounds(today);
  const [branchId, setBranchId] = useState('');
  const [clientId, setClientId] = useState('');
  const [from, setFrom] = useState(month.from);
  const [to, setTo] = useState(month.to);
  const [dueDate, setDueDate] = useState(addDays(today, 15));
  const [selected, setSelected] = useState<Id[]>([]);
  const eligible = useEligibleCharges(branchId, clientId);
  const inPeriod = useMemo(() => (eligible.data ?? []).filter((c) => c.competence >= from && c.competence <= to), [eligible.data, from, to]);
  const m = useMutation({
    mutationFn: () => billingApi.create({ branchId, clientId, period: { from, to: exclusiveEnd(to) }, dueDate, chargeIds: selected }, key),
    onSuccess: (d) => {
      renewKey();
      invalidate();
      toast.success('Rascunho de fatura criado.');
      onClose();
      void navigate(`/admin/financeiro/faturas/${d.id}`);
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = {};
    if (!branchId) e.branchId = 'Escolha a filial.';
    if (!clientId) e.clientId = 'Escolha o cliente.';
    if (!from) e['period.from'] = 'Informe o início.';
    if (!to || to < from) e['period.to'] = 'O fim deve ser igual ou posterior ao início.';
    if (!dueDate) e.dueDate = 'Informe o vencimento.';
    else if (dueDate < from) e.dueDate = 'O vencimento não pode ser anterior ao início do período.';
    if (selected.length === 0) e.chargeIds = 'Selecione ao menos um encargo.';
    if (errors.setLocal(e)) m.mutate();
  };
  const clientChoices = (clients.data ?? []).filter((c) => !branchId || c.branchIds.includes(branchId));
  return (
    <ActionDialog title="Nova fatura" description="O rascunho reserva os encargos selecionados até ser emitido ou descartado." confirm="Criar rascunho" busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={DRAFT_LABELS} />
      <div className="lf-grid-2">
        <SelectField
          id={errors.id('branchId')}
          label="Filial"
          required
          value={branchId}
          onChange={(e) => {
            setBranchId(e.target.value);
            setSelected([]);
          }}
          placeholder="Selecione"
          options={branchOpts(branches.data)}
          error={errors.error('branchId')}
        />
        <SelectField
          id={errors.id('clientId')}
          label="Cliente"
          required
          value={clientId}
          onChange={(e) => {
            setClientId(e.target.value);
            setSelected([]);
          }}
          placeholder="Selecione"
          options={branchOpts(clientChoices)}
          error={errors.error('clientId')}
        />
        <TextField id={errors.id('period.from')} label="Competência: início" type="date" required value={from} onChange={(e) => setFrom(e.target.value)} error={errors.error('period.from')} />
        <TextField id={errors.id('period.to')} label="Competência: fim" type="date" required hint="Data incluída no período." value={to} onChange={(e) => setTo(e.target.value)} error={errors.error('period.to')} />
        <TextField id={errors.id('dueDate')} label="Vencimento" type="date" required value={dueDate} onChange={(e) => setDueDate(e.target.value)} error={errors.error('dueDate')} />
      </div>
      <ChargePicker id={errors.id('chargeIds')} charges={inPeriod} value={selected} onChange={setSelected} error={errors.error('chargeIds')} loading={eligible.isFetching && !eligible.data} />
    </ActionDialog>
  );
}

// ================================================================================================ faturas

const invoiceStatusFilter = [...options(invoiceStatus), { value: 'overdue', label: 'Vencidas' }];

/** TL-21-02 · Faturas (`/admin/financeiro/faturas`). */
export function InvoicesPage() {
  const perms = usePermissions();
  const [creating, setCreating] = useState(false);
  const list = useListParams(['status', 'branchId', 'clientId'], { sort: '-createdAt' });
  const branches = useBranches();
  const clients = useClientOptions();
  const query = useQuery({
    queryKey: [...BILLING_KEY, 'invoices', list.page, list.pageSize, list.sort, list.filters],
    queryFn: ({ signal }) => billingApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, ...list.filters }, signal),
    placeholderData: keepPreviousData,
  });
  const columns: Column<InvoiceView>[] = [
    {
      key: 'number',
      header: 'Número',
      sortKey: 'number',
      render: (i) => <Link to={`/admin/financeiro/faturas/${i.id}`}>{i.number ?? 'Rascunho'}</Link>,
    },
    { key: 'client', header: 'Cliente', wrap: true, render: (i) => i.clientName ?? clientLabel(clients.data, i.clientId) },
    { key: 'branch', header: 'Filial', render: (i) => i.branchCode ?? branchLabel(branches.data, i.branchId) },
    { key: 'period', header: 'Competência', sortKey: 'period', muted: true, render: (i) => formatPeriod(i.period) },
    { key: 'due', header: 'Vencimento', sortKey: 'dueDate', render: (i) => formatLocalDate(i.dueDate) },
    { key: 'total', header: 'Total', sortKey: 'billedTotal', align: 'right', render: (i) => formatMoney(i.billedTotal) },
    { key: 'balance', header: 'Saldo', sortKey: 'balance', align: 'right', render: (i) => formatMoney(i.balance) },
    {
      key: 'status',
      header: 'Situação',
      sortKey: 'status',
      wrap: true,
      render: (i) => (
        <span className="lf-row">
          <StatusBadge {...invoiceStatus[i.status]} />
          {i.overdue ? <StatusBadge {...overdueBadge} /> : null}
        </span>
      ),
    },
  ];
  return (
    <div className="lf-page">
      <PageHeader
        title="Faturas"
        crumbs={[{ label: 'Financeiro' }, { label: 'Faturas' }]}
        count={query.data?.total}
        description="Rascunhos, emissão com número e PDF definitivos, recebimentos e saldo."
        actions={
          perms.has('faturamento.create') ? (
            <Button variant="primary" onClick={() => setCreating(true)}>
              Nova fatura
            </Button>
          ) : null
        }
      />
      <ListBody
        query={query}
        filters={
          <>
            <FilterSelect label="Situação" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={invoiceStatusFilter} />
            <FilterSelect label="Filial" value={list.filters.branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={branchOpts(branches.data)} />
            <FilterSelect label="Cliente" value={list.filters.clientId ?? ''} onChange={(e) => list.update({ clientId: e.target.value })} placeholder="Todos" options={branchOpts(clients.data)} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Faturas', columns, rowKey: (i) => i.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhuma fatura encontrada."
        emptyText="Crie um rascunho a partir dos encargos elegíveis do cliente."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      {creating ? <InvoiceDraftDialog onClose={() => setCreating(false)} /> : null}
    </div>
  );
}

// ================================================================================================ ficha da fatura · diálogos

const EDIT_LABELS = { dueDate: 'Vencimento', chargeIds: 'Encargos' };

/** EP-21-16 · alteração do rascunho (vencimento e encargos). */
function DraftEditDialog({ inv, onClose }: { inv: InvoiceDetail; onClose: () => void }) {
  const toast = useToast();
  const invalidate = useInvalidateBilling();
  const errors = useFormErrors('editar-fatura', Object.keys(EDIT_LABELS));
  const [dueDate, setDueDate] = useState(inv.dueDate);
  const current = inv.items.map((i) => ({ id: i.chargeId, description: i.description, amount: i.amount, competence: i.competence ?? inv.period.from, kind: i.kind ?? 'freight' }));
  const [selected, setSelected] = useState<Id[]>(current.map((c) => c.id));
  const eligible = useEligibleCharges(inv.branchId, inv.clientId);
  const lastDay = addDays(inv.period.to, -1);
  const charges = [...current, ...(eligible.data ?? []).filter((c) => c.competence >= inv.period.from && c.competence <= lastDay && !current.some((x) => x.id === c.id))];
  const m = useMutation({
    mutationFn: () => {
      const sameItems = selected.length === current.length && current.every((c) => selected.includes(c.id));
      return billingApi.patch(inv.id, inv.version, { dueDate: dueDate !== inv.dueDate ? dueDate : undefined, chargeIds: sameItems ? undefined : selected });
    },
    onSuccess: () => {
      invalidate();
      toast.success('Rascunho atualizado.');
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = {};
    if (!dueDate) e.dueDate = 'Informe o vencimento.';
    if (selected.length === 0) e.chargeIds = 'Mantenha ao menos um encargo.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Editar rascunho" description={`Competência ${formatPeriod(inv.period)}`} confirm="Salvar rascunho" busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={EDIT_LABELS} />
      {isStale(m.error) ? <MutationError error={m.error} /> : null}
      <TextField id={errors.id('dueDate')} label="Vencimento" type="date" required value={dueDate} onChange={(e) => setDueDate(e.target.value)} error={errors.error('dueDate')} />
      <ChargePicker id={errors.id('chargeIds')} charges={charges} value={selected} onChange={setSelected} error={errors.error('chargeIds')} loading={eligible.isFetching && !eligible.data} />
    </ActionDialog>
  );
}

const RECEIPT_LABELS = { amount: 'Valor', paidAt: 'Pago em', method: 'Forma', externalRef: 'Referência externa', fileId: 'Comprovante' };

/** EP-21-07 · baixa aprovada (valor até o saldo). */
function ReceiptDialog({ inv, onClose }: { inv: InvoiceDetail; onClose: () => void }) {
  const toast = useToast();
  const invalidate = useInvalidateBilling();
  const errors = useFormErrors('registrar-recebimento', Object.keys(RECEIPT_LABELS));
  const [key, renewKey] = useIdempotencyKey();
  const [amount, setAmount] = useState(inv.balance);
  const [paidAt, setPaidAt] = useState(() => {
    const d = new Date();
    const pad = (n: number) => String(n).padStart(2, '0');
    return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
  });
  const [method, setMethod] = useState<PaymentMethod | ''>('');
  const [externalRef, setExternalRef] = useState('');
  const [files, setFiles] = useState<Id[]>([]);
  const m = useMutation({
    mutationFn: () => billingApi.receive(inv.id, { amount: amount.trim(), paidAt: fromLocalInput(paidAt), method: method as PaymentMethod, externalRef: externalRef.trim(), fileId: files[0] ?? null }, key),
    onSuccess: () => {
      renewKey();
      invalidate();
      toast.success('Recebimento registrado.');
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = {};
    if (!isMoney(amount)) e.amount = 'Informe um valor positivo com até 2 casas.';
    else if (Number(amount) > Number(inv.balance)) e.amount = `O valor excede o saldo de ${formatMoney(inv.balance)}.`;
    if (!paidAt || new Date(paidAt).getTime() > Date.now() + 5 * 60_000) e.paidAt = 'Informe quando o pagamento ocorreu (não no futuro).';
    if (!method) e.method = 'Escolha a forma de pagamento.';
    if (!externalRef.trim()) e.externalRef = 'Informe a referência do pagamento.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Registrar recebimento" description={`${inv.number ?? ''} · saldo ${formatMoney(inv.balance)}`} confirm="Registrar recebimento" busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={RECEIPT_LABELS} />
      <div className="lf-grid-2">
        <TextField id={errors.id('amount')} label="Valor (R$)" inputMode="decimal" required value={amount} onChange={(e) => setAmount(decimalInput(e.target.value))} error={errors.error('amount')} />
        <TextField id={errors.id('paidAt')} label="Pago em" type="datetime-local" required value={paidAt} onChange={(e) => setPaidAt(e.target.value)} error={errors.error('paidAt')} />
        <SelectField id={errors.id('method')} label="Forma" required value={method} onChange={(e) => setMethod(e.target.value as PaymentMethod)} placeholder="Selecione" options={Object.entries(paymentMethods).map(([value, label]) => ({ value, label }))} error={errors.error('method')} />
        <TextField id={errors.id('externalRef')} label="Referência externa" required hint="Identificador do banco ou do comprovante; não se repete." maxLength={120} value={externalRef} onChange={(e) => setExternalRef(e.target.value)} error={errors.error('externalRef')} />
      </div>
      <div id={errors.id('fileId')} tabIndex={-1}>
        <Attachments purpose="finance" branchId={inv.branchId} clientId={inv.clientId} value={files} onChange={setFiles} label="Comprovante (opcional)" max={1} />
        {errors.error('fileId') ? <p className="lf-field-error">{errors.error('fileId')}</p> : null}
      </div>
    </ActionDialog>
  );
}

const REVERSAL_LABELS = { amount: 'Valor', reason: 'Motivo' };

/** EP-21-08 · proposta de estorno de recebimento (decidida por outra pessoa). */
function ReversalDialog({ inv, entry, onClose }: { inv: InvoiceDetail; entry: LedgerView; onClose: () => void }) {
  const toast = useToast();
  const invalidate = useInvalidateBilling();
  const errors = useFormErrors('estornar-recebimento', Object.keys(REVERSAL_LABELS));
  const [key, renewKey] = useIdempotencyKey();
  const limit = entry.reversible ?? entry.amount;
  const [amount, setAmount] = useState(limit);
  const [reason, setReason] = useState('');
  const m = useMutation({
    mutationFn: () => billingApi.proposeReversal(inv.id, entry.id, { amount: amount.trim(), reason: reason.trim() }, key),
    onSuccess: () => {
      renewKey();
      invalidate();
      toast.success('Estorno proposto; aguarda decisão de outra pessoa.');
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = {};
    if (!isMoney(amount)) e.amount = 'Informe um valor positivo com até 2 casas.';
    else if (Number(amount) > Number(limit)) e.amount = `O estorno não pode passar de ${formatMoney(limit)}.`;
    if (!reason.trim()) e.reason = 'Informe o motivo.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Propor estorno" description={`Recebimento de ${formatMoney(entry.amount)} em ${formatDateTime(entry.occurredAt)}`} confirm="Propor estorno" danger busy={m.isPending} onClose={onClose} onConfirm={submit}>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={REVERSAL_LABELS} />
      <Alert tone="info">O lançamento original é preservado; o estorno só altera o saldo depois de aprovado por outra pessoa.</Alert>
      <TextField id={errors.id('amount')} label="Valor do estorno (R$)" inputMode="decimal" required value={amount} onChange={(e) => setAmount(decimalInput(e.target.value))} error={errors.error('amount')} />
      <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
    </ActionDialog>
  );
}

const ADJUST_LABELS = { kind: 'Tipo', amount: 'Valor', reason: 'Motivo' };

/** EP-21-09 · proposta de crédito, débito ou cancelamento (dependências exibidas no cancelamento). */
function AdjustmentDialog({ inv, onClose }: { inv: InvoiceDetail; onClose: () => void }) {
  const toast = useToast();
  const invalidate = useInvalidateBilling();
  const errors = useFormErrors('propor-ajuste', Object.keys(ADJUST_LABELS));
  const [key, renewKey] = useIdempotencyKey();
  const [kind, setKind] = useState<'credit' | 'debit' | 'cancel'>('credit');
  const [amount, setAmount] = useState('');
  const [reason, setReason] = useState('');
  const m = useMutation({
    mutationFn: () => billingApi.proposeAdjustment(inv.id, { kind, amount: kind === 'cancel' ? null : amount.trim(), reason: reason.trim() }, key),
    onSuccess: () => {
      renewKey();
      invalidate();
      toast.success('Ajuste proposto; aguarda decisão de outra pessoa.');
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const blocked = kind === 'cancel' && inv.cancelDependencies.length > 0;
  const submit = () => {
    const e: Record<string, string> = {};
    if (kind !== 'cancel' && !isMoney(amount)) e.amount = 'Informe um valor positivo com até 2 casas.';
    else if (kind === 'credit' && Number(amount) > Number(inv.balance)) e.amount = `O crédito não pode passar do saldo de ${formatMoney(inv.balance)}.`;
    if (!reason.trim()) e.reason = 'Informe o motivo.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Propor ajuste" description={`${inv.number ?? ''} · saldo ${formatMoney(inv.balance)}`} confirm={kind === 'cancel' ? 'Propor cancelamento' : 'Propor ajuste'} danger={kind === 'cancel'} busy={m.isPending} onClose={onClose} onConfirm={submit}>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={ADJUST_LABELS} />
      <SelectField
        id={errors.id('kind')}
        label="Tipo"
        required
        value={kind}
        onChange={(e) => setKind(e.target.value as typeof kind)}
        options={[
          { value: 'credit', label: 'Crédito (reduz o saldo)' },
          { value: 'debit', label: 'Débito (aumenta o saldo)' },
          { value: 'cancel', label: 'Cancelamento da fatura' },
        ]}
        error={errors.error('kind')}
      />
      {kind === 'cancel' ? (
        blocked ? (
          <Alert tone="warning" title="Dependências do cancelamento">
            <p>Resolva antes de cancelar:</p>
            <ul>
              {inv.cancelDependencies.map((d, i) => (
                <li key={i}>
                  {d.label}
                  {d.amount ? ` · ${formatMoney(d.amount)}` : ''}
                </li>
              ))}
            </ul>
          </Alert>
        ) : (
          <Alert tone="info">Aprovado, o cancelamento libera os encargos para nova cobrança. Número e PDF originais são preservados.</Alert>
        )
      ) : (
        <TextField id={errors.id('amount')} label="Valor (R$)" inputMode="decimal" required value={amount} onChange={(e) => setAmount(decimalInput(e.target.value))} error={errors.error('amount')} />
      )}
      <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
    </ActionDialog>
  );
}

const DECIDE_LABELS = { decision: 'Decisão', reason: 'Motivo' };

/** EP-21-10 · decisão por pessoa diferente do proponente (dupla decisão). */
function DecideDialog({ inv, proposal, onClose }: { inv: InvoiceDetail; proposal: AdjustmentView; onClose: () => void }) {
  const toast = useToast();
  const invalidate = useInvalidateBilling();
  const auth = useAuth();
  const errors = useFormErrors('decidir-ajuste', Object.keys(DECIDE_LABELS));
  const [key, renewKey] = useIdempotencyKey();
  const own = auth.context?.membershipId === proposal.proposerId;
  const [decision, setDecision] = useState<'approve' | 'reject' | ''>(own ? 'reject' : '');
  const [reason, setReason] = useState('');
  const m = useMutation({
    mutationFn: () => billingApi.decide(inv.id, proposal.id, { decision: decision as 'approve' | 'reject', reason: reason.trim() }, key),
    onSuccess: () => {
      renewKey();
      invalidate();
      toast.success(decision === 'approve' ? 'Ajuste aprovado.' : 'Ajuste recusado.');
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = {};
    if (!decision) e.decision = 'Escolha a decisão.';
    if (!reason.trim()) e.reason = 'Informe o motivo.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Decidir proposta" description={`${ledgerKind[proposal.kind]} de ${formatMoney(proposal.amount)}`} confirm="Registrar decisão" busy={m.isPending} onClose={onClose} onConfirm={submit}>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={DECIDE_LABELS} />
      {proposal.reason ? <p>Motivo da proposta: {proposal.reason}</p> : null}
      {own ? <Alert tone="warning">Você propôs este lançamento: a aprovação exige outra pessoa. Você ainda pode recusá-lo.</Alert> : null}
      <SelectField
        id={errors.id('decision')}
        label="Decisão"
        required
        value={decision}
        onChange={(e) => setDecision(e.target.value as 'approve' | 'reject')}
        placeholder="Selecione"
        options={[
          { value: 'approve', label: 'Aprovar', disabled: own },
          { value: 'reject', label: 'Recusar' },
        ]}
        error={errors.error('decision')}
      />
      <TextareaField id={errors.id('reason')} label="Motivo da decisão" required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
    </ActionDialog>
  );
}

// ================================================================================================ ficha da fatura

type InvoiceAction = 'edit' | 'issue' | 'discard' | 'receive' | 'adjust' | { reverse: LedgerView } | { decide: AdjustmentView };

/** TL-21-03 · Ficha da fatura (`/admin/financeiro/faturas/:id`). */
export function InvoiceDetailPage() {
  const { id = '' } = useParams();
  const perms = usePermissions();
  const toast = useToast();
  const navigate = useNavigate();
  const invalidate = useInvalidateBilling();
  const [action, setAction] = useState<InvoiceAction>();
  const [issueKey, renewIssueKey] = useIdempotencyKey();
  const [discardKey] = useIdempotencyKey();
  const clients = useClientOptions();
  const query = useQuery({ queryKey: [...BILLING_KEY, 'invoice', id], queryFn: ({ signal }) => billingApi.get(id, signal) });
  const issue = useMutation({
    mutationFn: (inv: InvoiceDetail) => billingApi.issue(inv.id, inv.version, issueKey),
    onSuccess: (d) => {
      renewIssueKey();
      invalidate();
      toast.success(`Fatura ${d.number ?? ''} emitida.`);
      setAction(undefined);
    },
  });
  const discard = useMutation({
    mutationFn: ({ inv, reason }: { inv: InvoiceDetail; reason: string }) => billingApi.discard(inv.id, inv.version, reason, discardKey),
    onSuccess: () => {
      invalidate();
      toast.success('Rascunho descartado; os encargos voltaram a ficar elegíveis.');
      setAction(undefined);
      void navigate('/admin/financeiro/faturas');
    },
  });
  const pdf = useMutation({
    mutationFn: (inv: InvoiceDetail) => billingApi.download(inv.id, inv.number),
  });
  if (query.isPending) return <LoadingState rows={6} />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  const inv = query.data;
  const reload = () => void query.refetch();
  const draft = inv.status === 'draft';
  const open = inv.status === 'issued' || inv.status === 'partially-paid';
  const can = {
    edit: draft && perms.has('faturamento.create'),
    issue: draft && perms.has('faturamento.issue'),
    discard: draft && perms.has('faturamento.create'),
    download: !draft && perms.has('faturamento.download'),
    receive: open && Number(inv.balance) > 0 && perms.has('faturamento.receive'),
    adjust: (open || inv.status === 'paid') && perms.has('faturamento.propose-adjust'),
  };
  const decided = inv.ledger.filter((e) => e.status !== 'proposed');
  const title = inv.number ? `Fatura ${inv.number}` : 'Rascunho de fatura';
  return (
    <div className="lf-page">
      <PageHeader
        title={title}
        crumbs={[{ label: 'Financeiro' }, { label: 'Faturas', to: '/admin/financeiro/faturas' }, { label: inv.number ?? 'Rascunho' }]}
        description={
          <span className="lf-row">
            <StatusBadge {...invoiceStatus[inv.status]} />
            {inv.overdue ? <StatusBadge {...overdueBadge} /> : null}
            <span>{inv.clientName ?? clientLabel(clients.data, inv.clientId)}</span>
          </span>
        }
      />
      <div className="lf-detail">
        <div className="lf-detail-main">
          <section className="lf-panel" aria-labelledby="fatura-resumo">
            <div className="lf-panel-header">
              <h2 id="fatura-resumo">Resumo</h2>
            </div>
            <div className="lf-panel-body">
              <dl className="lf-dl lf-dl--grid">
                <div>
                  <dt>Filial</dt>
                  <dd>{inv.branchCode ?? inv.branchId.slice(0, 8)}</dd>
                </div>
                <div>
                  <dt>Competência</dt>
                  <dd>{formatPeriod(inv.period)}</dd>
                </div>
                <div>
                  <dt>Vencimento</dt>
                  <dd>{formatLocalDate(inv.dueDate)}</dd>
                </div>
                <div>
                  <dt>Emitida em</dt>
                  <dd>{formatDateTime(inv.issuedAt)}</dd>
                </div>
                <div>
                  <dt>Total faturado</dt>
                  <dd>{formatMoney(inv.billedTotal)}</dd>
                </div>
                <div>
                  <dt>Total devido</dt>
                  <dd>{formatMoney(inv.due)}</dd>
                </div>
                <div>
                  <dt>Recebido (líquido)</dt>
                  <dd>{formatMoney(inv.netPayments)}</dd>
                </div>
                <div>
                  <dt>Saldo</dt>
                  <dd>
                    <strong>{formatMoney(inv.balance)}</strong>
                  </dd>
                </div>
              </dl>
              {inv.cancelReason ? <Alert tone="info" title="Cancelada">{inv.cancelReason}</Alert> : null}
            </div>
          </section>
          <section className="lf-panel" aria-labelledby="fatura-itens">
            <div className="lf-panel-header">
              <h2 id="fatura-itens">Itens</h2>
              <span className="lf-panel-count">{inv.items.length}</span>
            </div>
            <div className="lf-table-wrap lf-table-wrap--flush" role="region" aria-label="Itens da fatura" tabIndex={0}>
              <table className="lf-table lf-table--stack">
                <caption className="lf-visually-hidden">Itens da fatura</caption>
                <thead>
                  <tr>
                    <th scope="col">Descrição</th>
                    <th scope="col">Tipo</th>
                    <th scope="col">Competência</th>
                    <th scope="col" className="lf-num">
                      Valor
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {inv.items.map((i) => (
                    <tr key={i.id}>
                      <td data-label="Descrição">
                        {i.description}
                        {i.sourceLabel ? <span className="lf-hint"> · {i.sourceLabel}</span> : null}
                      </td>
                      <td data-label="Tipo">{i.kind ? chargeKind[i.kind] : '—'}</td>
                      <td data-label="Competência">{formatLocalDate(i.competence)}</td>
                      <td data-label="Valor" className="lf-num">
                        {formatMoney(i.amount)}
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
                      <strong>{formatMoney(draft ? sumMoney(inv.items.map((i) => i.amount)) : inv.billedTotal)}</strong>
                    </td>
                  </tr>
                </tfoot>
              </table>
            </div>
          </section>
          {inv.pending.length > 0 ? (
            <section className="lf-panel" aria-labelledby="fatura-propostas">
              <div className="lf-panel-header">
                <h2 id="fatura-propostas">Propostas aguardando decisão</h2>
                <span className="lf-panel-count">{inv.pending.length}</span>
              </div>
              <ul className="lf-panel-body lf-stack-sm">
                {inv.pending.map((p) => (
                  <li key={p.id} className="lf-row-between">
                    <span className="lf-stack-sm">
                      <strong>
                        {ledgerKind[p.kind]} · {formatMoney(p.amount)}
                      </strong>
                      <span className="lf-hint">
                        {formatDateTime(p.occurredAt)}
                        {p.reason ? ` · ${p.reason}` : ''}
                      </span>
                    </span>
                    {perms.has('faturamento.approve-adjust') ? (
                      <Button size="sm" variant="secondary" onClick={() => setAction({ decide: p })}>
                        Decidir
                      </Button>
                    ) : (
                      <StatusBadge {...ledgerStatus.proposed} />
                    )}
                  </li>
                ))}
              </ul>
            </section>
          ) : null}
          {!draft ? (
            <section className="lf-panel" aria-labelledby="fatura-historico">
              <div className="lf-panel-header">
                <h2 id="fatura-historico">Recebimentos e ajustes</h2>
              </div>
              {decided.length === 0 ? (
                <p className="lf-panel-body lf-hint">Nenhum lançamento registrado.</p>
              ) : (
                <ul className="lf-panel-body lf-stack-sm">
                  {decided.map((e) => (
                    <li key={e.id} className="lf-row-between">
                      <span className="lf-stack-sm">
                        <span className="lf-row">
                          <strong>{ledgerKind[e.kind]}</strong>
                          <StatusBadge {...ledgerStatus[e.status]} />
                          {e.documentRef ? <span className="lf-code">{e.documentRef}</span> : null}
                        </span>
                        <span className="lf-hint">
                          {formatDateTime(e.occurredAt)}
                          {e.method ? ` · ${paymentMethods[e.method as PaymentMethod] ?? e.method}` : ''}
                          {e.externalRef ? ` · ref. ${e.externalRef}` : ''}
                          {e.reason ? ` · ${e.reason}` : ''}
                          {e.decisionReason ? ` · decisão: ${e.decisionReason}` : ''}
                        </span>
                      </span>
                      <span className="lf-row">
                        <strong>{formatMoney(e.amount)}</strong>
                        {e.kind === 'payment' && e.status === 'approved' && e.reversible && Number(e.reversible) > 0 && perms.has('faturamento.propose-adjust') ? (
                          <Button size="sm" variant="ghost" onClick={() => setAction({ reverse: e })}>
                            Estornar
                          </Button>
                        ) : null}
                      </span>
                    </li>
                  ))}
                </ul>
              )}
            </section>
          ) : null}
        </div>
        <aside className="lf-detail-side" aria-label="Ações da fatura">
          {Object.values(can).some(Boolean) ? (
            <section className="lf-panel lf-actions-panel" aria-labelledby="fatura-acoes">
              <div className="lf-panel-header">
                <h2 id="fatura-acoes">Ações</h2>
              </div>
              <div className="lf-panel-body">
                {can.issue ? (
                  <Button variant="primary" onClick={() => setAction('issue')}>
                    Emitir fatura
                  </Button>
                ) : null}
                {can.edit ? <Button onClick={() => setAction('edit')}>Editar rascunho</Button> : null}
                {can.receive ? (
                  <Button variant="primary" onClick={() => setAction('receive')}>
                    Registrar recebimento
                  </Button>
                ) : null}
                {can.download ? (
                  inv.pdfAvailable ? (
                    <Button onClick={() => pdf.mutate(inv)} loading={pdf.isPending}>
                      Baixar PDF
                    </Button>
                  ) : (
                    <p className="lf-hint" role="status">
                      PDF em geração. Atualize em instantes.
                    </p>
                  )
                ) : null}
                <MutationError error={pdf.error} />
                {can.adjust ? <Button onClick={() => setAction('adjust')}>Propor ajuste ou cancelamento</Button> : null}
                {can.discard ? (
                  <Button variant="ghost" onClick={() => setAction('discard')}>
                    Descartar rascunho
                  </Button>
                ) : null}
              </div>
            </section>
          ) : null}
          {perms.has('faturamento.read-receivables') && !draft ? (
            <ButtonLink to={`/admin/financeiro/recebiveis?clientId=${inv.clientId}`} variant="ghost">
              Contas a receber do cliente
            </ButtonLink>
          ) : null}
        </aside>
      </div>
      <ConfirmDialog
        open={action === 'issue'}
        title="Emitir fatura"
        confirmLabel="Emitir"
        busy={issue.isPending}
        onCancel={() => setAction(undefined)}
        onConfirm={() => issue.mutate(inv)}
        error={<MutationError error={issue.error} onReload={reload} />}
      >
        <p>
          A emissão atribui o número definitivo, gera o PDF e publica a fatura ao cliente. Total de {formatMoney(sumMoney(inv.items.map((i) => i.amount)))} com vencimento em{' '}
          {formatLocalDate(inv.dueDate)}. Depois disso, mudanças só por ajuste aprovado.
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
        onConfirm={(reason) => discard.mutate({ inv, reason })}
        error={<MutationError error={discard.error} onReload={reload} />}
      >
        <p>Os encargos voltam a ficar elegíveis para outra fatura.</p>
      </ConfirmDialog>
      {action === 'edit' ? <DraftEditDialog inv={inv} onClose={() => setAction(undefined)} /> : null}
      {action === 'receive' ? <ReceiptDialog inv={inv} onClose={() => setAction(undefined)} /> : null}
      {action === 'adjust' ? <AdjustmentDialog inv={inv} onClose={() => setAction(undefined)} /> : null}
      {typeof action === 'object' && 'reverse' in action ? <ReversalDialog inv={inv} entry={action.reverse} onClose={() => setAction(undefined)} /> : null}
      {typeof action === 'object' && 'decide' in action ? <DecideDialog inv={inv} proposal={action.decide} onClose={() => setAction(undefined)} /> : null}
    </div>
  );
}

// ================================================================================================ contas a receber

const receivableStatus = [
  { value: 'overdue', label: 'Com vencidas' },
  { value: 'current', label: 'Somente a vencer' },
];

/** TL-21-04 · Contas a receber (`/admin/financeiro/recebiveis`). */
export function ReceivablesPage() {
  const perms = usePermissions();
  const list = useListParams(['status', 'branchId', 'clientId'], { sort: '-overdueAmount' });
  const branches = useBranches();
  const clients = useClientOptions();
  const query = useQuery({
    queryKey: [...BILLING_KEY, 'receivables', list.page, list.pageSize, list.sort, list.filters],
    queryFn: ({ signal }) => billingApi.receivables({ page: list.page, pageSize: list.pageSize, sort: list.sort, ...list.filters }, signal),
    placeholderData: keepPreviousData,
  });
  const columns: Column<ReceivableView>[] = [
    { key: 'client', header: 'Cliente', wrap: true, render: (r) => r.clientName ?? clientLabel(clients.data, r.clientId) },
    { key: 'branch', header: 'Filial', render: (r) => r.branchCode ?? branchLabel(branches.data, r.branchId) },
    { key: 'invoices', header: 'Faturas em aberto', align: 'right', render: (r) => r.invoices },
    { key: 'overdue', header: 'Vencido', sortKey: 'overdueAmount', align: 'right', render: (r) => (Number(r.overdueAmount) > 0 ? <strong>{formatMoney(r.overdueAmount)}</strong> : formatMoney(r.overdueAmount)) },
    { key: 'due', header: 'A vencer', align: 'right', render: (r) => formatMoney(r.dueAmount) },
    { key: 'open', header: 'Saldo', sortKey: 'openAmount', align: 'right', render: (r) => formatMoney(r.openAmount) },
    { key: 'last', header: 'Última baixa', sortKey: 'lastPaymentAt', muted: true, render: (r) => formatDateTime(r.lastPaymentAt) },
    {
      key: 'go',
      header: 'Ações',
      hideHeader: true,
      actions: true,
      render: (r) =>
        perms.has('faturamento.read') ? (
          <Link to={`/admin/financeiro/faturas?clientId=${r.clientId}&branchId=${r.branchId}${Number(r.overdueAmount) > 0 ? '&status=overdue' : ''}`}>Ver faturas</Link>
        ) : null,
    },
  ];
  return (
    <div className="lf-page">
      <PageHeader title="Contas a receber" crumbs={[{ label: 'Financeiro' }, { label: 'Contas a receber' }]} count={query.data?.total} description="Saldo em aberto por cliente e filial, separando vencido e a vencer." />
      <ListBody
        query={query}
        filters={
          <>
            <FilterSelect label="Situação" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={receivableStatus} />
            <FilterSelect label="Filial" value={list.filters.branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={branchOpts(branches.data)} />
            <FilterSelect label="Cliente" value={list.filters.clientId ?? ''} onChange={(e) => list.update({ clientId: e.target.value })} placeholder="Todos" options={branchOpts(clients.data)} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Contas a receber', columns, rowKey: (r) => `${r.clientId}:${r.branchId}`, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum saldo em aberto."
        emptyText="Faturas emitidas com saldo aparecem aqui."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
    </div>
  );
}
