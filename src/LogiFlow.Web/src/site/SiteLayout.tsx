import { useEffect, useRef } from 'react';
import { Link, NavLink, Outlet, useLocation } from 'react-router';
import { BrandMark, Icon } from '../components/Icon';
import { buttonClass } from '../components/Button';
import { portalHome, useAuth } from '../auth/session';
import { site, sourceRefLabel } from './config';

const primaryNav = [
  { href: '/#produto', label: 'Produto' },
  { href: '/#como-funciona', label: 'Como funciona' },
  { to: '/demonstracao', label: 'Demonstração' },
  { to: '/documentacao', label: 'Documentação' },
] as const;

function PortalAccess() {
  const auth = useAuth();
  if (auth.status === 'ready' && auth.context) {
    return (
      <Link to={portalHome(auth.context.portal)} className={buttonClass({ variant: 'primary', size: 'sm' })}>
        Abrir portal
      </Link>
    );
  }
  return (
    <Link to="/entrar" className={buttonClass({ variant: 'primary', size: 'sm' })}>
      Entrar
    </Link>
  );
}

function NavItems({ onNavigate }: { onNavigate?: () => void }) {
  return (
    <ul>
      {primaryNav.map((item) => (
        <li key={item.label}>
          {'to' in item ? (
            <NavLink to={item.to} onClick={onNavigate}>
              {item.label}
            </NavLink>
          ) : (
            <a href={item.href} onClick={onNavigate}>
              {item.label}
            </a>
          )}
        </li>
      ))}
    </ul>
  );
}

/**
 * Cabeçalho do site: marca, Produto, Como funciona, Demonstração, Documentação e Entrar (TL-01-01). Abaixo de
 * 900 px a navegação fica num `<details>` nativo, que funciona sem JavaScript no HTML prerenderizado.
 */
function SiteHeader() {
  const menu = useRef<HTMLDetailsElement>(null);
  const { pathname } = useLocation();
  const close = () => {
    if (menu.current) menu.current.open = false;
  };
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && menu.current?.open) {
        menu.current.open = false;
        menu.current.querySelector('summary')?.focus();
      }
    };
    document.addEventListener('keydown', onKey);
    return () => document.removeEventListener('keydown', onKey);
  }, []);
  useEffect(() => {
    if (menu.current) menu.current.open = false;
  }, [pathname]);
  return (
    <header className="lf-s-header">
      <div className="lf-s-header-inner">
        <Link to="/" className="lf-brand lf-s-brand" aria-label="LogiFlow, página inicial">
          <BrandMark size={28} />
          <span>LogiFlow</span>
        </Link>
        <nav className="lf-s-nav lf-s-nav--wide" aria-label="Site">
          <NavItems />
        </nav>
        <div className="lf-s-header-actions">
          <nav aria-label="Acesso aos portais">
            <PortalAccess />
          </nav>
          <details className="lf-s-menu" ref={menu}>
            <summary className={buttonClass({ variant: 'secondary', size: 'sm', icon: true })}>
              <Icon name="menu" size={20} />
              <span className="lf-visually-hidden">Menu do site</span>
            </summary>
            <nav className="lf-s-nav lf-s-nav--menu" aria-label="Site (menu)">
              <NavItems onNavigate={close} />
            </nav>
          </details>
        </div>
      </div>
    </header>
  );
}

const footerColumns = [
  {
    title: 'Produto',
    links: [
      { href: '/#produto', label: 'Visão geral' },
      { href: '/#como-funciona', label: 'Como funciona' },
      { to: '/demonstracao', label: 'Demonstração' },
      { to: '/entrar', label: 'Entrar nos portais' },
    ],
  },
  {
    title: 'Recursos',
    links: [
      { to: '/documentacao', label: 'Documentação' },
      { to: '/perguntas', label: 'Perguntas frequentes' },
      { href: site.sourceUrl, label: 'Repositório no GitHub' },
    ],
  },
  {
    title: 'Legal',
    links: [
      { to: '/licenca', label: 'Licença AGPL-3.0' },
      { to: '/licenca#terceiros', label: 'Avisos de terceiros e fontes' },
      { to: '/privacidade', label: 'Aviso de privacidade' },
    ],
  },
] as const;

/** Rodapé: documentação, licença, privacidade, versão publicada e código-fonte correspondente (RN-01-02, RNF-18). */
function SiteFooter() {
  return (
    <footer className="lf-s-footer">
      <div className="lf-s-container lf-s-footer-grid">
        <div className="lf-s-footer-brand">
          <Link to="/" className="lf-brand lf-s-brand">
            <BrandMark size={28} />
            <span>LogiFlow</span>
          </Link>
          <p>Sistema de gestão de transporte de código aberto para distribuição urbana e última milha.</p>
          <p>
            Contato: <a href={`mailto:${site.contactEmail}`}>{site.contactEmail}</a>
          </p>
        </div>
        {footerColumns.map((col) => (
          <nav key={col.title} aria-label={col.title} className="lf-s-footer-col">
            <h2>{col.title}</h2>
            <ul>
              {col.links.map((l) => (
                <li key={l.label}>{'to' in l ? <Link to={l.to}>{l.label}</Link> : <a href={l.href}>{l.label}</a>}</li>
              ))}
            </ul>
          </nav>
        ))}
      </div>
      <div className="lf-s-container lf-s-footer-meta">
        <p>
          Versão publicada <strong className="lf-mono">{site.version}</strong> ·{' '}
          <a href={site.sourceTreeUrl}>
            código-fonte correspondente (<span className="lf-mono">{sourceRefLabel()}</span>)
          </a>
        </p>
        <p>Software livre sob AGPL-3.0. Telas e registros exibidos neste site são fictícios.</p>
      </div>
    </footer>
  );
}

/**
 * Na navegação entre páginas do site, volta ao topo (ou ao fragmento) e leva o foco ao conteúdo principal, para que
 * leitor de tela e teclado comecem na página nova. A carga inicial não mexe no foco.
 */
function useRouteFocus() {
  const { pathname } = useLocation();
  // Compara com o caminho anterior (idempotente sob StrictMode, que repete efeitos na montagem).
  const last = useRef(pathname);
  useEffect(() => {
    if (last.current === pathname) return;
    last.current = pathname;
    const id = window.location.hash.slice(1);
    const target = id ? document.getElementById(decodeURIComponent(id)) : null;
    if (target) target.scrollIntoView();
    else window.scrollTo(0, 0);
    document.getElementById('conteudo')?.focus({ preventScroll: true });
  }, [pathname]);
}

/** Casca do site público (M01): cabeçalho, conteúdo e rodapé. Sem chamadas à API. */
export function SiteLayout() {
  useRouteFocus();
  // Marca a hidratação concluída (o bundle é carregado após o evento load): usada por testes e estilos opcionais.
  useEffect(() => {
    document.documentElement.dataset.lfHydrated = 'true';
  }, []);
  return (
    <div className="lf-s">
      <a href="#conteudo" className="lf-skip-link">
        Ir para o conteúdo
      </a>
      <SiteHeader />
      <main id="conteudo" tabIndex={-1}>
        <Outlet />
      </main>
      <SiteFooter />
    </div>
  );
}
