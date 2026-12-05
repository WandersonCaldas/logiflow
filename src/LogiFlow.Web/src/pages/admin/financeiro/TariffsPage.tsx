import { useState } from 'react';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { tariffsApi, type TariffInput, type TariffView } from '../../../api/tarifas';
import { isApiError, isStale, pointerToPath } from '../../../api/problem';
import type { Id } from '../../../api/types';
import { usePermissions } from '../../../auth/session';
import { Button } from '../../../components/Button';
import { DataTable, type Column } from '../../../components/DataTable';
import { ConfirmDialog, Dialog } from '../../../components/Dialog';
import { Alert, StatusBadge } from '../../../components/feedback';
import { ErrorSummary, SelectField, TextField } from '../../../components/form';
import { FilterSearch, FilterSelect, ListBody, PageHeader } from '../../../components/Page';
import { useToast } from '../../../components/toast';
import { formatDateTime } from '../../../lib/format';
import { useDebouncedSearch, useListParams } from '../../../lib/listParams';
import { useFormErrors } from '../../../lib/useFormErrors';
import { uuidv4 } from '../../../lib/uuid';
import { MutationError } from '../../shared/common';
import { branchLabel, decimalInput, fromLocalInput, toLocalInput, useBranches } from '../cadastros/shared';
import { type BandRow, emptyBand, formatDecimal, formatMoney, fromBands, signedDecimalInput, situationLabels, toBands, useTariffOptions, validateTariff } from './shared';

type Tab = 'general' | 'bands' | 'extras';
const GENERAL = ['name', 'serviceId', 'branchId', 'clientId', 'areaId', 'from', 'until', 'volumetricFactor'];
const LABELS: Record<string, string> = {
  name: 'Nome',
  serviceId: 'Serviço',
  branchId: 'Filial',
  clientId: 'Cliente',
  areaId: 'Área',
  from: 'Início da vigência',
  until: 'Fim da vigência',
  volumetricFactor: 'Fator volumétrico',
  bands: 'Faixas',
  extras: 'Extras',
};

function bandLabels(n: number): Record<string, string> {
  const l: Record<string, string> = {};
  for (let i = 0; i < n; i++) {
    l[`bands.${i}.toKg`] = `Faixa ${i + 1}: até (kg)`;
    l[`bands.${i}.base`] = `Faixa ${i + 1}: frete base`;
    l[`bands.${i}.minimum`] = `Faixa ${i + 1}: mínimo`;
    l[`bands.${i}.allowanceKg`] = `Faixa ${i + 1}: franquia`;
    l[`bands.${i}.ratePerKg`] = `Faixa ${i + 1}: valor por kg`;
  }
  return l;
}

function extraLabels(n: number): Record<string, string> {
  const l: Record<string, string> = {};
  for (let i = 0; i < n; i++) {
    l[`extras.${i}.code`] = `Extra ${i + 1}: código`;
    l[`extras.${i}.label`] = `Extra ${i + 1}: descrição`;
    l[`extras.${i}.amount`] = `Extra ${i + 1}: valor`;
  }
  return l;
}

const tabOf = (path: string): Tab => (path.startsWith('bands') ? 'bands' : path.startsWith('extras') ? 'extras' : 'general');

/** Modo do editor: rascunho novo, nova versão a partir de outra (UUID novo) ou edição do rascunho (If-Match). */
export type TariffEditMode = { kind: 'new' } | { kind: 'version'; from: TariffView } | { kind: 'edit'; target: TariffView };

function initialForm(mode: TariffEditMode): TariffInput {
  const src = mode.kind === 'version' ? mode.from : mode.kind === 'edit' ? mode.target : undefined;
  if (!src) return { name: '', serviceId: '', branchId: null, clientId: null, areaId: null, from: '', until: null, volumetricFactor: '300', bands: [], extras: [] };
  return {
    name: src.name,
    serviceId: src.serviceId,
    branchId: src.branchId,
    clientId: src.clientId,
    areaId: src.areaId,
    from: mode.kind === 'edit' ? src.from : '',
    until: mode.kind === 'edit' ? src.until : null,
    volumetricFactor: src.volumetricFactor,
    bands: src.bands,
    extras: src.extras,
  };
}

