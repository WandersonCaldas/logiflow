import { useState } from 'react';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { calendarsApi, reasonsApi, slaPoliciesApi } from '../../../api/cadastros';
import type { SlaMode, SlaPolicyInput, SlaPolicyView } from '../../../api/cadastros-types';
import { isStale } from '../../../api/problem';
import { usePermissions } from '../../../auth/session';
import { Button } from '../../../components/Button';
import type { Column } from '../../../components/DataTable';
import { Dialog } from '../../../components/Dialog';
import { StatusBadge } from '../../../components/feedback';
import { Checkbox, ErrorSummary, SelectField, TextField } from '../../../components/form';
import { FilterSearch, ListBody, PageHeader } from '../../../components/Page';
import { useToast } from '../../../components/toast';
import { formatDateTime } from '../../../lib/format';
import { useDebouncedSearch, useListParams } from '../../../lib/listParams';
import { useFormErrors } from '../../../lib/useFormErrors';
import { uuidv4 } from '../../../lib/uuid';
import { MutationError } from '../../shared/common';
import { ConfigTabs, fromLocalInput, toLocalInput, versionStatus } from '../cadastros/shared';

const FIELDS = ['code', 'calendarId', 'minutes', 'mode', 'alertMinutes', 'pauseCodes', 'effectiveAt'] as const;
const LABELS = { code: 'Código', calendarId: 'Calendário', minutes: 'Prazo', mode: 'Contagem', alertMinutes: 'Alerta', pauseCodes: 'Motivos de pausa', effectiveAt: 'Vigência' };
export const slaModes: Record<SlaMode, string> = { business: 'Horas úteis do calendário', elapsed: 'Tempo corrido' };

export function formatMinutes(m: number): string {
  const h = Math.floor(m / 60);
  const r = m % 60;
  if (h === 0) return `${r} min`;
  return r ? `${h} h ${r} min` : `${h} h`;
}

export function validatePolicy(p: SlaPolicyInput, now = Date.now()): Record<string, string> {
  const e: Record<string, string> = {};
  if (!p.code.trim()) e.code = 'Informe o código.';
  if (!p.calendarId) e.calendarId = 'Escolha o calendário.';
  if (!Number.isInteger(p.minutes) || p.minutes <= 0) e.minutes = 'Informe o prazo em minutos, maior que zero.';
  if (!Number.isInteger(p.alertMinutes) || p.alertMinutes < 0) e.alertMinutes = 'Informe o alerta em minutos (zero ou mais).';
  else if (!e.minutes && p.alertMinutes >= p.minutes) e.alertMinutes = 'O alerta deve ocorrer antes do fim do prazo.';
  if (!p.effectiveAt) e.effectiveAt = 'Informe a vigência.';
  else if (new Date(p.effectiveAt).getTime() < now - 60_000) e.effectiveAt = 'A vigência não pode estar no passado.';
  return e;
}

type Mode = { kind: 'new' } | { kind: 'version'; from: SlaPolicyView } | { kind: 'adjust'; target: SlaPolicyView };

