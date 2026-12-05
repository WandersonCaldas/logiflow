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
                {g.label}
                <Icon name="chevron" />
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
        className="lf-icon-link"
        aria-haspopup="true"
        aria-expanded={open}
        aria-controls={menuId}
        onClick={() => setOpen((o) => !o)}
      >
        <Icon name="account" size={20} />
        <span className="lf-hide-mobile">{user?.name ?? 'Minha conta'}</span>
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

function UnreadBadge({ portal }: { portal: Portal }) {
  const seg = portal === 'admin' ? 'admin' : 'cliente';
  const { data } = useQuery({
    queryKey: ['notifications', seg, 'unread-count'],
    queryFn: () => notificationsApi.list(seg, { unread: true, pageSize: 25 }),
    refetchInterval: 60_000,
    select: (p) => p.total,
  });
  if (!data) return null;
  return (
    <span className="lf-count" aria-hidden="true">
      {data > 99 ? '99+' : data}
    </span>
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
  return (
    <div className={`lf-shell${showSide ? ' lf-shell--with-nav' : ''}`}>
      <a href="#conteudo" className="lf-skip-link">
        Ir para o conteúdo
      </a>
      <header className="lf-topbar">
        <Button variant="ghost" icon className="lf-only-narrow" onClick={() => setNavOpen(true)} aria-label="Abrir menu">
          <Icon name="menu" size={20} />
        </Button>
        <Button
          variant="ghost"
          icon
          className="lf-only-wide"
          onClick={() => setSideHidden((h) => !h)}
          aria-label={sideHidden ? 'Mostrar menu lateral' : 'Recolher menu lateral'}
          aria-expanded={!sideHidden}
        >
          <Icon name="menu" size={20} />
        </Button>
        <Link to={portal === 'admin' ? '/admin' : '/cliente'} className="lf-brand">
          <BrandMark />
          LogiFlow
          <small>{portal === 'admin' ? 'Administrativo' : 'Cliente'}</small>
        </Link>
        <div className="lf-context" aria-label="Contexto atual">
          <strong>{ctx.primary}</strong>
          <span>{ctx.secondary}</span>
        </div>
        {searchable ? <ScopeSearch /> : null}
        <div className="lf-topbar-actions">
          {perms.has(links.notifications.cap) ? (
            <Link to={links.notifications.to} className="lf-icon-link" aria-label="Notificações">
              <Icon name="bell" size={20} />
              <UnreadBadge portal={portal} />
            </Link>
          ) : null}
          {perms.has(links.jobs.cap) ? (
            <Link to={links.jobs.to} className="lf-icon-link" aria-label="Processamentos">
              <Icon name="jobs" size={20} />
            </Link>
          ) : null}
          <AccountMenu />
        </div>
      </header>
      {showSide ? (
        <aside className="lf-sidebar">
          <SideNav groups={groups} />
        </aside>
      ) : null}
      <main id="conteudo" className="lf-main" ref={mainRef} tabIndex={-1}>
        <Outlet />
      </main>
      <Dialog open={navOpen} onClose={() => setNavOpen(false)} title="Menu" variant="nav">
        <SideNav groups={groups} onNavigate={() => setNavOpen(false)} />
      </Dialog>
    </div>
  );
}
