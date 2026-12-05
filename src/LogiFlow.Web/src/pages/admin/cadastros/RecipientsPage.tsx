import type { ReactNode } from 'react';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { bookApi, clientsApi, recipientsApi } from '../../../api/cadastros';
import type { RecipientView } from '../../../api/cadastros-types';
import { usePermissions } from '../../../auth/session';
import { Button } from '../../../components/Button';
import type { Column } from '../../../components/DataTable';
import { ConfirmDialog, Dialog } from '../../../components/Dialog';
import { EmptyState, ErrorState, StatusBadge } from '../../../components/feedback';
import { FilterSearch, FilterSelect, ListBody, PageHeader } from '../../../components/Page';
import { activeLabel } from '../../../lib/labels';
import { useDebouncedSearch, useListParams } from '../../../lib/listParams';
import { MutationError } from '../../shared/common';
import { RecipientEditor } from './RecipientEditor';
import { activeFilterOptions, boolFilter, formatAddress, useEditParam, useToggle } from './shared';

function defaultAddress(r: RecipientView) {
  return r.addresses.find((a) => a.id === r.defaultAddressId);
}

function recipientColumns(actions: (r: RecipientView) => ReactNode): Column<RecipientView>[] {
  return [
    { key: 'name', header: 'Nome', sortKey: 'name', wrap: true, render: (r) => r.name },
    { key: 'ref', header: 'Referência', muted: true, render: (r) => (r.externalRef ? <code>{r.externalRef}</code> : '—') },
    { key: 'contact', header: 'Contato', wrap: true, muted: true, render: (r) => [r.phone, r.email].filter(Boolean).join(' · ') || '—' },
    { key: 'address', header: 'Endereço padrão', wrap: true, render: (r) => formatAddress(defaultAddress(r)?.address) },
    { key: 'count', header: 'Endereços', align: 'right', render: (r) => r.addresses.filter((a) => a.active).length },
    { key: 'status', header: 'Estado', sortKey: 'active', render: (r) => <StatusBadge {...activeLabel(r.active)} /> },
    { key: 'actions', header: 'Ações', hideHeader: true, actions: true, render: actions },
  ];
}

