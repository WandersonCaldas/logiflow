import { Link } from 'react-router';
import { BrandMark } from '../components/Icon';
import { ButtonLink } from '../components/Button';
import { useEffect, type ReactNode } from 'react';

function Standalone({ children }: { children: ReactNode }) {
  return (
    <div className="lf-auth">
      <header className="lf-topbar">
        <Link to="/" className="lf-brand">
          <BrandMark />
          LogiFlow
        </Link>
      </header>
      <main id="conteudo" className="lf-error-page lf-error-page--standalone">
        {children}
      </main>
    </div>
  );
}

/** 403: navegação direta sem capacidade. Preserva o contexto e aponta saídas. */
export function ForbiddenPage({ standalone, message }: { standalone?: boolean; message?: string }) {
  useEffect(() => {
    document.title = 'Acesso restrito · LogiFlow';
  }, []);
  const body = (
    <>
      <span className="lf-code">403 · Acesso restrito</span>
      <h1>Você não tem acesso a esta área.</h1>
      <p className="lf-muted">{message ?? 'Seu perfil no contexto atual não inclui esta função. Peça ao administrador da empresa ou troque de contexto.'}</p>
      <div className="lf-row">
        <ButtonLink to="/conta/contextos" variant="primary">
          Trocar contexto
        </ButtonLink>
        <ButtonLink to="/" variant="secondary">
          Ir para o início
        </ButtonLink>
      </div>
    </>
  );
  return standalone ? <Standalone>{body}</Standalone> : <div className="lf-error-page">{body}</div>;
}

/** 404: rota inexistente ou registro fora do escopo (mesma resposta). */
export function NotFoundPage({ standalone, backTo = '/', backLabel = 'Ir para o início' }: { standalone?: boolean; backTo?: string; backLabel?: string }) {
  useEffect(() => {
    document.title = 'Página não encontrada · LogiFlow';
  }, []);
  const body = (
    <>
      <span className="lf-code">404 · Não encontrado</span>
      <h1>Não encontramos esta página.</h1>
      <p className="lf-muted">O endereço pode ter mudado ou o registro não está disponível no seu contexto.</p>
      <div className="lf-row">
        <ButtonLink to={backTo} variant="primary">
          {backLabel}
        </ButtonLink>
      </div>
    </>
  );
  return standalone ? <Standalone>{body}</Standalone> : <div className="lf-error-page">{body}</div>;
}
