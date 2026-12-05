import { useState } from 'react';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { reasonsApi } from '../../../api/cadastros';
import type { ReasonCategory, ReasonInput, ReasonView } from '../../../api/cadastros-types';
import { isStale } from '../../../api/problem';
import { usePermissions } from '../../../auth/session';
import { Button } from '../../../components/Button';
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
import { activeFilterOptions, boolFilter, ConfigTabs, reasonCategories, useEditParam, useToggle } from '../cadastros/shared';

const FIELDS = ['code', 'category', 'severity', 'label', 'publicLabel', 'reason'] as const;
const LABELS = { code: 'Código', category: 'Categoria', severity: 'Severidade', label: 'Descrição interna', publicLabel: 'Texto para o cliente', reason: 'Motivo da alteração' };

export function validateReason(r: ReasonInput): Record<string, string> {
  const e: Record<string, string> = {};
  if (!r.code.trim()) e.code = 'Informe o código.';
  if (!Number.isInteger(r.severity) || r.severity < 1 || r.severity > 5) e.severity = 'Use severidade de 1 a 5.';
  if (!r.label.trim()) e.label = 'Informe a descrição interna.';
  if (!r.reason.trim()) e.reason = 'Informe o motivo da alteração.';
  return e;
}

function toInput(r: ReasonView): ReasonInput {
  return { code: r.code, category: r.category, severity: r.severity, label: r.label, publicLabel: r.publicLabel, requiresEvidence: r.requiresEvidence, blocksProgress: r.blocksProgress, active: r.active, reason: '' };
}

function ReasonForm({ item, onClose }: { item?: ReasonView; onClose: () => void }) {
  const isNew = !item;
  const qc = useQueryClient();
  const toast = useToast();
  const [id] = useState(() => item?.id ?? uuidv4());
  const [form, setForm] = useState<ReasonInput>(() =>
    item ? toInput(item) : { code: '', category: 'delivery', severity: 3, label: '', publicLabel: '', requiresEvidence: false, blocksProgress: false, active: true, reason: '' },
  );
  const [visible, setVisible] = useState(Boolean(item?.publicLabel));
  const errors = useFormErrors('motivo', FIELDS);
  const m = useMutation({
    mutationFn: () =>
      reasonsApi.save(id, item?.version, {
        ...form,
        code: form.code.trim(),
        label: form.label.trim(),
        publicLabel: visible ? form.publicLabel?.trim() || undefined : undefined,
        reason: form.reason.trim(),
      }),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ['admin', 'reasons'] });
      toast.success(isNew ? 'Motivo cadastrado.' : 'Nova revisão do motivo publicada.');
      onClose();
    },
    onError: (e) => (isStale(e) ? errors.clear() : errors.fromError(e)),
  });
  const submit = () => {
    const e = validateReason(form);
    if (visible && !form.publicLabel?.trim()) e.publicLabel = 'Informe o texto exibido ao cliente.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <Dialog
      open
      onClose={onClose}
      title={isNew ? 'Novo motivo' : `Editar motivo ${item.code}`}
      description={isNew ? undefined : `Revisão ${item.revision}. Salvar publica uma nova revisão; ocorrências registradas mantêm a revisão aplicada.`}
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={m.isPending}>
            Cancelar
          </Button>
          <Button variant="primary" onClick={submit} loading={m.isPending}>
            {isNew ? 'Cadastrar motivo' : 'Publicar revisão'}
          </Button>
        </>
      }
    >
      <form className="lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); submit(); }}>
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={LABELS} />
        <MutationError error={isStale(m.error) ? m.error : null} onReload={() => { m.reset(); void qc.invalidateQueries({ queryKey: ['admin', 'reasons'] }); onClose(); }} />
        <div className="lf-grid-2">
          <TextField id={errors.id('code')} label="Código" required disabled={!isNew} hint={isNew ? 'Estável: não pode ser alterado depois.' : undefined} maxLength={40} className="lf-input--mono" value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value })} error={errors.error('code')} />
          <SelectField id={errors.id('category')} label="Categoria" required disabled={!isNew} value={form.category} onChange={(e) => setForm({ ...form, category: e.target.value as ReasonCategory })} options={Object.entries(reasonCategories).map(([value, label]) => ({ value, label }))} error={errors.error('category')} />
          <SelectField id={errors.id('severity')} label="Severidade" required value={String(form.severity)} onChange={(e) => setForm({ ...form, severity: Number(e.target.value) })} options={[1, 2, 3, 4, 5].map((n) => ({ value: String(n), label: `${n}${n === 1 ? ' (baixa)' : n === 5 ? ' (crítica)' : ''}` }))} error={errors.error('severity')} />
          <TextField id={errors.id('label')} label="Descrição interna" required maxLength={200} value={form.label} onChange={(e) => setForm({ ...form, label: e.target.value })} error={errors.error('label')} />
        </div>
        <Checkbox label="Visível para o cliente" hint="Exibe um texto próprio no portal e no rastreamento." checked={visible} onChange={(e) => setVisible(e.target.checked)} />
        {visible ? <TextField id={errors.id('publicLabel')} label="Texto para o cliente" required maxLength={200} value={form.publicLabel ?? ''} onChange={(e) => setForm({ ...form, publicLabel: e.target.value })} error={errors.error('publicLabel')} /> : null}
        <Checkbox label="Exige evidência" checked={form.requiresEvidence} onChange={(e) => setForm({ ...form, requiresEvidence: e.target.checked })} />
        <Checkbox label="Bloqueia o avanço da operação" checked={form.blocksProgress} onChange={(e) => setForm({ ...form, blocksProgress: e.target.checked })} />
        <Checkbox label="Motivo ativo" checked={form.active} onChange={(e) => setForm({ ...form, active: e.target.checked })} />
        <TextareaField id={errors.id('reason')} label="Motivo da alteração" required maxLength={1000} value={form.reason} onChange={(e) => setForm({ ...form, reason: e.target.value })} error={errors.error('reason')} />
        <button type="submit" hidden />
      </form>
    </Dialog>
  );
}

