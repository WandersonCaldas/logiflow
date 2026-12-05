import { useEffect, useId, useRef, useState, type FormEvent, type KeyboardEvent as ReactKeyboardEvent } from 'react';
import { Link, Outlet, useLocation, useNavigate } from 'react-router';
import { useQuery } from '@tanstack/react-query';
import { notificationsApi } from '../api/endpoints';
import type { Portal } from '../api/types';
import { contextLabel, signOut, useAuth, usePermissions, useSession } from '../auth/session';
import { Button } from '../components/Button';
import { Dialog } from '../components/Dialog';
import { BrandMark, Icon } from '../components/Icon';
import { adminNav, clientNav, filterNav, headerLinks, isActive, type NavGroup } from './nav';

function SideNav({ groups, onNavigate }: { groups: NavGroup[]; onNavigate?: () => void }) {
  const { pathname } = useLocation();
  const [closed, setClosed] = useState<Record<string, boolean>>({});
  const baseId = useId();
  return (
    <nav className="lf-nav" aria-label="Navegação principal">
      <ul>
        {groups.map((g) => {
          const expanded = !closed[g.id];
          const listId = `${baseId}-${g.id}`;
          return (
            <li key={g.id} className="lf-nav-group">
              <button
                type="button"
                className="lf-nav-group-toggle"
                aria-expanded={expanded}
                aria-controls={listId}
                onClick={() => setClosed((c) => ({ ...c, [g.id]: expanded }))}
              >
                <span>{g.label}</span>
                <Icon name="chevron" size={14} />
              </button>
              <ul id={listId} hidden={!expanded}>
                {g.items.map((i) => {
                  const active = isActive(i, pathname);
                  return (
                    <li key={i.to}>
                      <Link to={i.to} aria-current={active ? 'page' : undefined} onClick={onNavigate}>
                        <Icon name={i.icon} />
                        {i.label}
                      </Link>
                    </li>
                  );
                })}
              </ul>
            </li>
          );
        })}
      </ul>
    </nav>
  );
}

function AccountMenu() {
  const [open, setOpen] = useState(false);
  const session = useSession();
  const navigate = useNavigate();
  const wrap = useRef<HTMLDivElement>(null);
  const button = useRef<HTMLButtonElement>(null);
  const menuId = useId();

  useEffect(() => {
    if (!open) return;
    const first = wrap.current?.querySelector<HTMLElement>('.lf-menu-list a, .lf-menu-list button');
    first?.focus();
    const onDoc = (e: MouseEvent) => {
      if (!wrap.current?.contains(e.target as Node)) setOpen(false);
    };
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        setOpen(false);
        button.current?.focus();
      }
    };
    document.addEventListener('mousedown', onDoc);
    document.addEventListener('keydown', onKey);
    return () => {
      document.removeEventListener('mousedown', onDoc);
      document.removeEventListener('keydown', onKey);
    };
  }, [open]);

  const onMenuKey = (e: ReactKeyboardEvent) => {
    if (e.key !== 'ArrowDown' && e.key !== 'ArrowUp') return;
    e.preventDefault();
    const items = Array.from(wrap.current?.querySelectorAll<HTMLElement>('.lf-menu-list a, .lf-menu-list button') ?? []);
    const idx = items.indexOf(document.activeElement as HTMLElement);
    const next = e.key === 'ArrowDown' ? (idx + 1) % items.length : (idx - 1 + items.length) % items.length;
    items[next]?.focus();
  };

  const user = session.data?.user;
  return (
    <div className="lf-menu" ref={wrap} onKeyDown={onMenuKey}>
      <button
        ref={button}
        type="button"
        className="lf-icon-link lf-user-button"
        aria-haspopup="true"
        aria-expanded={open}
        aria-controls={menuId}
        onClick={() => setOpen((o) => !o)}
      >
        <span className="lf-avatar" aria-hidden="true">
          {initials(user?.name)}
        </span>
        <span className="lf-user-name">{user?.name ?? 'Minha conta'}</span>
        <Icon name="chevron" size={14} className="lf-user-chevron" />
        <span className="lf-visually-hidden"> — menu da conta</span>
      </button>
      {open ? (
        <ul className="lf-menu-list" id={menuId}>
          {user ? (
            <li className="lf-menu-head" aria-hidden="true">
              <strong>{user.name}</strong>
              <br />
              <span className="lf-muted">{user.email}</span>
            </li>
          ) : null}
          <li>
            <Link to="/conta" onClick={() => setOpen(false)}>
              <Icon name="account" /> Minha conta
            </Link>
          </li>
          <li>
            <Link to="/conta/contextos" onClick={() => setOpen(false)}>
              <Icon name="swap" /> Trocar contexto
            </Link>
          </li>
          <li>
            <button
              type="button"
              onClick={async () => {
                setOpen(false);
                await signOut();
                void navigate('/entrar', { replace: true });
              }}
            >
              <Icon name="logout" /> Sair
            </button>
          </li>
        </ul>
      ) : null}
    </div>
  );
}

