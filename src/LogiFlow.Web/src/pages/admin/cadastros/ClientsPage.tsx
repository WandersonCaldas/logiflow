import { useState } from 'react';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { clientsApi } from '../../../api/cadastros';
import type { BillingTrigger, ClientInput, ClientRecord } from '../../../api/cadastros-types';
import type { BranchView } from '../../../api/types';
import { isStale } from '../../../api/problem';
import { usePermissions } from '../../../auth/session';
import { Button, ButtonLink } from '../../../components/Button';
import type { Column } from '../../../components/DataTable';
import { ConfirmDialog, Dialog } from '../../../components/Dialog';
import { Alert, ErrorState, StatusBadge } from '../../../components/feedback';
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
  AddressFieldset,
  addressFields,
  addressLabels,
  boolFilter,
  BranchChecks,
  branchLabel,
  checkAddress,
  emptyAddr,
  EMAIL,
  toAddress,
  useBranches,
  useEditParam,
  useToggle,
} from './shared';

const FIELDS = ['code', 'name', 'taxId', 'billingEmail', 'branchIds', 'defaultBranchId', 'billingTrigger', 'reason', ...addressFields('billingAddress')] as const;
const LABELS: Record<string, string> = {
  code: 'Código',
  name: 'Nome',
  taxId: 'CNPJ/CPF',
  billingEmail: 'E-mail de cobrança',
  branchIds: 'Filiais',
  defaultBranchId: 'Filial padrão',
  billingTrigger: 'Condição de cobrança',
  reason: 'Motivo',
  ...addressLabels('billingAddress', 'Endereço de cobrança'),
};

export const billingTriggerLabels: Record<BillingTrigger, string> = { accept: 'No aceite da encomenda', completion: 'Na conclusão (desfecho)' };

/** Regras locais do editor (RN-04-01): filiais, filial padrão entre elas, endereço e e-mail. */
export function validateClient(form: ClientInput, reasonRequired: boolean): Record<string, string> {
  const e = checkAddress(form.billingAddress, 'billingAddress');
  if (!form.code.trim()) e.code = 'Informe o código.';
  if (!form.name.trim()) e.name = 'Informe o nome.';
  if (form.billingEmail && !EMAIL.test(form.billingEmail.trim())) e.billingEmail = 'Informe um e-mail válido.';
  if (form.branchIds.length === 0) e.branchIds = 'Escolha ao menos uma filial.';
  if (!form.defaultBranchId) e.defaultBranchId = 'Escolha a filial padrão.';
  else if (!form.branchIds.includes(form.defaultBranchId)) e.defaultBranchId = 'A filial padrão precisa estar entre as filiais do cliente.';
  if (reasonRequired && !form.reason?.trim()) e.reason = 'Informe o motivo da inativação ou do bloqueio do portal.';
  return e;
}

function toInput(c: ClientRecord): ClientInput {
  return {
    code: c.code,
    name: c.name,
    taxId: c.taxId,
    billingEmail: c.billingEmail,
    billingAddress: c.billingAddress ?? emptyAddr,
    branchIds: c.branchIds,
    defaultBranchId: c.defaultBranchId ?? '',
    active: c.active,
    billingTrigger: c.billingTrigger,
    portalEnabled: c.portalEnabled,
  };
}

