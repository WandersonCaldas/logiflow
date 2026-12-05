import { useState } from 'react';
import { useSearchParams } from 'react-router';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { adminAccessApi } from '../../api/endpoints';
import { isStale } from '../../api/problem';
import type { Delivery, Id, InvitationView, ManualRecovery, MembershipView } from '../../api/types';
import { usePermissions } from '../../auth/session';
import { Button } from '../../components/Button';
import type { Column } from '../../components/DataTable';
import { ConfirmDialog, Dialog } from '../../components/Dialog';
import { ErrorState, LoadingState, StatusBadge } from '../../components/feedback';
import { Checkbox, ErrorSummary, SelectField, TextField } from '../../components/form';
import { ListBody, PageHeader } from '../../components/Page';
import { useToast } from '../../components/toast';
import { activeLabel } from '../../lib/labels';
import { useDebouncedSearch, useListParams } from '../../lib/listParams';
import { useFormErrors } from '../../lib/useFormErrors';
import { MutationError, OneTimeCode } from '../shared/common';
import { AccessTabs, BranchChecklist, branchNames, DeliveryChoice, EMAIL_RE, useAdminRoles, useContextBranches } from './access-shared';

const FILTERS = ['status', 'roleId', 'branchId'] as const;
const INVITE_FIELDS = ['email', 'roleId', 'branchIds'] as const;
const EDIT_FIELDS = ['roleId', 'branchIds', 'active'] as const;

/** Convite de usuário interno (EP-02-10). Código manual exibido uma vez. */
export function InviteUserDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
  const roles = useAdminRoles();
  const branches = useContextBranches();
  const qc = useQueryClient();
  const [email, setEmail] = useState('');
  const [roleId, setRoleId] = useState('');
  const [branchIds, setBranchIds] = useState<Id[]>([]);
  const [delivery, setDelivery] = useState<Delivery>('manual');
  const [result, setResult] = useState<InvitationView>();
  const errors = useFormErrors('convidar', INVITE_FIELDS);
  const m = useMutation({
    mutationFn: () => adminAccessApi.invite({ email: email.trim(), roleId, branchIds, delivery }),
    onSuccess: (inv) => {
      setResult(inv);
      void qc.invalidateQueries({ queryKey: ['admin', 'invitations'] });
    },
    onError: errors.fromError,
  });
  const close = () => {
    setEmail('');
    setRoleId('');
    setBranchIds([]);
    setResult(undefined);
    errors.clear();
    m.reset();
    onClose();
  };
  const submit = () => {
    const local: Record<string, string> = {};
    if (!EMAIL_RE.test(email.trim())) local.email = 'Informe um e-mail válido.';
    if (!roleId) local.roleId = 'Escolha o perfil.';
    if (branchIds.length === 0) local.branchIds = 'Selecione ao menos uma filial.';
    if (errors.setLocal(local)) m.mutate();
  };
  const activeRoles = (roles.data ?? []).filter((r) => r.active && r.realm === 'admin');
  return (
    <Dialog
      open={open}
      onClose={close}
      title="Convidar usuário interno"
      description="O convite vale 48 horas, tem uso único e destinatário fixo."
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
            <Button variant="primary" onClick={submit} loading={m.isPending}>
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
          <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={{ email: 'E-mail', roleId: 'Perfil', branchIds: 'Filiais' }} />
          <TextField id={errors.id('email')} label="E-mail" type="email" required maxLength={254} value={email} onChange={(e) => setEmail(e.target.value)} error={errors.error('email')} />
          <SelectField
            id={errors.id('roleId')}
            label="Perfil"
            required
            value={roleId}
            onChange={(e) => setRoleId(e.target.value)}
            placeholder="Selecione"
            options={activeRoles.map((r) => ({ value: r.id, label: r.name }))}
            error={errors.error('roleId')}
          />
          <BranchChecklist branches={branches} value={branchIds} onChange={setBranchIds} error={errors.error('branchIds')} />
          <DeliveryChoice value={delivery} onChange={setDelivery} />
        </div>
      )}
    </Dialog>
  );
}

