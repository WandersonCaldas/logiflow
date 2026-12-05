import { Link } from 'react-router';
import { useQuery } from '@tanstack/react-query';
import { adminAccessApi, clientTeamApi, jobsApi, notificationsApi, orgApi } from '../api/endpoints';
import type { InvitationView, JobView, Page, Portal } from '../api/types';
import { contextLabel, useAuth, usePermissions, useSession } from '../auth/session';
import { StatusBadge } from '../components/feedback';
import { Icon, type IconName } from '../components/Icon';
import { PageHeader } from '../components/Page';
import { adminNav, clientNav, filterNav, headerLinks } from '../layouts/nav';
import { formatCount, formatDate } from '../lib/format';
import { invitationStatus, jobKindLabel, jobStatus, type StatusLabel } from '../lib/labels';

/** Menor página aceita pelo contrato `Q` (docs/fundacao/api.md): os totais vêm de `Page.total`. */
const MIN_PAGE = 25;
const ACTIVE_JOBS = new Set(['queued', 'running']);

interface MetricState {
  pending: boolean;
  error: boolean;
  value?: number;
}

interface Metric {
  key: string;
  label: string;
  definition: string;
  to: string;
  state: MetricState;
  visible: boolean;
}

const stateOf = <T,>(q: { isPending: boolean; isError: boolean; data?: T }, pick: (d: T) => number): MetricState => ({
  pending: q.isPending,
  error: q.isError,
  value: q.data === undefined ? undefined : pick(q.data),
});

function MetricStrip({ metrics }: { metrics: Metric[] }) {
  const visible = metrics.filter((m) => m.visible);
  if (visible.length === 0) return null;
  return (
    <section className="lf-metrics" aria-labelledby="indicadores">
      <h2 id="indicadores" className="lf-visually-hidden">
        Indicadores do contexto
      </h2>
      <ul>
        {visible.map((m) => (
          <li key={m.key} className="lf-metric">
            <Link to={m.to} className="lf-metric-label">
              {m.label}
              <Icon name="chevronRight" size={14} />
            </Link>
            <span className="lf-metric-value">
              {m.state.pending ? (
                <span className="lf-metric-loading">
                  <span aria-hidden="true">—</span>
                  <span className="lf-visually-hidden">Carregando</span>
                </span>
              ) : m.state.error ? (
                <span className="lf-metric-na">Indisponível</span>
              ) : (
                formatCount(m.state.value ?? 0)
              )}
            </span>
            <span className="lf-hint">{m.definition}</span>
          </li>
        ))}
      </ul>
    </section>
  );
}

interface QueueItem {
  key: string;
  icon: IconName;
  title: string;
  meta: string;
  to: string;
  badge?: StatusLabel;
}

