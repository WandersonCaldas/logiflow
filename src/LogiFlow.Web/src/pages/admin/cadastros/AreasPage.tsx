import { useState } from 'react';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { areasApi } from '../../../api/cadastros';
import type { AreaInput, AreaView } from '../../../api/cadastros-types';
import type { BranchView, Id } from '../../../api/types';
import { isApiError, isStale } from '../../../api/problem';
import { usePermissions } from '../../../auth/session';
import { Button } from '../../../components/Button';
import type { Column } from '../../../components/DataTable';
import { ConfirmDialog, Dialog } from '../../../components/Dialog';
import { EligibilityPanel } from '../../../components/EligibilityPanel';
import { Alert, ErrorState, StatusBadge } from '../../../components/feedback';
import { Checkbox, ErrorSummary, SelectField, TextField } from '../../../components/form';
import { FilterSearch, FilterSelect, ListBody, PageHeader } from '../../../components/Page';
import { useToast } from '../../../components/toast';
import { digitsOnly, formatCep } from '../../../lib/format';
import { activeLabel, UFS } from '../../../lib/labels';
import { useDebouncedSearch, useListParams } from '../../../lib/listParams';
import { useFormErrors } from '../../../lib/useFormErrors';
import { uuidv4 } from '../../../lib/uuid';
import { MutationError } from '../../shared/common';
import { activeFilterOptions, boolFilter, branchLabel, branchOptions, useBranches, useEditParam, useToggle } from './shared';

const FIELDS = ['branchId', 'uf', 'municipality', 'firstCep', 'lastCep'] as const;
const LABELS = { branchId: 'Filial', uf: 'UF', municipality: 'Município', firstCep: 'CEP inicial', lastCep: 'CEP final' };

export interface Overlap {
  area: AreaView;
  /** `tie`: mesmo comprimento (rejeitado); `nested`: uma contém a outra; `partial`: interseção parcial. */
  kind: 'tie' | 'nested' | 'partial';
}

/**
 * Prévia de sobreposição (RN-06-01) entre a faixa em edição e as faixas ativas da mesma filial: empate de
 * comprimento é erro; aninhadas ou de comprimentos distintos são permitidas e a menor faixa vence.
 */
export function overlapPreview(candidate: { id?: Id; firstCep: string; lastCep: string }, others: AreaView[]): Overlap[] {
  const a = Number(digitsOnly(candidate.firstCep));
  const b = Number(digitsOnly(candidate.lastCep));
  if (digitsOnly(candidate.firstCep).length !== 8 || digitsOnly(candidate.lastCep).length !== 8 || a > b) return [];
  const len = b - a;
  const out: Overlap[] = [];
  for (const o of others) {
    if (o.id === candidate.id || !o.active) continue;
    const x = Number(o.firstCep);
    const y = Number(o.lastCep);
    if (x > b || y < a) continue;
    const kind = y - x === len ? 'tie' : (x <= a && y >= b) || (a <= x && b >= y) ? 'nested' : 'partial';
    out.push({ area: o, kind });
  }
  return out;
}

export function validateArea(form: AreaInput, overlaps: Overlap[]): Record<string, string> {
  const e: Record<string, string> = {};
  if (!form.branchId) e.branchId = 'Escolha a filial.';
  if (!form.uf) e.uf = 'Escolha a UF.';
  if (!form.municipality.trim()) e.municipality = 'Informe o município.';
  if (form.firstCep.length !== 8) e.firstCep = 'Informe o CEP com 8 dígitos.';
  if (form.lastCep.length !== 8) e.lastCep = 'Informe o CEP com 8 dígitos.';
  else if (!e.firstCep && form.firstCep > form.lastCep) e.lastCep = 'O CEP final deve ser maior ou igual ao inicial.';
  if (form.active && overlaps.some((o) => o.kind === 'tie')) e.firstCep = 'A faixa empata em tamanho com outra faixa ativa da filial; ajuste os limites.';
  return e;
}

const range = (a: { firstCep: string; lastCep: string }) => `${formatCep(a.firstCep)} a ${formatCep(a.lastCep)}`;

