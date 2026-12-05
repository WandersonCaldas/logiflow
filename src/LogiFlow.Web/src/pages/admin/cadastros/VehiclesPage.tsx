import { useState } from 'react';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { vehiclesApi } from '../../../api/cadastros';
import type { VehicleInput, VehicleKind, VehicleView } from '../../../api/cadastros-types';
import type { BranchView } from '../../../api/types';
import { isStale } from '../../../api/problem';
import { usePermissions } from '../../../auth/session';
import { Button, ButtonLink } from '../../../components/Button';
import type { Column } from '../../../components/DataTable';
import { ConfirmDialog, Dialog } from '../../../components/Dialog';
import { ErrorState, StatusBadge } from '../../../components/feedback';
import { Checkbox, ErrorSummary, SelectField, TextareaField, TextField } from '../../../components/form';
import { FilterSearch, FilterSelect, ListBody, PageHeader } from '../../../components/Page';
import { useToast } from '../../../components/toast';
import { activeLabel } from '../../../lib/labels';
import { useDebouncedSearch, useListParams } from '../../../lib/listParams';
import { useFormErrors } from '../../../lib/useFormErrors';
import { uuidv4 } from '../../../lib/uuid';
import { MutationError } from '../../shared/common';
import {
  activeFilterOptions,
  boolFilter,
  branchLabel,
  branchOptions,
  decimalInput,
  isPositiveDecimal,
  useBranches,
  useEditParam,
  useToggle,
  vehicleKinds,
} from './shared';

const FIELDS = ['branchId', 'code', 'kind', 'plate', 'kg', 'cubicM', 'packages', 'reason'] as const;
const LABELS = { branchId: 'Filial', code: 'Código', kind: 'Categoria', plate: 'Placa', kg: 'Capacidade em kg', cubicM: 'Capacidade em m³', packages: 'Quantidade de volumes', reason: 'Motivo' };
const PLATE_OPTIONAL = new Set(['walking', 'bicycle']);
const PLATE = /^[A-Z]{3}\d[A-Z0-9]\d{2}$/;

export const normalizePlate = (v: string) => v.toUpperCase().replace(/[^A-Z0-9]/g, '');

export function validateVehicle(form: VehicleInput, reasonRequired: boolean): Record<string, string> {
  const e: Record<string, string> = {};
  if (!form.branchId) e.branchId = 'Escolha a filial.';
  if (!form.code.trim()) e.code = 'Informe o código.';
  const plate = normalizePlate(form.plate ?? '');
  if (!plate && !PLATE_OPTIONAL.has(form.kind)) e.plate = 'Informe a placa do veículo motorizado.';
  else if (plate && !PLATE.test(plate)) e.plate = 'Use placa no formato ABC1234 ou ABC1D23.';
  if (!isPositiveDecimal(form.kg, 3)) e.kg = 'Informe um peso maior que zero, com até 3 casas decimais.';
  if (!isPositiveDecimal(form.cubicM, 6)) e.cubicM = 'Informe uma cubagem maior que zero, com até 6 casas decimais.';
  if (!Number.isInteger(form.packages) || form.packages < 1) e.packages = 'Informe um número inteiro maior que zero.';
  if (reasonRequired && !form.reason?.trim()) e.reason = 'Informe o motivo da inativação.';
  return e;
}

function toInput(v: VehicleView): VehicleInput {
  return { branchId: v.branchId, code: v.code, kind: v.kind, plate: v.plate, kg: v.kg, cubicM: v.cubicM, packages: v.packages, active: v.active };
}

