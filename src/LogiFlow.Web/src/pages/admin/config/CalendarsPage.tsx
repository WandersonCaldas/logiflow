import { useState } from 'react';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { calendarsApi } from '../../../api/cadastros';
import type { CalendarInput, CalendarRecord, DayWindows } from '../../../api/cadastros-types';
import { isStale } from '../../../api/problem';
import { usePermissions } from '../../../auth/session';
import { Button } from '../../../components/Button';
import type { Column } from '../../../components/DataTable';
import { Dialog } from '../../../components/Dialog';
import { StatusBadge } from '../../../components/feedback';
import { ErrorSummary, TextareaField, TextField } from '../../../components/form';
import { FilterSearch, ListBody, PageHeader } from '../../../components/Page';
import { useToast } from '../../../components/toast';
import { formatDate, formatDateTime } from '../../../lib/format';
import { useDebouncedSearch, useListParams } from '../../../lib/listParams';
import { useFormErrors } from '../../../lib/useFormErrors';
import { uuidv4 } from '../../../lib/uuid';
import { MutationError } from '../../shared/common';
import { addDays, branchLabel, ConfigTabs, fromLocalInput, toLocalInput, useBranches, versionStatus } from '../cadastros/shared';

export const WEEKDAY_NAMES = ['Segunda', 'Terça', 'Quarta', 'Quinta', 'Sexta', 'Sábado', 'Domingo'];
const HHMM = /^([01]\d|2[0-3]):[0-5]\d$/;

const toMinutes = (t: string) => {
  if (t === '24:00') return 1440;
  const [h, m] = t.split(':').map(Number);
  return (h ?? 0) * 60 + (m ?? 0);
};

/** Semana completa (1..7) a partir do que veio do servidor. */
export function fullWeek(days: DayWindows[]): DayWindows[] {
  return Array.from({ length: 7 }, (_, i) => ({ weekday: i + 1, windows: days.find((d) => d.weekday === i + 1)?.windows ?? [] }));
}

/** RN-25-02: janelas HH:mm (24:00 só no fechamento), abertura antes do fechamento, sem sobreposição; feriados únicos. */
export function validateCalendar(c: CalendarInput, now = Date.now()): Record<string, string> {
  const e: Record<string, string> = {};
  if (!c.code.trim()) e.code = 'Informe o código.';
  if (!c.name.trim()) e.name = 'Informe o nome.';
  c.weekdays.forEach((d, i) => {
    if (d.windows.length > 6) e[`weekdays.${i}.windows`] = 'Use até seis janelas por dia.';
    const parsed: { o: number; c: number; j: number }[] = [];
    d.windows.forEach((w, j) => {
      const base = `weekdays.${i}.windows.${j}`;
      if (!HHMM.test(w.opensAt)) e[`${base}.opensAt`] = 'Use o formato HH:mm.';
      if (!HHMM.test(w.closesAt) && w.closesAt !== '24:00') e[`${base}.closesAt`] = 'Use o formato HH:mm (24:00 para fim do dia).';
      if (e[`${base}.opensAt`] || e[`${base}.closesAt`]) return;
      const o = toMinutes(w.opensAt);
      const cl = toMinutes(w.closesAt);
      if (cl <= o) e[`${base}.closesAt`] = 'O fechamento deve ser posterior à abertura; períodos após a meia-noite vão no dia seguinte.';
      else parsed.push({ o, c: cl, j });
    });
    parsed.sort((a, b) => a.o - b.o);
    for (let k = 1; k < parsed.length; k++) {
      const cur = parsed[k];
      const prev = parsed[k - 1];
      if (cur && prev && cur.o < prev.c) e[`weekdays.${i}.windows.${cur.j}.opensAt`] = 'As janelas do dia não podem se sobrepor.';
    }
  });
  if (new Set(c.holidays).size !== c.holidays.length) e.holidays = 'Data de feriado repetida.';
  if (!c.effectiveAt) e.effectiveAt = 'Informe a vigência.';
  else if (new Date(c.effectiveAt).getTime() < now - 60_000) e.effectiveAt = 'A vigência não pode estar no passado.';
  if (!c.reason.trim()) e.reason = 'Informe o motivo.';
  return e;
}