export function OverlapList({ overlaps }: { overlaps: Overlap[] }) {
  if (overlaps.length === 0) return <p className="lf-hint">Nenhuma sobreposição com faixas ativas da filial.</p>;
  return (
    <div aria-live="polite">
      <p>
        <strong>Sobreposições com faixas ativas da filial</strong>
      </p>
      <ul className="lf-overlaps">
        {overlaps.map((o) => (
          <li key={o.area.id}>
            <StatusBadge {...(o.kind === 'tie' ? { label: 'Empate', tone: 'danger' as const } : { label: 'Permitida', tone: 'info' as const })} />
            <span>
              {range(o.area)} · {o.area.municipality}/{o.area.uf}
              {o.kind === 'tie' ? ' — mesmo tamanho: sem faixa vencedora, não pode ficar ativa.' : ' — a menor faixa vence.'}
            </span>
          </li>
        ))}
      </ul>
    </div>
  );
}

function AreaForm({ area, onClose, branches }: { area?: AreaView; onClose: () => void; branches: BranchView[] }) {
  const isNew = !area;
  const qc = useQueryClient();
  const toast = useToast();
  const [id] = useState(() => area?.id ?? uuidv4());
  const [form, setForm] = useState<AreaInput>(() =>
    area
      ? { branchId: area.branchId, uf: area.uf, municipality: area.municipality, firstCep: area.firstCep, lastCep: area.lastCep, active: area.active }
      : { branchId: '', uf: '', municipality: '', firstCep: '', lastCep: '', active: true },
  );
  const errors = useFormErrors('area', FIELDS);
  const peers = useQuery({
    queryKey: ['admin', 'areas', 'peers', form.branchId],
    queryFn: ({ signal }) => areasApi.list({ branchId: form.branchId, active: true, pageSize: 100, sort: 'firstCep' }, signal),
    enabled: Boolean(form.branchId),
  });
  const overlaps = overlapPreview({ id, firstCep: form.firstCep, lastCep: form.lastCep }, peers.data?.items ?? []);
  const m = useMutation({
    mutationFn: () => areasApi.save(id, area?.version, { ...form, municipality: form.municipality.trim() }),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ['admin', 'areas'] });
      toast.success(isNew ? 'Faixa cadastrada.' : 'Faixa salva.');
      onClose();
    },
    onError: (e) => {
      if (isApiError(e) && e.code === 'REFERENCIA_DUPLICADA') {
        errors.setLocal({ firstCep: e.message || 'A faixa empata com outra faixa ativa da filial.' });
        void qc.invalidateQueries({ queryKey: ['admin', 'areas', 'peers'] });
      } else if (isStale(e)) errors.clear();
      else errors.fromError(e);
    },
  });
  const submit = () => {
    if (errors.setLocal(validateArea(form, overlaps))) m.mutate();
  };
  return (
    <Dialog
      open
      onClose={onClose}
      variant="wide"
      title={isNew ? 'Nova faixa de CEP' : 'Editar faixa de CEP'}
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={m.isPending}>
            Cancelar
          </Button>
          <Button variant="primary" onClick={submit} loading={m.isPending}>
            {isNew ? 'Cadastrar faixa' : 'Salvar'}
          </Button>
        </>
      }
    >
      <form className="lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); submit(); }}>
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={LABELS} />
        <MutationError error={isStale(m.error) ? m.error : null} onReload={() => { m.reset(); void qc.invalidateQueries({ queryKey: ['admin', 'areas'] }); onClose(); }} />
        <div className="lf-grid-2">
          <SelectField id={errors.id('branchId')} label="Filial" required value={form.branchId} onChange={(e) => setForm({ ...form, branchId: e.target.value })} placeholder="Selecione" options={branchOptions(branches, area ? [area.branchId] : [])} error={errors.error('branchId')} />
          <SelectField id={errors.id('uf')} label="UF" required value={form.uf} onChange={(e) => setForm({ ...form, uf: e.target.value })} placeholder="Selecione" options={UFS.map((u) => ({ value: u, label: u }))} error={errors.error('uf')} />
          <TextField id={errors.id('municipality')} label="Município" required maxLength={200} value={form.municipality} onChange={(e) => setForm({ ...form, municipality: e.target.value })} error={errors.error('municipality')} />
          <TextField id={errors.id('firstCep')} label="CEP inicial" required inputMode="numeric" value={formatCep(form.firstCep)} onChange={(e) => setForm({ ...form, firstCep: digitsOnly(e.target.value, 8) })} error={errors.error('firstCep')} />
          <TextField id={errors.id('lastCep')} label="CEP final" required inputMode="numeric" value={formatCep(form.lastCep)} onChange={(e) => setForm({ ...form, lastCep: digitsOnly(e.target.value, 8) })} error={errors.error('lastCep')} />
        </div>
        <Checkbox label="Faixa ativa" hint="Somente faixas ativas determinam a cobertura." checked={form.active} onChange={(e) => setForm({ ...form, active: e.target.checked })} />
        {form.branchId ? peers.isError ? <ErrorState error={peers.error} onRetry={() => void peers.refetch()} /> : <OverlapList overlaps={overlaps} /> : null}
        <button type="submit" hidden />
      </form>
    </Dialog>
  );
}

