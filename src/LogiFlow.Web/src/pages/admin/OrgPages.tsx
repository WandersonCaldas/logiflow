import { useState } from 'react';
import { useSearchParams } from 'react-router';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { orgApi, type BranchInput, type DepotInput } from '../../api/endpoints';
import { isStale } from '../../api/problem';
import type { Address, BranchView, DepotView, Id } from '../../api/types';
import { usePermissions } from '../../auth/session';
import { Button, ButtonLink } from '../../components/Button';
import { Icon } from '../../components/Icon';
import type { Column } from '../../components/DataTable';
import { ConfirmDialog, Dialog } from '../../components/Dialog';
import { ErrorState, LoadingState, StatusBadge } from '../../components/feedback';
import { ErrorSummary, SelectField, TextField, type Option } from '../../components/form';
import { FilterSearch, FilterSelect, ListBody, PageHeader } from '../../components/Page';
import { useToast } from '../../components/toast';
import { digitsOnly, formatCep } from '../../lib/format';
import { activeLabel, BR_TIMEZONES, UFS } from '../../lib/labels';
import { useDebouncedSearch, useListParams } from '../../lib/listParams';
import { useFormErrors } from '../../lib/useFormErrors';
import { uuidv4 } from '../../lib/uuid';
import { MutationError } from '../shared/common';

// ---------- TL-03-01 · Minha empresa ----------
export function CompanyPage() {
  const perms = usePermissions();
  const q = useQuery({ queryKey: ['admin', 'tenant'], queryFn: orgApi.tenant });
  return (
    <div className="lf-page">
      <PageHeader title="Minha empresa" crumbs={[{ label: 'Administração' }, { label: 'Empresa' }]} description="Configuração operacional fica em Configurações." />
      <section className="lf-panel lf-record" aria-label="Dados da empresa">
        {q.isPending ? (
          <LoadingState />
        ) : q.isError ? (
          <ErrorState error={q.error} onRetry={() => void q.refetch()} />
        ) : (
          <>
            <div className="lf-record-head">
              <span className="lf-record-mark" aria-hidden="true">
                <Icon name="building" size={20} />
              </span>
              <div className="lf-record-title">
                <span className="lf-record-ref">
                  Referência <code>{q.data.slug}</code>
                </span>
                <h2>{q.data.displayName}</h2>
              </div>
              <StatusBadge {...(q.data.active ? { label: 'Ativa', tone: 'success' as const } : { label: 'Suspensa', tone: 'danger' as const })} />
              {perms.has('organizacao.read-branches') ? (
                <ButtonLink to="/admin/estrutura/filiais" variant="secondary" size="sm" className="lf-record-action">
                  Ver filiais
                </ButtonLink>
              ) : null}
            </div>
            <div className="lf-record-section">
              <h3 className="lf-record-section-title">
                <span className="lf-panel-icon" aria-hidden="true">
                  <Icon name="idCard" />
                </span>
                Identificação
              </h3>
              <dl className="lf-dl lf-dl--grid">
                <div>
                  <dt>Razão social</dt>
                  <dd>{q.data.legalName}</dd>
                </div>
                <div>
                  <dt>Nome de exibição</dt>
                  <dd>{q.data.displayName}</dd>
                </div>
                <div>
                  <dt>Identificador</dt>
                  <dd>
                    <code>{q.data.slug}</code>
                  </dd>
                </div>
              </dl>
            </div>
            <div className="lf-record-section">
              <h3 className="lf-record-section-title">
                <span className="lf-panel-icon lf-panel-icon--info" aria-hidden="true">
                  <Icon name="globe" />
                </span>
                Preferências
              </h3>
              <dl className="lf-dl lf-dl--grid">
                <div>
                  <dt>Idioma</dt>
                  <dd>Português (Brasil)</dd>
                </div>
              </dl>
            </div>
          </>
        )}
      </section>
    </div>
  );
}

