import { useState } from 'react';
import { Link } from 'react-router';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { slaApi, type SlaView } from '../../../api/indicadores';
import { reasonsApi } from '../../../api/cadastros';
import { isStale } from '../../../api/problem';
import { usePermissions } from '../../../auth/session';
import { Button } from '../../../components/Button';
import type { Column } from '../../../components/DataTable';
import { StatusBadge } from '../../../components/feedback';
import { ErrorSummary, SelectField, TextField, TextareaField } from '../../../components/form';
import { FilterSearch, FilterSelect, ListBody, PageHeader } from '../../../components/Page';
import { useToast } from '../../../components/toast';
import { formatDateTime } from '../../../lib/format';
import { useDebouncedSearch, useListParams } from '../../../lib/listParams';
import { useFormErrors } from '../../../lib/useFormErrors';
import { MutationError } from '../../shared/common';
import { serviceLabel, useIdempotencyKey, useServiceOptions } from '../../operacao/shared';
import { ActionDialog } from '../operacao/common';
import { branchLabel, branchOptions, useBranches } from '../cadastros/shared';
import { apiPeriod, formatMinutes, PeriodFields, remainingLabel, slaStatus } from '../../indicadores/shared';

const SLA_KEY = ['admin', 'sla'] as const;
const OPEN = new Set(['active', 'at-risk', 'overdue']);

