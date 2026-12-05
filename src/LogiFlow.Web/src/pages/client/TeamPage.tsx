import { useState } from 'react';
import { useSearchParams } from 'react-router';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { clientTeamApi } from '../../api/endpoints';
import { isStale } from '../../api/problem';
import type { Delivery, Id, InvitationView, ManualRecovery, MembershipView } from '../../api/types';
import { usePermissions } from '../../auth/session';
import { Button } from '../../components/Button';
import type { Column } from '../../components/DataTable';
import { ConfirmDialog, Dialog } from '../../components/Dialog';
import { ErrorState, LoadingState, StatusBadge } from '../../components/feedback';
import { Checkbox, ErrorSummary, SelectField, TextField } from '../../components/form';
import { FilterSearch, FilterSelect, ListBody, PageHeader } from '../../components/Page';
import { useToast } from '../../components/toast';
import { formatDateTime } from '../../lib/format';
import { activeLabel, invitationStatus } from '../../lib/labels';
import { useDebouncedSearch, useListParams } from '../../lib/listParams';
import { useFormErrors } from '../../lib/useFormErrors';
import { DeliveryChoice, EMAIL_RE } from '../admin/access-shared';
import { MutationError, OneTimeCode, Tabs } from '../shared/common';

const INVITE_FIELDS = ['email', 'roleId'] as const;

function useTeamRoles() {
  return useQuery({ queryKey: ['client', 'team', 'roles'], queryFn: clientTeamApi.roles, staleTime: 300_000 });
}

function TeamTabs() {
  const p = usePermissions();
  return (
    <Tabs
      label="Equipe"
      tabs={[
        { to: '/cliente/equipe', label: 'Membros', visible: p.has('acesso.read-team') },
        { to: '/cliente/equipe/convites', label: 'Convites', visible: p.has('acesso.invite-team') },
      ]}
    />
  );
}

function InviteDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
  const roles = useTeamRoles();
  const qc = useQueryClient();
  const [email, setEmail] = useState('');
  const [roleId, setRoleId] = useState('');
  const [delivery, setDelivery] = useState<Delivery>('manual');
  const [result, setResult] = useState<InvitationView>();
  const errors = useFormErrors('convite-equipe', INVITE_FIELDS);
  const m = useMutation({
    mutationFn: () => clientTeamApi.invite({ email: email.trim(), roleId, delivery }),
    onSuccess: (inv) => {
      setResult(inv);
      void qc.invalidateQueries({ queryKey: ['client', 'team', 'invitations'] });
    },
    onError: errors.fromError,
  });
  const close = () => {
    setEmail('');
    setRoleId('');
    setResult(undefined);
    errors.clear();
    m.reset();
    onClose();
  };
  return (
    <Dialog
      open={open}
      onClose={close}
      title="Convidar pessoa da equipe"
      description="O convite vale 48 horas e dá acesso somente ao portal desta empresa cliente."
      busy={m.isPending}
      footer={
        result ? (
          <Button variant="primary" onClick={close}>
            Concluir
          </Button>
        ) : (
          <>
            <Button variant="secondary" onClick={close} disabled={m.isPending}>
              Cancelar
            </Button>
            <Button
              variant="primary"
              loading={m.isPending}
              onClick={() => {
                const local: Record<string, string> = {};
                if (!EMAIL_RE.test(email.trim())) local.email = 'Informe um e-mail válido.';
                if (!roleId) local.roleId = 'Escolha o perfil.';
                if (errors.setLocal(local)) m.mutate();
              }}
            >
              Enviar convite
            </Button>
          </>
        )
      }
    >
      {result ? (
        result.manualCode ? (
          <OneTimeCode title={`Convite criado para ${result.email}.`} code={result.manualCode} expiresAt={result.expiresAt} />
        ) : (
          <p role="status">Convite enviado para {result.email}.</p>
        )
      ) : (
        <div className="lf-stack">
          <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={{ email: 'E-mail', roleId: 'Perfil' }} />
          <TextField id={errors.id('email')} label="E-mail" type="email" required maxLength={254} value={email} onChange={(e) => setEmail(e.target.value)} error={errors.error('email')} />
          <SelectField
            id={errors.id('roleId')}
            label="Perfil"
            required
            value={roleId}
            onChange={(e) => setRoleId(e.target.value)}
            placeholder="Selecione"
            options={(roles.data ?? []).filter((r) => r.active).map((r) => ({ value: r.id, label: r.name }))}
            error={errors.error('roleId')}
          />
          <DeliveryChoice value={delivery} onChange={setDelivery} />
        </div>
      )}
    </Dialog>
  );
}