function VehicleForm({ vehicle, onClose, branches }: { vehicle?: VehicleView; onClose: () => void; branches: BranchView[] }) {
  const isNew = !vehicle;
  const qc = useQueryClient();
  const toast = useToast();
  const [id] = useState(() => vehicle?.id ?? uuidv4());
  const [form, setForm] = useState<VehicleInput>(() =>
    vehicle ? toInput(vehicle) : { branchId: '', code: '', kind: 'motorcycle', plate: '', kg: '', cubicM: '', packages: 1, active: true },
  );
  const errors = useFormErrors('veiculo', FIELDS);
  const reasonRequired = Boolean(vehicle?.active && !form.active);
  const m = useMutation({
    mutationFn: () =>
      vehiclesApi.save(id, vehicle?.version, {
        ...form,
        code: form.code.trim(),
        plate: normalizePlate(form.plate ?? '') || undefined,
        kg: form.kg.trim(),
        cubicM: form.cubicM.trim(),
        reason: form.reason?.trim() || undefined,
      }),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ['admin', 'vehicles'] });
      toast.success(isNew ? 'Veículo cadastrado.' : 'Veículo salvo.');
      onClose();
    },
    onError: (e) => (isStale(e) ? errors.clear() : errors.fromError(e)),
  });
  const submit = () => {
    if (errors.setLocal(validateVehicle(form, reasonRequired))) m.mutate();
  };
  return (
    <Dialog
      open
      onClose={onClose}
      title={isNew ? 'Novo veículo' : `Editar veículo ${vehicle.code}`}
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={m.isPending}>
            Cancelar
          </Button>
          <Button variant="primary" onClick={submit} loading={m.isPending}>
            {isNew ? 'Cadastrar veículo' : 'Salvar'}
          </Button>
        </>
      }
    >
      <form className="lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); submit(); }}>
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={LABELS} />
        <MutationError error={isStale(m.error) ? m.error : null} onReload={() => { m.reset(); void qc.invalidateQueries({ queryKey: ['admin', 'vehicles'] }); onClose(); }} />
        <div className="lf-grid-2">
          <SelectField id={errors.id('branchId')} label="Filial" required hint={isNew ? undefined : 'Veículo com agenda não muda de filial.'} value={form.branchId} onChange={(e) => setForm({ ...form, branchId: e.target.value })} placeholder="Selecione" options={branchOptions(branches, vehicle ? [vehicle.branchId] : [])} error={errors.error('branchId')} />
          <TextField id={errors.id('code')} label="Código" required maxLength={40} className="lf-input--mono" value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value })} error={errors.error('code')} />
          <SelectField id={errors.id('kind')} label="Categoria" required value={form.kind} onChange={(e) => setForm({ ...form, kind: e.target.value as VehicleKind })} options={Object.entries(vehicleKinds).map(([value, label]) => ({ value, label }))} error={errors.error('kind')} />
          <TextField id={errors.id('plate')} label="Placa" required={!PLATE_OPTIONAL.has(form.kind)} hint="ABC1234 ou ABC1D23." maxLength={8} className="lf-input--mono" value={form.plate ?? ''} onChange={(e) => setForm({ ...form, plate: e.target.value.toUpperCase() })} error={errors.error('plate')} />
        </div>
        <fieldset className="lf-form-section">
          <legend>Capacidade</legend>
          <div className="lf-grid-3">
            <TextField id={errors.id('kg')} label="Peso (kg)" required inputMode="decimal" value={form.kg} onChange={(e) => setForm({ ...form, kg: decimalInput(e.target.value) })} error={errors.error('kg')} />
            <TextField id={errors.id('cubicM')} label="Cubagem (m³)" required inputMode="decimal" value={form.cubicM} onChange={(e) => setForm({ ...form, cubicM: decimalInput(e.target.value) })} error={errors.error('cubicM')} />
            <TextField id={errors.id('packages')} label="Volumes" required type="number" min={1} step={1} value={String(form.packages)} onChange={(e) => setForm({ ...form, packages: Number(e.target.value) })} error={errors.error('packages')} />
          </div>
          <p className="lf-hint">A carga só cabe se peso, cubagem e quantidade de volumes couberem ao mesmo tempo.</p>
        </fieldset>
        <Checkbox label="Veículo ativo" hint="Inativo não entra em novas rotas." checked={form.active} onChange={(e) => setForm({ ...form, active: e.target.checked })} />
        {reasonRequired ? (
          <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} value={form.reason ?? ''} onChange={(e) => setForm({ ...form, reason: e.target.value })} error={errors.error('reason')} />
        ) : null}
        <button type="submit" hidden />
      </form>
    </Dialog>
  );
}

const fmtDec = (v: string) => Number(v).toLocaleString('pt-BR', { maximumFractionDigits: 6 });

