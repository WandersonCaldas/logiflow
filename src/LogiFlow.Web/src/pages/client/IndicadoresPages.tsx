import { useSearchParams } from 'react-router';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { dashboardApi } from '../../api/indicadores';
import { contextLabel, useAuth, usePermissions, useSession } from '../../auth/session';
import { ButtonLink } from '../../components/Button';
import { ErrorState, LoadingState } from '../../components/feedback';
import { Icon } from '../../components/Icon';
import { FilterSelect, PageHeader } from '../../components/Page';
import { formatDateTime } from '../../lib/format';
import { useServiceOptions } from '../operacao/shared';
import { PortalHome } from '../HomePortal';
import { apiPeriod, defaultPeriod, MetricCards, PendingPanel, PeriodFields, PeriodNote, RecentPanel } from '../indicadores/shared';
import { ReportsPage } from '../indicadores/ReportsPage';

/** Índice do portal do cliente: painel (TL-20-04) com indicadores.read-client-dashboard; senão o painel-base. */
export function ClientHome() {
  const perms = usePermissions();
  return perms.has('indicadores.read-client-dashboard') ? <ClientDashboardPage /> : <PortalHome portal="client" />;
}

/** TL-20-04 · EP-20-08: somente dados do próprio cliente, linguagem pública e sem campos internos. */
export function ClientDashboardPage() {
  const auth = useAuth();
  const session = useSession();
  const perms = usePermissions();
  const [sp, setSp] = useSearchParams();
  const def = defaultPeriod();
  const from = sp.get('from') ?? def.from;
  const to = sp.get('to') ?? def.to;
  const serviceId = sp.get('serviceId') ?? '';
  const services = useServiceOptions('client');
  const set = (changes: Record<string, string>) =>
    setSp(
      (prev) => {
        const n = new URLSearchParams(prev);
        for (const [k, v] of Object.entries(changes)) {
          if (v) n.set(k, v);
          else n.delete(k);
        }
        return n;
      },
      { replace: true },
    );
  const valid = !from || !to || from <= to;
  const query = useQuery({
    queryKey: ['cliente', 'dashboard', from, to, serviceId],
    queryFn: ({ signal }) => dashboardApi.client({ ...apiPeriod(from, to), serviceId: serviceId || undefined }, signal),
    placeholderData: keepPreviousData,
    enabled: valid,
    refetchInterval: 60_000,
  });
  const ctx = contextLabel(auth.context);
  const first = session.data?.user.name.split(' ')[0];
  const d = query.data;
  return (
    <div className="lf-page">
      <PageHeader
        variant="hero"
        eyebrow="Acompanhamento"
        title={first ? `Olá, ${first}` : 'Painel'}
        description={
          <>
            <Icon name="briefcase" />
            <span>{`${ctx.primary} · ${ctx.secondary}`}</span>
          </>
        }
        actions={
          perms.has('indicadores.read-client-report') ? (
            <ButtonLink to="/cliente/relatorios" variant="secondary">
              <Icon name="file" />
              Relatórios
            </ButtonLink>
          ) : undefined
        }
      />
      <div className="lf-indicadores-toolbar" role="group" aria-label="Filtros do painel">
        <PeriodFields from={from} to={to} onChange={(p) => set({ from: p.from, to: p.to })} />
        <FilterSelect label="Serviço" value={serviceId} onChange={(e) => set({ serviceId: e.target.value })} placeholder="Todos" options={(services.data ?? []).map((s) => ({ value: s.id, label: s.name }))} />
      </div>
      {query.isPending ? (
        <LoadingState rows={6} label="Calculando indicadores…" />
      ) : query.isError ? (
        <ErrorState error={query.error} onRetry={() => void query.refetch()} />
      ) : d ? (
        <>
          <PeriodNote from={d.from} to={d.to} updatedAt={d.updatedAt} />
          <MetricCards metrics={d.metrics} title="Seus indicadores" />
          <div className="lf-dashboard-grid">
            <PendingPanel items={d.pending} />
            <RecentPanel title="Movimentações recentes" empty="Ainda não há movimentações publicadas.">
              {d.recent.map((e, i) => (
                <li key={`${e.eventType}-${e.occurredAt}-${i}`}>
                  <span>{e.label}</span>
                  <span className="lf-hint">{[formatDateTime(e.occurredAt), e.municipality].filter(Boolean).join(' · ')}</span>
                </li>
              ))}
            </RecentPanel>
          </div>
        </>
      ) : null}
    </div>
  );
}

/** TL-20-06 · relatórios do cliente com exportação e histórico. */
export function ClientReportsPage() {
  return <ReportsPage portal="client" />;
}
