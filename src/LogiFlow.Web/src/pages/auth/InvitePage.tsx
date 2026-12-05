import { useEffect, useState, type FormEvent } from 'react';
import { Link, useNavigate } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { authApi } from '../../api/endpoints';
import { useAuth } from '../../auth/session';
import { Button, ButtonLink } from '../../components/Button';
import { Alert } from '../../components/feedback';
import { ErrorSummary, TextField } from '../../components/form';
import { useFormErrors } from '../../lib/useFormErrors';
import { validateNewPassword } from './AccountPage';

const FIELDS = ['code', 'name', 'password', 'confirm'] as const;
const LABELS = { code: 'Código do convite', name: 'Nome', password: 'Senha', confirm: 'Repetir senha' };

/** Código lido do fragmento (`#codigo=`) fica só em memória, nunca na query string nem em storage. */
let pendingCode = '';

function codeFromHash(): string {
  const m = /(?:^#|&)codigo=([^&]+)/.exec(window.location.hash);
  return m?.[1] ? decodeURIComponent(m[1]) : '';
}

/**
 * TL-02-07 · Aceitar convite (`/convite`). Código enviado no corpo do POST (EP-02-19). Conta nova informa nome e
 * senha; conta existente precisa estar autenticada e o vínculo é adicionado aos seus contextos.
 */
export function InvitePage() {
  const auth = useAuth();
  const navigate = useNavigate();
  const qc = useQueryClient();
  const signedIn = auth.status !== 'anonymous' && auth.status !== 'booting';
  const [code, setCode] = useState(() => codeFromHash() || pendingCode);
  const [mode, setMode] = useState<'new' | 'existing'>(signedIn ? 'existing' : 'new');
  const [name, setName] = useState('');
  const [pw, setPw] = useState('');
  const [confirm, setConfirm] = useState('');
  const [busy, setBusy] = useState(false);
  const [done, setDone] = useState<'new' | 'existing'>();
  const errors = useFormErrors('convite', FIELDS);

  useEffect(() => {
    document.title = 'Aceitar convite · LogiFlow';
    if (window.location.hash) history.replaceState(null, '', window.location.pathname);
  }, []);

  useEffect(() => {
    pendingCode = code;
  }, [code]);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    const local: Record<string, string> = {};
    if (mode === 'new') {
      const v = validateNewPassword(pw, confirm);
      if (v.newPassword) local.password = v.newPassword;
      if (v.confirm) local.confirm = v.confirm;
      if (!name.trim()) local.name = 'Informe seu nome.';
    }
    if (!code.trim()) local.code = 'Informe o código do convite.';
    if (!errors.setLocal(local)) return;
    setBusy(true);
    try {
      await authApi.acceptInvite(mode === 'new' ? { code: code.trim(), name: name.trim(), password: pw } : { code: code.trim() });
      pendingCode = '';
      setCode('');
      setPw('');
      setConfirm('');
      setDone(mode);
      void qc.invalidateQueries({ queryKey: ['auth', 'contexts'] });
    } catch (err) {
      errors.fromError(err);
    } finally {
      setBusy(false);
    }
  };

  if (done) {
    return (
      <div className="lf-auth-card lf-stack">
        <h1>Convite aceito</h1>
        {done === 'new' ? (
          <Alert tone="success" role="status" title="Seu acesso foi criado.">
            Entre com seu e-mail e a senha cadastrada.
          </Alert>
        ) : (
          <Alert tone="success" role="status" title="O novo vínculo foi adicionado à sua conta.">
            Selecione o contexto para começar a trabalhar nele.
          </Alert>
        )}
        <div>
          {done === 'new' ? (
            <ButtonLink to="/entrar" variant="primary">
              Entrar
            </ButtonLink>
          ) : (
            <Button variant="primary" onClick={() => void navigate('/conta/contextos')}>
              Selecionar contexto
            </Button>
          )}
        </div>
      </div>
    );
  }

  return (
    <div className="lf-auth-card lf-stack">
      <div>
        <h1>Aceitar convite</h1>
        <p className="lf-muted">Informe o código recebido. Convites valem 48 horas e podem ser usados uma única vez.</p>
      </div>
      <form className="lf-panel lf-panel-body lf-stack" onSubmit={submit} noValidate>
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={LABELS} />
        <TextField id={errors.id('code')} label="Código do convite" className="lf-input--mono" required autoComplete="off" maxLength={200} value={code} onChange={(e) => setCode(e.target.value)} error={errors.error('code')} />
        <fieldset className="lf-fieldset">
          <legend>Como deseja aceitar?</legend>
          <div className="lf-stack-sm">
            <label className="lf-check">
              <input type="radio" name="modo" checked={mode === 'new'} onChange={() => setMode('new')} />
              <span>Criar meu acesso</span>
            </label>
            <label className="lf-check">
              <input type="radio" name="modo" checked={mode === 'existing'} onChange={() => setMode('existing')} />
              <span>Já tenho conta no LogiFlow</span>
            </label>
          </div>
        </fieldset>
        {mode === 'new' ? (
          <>
            <TextField id={errors.id('name')} label="Nome" autoComplete="name" required maxLength={200} value={name} onChange={(e) => setName(e.target.value)} error={errors.error('name')} />
            <TextField id={errors.id('password')} label="Senha" hint="De 12 a 128 caracteres." type="password" autoComplete="new-password" required maxLength={128} value={pw} onChange={(e) => setPw(e.target.value)} error={errors.error('password')} />
            <TextField id={errors.id('confirm')} label="Repetir senha" type="password" autoComplete="new-password" required maxLength={128} value={confirm} onChange={(e) => setConfirm(e.target.value)} error={errors.error('confirm')} />
          </>
        ) : signedIn ? (
          <Alert tone="info">O convite será vinculado à conta conectada nesta sessão.</Alert>
        ) : (
          <Alert tone="warning" title="Entre primeiro com a sua conta.">
            Depois de entrar, volte a esta tela; o código informado fica guardado enquanto a aba estiver aberta.{' '}
            <Link to="/entrar" state={{ from: '/convite' }}>
              Entrar
            </Link>
          </Alert>
        )}
        <Button type="submit" variant="primary" block loading={busy} disabled={mode === 'existing' && !signedIn}>
          Aceitar convite
        </Button>
      </form>
    </div>
  );
}
