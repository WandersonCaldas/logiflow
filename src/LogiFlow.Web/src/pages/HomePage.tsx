import { useEffect } from 'react';
import { ButtonLink } from '../components/Button';
import { DataTable, type Column } from '../components/DataTable';
import { StatusBadge } from '../components/feedback';
import type { Tone } from '../lib/labels';

interface Row {
  id: string;
  route: string;
  courier: string;
  stops: number;
  volumes: number;
  status: { label: string; tone: Tone };
}

// Exemplo operacional fictício renderizado com o componente de tabela do produto.
const sample: Row[] = [
  { id: '1', route: 'RT-0412', courier: 'Equipe Norte 03', stops: 18, volumes: 64, status: { label: 'Em rota', tone: 'info' } },
  { id: '2', route: 'RT-0413', courier: 'Equipe Centro 01', stops: 22, volumes: 71, status: { label: 'Conferida', tone: 'success' } },
  { id: '3', route: 'RT-0414', courier: 'Equipe Sul 02', stops: 15, volumes: 39, status: { label: 'Divergência', tone: 'warning' } },
  { id: '4', route: 'RT-0415', courier: 'Equipe Leste 05', stops: 12, volumes: 28, status: { label: 'Aguardando', tone: 'neutral' } },
];

const columns: Column<Row>[] = [
  { key: 'route', header: 'Romaneio', render: (r) => <code>{r.route}</code> },
  { key: 'courier', header: 'Equipe', render: (r) => r.courier },
  { key: 'stops', header: 'Paradas', align: 'right', render: (r) => r.stops },
  { key: 'volumes', header: 'Volumes', align: 'right', render: (r) => r.volumes },
  { key: 'status', header: 'Situação', render: (r) => <StatusBadge {...r.status} /> },
];

const steps = [
  ['Solicitar', 'Coletas e encomendas pelo portal do cliente ou por importação.'],
  ['Organizar', 'Entrada, triagem e custódia por depósito com leitura de etiquetas.'],
  ['Expedir', 'Roteiros, romaneios e conferência de saída por volume.'],
  ['Entregar', 'Tentativas, ocorrências e comprovantes com trilha completa.'],
  ['Conciliar', 'Faturamento, comissões e indicadores de prazo.'],
] as const;

/** Placeholder do site institucional (PK-02 entrega o site prerenderizado completo). */
export function HomePage() {
  useEffect(() => {
    document.title = 'LogiFlow · Controle a operação, da coleta à entrega';
  }, []);
  return (
    <>
      <section className="lf-hero" aria-labelledby="hero-title">
        <div className="lf-hero-copy">
          <h1 id="hero-title">Controle a operação, da coleta à entrega</h1>
          <p>
            Sistema operacional logístico para transportadoras de última milha: portais administrativo e do cliente,
            custódia por volume e trilha auditável de cada movimento.
          </p>
          <div className="lf-row">
            <ButtonLink to="/entrar" variant="primary">
              Ver demonstração
            </ButtonLink>
          </div>
        </div>
        <div className="lf-hero-visual">
          <div className="lf-panel">
            <div className="lf-panel-header lf-row-between">
              <h2 style={{ fontSize: 14 }}>Expedição · Depósito Centro</h2>
              <span className="lf-hint">Exemplo fictício</span>
            </div>
            <div className="lf-panel-body">
              <DataTable caption="Romaneios do turno (exemplo fictício)" columns={columns} rows={sample} rowKey={(r) => r.id} />
            </div>
          </div>
        </div>
      </section>
      <section aria-labelledby="fluxo-title">
        <h2 id="fluxo-title" className="lf-visually-hidden">
          Fluxo da operação
        </h2>
        <ol className="lf-steps">
          {steps.map(([title, text]) => (
            <li key={title}>
              <strong>{title}</strong>
              <span className="lf-muted">{text}</span>
            </li>
          ))}
        </ol>
      </section>
    </>
  );
}