/** TL-05-03 · Veículos (`/admin/cadastros/veiculos`). */
export function VehiclesPage() {
  const perms = usePermissions();
  const canManage = perms.has('frota.manage-vehicles');
  const list = useListParams(['branchId', 'kind', 'active'], { sort: 'code' });
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const [editing, setEditing] = useEditParam();
  const branches = useBranches();
  const query = useQuery({
    queryKey: ['admin', 'vehicles', list.page, list.pageSize, list.sort, list.q, list.filters],
    queryFn: ({ signal }) =>
      vehiclesApi.list(
        { page: list.page, pageSize: list.pageSize, sort: list.sort, q: list.q, branchId: list.filters.branchId, kind: list.filters.kind, active: boolFilter(list.filters.active) },
        signal,
      ),
    placeholderData: keepPreviousData,
  });
  const inList = editing && editing !== 'novo' ? query.data?.items.find((c) => c.id === editing) : undefined;
  const detail = useQuery({ queryKey: ['admin', 'vehicles', 'detail', editing], queryFn: () => vehiclesApi.get(editing ?? ''), enabled: Boolean(editing && editing !== 'novo' && !inList) });
  const toggle = useToggle<VehicleView>((v, reason) => vehiclesApi.save(v.id, v.version, { ...toInput(v), active: !v.active, reason }), ['admin', 'vehicles'], {
    on: 'Veículo reativado.',
    off: 'Veículo inativado.',
  });
  const columns: Column<VehicleView>[] = [
    { key: 'code', header: 'Código', sortKey: 'code', render: (v) => <code>{v.code}</code> },
    { key: 'kind', header: 'Categoria', sortKey: 'kind', render: (v) => vehicleKinds[v.kind] ?? v.kind },
    { key: 'plate', header: 'Placa', render: (v) => (v.plate ? <code>{v.plate}</code> : '—') },
    { key: 'branch', header: 'Filial', wrap: true, render: (v) => branchLabel(branches.data, v.branchId) },
    { key: 'capacity', header: 'Capacidade', wrap: true, muted: true, render: (v) => `${fmtDec(v.kg)} kg · ${fmtDec(v.cubicM)} m³ · ${v.packages} vol.` },
    { key: 'status', header: 'Estado', sortKey: 'active', render: (v) => <StatusBadge {...activeLabel(v.active)} /> },
    {
      key: 'actions',
      header: 'Ações',
      hideHeader: true,
      actions: true,
      render: (v) => (
        <span className="lf-row-actions">
          {perms.has('frota.read-availability') ? (
            <ButtonLink size="sm" variant="ghost" to={`/admin/cadastros/disponibilidade?resourceId=${v.id}`}>
              Disponibilidade<span className="lf-visually-hidden"> de {v.code}</span>
            </ButtonLink>
          ) : null}
          {canManage ? (
            <>
              <Button size="sm" variant="ghost" onClick={() => setEditing(v.id)}>
                Editar<span className="lf-visually-hidden"> {v.code}</span>
              </Button>
              <Button size="sm" variant="ghost" onClick={() => toggle.setTarget(v)}>
                {v.active ? 'Inativar' : 'Reativar'}
                <span className="lf-visually-hidden"> {v.code}</span>
              </Button>
            </>
          ) : null}
        </span>
      ),
    },
  ];
  const formVehicle = inList ?? detail.data;
  const newButton = canManage ? (
    <Button variant="primary" onClick={() => setEditing('novo')}>
      Novo veículo
    </Button>
  ) : null;
  return (
    <div className="lf-page lf-cadastros">
      <PageHeader title="Veículos" crumbs={[{ label: 'Cadastros' }, { label: 'Veículos' }]} count={query.data?.total} actions={newButton} />
      <ListBody
        query={query}
        search={<FilterSearch placeholder="Código ou placa" value={search} onChange={setSearch} />}
        filters={
          <>
            <FilterSelect label="Filial" value={list.filters.branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={(branches.data ?? []).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} />
            <FilterSelect label="Categoria" value={list.filters.kind ?? ''} onChange={(e) => list.update({ kind: e.target.value })} placeholder="Todas" options={Object.entries(vehicleKinds).map(([value, label]) => ({ value, label }))} />
            <FilterSelect label="Estado" value={list.filters.active ?? ''} onChange={(e) => list.update({ active: e.target.value })} placeholder="Todos" options={activeFilterOptions()} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Veículos', columns, rowKey: (v) => v.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum veículo cadastrado."
        emptyAction={newButton}
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      {canManage && editing === 'novo' ? <VehicleForm onClose={() => setEditing(null)} branches={branches.data ?? []} /> : null}
      {canManage && editing && editing !== 'novo' ? (
        formVehicle ? (
          <VehicleForm key={`${formVehicle.id}:${formVehicle.version}`} vehicle={formVehicle} onClose={() => setEditing(null)} branches={branches.data ?? []} />
        ) : detail.isError ? (
          <Dialog open onClose={() => setEditing(null)} title="Veículo">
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
        title={toggle.target?.active ? 'Inativar veículo' : 'Reativar veículo'}
        confirmLabel={toggle.target?.active ? 'Inativar veículo' : 'Reativar veículo'}
        danger={toggle.target?.active}
        requireReason
        busy={toggle.m.isPending}
        error={<MutationError error={toggle.m.error} />}
      >
        {toggle.target?.active
          ? `${toggle.target.code} deixará de entrar em novas rotas. Reservas em rota ativa impedem a inativação.`
          : `${toggle.target?.code ?? ''} voltará a entrar em novas rotas.`}
      </ConfirmDialog>
    </div>
  );
}
