import { Link, Outlet, useNavigate } from 'react-router';
import { BrandMark } from '../components/Icon';
import { Button, ButtonLink } from '../components/Button';
import { portalHome, signOut, useAuth } from '../auth/session';

/** Casca pública (site institucional; conteúdo completo no PK-02). */
export function PublicLayout() {
  const auth = useAuth();
  return (
    <div className="lf-site">
      <a href="#conteudo" className="lf-skip-link">
        Ir para o conteúdo
      </a>
      <header>
        <div className="lf-site-header">
          <Link to="/" className="lf-brand">
            <BrandMark />
            LogiFlow
          </Link>
          <nav aria-label="Acesso aos portais">
            {auth.status === 'ready' && auth.context ? (
              <ButtonLink to={portalHome(auth.context.portal)} variant="primary">
                Abrir portal
              </ButtonLink>
            ) : (
              <ButtonLink to="/entrar" variant="secondary">
                Entrar
              </ButtonLink>
            )}
          </nav>
        </div>
      </header>
      <main id="conteudo">
        <Outlet />
      </main>
      <footer className="lf-site-footer">
        <div>
          <span>LogiFlow · software livre sob licença AGPL-3.0</span>
          <span>Dados exibidos são fictícios.</span>
        </div>
      </footer>
    </div>
  );
}

/** Casca das telas de autenticação e conta: marca, saída e conteúdo centralizado. */
export function AuthLayout() {
  const auth = useAuth();
  const navigate = useNavigate();
  const signedIn = auth.status !== 'anonymous' && auth.status !== 'booting';
  return (
    <div className="lf-auth">
      <a href="#conteudo" className="lf-skip-link">
        Ir para o conteúdo
      </a>
      <header className="lf-topbar">
        <Link to="/" className="lf-brand">
          <BrandMark />
          LogiFlow
        </Link>
        <div className="lf-topbar-actions">
          {auth.status === 'ready' && auth.context ? (
            <ButtonLink to={portalHome(auth.context.portal)} variant="ghost">
              Voltar ao portal
            </ButtonLink>
          ) : null}
          {signedIn ? (
            <Button
              variant="ghost"
              onClick={async () => {
                await signOut();
                void navigate('/entrar', { replace: true });
              }}
            >
              Sair
            </Button>
          ) : null}
        </div>
      </header>
      <main id="conteudo" className="lf-auth-main" tabIndex={-1}>
        <Outlet />
      </main>
    </div>
  );
}
