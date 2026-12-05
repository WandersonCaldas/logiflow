import { useState } from 'react';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { servicesApi, slaPoliciesApi } from '../../../api/cadastros';
import type { ServiceInput, ServiceKind, ServiceView } from '../../../api/cadastros-types';
import { isApiError, isStale, pointerToPath } from '../../../api/problem';
import { usePermissions } from '../../../auth/session';
import { Button } from '../../../components/Button';
import type { Column } from '../../../components/DataTable';
import { DataTable } from '../../../components/DataTable';
import { Dialog } from '../../../components/Dialog';
import { Alert, ErrorState, LoadingState, StatusBadge } from '../../../components/feedback';
import { Checkbox, ErrorSummary, SelectField, TextField } from '../../../components/form';
import { FilterSearch, FilterSelect, ListBody, PageHeader } from '../../../components/Page';
import { useToast } from '../../../components/toast';
import { formatDateTime } from '../../../lib/format';
import { useDebouncedSearch, useListParams } from '../../../lib/listParams';
import { useFormErrors } from '../../../lib/useFormErrors';
import { uuidv4 } from '../../../lib/uuid';
import { MutationError } from '../../shared/common';
import { boolFilter, decimalInput, fromLocalInput, isPositiveDecimal, proofKindLabels, serviceKinds, toLocalInput, versionStatus } from './shared';

type Tab = 'eligibility' | 'limits' | 'deadlines' | 'proofs';
const TABS: { id: Tab; label: string; fields: string[] }[] = [
  { id: 'eligibility', label: 'Elegibilidade', fields: ['code', 'name', 'kind', 'active'] },
  { id: 'limits', label: 'Restrições', fields: ['maxVolumeKg', 'maxShipmentKg', 'maxCubicM', 'maxVolumes', 'contactRequired'] },
  { id: 'deadlines', label: 'Prazos', fields: ['slaPolicyId', 'maxAttempts', 'effectiveAt'] },
  { id: 'proofs', label: 'Evidências', fields: ['proofKinds'] },
];
const FIELDS = TABS.flatMap((t) => t.fields);
const LABELS: Record<string, string> = {
  code: 'Código',
  name: 'Nome',
  kind: 'Tipo',
  active: 'Ativo',
  maxVolumeKg: 'Peso máximo por volume',
  maxShipmentKg: 'Peso máximo da remessa',
  maxCubicM: 'Cubagem máxima',
  maxVolumes: 'Quantidade máxima de volumes',
  contactRequired: 'Contato obrigatório',
  slaPolicyId: 'Política de SLA',
  maxAttempts: 'Tentativas máximas',
  effectiveAt: 'Vigência',
  proofKinds: 'Evidências',
};

/** Regras locais da versão de serviço (RN-06-02/03). `now` permite testes determinísticos. */
export function validateService(form: ServiceInput, now = Date.now()): Record<string, string> {
  const e: Record<string, string> = {};
  if (!form.code.trim()) e.code = 'Informe o código.';
  if (!form.name.trim()) e.name = 'Informe o nome.';
  if (!isPositiveDecimal(form.maxVolumeKg, 3)) e.maxVolumeKg = 'Informe um peso maior que zero, com até 3 casas decimais.';
  if (!isPositiveDecimal(form.maxShipmentKg, 3)) e.maxShipmentKg = 'Informe um peso maior que zero, com até 3 casas decimais.';
  else if (!e.maxVolumeKg && Number(form.maxShipmentKg) < Number(form.maxVolumeKg)) e.maxShipmentKg = 'O peso da remessa não pode ser menor que o peso por volume.';
  if (!isPositiveDecimal(form.maxCubicM, 6)) e.maxCubicM = 'Informe uma cubagem maior que zero, com até 6 casas decimais.';
  if (!Number.isInteger(form.maxVolumes) || form.maxVolumes < 1) e.maxVolumes = 'Informe um número inteiro maior que zero.';
  if (!Number.isInteger(form.maxAttempts) || form.maxAttempts < 1) e.maxAttempts = 'Informe um número inteiro maior que zero.';
  if (!form.slaPolicyId) e.slaPolicyId = 'Escolha a política de SLA.';
  if (!form.effectiveAt) e.effectiveAt = 'Informe a data de vigência.';
  else if (new Date(form.effectiveAt).getTime() < now) e.effectiveAt = 'A vigência não pode estar no passado.';
  if (form.proofKinds.length === 0) e.proofKinds = 'Escolha ao menos um tipo de evidência.';
  return e;
}

