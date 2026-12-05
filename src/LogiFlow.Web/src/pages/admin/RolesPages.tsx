import { useMemo, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { adminAccessApi } from '../../api/endpoints';
import { isStale } from '../../api/problem';
import type { RoleView } from '../../api/types';
import { ADMIN_CAPABILITIES } from '../../auth/capabilities.g';
import { usePermissions } from '../../auth/session';
import { Button, ButtonLink } from '../../components/Button';
import type { Column } from '../../components/DataTable';
import { Alert, ErrorState, LoadingState, StatusBadge } from '../../components/feedback';
import { Checkbox, ErrorSummary, TextField } from '../../components/form';
import { ListBody, PageHeader } from '../../components/Page';
import { useToast } from '../../components/toast';
import { activeLabel } from '../../lib/labels';
import { useDebouncedSearch, useListParams } from '../../lib/listParams';
import { useFormErrors } from '../../lib/useFormErrors';
import { uuidv4 } from '../../lib/uuid';
import { NotFoundPage } from '../errors';
import { MutationError } from '../shared/common';
import { AccessTabs } from './access-shared';

export const MODULE_LABELS: Record<string, string> = {
  acesso: 'Acessos',
  auditoria: 'Auditoria e privacidade',
  clientes: 'Clientes e destinatários',
  coletas: 'Coletas',
  comissoes: 'Comissões',
  comprovantes: 'Comprovantes',
  configuracoes: 'Configurações',
  custodia: 'Custódia',
  encomendas: 'Encomendas',
  entregas: 'Entregas',
  expedicao: 'Expedição',
  faturamento: 'Faturamento',
  frota: 'Frota',
  importacoes: 'Importações',
  indicadores: 'Indicadores',
  'minutas-etiquetas': 'Minutas e etiquetas',
  notificacoes: 'Notificações e processamentos',
  ocorrencias: 'Ocorrências',
  organizacao: 'Organização',
  reversa: 'Reversa',
  romaneios: 'Romaneios',
  roteirizacao: 'Roteirização',
  servicos: 'Serviços',
  tarifas: 'Tarifas',
};

/** Capacidades sensíveis (permissoes.md): privacidade, aprovação financeira, exportação, delegação e acesso global. */
export function isSensitive(cap: string): boolean {
  const [mod = '', action = ''] = cap.split('.');
  return mod === 'auditoria' || /approve|aprov|export|download|manage-roles|manual-reset|privacy|privacidade|global|provision/.test(action);
}

export function groupCapabilities(caps: readonly string[]): [string, string[]][] {
  const groups = new Map<string, string[]>();
  for (const c of caps) {
    const mod = c.split('.')[0] ?? c;
    groups.set(mod, [...(groups.get(mod) ?? []), c]);
  }
  return [...groups.entries()].sort(([a], [b]) => (MODULE_LABELS[a] ?? a).localeCompare(MODULE_LABELS[b] ?? b, 'pt-BR'));
}

/** TL-02-05 · Perfis internos (`/admin/acessos/perfis`). */
export function RolesPage() {
  const perms = usePermissions();
  const list = useListParams();
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const query = useQuery({
    queryKey: ['admin', 'roles', 'list', list.page, list.pageSize, list.sort, list.q],
    queryFn: ({ signal }) => adminAccessApi.listRoles({ page: list.page, pageSize: list.pageSize, sort: list.sort, q: list.q }, signal),
    placeholderData: keepPreviousData,
  });
  const columns: Column<RoleView>[] = [
    { key: 'name', header: 'Perfil', sortKey: 'name', wrap: true, render: (r) => <Link to={`/admin/acessos/perfis/${r.id}`}>{r.name}</Link> },
    { key: 'kind', header: 'Tipo', render: (r) => (r.builtIn ? 'Perfil-base' : 'Personalizado') },
    { key: 'caps', header: 'Capacidades', align: 'right', render: (r) => r.permissions.length },
    { key: 'status', header: 'Situação', render: (r) => <StatusBadge {...activeLabel(r.active)} /> },
  ];
  return (
    <div className="lf-page">
      <PageHeader
        title="Usuários e perfis"
        crumbs={[{ label: 'Administração' }, { label: 'Usuários e perfis', to: '/admin/acessos/usuarios' }, { label: 'Perfis' }]}
        actions={
          perms.has('acesso.manage-roles') ? (
            <ButtonLink to="/admin/acessos/perfis/novo" variant="primary">
              Novo perfil
            </ButtonLink>
          ) : null
        }
      />
      <AccessTabs />
      <div className="lf-toolbar" role="group" aria-label="Filtros">
        <TextField fieldClassName="lf-field--search" label="Pesquisar" placeholder="Nome do perfil" type="search" data-scope-search value={search} onChange={(e) => setSearch(e.target.value)} />
      </div>
      <ListBody
        query={query}
        table={{ caption: 'Perfis internos', columns, rowKey: (r) => r.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum perfil encontrado."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
    </div>
  );
}

const ROLE_FIELDS = ['name', 'permissions', 'active'] as const;

function RoleForm({ role, isNew }: { role?: RoleView; isNew: boolean }) {
  const perms = usePermissions();
  const navigate = useNavigate();
  const qc = useQueryClient();
  const toast = useToast();
  const [id] = useState(() => role?.id ?? uuidv4());
  const [name, setName] = useState(role?.name ?? '');
  const [active, setActive] = useState(role?.active ?? true);
  const [selected, setSelected] = useState<Set<string>>(() => new Set(role?.permissions ?? []));
  const [dirty, setDirty] = useState(false);
  const errors = useFormErrors('perfil', ROLE_FIELDS);
  const readOnly = role?.builtIn === true || !perms.has('acesso.manage-roles');
  const groups = useMemo(() => groupCapabilities(ADMIN_CAPABILITIES), []);

  const save = useMutation({
    mutationFn: () => adminAccessApi.saveRole(id, isNew ? undefined : role?.version, { name: name.trim(), permissions: [...selected].sort(), active }),
    onSuccess: (saved) => {
      qc.setQueryData(['admin', 'roles', saved.id], saved);
      void qc.invalidateQueries({ queryKey: ['admin', 'roles', 'list'] });
      void qc.invalidateQueries({ queryKey: ['admin', 'roles', 'options'] });
      setDirty(false);
      toast.success(isNew ? 'Perfil criado.' : 'Perfil salvo.');
      if (isNew) void navigate(`/admin/acessos/perfis/${saved.id}`, { replace: true });
    },
    onError: (e) => (isStale(e) ? errors.clear() : errors.fromError(e)),
  });

  const toggle = (cap: string, on: boolean) => {
    setSelected((s) => {
      const n = new Set(s);
      if (on) n.add(cap);
      else n.delete(cap);
      return n;
    });
    setDirty(true);
  };

  // Impede delegação superior à do ator: só capacidades que o próprio ator possui podem ser marcadas.
  const exceeding = [...selected].filter((c) => !perms.has(c) && !(role?.permissions ?? []).includes(c));

  return (
    <form
      className="lf-stack"
      noValidate
      onSubmit={(e) => {
        e.preventDefault();
        const local: Record<string, string> = {};
        if (!name.trim()) local.name = 'Informe o nome do perfil.';
        if (selected.size === 0) local.permissions = 'Selecione ao menos uma capacidade.';
        if (exceeding.length > 0) local.permissions = 'Há capacidades além da sua delegação.';
        if (errors.setLocal(local)) save.mutate();
      }}
    >
      {role?.builtIn ? <Alert tone="info">Perfis-base são modelos fixos e não podem ser alterados. Crie um perfil personalizado para combinar capacidades.</Alert> : null}
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={{ name: 'Nome', permissions: 'Capacidades' }} />
      <div className="lf-panel lf-panel-body lf-stack">
        <div className="lf-grid-2">
          <TextField id={errors.id('name')} label="Nome do perfil" required maxLength={200} value={name} readOnly={readOnly} onChange={(e) => { setName(e.target.value); setDirty(true); }} error={errors.error('name')} />
          <div className="lf-field" style={{ justifyContent: 'flex-end' }}>
            <Checkbox label="Perfil ativo" checked={active} disabled={readOnly} onChange={(e) => { setActive(e.target.checked); setDirty(true); }} />
          </div>
        </div>
      </div>
      <section className="lf-stack-sm" aria-labelledby="caps-title">
        <div className="lf-row-between">
          <h2 id="caps-title">Capacidades</h2>
          <span className="lf-hint" role="status">
            {selected.size} selecionada(s)
          </span>
        </div>
        <p className="lf-hint" id={errors.id('permissions')}>
          Agrupadas por módulo. Itens marcados como sensíveis exigem que você possua a mesma capacidade. A autorização final é
          conferida pelo servidor.
        </p>
        {errors.error('permissions') ? <span className="lf-field-error">{errors.error('permissions')}</span> : null}
        <div className="lf-cap-groups">
          {groups.map(([mod, caps]) => (
            <fieldset key={mod} className="lf-fieldset">
              <legend>{MODULE_LABELS[mod] ?? mod}</legend>
              <div className="lf-stack-sm">
                {caps.map((c) => {
                  const allowed = perms.has(c) || selected.has(c);
                  return (
                    <Checkbox
                      key={c}
                      label={c}
                      checked={selected.has(c)}
                      disabled={readOnly || !allowed}
                      onChange={(e) => toggle(c, e.target.checked)}
                      hint={!perms.has(c) ? 'Fora da sua delegação' : isSensitive(c) ? 'Sensível' : undefined}
                    />
                  );
                })}
              </div>
            </fieldset>
          ))}
        </div>
      </section>
      <MutationError
        error={isStale(save.error) ? save.error : null}
        onReload={() => void qc.invalidateQueries({ queryKey: ['admin', 'roles', id] })}
      />
      {!readOnly ? (
        <div className="lf-form-actions">
          <ButtonLink to="/admin/acessos/perfis" variant="secondary">
            Cancelar
          </ButtonLink>
          <Button type="submit" variant="primary" loading={save.isPending} disabled={!dirty && !isNew}>
            {isNew ? 'Criar perfil' : 'Salvar perfil'}
          </Button>
        </div>
      ) : null}
    </form>
  );
}

/** Editor de perfil: criação por PUT com UUID proposto (If-None-Match: *) e edição com If-Match. */
export function RoleEditorPage() {
  const { id = 'novo' } = useParams();
  const isNew = id === 'novo';
  const perms = usePermissions();
  const query = useQuery({ queryKey: ['admin', 'roles', id], queryFn: () => adminAccessApi.getRole(id), enabled: !isNew });
  if (isNew && !perms.has('acesso.manage-roles')) return <NotFoundPage backTo="/admin/acessos/perfis" backLabel="Voltar aos perfis" />;
  const title = isNew ? 'Novo perfil' : (query.data?.name ?? 'Perfil');
  return (
    <div className="lf-page">
      <PageHeader
        title={title}
        crumbs={[{ label: 'Administração' }, { label: 'Usuários e perfis', to: '/admin/acessos/usuarios' }, { label: 'Perfis', to: '/admin/acessos/perfis' }, { label: title }]}
      />
      {isNew ? (
        <RoleForm isNew />
      ) : query.isPending ? (
        <LoadingState />
      ) : query.isError ? (
        <ErrorState error={query.error} onRetry={() => void query.refetch()} />
      ) : (
        <RoleForm key={`${query.data.id}:${query.data.version}`} role={query.data} isNew={false} />
      )}
    </div>
  );
}
