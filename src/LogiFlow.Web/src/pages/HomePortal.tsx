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

type MetricTone = 'primary' | 'success' | 'warning' | 'info' | 'neutral';

interface Metric {
  key: string;
  label: string;
  definition: string;
  to: string;
  icon: IconName;
  tone: MetricTone;
  state: MetricState;
  visible: boolean;
  /** Situação derivada do valor (cor e texto), quando houver leitura útil. */
  status?: (value: number) => StatusLabel;
}

const stateOf = <T,>(q: { isPending: boolean; isError: boolean; data?: T }, pick: (d: T) => number): MetricState => ({
  pending: q.isPending,
  error: q.isError,
  value: q.data === undefined ? undefined : pick(q.data),
});

/** Faixa de métricas em cartões: ícone e cor de significado, número grande, situação e definição; o cartão leva à lista filtrada. */
function MetricStrip({ metrics }: { metrics: Metric[] }) {
  const visible = metrics.filter((m) => m.visible);
  if (visible.length === 0) return null;
  return (
    <section className="lf-metrics" aria-labelledby="indicadores">
      <h2 id="indicadores" className="lf-section-title">
        Indicadores do contexto
      </h2>
      <ul>
        {visible.map((m) => {
          const ready = !m.state.pending && !m.state.error;
          const status = ready && m.status ? m.status(m.state.value ?? 0) : undefined;
          // O cartão só muda de cor para chamar atenção (alerta); estados normais mantêm a cor do indicador.
          const tone = status?.tone === 'warning' ? status.tone : m.tone;
          return (
            <li key={m.key} className={`lf-metric lf-metric--${tone}`}>
              <div className="lf-metric-top">
                <span className="lf-metric-icon" aria-hidden="true">
                  <Icon name={m.icon} size={20} />
                </span>
                <Link to={m.to} className="lf-metric-label">
                  {m.label}
                </Link>
                <Icon name="arrowRight" size={16} className="lf-metric-go" />
              </div>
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
              <span className="lf-metric-foot">
                {status ? <StatusBadge {...status} /> : null}
                <span className="lf-hint">{m.definition}</span>
              </span>
            </li>
          );
        })}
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
        <h2 id="fila-acao">
          <span className="lf-panel-icon lf-panel-icon--warning" aria-hidden="true">
            <Icon name="pulse" />
          </span>
          Fila de ação
          {!loading && items.length > 0 ? <span className="lf-panel-count">{formatCount(items.length)}</span> : null}
        </h2>
        <span className="lf-hint">Convites pendentes e processamentos recentes</span>
      </div>
      {loading ? (
        <p className="lf-queue-empty lf-muted" role="status">
          Carregando…
        </p>
      ) : items.length === 0 ? (
        <p className="lf-queue-empty lf-queue-empty--ok">
          <span className="lf-queue-ok" aria-hidden="true">
            <Icon name="check" size={20} />
          </span>
          <span>
            <strong>Nada pendente agora.</strong>
            <span className="lf-hint">Novos convites e processamentos aparecem aqui.</span>
          </span>
        </p>
      ) : (
        <ul>
          {items.map((i) => (
            <li key={i.key} className={`lf-queue-item lf-queue-item--${i.badge?.tone ?? 'neutral'}`}>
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

const pendingStatus = (v: number): StatusLabel => (v > 0 ? { label: 'Aguardando aceite', tone: 'warning' } : { label: 'Nenhum pendente', tone: 'success' });
const unreadStatus = (v: number): StatusLabel => (v > 0 ? { label: 'Para ler', tone: 'info' } : { label: 'Tudo lido', tone: 'success' });
const runningStatus = (v: number): StatusLabel => (v > 0 ? { label: 'Em execução', tone: 'info' } : { label: 'Fila livre', tone: 'success' });
const todayLabel = () => {
  const s = new Intl.DateTimeFormat('pt-BR', { weekday: 'long', day: 'numeric', month: 'long' }).format(new Date());
  return s.charAt(0).toUpperCase() + s.slice(1);
};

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
        { key: 'branches', label: 'Filiais ativas', definition: 'Recebem novas operações.', to: '/admin/estrutura/filiais?active=true', icon: 'branch', tone: 'primary', state: stateOf(branches, id), visible: canBranches },
        { key: 'depots', label: 'Depósitos ativos', definition: 'Nas filiais do contexto.', to: '/admin/estrutura/depositos?active=true', icon: 'warehouse', tone: 'info', state: stateOf(depots, id), visible: canDepots },
        { key: 'users', label: 'Usuários ativos', definition: 'Vínculos internos com acesso.', to: '/admin/acessos/usuarios?status=active', icon: 'users', tone: 'primary', state: stateOf(users, id), visible: canUsers },
        { key: 'invites', label: 'Convites pendentes', definition: 'Aguardando aceite na validade.', to: '/admin/acessos/convites?status=pending', icon: 'mail', tone: 'warning', state: stateOf(invites, total), visible: canInvites, status: pendingStatus },
        { key: 'unread', label: 'Não lidas', definition: 'Notificações ainda não lidas.', to: '/admin/notificacoes', icon: 'bell', tone: 'info', state: stateOf(unread, id), visible: canNotes, status: unreadStatus },
      ]
    : [
        { key: 'users', label: 'Pessoas ativas', definition: 'Equipe com acesso ao portal.', to: '/cliente/equipe?status=active', icon: 'users', tone: 'primary', state: stateOf(users, id), visible: canUsers },
        { key: 'invites', label: 'Convites pendentes', definition: 'Aguardando aceite na validade.', to: '/cliente/equipe/convites?status=pending', icon: 'mail', tone: 'warning', state: stateOf(invites, total), visible: canInvites, status: pendingStatus },
        { key: 'unread', label: 'Não lidas', definition: 'Notificações ainda não lidas.', to: '/cliente/notificacoes', icon: 'bell', tone: 'info', state: stateOf(unread, id), visible: canNotes, status: unreadStatus },
        {
          key: 'jobs',
          label: 'Em andamento',
          definition: 'Processamentos na fila ou em execução.',
          to: '/cliente/processamentos',
          icon: 'jobs',
          tone: 'primary',
          status: runningStatus,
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
      <PageHeader
        variant="hero"
        eyebrow={todayLabel()}
        title={first ? `Olá, ${first}` : 'Painel'}
        description={
          <>
            <Icon name={isAdmin ? 'building' : 'briefcase'} />
            <span>{`${ctx.primary} · ${ctx.secondary}`}</span>
          </>
        }
      />
      <MetricStrip metrics={metrics} />
      <div className={`lf-home-grid${canInvites || canJobs ? '' : ' lf-home-grid--single'}`}>
        {canInvites || canJobs ? <ActionQueue items={queue} loading={queueLoading} /> : null}
        <section className="lf-panel lf-shortcuts" aria-labelledby="atalhos">
          <div className="lf-panel-header">
            <h2 id="atalhos">
              <span className="lf-panel-icon" aria-hidden="true">
                <Icon name="arrowRight" />
              </span>
              Atalhos
            </h2>
          </div>
          {shortcuts.length === 0 ? (
            <p className="lf-queue-empty lf-muted">Nenhuma área liberada para o seu perfil neste contexto.</p>
          ) : (
            <ul>
              {shortcuts.map((s) => (
                <li key={s.to}>
                  <Link to={s.to}>
                    <span className="lf-shortcut-icon" aria-hidden="true">
                      <Icon name={s.icon} />
                    </span>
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
