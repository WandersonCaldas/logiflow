import type { ReactNode } from 'react';
import { DataTable, type Column } from '../components/DataTable';
import { Progress, StatusBadge } from '../components/feedback';
import { Icon } from '../components/Icon';
import {
  actionQueue,
  dashboardMetrics,
  deliveriesByHour,
  depot,
  expeditionMetrics,
  manifests,
  returnCase,
  scans,
  shift,
  tracking,
  type ManifestRow,
  type Metric,
  type QueueRow,
  type ScanRow,
  type TimelineEvent,
} from './demo-data';

/**
 * Recortes de interface renderizados com os componentes reais do produto (tabela, situação, progresso) e dados
 * fictícios locais. Somente leitura: nenhum recorte chama a API.
 */

export function FictitiousTag({ children = 'Dados fictícios' }: { children?: ReactNode }) {
  return (
    <span className="lf-s-tag">
      <Icon name="info" size={14} />
      {children}
    </span>
  );
}

export function MetricStrip({ metrics }: { metrics: Metric[] }) {
  return (
    <dl className="lf-s-metrics">
      {metrics.map((m) => (
        <div key={m.label}>
          <dt>{m.label}</dt>
          <dd>
            <span className="lf-s-metric-value">{m.value}</span>
            <span className="lf-s-metric-detail">{m.detail}</span>
          </dd>
        </div>
      ))}
    </dl>
  );
}

const manifestCode: Column<ManifestRow> = { key: 'code', header: 'Romaneio', render: (r) => <code>{r.code}</code> };
const manifestTeam: Column<ManifestRow> = { key: 'team', header: 'Equipe', render: (r) => r.team };
const manifestTail: Column<ManifestRow>[] = [
  { key: 'stops', header: 'Paradas', align: 'right', render: (r) => r.stops },
  { key: 'check', header: 'Conferência', render: (r) => <Progress value={r.checked} max={r.volumes} label={`Conferência do ${r.code}`} /> },
  { key: 'status', header: 'Situação', render: (r) => <StatusBadge {...r.status} /> },
];

// Na abertura, sem a coluna de paradas: o recorte cabe sem quebrar o nome das equipes.
const manifestColumns: Column<ManifestRow>[] = [manifestCode, manifestTeam, ...manifestTail.slice(1)];

const manifestColumnsFull: Column<ManifestRow>[] = [
  manifestCode,
  manifestTeam,
  { key: 'area', header: 'Área', render: (r) => r.area, muted: true },
  { key: 'dock', header: 'Doca', render: (r) => r.dock },
  ...manifestTail,
];

/** Cabeçalho de janela de portal, com trilha de navegação e marcação de dados fictícios. */
export function ShotChrome({ trail, children, portal = 'Portal administrativo' }: { trail: string[]; children: ReactNode; portal?: string }) {
  return (
    <div className="lf-s-shot">
      <div className="lf-s-shot-bar">
        <span className="lf-s-shot-portal">{portal}</span>
        <span className="lf-s-shot-trail">
          {trail.map((t, i) => (
            <span key={t}>
              {i > 0 ? <Icon name="chevronRight" size={12} /> : null}
              {t}
            </span>
          ))}
        </span>
        <FictitiousTag />
      </div>
      <div className="lf-s-shot-body">{children}</div>
    </div>
  );
}

/** Recorte do painel de expedição usado na abertura da landing. */
export function ExpeditionShot() {
  return (
    <ShotChrome trail={['Operação', 'Expedição']}>
      <div className="lf-s-shot-head">
        <div>
          <p className="lf-s-shot-title">Expedição · {depot}</p>
          <p className="lf-s-shot-sub">{shift}</p>
        </div>
        <span className="lf-s-live">
          <span aria-hidden="true" className="lf-s-live-dot" />
          Leitura ativa · Doca D4
        </span>
      </div>
      <MetricStrip metrics={expeditionMetrics} />
      <DataTable caption="Romaneios do turno no Depósito Centro (exemplo fictício)" columns={manifestColumns} rows={manifests} rowKey={(r) => r.id} />
    </ShotChrome>
  );
}

const scanColumns: Column<ScanRow>[] = [
  { key: 'time', header: 'Hora', render: (r) => <span className="lf-mono">{r.time}</span> },
  { key: 'volume', header: 'Volume', render: (r) => <code>{r.volume}</code> },
  { key: 'manifest', header: 'Romaneio', render: (r) => <code>{r.manifest}</code> },
  { key: 'result', header: 'Resultado', render: (r) => <StatusBadge {...r.result} /> },
];