/** TL-07-01 · editor de rascunho com faixas contíguas e extras; publicação é uma etapa separada. */
export function TariffEditor({ mode, onClose, onSaved }: { mode: TariffEditMode; onClose: () => void; onSaved?: (t: TariffView) => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  const [id] = useState(() => (mode.kind === 'edit' ? mode.target.id : uuidv4()));
  const [tab, setTab] = useState<Tab>('general');
  const [form, setForm] = useState<TariffInput>(() => initialForm(mode));
  const [bands, setBands] = useState<BandRow[]>(() => (form.bands.length ? fromBands(form.bands) : [{ ...emptyBand }]));
  const [fromLocal, setFromLocal] = useState(() => (form.from ? toLocalInput(form.from) : ''));
  const [untilLocal, setUntilLocal] = useState(() => (form.until ? toLocalInput(form.until) : ''));
  const labels = { ...LABELS, ...bandLabels(bands.length), ...extraLabels(form.extras.length) };
  const errors = useFormErrors('tarifa', Object.keys(labels));
  const branches = useBranches();
  const { services, clients, areas, canReadAreas } = useTariffOptions(form.branchId ?? undefined);
  const set = <K extends keyof TariffInput>(k: K, v: TariffInput[K]) => setForm((f) => ({ ...f, [k]: v }));
  const body = (): TariffInput => ({
    ...form,
    name: form.name.trim(),
    from: fromLocal ? fromLocalInput(fromLocal) : '',
    until: untilLocal ? fromLocalInput(untilLocal) : null,
    bands: toBands(bands),
    extras: form.extras.map((x) => ({ code: x.code.trim().toUpperCase(), label: x.label.trim(), amount: x.amount.trim() })),
  });
  const m = useMutation({
    mutationFn: () => tariffsApi.save(id, mode.kind === 'edit' ? mode.target.version : undefined, body()),
    onSuccess: (t) => {
      void qc.invalidateQueries({ queryKey: ['admin', 'tariffs'] });
      toast.success(mode.kind === 'edit' ? 'Rascunho atualizado.' : 'Rascunho criado. Revise e publique para aplicar.');
      onSaved?.(t);
      onClose();
    },
    onError: (e) => {
      if (isStale(e)) return errors.clear();
      errors.fromError(e);
      const first = isApiError(e) ? e.errors.map((x) => pointerToPath(x.field)).find(Boolean) : undefined;
      if (first) setTab(tabOf(first));
    },
  });
  const submit = () => {
    const e = validateTariff(body());
    if (errors.setLocal(e)) m.mutate();
    else setTab(tabOf(Object.keys(e)[0] ?? ''));
  };
  const tabHasError = (t: Tab) => Object.keys(errors.fields).some((f) => tabOf(f) === t && (t !== 'general' || GENERAL.includes(f) || f === 'bands' || f === 'extras'));
  const setBand = (i: number, k: keyof BandRow, v: string) => setBands(bands.map((b, j) => (j === i ? { ...b, [k]: decimalInput(v) } : b)));
  const setExtra = (i: number, k: 'code' | 'label' | 'amount', v: string) =>
    set('extras', form.extras.map((x, j) => (j === i ? { ...x, [k]: k === 'amount' ? signedDecimalInput(v) : v } : x)));
  const title = mode.kind === 'new' ? 'Nova tabela de preço' : mode.kind === 'version' ? `Nova versão de ${mode.from.name}` : `Editar rascunho · ${mode.target.name}`;
  const tabs: { id: Tab; label: string }[] = [
    { id: 'general', label: 'Escopo e vigência' },
    { id: 'bands', label: 'Faixas de peso' },
    { id: 'extras', label: 'Extras' },
  ];
  return (
    <Dialog
      open
      onClose={onClose}
      variant="wide"
      title={title}
      description="O rascunho não é aplicado. Após revisar, publique a versão com o motivo da aprovação."
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={m.isPending}>
            Cancelar
          </Button>
          <Button variant="primary" onClick={submit} loading={m.isPending}>
            Salvar rascunho
          </Button>
        </>
      }
    >
      <form className="lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); submit(); }}>
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={labels} />
        <MutationError error={isStale(m.error) ? m.error : null} onReload={() => { m.reset(); void qc.invalidateQueries({ queryKey: ['admin', 'tariffs'] }); onClose(); }} />
        <div className="lf-subtabs" role="tablist" aria-label="Seções da tabela de preço">
          {tabs.map((t) => (
            <button key={t.id} type="button" role="tab" id={`tarifa-tab-${t.id}`} aria-controls={`tarifa-panel-${t.id}`} aria-selected={tab === t.id} onClick={() => setTab(t.id)}>
              {t.label}
              {tabHasError(t.id) ? <span className="lf-visually-hidden"> (com erros)</span> : null}
              {tabHasError(t.id) ? <span aria-hidden="true"> •</span> : null}
            </button>
          ))}
        </div>
        <div role="tabpanel" id={`tarifa-panel-${tab}`} aria-labelledby={`tarifa-tab-${tab}`} className="lf-stack">
          {tab === 'general' ? (
            <div className="lf-grid-2">
              <TextField id={errors.id('name')} label="Nome" required maxLength={200} value={form.name} onChange={(e) => set('name', e.target.value)} error={errors.error('name')} />
              <SelectField
                id={errors.id('serviceId')}
                label="Serviço"
                required
                value={form.serviceId}
                onChange={(e) => set('serviceId', e.target.value)}
                placeholder={services.isPending ? 'Carregando…' : 'Selecione'}
                options={(services.data ?? []).map((s) => ({ value: s.id, label: `${s.code} · ${s.name} (rev. ${s.revision})` }))}
                hint="A seleção no aceite usa o código estável do serviço."
                error={errors.error('serviceId')}
              />
              <SelectField
                id={errors.id('branchId')}
                label="Filial"
                value={form.branchId ?? ''}
                onChange={(e) => setForm((f) => ({ ...f, branchId: e.target.value || null, areaId: null }))}
                placeholder="Todas as filiais (geral)"
                options={(branches.data ?? []).filter((b) => b.active || b.id === form.branchId).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))}
                error={errors.error('branchId')}
              />
              <SelectField
                id={errors.id('clientId')}
                label="Cliente"
                value={form.clientId ?? ''}
                onChange={(e) => set('clientId', e.target.value || null)}
                placeholder="Todos os clientes (geral)"
                options={(clients.data ?? []).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))}
                error={errors.error('clientId')}
              />
              {canReadAreas ? (
                <SelectField
                  id={errors.id('areaId')}
                  label="Área"
                  value={form.areaId ?? ''}
                  onChange={(e) => set('areaId', e.target.value || null)}
                  disabled={!form.branchId}
                  placeholder={form.branchId ? 'Todas as áreas da filial' : 'Escolha a filial primeiro'}
                  options={(areas.data ?? []).map((a) => ({ value: a.id, label: `${a.municipality}/${a.uf} · ${a.firstCep}–${a.lastCep}` }))}
                  error={errors.error('areaId')}
                />
              ) : null}
              <TextField id={errors.id('volumetricFactor')} label="Fator volumétrico (kg/m³)" required inputMode="decimal" value={form.volumetricFactor} onChange={(e) => set('volumetricFactor', decimalInput(e.target.value))} hint="Peso cubado = m³ × fator." error={errors.error('volumetricFactor')} />
              <TextField id={errors.id('from')} label="Início da vigência" required type="datetime-local" value={fromLocal} onChange={(e) => setFromLocal(e.target.value)} hint="Horário do seu navegador. Na publicação, não pode estar no passado." error={errors.error('from')} />
              <TextField id={errors.id('until')} label="Fim da vigência" type="datetime-local" value={untilLocal} onChange={(e) => setUntilLocal(e.target.value)} hint="Vazio: sem fim previsto (encerrada pela próxima versão)." error={errors.error('until')} />
            </div>
          ) : null}
          {tab === 'bands' ? (
            <fieldset className="lf-fieldset" id={errors.id('bands')} tabIndex={-1}>
              <legend>Faixas de peso faturável (a primeira começa em 0 kg; a última fica aberta)</legend>
              <div className="lf-stack">
                {bands.map((b, i) => {
                  const start = i === 0 ? '0' : bands[i - 1]?.toKg || '?';
                  const last = i === bands.length - 1;
                  return (
                    <div key={i} className="lf-band-row" role="group" aria-label={`Faixa ${i + 1}: a partir de ${formatDecimal(start, 'kg')}`}>
                      <p className="lf-band-row__range">
                        Faixa {i + 1}: de {formatDecimal(start, 'kg')} {last ? 'em diante' : ''}
                      </p>
                      {last ? (
                        <p className="lf-hint lf-band-row__open">Sem limite superior</p>
                      ) : (
                        <TextField id={errors.id(`bands.${i}.toKg`)} label="Até (kg, exclusivo)" required inputMode="decimal" value={b.toKg} onChange={(e) => setBand(i, 'toKg', e.target.value)} error={errors.error(`bands.${i}.toKg`)} />
                      )}
                      <TextField id={errors.id(`bands.${i}.base`)} label="Frete base (R$)" required inputMode="decimal" value={b.base} onChange={(e) => setBand(i, 'base', e.target.value)} error={errors.error(`bands.${i}.base`)} />
                      <TextField id={errors.id(`bands.${i}.minimum`)} label="Mínimo (R$)" required inputMode="decimal" value={b.minimum} onChange={(e) => setBand(i, 'minimum', e.target.value)} error={errors.error(`bands.${i}.minimum`)} />
                      <TextField id={errors.id(`bands.${i}.allowanceKg`)} label="Franquia (kg)" required inputMode="decimal" value={b.allowanceKg} onChange={(e) => setBand(i, 'allowanceKg', e.target.value)} error={errors.error(`bands.${i}.allowanceKg`)} />
                      <TextField id={errors.id(`bands.${i}.ratePerKg`)} label="Valor por kg excedente (R$)" required inputMode="decimal" value={b.ratePerKg} onChange={(e) => setBand(i, 'ratePerKg', e.target.value)} error={errors.error(`bands.${i}.ratePerKg`)} />
                      {bands.length > 1 ? (
                        <Button size="sm" variant="ghost" onClick={() => setBands(bands.filter((_, j) => j !== i))}>
                          Remover<span className="lf-visually-hidden"> faixa {i + 1}</span>
                        </Button>
                      ) : null}
                    </div>
                  );
                })}
                {bands.length < 50 ? (
                  <div>
                    <Button size="sm" variant="secondary" onClick={() => setBands([...bands, { ...emptyBand }])}>
                      Adicionar faixa
                    </Button>
                  </div>
                ) : null}
                <p className="lf-hint">Frete da faixa = maior entre o mínimo e (base + kg acima da franquia × valor por kg). Valores arredondados ao centavo.</p>
              </div>
            </fieldset>
          ) : null}
          {tab === 'extras' ? (
            <fieldset className="lf-fieldset" id={errors.id('extras')} tabIndex={-1}>
              <legend>Extras fixos por encomenda (aplicados quando solicitados)</legend>
              <div className="lf-stack">
                {form.extras.length === 0 ? <p className="lf-hint">Nenhum extra nesta versão.</p> : null}
                {form.extras.map((x, i) => (
                  <div key={i} className="lf-extra-row" role="group" aria-label={`Extra ${i + 1}`}>
                    <TextField id={errors.id(`extras.${i}.code`)} label="Código" required maxLength={40} className="lf-input--mono" value={x.code} onChange={(e) => setExtra(i, 'code', e.target.value)} error={errors.error(`extras.${i}.code`)} />
                    <TextField id={errors.id(`extras.${i}.label`)} label="Descrição" required maxLength={200} value={x.label} onChange={(e) => setExtra(i, 'label', e.target.value)} error={errors.error(`extras.${i}.label`)} />
                    <TextField id={errors.id(`extras.${i}.amount`)} label="Valor (R$)" required inputMode="decimal" value={x.amount} onChange={(e) => setExtra(i, 'amount', e.target.value)} hint="Negativo para desconto." error={errors.error(`extras.${i}.amount`)} />
                    <Button size="sm" variant="ghost" onClick={() => set('extras', form.extras.filter((_, j) => j !== i))}>
                      Remover<span className="lf-visually-hidden"> extra {i + 1}</span>
                    </Button>
                  </div>
                ))}
                {form.extras.length < 30 ? (
                  <div>
                    <Button size="sm" variant="secondary" onClick={() => set('extras', [...form.extras, { code: '', label: '', amount: '' }])}>
                      Adicionar extra
                    </Button>
                  </div>
                ) : null}
              </div>
            </fieldset>
          ) : null}
        </div>
        <button type="submit" hidden />
      </form>
    </Dialog>
  );
}