function PolicyEditor({ mode, onClose }: { mode: Mode; onClose: () => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  const perms = usePermissions();
  const [id] = useState(() => (mode.kind === 'adjust' ? mode.target.id : uuidv4()));
  const src = mode.kind === 'adjust' ? mode.target : mode.kind === 'version' ? mode.from : undefined;
  const [form, setForm] = useState<Omit<SlaPolicyInput, 'effectiveAt'>>(() => ({
    code: src?.code ?? '',
    calendarId: src?.calendarId ?? '',
    minutes: src?.minutes ?? 1440,
    mode: src?.mode ?? 'business',
    alertMinutes: src?.alertMinutes ?? 120,
    pauseCodes: src?.pauseCodes ?? [],
  }));
  const [effective, setEffective] = useState(() => (mode.kind === 'adjust' ? toLocalInput(mode.target.effectiveAt) : ''));
  const errors = useFormErrors('politica-sla', FIELDS);
  const calendars = useQuery({
    queryKey: ['admin', 'calendars', 'policy-options'],
    queryFn: ({ signal }) => calendarsApi.list({ pageSize: 100, sort: 'code' }, signal),
    select: (p) => p.items.filter((c) => c.status !== 'superseded' || c.id === form.calendarId),
    enabled: perms.has('configuracoes.read-calendar'),
    staleTime: 60_000,
  });
  const reasons = useQuery({
    queryKey: ['admin', 'reasons', 'sla-options'],
    queryFn: ({ signal }) => reasonsApi.list({ pageSize: 100, sort: 'code', category: 'sla', active: true }, signal),
    select: (p) => p.items,
    enabled: perms.has('configuracoes.read-reasons'),
    staleTime: 60_000,
  });
  const body = (): SlaPolicyInput => ({ ...form, code: form.code.trim(), effectiveAt: effective ? fromLocalInput(effective) : '' });
  const m = useMutation({
    mutationFn: () => slaPoliciesApi.save(id, mode.kind === 'adjust' ? mode.target.version : undefined, body()),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ['admin', 'sla-policies'] });
      toast.success(mode.kind === 'adjust' ? 'Versão prevista ajustada.' : 'Nova versão da política publicada.');
      onClose();
    },
    onError: (e) => (isStale(e) ? errors.clear() : errors.fromError(e)),
  });
  const submit = () => {
    if (errors.setLocal(validatePolicy(body()))) m.mutate();
  };
  const knownCodes = new Set((reasons.data ?? []).map((r) => r.code));
  const extraCodes = form.pauseCodes.filter((c) => !knownCodes.has(c));
  const title = mode.kind === 'new' ? 'Nova política de SLA' : mode.kind === 'version' ? `Nova versão de ${mode.from.code}` : `Ajustar versão prevista de ${mode.target.code}`;
  return (
    <Dialog
      open
      onClose={onClose}
      variant="wide"
      title={title}
      description="A nova versão vale para operações iniciadas após a vigência; o histórico não é recalculado."
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={m.isPending}>
            Cancelar
          </Button>
          <Button variant="primary" onClick={submit} loading={m.isPending}>
            {mode.kind === 'adjust' ? 'Salvar ajuste' : 'Publicar nova versão'}
          </Button>
        </>
      }
    >
      <form className="lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); submit(); }}>
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={LABELS} />
        <MutationError error={isStale(m.error) ? m.error : null} onReload={() => { m.reset(); void qc.invalidateQueries({ queryKey: ['admin', 'sla-policies'] }); onClose(); }} />
        <div className="lf-grid-2">
          <TextField id={errors.id('code')} label="Código" required disabled={mode.kind !== 'new'} maxLength={40} className="lf-input--mono" value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value })} error={errors.error('code')} />
          <SelectField
            id={errors.id('calendarId')}
            label="Calendário"
            required
            value={form.calendarId}
            onChange={(e) => setForm({ ...form, calendarId: e.target.value })}
            placeholder="Selecione"
            options={(calendars.data ?? []).map((c) => ({ value: c.id, label: `${c.name} (${c.code}, rev. ${c.revision})` }))}
            error={errors.error('calendarId')}
          />
          <SelectField id={errors.id('mode')} label="Contagem" required value={form.mode} onChange={(e) => setForm({ ...form, mode: e.target.value as SlaMode })} options={Object.entries(slaModes).map(([value, label]) => ({ value, label }))} error={errors.error('mode')} />
          <TextField id={errors.id('minutes')} label="Prazo (minutos)" required type="number" min={1} step={1} hint={form.minutes > 0 ? `Equivale a ${formatMinutes(form.minutes)}.` : undefined} value={String(form.minutes)} onChange={(e) => setForm({ ...form, minutes: Number(e.target.value) })} error={errors.error('minutes')} />
          <TextField id={errors.id('alertMinutes')} label="Alerta antes do fim (minutos)" required type="number" min={0} step={1} value={String(form.alertMinutes)} onChange={(e) => setForm({ ...form, alertMinutes: Number(e.target.value) })} error={errors.error('alertMinutes')} />
          <TextField id={errors.id('effectiveAt')} label="Vigência a partir de" required type="datetime-local" hint="Horário do seu navegador." value={effective} onChange={(e) => setEffective(e.target.value)} error={errors.error('effectiveAt')} />
        </div>
        <fieldset className="lf-fieldset" id={errors.id('pauseCodes')} tabIndex={-1}>
          <legend>Motivos que pausam o prazo</legend>
          {reasons.data && reasons.data.length === 0 ? <p className="lf-hint">Nenhum motivo ativo da categoria SLA (pausa).</p> : null}
          <div className="lf-check-grid">
            {(reasons.data ?? []).map((r) => (
              <Checkbox
                key={r.id}
                label={`${r.code} · ${r.label}`}
                checked={form.pauseCodes.includes(r.code)}
                onChange={(e) => setForm({ ...form, pauseCodes: e.target.checked ? [...form.pauseCodes, r.code] : form.pauseCodes.filter((x) => x !== r.code) })}
              />
            ))}
            {extraCodes.map((c) => (
              <Checkbox key={c} label={`${c} (inativo)`} checked onChange={() => setForm({ ...form, pauseCodes: form.pauseCodes.filter((x) => x !== c) })} />
            ))}
          </div>
          {errors.error('pauseCodes') ? <span className="lf-field-error">{errors.error('pauseCodes')}</span> : null}
        </fieldset>
        <button type="submit" hidden />
      </form>
    </Dialog>
  );
}

