import { Link } from 'react-router';
import type { Portal } from '../api/types';
import { contextLabel, useAuth, usePermissions, useSession } from '../auth/session';
import { Icon } from '../components/Icon';
import { PageHeader } from '../components/Page';
import { adminNav, clientNav, filterNav, headerLinks } from '../layouts/nav';

/** Painel inicial dos portais: contexto e atalhos permitidos (métricas chegam com o M20). */
export function PortalHome({ portal }: { portal: Portal }) {
  const auth = useAuth();
  const session = useSession();
  const perms = usePermissions();
  const ctx = contextLabel(auth.context);
  const links = headerLinks[portal];
  const shortcuts = filterNav(portal === 'admin' ? adminNav : clientNav, perms.has)
    .flatMap((g) => g.items)
    .filter((i) => i.to !== '/admin' && i.to !== '/cliente');
  if (perms.has(links.notifications.cap)) shortcuts.push({ label: 'Notificações', to: links.notifications.to, icon: 'bell', any: [] });
  if (perms.has(links.jobs.cap)) shortcuts.push({ label: 'Processamentos', to: links.jobs.to, icon: 'jobs', any: [] });
  const first = session.data?.user.name.split(' ')[0];
  return (
    <div className="lf-page">
      <PageHeader title={first ? `Olá, ${first}` : 'Painel'} description={`${ctx.primary} · ${ctx.secondary}`} />
      <section className="lf-panel" aria-labelledby="atalhos">
        <div className="lf-panel-header">
          <h2 id="atalhos">Acesso rápido</h2>
        </div>
        <ul className="lf-panel-body lf-grid-2" style={{ listStyle: 'none', margin: 0 }}>
          {shortcuts.map((s) => (
            <li key={s.to}>
              <Link to={s.to} className="lf-choice-item" style={{ textDecoration: 'none', color: 'inherit', justifyContent: 'flex-start' }}>
                <Icon name={s.icon} size={20} />
                <strong>{s.label}</strong>
              </Link>
            </li>
          ))}
          {shortcuts.length === 0 ? <li className="lf-muted">Nenhuma área liberada para o seu perfil neste contexto.</li> : null}
        </ul>
      </section>
      <p className="lf-hint">Indicadores e filas operacionais aparecem aqui conforme os módulos de operação forem habilitados.</p>
    </div>
  );
}