function toInput(s: ServiceView): ServiceInput {
  return {
    code: s.code,
    name: s.name,
    kind: s.kind,
    maxVolumeKg: s.maxVolumeKg,
    maxShipmentKg: s.maxShipmentKg,
    maxCubicM: s.maxCubicM,
    maxVolumes: s.maxVolumes,
    contactRequired: s.contactRequired,
    proofKinds: s.proofKinds,
    maxAttempts: s.maxAttempts,
    slaPolicyId: s.slaPolicyId,
    effectiveAt: s.effectiveAt,
    active: s.active,
  };
}

/** Modo do editor: nova versão (UUID novo + If-None-Match) ou ajuste da versão prevista (If-Match). */
export type ServiceEditMode = { kind: 'new' } | { kind: 'version'; from: ServiceView } | { kind: 'adjust'; target: ServiceView };

export function ServiceEditor({ mode, onClose }: { mode: ServiceEditMode; onClose: () => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  const [id] = useState(() => (mode.kind === 'adjust' ? mode.target.id : uuidv4()));
  const [tab, setTab] = useState<Tab>('eligibility');
  const [form, setForm] = useState<ServiceInput>(() => {
    if (mode.kind === 'adjust') return toInput(mode.target);
    if (mode.kind === 'version') return { ...toInput(mode.from), effectiveAt: '' };
    return { code: '', name: '', kind: 'delivery', maxVolumeKg: '', maxShipmentKg: '', maxCubicM: '', maxVolumes: 1, contactRequired: false, proofKinds: ['signature'], maxAttempts: 3, slaPolicyId: '', effectiveAt: '', active: true };
  });
  const [effectiveLocal, setEffectiveLocal] = useState(() => (mode.kind === 'adjust' ? toLocalInput(mode.target.effectiveAt) : ''));
  const errors = useFormErrors('servico', FIELDS);
  const policies = useQuery({
    queryKey: ['admin', 'sla-policies', 'options'],
    queryFn: ({ signal }) => slaPoliciesApi.list({ pageSize: 100, sort: 'code' }, signal),
    select: (p) => p.items.filter((x) => x.status !== 'superseded' || x.id === form.slaPolicyId),
    staleTime: 60_000,
  });
  const body = (): ServiceInput => ({ ...form, code: form.code.trim(), name: form.name.trim(), effectiveAt: fromLocalInput(effectiveLocal) });
  const m = useMutation({
    mutationFn: () => servicesApi.save(id, mode.kind === 'adjust' ? mode.target.version : undefined, body()),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ['admin', 'services'] });
      toast.success(mode.kind === 'adjust' ? 'Versão prevista ajustada.' : 'Nova versão publicada.');
      onClose();
    },
    onError: (e) => {
      if (isStale(e)) return errors.clear();
      errors.fromError(e);
      const paths = isApiError(e) ? e.errors.map((x) => pointerToPath(x.field)) : [];
      const first = TABS.find((t) => t.fields.some((f) => paths.includes(f)));
      if (first) setTab(first.id);
    },
  });
  const submit = () => {
    const e = validateService(body());
    if (errors.setLocal(e)) m.mutate();
    else {
      const first = TABS.find((t) => t.fields.some((f) => f in e));
      if (first) setTab(first.id);
    }
  };
  const tabHasError = (t: (typeof TABS)[number]) => t.fields.some((f) => errors.fields[f]);
  const title = mode.kind === 'new' ? 'Novo serviço' : mode.kind === 'version' ? `Nova versão de ${mode.from.code}` : `Ajustar versão prevista de ${mode.target.code}`;
  const set = <K extends keyof ServiceInput>(k: K, v: ServiceInput[K]) => setForm({ ...form, [k]: v });
  return (
    <Dialog
      open
      onClose={onClose}
      variant="wide"
      title={title}
      description={mode.kind === 'adjust' ? `Revisão ${mode.target.revision}, ainda não vigente.` : 'A nova versão vale a partir da vigência; versões vigentes e anteriores não mudam.'}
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
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={LABELS} />
        <MutationError error={isStale(m.error) ? m.error : null} onReload={() => { m.reset(); void qc.invalidateQueries({ queryKey: ['admin', 'services'] }); onClose(); }} />
        <div className="lf-subtabs" role="tablist" aria-label="Seções do serviço">
          {TABS.map((t) => (
            <button key={t.id} type="button" role="tab" id={`servico-tab-${t.id}`} aria-controls={`servico-panel-${t.id}`} aria-selected={tab === t.id} onClick={() => setTab(t.id)}>
              {t.label}
              {tabHasError(t) ? <span className="lf-visually-hidden"> (com erros)</span> : null}
              {tabHasError(t) ? <span aria-hidden="true"> •</span> : null}
            </button>
          ))}
        </div>
        <div role="tabpanel" id={`servico-panel-${tab}`} aria-labelledby={`servico-tab-${tab}`} className="lf-stack">
          {tab === 'eligibility' ? (
            <>
              <div className="lf-grid-2">
                <TextField id={errors.id('code')} label="Código" required disabled={mode.kind !== 'new'} maxLength={40} className="lf-input--mono" value={form.code} onChange={(e) => set('code', e.target.value)} error={errors.error('code')} />
                <TextField id={errors.id('name')} label="Nome" required maxLength={200} value={form.name} onChange={(e) => set('name', e.target.value)} error={errors.error('name')} />
                <SelectField id={errors.id('kind')} label="Tipo" required value={form.kind} onChange={(e) => set('kind', e.target.value as ServiceKind)} options={Object.entries(serviceKinds).map(([value, label]) => ({ value, label }))} error={errors.error('kind')} />
              </div>
              <Checkbox label="Serviço ativo nesta versão" hint="Para descontinuar, publique uma versão inativa; pedidos existentes mantêm a versão aplicada." checked={form.active} onChange={(e) => set('active', e.target.checked)} />
            </>
          ) : null}
          {tab === 'limits' ? (
            <>
              <div className="lf-grid-2">
                <TextField id={errors.id('maxVolumeKg')} label="Peso máximo por volume (kg)" required inputMode="decimal" value={form.maxVolumeKg} onChange={(e) => set('maxVolumeKg', decimalInput(e.target.value))} error={errors.error('maxVolumeKg')} />
                <TextField id={errors.id('maxShipmentKg')} label="Peso máximo da remessa (kg)" required inputMode="decimal" value={form.maxShipmentKg} onChange={(e) => set('maxShipmentKg', decimalInput(e.target.value))} error={errors.error('maxShipmentKg')} />
                <TextField id={errors.id('maxCubicM')} label="Cubagem máxima por volume (m³)" required inputMode="decimal" value={form.maxCubicM} onChange={(e) => set('maxCubicM', decimalInput(e.target.value))} error={errors.error('maxCubicM')} />
                <TextField id={errors.id('maxVolumes')} label="Quantidade máxima de volumes" required type="number" min={1} step={1} value={String(form.maxVolumes)} onChange={(e) => set('maxVolumes', Number(e.target.value))} error={errors.error('maxVolumes')} />
              </div>
              <Checkbox label="Contato do destinatário obrigatório" checked={form.contactRequired} onChange={(e) => set('contactRequired', e.target.checked)} />
            </>
          ) : null}
          {tab === 'deadlines' ? (
            <div className="lf-grid-2">
              <SelectField
                id={errors.id('slaPolicyId')}
                label="Política de SLA"
                required
                value={form.slaPolicyId}
                onChange={(e) => set('slaPolicyId', e.target.value)}
                placeholder={policies.isPending ? 'Carregando…' : 'Selecione'}
                options={(policies.data ?? []).map((p) => ({ value: p.id, label: `${p.code} · rev. ${p.revision} (${versionStatus[p.status].label.toLowerCase()})` }))}
                error={errors.error('slaPolicyId')}
              />
              <TextField id={errors.id('maxAttempts')} label="Tentativas máximas" required type="number" min={1} step={1} value={String(form.maxAttempts)} onChange={(e) => set('maxAttempts', Number(e.target.value))} error={errors.error('maxAttempts')} />
              <TextField id={errors.id('effectiveAt')} label="Vigência a partir de" required type="datetime-local" hint="Horário do seu navegador. Não pode estar no passado." value={effectiveLocal} onChange={(e) => setEffectiveLocal(e.target.value)} error={errors.error('effectiveAt')} />
            </div>
          ) : null}
          {tab === 'proofs' ? (
            <fieldset className="lf-fieldset" id={errors.id('proofKinds')} tabIndex={-1} aria-describedby={errors.error('proofKinds') ? `${errors.id('proofKinds')}-error` : undefined}>
              <legend>
                Evidências aceitas na conclusão<span className="lf-required"> (obrigatório)</span>
              </legend>
              <div className="lf-check-grid">
                {Object.entries(proofKindLabels).map(([k, label]) => (
                  <Checkbox key={k} label={label} checked={form.proofKinds.includes(k)} onChange={(e) => set('proofKinds', e.target.checked ? [...form.proofKinds, k] : form.proofKinds.filter((x) => x !== k))} />
                ))}
              </div>
              {errors.error('proofKinds') ? (
                <span className="lf-field-error" id={`${errors.id('proofKinds')}-error`}>
                  {errors.error('proofKinds')}
                </span>
              ) : null}
            </fieldset>
          ) : null}
        </div>
        <button type="submit" hidden />
      </form>
    </Dialog>
  );
}

