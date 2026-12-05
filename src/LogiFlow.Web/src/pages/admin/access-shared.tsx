import { useQuery } from '@tanstack/react-query';
import { adminAccessApi } from '../../api/endpoints';
import type { BranchRef, Delivery, Id, RoleView } from '../../api/types';
import { useAuth, usePermissions } from '../../auth/session';
import { Checkbox } from '../../components/form';
import { Tabs } from '../shared/common';

/** Abas de Usuários e Perfis (TL-02-04/05), filtradas pelas capacidades. */
export function AccessTabs() {
  const p = usePermissions();
  return (
    <Tabs
      label="Usuários e perfis"
      tabs={[
        { to: '/admin/acessos/usuarios', label: 'Usuários', visible: p.has('acesso.read') },
        { to: '/admin/acessos/convites', label: 'Convites', visible: p.has('acesso.invite') },
        { to: '/admin/acessos/perfis', label: 'Perfis', visible: p.has('acesso.read-roles') },
      ]}
    />
  );
}

/** Perfis internos para filtros e formulários (só com acesso.read-roles). */
export function useAdminRoles() {
  const p = usePermissions();
  return useQuery({
    queryKey: ['admin', 'roles', 'options'],
    queryFn: ({ signal }) => adminAccessApi.listRoles({ pageSize: 100 }, signal),
    enabled: p.has('acesso.read-roles'),
    select: (page) => [...page.items].sort((a, b) => a.name.localeCompare(b.name, 'pt-BR')),
    staleTime: 60_000,
  });
}

export function roleName(roles: RoleView[] | undefined, id: Id): string {
  return roles?.find((r) => r.id === id)?.name ?? '—';
}

/** Filiais do vínculo atual (Context.branches). */
export function useContextBranches(): BranchRef[] {
  return useAuth().context?.branches ?? [];
}

export function branchNames(branches: BranchRef[], ids: Id[] | undefined): string {
  if (!ids) return 'Todas as filiais';
  if (ids.length === 0) return '—';
  return ids.map((id) => branches.find((b) => b.id === id)?.name ?? id.slice(0, 8)).join(', ');
}

export function BranchChecklist({
  branches,
  value,
  onChange,
  error,
  legend = 'Filiais',
  disabled,
}: {
  branches: BranchRef[];
  value: Id[];
  onChange: (ids: Id[]) => void;
  error?: string;
  legend?: string;
  disabled?: boolean;
}) {
  return (
    <fieldset className="lf-fieldset" aria-describedby={error ? 'branches-error' : undefined}>
      <legend>
        {legend} <span className="lf-required">(obrigatório)</span>
      </legend>
      <div className="lf-stack-sm">
        {branches.length === 0 ? <span className="lf-hint">Nenhuma filial disponível no contexto.</span> : null}
        {branches.map((b) => (
          <Checkbox
            key={b.id}
            label={b.name}
            checked={value.includes(b.id)}
            disabled={disabled}
            onChange={(e) => onChange(e.target.checked ? [...value, b.id] : value.filter((x) => x !== b.id))}
          />
        ))}
        {error ? (
          <span className="lf-field-error" id="branches-error">
            {error}
          </span>
        ) : null}
      </div>
    </fieldset>
  );
}

export function DeliveryChoice({ value, onChange }: { value: Delivery; onChange: (d: Delivery) => void }) {
  return (
    <fieldset className="lf-fieldset">
      <legend>Entrega do convite</legend>
      <div className="lf-stack-sm">
        <label className="lf-check">
          <input type="radio" name="delivery" checked={value === 'manual'} onChange={() => onChange('manual')} />
          <span>
            Código para repasse manual
            <span className="lf-hint" style={{ display: 'block' }}>
              Exibido uma vez para você entregar por canal verificado.
            </span>
          </span>
        </label>
        <label className="lf-check">
          <input type="radio" name="delivery" checked={value === 'smtp'} onChange={() => onChange('smtp')} />
          <span>
            E-mail
            <span className="lf-hint" style={{ display: 'block' }}>
              Requer envio de e-mail configurado na instalação.
            </span>
          </span>
        </label>
      </div>
    </fieldset>
  );
}

export const EMAIL_RE = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