// ---------- Endereço ----------
export const emptyAddress: Address = { cep: '', uf: '', municipality: '', street: '', number: '', district: '', complement: '' };
const ADDRESS_LABELS: Record<string, string> = {
  'address.cep': 'CEP',
  'address.uf': 'UF',
  'address.municipality': 'Município',
  'address.street': 'Logradouro',
  'address.number': 'Número',
  'address.complement': 'Complemento',
  'address.district': 'Bairro',
};

export function validateAddress(a: Address): Record<string, string> {
  const e: Record<string, string> = {};
  if (digitsOnly(a.cep).length !== 8) e['address.cep'] = 'Informe o CEP com 8 dígitos.';
  if (!a.uf) e['address.uf'] = 'Escolha a UF.';
  if (!a.municipality.trim()) e['address.municipality'] = 'Informe o município.';
  if (!a.street.trim()) e['address.street'] = 'Informe o logradouro.';
  if (!a.number.trim()) e['address.number'] = 'Informe o número ou S/N.';
  if (!a.district.trim()) e['address.district'] = 'Informe o bairro.';
  return e;
}

/** Normaliza o endereço para o contrato (CEP só dígitos, opcionais vazios omitidos). */
export function cleanAddress(a: Address): Address {
  const out: Address = {
    cep: digitsOnly(a.cep, 8),
    uf: a.uf,
    municipality: a.municipality.trim(),
    street: a.street.trim(),
    number: a.number.trim(),
    district: a.district.trim(),
  };
  if (a.complement?.trim()) out.complement = a.complement.trim();
  if (a.ibgeCode) out.ibgeCode = a.ibgeCode;
  if (a.lat && a.lng) {
    out.lat = a.lat;
    out.lng = a.lng;
  }
  return out;
}

function AddressFields({ value, onChange, errors }: { value: Address; onChange: (a: Address) => void; errors: ReturnType<typeof useFormErrors> }) {
  const set = (k: keyof Address) => (e: { target: { value: string } }) => onChange({ ...value, [k]: e.target.value });
  return (
    <fieldset className="lf-form-section">
      <legend>Endereço</legend>
      <div className="lf-grid-2">
        <TextField
          id={errors.id('address.cep')}
          label="CEP"
          required
          inputMode="numeric"
          autoComplete="postal-code"
          value={formatCep(value.cep)}
          onChange={(e) => onChange({ ...value, cep: digitsOnly(e.target.value, 8) })}
          error={errors.error('address.cep')}
        />
        <SelectField id={errors.id('address.uf')} label="UF" required value={value.uf} onChange={set('uf')} placeholder="Selecione" options={UFS.map((u) => ({ value: u, label: u }))} error={errors.error('address.uf')} />
        <TextField id={errors.id('address.municipality')} label="Município" required maxLength={200} value={value.municipality} onChange={set('municipality')} error={errors.error('address.municipality')} />
        <TextField id={errors.id('address.district')} label="Bairro" required maxLength={200} value={value.district} onChange={set('district')} error={errors.error('address.district')} />
        <TextField id={errors.id('address.street')} label="Logradouro" required maxLength={200} value={value.street} onChange={set('street')} error={errors.error('address.street')} />
        <TextField id={errors.id('address.number')} label="Número" required maxLength={20} value={value.number} onChange={set('number')} error={errors.error('address.number')} />
        <TextField id={errors.id('address.complement')} label="Complemento" maxLength={200} value={value.complement ?? ''} onChange={set('complement')} error={errors.error('address.complement')} />
      </div>
    </fieldset>
  );
}

function useEditParam(): [string | null, (id: string | null) => void] {
  const [sp, setSp] = useSearchParams();
  return [
    sp.get('editar'),
    (id) =>
      setSp((prev) => {
        const n = new URLSearchParams(prev);
        if (id) n.set('editar', id);
        else n.delete('editar');
        return n;
      }),
  ];
}

// ---------- TL-03-02 · Filiais ----------
const BRANCH_FIELDS = ['code', 'name', 'timezone', 'calendarId', 'reason', ...Object.keys(ADDRESS_LABELS)] as const;
const BRANCH_LABELS = { code: 'Código', name: 'Nome', timezone: 'Fuso horário', calendarId: 'Calendário', ...ADDRESS_LABELS };