/** Lista e editor de destinatários compartilhados entre a administração e o portal do cliente. */
function RecipientList({ portal, clientId, clientLabel }: { portal: 'admin' | 'client'; clientId?: string; clientLabel?: string }) {
  const perms = usePermissions();
  const canManage = portal === 'admin' ? perms.has('clientes.manage-recipients') : perms.has('clientes.manage-book');
  const list = useListParams(portal === 'admin' ? ['clientId', 'active'] : ['active'], { sort: 'name' });
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const [editing, setEditing] = useEditParam();
  const base = portal === 'admin' ? ['admin', 'recipients', clientId] : ['client', 'book'];
  const query = useQuery({
    queryKey: [...base, list.page, list.pageSize, list.sort, list.q, list.filters.active],
    queryFn: ({ signal }) => {
      const f = { page: list.page, pageSize: list.pageSize, sort: list.sort, q: list.q, active: boolFilter(list.filters.active) };
      return portal === 'admin' ? recipientsApi.list({ ...f, clientId }, signal) : bookApi.list(f, signal);
    },
    placeholderData: keepPreviousData,
  });
  const inList = editing && editing !== 'novo' ? query.data?.items.find((r) => r.id === editing) : undefined;
  const detail = useQuery({
    queryKey: [...base, 'detail', editing],
    queryFn: () => (portal === 'admin' ? recipientsApi.get(editing ?? '') : bookApi.get(editing ?? '')),
    enabled: Boolean(editing && editing !== 'novo' && !inList),
  });
  const save = (id: string, version: number | undefined, body: Parameters<typeof bookApi.save>[2]) =>
    portal === 'admin' ? recipientsApi.save(id, version, { ...body, clientId: clientId ?? '' }) : bookApi.save(id, version, body);
  const toggle = useToggle<RecipientView>(
    (r) =>
      save(r.id, r.version, {
        name: r.name,
        externalRef: r.externalRef,
        phone: r.phone,
        email: r.email,
        addresses: r.addresses,
        defaultAddressId: r.defaultAddressId,
        active: !r.active,
      }),
    base,
    { on: 'Destinatário reativado.', off: 'Destinatário inativado.' },
  );
  const columns = recipientColumns((r) =>
    canManage ? (
      <span className="lf-row-actions">
        <Button size="sm" variant="ghost" onClick={() => setEditing(r.id)}>
          Editar<span className="lf-visually-hidden"> {r.name}</span>
        </Button>
        <Button size="sm" variant="ghost" onClick={() => toggle.setTarget(r)}>
          {r.active ? 'Inativar' : 'Reativar'}
          <span className="lf-visually-hidden"> {r.name}</span>
        </Button>
      </span>
    ) : null,
  );
  const formRecipient = inList ?? detail.data;
  const newButton = canManage ? (
    <Button variant="primary" onClick={() => setEditing('novo')}>
      Novo destinatário
    </Button>
  ) : null;
  return (
    <>
      <ListBody
        query={query}
        search={<FilterSearch placeholder="Nome, referência ou contato" value={search} onChange={setSearch} />}
        filters={<FilterSelect label="Estado" value={list.filters.active ?? ''} onChange={(e) => list.update({ active: e.target.value })} placeholder="Todos" options={activeFilterOptions()} />}
        activeFilters={list.filters.active ? 1 : 0}
        table={{ caption: portal === 'admin' ? `Destinatários de ${clientLabel ?? 'cliente'}` : 'Agenda de destinatários', columns, rowKey: (r) => r.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum destinatário cadastrado."
        emptyText="Cadastre destinatários para reutilizá-los nos pedidos."
        emptyAction={newButton}
        filtered={Boolean(list.rawQ) || Boolean(list.filters.active)}
        onClearFilters={() => list.update({ q: undefined, active: undefined })}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      {canManage && editing === 'novo' ? <RecipientEditor onClose={() => setEditing(null)} save={save} invalidate={base} clientLabel={clientLabel} /> : null}
      {canManage && editing && editing !== 'novo' ? (
        formRecipient ? (
          <RecipientEditor key={`${formRecipient.id}:${formRecipient.version}`} recipient={formRecipient} onClose={() => setEditing(null)} save={save} invalidate={base} clientLabel={clientLabel} />
        ) : detail.isError ? (
          <Dialog open onClose={() => setEditing(null)} title="Destinatário">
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
        title={toggle.target?.active ? 'Inativar destinatário' : 'Reativar destinatário'}
        confirmLabel={toggle.target?.active ? 'Inativar destinatário' : 'Reativar destinatário'}
        danger={toggle.target?.active}
        busy={toggle.m.isPending}
        error={<MutationError error={toggle.m.error} />}
      >
        {toggle.target?.active
          ? `${toggle.target.name} deixará de aparecer para novos pedidos. Pedidos existentes e histórico não mudam.`
          : `${toggle.target?.name ?? ''} voltará a aparecer para novos pedidos.`}
      </ConfirmDialog>
    </>
  );
}

/** TL-04-02 · Destinatários por cliente (`/admin/cadastros/destinatarios?clientId=`). */
export function RecipientsPage() {
  const perms = usePermissions();
  const list = useListParams(['clientId']);
  const clientId = list.filters.clientId;
  const clients = useQuery({
    queryKey: ['admin', 'clients', 'options'],
    queryFn: ({ signal }) => clientsApi.list({ pageSize: 100, sort: 'code' }, signal),
    select: (p) => p.items,
    enabled: perms.has('clientes.read'),
    staleTime: 60_000,
  });
  const [, setEditing] = useEditParam();
  const client = clients.data?.find((c) => c.id === clientId);
  const clientLabel = client ? `${client.code} · ${client.name}` : undefined;
  return (
    <div className="lf-page lf-cadastros">
      <PageHeader
        title="Destinatários"
        crumbs={[{ label: 'Cadastros' }, { label: 'Destinatários' }]}
        description="Agenda de destinatários e endereços de cada cliente."
        actions={
          clientId && perms.has('clientes.manage-recipients') ? (
            <Button variant="primary" onClick={() => setEditing('novo')}>
              Novo destinatário
            </Button>
          ) : null
        }
      />
      <div className="lf-panel lf-row">
        <FilterSelect
          label="Cliente"
          value={clientId ?? ''}
          onChange={(e) => list.update({ clientId: e.target.value, q: undefined, active: undefined, editar: undefined })}
          placeholder="Selecione"
          options={(clients.data ?? []).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))}
        />
      </div>
      {clients.isError ? <ErrorState error={clients.error} onRetry={() => void clients.refetch()} /> : null}
      {clientId ? (
        <RecipientList key={clientId} portal="admin" clientId={clientId} clientLabel={clientLabel} />
      ) : (
        <EmptyState title="Escolha um cliente.">Os destinatários pertencem a um cliente; selecione-o para ver e editar a agenda.</EmptyState>
      )}
    </div>
  );
}

/** TL-04-03 · Agenda de destinatários do cliente (`/cliente/destinatarios`). */
export function BookPage() {
  const perms = usePermissions();
  const canManage = perms.has('clientes.manage-book');
  const [, setEditing] = useEditParam();
  return (
    <div className="lf-page lf-cadastros">
      <PageHeader
        title="Destinatários"
        crumbs={[{ label: 'Cadastros' }, { label: 'Destinatários' }]}
        description="Destinatários e endereços reutilizáveis nos seus pedidos."
        actions={
          canManage ? (
            <Button variant="primary" onClick={() => setEditing('novo')}>
              Novo destinatário
            </Button>
          ) : null
        }
      />
      <RecipientList portal="client" />
    </div>
  );
}
