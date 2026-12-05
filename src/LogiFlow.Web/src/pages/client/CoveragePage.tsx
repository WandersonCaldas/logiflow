import { useQuery } from '@tanstack/react-query';
import { servicesApi } from '../../api/cadastros';
import type { ClientServiceView } from '../../api/cadastros-types';
import { usePermissions } from '../../auth/session';
import type { Column } from '../../components/DataTable';
import { DataTable } from '../../components/DataTable';
import { EligibilityPanel } from '../../components/EligibilityPanel';
import { ErrorState, LoadingState } from '../../components/feedback';
import { PageHeader } from '../../components/Page';
import { proofKindLabels, serviceKinds } from '../admin/cadastros/shared';

const columns: Column<ClientServiceView>[] = [
  { key: 'name', header: 'Serviço', wrap: true, render: (s) => s.name },
  { key: 'kind', header: 'Tipo', render: (s) => serviceKinds[s.kind] ?? s.kind },
  { key: 'limits', header: 'Limites', wrap: true, muted: true, render: (s) => `${s.maxVolumeKg} kg por volume · ${s.maxShipmentKg} kg por remessa · até ${s.maxVolumes} volumes` },
  { key: 'proofs', header: 'Comprovação', wrap: true, muted: true, render: (s) => s.proofKinds.map((k) => proofKindLabels[k] ?? k).join(', ') || '—' },
];

/** TL-06-03 (portal do cliente) · Consulta de cobertura e serviços disponíveis (`/cliente/cobertura`). */
export function CoveragePage() {
  const perms = usePermissions();
  const services = useQuery({
    queryKey: ['client', 'services', 'list'],
    queryFn: ({ signal }) => servicesApi.listClient({ pageSize: 100, sort: 'name' }, signal),
    enabled: perms.has('servicos.read-client') || perms.has('servicos.check-client'),
  });
  return (
    <div className="lf-page lf-cadastros">
      <PageHeader title="Cobertura" crumbs={[{ label: 'Cobertura' }]} description="Verifique se um endereço é atendido e se o pedido cabe no serviço antes de solicitar." />
      <section className="lf-panel" aria-labelledby="cobertura-consulta">
        <h2 id="cobertura-consulta" className="lf-section-title">
          Consultar elegibilidade
        </h2>
        <EligibilityPanel portal="client" />
      </section>
      <section className="lf-stack-sm" aria-labelledby="cobertura-servicos">
        <h2 id="cobertura-servicos" className="lf-section-title">
          Serviços disponíveis
        </h2>
        {services.isPending ? (
          <LoadingState rows={3} />
        ) : services.isError ? (
          <ErrorState error={services.error} onRetry={() => void services.refetch()} />
        ) : services.data.items.length === 0 ? (
          <p className="lf-hint">Nenhum serviço disponível para sua empresa.</p>
        ) : (
          <DataTable caption="Serviços disponíveis" columns={columns} rows={services.data.items} rowKey={(s) => s.id} />
        )}
      </section>
    </div>
  );
}