function scopeText(t: TariffView, branches: Parameters<typeof branchLabel>[0], clientName: (id: Id | null) => string): string {
  const parts = [t.clientId ? clientName(t.clientId) : 'Todos os clientes', t.branchId ? branchLabel(branches, t.branchId) : 'Todas as filiais'];
  if (t.areaId) parts.push('área específica');
  return parts.join(' · ');
}

const period = (t: TariffView) => `${formatDateTime(t.from)} – ${t.until ? formatDateTime(t.until) : 'sem fim'}`;

/** Leitura de uma versão: escopo, vigência, faixas e extras. */
function TariffDetails({ tariff, scope, onClose }: { tariff: TariffView; scope: string; onClose: () => void }) {
  const bandCols: Column<TariffView['bands'][number]>[] = [
    { key: 'range', header: 'Faixa (kg)', render: (b) => `${formatDecimal(b.fromKg)} – ${b.toKg ? formatDecimal(b.toKg) : 'em diante'}` },
    { key: 'base', header: 'Base', align: 'right', render: (b) => formatMoney(b.base) },
    { key: 'min', header: 'Mínimo', align: 'right', render: (b) => formatMoney(b.minimum) },
    { key: 'allow', header: 'Franquia', align: 'right', render: (b) => formatDecimal(b.allowanceKg, 'kg') },
    { key: 'rate', header: 'Por kg', align: 'right', render: (b) => formatMoney(b.ratePerKg) },
  ];
  const extraCols: Column<TariffView['extras'][number]>[] = [
    { key: 'code', header: 'Código', render: (x) => <code>{x.code}</code> },
    { key: 'label', header: 'Descrição', wrap: true, render: (x) => x.label },
    { key: 'amount', header: 'Valor', align: 'right', render: (x) => formatMoney(x.amount) },
  ];
  return (
    <Dialog
      open
      onClose={onClose}
      variant="wide"
      title={`${tariff.name} · versão ${tariff.revision}`}
      description={`${tariff.serviceCode} · ${scope}`}
      footer={
        <Button variant="secondary" onClick={onClose}>
          Fechar
        </Button>
      }
    >
      <div className="lf-stack">
        <dl className="lf-dl">
          <dt>Situação</dt>
          <dd>
            <StatusBadge {...situationLabels[tariff.situation]} />
          </dd>
          <dt>Vigência</dt>
          <dd>{period(tariff)}</dd>
          <dt>Fator volumétrico</dt>
          <dd>{formatDecimal(tariff.volumetricFactor, 'kg/m³')}</dd>
          {tariff.publishedAt ? (
            <>
              <dt>Publicação</dt>
              <dd>
                {formatDateTime(tariff.publishedAt)} · {tariff.publishReason}
              </dd>
            </>
          ) : null}
        </dl>
        <DataTable caption="Faixas de peso" columns={bandCols} rows={tariff.bands} rowKey={(b) => b.fromKg} />
        {tariff.extras.length ? <DataTable caption="Extras" columns={extraCols} rows={tariff.extras} rowKey={(x) => x.code} /> : <p className="lf-hint">Sem extras nesta versão.</p>}
      </div>
    </Dialog>
  );
}