/** Iniciais do nome para o avatar (até duas letras). */
function initials(name?: string): string {
  // Só palavras que começam por letra (ignora "(fictícia)", "·", números).
  const words = (name ?? '').trim().split(/\s+/).filter((w) => /^\p{L}/u.test(w));
  if (words.length === 0) return '?';
  const first = words[0]?.[0] ?? '';
  const last = words.length > 1 ? (words[words.length - 1]?.[0] ?? '') : '';
  return (first + last).toUpperCase();
}

/** Contexto atual como controle compacto que leva à troca de contexto. */
function ContextSwitch({
  primary,
  secondary,
  portal,
  onNavigate,
}: {
  primary: string;
  secondary: string;
  portal: Portal;
  onNavigate?: () => void;
}) {
  if (!primary) return null;
  return (
    <Link to="/conta/contextos" className="lf-context" onClick={onNavigate}>
      <span className="lf-context-mark" aria-hidden="true">
        <Icon name={portal === 'admin' ? 'building' : 'briefcase'} />
      </span>
      <span className="lf-context-text">
        <strong>{primary}</strong>
        <span>{secondary}</span>
      </span>
      <Icon name="chevronUpDown" />
      <span className="lf-visually-hidden"> — alterar contexto</span>
    </Link>
  );
}

/** Notificações com contagem visível de não lidas (mesma consulta do painel inicial). */
function NotificationsLink({ portal, to }: { portal: Portal; to: string }) {
  const seg = portal === 'admin' ? 'admin' : 'cliente';
  const { data } = useQuery({
    queryKey: ['notifications', seg, 'unread-count'],
    queryFn: () => notificationsApi.list(seg, { unread: true, pageSize: 25 }),
    refetchInterval: 60_000,
    select: (p) => p.total,
  });
  const unread = data ?? 0;
  const label = unread > 0 ? `Notificações, ${unread} não ${unread === 1 ? 'lida' : 'lidas'}` : 'Notificações';
  return (
    <Link to={to} className={`lf-icon-link${unread > 0 ? ' lf-icon-link--alert' : ''}`} aria-label={label}>
      <Icon name="bell" size={20} />
      {unread > 0 ? (
        <span className="lf-count" aria-hidden="true">
          {unread > 99 ? '99+' : unread}
        </span>
      ) : null}
    </Link>
  );
}

/** Marca do portal: símbolo, nome e portal (invertida sobre o menu escuro). */
function PortalBrand({ portal, className }: { portal: Portal; className?: string }) {
  return (
    <Link to={portal === 'admin' ? '/admin' : '/cliente'} className={`lf-brand${className ? ` ${className}` : ''}`}>
      <BrandMark size={28} />
      <span className="lf-brand-text">
        <span>LogiFlow</span>
        <small>{portal === 'admin' ? 'Administrativo' : 'Portal do cliente'}</small>
      </span>
    </Link>
  );
}

/** Pesquisa do cabeçalho: atalho para o filtro `q` da tela ativa, sem endpoint transversal. */
function ScopeSearch() {
  const navigate = useNavigate();
  const location = useLocation();
  const [value, setValue] = useState('');
  const submit = (e: FormEvent) => {
    e.preventDefault();
    const sp = new URLSearchParams(location.search);
    if (value.trim()) sp.set('q', value.trim());
    else sp.delete('q');
    sp.delete('page');
    void navigate({ pathname: location.pathname, search: sp.toString() });
    setValue('');
    document.querySelector<HTMLInputElement>('[data-scope-search]')?.focus();
  };
  return (
    <form role="search" className="lf-topbar-search" onSubmit={submit}>
      <label className="lf-visually-hidden" htmlFor="lf-scope-search">
        Pesquisar nesta tela
      </label>
      <Icon name="search" />
      <input
        id="lf-scope-search"
        className="lf-input"
        type="search"
        placeholder="Pesquisar nesta tela"
        value={value}
        onChange={(e) => setValue(e.target.value)}
      />
    </form>
  );
}