function HistoryDialog({ code, onClose }: { code: string; onClose: () => void }) {
  const q = useQuery({
    queryKey: ['admin', 'services', 'history', code],
    queryFn: ({ signal }) => servicesApi.list({ q: code.length >= 2 ? code : undefined, pageSize: 100, sort: '-effectiveAt' }, signal),
    select: (p) => p.items.filter((s) => s.code === code).sort((a, b) => b.revision - a.revision),
  });
  const columns: Column<ServiceView>[] = [
    { key: 'rev', header: 'Revisão', render: (s) => s.revision },
    { key: 'name', header: 'Nome', wrap: true, render: (s) => s.name },
    { key: 'effective', header: 'Vigência', render: (s) => formatDateTime(s.effectiveAt) },
    { key: 'limits', header: 'Restrições', wrap: true, muted: true, render: (s) => `${s.maxVolumeKg} kg/vol · ${s.maxShipmentKg} kg · ${s.maxVolumes} vol.` },
    { key: 'active', header: 'Ativo', render: (s) => (s.active ? 'Sim' : 'Não') },
    { key: 'status', header: 'Situação', render: (s) => <StatusBadge {...versionStatus[s.status]} /> },
  ];
  return (
    <Dialog
      open
      onClose={onClose}
      variant="wide"
      title={`Versões de ${code}`}
      footer={
        <Button variant="secondary" onClick={onClose}>
          Fechar
        </Button>
      }
    >
      {q.isPending ? <LoadingState rows={3} /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : <DataTable caption={`Versões de ${code}`} columns={columns} rows={q.data ?? []} rowKey={(s) => s.id} />}
    </Dialog>
  );
}

