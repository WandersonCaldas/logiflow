import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Link, Navigate, useLocation, useNavigate } from 'react-router';
import { authApi } from '../../api/endpoints';
import { applyAuthResult, nextRouteFor, portalHome, useAuth } from '../../auth/session';
import { Button } from '../../components/Button';
import { Alert } from '../../components/feedback';
import { ErrorSummary, TextField } from '../../components/form';
import { useFormErrors } from '../../lib/useFormErrors';

const FIELDS = ['email', 'password', 'mfaCode'] as const;
const LABELS = { email: 'E-mail', password: 'Senha', mfaCode: 'Código de verificação' };

interface LocationState {
  from?: string;
  expired?: boolean;
}

/** TL-02-01 · Entrar (`/entrar`): e-mail, senha e etapa TOTP quando exigida, com erro genérico. */
export function LoginPage() {
  const auth = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const state = (location.state ?? {}) as LocationState;
  const [step, setStep] = useState<'credentials' | 'mfa'>('credentials');
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [mfaCode, setMfaCode] = useState('');
  const [busy, setBusy] = useState(false);
  const errors = useFormErrors('login', FIELDS);
  const codeRef = useRef<HTMLInputElement>(null);

  useEffect(() => {
    document.title = 'Entrar · LogiFlow';
  }, []);

  useEffect(() => {
    if (step === 'mfa') codeRef.current?.focus();
  }, [step]);

  if (auth.status === 'ready' && auth.context && !busy) {
    return <Navigate to={portalHome(auth.context.portal)} replace />;
  }

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    const local: Record<string, string> = {};
    if (!email.trim()) local.email = 'Informe o e-mail.';
    if (!password) local.password = 'Informe a senha.';
    if (step === 'mfa' && !mfaCode.trim()) local.mfaCode = 'Informe o código do aplicativo autenticador ou um código de recuperação.';
    if (!errors.setLocal(local)) return;
    setBusy(true);
    try {
      const result = await authApi.login({ email: email.trim(), password, mfaCode: step === 'mfa' ? mfaCode.trim() : undefined });
      if (result.stage === 'mfa-required') {
        setStep('mfa');
        setBusy(false);
        return;
      }
      applyAuthResult(result);
      setPassword('');
      setMfaCode('');
      const target = nextRouteFor(result);
      const from = state.from;
      const portalPrefix = result.context ? portalHome(result.context.portal) : undefined;
      const backToFlow = from === '/convite' && result.stage !== 'mfa-enroll';
      const sameP = from && portalPrefix && from.startsWith(portalPrefix);
      void navigate((backToFlow || sameP) && from ? from : target, { replace: true });
    } catch (err) {
      errors.fromError(err);
      setBusy(false);
    }
  };

  return (
    <div className="lf-auth-card lf-stack">
      <div>
        <h1>Entrar</h1>
        <p className="lf-muted">Acesse os portais administrativo e do cliente.</p>
      </div>
      {state.expired ? <Alert tone="warning" title="Sua sessão terminou.">Entre novamente para continuar.</Alert> : null}
      <form className="lf-panel lf-panel-body lf-stack" onSubmit={submit} noValidate aria-busy={busy}>
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={LABELS} />
        {step === 'credentials' ? (
          <>
            <TextField
              id={errors.id('email')}
              label="E-mail"
              type="email"
              autoComplete="username"
              required
              maxLength={254}
              value={email}
              onChange={(e) => setEmail(e.target.value)}
              error={errors.error('email')}
            />
            <TextField
              id={errors.id('password')}
              label="Senha"
              type="password"
              autoComplete="current-password"
              required
              maxLength={128}
              value={password}
              onChange={(e) => setPassword(e.target.value)}
              error={errors.error('password')}
            />
          </>
        ) : (
          <>
            <p>
              Confirme o acesso de <strong>{email}</strong> com o código de 6 dígitos do aplicativo autenticador ou um
              código de recuperação.
            </p>
            <TextField
              ref={codeRef}
              id={errors.id('mfaCode')}
              label="Código de verificação"
              className="lf-input--mono"
              inputMode="text"
              autoComplete="one-time-code"
              required
              maxLength={32}
              value={mfaCode}
              onChange={(e) => setMfaCode(e.target.value)}
              error={errors.error('mfaCode')}
            />
          </>
        )}
        <Button type="submit" variant="primary" block loading={busy}>
          {busy ? 'Entrando…' : step === 'mfa' ? 'Confirmar código' : 'Entrar'}
        </Button>
        {step === 'mfa' ? (
          <Button
            variant="ghost"
            onClick={() => {
              setStep('credentials');
              setMfaCode('');
              errors.clear();
            }}
          >
            Usar outra conta
          </Button>
        ) : null}
      </form>
      <p>
        <Link to="/recuperar-acesso">Recuperar acesso</Link>
        <span className="lf-muted"> · </span>
        <Link to="/convite">Tenho um convite</Link>
      </p>
    </div>
  );
}