export interface PreviewDay {
  date: string;
  weekday: number;
  kind: 'work' | 'holiday' | 'closed';
  windows: string;
}

/** Prévia de dias úteis a partir de `start` (yyyy-MM-dd): feriado prevalece; dia sem janela é fechado. */
export function businessDayPreview(c: Pick<CalendarInput, 'weekdays' | 'holidays'>, start: string, days = 14): PreviewDay[] {
  return Array.from({ length: days }, (_, i) => {
    const date = addDays(start, i);
    const [y, m, d] = date.split('-').map(Number);
    const weekday = ((new Date(Date.UTC(y ?? 1970, (m ?? 1) - 1, d ?? 1)).getUTCDay() + 6) % 7) + 1;
    const windows = c.weekdays.find((w) => w.weekday === weekday)?.windows ?? [];
    const kind = c.holidays.includes(date) ? 'holiday' : windows.length === 0 ? 'closed' : 'work';
    return { date, weekday, kind, windows: windows.map((w) => `${w.opensAt}–${w.closesAt}`).join(', ') };
  });
}

function todayLocal(): string {
  const d = new Date();
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
}

const KIND_TEXT = { work: 'Útil', holiday: 'Feriado', closed: 'Fechado' } as const;

export function CalendarPreview({ value, start = todayLocal() }: { value: Pick<CalendarInput, 'weekdays' | 'holidays'>; start?: string }) {
  const days = businessDayPreview(value, start);
  return (
    <section aria-labelledby="cal-preview-title" className="lf-stack-sm">
      <h3 id="cal-preview-title" className="lf-section-title">
        Próximos 14 dias
      </h3>
      <ul className="lf-cal-preview">
        {days.map((d) => (
          <li key={d.date} data-kind={d.kind}>
            <strong>
              {WEEKDAY_NAMES[d.weekday - 1]?.slice(0, 3)} {formatDate(`${d.date}T12:00:00Z`).slice(0, 5)}
            </strong>
            <br />
            {KIND_TEXT[d.kind]}
            {d.kind === 'work' ? <span className="lf-visually-hidden"> {d.windows}</span> : null}
          </li>
        ))}
      </ul>
    </section>
  );
}

type Mode = { kind: 'new' } | { kind: 'version'; from: CalendarRecord } | { kind: 'adjust'; target: CalendarRecord };

function fieldsFor(weekdays: DayWindows[]): string[] {
  const f = ['code', 'name', 'holidays', 'effectiveAt', 'reason'];
  weekdays.forEach((d, i) => {
    f.push(`weekdays.${i}.windows`);
    d.windows.forEach((_, j) => f.push(`weekdays.${i}.windows.${j}.opensAt`, `weekdays.${i}.windows.${j}.closesAt`));
  });
  return f;
}

function labelsFor(weekdays: DayWindows[]): Record<string, string> {
  const l: Record<string, string> = { code: 'Código', name: 'Nome', holidays: 'Feriados', effectiveAt: 'Vigência', reason: 'Motivo' };
  weekdays.forEach((d, i) => {
    const day = WEEKDAY_NAMES[d.weekday - 1] ?? '';
    l[`weekdays.${i}.windows`] = `${day}: janelas`;
    d.windows.forEach((_, j) => {
      l[`weekdays.${i}.windows.${j}.opensAt`] = `${day}, janela ${j + 1}: abertura`;
      l[`weekdays.${i}.windows.${j}.closesAt`] = `${day}, janela ${j + 1}: fechamento`;
    });
  });
  return l;
}