/** TL-07-01 · Tabelas de preços (`/admin/financeiro/tarifas`). */
export function TariffsPage() {
  const perms = usePermissions();
  const qc = useQueryClient();
  const toast = useToast();
  const canEdit = perms.has('tarifas.edit');
  const canPublish = perms.has('tarifas.publish');
  const list = useListParams(['serviceId', 'clientId', 'branchId', 'status'], { sort: '-createdAt' });
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const [mode, setMode] = useState<TariffEditMode>();
  const [details, setDetails] = useState<TariffView>();
  const [publishing, setPublishing] = useState<TariffView>();
  const branches = useBranches();
  const { services, clients } = useTariffOptions();
  const query = useQuery({
    queryKey: ['admin', 'tariffs', list.page, list.pageSize, list.sort, list.q, list.filters],
    queryFn: ({ signal }) =>
      tariffsApi.list(
        {
          page: list.page,
          pageSize: list.pageSize,
          sort: list.sort,
          q: list.q,
          serviceId: list.filters.serviceId,
          clientId: list.filters.clientId,
          branchId: list.filters.branchId,
          status: list.filters.status as TariffView['situation'] | undefined,
        },
        signal,
      ),
    placeholderData: keepPreviousData,
  });
  const publish = useMutation({
    mutationFn: ({ t, reason }: { t: TariffView; reason: string }) => tariffsApi.publish(t.id, t.version, reason),
    onSuccess: (t) => {
      toast.success(t.situation === 'current' ? 'Versão publicada e vigente.' : 'Versão publicada; vigora a partir do início informado.');
      setPublishing(undefined);
      void qc.invalidateQueries({ queryKey: ['admin', 'tariffs'] });
    },
  });
  const clientName = (id: Id | null) => {
    if (!id) return 'Todos os clientes';
    const c = clients.data?.find((x) => x.id === id);
    return c ? `${c.code} · ${c.name}` : 'Cliente específico';
  };
  const columns: Column<TariffView>[] = [
    { key: 'service', header: 'Serviço', sortKey: 'serviceCode', render: (t) => <code>{t.serviceCode}</code> },
    { key: 'name', header: 'Nome', sortKey: 'name', wrap: true, render: (t) => t.name },
    { key: 'client', header: 'Cliente', wrap: true, render: (t) => clientName(t.clientId) },
    { key: 'branch', header: 'Filial', wrap: true, render: (t) => (t.branchId ? branchLabel(branches.data, t.branchId) : 'Todas') + (t.areaId ? ' · área' : '') },
    { key: 'revision', header: 'Versão', sortKey: 'revision', align: 'right', render: (t) => t.revision },
    { key: 'situation', header: 'Situação', render: (t) => <StatusBadge {...situationLabels[t.situation]} /> },
    { key: 'period', header: 'Vigência', sortKey: 'from', wrap: true, muted: true, render: period },
    {
      key: 'actions',
      header: 'Ações',
      hideHeader: true,
      actions: true,
      render: (t) => (
        <span className="lf-row-actions">
          <Button size="sm" variant="ghost" onClick={() => setDetails(t)}>
            Detalhes<span className="lf-visually-hidden"> de {t.name} versão {t.revision}</span>
          </Button>
          {canEdit && t.status === 'draft' ? (
            <Button size="sm" variant="ghost" onClick={() => setMode({ kind: 'edit', target: t })}>
              Editar<span className="lf-visually-hidden"> rascunho {t.name}</span>
            </Button>
          ) : null}
          {canPublish && t.status === 'draft' ? (
            <Button size="sm" variant="ghost" onClick={() => { publish.reset(); setPublishing(t); }}>
              Publicar<span className="lf-visually-hidden"> {t.name} versão {t.revision}</span>
            </Button>
          ) : null}
          {canEdit && t.status === 'published' ? (
            <Button size="sm" variant="ghost" onClick={() => setMode({ kind: 'version', from: t })}>
              Nova versão<span className="lf-visually-hidden"> de {t.name}</span>
            </Button>
          ) : null}
        </span>
      ),
    },
  ];
  const newButton = canEdit ? (
    <Button variant="primary" onClick={() => setMode({ kind: 'new' })}>
      Nova tabela
    </Button>
  ) : null;
  return (
    <div className="lf-page">
      <PageHeader
        title="Tabelas de preços"
        crumbs={[{ label: 'Financeiro' }, { label: 'Tarifas' }]}
        count={query.data?.total}
        description="Versões por serviço, cliente, filial e área. Vale a mais específica publicada na data do aceite; preços aceitos não mudam."
        actions={newButton}
      />
      <ListBody
        query={query}
        search={<FilterSearch placeholder="Nome ou código do serviço" value={search} onChange={setSearch} />}
        filters={
          <>
            <FilterSelect label="Serviço" value={list.filters.serviceId ?? ''} onChange={(e) => list.update({ serviceId: e.target.value })} placeholder="Todos" options={(services.data ?? []).map((s) => ({ value: s.id, label: s.code }))} />
            <FilterSelect label="Cliente" value={list.filters.clientId ?? ''} onChange={(e) => list.update({ clientId: e.target.value })} placeholder="Todos" options={(clients.data ?? []).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))} />
            <FilterSelect label="Filial" value={list.filters.branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={(branches.data ?? []).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} />
            <FilterSelect
              label="Situação"
              value={list.filters.status ?? ''}
              onChange={(e) => list.update({ status: e.target.value })}
              placeholder="Todas"
              options={[
                { value: 'draft', label: 'Rascunho' },
                { value: 'scheduled', label: 'Prevista' },
                { value: 'current', label: 'Vigente' },
                { value: 'expired', label: 'Expirada' },
              ]}
            />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Versões de tabelas de preço', columns, rowKey: (t) => t.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhuma tabela de preço cadastrada."
        emptyAction={newButton}
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      {mode && canEdit ? <TariffEditor mode={mode} onClose={() => setMode(undefined)} /> : null}
      {details ? <TariffDetails tariff={details} scope={scopeText(details, branches.data, clientName)} onClose={() => setDetails(undefined)} /> : null}
      <ConfirmDialog
        open={!!publishing}
        onCancel={() => setPublishing(undefined)}
        onConfirm={(reason) => publishing && publish.mutate({ t: publishing, reason })}
        title="Publicar versão da tabela"
        confirmLabel="Publicar"
        requireReason
        reasonLabel="Motivo da aprovação"
        busy={publish.isPending}
        error={publish.error ? <MutationError error={publish.error} /> : undefined}
      >
        {publishing ? (
          <div className="lf-stack-sm">
            <p>
              <strong>{publishing.name}</strong> · {publishing.serviceCode} · versão {publishing.revision}
            </p>
            <p>
              {scopeText(publishing, branches.data, clientName)}. Vigência {period(publishing)}.
            </p>
            <Alert tone="info">
              Publicada, a versão não pode ser alterada. Se houver versão anterior sem fim na mesma chave, ela será encerrada no início desta. Vigências sobrepostas são recusadas.
            </Alert>
          </div>
        ) : null}
      </ConfirmDialog>
    </div>
  );
}
