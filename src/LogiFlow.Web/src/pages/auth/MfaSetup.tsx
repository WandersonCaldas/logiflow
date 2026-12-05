import { useEffect, useState, type FormEvent } from 'react';
import { useNavigate } from 'react-router';
import { authApi } from '../../api/endpoints';
import type { MfaSetup } from '../../api/types';
import { authStore, refresher } from '../../auth/runtime';
import { useAuth } from '../../auth/session';
import { Button } from '../../components/Button';
import { Alert } from '../../components/feedback';
import { ErrorSummary, TextField } from '../../components/form';
import { formatDateTime } from '../../lib/format';
import { useFormErrors } from '../../lib/useFormErrors';

const FIELDS = ['password', 'code'] as const;

/** Extrai o segredo do URI otpauth para digitação manual no aplicativo autenticador. */
export function secretFromUri(uri: string): string | undefined {
  try {
    const u = new URL(uri);
    const s = u.searchParams.get('secret');
    return s ? s.replace(/(.{4})/g, '$1 ').trim() : undefined;
  } catch {
    return undefined;
  }
}

/**
 * Ativação de TOTP (EP-02-23/24): confirma a senha, mostra o segredo para o autenticador, valida o primeiro código
 * e exibe os códigos de recuperação uma única vez.
 */
export function MfaSetupFlow({ onDone }: { onDone: () => void }) {
  const [step, setStep] = useState<'password' | 'code' | 'codes'>('password');
  const [password, setPassword] = useState('');
  const [code, setCode] = useState('');
  const [setup, setSetup] = useState<MfaSetup>();
  const [recovery, setRecovery] = useState<string[]>([]);
  const [busy, setBusy] = useState(false);
  const [saved, setSaved] = useState(false);
  const errors = useFormErrors('mfa', FIELDS);

  const prepare = async (e: FormEvent) => {
    e.preventDefault();
    if (!errors.setLocal(password ? {} : { password: 'Informe a senha atual.' })) return;
    setBusy(true);
    try {
      setSetup(await authApi.mfaSetup(password));
      setPassword('');
      setStep('code');
    } catch (err) {
      errors.fromError(err);
    } finally {
      setBusy(false);
    }
  };

  const enable = async (e: FormEvent) => {
    e.preventDefault();
    if (!errors.setLocal(/^\d{6}$/.test(code.trim()) ? {} : { code: 'Informe o código de 6 dígitos do aplicativo.' })) return;
    setBusy(true);
    try {
      const res = await authApi.mfaEnable(code.trim());
      setRecovery(res.recoveryCodes);
      setCode('');
      setStep('codes');
    } catch (err) {
      errors.fromError(err);
    } finally {
      setBusy(false);
    }
  };

  if (step === 'password') {
    return (
      <form className="lf-stack" onSubmit={prepare} noValidate>
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} />
        <p>Confirme sua senha para gerar a chave do aplicativo autenticador.</p>
        <TextField
          id={errors.id('password')}
          label="Senha atual"
          type="password"
          autoComplete="current-password"
          required
          value={password}
          onChange={(e) => setPassword(e.target.value)}
          error={errors.error('password')}
        />
        <div className="lf-form-actions">
          <Button type="submit" variant="primary" loading={busy}>
            Gerar chave
          </Button>
        </div>
      </form>
    );
  }

  if (step === 'code' && setup) {
    const secret = secretFromUri(setup.provisioningUri);
    return (
      <form className="lf-stack" onSubmit={enable} noValidate>
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} />
        <ol className="lf-stack-sm" style={{ paddingLeft: 20, margin: 0 }}>
          <li>
            No aplicativo autenticador, adicione uma conta pela chave abaixo ou{' '}
            <a href={setup.provisioningUri}>abra o link de configuração</a> neste dispositivo.
          </li>
          <li>Informe o código de 6 dígitos exibido pelo aplicativo.</li>
        </ol>
        {secret ? (
          <div className="lf-stack-sm">
            <span className="lf-label">Chave de configuração</span>
            <div className="lf-secret" aria-label="Chave de configuração">
              {secret}
            </div>
          </div>
        ) : null}
        <p className="lf-hint">Chave válida até {formatDateTime(setup.expiresAt)}.</p>
        <TextField
          id={errors.id('code')}
          label="Código do aplicativo"
          className="lf-input--mono"
          inputMode="numeric"
          autoComplete="one-time-code"
          required
          maxLength={6}
          value={code}
          onChange={(e) => setCode(e.target.value.replace(/\D/g, ''))}
          error={errors.error('code')}
        />
        <div className="lf-form-actions">
          <Button type="submit" variant="primary" loading={busy}>
            Ativar verificação em duas etapas
          </Button>
        </div>
      </form>
    );
  }

  return (
    <div className="lf-stack">
      <Alert tone="success" title="Verificação em duas etapas ativada." role="status">
        Guarde os códigos de recuperação em local seguro. Cada código funciona uma única vez e não será exibido de novo.
      </Alert>
      <ul className="lf-codes" aria-label="Códigos de recuperação">
        {recovery.map((c) => (
          <li key={c}>{c}</li>
        ))}
      </ul>
      <div className="lf-row">
        <Button
          variant="secondary"
          onClick={() => {
            void navigator.clipboard?.writeText(recovery.join('\n')).then(() => setSaved(true));
          }}
        >
          Copiar códigos
        </Button>
        {saved ? <span className="lf-hint" role="status">Códigos copiados.</span> : null}
      </div>
      <div className="lf-form-actions">
        <Button variant="primary" onClick={onDone}>
          Já guardei os códigos
        </Button>
      </div>
    </div>
  );
}

/** Etapa `mfa-enroll`: só permite configurar o MFA e sair (RN-02-04). */
export function MfaEnrollPage() {
  const navigate = useNavigate();
  const auth = useAuth();
  useEffect(() => {
    document.title = 'Configurar verificação em duas etapas · LogiFlow';
  }, []);
  const done = async () => {
    // A sessão sai da etapa restrita após ativar: renovar o par para obter a nova etapa.
    const ok = await refresher.refresh();
    const s = authStore.get();
    if (!ok) void navigate('/entrar', { replace: true });
    else if (s.status === 'ready' && s.context) void navigate(s.context.portal === 'admin' ? '/admin' : '/cliente', { replace: true });
    else void navigate('/conta/contextos', { replace: true });
  };
  return (
    <div className="lf-auth-card lf-stack">
      <div>
        <h1>Configure a verificação em duas etapas</h1>
        <p className="lf-muted">Seu perfil exige um segundo fator (TOTP) antes de acessar a empresa.</p>
      </div>
      {auth.status !== 'mfa-enroll' ? <Alert tone="info">Sua conta já concluiu esta etapa.</Alert> : null}
      <div className="lf-panel lf-panel-body">
        <MfaSetupFlow onDone={() => void done()} />
      </div>
    </div>
  );
}