export function CalendarEditor({ mode, onClose }: { mode: Mode; onClose: () => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  const [id] = useState(() => (mode.kind === 'adjust' ? mode.target.id : uuidv4()));
  const src = mode.kind === 'adjust' ? mode.target : mode.kind === 'version' ? mode.from : undefined;
  const [form, setForm] = useState<Omit<CalendarInput, 'effectiveAt'>>(() => ({
    code: src?.code ?? '',
    name: src?.name ?? '',
    weekdays: src
      ? fullWeek(src.weekdays)
      : fullWeek([1, 2, 3, 4, 5].map((weekday) => ({ weekday, windows: [{ opensAt: '08:00', closesAt: '18:00' }] }))),
    holidays: src?.holidays ?? [],
    reason: '',
  }));
  const [effective, setEffective] = useState(() => (mode.kind === 'adjust' ? toLocalInput(mode.target.effectiveAt) : ''));
  const [holiday, setHoliday] = useState('');
  const errors = useFormErrors('calendario', fieldsFor(form.weekdays));
  const body = (): CalendarInput => ({ ...form, code: form.code.trim(), name: form.name.trim(), reason: form.reason.trim(), effectiveAt: effective ? fromLocalInput(effective) : '' });
  const m = useMutation({
    mutationFn: () => calendarsApi.save(id, mode.kind === 'adjust' ? mode.target.version : undefined, body()),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ['admin', 'calendars'] });
      void qc.invalidateQueries({ queryKey: ['admin', 'calendars-options'] });
      toast.success(mode.kind === 'adjust' ? 'Versão prevista ajustada.' : 'Versão do calendário publicada.');
      onClose();
    },
    onError: (e) => (isStale(e) ? errors.clear() : errors.fromError(e)),
  });
  const submit = () => {
    if (errors.setLocal(validateCalendar(body()))) m.mutate();
  };
  const setWindow = (i: number, j: number, k: 'opensAt' | 'closesAt', v: string) =>
    setForm({ ...form, weekdays: form.weekdays.map((d, x) => (x === i ? { ...d, windows: d.windows.map((w, y) => (y === j ? { ...w, [k]: v } : w)) } : d)) });
  const addWindow = (i: number) =>
    setForm({ ...form, weekdays: form.weekdays.map((d, x) => (x === i ? { ...d, windows: [...d.windows, { opensAt: d.windows.length ? '13:00' : '08:00', closesAt: d.windows.length ? '18:00' : '12:00' }] } : d)) });
  const removeWindow = (i: number, j: number) => setForm({ ...form, weekdays: form.weekdays.map((d, x) => (x === i ? { ...d, windows: d.windows.filter((_, y) => y !== j) } : d)) });
  const addHoliday = () => {
    if (!holiday) return;
    if (form.holidays.includes(holiday)) {
      errors.setLocal({ holidays: 'Data de feriado repetida.' });
      return;
    }
    setForm({ ...form, holidays: [...form.holidays, holiday].sort() });
    setHoliday('');
  };
  const title = mode.kind === 'new' ? 'Novo calendário' : mode.kind === 'version' ? `Nova versão de ${mode.from.code}` : `Ajustar versão prevista de ${mode.target.code}`;
  const stale = isStale(m.error);
  return (
    <Dialog
      open
      onClose={onClose}
      variant="wide"
      title={title}
      description="Uma nova versão vale a partir da vigência; prazos já calculados não mudam."
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={m.isPending}>
            Cancelar
          </Button>
          <Button variant="primary" onClick={submit} loading={m.isPending}>
            {mode.kind === 'adjust' ? 'Salvar ajuste' : 'Publicar versão'}
          </Button>
        </>
      }
    >
      <form className="lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); submit(); }}>
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={labelsFor(form.weekdays)} />
        <MutationError error={stale ? m.error : null} onReload={() => { m.reset(); void qc.invalidateQueries({ queryKey: ['admin', 'calendars'] }); onClose(); }} />
        <div className="lf-grid-2">
          <TextField id={errors.id('code')} label="Código" required disabled={mode.kind !== 'new'} maxLength={40} className="lf-input--mono" value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value })} error={errors.error('code')} />
          <TextField id={errors.id('name')} label="Nome" required maxLength={200} value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} error={errors.error('name')} />
        </div>
        <fieldset className="lf-form-section">
          <legend>Janelas de funcionamento</legend>
          <p className="lf-hint">Dia sem janela é fechado. Use 24:00 para encerrar à meia-noite; períodos após a meia-noite vão no dia seguinte.</p>
          <div className="lf-day-windows">
            {form.weekdays.map((d, i) => (
              <section key={d.weekday} className="lf-day-row" aria-label={WEEKDAY_NAMES[d.weekday - 1]}>
                <div className="lf-row-between">
                  <strong>{WEEKDAY_NAMES[d.weekday - 1]}</strong>
                  {d.windows.length === 0 ? <span className="lf-hint">Fechado</span> : null}
                </div>
                {errors.error(`weekdays.${i}.windows`) ? <p className="lf-field-error">{errors.error(`weekdays.${i}.windows`)}</p> : null}
                {d.windows.map((w, j) => (
                  <div key={j} className="lf-window-row">
                    <TextField id={errors.id(`weekdays.${i}.windows.${j}.opensAt`)} label={`Abertura ${j + 1}`} required inputMode="numeric" placeholder="08:00" maxLength={5} value={w.opensAt} onChange={(e) => setWindow(i, j, 'opensAt', e.target.value)} error={errors.error(`weekdays.${i}.windows.${j}.opensAt`)} />
                    <TextField id={errors.id(`weekdays.${i}.windows.${j}.closesAt`)} label={`Fechamento ${j + 1}`} required inputMode="numeric" placeholder="18:00" maxLength={5} value={w.closesAt} onChange={(e) => setWindow(i, j, 'closesAt', e.target.value)} error={errors.error(`weekdays.${i}.windows.${j}.closesAt`)} />
                    <Button size="sm" variant="ghost" onClick={() => removeWindow(i, j)}>
                      Remover<span className="lf-visually-hidden"> janela {j + 1} de {WEEKDAY_NAMES[d.weekday - 1]}</span>
                    </Button>
                  </div>
                ))}
                {d.windows.length < 6 ? (
                  <Button size="sm" variant="secondary" onClick={() => addWindow(i)}>
                    Adicionar janela<span className="lf-visually-hidden"> em {WEEKDAY_NAMES[d.weekday - 1]}</span>
                  </Button>
                ) : null}
              </section>
            ))}
          </div>
        </fieldset>
        <fieldset className="lf-form-section" id={errors.id('holidays')} tabIndex={-1}>
          <legend>Feriados</legend>
          <div className="lf-window-row">
            <TextField label="Data do feriado" type="date" value={holiday} onChange={(e) => setHoliday(e.target.value)} />
            <Button variant="secondary" onClick={addHoliday} disabled={!holiday}>
              Adicionar feriado
            </Button>
          </div>
          {errors.error('holidays') ? <p className="lf-field-error">{errors.error('holidays')}</p> : null}
          {form.holidays.length === 0 ? (
            <p className="lf-hint">Nenhum feriado cadastrado.</p>
          ) : (
            <ul className="lf-chips" aria-label="Feriados cadastrados">
              {form.holidays.map((h) => (
                <li key={h}>
                  {formatDate(`${h}T12:00:00Z`)}
                  <Button size="sm" variant="ghost" onClick={() => setForm({ ...form, holidays: form.holidays.filter((x) => x !== h) })}>
                    <span aria-hidden="true">×</span>
                    <span className="lf-visually-hidden">Remover feriado {formatDate(`${h}T12:00:00Z`)}</span>
                  </Button>
                </li>
              ))}
            </ul>
          )}
        </fieldset>
        <CalendarPreview value={form} />
        <fieldset className="lf-form-section">
          <legend>Publicação</legend>
          <div className="lf-grid-2">
            <TextField id={errors.id('effectiveAt')} label="Vigência a partir de" required type="datetime-local" hint="Horário do seu navegador." value={effective} onChange={(e) => setEffective(e.target.value)} error={errors.error('effectiveAt')} />
          </div>
          <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} value={form.reason} onChange={(e) => setForm({ ...form, reason: e.target.value })} error={errors.error('reason')} />
        </fieldset>
        <button type="submit" hidden />
      </form>
    </Dialog>
  );
}