function useCalendarOptions(branches: BranchView[] | undefined): Option[] {
  const perms = usePermissions();
  const cal = useQuery({ queryKey: ['admin', 'calendars', 'options'], queryFn: orgApi.listCalendars, enabled: perms.has('configuracoes.read-calendar'), retry: false, staleTime: 300_000 });
  // PK-03: versões substituídas de calendário não são oferecidas.
  if (cal.data?.items.length) return cal.data.items.filter((c) => (c as { status?: string }).status !== 'superseded').map((c) => ({ value: c.id, label: `${c.name} (${c.code})` }));
  // Sem leitura de calendários (M25), oferecer os calendários já usados pelas filiais visíveis.
  const seen = new Map<string, string>();
  for (const b of branches ?? []) if (!seen.has(b.calendarId)) seen.set(b.calendarId, `Calendário da filial ${b.code}`);
  return [...seen.entries()].map(([value, label]) => ({ value, label }));
}

function BranchForm({ branch, onClose, calendarOptions }: { branch?: BranchView; onClose: () => void; calendarOptions: Option[] }) {
  const isNew = !branch;
  const qc = useQueryClient();
  const toast = useToast();
  const [id] = useState(() => branch?.id ?? uuidv4());
  const [form, setForm] = useState<BranchInput>(() => ({
    code: branch?.code ?? '',
    name: branch?.name ?? '',
    timezone: branch?.timezone ?? 'America/Sao_Paulo',
    address: branch?.address ?? emptyAddress,
    calendarId: branch?.calendarId ?? calendarOptions[0]?.value ?? '',
    active: branch?.active ?? true,
  }));
  const errors = useFormErrors('filial', BRANCH_FIELDS);
  const save = useMutation({
    mutationFn: () => orgApi.saveBranch(id, branch?.version, { ...form, code: form.code.trim(), name: form.name.trim(), address: cleanAddress(form.address) }),
    onSuccess: () => {
      toast.success(isNew ? 'Filial cadastrada.' : 'Filial salva.');
      void qc.invalidateQueries({ queryKey: ['admin', 'branches'] });
      onClose();
    },
    onError: (e) => (isStale(e) ? errors.clear() : errors.fromError(e)),
  });
  const submit = () => {
    const local = validateAddress(form.address);
    if (!form.code.trim()) local.code = 'Informe o código.';
    if (!form.name.trim()) local.name = 'Informe o nome.';
    if (!form.timezone) local.timezone = 'Escolha o fuso horário.';
    if (!form.calendarId) local.calendarId = 'Escolha o calendário.';
    if (errors.setLocal(local)) save.mutate();
  };
  const tzOptions = [...new Set<string>([...BR_TIMEZONES, form.timezone])].map((t) => ({ value: t, label: t }));
  return (
    <Dialog
      open
      onClose={onClose}
      variant="wide"
      title={isNew ? 'Nova filial' : `Editar filial ${branch.code}`}
      busy={save.isPending}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={save.isPending}>
            Cancelar
          </Button>
          <Button variant="primary" onClick={submit} loading={save.isPending}>
            {isNew ? 'Cadastrar filial' : 'Salvar'}
          </Button>
        </>
      }
    >
      <form className="lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); submit(); }}>
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={BRANCH_LABELS} />
        <MutationError error={isStale(save.error) ? save.error : null} onReload={() => { save.reset(); void qc.invalidateQueries({ queryKey: ['admin', 'branches'] }); onClose(); }} />
        <fieldset className="lf-form-section">
          <legend>Identificação</legend>
          <div className="lf-grid-2">
          <TextField id={errors.id('code')} label="Código" hint="Único na empresa." required maxLength={40} className="lf-input--mono" value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value })} error={errors.error('code')} />
          <TextField id={errors.id('name')} label="Nome" required maxLength={200} value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} error={errors.error('name')} />
          <SelectField id={errors.id('timezone')} label="Fuso horário" required value={form.timezone} onChange={(e) => setForm({ ...form, timezone: e.target.value })} options={tzOptions} error={errors.error('timezone')} />
          <SelectField id={errors.id('calendarId')} label="Calendário" required value={form.calendarId} onChange={(e) => setForm({ ...form, calendarId: e.target.value })} placeholder="Selecione" options={calendarOptions} error={errors.error('calendarId')} />
          </div>
        </fieldset>
        <AddressFields value={form.address} onChange={(address) => setForm({ ...form, address })} errors={errors} />
        <button type="submit" hidden />
      </form>
    </Dialog>
  );
}