/** TL-20-02 · Políticas de SLA (`/admin/configuracoes/prazos`). */
export function SlaPoliciesPage() {
  const perms = usePermissions();
  const canManage = perms.has('indicadores.manage-policy');
  const list = useListParams([], { sort: 'code' });
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const [mode, setMode] = useState<Mode>();
  const calendars = useQuery({
    queryKey: ['admin', 'calendars', 'policy-options'],
    queryFn: ({ signal }) => calendarsApi.list({ pageSize: 100, sort: 'code' }, signal),
    select: (p) => p.items,
    enabled: perms.has('configuracoes.read-calendar'),
    staleTime: 60_000,
  });
  const query = useQuery({
    queryKey: ['admin', 'sla-policies', list.page, list.pageSize, list.sort, list.q],
    queryFn: ({ signal }) => slaPoliciesApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, q: list.q }, signal),
    placeholderData: keepPreviousData,
  });
  const latest = new Map<string, number>();
  for (const p of query.data?.items ?? []) latest.set(p.code, Math.max(latest.get(p.code) ?? 0, p.revision));
  const calendarName = (id: string) => {
    const c = calendars.data?.find((x) => x.id === id);
    return c ? `${c.name} (rev. ${c.revision})` : '—';
  };
  const columns: Column<SlaPolicyView>[] = [
    { key: 'code', header: 'Código', sortKey: 'code', render: (p) => <code>{p.code}</code> },
    { key: 'rev', header: 'Versão', align: 'right', render: (p) => p.revision },
    { key: 'deadline', header: 'Prazo', render: (p) => `${formatMinutes(p.minutes)} · alerta ${formatMinutes(p.alertMinutes)} antes` },
    { key: 'mode', header: 'Contagem', wrap: true, render: (p) => slaModes[p.mode] },
    { key: 'calendar', header: 'Calendário', wrap: true, muted: true, render: (p) => calendarName(p.calendarId) },
    { key: 'pause', header: 'Pausas', wrap: true, muted: true, render: (p) => p.pauseCodes.join(', ') || '—' },
    { key: 'effective', header: 'Vigência', sortKey: 'effectiveAt', render: (p) => formatDateTime(p.effectiveAt) },
    { key: 'status', header: 'Situação', render: (p) => <StatusBadge {...versionStatus[p.status]} /> },
    {
      key: 'actions',
      header: 'Ações',
      hideHeader: true,
      actions: true,
      render: (p) =>
        canManage ? (
          <span className="lf-row-actions">
            {p.status === 'scheduled' && latest.get(p.code) === p.revision ? (
              <Button size="sm" variant="ghost" onClick={() => setMode({ kind: 'adjust', target: p })}>
                Ajustar<span className="lf-visually-hidden"> versão {p.revision} de {p.code}</span>
              </Button>
            ) : null}
            {p.status === 'current' || p.status === 'scheduled' ? (
              <Button size="sm" variant="ghost" onClick={() => setMode({ kind: 'version', from: p })}>
                Nova versão<span className="lf-visually-hidden"> de {p.code}</span>
              </Button>
            ) : null}
          </span>
        ) : null,
    },
  ];
  const newButton = canManage ? (
    <Button variant="primary" onClick={() => setMode({ kind: 'new' })}>
      Nova política
    </Button>
  ) : null;
  return (
    <div className="lf-page lf-cadastros">
      <PageHeader
        title="Prazos de SLA"
        crumbs={[{ label: 'Configurações', to: '/admin/configuracoes' }, { label: 'Prazos de SLA' }]}
        count={query.data?.total}
        description="Políticas versionadas; publicar não recalcula o histórico."
        actions={newButton}
      />
      <ConfigTabs />
      <ListBody
        query={query}
        search={<FilterSearch placeholder="Código" value={search} onChange={setSearch} />}
        table={{ caption: 'Versões de políticas de SLA', columns, rowKey: (p) => p.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhuma política de SLA cadastrada."
        emptyAction={newButton}
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      {mode && canManage ? <PolicyEditor mode={mode} onClose={() => setMode(undefined)} /> : null}
    </div>
  );
}
