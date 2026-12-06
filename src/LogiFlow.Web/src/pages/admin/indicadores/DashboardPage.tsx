import { useSearchParams } from 'react-router';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { dashboardApi } from '../../../api/indicadores';
import { contextLabel, useAuth, usePermissions, useSession } from '../../../auth/session';
import { ButtonLink } from '../../../components/Button';
import { ErrorState, LoadingState } from '../../../components/feedback';
import { Icon } from '../../../components/Icon';
import { FilterSelect, PageHeader } from '../../../components/Page';
import { formatDateTime } from '../../../lib/format';
import { useServiceOptions } from '../../operacao/shared';
import { PortalHome } from '../../HomePortal';
import { branchOptions, useBranches } from '../cadastros/shared';
import { apiPeriod, defaultPeriod, MetricCards, PendingPanel, PeriodFields, PeriodNote, RecentPanel } from '../../indicadores/shared';

/** Índice do portal administrativo: painel operacional (TL-20-03) com indicadores.read-dashboard; senão o painel-base. */
export function AdminHome() {
  const perms = usePermissions();
  return perms.has('indicadores.read-dashboard') ? <AdminDashboardPage /> : <PortalHome portal="admin" />;
}

/** TL-20-03 · EP-20-07: métricas com detalhamento, pendências atuais e eventos recentes no escopo da sessão. */
export function AdminDashboardPage() {
  const auth = useAuth();
  const session = useSession();
  const perms = usePermissions();
  const [sp, setSp] = useSearchParams();
  const def = defaultPeriod();
  const from = sp.get('from') ?? def.from;
  const to = sp.get('to') ?? def.to;
  const branchId = sp.get('branchId') ?? '';
  const serviceId = sp.get('serviceId') ?? '';
  const branches = useBranches();
  const services = useServiceOptions('admin');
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
    queryKey: ['admin', 'dashboard', from, to, branchId, serviceId],
    queryFn: ({ signal }) => dashboardApi.admin({ ...apiPeriod(from, to), branchId: branchId || undefined, serviceId: serviceId || undefined }, signal),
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
        eyebrow="Painel operacional"
        title={first ? `Olá, ${first}` : 'Painel'}
        description={
          <>
            <Icon name="building" />
            <span>{`${ctx.primary} · ${ctx.secondary}`}</span>
          </>
        }
        actions={
          perms.has('indicadores.read-report') ? (
            <ButtonLink to="/admin/indicadores/relatorios" variant="secondary">
              <Icon name="file" />
              Relatórios
            </ButtonLink>
          ) : undefined
        }
      />
      <div className="lf-indicadores-toolbar" role="group" aria-label="Filtros do painel">
        <PeriodFields from={from} to={to} onChange={(p) => set({ from: p.from, to: p.to })} />
        {perms.has('organizacao.read-branches') ? (
          <FilterSelect label="Filial" value={branchId} onChange={(e) => set({ branchId: e.target.value })} placeholder="Todas do escopo" options={branchOptions(branches.data, branchId ? [branchId] : [])} />
        ) : null}
        <FilterSelect label="Serviço" value={serviceId} onChange={(e) => set({ serviceId: e.target.value })} placeholder="Todos" options={(services.data ?? []).map((s) => ({ value: s.id, label: `${s.code} · ${s.name}` }))} />
      </div>
      {query.isPending ? (
        <LoadingState rows={6} label="Calculando indicadores…" />
      ) : query.isError ? (
        <ErrorState error={query.error} onRetry={() => void query.refetch()} />
      ) : d ? (
        <>
          <PeriodNote from={d.from} to={d.to} updatedAt={d.updatedAt} />
          <MetricCards metrics={d.metrics} />
          <div className="lf-dashboard-grid">
            <PendingPanel items={d.pending} />
            <RecentPanel title="Eventos recentes" empty="Nenhum evento recente no escopo.">
              {d.recent.map((e) => (
                <li key={e.id}>
                  <span>{e.summary}</span>
                  <span className="lf-hint">{formatDateTime(e.occurredAt)}</span>
                </li>
              ))}
            </RecentPanel>
          </div>
        </>
      ) : null}
    </div>
  );
}