/** TL-25-02 · Calendários operacionais (`/admin/configuracoes/calendarios`). */
export function CalendarsPage() {
  const perms = usePermissions();
  const canManage = perms.has('configuracoes.manage-calendar');
  const list = useListParams([], { sort: 'code' });
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const [mode, setMode] = useState<Mode>();
  const branches = useBranches();
  const query = useQuery({
    queryKey: ['admin', 'calendars', list.page, list.pageSize, list.sort, list.q],
    queryFn: ({ signal }) => calendarsApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, q: list.q }, signal),
    placeholderData: keepPreviousData,
  });
  const latest = new Map<string, number>();
  for (const c of query.data?.items ?? []) latest.set(c.code, Math.max(latest.get(c.code) ?? 0, c.revision));
  const columns: Column<CalendarRecord>[] = [
    { key: 'code', header: 'Código', sortKey: 'code', render: (c) => <code>{c.code}</code> },
    { key: 'name', header: 'Nome', sortKey: 'name', wrap: true, render: (c) => c.name },
    { key: 'rev', header: 'Versão', align: 'right', render: (c) => c.revision },
    { key: 'branches', header: 'Filiais', wrap: true, muted: true, render: (c) => c.branchIds.map((b) => branchLabel(branches.data, b)).join(', ') || '—' },
    { key: 'effective', header: 'Vigência', sortKey: 'effectiveAt', render: (c) => formatDateTime(c.effectiveAt) },
    { key: 'status', header: 'Situação', render: (c) => <StatusBadge {...versionStatus[c.status]} /> },
    {
      key: 'actions',
      header: 'Ações',
      hideHeader: true,
      actions: true,
      render: (c) =>
        canManage ? (
          <span className="lf-row-actions">
            {c.status === 'scheduled' && latest.get(c.code) === c.revision ? (
              <Button size="sm" variant="ghost" onClick={() => setMode({ kind: 'adjust', target: c })}>
                Ajustar<span className="lf-visually-hidden"> versão {c.revision} de {c.code}</span>
              </Button>
            ) : null}
            {c.status === 'current' || c.status === 'scheduled' ? (
              <Button size="sm" variant="ghost" onClick={() => setMode({ kind: 'version', from: c })}>
                Nova versão<span className="lf-visually-hidden"> de {c.code}</span>
              </Button>
            ) : null}
          </span>
        ) : null,
    },
  ];
  const newButton = canManage ? (
    <Button variant="primary" onClick={() => setMode({ kind: 'new' })}>
      Novo calendário
    </Button>
  ) : null;
  return (
    <div className="lf-page lf-cadastros">
      <PageHeader title="Calendários" crumbs={[{ label: 'Configurações', to: '/admin/configuracoes' }, { label: 'Calendários' }]} count={query.data?.total} actions={newButton} />
      <ConfigTabs />
      <ListBody
        query={query}
        search={<FilterSearch placeholder="Código ou nome" value={search} onChange={setSearch} />}
        table={{ caption: 'Versões de calendários', columns, rowKey: (c) => c.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum calendário cadastrado."
        emptyAction={newButton}
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      {mode && canManage ? <CalendarEditor mode={mode} onClose={() => setMode(undefined)} /> : null}
    </div>
  );
}