/** TL-06-02 · Serviços versionados (`/admin/cadastros/servicos`). */
export function ServicesPage() {
  const perms = usePermissions();
  const canManage = perms.has('servicos.manage');
  const list = useListParams(['kind', 'active'], { sort: 'code' });
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const [mode, setMode] = useState<ServiceEditMode>();
  const [history, setHistory] = useState<string>();
  const query = useQuery({
    queryKey: ['admin', 'services', list.page, list.pageSize, list.sort, list.q, list.filters],
    queryFn: ({ signal }) =>
      servicesApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, q: list.q, kind: list.filters.kind, active: boolFilter(list.filters.active) }, signal),
    placeholderData: keepPreviousData,
  });
  const latestRevision = new Map<string, number>();
  for (const s of query.data?.items ?? []) latestRevision.set(s.code, Math.max(latestRevision.get(s.code) ?? 0, s.revision));
  const columns: Column<ServiceView>[] = [
    { key: 'code', header: 'Código', sortKey: 'code', render: (s) => <code>{s.code}</code> },
    { key: 'name', header: 'Nome', sortKey: 'name', wrap: true, render: (s) => s.name },
    { key: 'kind', header: 'Tipo', render: (s) => serviceKinds[s.kind] ?? s.kind },
    { key: 'rev', header: 'Revisão', align: 'right', render: (s) => s.revision },
    { key: 'effective', header: 'Vigência', sortKey: 'effectiveAt', render: (s) => formatDateTime(s.effectiveAt) },
    { key: 'status', header: 'Situação', render: (s) => <StatusBadge {...(s.status === 'current' && !s.active ? { label: 'Vigente (inativo)', tone: 'warning' as const } : versionStatus[s.status])} /> },
    {
      key: 'actions',
      header: 'Ações',
      hideHeader: true,
      actions: true,
      render: (s) => (
        <span className="lf-row-actions">
          <Button size="sm" variant="ghost" onClick={() => setHistory(s.code)}>
            Versões<span className="lf-visually-hidden"> de {s.code}</span>
          </Button>
          {canManage && s.status === 'scheduled' && latestRevision.get(s.code) === s.revision ? (
            <Button size="sm" variant="ghost" onClick={() => setMode({ kind: 'adjust', target: s })}>
              Ajustar<span className="lf-visually-hidden"> revisão {s.revision} de {s.code}</span>
            </Button>
          ) : null}
          {canManage && (s.status === 'current' || s.status === 'scheduled') ? (
            <Button size="sm" variant="ghost" onClick={() => setMode({ kind: 'version', from: s })}>
              Nova versão<span className="lf-visually-hidden"> de {s.code} a partir da revisão {s.revision}</span>
            </Button>
          ) : null}
        </span>
      ),
    },
  ];
  const newButton = canManage ? (
    <Button variant="primary" onClick={() => setMode({ kind: 'new' })}>
      Novo serviço
    </Button>
  ) : null;
  return (
    <div className="lf-page lf-cadastros">
      <PageHeader
        title="Serviços"
        crumbs={[{ label: 'Cadastros' }, { label: 'Serviços' }]}
        count={query.data?.total}
        description="Cada alteração publica uma nova versão com vigência; pedidos guardam a versão aplicada."
        actions={newButton}
      />
      {!perms.has('indicadores.read-policy') && canManage ? <Alert tone="info">Sem acesso às políticas de SLA: a escolha de política pode ficar indisponível no editor.</Alert> : null}
      <ListBody
        query={query}
        search={<FilterSearch placeholder="Código ou nome" value={search} onChange={setSearch} />}
        filters={
          <>
            <FilterSelect label="Tipo" value={list.filters.kind ?? ''} onChange={(e) => list.update({ kind: e.target.value })} placeholder="Todos" options={Object.entries(serviceKinds).map(([value, label]) => ({ value, label }))} />
            <FilterSelect label="Estado" value={list.filters.active ?? ''} onChange={(e) => list.update({ active: e.target.value })} placeholder="Todos" options={[{ value: 'true', label: 'Ativos' }, { value: 'false', label: 'Inativos' }]} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Versões de serviços', columns, rowKey: (s) => s.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum serviço cadastrado."
        emptyAction={newButton}
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      {mode && canManage ? <ServiceEditor mode={mode} onClose={() => setMode(undefined)} /> : null}
      {history ? <HistoryDialog code={history} onClose={() => setHistory(undefined)} /> : null}
    </div>
  );
}