function CoverageDialog({ onClose }: { onClose: () => void }) {
  return (
    <Dialog
      open
      onClose={onClose}
      variant="wide"
      title="Consultar cobertura"
      description="Consulta sem efeito: verifica cobertura, restrições do serviço e janela informada."
      footer={
        <Button variant="secondary" onClick={onClose}>
          Fechar
        </Button>
      }
    >
      <EligibilityPanel portal="admin" />
    </Dialog>
  );
}

/** TL-06-01 · Áreas de cobertura por faixa de CEP (`/admin/cadastros/areas`). */
export function AreasPage() {
  const perms = usePermissions();
  const canManage = perms.has('servicos.manage-areas');
  const list = useListParams(['branchId', 'uf', 'active'], { sort: 'firstCep' });
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const [editing, setEditing] = useEditParam();
  const [consult, setConsult] = useState(false);
  const branches = useBranches();
  const query = useQuery({
    queryKey: ['admin', 'areas', list.page, list.pageSize, list.sort, list.q, list.filters],
    queryFn: ({ signal }) =>
      areasApi.list(
        { page: list.page, pageSize: list.pageSize, sort: list.sort, q: list.q, branchId: list.filters.branchId, uf: list.filters.uf, active: boolFilter(list.filters.active) },
        signal,
      ),
    placeholderData: keepPreviousData,
  });
  const inList = editing && editing !== 'novo' ? query.data?.items.find((a) => a.id === editing) : undefined;
  const detail = useQuery({ queryKey: ['admin', 'areas', 'detail', editing], queryFn: () => areasApi.get(editing ?? ''), enabled: Boolean(editing && editing !== 'novo' && !inList) });
  const toggle = useToggle<AreaView>(
    (a) => areasApi.save(a.id, a.version, { branchId: a.branchId, uf: a.uf, municipality: a.municipality, firstCep: a.firstCep, lastCep: a.lastCep, active: !a.active }),
    ['admin', 'areas'],
    { on: 'Faixa reativada.', off: 'Faixa inativada.' },
  );
  const columns: Column<AreaView>[] = [
    { key: 'range', header: 'Faixa de CEP', sortKey: 'firstCep', render: (a) => <code>{range(a)}</code> },
    { key: 'municipality', header: 'Município', sortKey: 'municipality', wrap: true, render: (a) => `${a.municipality}/${a.uf}` },
    { key: 'branch', header: 'Filial', wrap: true, render: (a) => branchLabel(branches.data, a.branchId) },
    { key: 'size', header: 'CEPs', align: 'right', muted: true, render: (a) => (Number(a.lastCep) - Number(a.firstCep) + 1).toLocaleString('pt-BR') },
    { key: 'status', header: 'Estado', sortKey: 'active', render: (a) => <StatusBadge {...activeLabel(a.active)} /> },
    {
      key: 'actions',
      header: 'Ações',
      hideHeader: true,
      actions: true,
      render: (a) =>
        canManage ? (
          <span className="lf-row-actions">
            <Button size="sm" variant="ghost" onClick={() => setEditing(a.id)}>
              Editar<span className="lf-visually-hidden"> faixa {range(a)}</span>
            </Button>
            <Button size="sm" variant="ghost" onClick={() => toggle.setTarget(a)}>
              {a.active ? 'Inativar' : 'Reativar'}
              <span className="lf-visually-hidden"> faixa {range(a)}</span>
            </Button>
          </span>
        ) : null,
    },
  ];
  const formArea = inList ?? detail.data;
  const tieOnReactivate = isApiError(toggle.m.error) && toggle.m.error.code === 'REFERENCIA_DUPLICADA';
  const newButton = canManage ? (
    <Button variant="primary" onClick={() => setEditing('novo')}>
      Nova faixa
    </Button>
  ) : null;
  return (
    <div className="lf-page lf-cadastros">
      <PageHeader
        title="Áreas de cobertura"
        crumbs={[{ label: 'Cadastros' }, { label: 'Áreas' }]}
        count={query.data?.total}
        description="Faixas de CEP atendidas por filial. Em faixas sobrepostas, a menor vence."
        actions={
          <>
            {perms.has('servicos.check') ? (
              <Button variant="secondary" onClick={() => setConsult(true)}>
                Consultar cobertura
              </Button>
            ) : null}
            {newButton}
          </>
        }
      />
      <ListBody
        query={query}
        search={<FilterSearch placeholder="Município ou CEP" value={search} onChange={setSearch} />}
        filters={
          <>
            <FilterSelect label="Filial" value={list.filters.branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={(branches.data ?? []).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} />
            <FilterSelect label="UF" value={list.filters.uf ?? ''} onChange={(e) => list.update({ uf: e.target.value })} placeholder="Todas" options={UFS.map((u) => ({ value: u, label: u }))} />
            <FilterSelect label="Estado" value={list.filters.active ?? ''} onChange={(e) => list.update({ active: e.target.value })} placeholder="Todas" options={activeFilterOptions(true)} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Faixas de CEP', columns, rowKey: (a) => a.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhuma faixa de CEP cadastrada."
        emptyAction={newButton}
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      {canManage && editing === 'novo' ? <AreaForm onClose={() => setEditing(null)} branches={branches.data ?? []} /> : null}
      {canManage && editing && editing !== 'novo' ? (
        formArea ? (
          <AreaForm key={`${formArea.id}:${formArea.version}`} area={formArea} onClose={() => setEditing(null)} branches={branches.data ?? []} />
        ) : detail.isError ? (
          <Dialog open onClose={() => setEditing(null)} title="Faixa de CEP">
            <ErrorState error={detail.error} />
          </Dialog>
        ) : null
      ) : null}
      {consult ? <CoverageDialog onClose={() => setConsult(false)} /> : null}
      <ConfirmDialog
        open={toggle.target !== undefined}
        onCancel={() => {
          toggle.setTarget(undefined);
          toggle.m.reset();
        }}
        onConfirm={(reason) => toggle.target && toggle.m.mutate({ item: toggle.target, reason })}
        title={toggle.target?.active ? 'Inativar faixa' : 'Reativar faixa'}
        confirmLabel={toggle.target?.active ? 'Inativar faixa' : 'Reativar faixa'}
        danger={toggle.target?.active}
        busy={toggle.m.isPending}
        error={
          tieOnReactivate ? (
            <Alert tone="danger" role="alert">
              A faixa empata em tamanho com outra faixa ativa da filial. Edite os limites antes de reativar.
            </Alert>
          ) : (
            <MutationError error={toggle.m.error} />
          )
        }
      >
        {toggle.target?.active
          ? `A faixa ${range(toggle.target)} deixará de determinar a cobertura de novos pedidos.`
          : `A faixa ${toggle.target ? range(toggle.target) : ''} voltará a determinar a cobertura.`}
      </ConfirmDialog>
    </div>
  );
}