export function PortalShell({ portal }: { portal: Portal }) {
  const auth = useAuth();
  const perms = usePermissions();
  const location = useLocation();
  const [navOpen, setNavOpen] = useState(false);
  const [sideHidden, setSideHidden] = useState(false);
  const mainRef = useRef<HTMLElement>(null);

  const groups = filterNav(portal === 'admin' ? adminNav : clientNav, perms.has);
  const searchable = groups.some((g) => g.items.some((i) => i.searchable && isActive(i, location.pathname)));
  const links = headerLinks[portal];
  const ctx = contextLabel(auth.context);

  // Ao trocar de rota, leva o foco ao título da nova página (anúncio para leitores de tela).
  // Compara com o caminho anterior (idempotente sob StrictMode, que repete efeitos na montagem).
  const lastPath = useRef(location.pathname);
  useEffect(() => {
    if (lastPath.current === location.pathname) return;
    lastPath.current = location.pathname;
    const h1 = mainRef.current?.querySelector<HTMLElement>('h1');
    (h1 ?? mainRef.current)?.focus({ preventScroll: false });
  }, [location.pathname]);

  // Tecla "/" fora de campo de texto foca a busca da tela.
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== '/' || e.ctrlKey || e.metaKey || e.altKey) return;
      const t = e.target as HTMLElement | null;
      if (t && (t.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(t.tagName))) return;
      const field = document.querySelector<HTMLInputElement>('[data-scope-search]');
      if (field) {
        e.preventDefault();
        field.focus();
      }
    };
    document.addEventListener('keydown', onKey);
    return () => document.removeEventListener('keydown', onKey);
  }, []);

  const showSide = !sideHidden;
  // Ao recolher/mostrar o menu, o foco segue para o controle que reabre/recolhe (o botão anterior deixa de existir).
  const showButton = useRef<HTMLButtonElement>(null);
  const collapseButton = useRef<HTMLButtonElement>(null);
  const toggled = useRef(false);
  useEffect(() => {
    if (!toggled.current) return;
    toggled.current = false;
    (sideHidden ? showButton.current : collapseButton.current)?.focus();
  }, [sideHidden]);
  const toggleSide = () => {
    toggled.current = true;
    setSideHidden((h) => !h);
  };
  return (
    <div className={`lf-shell${showSide ? ' lf-shell--with-nav' : ''}`}>
      <a href="#conteudo" className="lf-skip-link">
        Ir para o conteúdo
      </a>
      <header className="lf-topbar">
        <Button variant="ghost" icon className="lf-only-narrow lf-topbar-icon" onClick={() => setNavOpen(true)} aria-label="Abrir menu">
          <Icon name="menu" size={20} />
        </Button>
        {sideHidden ? (
          <Button
            ref={showButton}
            variant="ghost"
            icon
            className="lf-only-wide lf-topbar-icon"
            onClick={toggleSide}
            aria-label="Mostrar menu lateral"
            aria-expanded={false}
          >
            <Icon name="panelOpen" size={20} />
          </Button>
        ) : null}
        <PortalBrand portal={portal} className="lf-topbar-brand" />
        <span className="lf-topbar-divider lf-topbar-brand-divider" aria-hidden="true" />
        <ContextSwitch primary={ctx.primary} secondary={ctx.secondary} portal={portal} />
        <div className="lf-topbar-end">
          {searchable ? <ScopeSearch /> : null}
          <div className="lf-topbar-actions">
            {perms.has(links.notifications.cap) ? (
              <NotificationsLink portal={portal} to={links.notifications.to} />
            ) : null}
            {perms.has(links.jobs.cap) ? (
              <Link to={links.jobs.to} className="lf-icon-link" aria-label="Processamentos">
                <Icon name="jobs" size={20} />
              </Link>
            ) : null}
            <span className="lf-topbar-divider" aria-hidden="true" />
            <AccountMenu />
          </div>
        </div>
      </header>
      {showSide ? (
        <aside className="lf-sidebar" aria-label="Menu lateral">
          <div className="lf-sidebar-brand">
            <PortalBrand portal={portal} />
          </div>
          <SideNav groups={groups} />
          <div className="lf-sidebar-footer">
            <button
              ref={collapseButton}
              type="button"
              className="lf-sidebar-collapse"
              onClick={toggleSide}
              aria-label="Recolher menu lateral"
              aria-expanded
            >
              <Icon name="panel" />
              <span>Recolher menu</span>
            </button>
          </div>
        </aside>
      ) : null}
      <main id="conteudo" className="lf-main" ref={mainRef} tabIndex={-1}>
        <Outlet />
      </main>
      <Dialog open={navOpen} onClose={() => setNavOpen(false)} title="Menu" variant="nav">
        <div className="lf-nav-brand">
          <PortalBrand portal={portal} />
        </div>
        <div className="lf-nav-context">
          <ContextSwitch primary={ctx.primary} secondary={ctx.secondary} portal={portal} onNavigate={() => setNavOpen(false)} />
        </div>
        <SideNav groups={groups} onNavigate={() => setNavOpen(false)} />
      </Dialog>
    </div>
  );
}
