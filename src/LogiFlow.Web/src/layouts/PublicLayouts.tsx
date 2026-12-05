import { Link, Outlet, useLocation, useNavigate } from 'react-router';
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

/** Elemento gráfico da marca: rota entre duas coordenadas sobre uma malha discreta (SVG próprio, sem imagem externa). */
function RouteArt() {
  return (
    <svg className="lf-auth-art" viewBox="0 0 480 300" aria-hidden="true" focusable="false">
      <defs>
        <pattern id="lf-auth-grid" width="24" height="24" patternUnits="userSpaceOnUse">
          <path d="M24 0H0v24" fill="none" stroke="currentColor" strokeOpacity="0.12" strokeWidth="1" />
        </pattern>
      </defs>
      <rect width="480" height="300" fill="url(#lf-auth-grid)" />
      <path d="M0 228c72-6 108-40 156-38s78 34 130 22 70-64 118-82 56-8 76-14" fill="none" stroke="currentColor" strokeOpacity="0.16" strokeWidth="1" />
      <path d="M0 96c60 10 96 48 150 44s90-52 140-46 84 54 190 40" fill="none" stroke="currentColor" strokeOpacity="0.1" strokeWidth="1" />
      <path
        className="lf-auth-art-route"
        d="M72 228h96a24 24 0 0 0 24-24v-48a24 24 0 0 1 24-24h120a24 24 0 0 0 24-24V84"
        fill="none"
        stroke="currentColor"
        strokeWidth="2"
        strokeLinecap="round"
        strokeLinejoin="round"
        strokeDasharray="2 8"
      />
      <circle cx="72" cy="228" r="9" fill="none" stroke="currentColor" strokeWidth="2" />
      <circle cx="72" cy="228" r="3" fill="currentColor" />
      <circle cx="360" cy="84" r="9" fill="currentColor" />
      <circle cx="360" cy="84" r="18" fill="none" stroke="currentColor" strokeOpacity="0.35" strokeWidth="1" />
      <text x="92" y="252" className="lf-auth-art-label">A · 23,55 S · 46,63 O</text>
      <text x="252" y="56" className="lf-auth-art-label">B · 22,91 S · 43,17 O</text>
    </svg>
  );
}

/**
 * Casca das telas de autenticação: painel de marca em verde-petróleo (≥1024 px) e formulário centrado. Em telas
 * estreitas, só a marca no topo e o formulário. "Minha conta" usa a variante simples, sem painel de marca.
 */
export function AuthLayout() {
  const auth = useAuth();
  const navigate = useNavigate();
  const { pathname } = useLocation();
  const signedIn = auth.status !== 'anonymous' && auth.status !== 'booting';
  const plain = pathname === '/conta';
  const actions = signedIn ? (
      <nav className="lf-auth-actions" aria-label="Sessão">
        {auth.status === 'ready' && auth.context ? (
          <ButtonLink to={portalHome(auth.context.portal)} variant="ghost" size="sm">
            Voltar ao portal
          </ButtonLink>
        ) : null}
        {signedIn ? (
          <Button
            variant="ghost"
            size="sm"
            onClick={async () => {
              await signOut();
              void navigate('/entrar', { replace: true });
            }}
          >
            Sair
          </Button>
        ) : null}
      </nav>
    ) : null;
  return (
    <div className={`lf-auth${plain ? ' lf-auth--plain' : ''}`}>
      <a href="#conteudo" className="lf-skip-link">
        Ir para o conteúdo
      </a>
      <header className="lf-auth-brand">
        <Link to="/" className="lf-brand">
          <BrandMark />
          <span>LogiFlow</span>
        </Link>
        {plain ? null : (
          <div className="lf-auth-brand-body">
            <p className="lf-auth-display">Cada volume no lugar certo, da coleta à entrega.</p>
            <p className="lf-auth-lead">
              Portais administrativo e do cliente para operar coleta, custódia, expedição e entrega com trilha auditável.
            </p>
            <RouteArt />
          </div>
        )}
        {plain ? null : <p className="lf-auth-foot">Software livre · AGPL-3.0 · Dados de demonstração fictícios</p>}
      </header>
      {actions}
      <main id="conteudo" className="lf-auth-main" tabIndex={-1}>
        <Outlet />
      </main>
    </div>
  );
}