/** Ativa/inativa por PUT completo com motivo; 409 DEPENDENCIA_ATIVA lista as dependências. */
function useToggleActive<T extends { id: Id; version: number; active: boolean }>(
  save: (item: T, reason: string) => Promise<unknown>,
  invalidate: readonly unknown[],
  labels: { on: string; off: string },
) {
  const qc = useQueryClient();
  const toast = useToast();
  const [target, setTarget] = useState<T>();
  const m = useMutation({
    mutationFn: ({ item, reason }: { item: T; reason: string }) => save(item, reason),
    onSuccess: (_d, { item }) => {
      toast.success(item.active ? labels.off : labels.on);
      setTarget(undefined);
      void qc.invalidateQueries({ queryKey: invalidate });
    },
  });
  return { target, setTarget, m };
}

export function BranchesPage() {
  const perms = usePermissions();
  const canManage = perms.has('organizacao.manage-branches');
  const list = useListParams(['uf', 'active']);
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const [editing, setEditing] = useEditParam();
  const query = useQuery({
    queryKey: ['admin', 'branches', list.page, list.pageSize, list.sort, list.q, list.filters],
    queryFn: ({ signal }) =>
      orgApi.listBranches({
        page: list.page,
        pageSize: list.pageSize,
        sort: list.sort,
        q: list.q,
        uf: list.filters.uf,
        active: list.filters.active === undefined ? undefined : list.filters.active === 'true',
      }, signal),
    placeholderData: keepPreviousData,
  });
  const calendarOptions = useCalendarOptions(query.data?.items);
  const editingBranch = editing && editing !== 'nova' ? query.data?.items.find((b) => b.id === editing) : undefined;
  const detail = useQuery({ queryKey: ['admin', 'branches', 'detail', editing], queryFn: () => orgApi.getBranch(editing ?? ''), enabled: Boolean(editing && editing !== 'nova' && !editingBranch) });
  const toggle = useToggleActive<BranchView>(
    (b, reason) => orgApi.saveBranch(b.id, b.version, { code: b.code, name: b.name, timezone: b.timezone, address: b.address, calendarId: b.calendarId, active: !b.active, reason }),
    ['admin', 'branches'],
    { on: 'Filial reativada.', off: 'Filial inativada.' },
  );

  const columns: Column<BranchView>[] = [
    { key: 'code', header: 'Código', sortKey: 'code', render: (b) => <code>{b.code}</code> },
    { key: 'name', header: 'Nome', sortKey: 'name', wrap: true, render: (b) => b.name },
    { key: 'city', header: 'Cidade', render: (b) => `${b.address.municipality}/${b.address.uf}` },
    { key: 'tz', header: 'Fuso', muted: true, render: (b) => b.timezone },
    { key: 'status', header: 'Estado', render: (b) => <StatusBadge {...activeLabel(b.active)} /> },
    {
      key: 'actions',
      header: 'Ações',
      hideHeader: true,
      actions: true,
      render: (b) =>
        canManage ? (
          <span className="lf-row-actions">
            <Button size="sm" variant="ghost" onClick={() => setEditing(b.id)}>
              Editar<span className="lf-visually-hidden"> {b.code}</span>
            </Button>
            <Button size="sm" variant="ghost" onClick={() => toggle.setTarget(b)}>
              {b.active ? 'Inativar' : 'Reativar'}
              <span className="lf-visually-hidden"> {b.code}</span>
            </Button>
          </span>
        ) : null,
    },
  ];

  const formBranch = editingBranch ?? detail.data;
  return (
    <div className="lf-page">
      <PageHeader
        title="Filiais"
        crumbs={[{ label: 'Administração' }, { label: 'Filiais' }]}
        count={query.data?.total}
        actions={
          canManage ? (
            <Button variant="primary" onClick={() => setEditing('nova')}>
              Nova filial
            </Button>
          ) : null
        }
      />
      <ListBody
        query={query}
        search={<FilterSearch placeholder="Código ou nome" value={search} onChange={setSearch} />}
        filters={
          <>
            <FilterSelect label="UF" value={list.filters.uf ?? ''} onChange={(e) => list.update({ uf: e.target.value })} placeholder="Todas" options={UFS.map((u) => ({ value: u, label: u }))} />
            <FilterSelect
              label="Estado"
              value={list.filters.active ?? ''}
              onChange={(e) => list.update({ active: e.target.value })}
              placeholder="Todos"
              options={[
                { value: 'true', label: 'Ativas' },
                { value: 'false', label: 'Inativas' },
              ]}
            />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Filiais', columns, rowKey: (b) => b.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhuma filial cadastrada."
        emptyAction={canManage ? <Button variant="primary" onClick={() => setEditing('nova')}>Nova filial</Button> : null}
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      {editing === 'nova' && canManage ? <BranchForm onClose={() => setEditing(null)} calendarOptions={calendarOptions} /> : null}
      {editing && editing !== 'nova' && canManage ? (
        formBranch ? (
          <BranchForm key={`${formBranch.id}:${formBranch.version}`} branch={formBranch} onClose={() => setEditing(null)} calendarOptions={calendarOptions} />
        ) : detail.isError ? (
          <Dialog open onClose={() => setEditing(null)} title="Filial">
            <ErrorState error={detail.error} />
          </Dialog>
        ) : null
      ) : null}
      <ConfirmDialog
        open={toggle.target !== undefined}
        onCancel={() => {
          toggle.setTarget(undefined);
          toggle.m.reset();
        }}
        onConfirm={(reason) => toggle.target && toggle.m.mutate({ item: toggle.target, reason })}
        title={toggle.target?.active ? 'Inativar filial' : 'Reativar filial'}
        confirmLabel={toggle.target?.active ? 'Inativar filial' : 'Reativar filial'}
        danger={toggle.target?.active}
        requireReason
        busy={toggle.m.isPending}
        error={<MutationError error={toggle.m.error} />}
      >
        {toggle.target?.active
          ? `A filial ${toggle.target.code} · ${toggle.target.name} deixará de receber novas operações. Carga, rota aberta, transferência ou coleta pendente impedem a inativação; o histórico continua consultável.`
          : `A filial ${toggle.target?.code ?? ''} voltará a receber novas operações.`}
      </ConfirmDialog>
    </div>
  );
}

// ---------- TL-03-03 · Depósitos ----------
const DEPOT_FIELDS = ['branchId', 'code', 'name', 'sortingLabel', ...Object.keys(ADDRESS_LABELS)] as const;
const DEPOT_LABELS = { branchId: 'Filial', code: 'Código', name: 'Nome', sortingLabel: 'Área de triagem', ...ADDRESS_LABELS };

function useBranchOptions() {
  return useQuery({
    queryKey: ['admin', 'branches', 'options'],
    queryFn: ({ signal }) => orgApi.listBranches({ pageSize: 100 }, signal),
    select: (p) => p.items,
    staleTime: 60_000,
  });
}

function DepotForm({ depot, onClose, branches }: { depot?: DepotView; onClose: () => void; branches: BranchView[] }) {
  const isNew = !depot;
  const qc = useQueryClient();
  const toast = useToast();
  const [id] = useState(() => depot?.id ?? uuidv4());
  const [form, setForm] = useState<DepotInput>(() => ({
    branchId: depot?.branchId ?? '',
    code: depot?.code ?? '',
    name: depot?.name ?? '',
    address: depot?.address ?? emptyAddress,
    sortingLabel: depot?.sortingLabel ?? '',
    active: depot?.active ?? true,
  }));
  const errors = useFormErrors('deposito', DEPOT_FIELDS);
  const save = useMutation({
    mutationFn: () => orgApi.saveDepot(id, depot?.version, { ...form, code: form.code.trim(), name: form.name.trim(), sortingLabel: form.sortingLabel.trim(), address: cleanAddress(form.address) }),
    onSuccess: () => {
      toast.success(isNew ? 'Depósito cadastrado.' : 'Depósito salvo.');
      void qc.invalidateQueries({ queryKey: ['admin', 'depots'] });
      onClose();
    },
    onError: (e) => (isStale(e) ? errors.clear() : errors.fromError(e)),
  });
  const submit = () => {
    const local = validateAddress(form.address);
    if (!form.branchId) local.branchId = 'Escolha a filial.';
    if (!form.code.trim()) local.code = 'Informe o código.';
    if (!form.name.trim()) local.name = 'Informe o nome.';
    if (!form.sortingLabel.trim()) local.sortingLabel = 'Informe a área de triagem.';
    if (errors.setLocal(local)) save.mutate();
  };
  const options = branches.filter((b) => b.active || b.id === depot?.branchId).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }));
  return (
    <Dialog
      open
      onClose={onClose}
      variant="wide"
      title={isNew ? 'Novo depósito' : `Editar depósito ${depot.code}`}
      busy={save.isPending}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={save.isPending}>
            Cancelar
          </Button>
          <Button variant="primary" onClick={submit} loading={save.isPending}>
            {isNew ? 'Cadastrar depósito' : 'Salvar'}
          </Button>
        </>
      }
    >
      <form className="lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); submit(); }}>
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={DEPOT_LABELS} />
        <MutationError error={isStale(save.error) ? save.error : null} onReload={() => { save.reset(); void qc.invalidateQueries({ queryKey: ['admin', 'depots'] }); onClose(); }} />
        <fieldset className="lf-form-section">
          <legend>Identificação</legend>
          <div className="lf-grid-2">
          <SelectField
            id={errors.id('branchId')}
            label="Filial"
            hint={isNew ? undefined : 'A troca de filial é proibida após uso do depósito.'}
            required
            value={form.branchId}
            onChange={(e) => setForm({ ...form, branchId: e.target.value })}
            placeholder="Selecione"
            options={options}
            error={errors.error('branchId')}
          />
          <TextField id={errors.id('code')} label="Código" hint="Único na filial." required maxLength={40} className="lf-input--mono" value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value })} error={errors.error('code')} />
          <TextField id={errors.id('name')} label="Nome" required maxLength={200} value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} error={errors.error('name')} />
          <TextField id={errors.id('sortingLabel')} label="Área de triagem" required maxLength={40} value={form.sortingLabel} onChange={(e) => setForm({ ...form, sortingLabel: e.target.value })} error={errors.error('sortingLabel')} />
          </div>
        </fieldset>
        <AddressFields value={form.address} onChange={(address) => setForm({ ...form, address })} errors={errors} />
        <button type="submit" hidden />
      </form>
    </Dialog>
  );
}