function MemberPanel({ id, onClose }: { id: Id; onClose: () => void }) {
  const perms = usePermissions();
  const qc = useQueryClient();
  const toast = useToast();
  const roles = useTeamRoles();
  const detail = useQuery({ queryKey: ['client', 'team', id], queryFn: () => clientTeamApi.get(id) });
  const [draft, setDraft] = useState<{ roleId: Id; active: boolean }>();
  const [confirmRecovery, setConfirmRecovery] = useState(false);
  const [recovery, setRecovery] = useState<ManualRecovery>();
  const errors = useFormErrors('membro', ['roleId', 'active']);
  const m: MembershipView | undefined = detail.data;
  const form = draft ?? (m ? { roleId: m.roleId, active: m.active } : undefined);
  const save = useMutation({
    mutationFn: () => {
      if (!m || !form) throw new Error('Membro não carregado.');
      return clientTeamApi.update(id, m.version, form);
    },
    onSuccess: (u) => {
      qc.setQueryData(['client', 'team', id], u);
      void qc.invalidateQueries({ queryKey: ['client', 'team', 'list'] });
      setDraft(undefined);
      toast.success('Membro atualizado.');
    },
    onError: (e) => (isStale(e) ? errors.clear() : errors.fromError(e)),
  });
  const recover = useMutation({
    mutationFn: (reason: string) => clientTeamApi.manualRecovery(id, reason),
    onSuccess: (r) => {
      setRecovery(r);
      setConfirmRecovery(false);
    },
  });
  return (
    <Dialog open onClose={onClose} variant="drawer" title={m?.name ?? 'Membro'} description={m?.email} busy={save.isPending}>
      {detail.isPending ? (
        <LoadingState />
      ) : detail.isError ? (
        <ErrorState error={detail.error} onRetry={() => void detail.refetch()} />
      ) : m && form ? (
        <div className="lf-stack">
          {recovery ? (
            <OneTimeCode title="Código de recuperação gerado." code={recovery.code} expiresAt={recovery.expiresAt}>
              Entregue somente após confirmar a identidade fora da aplicação. Uso único, válido por 30 minutos.
            </OneTimeCode>
          ) : null}
          {perms.has('acesso.manage-team') ? (
            <form
              className="lf-stack"
              noValidate
              onSubmit={(e) => {
                e.preventDefault();
                save.mutate();
              }}
            >
              <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} />
              <SelectField
                id={errors.id('roleId')}
                label="Perfil"
                required
                value={form.roleId}
                onChange={(e) => setDraft({ ...form, roleId: e.target.value })}
                options={(roles.data ?? []).filter((r) => r.active || r.id === m.roleId).map((r) => ({ value: r.id, label: r.name }))}
              />
              <Checkbox
                label="Membro ativo"
                hint="Inativar encerra o acesso no próximo uso. O cliente precisa manter ao menos um administrador ativo."
                checked={form.active}
                onChange={(e) => setDraft({ ...form, active: e.target.checked })}
              />
              <MutationError
                error={isStale(save.error) ? save.error : null}
                onReload={() => {
                  save.reset();
                  void detail.refetch();
                }}
              />
              <div className="lf-form-actions">
                <Button type="submit" variant="primary" loading={save.isPending} disabled={!draft}>
                  Salvar
                </Button>
              </div>
            </form>
          ) : null}
          {perms.has('acesso.manual-reset-team') ? (
            <div className="lf-stack-sm">
              <h3>Recuperação de acesso</h3>
              <p className="lf-hint">Gera um código único de 30 minutos para a pessoa redefinir a senha.</p>
              <div>
                <Button variant="secondary" onClick={() => setConfirmRecovery(true)}>
                  Emitir código de recuperação
                </Button>
              </div>
            </div>
          ) : null}
          <ConfirmDialog
            open={confirmRecovery}
            onCancel={() => setConfirmRecovery(false)}
            onConfirm={(reason) => recover.mutate(reason)}
            title="Emitir código de recuperação"
            confirmLabel="Emitir código"
            requireReason
            busy={recover.isPending}
            error={<MutationError error={recover.error} />}
          >
            Confirme a identidade de <strong>{m.name}</strong> ({m.email}) antes de emitir. O motivo fica registrado na trilha.
          </ConfirmDialog>
        </div>
      ) : null}
    </Dialog>
  );
}

