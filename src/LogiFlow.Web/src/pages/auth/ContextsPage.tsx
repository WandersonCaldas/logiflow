import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router';
import { useQuery } from '@tanstack/react-query';
import { authApi } from '../../api/endpoints';
import type { Context } from '../../api/types';
import { problemMessage } from '../../api/problem';
import { nextRouteFor, selectContext, useAuth } from '../../auth/session';
import { Button } from '../../components/Button';
import { Alert, EmptyState, ErrorState, LoadingState, StatusBadge } from '../../components/feedback';
import { SelectField } from '../../components/form';
import { Icon } from '../../components/Icon';

function ContextChoice({ ctx, suggested, current }: { ctx: Context; suggested: boolean; current: boolean }) {
  const navigate = useNavigate();
  const [branchId, setBranchId] = useState(ctx.selectedBranchId ?? '');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();
  const isAdmin = ctx.portal === 'admin';
  const title = isAdmin ? ctx.tenantName : (ctx.clientName ?? 'Cliente');

  const enter = async () => {
    setBusy(true);
    setError(undefined);
    try {
      const result = await selectContext(ctx.membershipId, branchId || undefined);
      void navigate(nextRouteFor(result), { replace: true });
    } catch (e) {
      setError(problemMessage(e));
      setBusy(false);
    }
  };

  return (
    <li className={`lf-choice-item${suggested ? ' lf-choice-item--suggested' : ''}`}>
      <span className="lf-choice-icon" aria-hidden="true">
        <Icon name={isAdmin ? 'building' : 'users'} size={20} />
      </span>
      <div className="lf-choice-body">
        <strong className="lf-choice-title">{title}</strong>
        <span className="lf-muted">{isAdmin ? (ctx.allBranches ? 'Todas as filiais' : `${ctx.branches.length} filial(is) no vínculo`) : ctx.tenantName}</span>
        <div className="lf-row" style={{ gap: 6 }}>
          <StatusBadge label={isAdmin ? 'Portal administrativo' : 'Portal do cliente'} tone={isAdmin ? 'info' : 'success'} />
          {current ? <StatusBadge label="Contexto atual" tone="neutral" /> : null}
        </div>
        {error ? (
          <span className="lf-field-error" role="alert">
            {error}
          </span>
        ) : null}
      </div>
      <div className="lf-choice-actions">
        {isAdmin && ctx.branches.length > 1 ? (
          <SelectField
            label="Filial"
            value={branchId}
            onChange={(e) => setBranchId(e.target.value)}
            placeholder={ctx.allBranches ? 'Todas as filiais' : 'Todas as filiais do vínculo'}
            options={ctx.branches.map((b) => ({ value: b.id, label: b.name }))}
          />
        ) : null}
        <Button variant={suggested ? 'primary' : 'secondary'} block={suggested} onClick={enter} loading={busy} autoFocus={suggested}>
          Entrar
          <span className="lf-visually-hidden"> em {title}</span>
        </Button>
      </div>
    </li>
  );
}

/** TL-02-02 · Selecionar contexto (`/conta/contextos`). Trocar contexto descarta o cache da aplicação. */
export function ContextsPage() {
  const auth = useAuth();
  const contexts = useQuery({ queryKey: ['auth', 'contexts'], queryFn: authApi.contexts, staleTime: 0 });

  useEffect(() => {
    document.title = 'Selecionar contexto · LogiFlow';
  }, []);

  const list = contexts.data ?? [];
  return (
    <div className={`lf-auth-card${list.length > 1 ? ' lf-auth-card--wide' : ''} lf-stack`}>
      <div>
        <h1>Selecionar contexto</h1>
        <p className="lf-muted">
          {list.length === 1
            ? 'Você tem um único vínculo. Confirme para entrar.'
            : 'Escolha a empresa e o portal para esta sessão. Você trabalha em um contexto por vez.'}
        </p>
      </div>
      {auth.status === 'ready' ? (
        <Alert tone="info">Ao trocar de contexto, os dados carregados do contexto atual são descartados.</Alert>
      ) : null}
      {contexts.isPending ? (
        <LoadingState />
      ) : contexts.isError ? (
        <ErrorState error={contexts.error} onRetry={() => void contexts.refetch()} />
      ) : list.length === 0 ? (
        <div className="lf-panel">
          <EmptyState title="Nenhum vínculo ativo.">Peça um convite ao administrador da empresa ou do cliente.</EmptyState>
        </div>
      ) : (
        <>
          <ul className={`lf-choice${list.length === 1 ? ' lf-choice--single' : ''}`} aria-label="Contextos disponíveis">
            {list.map((c) => (
              <ContextChoice key={c.membershipId} ctx={c} suggested={list.length === 1} current={auth.context?.membershipId === c.membershipId} />
            ))}
          </ul>
        </>
      )}
    </div>
  );
}