/** TL-20-01 · acompanhamento de prazos (EP-20-01) com pausa e retomada por supervisão (EP-20-05/06). */
export function SlaPage() {
  const perms = usePermissions();
  const canPause = perms.has('indicadores.pause');
  const list = useListParams(['status', 'branchId', 'serviceId', 'from', 'to'], { sort: 'effectiveDueAt' });
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const branches = useBranches();
  const services = useServiceOptions('admin');
  const [dialog, setDialog] = useState<{ clock: SlaView; action: 'pause' | 'resume' } | null>(null);
  const { from, to, ...rest } = list.filters;
  const query = useQuery({
    queryKey: [...SLA_KEY, list.page, list.pageSize, list.sort, list.q, list.filters],
    queryFn: ({ signal }) => slaApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, q: list.q, ...rest, ...apiPeriod(from, to) }, signal),
    placeholderData: keepPreviousData,
  });
  const detail = (c: SlaView) => (c.shipmentId ? `/admin/operacao/encomendas/${c.shipmentId}` : c.pickupId ? `/admin/operacao/coletas/${c.pickupId}` : undefined);
  const columns: Column<SlaView>[] = [
    {
      key: 'code',
      header: 'Referência',
      wrap: true,
      render: (c) => {
        const to = detail(c);
        const label = <span className="lf-code">{c.code || c.id.slice(0, 8)}</span>;
        return (
          <span className="lf-sla-due">
            {to ? <Link to={to}>{label}</Link> : label}
            <span className="lf-hint">{c.kind === 'pickup' ? 'Coleta' : 'Entrega'}</span>
          </span>
        );
      },
    },
    { key: 'service', header: 'Serviço', wrap: true, render: (c) => serviceLabel(services.data, c.serviceId) },
    { key: 'branch', header: 'Filial', render: (c) => branchLabel(branches.data, c.branchId) },
    { key: 'original', header: 'Prazo original', sortKey: 'originalDueAt', muted: true, render: (c) => formatDateTime(c.originalDueAt) },
    {
      key: 'effective',
      header: 'Prazo efetivo',
      sortKey: 'effectiveDueAt',
      render: (c) => (
        <span className="lf-sla-due">
          {formatDateTime(c.effectiveDueAt)}
          {c.pausedMinutes > 0 ? <span className="lf-hint">{`+${formatMinutes(c.pausedMinutes)} em pausas`}</span> : null}
        </span>
      ),
    },
    { key: 'remaining', header: 'Restante', render: (c) => remainingLabel(c.remainingMinutes, c.status) },
    {
      key: 'status',
      header: 'Situação',
      sortKey: 'status',
      wrap: true,
      render: (c) => (
        <span className="lf-sla-due">
          <StatusBadge {...slaStatus[c.status]} />
          {c.status === 'paused' && c.pauseReason ? <span className="lf-hint">{`${c.pauseReason} · desde ${formatDateTime(c.pausedAt)}`}</span> : null}
        </span>
      ),
    },
    ...(canPause
      ? [
          {
            key: 'actions',
            header: 'Ações',
            hideHeader: true,
            actions: true,
            render: (c: SlaView) =>
              OPEN.has(c.status) ? (
                <Button size="sm" variant="secondary" onClick={() => setDialog({ clock: c, action: 'pause' })} aria-label={`Pausar prazo ${c.code}`}>
                  Pausar
                </Button>
              ) : c.status === 'paused' ? (
                <Button size="sm" variant="primary" onClick={() => setDialog({ clock: c, action: 'resume' })} aria-label={`Retomar prazo ${c.code}`}>
                  Retomar
                </Button>
              ) : null,
          } satisfies Column<SlaView>,
        ]
      : []),
  ];
  return (
    <div className="lf-page">
      <PageHeader
        title="Prazos (SLA)"
        crumbs={[{ label: 'Indicadores' }, { label: 'Prazos' }]}
        count={query.data?.total}
        description="Prazo original fixado na aceitação e prazo efetivo após pausas autorizadas. Atrasados e em risco primeiro."
      />
      <ListBody
        query={query}
        search={<FilterSearch value={search} onChange={setSearch} placeholder="Rastreio ou referência" label="Pesquisar por rastreio ou referência" />}
        filters={
          <>
            <FilterSelect label="Situação" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={Object.entries(slaStatus).map(([value, s]) => ({ value, label: s.label }))} />
            <FilterSelect label="Filial" value={list.filters.branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={branchOptions(branches.data, list.filters.branchId ? [list.filters.branchId] : [])} />
            <FilterSelect label="Serviço" value={list.filters.serviceId ?? ''} onChange={(e) => list.update({ serviceId: e.target.value })} placeholder="Todos" options={(services.data ?? []).map((s) => ({ value: s.id, label: `${s.code} · ${s.name}` }))} />
            <PeriodFields from={from ?? ''} to={to ?? ''} onChange={(p) => list.update({ from: p.from, to: p.to })} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Prazos de coletas e entregas', columns, rowKey: (c) => c.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum prazo em acompanhamento."
        emptyText="Os prazos começam na aceitação de coletas e encomendas."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      {dialog?.action === 'pause' ? <PauseDialog clock={dialog.clock} onClose={() => setDialog(null)} onReload={() => { void query.refetch(); setDialog(null); }} /> : null}
      {dialog?.action === 'resume' ? <ResumeDialog clock={dialog.clock} onClose={() => setDialog(null)} onReload={() => { void query.refetch(); setDialog(null); }} /> : null}
    </div>
  );
}

const PAUSE_LABELS = { reasonCode: 'Motivo', reason: 'Justificativa' };

function PauseDialog({ clock, onClose, onReload }: { clock: SlaView; onClose: () => void; onReload: () => void }) {
  const toast = useToast();
  const qc = useQueryClient();
  const errors = useFormErrors('pausar-sla', Object.keys(PAUSE_LABELS));
  const [key, renewKey] = useIdempotencyKey();
  const [reasonCode, setReasonCode] = useState('');
  const [reason, setReason] = useState('');
  const reasons = useQuery({
    queryKey: ['admin', 'reasons', 'sla'],
    queryFn: ({ signal }) => reasonsApi.list({ pageSize: 100, active: true, category: 'sla', sort: 'code' }, signal),
    select: (p) => p.items.filter((r) => r.category === 'sla' && r.active),
    staleTime: 60_000,
    retry: false,
  });
  const m = useMutation({
    mutationFn: () => slaApi.pause(clock.id, clock.version, { reasonCode: reasonCode.trim(), reason: reason.trim() }, key),
    onSuccess: () => {
      renewKey();
      void qc.invalidateQueries({ queryKey: SLA_KEY });
      toast.success('Prazo pausado.');
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = {};
    if (!reasonCode.trim()) e.reasonCode = 'Escolha o motivo da pausa.';
    if (reason.trim().length < 3) e.reason = 'Descreva a justificativa (mínimo de 3 caracteres).';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Pausar prazo" description={`${clock.code} · prazo efetivo ${formatDateTime(clock.effectiveDueAt)}`} confirm="Pausar" busy={m.isPending} onClose={onClose} onConfirm={submit}>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={PAUSE_LABELS} />
      {isStale(m.error) ? <MutationError error={m.error} onReload={onReload} /> : null}
      {reasons.isError ? (
        <TextField id={errors.id('reasonCode')} label="Código do motivo" required hint="Motivo da categoria SLA permitido pela política do prazo." value={reasonCode} onChange={(e) => setReasonCode(e.target.value.toUpperCase())} error={errors.error('reasonCode')} />
      ) : (
        <SelectField
          id={errors.id('reasonCode')}
          label="Motivo"
          required
          hint="Somente motivos permitidos pela política fixada no prazo são aceitos."
          value={reasonCode}
          onChange={(e) => setReasonCode(e.target.value)}
          placeholder={reasons.isPending ? 'Carregando…' : 'Selecione'}
          options={(reasons.data ?? []).map((r) => ({ value: r.code, label: `${r.code} · ${r.label}` }))}
          error={errors.error('reasonCode')}
        />
      )}
      <TextareaField id={errors.id('reason')} label="Justificativa" required maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
      <p className="lf-sla-preview lf-hint">
        {`Enquanto pausado, o tempo não conta. Ao retomar, o prazo efetivo avança pelos minutos elegíveis da pausa; o prazo original (${formatDateTime(clock.originalDueAt)}) não muda.`}
      </p>
    </ActionDialog>
  );
}

function ResumeDialog({ clock, onClose, onReload }: { clock: SlaView; onClose: () => void; onReload: () => void }) {
  const toast = useToast();
  const qc = useQueryClient();
  const labels = { reason: 'Justificativa' };
  const errors = useFormErrors('retomar-sla', Object.keys(labels));
  const [key, renewKey] = useIdempotencyKey();
  const [reason, setReason] = useState('');
  const m = useMutation({
    mutationFn: () => slaApi.resume(clock.id, clock.version, { reason: reason.trim() }, key),
    onSuccess: (v) => {
      renewKey();
      void qc.invalidateQueries({ queryKey: SLA_KEY });
      toast.success(`Prazo retomado. Novo prazo efetivo: ${formatDateTime(v.effectiveDueAt)}.`);
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    if (errors.setLocal(reason.trim().length < 3 ? { reason: 'Descreva a justificativa (mínimo de 3 caracteres).' } : {})) m.mutate();
  };
  return (
    <ActionDialog title="Retomar prazo" description={`${clock.code} · ${clock.pauseReason ?? 'pausado'}`} confirm="Retomar" busy={m.isPending} onClose={onClose} onConfirm={submit}>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={labels} />
      {isStale(m.error) ? <MutationError error={m.error} onReload={onReload} /> : null}
      <p className="lf-sla-preview">
        {`Pausado desde ${formatDateTime(clock.pausedAt)} · ${formatMinutes(clock.pauseMinutes ?? 0)} elegíveis até agora. O prazo efetivo (${formatDateTime(clock.effectiveDueAt)}) será recalculado no calendário da política.`}
      </p>
      <TextareaField id={errors.id('reason')} label="Justificativa" required maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
    </ActionDialog>
  );
}