/** TL-02-06 · Equipe do cliente (`/cliente/equipe`). */
export function TeamPage() {
  const perms = usePermissions();
  const list = useListParams(['status']);
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const [sp, setSp] = useSearchParams();
  const [inviting, setInviting] = useState(false);
  const openId = sp.get('membro');
  const query = useQuery({
    queryKey: ['client', 'team', 'list', list.page, list.pageSize, list.sort, list.q, list.filters],
    queryFn: ({ signal }) => clientTeamApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, q: list.q, ...list.filters }, signal),
    placeholderData: keepPreviousData,
  });
  const open = (id: Id | null) =>
    setSp((prev) => {
      const n = new URLSearchParams(prev);
      if (id) n.set('membro', id);
      else n.delete('membro');
      return n;
    });
  const columns: Column<MembershipView>[] = [
    {
      key: 'name',
      header: 'Nome',
      sortKey: 'name',
      wrap: true,
      render: (m) => (
        <button type="button" className="lf-link-button" onClick={() => open(m.id)}>
          {m.name}
        </button>
      ),
    },
    { key: 'email', header: 'E-mail', sortKey: 'email', wrap: true, render: (m) => m.email },
    { key: 'role', header: 'Perfil', render: (m) => m.roleName },
    { key: 'status', header: 'Situação', render: (m) => <StatusBadge {...activeLabel(m.active)} /> },
  ];
  return (
    <div className="lf-page">
      <PageHeader
        title="Equipe"
        description="Pessoas da sua empresa com acesso ao portal."
        count={query.data?.total}
        actions={
          perms.has('acesso.invite-team') ? (
            <Button variant="primary" onClick={() => setInviting(true)}>
              Convidar pessoa
            </Button>
          ) : null
        }
      />
      <TeamTabs />
      <ListBody
        search={<FilterSearch placeholder="Nome ou e-mail" value={search} onChange={setSearch} />}
        filters={
          <FilterSelect
            label="Situação"
            value={list.filters.status ?? ''}
            onChange={(e) => list.update({ status: e.target.value })}
            placeholder="Todas"
            options={[
              { value: 'active', label: 'Ativo' },
              { value: 'inactive', label: 'Inativo' },
            ]}
          />
        }
        activeFilters={Object.keys(list.filters).length}
        query={query}
        table={{ caption: 'Equipe do cliente', columns, rowKey: (m) => m.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum membro além de você."
        emptyAction={perms.has('acesso.invite-team') ? <Button variant="primary" onClick={() => setInviting(true)}>Convidar pessoa</Button> : null}
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      <InviteDialog open={inviting} onClose={() => setInviting(false)} />
      {openId ? <MemberPanel key={openId} id={openId} onClose={() => open(null)} /> : null}
    </div>
  );
}

/** Convites da equipe (EP-02-31) e revogação (EP-02-29). */
export function TeamInvitationsPage() {
  const list = useListParams(['status']);
  const qc = useQueryClient();
  const toast = useToast();
  const roles = useTeamRoles();
  const [target, setTarget] = useState<InvitationView>();
  const [inviting, setInviting] = useState(false);
  const query = useQuery({
    queryKey: ['client', 'team', 'invitations', list.page, list.pageSize, list.filters],
    queryFn: ({ signal }) => clientTeamApi.listInvitations({ page: list.page, pageSize: list.pageSize, ...list.filters }, signal),
    placeholderData: keepPreviousData,
  });
  const revoke = useMutation({
    mutationFn: ({ id, reason }: { id: string; reason: string }) => clientTeamApi.revokeInvitation(id, reason),
    onSuccess: () => {
      toast.success('Convite revogado.');
      setTarget(undefined);
      void qc.invalidateQueries({ queryKey: ['client', 'team', 'invitations'] });
    },
  });
  const columns: Column<InvitationView>[] = [
    { key: 'email', header: 'E-mail', wrap: true, render: (i) => i.email },
    { key: 'role', header: 'Perfil', render: (i) => roles.data?.find((r) => r.id === i.roleId)?.name ?? '—' },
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
        title="Equipe"
        crumbs={[{ label: 'Equipe', to: '/cliente/equipe' }, { label: 'Convites' }]}
        count={query.data?.total}
        actions={
          <Button variant="primary" onClick={() => setInviting(true)}>
            Convidar pessoa
          </Button>
        }
      />
      <TeamTabs />
      <ListBody
        filters={
          <FilterSelect
            label="Situação"
            value={list.filters.status ?? ''}
            onChange={(e) => list.update({ status: e.target.value })}
            placeholder="Todas"
            options={Object.entries(invitationStatus).map(([value, s]) => ({ value, label: s.label }))}
          />
        }
        activeFilters={Object.keys(list.filters).length}
        query={query}
        table={{ caption: 'Convites da equipe', columns, rowKey: (i) => i.id }}
        emptyTitle="Nenhum convite emitido."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      <InviteDialog open={inviting} onClose={() => setInviting(false)} />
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
        O convite para <strong>{target?.email}</strong> deixará de funcionar imediatamente.
      </ConfirmDialog>
    </div>
  );
}