export function ClientForm({ client, onClose, branches }: { client?: ClientRecord; onClose: () => void; branches: BranchView[] }) {
  const isNew = !client;
  const qc = useQueryClient();
  const toast = useToast();
  const perms = usePermissions();
  const [id] = useState(() => client?.id ?? uuidv4());
  const [form, setForm] = useState<ClientInput>(() =>
    client
      ? toInput(client)
      : { code: '', name: '', billingAddress: emptyAddr, branchIds: [], defaultBranchId: '', active: true, portalEnabled: false },
  );
  const [portalOpened, setPortalOpened] = useState(false);
  const errors = useFormErrors('cliente', FIELDS);
  const reasonRequired = Boolean(client && ((client.active && !form.active) || (client.portalEnabled && !form.portalEnabled)));
  const save = useMutation({
    mutationFn: () =>
      clientsApi.save(id, client?.version, {
        ...form,
        code: form.code.trim(),
        name: form.name.trim(),
        taxId: form.taxId?.trim() || undefined,
        billingEmail: form.billingEmail?.trim() || undefined,
        billingTrigger: form.billingTrigger || undefined,
        billingAddress: toAddress(form.billingAddress),
        reason: form.reason?.trim() || undefined,
      }),
    onSuccess: (saved) => {
      void qc.invalidateQueries({ queryKey: ['admin', 'clients'] });
      const opened = saved.portalEnabled && !client?.portalEnabled;
      if (opened && perms.has('acesso.provision-client')) {
        toast.success(isNew ? 'Cliente cadastrado.' : 'Cliente salvo.');
        setPortalOpened(true);
        return;
      }
      toast.success(isNew ? 'Cliente cadastrado.' : 'Cliente salvo.');
      onClose();
    },
    onError: (e) => (isStale(e) ? errors.clear() : errors.fromError(e)),
  });
  const submit = () => {
    if (errors.setLocal(validateClient(form, reasonRequired))) save.mutate();
  };
  const selected = branches.filter((b) => form.branchIds.includes(b.id));
  return (
    <Dialog
      open
      onClose={onClose}
      variant="wide"
      title={isNew ? 'Novo cliente' : `Editar cliente ${client.code}`}
      busy={save.isPending}
      footer={
        portalOpened ? (
          <>
            <Button variant="secondary" onClick={onClose}>
              Concluir
            </Button>
            <ButtonLink variant="primary" to={`/admin/cadastros/clientes/${id}/acesso`}>
              Convidar administrador do cliente
            </ButtonLink>
          </>
        ) : (
          <>
            <Button variant="secondary" onClick={onClose} disabled={save.isPending}>
              Cancelar
            </Button>
            <Button variant="primary" onClick={submit} loading={save.isPending}>
              {isNew ? 'Cadastrar cliente' : 'Salvar'}
            </Button>
          </>
        )
      }
    >
      {portalOpened ? (
        <Alert tone="success" title="Portal do cliente habilitado." role="status">
          Emita o convite do administrador inicial do cliente para concluir o acesso ao portal.
        </Alert>
      ) : (
        <form className="lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); submit(); }}>
          <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={LABELS} />
          <MutationError error={isStale(save.error) ? save.error : null} onReload={() => { save.reset(); void qc.invalidateQueries({ queryKey: ['admin', 'clients'] }); onClose(); }} />
          <fieldset className="lf-form-section">
            <legend>Identificação</legend>
            <div className="lf-grid-2">
              <TextField id={errors.id('code')} label="Código" hint="Único na empresa." required maxLength={40} className="lf-input--mono" value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value })} error={errors.error('code')} />
              <TextField id={errors.id('name')} label="Nome" required maxLength={200} value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} error={errors.error('name')} />
              <TextField id={errors.id('taxId')} label="CNPJ ou CPF" hint="Opcional." maxLength={20} value={form.taxId ?? ''} onChange={(e) => setForm({ ...form, taxId: e.target.value })} error={errors.error('taxId')} />
              <TextField id={errors.id('billingEmail')} label="E-mail de cobrança" type="email" maxLength={254} value={form.billingEmail ?? ''} onChange={(e) => setForm({ ...form, billingEmail: e.target.value })} error={errors.error('billingEmail')} />
              <SelectField
                id={errors.id('billingTrigger')}
                label="Condição de cobrança"
                hint="Vazio segue a política da empresa."
                value={form.billingTrigger ?? ''}
                onChange={(e) => setForm({ ...form, billingTrigger: (e.target.value || undefined) as BillingTrigger | undefined })}
                placeholder="Política da empresa"
                options={Object.entries(billingTriggerLabels).map(([value, label]) => ({ value, label }))}
                error={errors.error('billingTrigger')}
              />
            </div>
          </fieldset>
          <fieldset className="lf-form-section">
            <legend>Atendimento</legend>
            <div className="lf-stack">
              <BranchChecks
                id={errors.id('branchIds')}
                branches={branches}
                value={form.branchIds}
                onChange={(ids) => setForm({ ...form, branchIds: ids, defaultBranchId: ids.includes(form.defaultBranchId) ? form.defaultBranchId : (ids[0] ?? '') })}
                error={errors.error('branchIds')}
                legend="Filiais autorizadas"
              />
              <SelectField
                id={errors.id('defaultBranchId')}
                label="Filial padrão"
                required
                value={form.defaultBranchId}
                onChange={(e) => setForm({ ...form, defaultBranchId: e.target.value })}
                placeholder="Selecione"
                options={selected.map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))}
                error={errors.error('defaultBranchId')}
              />
            </div>
          </fieldset>
          <AddressFieldset prefix="billingAddress" legend="Endereço de cobrança" value={form.billingAddress} onChange={(billingAddress) => setForm({ ...form, billingAddress })} errors={errors} />
          <fieldset className="lf-form-section">
            <legend>Portal e situação</legend>
            <div className="lf-stack">
              <Checkbox
                label="Portal do cliente habilitado"
                hint="Habilitar abre o convite do administrador inicial. Desabilitar revoga as sessões do cliente e suspende sua escrita."
                checked={form.portalEnabled}
                onChange={(e) => setForm({ ...form, portalEnabled: e.target.checked })}
              />
              <Checkbox
                label="Cliente ativo"
                hint="Inativo continua visível para rastreamento e baixa financeira autorizada, mas não recebe novos pedidos."
                checked={form.active}
                onChange={(e) => setForm({ ...form, active: e.target.checked })}
              />
              {reasonRequired ? (
                <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} value={form.reason ?? ''} onChange={(e) => setForm({ ...form, reason: e.target.value })} error={errors.error('reason')} />
              ) : null}
            </div>
          </fieldset>
          <button type="submit" hidden />
        </form>
      )}
    </Dialog>
  );
}

