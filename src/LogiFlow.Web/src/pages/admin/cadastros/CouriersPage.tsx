import { useState } from 'react';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { couriersApi } from '../../../api/cadastros';
import type { CourierInput, CourierView } from '../../../api/cadastros-types';
import type { BranchView } from '../../../api/types';
import { isStale } from '../../../api/problem';
import { usePermissions } from '../../../auth/session';
import { Button, ButtonLink } from '../../../components/Button';
import type { Column } from '../../../components/DataTable';
import { ConfirmDialog, Dialog } from '../../../components/Dialog';
import { ErrorState, StatusBadge } from '../../../components/feedback';
import { Checkbox, ErrorSummary, TextareaField, TextField } from '../../../components/form';
import { FilterSearch, FilterSelect, ListBody, PageHeader } from '../../../components/Page';
import { useToast } from '../../../components/toast';
import { activeLabel } from '../../../lib/labels';
import { useDebouncedSearch, useListParams } from '../../../lib/listParams';
import { useFormErrors } from '../../../lib/useFormErrors';
import { uuidv4 } from '../../../lib/uuid';
import { MutationError } from '../../shared/common';
import { activeFilterOptions, boolFilter, BranchChecks, branchLabel, isE164, normalizePhone, useBranches, useEditParam, useToggle } from './shared';

const FIELDS = ['code', 'name', 'phone', 'branchIds', 'reason'] as const;
const LABELS = { code: 'Código', name: 'Nome', phone: 'Telefone', branchIds: 'Filiais', reason: 'Motivo' };

export function validateCourier(form: CourierInput, reasonRequired: boolean): Record<string, string> {
  const e: Record<string, string> = {};
  if (!form.code.trim()) e.code = 'Informe o código.';
  if (!form.name.trim()) e.name = 'Informe o nome.';
  if (!form.phone.trim()) e.phone = 'Informe o telefone.';
  else if (!isE164(form.phone)) e.phone = 'Use o formato internacional, por exemplo +5511912345678.';
  if (form.branchIds.length === 0) e.branchIds = 'Escolha ao menos uma filial.';
  if (reasonRequired && !form.reason?.trim()) e.reason = 'Informe o motivo da inativação.';
  return e;
}

function toInput(c: CourierView): CourierInput {
  return { code: c.code, name: c.name, phone: c.phone ?? '', branchIds: c.branchIds, active: c.active };
}

function CourierForm({ courier, onClose, branches }: { courier?: CourierView; onClose: () => void; branches: BranchView[] }) {
  const isNew = !courier;
  const qc = useQueryClient();
  const toast = useToast();
  const [id] = useState(() => courier?.id ?? uuidv4());
  const [form, setForm] = useState<CourierInput>(() => (courier ? toInput(courier) : { code: '', name: '', phone: '', branchIds: [], active: true }));
  const errors = useFormErrors('entregador', FIELDS);
  const reasonRequired = Boolean(courier?.active && !form.active);
  const m = useMutation({
    mutationFn: () =>
      couriersApi.save(id, courier?.version, { ...form, code: form.code.trim(), name: form.name.trim(), phone: normalizePhone(form.phone), reason: form.reason?.trim() || undefined }),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ['admin', 'couriers'] });
      toast.success(isNew ? 'Entregador cadastrado.' : 'Entregador salvo.');
      onClose();
    },
    onError: (e) => (isStale(e) ? errors.clear() : errors.fromError(e)),
  });
  const submit = () => {
    if (errors.setLocal(validateCourier(form, reasonRequired))) m.mutate();
  };
  return (
    <Dialog
      open
      onClose={onClose}
      title={isNew ? 'Novo entregador' : `Editar entregador ${courier.code}`}
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={m.isPending}>
            Cancelar
          </Button>
          <Button variant="primary" onClick={submit} loading={m.isPending}>
            {isNew ? 'Cadastrar entregador' : 'Salvar'}
          </Button>
        </>
      }
    >
      <form className="lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); submit(); }}>
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={LABELS} />
        <MutationError error={isStale(m.error) ? m.error : null} onReload={() => { m.reset(); void qc.invalidateQueries({ queryKey: ['admin', 'couriers'] }); onClose(); }} />
        <div className="lf-grid-2">
          <TextField id={errors.id('code')} label="Código" required maxLength={40} className="lf-input--mono" value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value })} error={errors.error('code')} />
          <TextField id={errors.id('name')} label="Nome" required maxLength={200} value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} error={errors.error('name')} />
          <TextField id={errors.id('phone')} label="Telefone" type="tel" required hint="Formato internacional, por exemplo +5511912345678." maxLength={20} value={form.phone} onChange={(e) => setForm({ ...form, phone: e.target.value })} error={errors.error('phone')} />
        </div>
        <BranchChecks id={errors.id('branchIds')} branches={branches} value={form.branchIds} onChange={(branchIds) => setForm({ ...form, branchIds })} error={errors.error('branchIds')} legend="Filiais de atuação" />
        <Checkbox label="Entregador ativo" hint="Inativo não recebe novas atribuições." checked={form.active} onChange={(e) => setForm({ ...form, active: e.target.checked })} />
        {reasonRequired ? (
          <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} value={form.reason ?? ''} onChange={(e) => setForm({ ...form, reason: e.target.value })} error={errors.error('reason')} />
        ) : null}
        <button type="submit" hidden />
      </form>
    </Dialog>
  );
}