const queueColumns: Column<QueueRow>[] = [
  { key: 'item', header: 'Pendência', render: (r) => r.item },
  { key: 'ref', header: 'Referência', render: (r) => <code>{r.reference}</code> },
  { key: 'owner', header: 'Responsável', render: (r) => r.owner, muted: true },
  { key: 'due', header: 'Prazo', align: 'right', render: (r) => r.due },
  { key: 'status', header: 'Situação', render: (r) => <StatusBadge {...r.status} /> },
];

/** Gráfico de barras com alternativa tabular (design.md: "Painel e gráfico"). */
export function DeliveriesChart() {
  const max = Math.max(...deliveriesByHour.map((d) => Math.max(d.done, d.planned)));
  const h = 120;
  const bw = 26;
  const gap = 18;
  const width = deliveriesByHour.length * (bw + gap);
  return (
    <figure className="lf-s-chart">
      <figcaption>
        <span>Entregas concluídas por faixa horária</span>
        <span className="lf-s-chart-legend">
          <span className="lf-s-key lf-s-key--done" aria-hidden="true" /> concluídas
          <span className="lf-s-key lf-s-key--plan" aria-hidden="true" /> planejadas
        </span>
      </figcaption>
      <svg viewBox={`0 0 ${width} ${h + 22}`} role="img" aria-label="Gráfico de entregas por hora; os valores estão na tabela a seguir.">
        <path d={`M0 ${h + 0.5}H${width}`} stroke="var(--lf-border)" />
        {deliveriesByHour.map((d, i) => {
          const x = i * (bw + gap) + gap / 2;
          const ph = (d.planned / max) * (h - 8);
          const dh = (d.done / max) * (h - 8);
          return (
            <g key={d.hour}>
              <rect x={x} y={h - ph} width={bw} height={ph} rx="3" className="lf-s-bar-plan" />
              <rect x={x + 5} y={h - dh} width={bw - 10} height={dh} rx="2" className="lf-s-bar-done" />
              <text x={x + bw / 2} y={h + 16} textAnchor="middle" className="lf-s-chart-axis">
                {d.hour}
              </text>
            </g>
          );
        })}
      </svg>
      <details className="lf-s-chart-data">
        <summary>Ver dados em tabela</summary>
        <table className="lf-table">
          <caption className="lf-visually-hidden">Entregas por faixa horária (fictício)</caption>
          <thead>
            <tr>
              <th scope="col">Faixa</th>
              <th scope="col" className="lf-num">
                Concluídas
              </th>
              <th scope="col" className="lf-num">
                Planejadas
              </th>
            </tr>
          </thead>
          <tbody>
            {deliveriesByHour.map((d) => (
              <tr key={d.hour}>
                <th scope="row">{d.hour}</th>
                <td className="lf-num">{d.done}</td>
                <td className="lf-num">{d.planned}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </details>
    </figure>
  );
}

export function Timeline({ events, label }: { events: TimelineEvent[]; label: string }) {
  return (
    <ol className="lf-s-timeline" aria-label={label}>
      {events.map((e) => (
        <li key={e.id} className={`lf-s-timeline-item lf-s-timeline-item--${e.state}`} aria-current={e.state === 'current' ? 'step' : undefined}>
          <span className="lf-s-timeline-dot" aria-hidden="true" />
          <span className="lf-s-timeline-when">{e.when}</span>
          <strong>{e.title}</strong>
          <span className="lf-s-timeline-detail">{e.detail}</span>
          {e.state === 'current' ? <span className="lf-visually-hidden"> (etapa atual)</span> : null}
        </li>
      ))}
    </ol>
  );
}

/* ---------- Telas da demonstração (TL-01-02) ---------- */

export function DemoDashboard() {
  return (
    <ShotChrome trail={['Início', 'Painel']}>
      <div className="lf-s-shot-head">
        <div>
          <p className="lf-s-shot-title">Painel da operação</p>
          <p className="lf-s-shot-sub">Transportes Exemplo · todas as filiais · {shift}</p>
        </div>
      </div>
      <MetricStrip metrics={dashboardMetrics} />
      <div className="lf-s-demo-split">
        <section aria-labelledby="demo-fila">
          <h3 id="demo-fila" className="lf-s-panel-title">
            Fila de ação
          </h3>
          <DataTable caption="Pendências que exigem ação (fictícias)" columns={queueColumns} rows={actionQueue} rowKey={(r) => r.id} />
        </section>
        <section aria-labelledby="demo-grafico">
          <h3 id="demo-grafico" className="lf-s-panel-title">
            Ritmo de entregas
          </h3>
          <DeliveriesChart />
        </section>
      </div>
    </ShotChrome>
  );
}

export function DemoExpedition() {
  return (
    <ShotChrome trail={['Operação', 'Expedição']}>
      <div className="lf-s-shot-head">
        <div>
          <p className="lf-s-shot-title">Expedição · {depot}</p>
          <p className="lf-s-shot-sub">{shift}</p>
        </div>
        <span className="lf-s-live">
          <span aria-hidden="true" className="lf-s-live-dot" />
          Leitura ativa · Doca D4
        </span>
      </div>
      <MetricStrip metrics={expeditionMetrics} />
      <DataTable caption="Romaneios do turno (fictícios)" columns={manifestColumnsFull} rows={manifests} rowKey={(r) => r.id} />
      <h3 className="lf-s-panel-title">Últimas leituras</h3>
      <DataTable caption="Últimas leituras de volumes (fictícias)" columns={scanColumns} rows={scans} rowKey={(r) => r.id} />
    </ShotChrome>
  );
}

export function DemoTracking() {
  return (
    <ShotChrome portal="Portal do cliente" trail={['Operações', 'Encomendas', tracking.order]}>
      <div className="lf-s-shot-head">
        <div>
          <p className="lf-s-shot-title">
            Encomenda <code>{tracking.order}</code>
          </p>
          <p className="lf-s-shot-sub">{tracking.client}</p>
        </div>
        <StatusBadge label="Saiu para entrega" tone="info" />
      </div>
      <div className="lf-s-demo-split lf-s-demo-split--wide-left">
        <section aria-labelledby="demo-rastreio">
          <h3 id="demo-rastreio" className="lf-s-panel-title">
            Rastreamento
          </h3>
          <Timeline events={tracking.events} label={`Eventos da encomenda ${tracking.order}`} />
        </section>
        <section aria-labelledby="demo-entrega">
          <h3 id="demo-entrega" className="lf-s-panel-title">
            Entrega
          </h3>
          <dl className="lf-s-facts">
            <div>
              <dt>Destinatário</dt>
              <dd>{tracking.recipient}</dd>
            </div>
            <div>
              <dt>Destino</dt>
              <dd>{tracking.destination}</dd>
            </div>
            <div>
              <dt>Previsão</dt>
              <dd>{tracking.promise}</dd>
            </div>
          </dl>
          <DataTable
            caption="Volumes da encomenda (fictícios)"
            columns={[
              { key: 'code', header: 'Volume', render: (r: (typeof tracking.volumes)[number]) => <code>{r.code}</code> },
              { key: 'weight', header: 'Peso', align: 'right', render: (r) => r.weight },
              { key: 'status', header: 'Situação', render: (r) => <StatusBadge {...r.status} /> },
            ]}
            rows={tracking.volumes}
            rowKey={(r) => r.id}
          />
        </section>
      </div>
    </ShotChrome>
  );
}

export function DemoReturn() {
  return (
    <ShotChrome trail={['Operação', 'Reversa', returnCase.code]}>
      <div className="lf-s-shot-head">
        <div>
          <p className="lf-s-shot-title">
            Devolução <code>{returnCase.code}</code>
          </p>
          <p className="lf-s-shot-sub">
            Encomenda <code>{returnCase.order}</code> · {returnCase.reason}
          </p>
        </div>
        <StatusBadge {...returnCase.authorization} />
      </div>
      <div className="lf-s-demo-split lf-s-demo-split--wide-left">
        <section aria-labelledby="demo-custodia">
          <h3 id="demo-custodia" className="lf-s-panel-title">
            Cadeia de custódia
          </h3>
          <Timeline events={returnCase.custody} label={`Cadeia de custódia da devolução ${returnCase.code}`} />
        </section>
        <section aria-labelledby="demo-volume">
          <h3 id="demo-volume" className="lf-s-panel-title">
            Onde está o volume
          </h3>
          <DataTable
            caption="Volume em devolução (fictício)"
            columns={[
              { key: 'code', header: 'Volume', render: (r: (typeof returnCase.volumes)[number]) => <code>{r.code}</code> },
              { key: 'place', header: 'Local', render: (r) => r.place, wrap: true },
              { key: 'since', header: 'Há', render: (r) => r.since },
              { key: 'status', header: 'Situação', render: (r) => <StatusBadge {...r.status} /> },
            ]}
            rows={returnCase.volumes}
            rowKey={(r) => r.id}
          />
        </section>
      </div>
    </ShotChrome>
  );
}
