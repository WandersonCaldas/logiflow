import { useEffect, useState, type FormEvent } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { authApi } from '../../api/endpoints';
import type { SessionItem } from '../../api/types';
import { problemMessage } from '../../api/problem';
import { useSession } from '../../auth/session';
import { Button } from '../../components/Button';
import { ConfirmDialog, Dialog } from '../../components/Dialog';
import { DataTable, type Column } from '../../components/DataTable';
import { Alert, ErrorState, LoadingState, StatusBadge } from '../../components/feedback';
import { ErrorSummary, TextField } from '../../components/form';
import { useToast } from '../../components/toast';
import { formatDateTime } from '../../lib/format';
import { useFormErrors } from '../../lib/useFormErrors';
import { MfaSetupFlow } from './MfaSetup';

const PASSWORD_FIELDS = ['currentPassword', 'newPassword', 'confirm'] as const;
const PASSWORD_LABELS = { currentPassword: 'Senha atual', newPassword: 'Nova senha', confirm: 'Repetir nova senha' };

export function validateNewPassword(pw: string, confirm: string): Record<string, string> {
  const e: Record<string, string> = {};
  if (pw.length < 12 || pw.length > 128) e.newPassword = 'A senha precisa ter de 12 a 128 caracteres.';
  if (confirm !== pw) e.confirm = 'As senhas não conferem.';
  return e;
}

function ChangePassword() {
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [confirm, setConfirm] = useState('');
  const errors = useFormErrors('senha', PASSWORD_FIELDS);
  const toast = useToast();
  const qc = useQueryClient();
  const m = useMutation({
    mutationFn: () => authApi.changePassword({ currentPassword: current, newPassword: next }),
    onSuccess: () => {
      setCurrent('');
      setNext('');
      setConfirm('');
      errors.clear();
      toast.success('Senha alterada. As demais sessões foram encerradas.');
      void qc.invalidateQueries({ queryKey: ['auth', 'session'] });
    },
    onError: errors.fromError,
  });
  const submit = (e: FormEvent) => {
    e.preventDefault();
    const local = validateNewPassword(next, confirm);
    if (!current) local.currentPassword = 'Informe a senha atual.';
    if (errors.setLocal(local)) m.mutate();
  };
  return (
    <form className="lf-stack" onSubmit={submit} noValidate>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={PASSWORD_LABELS} />
      <TextField id={errors.id('currentPassword')} label="Senha atual" type="password" autoComplete="current-password" required value={current} onChange={(e) => setCurrent(e.target.value)} error={errors.error('currentPassword')} />
      <div className="lf-grid-2">
        <TextField
          id={errors.id('newPassword')}
          label="Nova senha"
          hint="De 12 a 128 caracteres. Gerenciadores de senha e colagem são aceitos."
          type="password"
          autoComplete="new-password"
          required
          maxLength={128}
          value={next}
          onChange={(e) => setNext(e.target.value)}
          error={errors.error('newPassword')}
        />
        <TextField id={errors.id('confirm')} label="Repetir nova senha" type="password" autoComplete="new-password" required maxLength={128} value={confirm} onChange={(e) => setConfirm(e.target.value)} error={errors.error('confirm')} />
      </div>
      <div className="lf-form-actions">
        <Button type="submit" variant="primary" loading={m.isPending}>
          Alterar senha
        </Button>
      </div>
    </form>
  );
}

function DisableMfa({ onClose }: { onClose: () => void }) {
  const [password, setPassword] = useState('');
  const [code, setCode] = useState('');
  const errors = useFormErrors('mfa-off', ['password', 'code']);
  const qc = useQueryClient();
  const toast = useToast();
  const m = useMutation({
    mutationFn: () => authApi.mfaDisable({ password, code: code.trim() }),
    onSuccess: () => {
      toast.success('Verificação em duas etapas desativada.');
      void qc.invalidateQueries({ queryKey: ['auth', 'session'] });
      onClose();
    },
    onError: errors.fromError,
  });
  return (
    <Dialog
      open
      onClose={onClose}
      title="Desativar verificação em duas etapas"
      description="As demais sessões serão encerradas. Perfis que exigem MFA ficarão bloqueados até nova ativação."
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={m.isPending}>
            Cancelar
          </Button>
          <Button
            variant="danger"
            loading={m.isPending}
            onClick={() => {
              const local: Record<string, string> = {};
              if (!password) local.password = 'Informe a senha atual.';
              if (!code.trim()) local.code = 'Informe o código do aplicativo ou de recuperação.';
              if (errors.setLocal(local)) m.mutate();
            }}
          >
            Desativar
          </Button>
        </>
      }
    >
      <div className="lf-stack">
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} />
        <TextField id={errors.id('password')} label="Senha atual" type="password" autoComplete="current-password" required value={password} onChange={(e) => setPassword(e.target.value)} error={errors.error('password')} />
        <TextField id={errors.id('code')} label="Código de verificação" className="lf-input--mono" autoComplete="one-time-code" required value={code} onChange={(e) => setCode(e.target.value)} error={errors.error('code')} />
      </div>
    </Dialog>
  );
}

const REVOKE_REASON = 'Encerrada pelo titular da conta.';