/** TL-05-01 · Entregadores (`/admin/cadastros/entregadores`). */
export function CouriersPage() {
  const perms = usePermissions();
  const canManage = perms.has('frota.manage');
  const list = useListParams(['branchId', 'active'], { sort: 'code' });
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const [editing, setEditing] = useEditParam();
  const branches = useBranches();
  const query = useQuery({
    queryKey: ['admin', 'couriers', list.page, list.pageSize, list.sort, list.q, list.filters],
    queryFn: ({ signal }) =>
      couriersApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, q: list.q, branchId: list.filters.branchId, active: boolFilter(list.filters.active) }, signal),
    placeholderData: keepPreviousData,
  });
  const inList = editing && editing !== 'novo' ? query.data?.items.find((c) => c.id === editing) : undefined;
  const detail = useQuery({ queryKey: ['admin', 'couriers', 'detail', editing], queryFn: () => couriersApi.get(editing ?? ''), enabled: Boolean(editing && editing !== 'novo' && !inList) });
  const toggle = useToggle<CourierView>((c, reason) => couriersApi.save(c.id, c.version, { ...toInput(c), active: !c.active, reason }), ['admin', 'couriers'], {
    on: 'Entregador reativado.',
    off: 'Entregador inativado.',
  });
  const columns: Column<CourierView>[] = [
    { key: 'code', header: 'Código', sortKey: 'code', render: (c) => <code>{c.code}</code> },
    { key: 'name', header: 'Nome', sortKey: 'name', wrap: true, render: (c) => c.name },
    { key: 'phone', header: 'Telefone', muted: true, render: (c) => c.phone ?? '—' },
    { key: 'branches', header: 'Filiais', wrap: true, render: (c) => c.branchIds.map((b) => branchLabel(branches.data, b)).join(', ') || '—' },
    { key: 'status', header: 'Estado', sortKey: 'active', render: (c) => <StatusBadge {...activeLabel(c.active)} /> },
    {
      key: 'actions',
      header: 'Ações',
      hideHeader: true,
      actions: true,
      render: (c) => (
        <span className="lf-row-actions">
          {perms.has('frota.read-availability') ? (
            <ButtonLink size="sm" variant="ghost" to={`/admin/cadastros/disponibilidade?resourceId=${c.id}`}>
              Disponibilidade<span className="lf-visually-hidden"> de {c.code}</span>
            </ButtonLink>
          ) : null}
          {canManage ? (
            <>
              <Button size="sm" variant="ghost" onClick={() => setEditing(c.id)}>
                Editar<span className="lf-visually-hidden"> {c.code}</span>
              </Button>
              <Button size="sm" variant="ghost" onClick={() => toggle.setTarget(c)}>
                {c.active ? 'Inativar' : 'Reativar'}
                <span className="lf-visually-hidden"> {c.code}</span>
              </Button>
            </>
          ) : null}
        </span>
      ),
    },
  ];
  const formCourier = inList ?? detail.data;
  const newButton = canManage ? (
    <Button variant="primary" onClick={() => setEditing('novo')}>
      Novo entregador
    </Button>
  ) : null;
  return (
    <div className="lf-page lf-cadastros">
      <PageHeader title="Entregadores" crumbs={[{ label: 'Cadastros' }, { label: 'Entregadores' }]} count={query.data?.total} actions={newButton} />
      <ListBody
        query={query}
        search={<FilterSearch placeholder="Código, nome ou telefone" value={search} onChange={setSearch} />}
        filters={
          <>
            <FilterSelect label="Filial" value={list.filters.branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={(branches.data ?? []).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} />
            <FilterSelect label="Estado" value={list.filters.active ?? ''} onChange={(e) => list.update({ active: e.target.value })} placeholder="Todos" options={activeFilterOptions()} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Entregadores', columns, rowKey: (c) => c.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum entregador cadastrado."
        emptyAction={newButton}
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      {canManage && editing === 'novo' ? <CourierForm onClose={() => setEditing(null)} branches={branches.data ?? []} /> : null}
      {canManage && editing && editing !== 'novo' ? (
        formCourier ? (
          <CourierForm key={`${formCourier.id}:${formCourier.version}`} courier={formCourier} onClose={() => setEditing(null)} branches={branches.data ?? []} />
        ) : detail.isError ? (
          <Dialog open onClose={() => setEditing(null)} title="Entregador">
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
        title={toggle.target?.active ? 'Inativar entregador' : 'Reativar entregador'}
        confirmLabel={toggle.target?.active ? 'Inativar entregador' : 'Reativar entregador'}
        danger={toggle.target?.active}
        requireReason
        busy={toggle.m.isPending}
        error={<MutationError error={toggle.m.error} />}
      >
        {toggle.target?.active
          ? `${toggle.target.code} · ${toggle.target.name} deixará de receber novas atribuições. Atribuições ativas impedem a inativação até serem resolvidas.`
          : `${toggle.target?.code ?? ''} voltará a receber atribuições.`}
      </ConfirmDialog>
    </div>
  );
}
