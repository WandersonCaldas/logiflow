import { useState } from 'react';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { adminAccessApi } from '../../api/endpoints';
import type { InvitationView } from '../../api/types';
import { usePermissions } from '../../auth/session';
import { Button } from '../../components/Button';
import type { Column } from '../../components/DataTable';
import { ConfirmDialog } from '../../components/Dialog';
import { StatusBadge } from '../../components/feedback';
import { FilterSelect, ListBody, PageHeader } from '../../components/Page';
import { useToast } from '../../components/toast';
import { formatDateTime } from '../../lib/format';
import { invitationStatus } from '../../lib/labels';
import { useListParams } from '../../lib/listParams';
import { MutationError } from '../shared/common';
import { AccessTabs, roleName, useAdminRoles } from './access-shared';
import { InviteUserDialog } from './UsersPage';

const FILTERS = ['status'] as const;

export const invitationStatusOptions = Object.entries(invitationStatus).map(([value, s]) => ({ value, label: s.label }));

/** Convites internos pendentes e revogados (EP-02-30), revogação com motivo (EP-02-28). */
export function InvitationsPage() {
  const perms = usePermissions();
  const list = useListParams(FILTERS);
  const roles = useAdminRoles();
  const qc = useQueryClient();
  const toast = useToast();
  const [inviting, setInviting] = useState(false);
  const [target, setTarget] = useState<InvitationView>();

  const query = useQuery({
    queryKey: ['admin', 'invitations', list.page, list.pageSize, list.sort, list.filters],
    queryFn: ({ signal }) => adminAccessApi.listInvitations({ page: list.page, pageSize: list.pageSize, sort: list.sort, ...list.filters }, signal),
    placeholderData: keepPreviousData,
  });

  const revoke = useMutation({
    mutationFn: ({ id, reason }: { id: string; reason: string }) => adminAccessApi.revokeInvitation(id, reason),
    onSuccess: () => {
      toast.success('Convite revogado.');
      setTarget(undefined);
      void qc.invalidateQueries({ queryKey: ['admin', 'invitations'] });
    },
  });

  const columns: Column<InvitationView>[] = [
    { key: 'email', header: 'E-mail', wrap: true, render: (i) => i.email },
    { key: 'role', header: 'Perfil', render: (i) => roleName(roles.data, i.roleId) },
    { key: 'status', header: 'Situação', render: (i) => <StatusBadge {...invitationStatus[i.status]} /> },
    { key: 'expires', header: 'Expira em', muted: true, render: (i) => formatDateTime(i.expiresAt) },
    {
      key: 'actions',
      header: 'Ações',
      hideHeader: true,
      actions: true,
      render: (i) =>
        i.status === 'pending' ? (
          <Button size="sm" variant="ghost" onClick={() => setTarget(i)}>
            Revogar
          </Button>
        ) : null,
    },
  ];

  return (
    <div className="lf-page">
      <PageHeader
        title="Usuários e perfis"
        crumbs={[{ label: 'Administração' }, { label: 'Usuários e perfis', to: '/admin/acessos/usuarios' }, { label: 'Convites' }]}
        count={query.data?.total}
        actions={
          perms.has('acesso.invite') ? (
            <Button variant="primary" onClick={() => setInviting(true)}>
              Convidar usuário
            </Button>
          ) : null
        }
      />
      <AccessTabs />
      <ListBody
        filters={<FilterSelect label="Situação" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={invitationStatusOptions} />}
        activeFilters={Object.keys(list.filters).length}
        query={query}
        table={{ caption: 'Convites internos', columns, rowKey: (i) => i.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum convite emitido."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      <InviteUserDialog open={inviting} onClose={() => setInviting(false)} />
      <ConfirmDialog
        open={target !== undefined}
        onCancel={() => {
          setTarget(undefined);
          revoke.reset();
        }}
        onConfirm={(reason) => target && revoke.mutate({ id: target.id, reason })}
        title="Revogar convite"
        confirmLabel="Revogar convite"
        danger
        requireReason
        busy={revoke.isPending}
        error={<MutationError error={revoke.error} />}
      >
        O convite para <strong>{target?.email}</strong> deixará de funcionar imediatamente. Um novo convite pode ser emitido depois.
      </ConfirmDialog>
    </div>
  );
}