function Sessions({ sessions }: { sessions: SessionItem[] }) {
  const qc = useQueryClient();
  const toast = useToast();
  const [target, setTarget] = useState<SessionItem | 'others' | null>(null);
  const others = sessions.filter((s) => !s.current);
  const m = useMutation({
    mutationFn: async (ids: string[]) => {
      for (const id of ids) await authApi.revokeSession(id, REVOKE_REASON);
    },
    onSuccess: (_d, ids) => {
      toast.success(ids.length === 1 ? 'Sessão encerrada.' : `${ids.length} sessões encerradas.`);
      setTarget(null);
      void qc.invalidateQueries({ queryKey: ['auth', 'session'] });
    },
  });
  const columns: Column<SessionItem>[] = [
    { key: 'session', header: 'Sessão', render: (s) => (s.current ? <StatusBadge label="Esta sessão" tone="success" /> : <code>{s.id.slice(0, 8)}</code>) },
    { key: 'lastSeen', header: 'Último uso', render: (s) => formatDateTime(s.lastSeenAt) },
    { key: 'expires', header: 'Expira em', render: (s) => formatDateTime(s.expiresAt) },
    {
      key: 'actions',
      header: 'Ações',
      hideHeader: true,
      render: (s) =>
        s.current ? null : (
          <Button size="sm" variant="secondary" onClick={() => setTarget(s)}>
            Encerrar
          </Button>
        ),
    },
  ];
  return (
    <div className="lf-stack">
      <DataTable caption="Sessões ativas" columns={columns} rows={sessions} rowKey={(s) => s.id} />
      {others.length > 0 ? (
        <div>
          <Button variant="secondary" onClick={() => setTarget('others')}>
            Encerrar todas as outras sessões
          </Button>
        </div>
      ) : null}
      <ConfirmDialog
        open={target !== null}
        onCancel={() => setTarget(null)}
        onConfirm={() => m.mutate(target === 'others' ? others.map((s) => s.id) : target ? [target.id] : [])}
        title={target === 'others' ? 'Encerrar outras sessões' : 'Encerrar sessão'}
        confirmLabel="Encerrar"
        danger
        busy={m.isPending}
        error={m.isError ? <Alert tone="danger">{problemMessage(m.error)}</Alert> : null}
      >
        {target === 'others'
          ? `As ${others.length} outras sessões desta conta serão encerradas e precisarão entrar novamente.`
          : 'O navegador que usa essa sessão precisará entrar novamente.'}
      </ConfirmDialog>
    </div>
  );
}

/** TL-02-03 · Minha conta e sessões (`/conta`). */
export function AccountPage() {
  const session = useSession();
  const [mfaMode, setMfaMode] = useState<'idle' | 'setup' | 'disable'>('idle');
  const qc = useQueryClient();
  useEffect(() => {
    document.title = 'Minha conta · LogiFlow';
  }, []);

  if (session.isPending) return <LoadingState />;
  if (session.isError) return <ErrorState error={session.error} onRetry={() => void session.refetch()} />;
  const s = session.data;

  return (
    <div className="lf-auth-card lf-auth-card--wide lf-stack">
      <div>
        <h1>Minha conta</h1>
        <p className="lf-muted">Dados de acesso, segurança e sessões desta conta.</p>
      </div>

      <section className="lf-panel" aria-labelledby="conta-dados">
        <div className="lf-panel-header">
          <h2 id="conta-dados">Identificação</h2>
        </div>
        <div className="lf-panel-body">
          <dl className="lf-dl">
            <dt>Nome</dt>
            <dd>{s.user.name}</dd>
            <dt>E-mail</dt>
            <dd>{s.user.email}</dd>
            <dt>Contexto</dt>
            <dd>{s.context ? `${s.context.portal === 'admin' ? 'Administrativo' : 'Cliente'} · ${s.context.clientName ?? s.context.tenantName}` : 'Nenhum contexto selecionado'}</dd>
          </dl>
        </div>
      </section>

      <section className="lf-panel" aria-labelledby="conta-mfa">
        <div className="lf-panel-header lf-row-between">
          <h2 id="conta-mfa">Verificação em duas etapas</h2>
          <StatusBadge {...(s.mfaEnabled ? { label: 'Ativa', tone: 'success' as const } : { label: 'Inativa', tone: 'warning' as const })} />
        </div>
        <div className="lf-panel-body lf-stack">
          {mfaMode === 'setup' ? (
            <MfaSetupFlow
              onDone={() => {
                setMfaMode('idle');
                void qc.invalidateQueries({ queryKey: ['auth', 'session'] });
              }}
            />
          ) : s.mfaEnabled ? (
            <div className="lf-row-between">
              <p>Código do aplicativo autenticador exigido ao entrar. Códigos de recuperação valem uma vez.</p>
              <Button variant="secondary" onClick={() => setMfaMode('disable')}>
                Desativar
              </Button>
            </div>
          ) : (
            <div className="lf-row-between">
              <p>Proteja o acesso com um código do aplicativo autenticador (TOTP).</p>
              <Button variant="primary" onClick={() => setMfaMode('setup')}>
                Ativar
              </Button>
            </div>
          )}
          {mfaMode === 'disable' ? <DisableMfa onClose={() => setMfaMode('idle')} /> : null}
        </div>
      </section>

      <section className="lf-panel" aria-labelledby="conta-senha">
        <div className="lf-panel-header">
          <h2 id="conta-senha">Senha</h2>
        </div>
        <div className="lf-panel-body">
          <ChangePassword />
        </div>
      </section>

      <section className="lf-panel" aria-labelledby="conta-sessoes">
        <div className="lf-panel-header">
          <h2 id="conta-sessoes">Sessões</h2>
        </div>
        <div className="lf-panel-body">
          <Sessions sessions={s.sessions} />
        </div>
      </section>
    </div>
  );
}