/** TL-25-03 · Motivos operacionais (`/admin/configuracoes/motivos`). */
export function ReasonsPage() {
  const perms = usePermissions();
  const canManage = perms.has('configuracoes.manage-reasons');
  const list = useListParams(['category', 'active'], { sort: 'code' });
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const [editing, setEditing] = useEditParam();
  const query = useQuery({
    queryKey: ['admin', 'reasons', list.page, list.pageSize, list.sort, list.q, list.filters],
    queryFn: ({ signal }) =>
      reasonsApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, q: list.q, category: list.filters.category, active: boolFilter(list.filters.active) }, signal),
    placeholderData: keepPreviousData,
  });
  const inList = editing && editing !== 'novo' ? query.data?.items.find((r) => r.id === editing) : undefined;
  const detail = useQuery({ queryKey: ['admin', 'reasons', 'detail', editing], queryFn: () => reasonsApi.get(editing ?? ''), enabled: Boolean(editing && editing !== 'novo' && !inList) });
  const toggle = useToggle<ReasonView>((r, reason) => reasonsApi.save(r.id, r.version, { ...toInput(r), active: !r.active, reason }), ['admin', 'reasons'], {
    on: 'Motivo reativado.',
    off: 'Motivo inativado.',
  });
  const columns: Column<ReasonView>[] = [
    { key: 'code', header: 'Código', sortKey: 'code', render: (r) => <code>{r.code}</code> },
    { key: 'category', header: 'Categoria', sortKey: 'category', render: (r) => reasonCategories[r.category] ?? r.category },
    { key: 'label', header: 'Descrição', wrap: true, render: (r) => r.label },
    { key: 'public', header: 'Cliente vê', wrap: true, muted: true, render: (r) => r.publicLabel ?? 'Não' },
    { key: 'severity', header: 'Severidade', sortKey: 'severity', align: 'right', render: (r) => r.severity },
    { key: 'flags', header: 'Regras', wrap: true, muted: true, render: (r) => [r.requiresEvidence && 'Exige evidência', r.blocksProgress && 'Bloqueia avanço'].filter(Boolean).join(' · ') || '—' },
    { key: 'rev', header: 'Revisão', align: 'right', render: (r) => r.revision },
    { key: 'status', header: 'Estado', render: (r) => <StatusBadge {...activeLabel(r.active)} /> },
    {
      key: 'actions',
      header: 'Ações',
      hideHeader: true,
      actions: true,
      render: (r) =>
        canManage ? (
          <span className="lf-row-actions">
            <Button size="sm" variant="ghost" onClick={() => setEditing(r.id)}>
              Editar<span className="lf-visually-hidden"> {r.code}</span>
            </Button>
            <Button size="sm" variant="ghost" onClick={() => toggle.setTarget(r)}>
              {r.active ? 'Inativar' : 'Reativar'}
              <span className="lf-visually-hidden"> {r.code}</span>
            </Button>
          </span>
        ) : null,
    },
  ];
  const formItem = inList ?? detail.data;
  const newButton = canManage ? (
    <Button variant="primary" onClick={() => setEditing('novo')}>
      Novo motivo
    </Button>
  ) : null;
  return (
    <div className="lf-page lf-cadastros">
      <PageHeader title="Motivos" crumbs={[{ label: 'Configurações', to: '/admin/configuracoes' }, { label: 'Motivos' }]} count={query.data?.total} actions={newButton} />
      <ConfigTabs />
      <ListBody
        query={query}
        search={<FilterSearch placeholder="Código ou descrição" value={search} onChange={setSearch} />}
        filters={
          <>
            <FilterSelect label="Categoria" value={list.filters.category ?? ''} onChange={(e) => list.update({ category: e.target.value })} placeholder="Todas" options={Object.entries(reasonCategories).map(([value, label]) => ({ value, label }))} />
            <FilterSelect label="Estado" value={list.filters.active ?? ''} onChange={(e) => list.update({ active: e.target.value })} placeholder="Todos" options={activeFilterOptions()} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Motivos', columns, rowKey: (r) => r.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum motivo cadastrado."
        emptyAction={newButton}
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      {canManage && editing === 'novo' ? <ReasonForm onClose={() => setEditing(null)} /> : null}
      {canManage && editing && editing !== 'novo' ? (
        formItem ? (
          <ReasonForm key={`${formItem.id}:${formItem.version}`} item={formItem} onClose={() => setEditing(null)} />
        ) : detail.isError ? (
          <Dialog open onClose={() => setEditing(null)} title="Motivo">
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
        title={toggle.target?.active ? 'Inativar motivo' : 'Reativar motivo'}
        confirmLabel={toggle.target?.active ? 'Inativar motivo' : 'Reativar motivo'}
        danger={toggle.target?.active}
        requireReason
        busy={toggle.m.isPending}
        error={<MutationError error={toggle.m.error} />}
      >
        {toggle.target?.active
          ? `${toggle.target.code} deixará de ser oferecido em novas ocorrências. Registros anteriores mantêm a revisão aplicada.`
          : `${toggle.target?.code ?? ''} voltará a ser oferecido em novas ocorrências.`}
      </ConfirmDialog>
    </div>
  );
}