function MembershipPanel({ id, onClose }: { id: Id; onClose: () => void }) {
  const perms = usePermissions();
  const qc = useQueryClient();
  const toast = useToast();
  const roles = useAdminRoles();
  const branches = useContextBranches();
  const detail = useQuery({ queryKey: ['admin', 'users', id], queryFn: () => adminAccessApi.getUser(id) });
  const [draft, setDraft] = useState<{ roleId: Id; branchIds: Id[]; active: boolean }>();
  const [recovery, setRecovery] = useState<ManualRecovery>();
  const [confirmRecovery, setConfirmRecovery] = useState(false);
  const errors = useFormErrors('vinculo', EDIT_FIELDS);
  const canManage = perms.has('acesso.manage');

  const m: MembershipView | undefined = detail.data;
  const form = draft ?? (m ? { roleId: m.roleId, branchIds: m.branchIds ?? [], active: m.active } : undefined);

  const save = useMutation({
    mutationFn: () => {
      if (!m || !form) throw new Error('Vínculo não carregado.');
      return adminAccessApi.updateUser(id, m.version, form);
    },
    onSuccess: (updated) => {
      qc.setQueryData(['admin', 'users', id], updated);
      void qc.invalidateQueries({ queryKey: ['admin', 'users', 'list'] });
      setDraft(undefined);
      errors.clear();
      toast.success('Vínculo atualizado.');
    },
    onError: (e) => (isStale(e) ? errors.clear() : errors.fromError(e)),
  });

  const recover = useMutation({
    mutationFn: (reason: string) => adminAccessApi.manualRecovery(id, reason),
    onSuccess: (r) => {
      setRecovery(r);
      setConfirmRecovery(false);
    },
  });

  const allBranches = m?.branchIds === undefined;

  return (
    <Dialog open onClose={onClose} variant="drawer" title={m?.name ?? 'Vínculo'} description={m?.email} busy={save.isPending}>
      {detail.isPending ? (
        <LoadingState />
      ) : detail.isError ? (
        <ErrorState error={detail.error} onRetry={() => void detail.refetch()} />
      ) : m && form ? (
        <div className="lf-stack">
          <dl className="lf-dl">
            <dt>Situação</dt>
            <dd>
              <StatusBadge {...activeLabel(m.active)} />
            </dd>
            <dt>Perfil</dt>
            <dd>{m.roleName}</dd>
            <dt>Filiais</dt>
            <dd>{branchNames(branches, m.branchIds)}</dd>
          </dl>
          {recovery ? (
            <OneTimeCode title="Código de recuperação gerado." code={recovery.code} expiresAt={recovery.expiresAt}>
              Entregue somente após confirmar a identidade fora da aplicação. Uso único, válido por 30 minutos.
            </OneTimeCode>
          ) : null}
          {canManage ? (
            <form
              className="lf-stack"
              onSubmit={(e) => {
                e.preventDefault();
                const local: Record<string, string> = {};
                if (!allBranches && form.branchIds.length === 0) local.branchIds = 'Selecione ao menos uma filial.';
                if (errors.setLocal(local)) save.mutate();
              }}
              noValidate
            >
              <h3>Alterar vínculo</h3>
              <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} />
              <SelectField
                id={errors.id('roleId')}
                label="Perfil"
                required
                value={form.roleId}
                onChange={(e) => setDraft({ ...form, roleId: e.target.value })}
                options={(roles.data ?? []).filter((r) => r.realm === 'admin' && (r.active || r.id === m.roleId)).map((r) => ({ value: r.id, label: r.name }))}
                error={errors.error('roleId')}
              />
              {allBranches ? (
                <p className="lf-hint">Acesso global a todas as filiais concedido explicitamente.</p>
              ) : (
                <BranchChecklist branches={branches} value={form.branchIds} onChange={(ids) => setDraft({ ...form, branchIds: ids })} error={errors.error('branchIds')} />
              )}
              <Checkbox
                label="Vínculo ativo"
                hint="Inativar revoga as sessões do usuário no próximo acesso. A empresa precisa manter um administrador ativo."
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
                {draft ? (
                  <Button variant="ghost" onClick={() => setDraft(undefined)}>
                    Descartar alterações
                  </Button>
                ) : null}
                <Button type="submit" variant="primary" loading={save.isPending} disabled={!draft}>
                  Salvar
                </Button>
              </div>
            </form>
          ) : null}
          {perms.has('acesso.manual-reset') ? (
            <div className="lf-stack-sm">
              <h3>Recuperação manual</h3>
              <p className="lf-hint">Gera um código único de 30 minutos para redefinir a senha. Não concede acesso à conta pessoal.</p>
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
            Confirme a identidade de <strong>{m.name}</strong> ({m.email}) fora da aplicação antes de emitir. A operação fica na
            trilha de auditoria com o motivo informado.
          </ConfirmDialog>
        </div>
      ) : null}
    </Dialog>
  );
}

/** TL-02-04 · Usuários internos (`/admin/acessos/usuarios`). */
export function UsersPage() {
  const perms = usePermissions();
  const list = useListParams(FILTERS);
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const [sp, setSp] = useSearchParams();
  const [inviting, setInviting] = useState(false);
  const roles = useAdminRoles();
  const branches = useContextBranches();
  const openId = sp.get('vinculo');

  const query = useQuery({
    queryKey: ['admin', 'users', 'list', list.page, list.pageSize, list.sort, list.q, list.filters],
    queryFn: ({ signal }) =>
      adminAccessApi.listUsers({ page: list.page, pageSize: list.pageSize, sort: list.sort, q: list.q, ...list.filters }, signal),
    placeholderData: keepPreviousData,
  });

  const openPanel = (id: Id | null) =>
    setSp((prev) => {
      const n = new URLSearchParams(prev);
      if (id) n.set('vinculo', id);
      else n.delete('vinculo');
      return n;
    });

  const columns: Column<MembershipView>[] = [
    {
      key: 'name',
      header: 'Nome',
      sortKey: 'name',
      wrap: true,
      render: (m) => (
        <button type="button" className="lf-btn lf-btn--ghost lf-btn--sm" style={{ padding: 0, minHeight: 24 }} onClick={() => openPanel(m.id)}>
          {m.name}
        </button>
      ),
    },
    { key: 'email', header: 'E-mail', sortKey: 'email', wrap: true, render: (m) => m.email },
    { key: 'role', header: 'Perfil', render: (m) => m.roleName },
    { key: 'branches', header: 'Filiais', wrap: true, render: (m) => branchNames(branches, m.branchIds) },
    { key: 'status', header: 'Situação', render: (m) => <StatusBadge {...activeLabel(m.active)} /> },
  ];

  return (
    <div className="lf-page">
      <PageHeader
        title="Usuários e perfis"
        crumbs={[{ label: 'Administração' }, { label: 'Usuários e perfis' }]}
        description={query.data ? `${query.data.total} vínculo(s) no escopo.` : undefined}
        actions={
          perms.has('acesso.invite') ? (
            <Button variant="primary" onClick={() => setInviting(true)}>
              Convidar usuário
            </Button>
          ) : null
        }
      />
      <AccessTabs />
      <div className="lf-toolbar" role="group" aria-label="Filtros">
        <TextField fieldClassName="lf-field--search" label="Pesquisar" placeholder="Nome ou e-mail" type="search" data-scope-search value={search} onChange={(e) => setSearch(e.target.value)} />
        <SelectField
          label="Situação"
          value={list.filters.status ?? ''}
          onChange={(e) => list.update({ status: e.target.value })}
          placeholder="Todas"
          options={[
            { value: 'active', label: 'Ativo' },
            { value: 'inactive', label: 'Inativo' },
          ]}
        />
        <SelectField
          label="Perfil"
          value={list.filters.roleId ?? ''}
          onChange={(e) => list.update({ roleId: e.target.value })}
          placeholder="Todos"
          options={(roles.data ?? []).map((r) => ({ value: r.id, label: r.name }))}
        />
        <SelectField
          label="Filial"
          value={list.filters.branchId ?? ''}
          onChange={(e) => list.update({ branchId: e.target.value })}
          placeholder="Todas"
          options={branches.map((b) => ({ value: b.id, label: b.name }))}
        />
      </div>
      <ListBody
        query={query}
        table={{ caption: 'Usuários internos', columns, rowKey: (m) => m.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum usuário interno ainda."
        emptyText="Convide pessoas da equipe para acessar o portal administrativo."
        emptyAction={
          perms.has('acesso.invite') ? (
            <Button variant="primary" onClick={() => setInviting(true)}>
              Convidar usuário
            </Button>
          ) : null
        }
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      <InviteUserDialog open={inviting} onClose={() => setInviting(false)} />
      {openId ? <MembershipPanel key={openId} id={openId} onClose={() => openPanel(null)} /> : null}
    </div>
  );
}