/** TL-04-01 · Clientes (`/admin/cadastros/clientes`). */
export function ClientsPage() {
  const perms = usePermissions();
  const canManage = perms.has('clientes.manage');
  const list = useListParams(['branchId', 'active'], { sort: 'code' });
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const [editing, setEditing] = useEditParam();
  const branches = useBranches();
  const query = useQuery({
    queryKey: ['admin', 'clients', list.page, list.pageSize, list.sort, list.q, list.filters],
    queryFn: ({ signal }) =>
      clientsApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, q: list.q, branchId: list.filters.branchId, active: boolFilter(list.filters.active) }, signal),
    placeholderData: keepPreviousData,
  });
  const inList = editing && editing !== 'novo' ? query.data?.items.find((c) => c.id === editing) : undefined;
  const detail = useQuery({ queryKey: ['admin', 'clients', 'detail', editing], queryFn: () => clientsApi.get(editing ?? ''), enabled: Boolean(editing && editing !== 'novo' && !inList) });
  const toggle = useToggle<ClientRecord>(
    (c, reason) => clientsApi.save(c.id, c.version, { ...toInput(c), billingAddress: c.billingAddress ?? emptyAddr, active: !c.active, reason }),
    ['admin', 'clients'],
    { on: 'Cliente reativado.', off: 'Cliente inativado.' },
  );

  const columns: Column<ClientRecord>[] = [
    { key: 'code', header: 'Código', sortKey: 'code', render: (c) => <code>{c.code}</code> },
    { key: 'name', header: 'Nome', sortKey: 'name', wrap: true, render: (c) => c.name },
    { key: 'branch', header: 'Filial padrão', wrap: true, render: (c) => branchLabel(branches.data, c.defaultBranchId) },
    { key: 'contact', header: 'Contato de cobrança', wrap: true, muted: true, render: (c) => c.billingEmail ?? '—' },
    { key: 'portal', header: 'Portal', render: (c) => <StatusBadge {...(c.portalEnabled ? { label: 'Habilitado', tone: 'info' as const } : { label: 'Desabilitado', tone: 'neutral' as const })} /> },
    { key: 'status', header: 'Estado', sortKey: 'active', render: (c) => <StatusBadge {...activeLabel(c.active)} /> },
    {
      key: 'actions',
      header: 'Ações',
      hideHeader: true,
      actions: true,
      render: (c) => (
        <span className="lf-row-actions">
          {perms.has('clientes.read-recipients') ? (
            <ButtonLink size="sm" variant="ghost" to={`/admin/cadastros/destinatarios?clientId=${c.id}`}>
              Destinatários<span className="lf-visually-hidden"> de {c.code}</span>
            </ButtonLink>
          ) : null}
          {c.portalEnabled && c.active && perms.has('acesso.provision-client') ? (
            <ButtonLink size="sm" variant="ghost" to={`/admin/cadastros/clientes/${c.id}/acesso`}>
              Acesso<span className="lf-visually-hidden"> ao portal de {c.code}</span>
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

  const formClient = inList ?? detail.data;
  return (
    <div className="lf-page lf-cadastros">
      <PageHeader
        title="Clientes"
        crumbs={[{ label: 'Cadastros' }, { label: 'Clientes' }]}
        count={query.data?.total}
        actions={canManage ? <Button variant="primary" onClick={() => setEditing('novo')}>Novo cliente</Button> : null}
      />
      <ListBody
        query={query}
        search={<FilterSearch placeholder="Código ou nome" value={search} onChange={setSearch} />}
        filters={
          <>
            <FilterSelect label="Filial" value={list.filters.branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={(branches.data ?? []).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} />
            <FilterSelect label="Estado" value={list.filters.active ?? ''} onChange={(e) => list.update({ active: e.target.value })} placeholder="Todos" options={activeFilterOptions()} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Clientes', columns, rowKey: (c) => c.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum cliente cadastrado."
        emptyAction={canManage ? <Button variant="primary" onClick={() => setEditing('novo')}>Novo cliente</Button> : null}
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      {editing === 'novo' && canManage ? <ClientForm onClose={() => setEditing(null)} branches={branches.data ?? []} /> : null}
      {editing && editing !== 'novo' && canManage ? (
        formClient ? (
          <ClientForm key={`${formClient.id}:${formClient.version}`} client={formClient} onClose={() => setEditing(null)} branches={branches.data ?? []} />
        ) : detail.isError ? (
          <Dialog open onClose={() => setEditing(null)} title="Cliente">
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
        title={toggle.target?.active ? 'Inativar cliente' : 'Reativar cliente'}
        confirmLabel={toggle.target?.active ? 'Inativar cliente' : 'Reativar cliente'}
        danger={toggle.target?.active}
        requireReason
        busy={toggle.m.isPending}
        error={<MutationError error={toggle.m.error} />}
      >
        {toggle.target?.active
          ? `${toggle.target.code} · ${toggle.target.name} deixará de receber novos pedidos e terá as sessões do portal revogadas. Rastreamento, histórico e baixa financeira continuam disponíveis.`
          : `${toggle.target?.code ?? ''} voltará a receber novos pedidos.`}
      </ConfirmDialog>
    </div>
  );
}
