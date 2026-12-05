import { useEffect, useState, type FormEvent } from 'react';
import { Link } from 'react-router';
import { authApi } from '../../api/endpoints';
import { Button } from '../../components/Button';
import { Alert } from '../../components/feedback';
import { ErrorSummary, TextField } from '../../components/form';
import { useFormErrors } from '../../lib/useFormErrors';
import { validateNewPassword } from './AccountPage';

const REQUEST_FIELDS = ['email'] as const;
const RESET_FIELDS = ['code', 'newPassword', 'confirm'] as const;
const RESET_LABELS = { code: 'Código', newPassword: 'Nova senha', confirm: 'Repetir nova senha' };

/**
 * TL-02-08 · Recuperar acesso (`/recuperar-acesso`). A resposta é neutra para não revelar se o e-mail existe;
 * a etapa de código aceita tanto o envio por e-mail quanto o código entregue pelo administrador.
 */
export function RecoverPage() {
  const [step, setStep] = useState<'request' | 'reset' | 'done'>('request');
  const [requested, setRequested] = useState(false);
  const [email, setEmail] = useState('');
  const [code, setCode] = useState('');
  const [pw, setPw] = useState('');
  const [confirm, setConfirm] = useState('');
  const [busy, setBusy] = useState(false);
  const reqErrors = useFormErrors('recuperar', REQUEST_FIELDS);
  const resetErrors = useFormErrors('redefinir', RESET_FIELDS);

  useEffect(() => {
    document.title = 'Recuperar acesso · LogiFlow';
  }, []);

  const request = async (e: FormEvent) => {
    e.preventDefault();
    if (!reqErrors.setLocal(email.trim() ? {} : { email: 'Informe o e-mail da conta.' })) return;
    setBusy(true);
    try {
      await authApi.requestReset(email.trim());
      setRequested(true);
      setStep('reset');
    } catch (err) {
      reqErrors.fromError(err);
    } finally {
      setBusy(false);
    }
  };

  const reset = async (e: FormEvent) => {
    e.preventDefault();
    const local = validateNewPassword(pw, confirm);
    if (!code.trim()) local.code = 'Informe o código recebido.';
    if (!resetErrors.setLocal(local)) return;
    setBusy(true);
    try {
      await authApi.reset({ code: code.trim(), newPassword: pw });
      setPw('');
      setConfirm('');
      setStep('done');
    } catch (err) {
      resetErrors.fromError(err);
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="lf-auth-card lf-stack">
      <div>
        <h1>Recuperar acesso</h1>
        <p className="lf-muted">Solicite um código por e-mail ou use o código entregue pelo administrador.</p>
      </div>
      {step === 'request' ? (
        <form className="lf-panel lf-panel-body lf-stack" onSubmit={request} noValidate>
          <ErrorSummary formId={reqErrors.formId} fields={reqErrors.fields} general={reqErrors.general} />
          <TextField id={reqErrors.id('email')} label="E-mail" type="email" autoComplete="username" required maxLength={254} value={email} onChange={(e) => setEmail(e.target.value)} error={reqErrors.error('email')} />
          <Button type="submit" variant="primary" block loading={busy}>
            Enviar instruções
          </Button>
          <Button variant="ghost" onClick={() => setStep('reset')}>
            Já tenho um código
          </Button>
        </form>
      ) : step === 'reset' ? (
        <form className="lf-panel lf-panel-body lf-stack" onSubmit={reset} noValidate>
          {requested ? (
            <Alert tone="info" role="status">
              Se o e-mail estiver cadastrado, você receberá um código válido por 30 minutos. Sem e-mail configurado, peça o
              código ao administrador da empresa.
            </Alert>
          ) : null}
          <ErrorSummary formId={resetErrors.formId} fields={resetErrors.fields} general={resetErrors.general} labels={RESET_LABELS} />
          <TextField id={resetErrors.id('code')} label="Código" className="lf-input--mono" autoComplete="one-time-code" required maxLength={200} value={code} onChange={(e) => setCode(e.target.value)} error={resetErrors.error('code')} />
          <TextField id={resetErrors.id('newPassword')} label="Nova senha" hint="De 12 a 128 caracteres." type="password" autoComplete="new-password" required maxLength={128} value={pw} onChange={(e) => setPw(e.target.value)} error={resetErrors.error('newPassword')} />
          <TextField id={resetErrors.id('confirm')} label="Repetir nova senha" type="password" autoComplete="new-password" required maxLength={128} value={confirm} onChange={(e) => setConfirm(e.target.value)} error={resetErrors.error('confirm')} />
          <Button type="submit" variant="primary" block loading={busy}>
            Redefinir senha
          </Button>
        </form>
      ) : (
        <Alert tone="success" title="Senha redefinida." role="status">
          As sessões anteriores foram encerradas. <Link to="/entrar">Entre com a nova senha</Link>.
        </Alert>
      )}
      <p>
        <Link to="/entrar">Voltar para Entrar</Link>
      </p>
    </div>
  );
}