export function DepotsPage() {
  const perms = usePermissions();
  const canManage = perms.has('organizacao.manage-depots');
  const list = useListParams(['branchId', 'active']);
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const [editing, setEditing] = useEditParam();
  const branches = useBranchOptions();
  const query = useQuery({
    queryKey: ['admin', 'depots', list.page, list.pageSize, list.sort, list.q, list.filters],
    queryFn: ({ signal }) =>
      orgApi.listDepots({
        page: list.page,
        pageSize: list.pageSize,
        sort: list.sort,
        q: list.q,
        branchId: list.filters.branchId,
        active: list.filters.active === undefined ? undefined : list.filters.active === 'true',
      }, signal),
    placeholderData: keepPreviousData,
  });
  const editingDepot = editing && editing !== 'novo' ? query.data?.items.find((d) => d.id === editing) : undefined;
  const detail = useQuery({ queryKey: ['admin', 'depots', 'detail', editing], queryFn: () => orgApi.getDepot(editing ?? ''), enabled: Boolean(editing && editing !== 'novo' && !editingDepot) });
  const toggle = useToggleActive<DepotView>(
    (d, reason) => orgApi.saveDepot(d.id, d.version, { branchId: d.branchId, code: d.code, name: d.name, address: d.address, sortingLabel: d.sortingLabel, active: !d.active, reason }),
    ['admin', 'depots'],
    { on: 'Depósito reativado.', off: 'Depósito inativado.' },
  );
  const branchLabel = (id: Id) => {
    const b = branches.data?.find((x) => x.id === id);
    return b ? `${b.code} · ${b.name}` : '—';
  };

  const columns: Column<DepotView>[] = [
    { key: 'code', header: 'Código', sortKey: 'code', render: (d) => <code>{d.code}</code> },
    { key: 'branch', header: 'Filial', wrap: true, render: (d) => branchLabel(d.branchId) },
    { key: 'name', header: 'Nome', sortKey: 'name', wrap: true, render: (d) => d.name },
    { key: 'sorting', header: 'Triagem', render: (d) => d.sortingLabel },
    { key: 'status', header: 'Estado', render: (d) => <StatusBadge {...activeLabel(d.active)} /> },
    {
      key: 'actions',
      header: 'Ações',
      hideHeader: true,
      actions: true,
      render: (d) =>
        canManage ? (
          <span className="lf-row-actions">
            <Button size="sm" variant="ghost" onClick={() => setEditing(d.id)}>
              Editar<span className="lf-visually-hidden"> {d.code}</span>
            </Button>
            <Button size="sm" variant="ghost" onClick={() => toggle.setTarget(d)}>
              {d.active ? 'Inativar' : 'Reativar'}
              <span className="lf-visually-hidden"> {d.code}</span>
            </Button>
          </span>
        ) : null,
    },
  ];

  const formDepot = editingDepot ?? detail.data;
  return (
    <div className="lf-page">
      <PageHeader
        title="Depósitos"
        crumbs={[{ label: 'Administração' }, { label: 'Depósitos' }]}
        count={query.data?.total}
        actions={
          canManage ? (
            <Button variant="primary" onClick={() => setEditing('novo')}>
              Novo depósito
            </Button>
          ) : null
        }
      />
      <ListBody
        query={query}
        search={<FilterSearch placeholder="Código ou nome" value={search} onChange={setSearch} />}
        filters={
          <>
            <FilterSelect
              label="Filial"
              value={list.filters.branchId ?? ''}
              onChange={(e) => list.update({ branchId: e.target.value })}
              placeholder="Todas"
              options={(branches.data ?? []).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))}
            />
            <FilterSelect
              label="Estado"
              value={list.filters.active ?? ''}
              onChange={(e) => list.update({ active: e.target.value })}
              placeholder="Todos"
              options={[
                { value: 'true', label: 'Ativos' },
                { value: 'false', label: 'Inativos' },
              ]}
            />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Depósitos', columns, rowKey: (d) => d.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum depósito cadastrado."
        emptyAction={canManage ? <Button variant="primary" onClick={() => setEditing('novo')}>Novo depósito</Button> : null}
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      {editing === 'novo' && canManage ? <DepotForm onClose={() => setEditing(null)} branches={branches.data ?? []} /> : null}
      {editing && editing !== 'novo' && canManage && formDepot ? (
        <DepotForm key={`${formDepot.id}:${formDepot.version}`} depot={formDepot} onClose={() => setEditing(null)} branches={branches.data ?? []} />
      ) : null}
      <ConfirmDialog
        open={toggle.target !== undefined}
        onCancel={() => {
          toggle.setTarget(undefined);
          toggle.m.reset();
        }}
        onConfirm={(reason) => toggle.target && toggle.m.mutate({ item: toggle.target, reason })}
        title={toggle.target?.active ? 'Inativar depósito' : 'Reativar depósito'}
        confirmLabel={toggle.target?.active ? 'Inativar depósito' : 'Reativar depósito'}
        danger={toggle.target?.active}
        requireReason
        busy={toggle.m.isPending}
        error={<MutationError error={toggle.m.error} />}
      >
        {toggle.target?.active
          ? `O depósito ${toggle.target.code} · ${toggle.target.name} deixará de receber novas operações. Volumes sob guarda ou rotas abertas impedem a inativação e serão listados.`
          : `O depósito ${toggle.target?.code ?? ''} voltará a receber novas operações.`}
      </ConfirmDialog>
    </div>
  );
}