function ActionQueue({ items, loading }: { items: QueueItem[]; loading: boolean }) {
  return (
    <section className="lf-panel lf-queue" aria-labelledby="fila-acao">
      <div className="lf-panel-header">
        <h2 id="fila-acao">Fila de ação</h2>
        <span className="lf-hint">Convites pendentes e processamentos recentes</span>
      </div>
      {loading ? (
        <p className="lf-queue-empty lf-muted" role="status">
          Carregando…
        </p>
      ) : items.length === 0 ? (
        <p className="lf-queue-empty">
          <Icon name="check" />
          Nada pendente agora.
        </p>
      ) : (
        <ul>
          {items.map((i) => (
            <li key={i.key}>
              <span className="lf-queue-icon" aria-hidden="true">
                <Icon name={i.icon} />
              </span>
              <span className="lf-queue-text">
                <Link to={i.to}>{i.title}</Link>
                <span className="lf-hint">{i.meta}</span>
              </span>
              {i.badge ? <StatusBadge {...i.badge} /> : null}
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

const total = (p: Page<unknown>) => p.total;

/**
 * Painel inicial: faixa de métricas (totais das listas com página mínima), fila de ação curta e atalhos.
 * Cada consulta só roda com a capacidade correspondente na sessão.
 */
export function PortalHome({ portal }: { portal: Portal }) {
  const auth = useAuth();
  const session = useSession();
  const perms = usePermissions();
  const ctx = contextLabel(auth.context);
  const links = headerLinks[portal];
  const isAdmin = portal === 'admin';
  const seg = isAdmin ? 'admin' : 'cliente';
  const base = isAdmin ? '/admin' : '/cliente';

  const canBranches = isAdmin && perms.has('organizacao.read-branches');
  const canDepots = isAdmin && perms.has('organizacao.read-depots');
  const canUsers = isAdmin ? perms.has('acesso.read') : perms.has('acesso.read-team');
  const canInvites = isAdmin ? perms.has('acesso.invite') : perms.has('acesso.invite-team');
  const canNotes = perms.has(links.notifications.cap);
  const canJobs = perms.has(links.jobs.cap);

  const branches = useQuery({
    queryKey: ['admin', 'branches', 'metric-active'],
    queryFn: ({ signal }) => orgApi.listBranches({ pageSize: MIN_PAGE, active: true }, signal),
    select: total,
    enabled: canBranches,
  });
  const depots = useQuery({
    queryKey: ['admin', 'depots', 'metric-active'],
    queryFn: ({ signal }) => orgApi.listDepots({ pageSize: MIN_PAGE, active: true }, signal),
    select: total,
    enabled: canDepots,
  });
  const users = useQuery({
    queryKey: [seg, 'users', 'metric-active'],
    queryFn: ({ signal }) =>
      isAdmin
        ? adminAccessApi.listUsers({ pageSize: MIN_PAGE, status: 'active' }, signal)
        : clientTeamApi.list({ pageSize: MIN_PAGE, status: 'active' }, signal),
    select: total,
    enabled: canUsers,
  });
  const invites = useQuery<Page<InvitationView>>({
    queryKey: [seg, 'invitations', 'metric-pending'],
    queryFn: ({ signal }) =>
      isAdmin
        ? adminAccessApi.listInvitations({ pageSize: MIN_PAGE, status: 'pending' }, signal)
        : clientTeamApi.listInvitations({ pageSize: MIN_PAGE, status: 'pending' }, signal),
    enabled: canInvites,
  });
  // Mesma chave e consulta do contador do cabeçalho: um único pedido para os dois.
  const unread = useQuery({
    queryKey: ['notifications', seg, 'unread-count'],
    queryFn: () => notificationsApi.list(seg, { unread: true, pageSize: MIN_PAGE }),
    select: total,
    enabled: canNotes,
  });
  const jobs = useQuery<Page<JobView>>({
    queryKey: ['jobs', seg, 'recent'],
    queryFn: ({ signal }) => jobsApi.list(seg, { pageSize: MIN_PAGE }, signal),
    enabled: canJobs,
  });

  const id = (n: number) => n;
  const metrics: Metric[] = isAdmin
    ? [
        { key: 'branches', label: 'Filiais ativas', definition: 'Recebem novas operações.', to: '/admin/estrutura/filiais?active=true', state: stateOf(branches, id), visible: canBranches },
        { key: 'depots', label: 'Depósitos ativos', definition: 'Nas filiais do contexto.', to: '/admin/estrutura/depositos?active=true', state: stateOf(depots, id), visible: canDepots },
        { key: 'users', label: 'Usuários ativos', definition: 'Vínculos internos com acesso.', to: '/admin/acessos/usuarios?status=active', state: stateOf(users, id), visible: canUsers },
        { key: 'invites', label: 'Convites pendentes', definition: 'Aguardando aceite na validade.', to: '/admin/acessos/convites?status=pending', state: stateOf(invites, total), visible: canInvites },
        { key: 'unread', label: 'Não lidas', definition: 'Notificações ainda não lidas.', to: '/admin/notificacoes', state: stateOf(unread, id), visible: canNotes },
      ]
    : [
        { key: 'users', label: 'Pessoas ativas', definition: 'Equipe com acesso ao portal.', to: '/cliente/equipe?status=active', state: stateOf(users, id), visible: canUsers },
        { key: 'invites', label: 'Convites pendentes', definition: 'Aguardando aceite na validade.', to: '/cliente/equipe/convites?status=pending', state: stateOf(invites, total), visible: canInvites },
        { key: 'unread', label: 'Não lidas', definition: 'Notificações ainda não lidas.', to: '/cliente/notificacoes', state: stateOf(unread, id), visible: canNotes },
        {
          key: 'jobs',
          label: 'Em andamento',
          definition: 'Processamentos na fila ou em execução.',
          to: '/cliente/processamentos',
          state: stateOf(jobs, (p) => p.items.filter((j) => ACTIVE_JOBS.has(j.status)).length),
          visible: canJobs,
        },
      ];

  const queue: QueueItem[] = [
    ...(invites.data?.items ?? [])
      .filter((i) => i.status === 'pending')
      .slice(0, 4)
      .map((i) => ({
      key: `i-${i.id}`,
      icon: 'mail' as const,
      title: `Convite para ${i.email}`,
      meta: `Expira em ${formatDate(i.expiresAt)}`,
      to: isAdmin ? '/admin/acessos/convites?status=pending' : '/cliente/equipe/convites?status=pending',
      badge: invitationStatus[i.status],
      })),
    ...(jobs.data?.items ?? []).slice(0, 4).map((j) => ({
      key: `j-${j.id}`,
      icon: 'jobs' as const,
      title: jobKindLabel(j.kind),
      meta: j.total > 0 ? `${formatCount(j.progress)} de ${formatCount(j.total)} itens` : `Iniciado em ${formatDate(j.createdAt)}`,
      to: `${base}/processamentos?detalhe=${encodeURIComponent(j.id)}`,
      badge: jobStatus[j.status],
    })),
  ];
  const queueLoading = (canInvites && invites.isPending) || (canJobs && jobs.isPending);

  const shortcuts = filterNav(isAdmin ? adminNav : clientNav, perms.has)
    .flatMap((g) => g.items)
    .filter((i) => i.to !== '/admin' && i.to !== '/cliente');
  if (canNotes) shortcuts.push({ label: 'Notificações', to: links.notifications.to, icon: 'bell', any: [] });
  if (canJobs) shortcuts.push({ label: 'Processamentos', to: links.jobs.to, icon: 'jobs', any: [] });

  const first = session.data?.user.name.split(' ')[0];
  return (
    <div className="lf-page">
      <PageHeader title={first ? `Olá, ${first}` : 'Painel'} description={`${ctx.primary} · ${ctx.secondary}`} />
      <MetricStrip metrics={metrics} />
      <div className={`lf-home-grid${canInvites || canJobs ? '' : ' lf-home-grid--single'}`}>
        {canInvites || canJobs ? <ActionQueue items={queue} loading={queueLoading} /> : null}
        <section className="lf-panel lf-shortcuts" aria-labelledby="atalhos">
          <div className="lf-panel-header">
            <h2 id="atalhos">Atalhos</h2>
          </div>
          {shortcuts.length === 0 ? (
            <p className="lf-queue-empty lf-muted">Nenhuma área liberada para o seu perfil neste contexto.</p>
          ) : (
            <ul>
              {shortcuts.map((s) => (
                <li key={s.to}>
                  <Link to={s.to}>
                    <Icon name={s.icon} />
                    <span>{s.label}</span>
                    <Icon name="arrowRight" size={14} className="lf-shortcut-arrow" />
                  </Link>
                </li>
              ))}
            </ul>
          )}
        </section>
      </div>
    </div>
  );
}
