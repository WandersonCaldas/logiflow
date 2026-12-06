import { useId, useState, type ReactNode } from 'react';
import { Link } from 'react-router';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { reportsApi, type ExportFormat, type Metric, type PendingItem, type ReportFilter, type ReportRow, type ReportTypeKey, type SlaStatus } from '../../api/indicadores';
import { Button, ButtonLink } from '../../components/Button';
import { Alert, StatusBadge } from '../../components/feedback';
import { Icon, type IconName } from '../../components/Icon';
import { useToast } from '../../components/toast';
import { formatCount, formatDate, formatDateTime } from '../../lib/format';
import type { StatusLabel } from '../../lib/labels';
import { useIdempotencyKey } from '../operacao/shared';
import { MutationError } from '../shared/common';
import '../../styles/indicadores.css';

/** PK-11 · rótulos, período, cartões de indicador e exportação compartilhados pelos portais. */

export const slaStatus: Record<SlaStatus, StatusLabel> = {
  active: { label: 'No prazo', tone: 'success' },
  'at-risk': { label: 'Em risco', tone: 'warning' },
  overdue: { label: 'Atrasado', tone: 'danger' },
  paused: { label: 'Pausado', tone: 'info' },
  completed: { label: 'Concluído', tone: 'neutral' },
  canceled: { label: 'Cancelado', tone: 'neutral' },
};

/** Minutos elegíveis em texto curto ("2 h 15 min"; negativo → "atrasado há …"). */
export function formatMinutes(min: number): string {
  const abs = Math.abs(Math.round(min));
  const d = Math.floor(abs / 1440);
  const h = Math.floor((abs % 1440) / 60);
  const m = abs % 60;
  const parts = [d ? `${d} d` : '', h ? `${h} h` : '', m || (!d && !h) ? `${m} min` : ''].filter(Boolean);
  return parts.join(' ');
}

export function remainingLabel(min: number, status: SlaStatus): string {
  if (status === 'completed' || status === 'canceled') return '—';
  return min < 0 ? `Atrasado há ${formatMinutes(min)}` : `Faltam ${formatMinutes(min)}`;
}

// ------------------------------------------------------------------------------------------------ período

const pad = (n: number) => String(n).padStart(2, '0');
export const isoDate = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;

export function addDays(iso: string, days: number): string {
  const [y = 1970, m = 1, d = 1] = iso.split('-').map(Number);
  const dt = new Date(y, m - 1, d + days);
  return isoDate(dt);
}

/** Recorte padrão: últimos 30 dias até hoje (inclusive). `to` da API é exclusivo. */
export function defaultPeriod(today = isoDate(new Date())): { from: string; to: string } {
  return { from: addDays(today, -29), to: today };
}

/** Converte o período exibido (fim inclusivo) para a API (fim exclusivo). */
export const apiPeriod = (from?: string, to?: string) => ({ from: from || undefined, to: to ? addDays(to, 1) : undefined });

export const formatLocalDate = (iso: string) => {
  const [y, m, d] = iso.split('-');
  return `${d}/${m}/${y}`;
};

/** Datas de início e fim (inclusivo) com validação de ordem e máximo de 366 dias. */
export function PeriodFields({ from, to, onChange }: { from: string; to: string; onChange: (p: { from: string; to: string }) => void }) {
  const id = useId();
  const invalid = Boolean(from && to && from > to);
  return (
    <div className="lf-period" role="group" aria-label="Período">
      <div className="lf-fdate">
        <label htmlFor={`${id}-from`}>De</label>
        <input id={`${id}-from`} type="date" className="lf-input" value={from} max={to || undefined} onChange={(e) => onChange({ from: e.target.value, to })} aria-invalid={invalid || undefined} />
      </div>
      <div className="lf-fdate">
        <label htmlFor={`${id}-to`}>Até</label>
        <input id={`${id}-to`} type="date" className="lf-input" value={to} min={from || undefined} onChange={(e) => onChange({ from, to: e.target.value })} aria-invalid={invalid || undefined} />
      </div>
      {invalid ? (
        <span className="lf-field-error" role="alert">
          A data inicial deve ser anterior à final.
        </span>
      ) : null}
    </div>
  );
}

// ------------------------------------------------------------------------------------------------ indicadores

interface MetricMeta {
  icon: IconName;
  tone: 'primary' | 'success' | 'warning' | 'info' | 'neutral';
  definition: string;
  /** Texto quando o denominador é zero. */
  empty?: string;
}

/** Definições curtas exibidas no cartão (docs/modulos/20-indicadores.md). */
export const METRICS: Record<string, MetricMeta> = {
  pickups: { icon: 'truck', tone: 'primary', definition: 'Coletas com janela no período.' },
  pickupDivergences: { icon: 'alert', tone: 'warning', definition: 'Coletas com volumes divergentes.' },
  custodyVolumes: { icon: 'warehouse', tone: 'info', definition: 'Volumes sob custódia agora.' },
  dispatchPending: { icon: 'package', tone: 'warning', definition: 'Volumes aguardando expedição.' },
  manifestsExecuting: { icon: 'file', tone: 'info', definition: 'Romaneios em rota agora.' },
  onTimeOriginal: { icon: 'check', tone: 'success', definition: 'Concluídas até o prazo original.', empty: 'Sem entregas no período' },
  onTimeEffective: { icon: 'check', tone: 'success', definition: 'Concluídas até o prazo efetivo (com pausas).', empty: 'Sem entregas no período' },
  slaOverdue: { icon: 'clock', tone: 'warning', definition: 'Prazos vencidos e ainda abertos.' },
  slaAtRisk: { icon: 'clock', tone: 'warning', definition: 'Dentro do limiar de alerta.' },
  slaPaused: { icon: 'clock', tone: 'info', definition: 'Pausados por supervisão.' },
  canceled: { icon: 'close', tone: 'neutral', definition: 'Prazos cancelados no período.' },
  firstAttempt: { icon: 'check', tone: 'success', definition: 'Entregues na primeira tentativa.', empty: 'Sem entregas no período' },
  partial: { icon: 'package', tone: 'warning', definition: 'Encerradas com parte dos volumes.' },
  returned: { icon: 'swap', tone: 'neutral', definition: 'Devolvidas ao remetente.' },
  openIncidents: { icon: 'alert', tone: 'warning', definition: 'Ocorrências ainda não resolvidas.' },
  lostVolumes: { icon: 'alert', tone: 'warning', definition: 'Volumes com perda registrada.' },
  returnsCases: { icon: 'swap', tone: 'info', definition: 'Casos de devolução no período.' },
  returnsVolumes: { icon: 'swap', tone: 'info', definition: 'Volumes em devolução no período.' },
  redeliveriesCases: { icon: 'truck', tone: 'info', definition: 'Reentregas no período.' },
  redeliveriesVolumes: { icon: 'truck', tone: 'info', definition: 'Volumes em reentrega no período.' },
  requests: { icon: 'package', tone: 'primary', definition: 'Pedidos criados no período.' },
  inTransit: { icon: 'truck', tone: 'info', definition: 'Pedidos em operação agora.' },
  delivered: { icon: 'check', tone: 'success', definition: 'Pedidos entregues no período.' },
  onTime: { icon: 'clock', tone: 'success', definition: 'Entregues até o prazo.', empty: 'Sem entregas no período' },
  actionsRequired: { icon: 'alert', tone: 'warning', definition: 'Ocorrências aguardando sua ação.' },
};

const percent = new Intl.NumberFormat('pt-BR', { style: 'percent', maximumFractionDigits: 1 });

export function metricValue(m: Metric): string {
  if (m.value === null || m.value === undefined) return METRICS[m.key]?.empty ?? 'Sem base no período';
  return m.unit === 'ratio' ? percent.format(m.value) : formatCount(m.value);
}

/** Cartões com valor, definição e detalhamento (a URL leva ao relatório com os mesmos filtros). */
export function MetricCards({ metrics, title = 'Indicadores do período' }: { metrics: Metric[]; title?: string }) {
  const id = useId();
  if (metrics.length === 0) return null;
  return (
    <section className="lf-metrics" aria-labelledby={id}>
      <h2 id={id} className="lf-section-title">
        {title}
      </h2>
      <ul>
        {metrics.map((m) => {
          const meta = METRICS[m.key] ?? { icon: 'pulse' as const, tone: 'primary' as const, definition: '' };
          const empty = m.value === null || m.value === undefined;
          const tone = m.unit === 'count' && meta.tone === 'warning' && m.value === 0 ? 'success' : meta.tone;
          return (
            <li key={m.key} className={`lf-metric lf-metric--${tone}`} data-metric={m.key}>
              <div className="lf-metric-top">
                <span className="lf-metric-icon" aria-hidden="true">
                  <Icon name={meta.icon} size={20} />
                </span>
                {m.detailUrl ? (
                  <Link to={m.detailUrl} className="lf-metric-label">
                    {m.label}
                  </Link>
                ) : (
                  <span className="lf-metric-label">{m.label}</span>
                )}
                {m.detailUrl ? <Icon name="arrowRight" size={16} className="lf-metric-go" /> : null}
              </div>
              <span className={`lf-metric-value${empty ? ' lf-metric-value--empty' : ''}`}>{metricValue(m)}</span>
              <span className="lf-metric-foot">
                {m.unit === 'ratio' && !empty && m.denominator ? (
                  <span className="lf-hint">{`${formatCount(m.numerator ?? 0)} de ${formatCount(m.denominator)}`}</span>
                ) : null}
                <span className="lf-hint">{meta.definition}</span>
              </span>
            </li>
          );
        })}
      </ul>
    </section>
  );
}

const PENDING: Record<string, { label: string; icon: IconName }> = {
  'pickups-requested': { label: 'Coletas aguardando aceite', icon: 'truck' },
  'shipments-requested': { label: 'Pedidos aguardando aceite', icon: 'package' },
  'dispatch-pending': { label: 'Volumes aguardando expedição', icon: 'package' },
  'sla-overdue': { label: 'Prazos atrasados', icon: 'clock' },
  'sla-at-risk': { label: 'Prazos em risco', icon: 'clock' },
  'incidents-open': { label: 'Ocorrências abertas', icon: 'alert' },
  'actions-required': { label: 'Ocorrências aguardando sua ação', icon: 'alert' },
};

export function PendingPanel({ items }: { items: PendingItem[] }) {
  const id = useId();
  const open = items.filter((i) => i.count > 0);
  return (
    <section className="lf-panel lf-queue" aria-labelledby={id}>
      <div className="lf-panel-header">
        <h2 id={id}>
          <span className="lf-panel-icon lf-panel-icon--warning" aria-hidden="true">
            <Icon name="pulse" />
          </span>
          Pendências
          {open.length > 0 ? <span className="lf-panel-count">{formatCount(open.length)}</span> : null}
        </h2>
        <span className="lf-hint">Situação atual, independente do período</span>
      </div>
      {open.length === 0 ? (
        <p className="lf-queue-empty lf-queue-empty--ok">
          <span className="lf-queue-ok" aria-hidden="true">
            <Icon name="check" size={20} />
          </span>
          <span>
            <strong>Nada pendente agora.</strong>
          </span>
        </p>
      ) : (
        <ul>
          {open.map((i) => {
            const meta = PENDING[i.kind] ?? { label: i.kind, icon: 'pulse' as const };
            return (
              <li key={i.kind} className="lf-queue-item lf-queue-item--warning">
                <span className="lf-queue-icon" aria-hidden="true">
                  <Icon name={meta.icon} />
                </span>
                <span className="lf-queue-text">
                  <Link to={i.url}>{meta.label}</Link>
                </span>
                <StatusBadge label={formatCount(i.count)} tone="warning" />
              </li>
            );
          })}
        </ul>
      )}
    </section>
  );
}

export function RecentPanel({ title, children, empty }: { title: string; children: ReactNode[]; empty: string }) {
  const id = useId();
  return (
    <section className="lf-panel lf-recent" aria-labelledby={id}>
      <div className="lf-panel-header">
        <h2 id={id}>
          <span className="lf-panel-icon lf-panel-icon--info" aria-hidden="true">
            <Icon name="clock" />
          </span>
          {title}
        </h2>
      </div>
      {children.length === 0 ? <p className="lf-queue-empty lf-muted">{empty}</p> : <ol className="lf-recent-list">{children}</ol>}
    </section>
  );
}

export function PeriodNote({ from, to, updatedAt }: { from: string; to: string; updatedAt: string }) {
  return (
    <p className="lf-hint lf-period-note">
      {`Período ${formatLocalDate(from)} a ${formatLocalDate(addDays(to, -1))} (datas locais de cada filial) · atualizado em ${formatDateTime(updatedAt)}`}
    </p>
  );
}

// ------------------------------------------------------------------------------------------------ relatórios

export interface ReportColumnDef {
  key: string;
  header: string;
  kind: 'text' | 'timestamp' | 'date' | 'int' | 'money' | 'bool' | 'id';
  /** Coluna interna (fora do portal do cliente). */
  internal?: boolean;
}

export interface ReportTypeDef {
  key: ReportTypeKey;
  label: string;
  description: string;
  cut: string;
  admin: string;
  client?: string;
  filters: string[];
  statuses: Record<string, string>;
  columns: ReportColumnDef[];
  financial?: boolean;
}

const c = (key: string, header: string, kind: ReportColumnDef['kind'] = 'text', internal = false): ReportColumnDef => ({ key, header, kind, internal });

/** Catálogo v1 (docs/operacao/relatorios.md): mesma ordem de colunas da API, CSV e XLSX. */
export const REPORT_TYPES: ReportTypeDef[] = [
  {
    key: 'pickups', label: 'Coletas', description: 'Coletas por data de início da janela.', cut: 'windowStart', admin: 'coletas.read', client: 'coletas.read-client',
    filters: ['serviceId', 'status', 'branchId', 'clientId', 'courierId'],
    statuses: { requested: 'Solicitada', scheduled: 'Programada', assigned: 'Atribuída', collected: 'Coletada', failed: 'Sem sucesso', canceled: 'Cancelada' },
    columns: [c('ref', 'Referência'), c('windowStart', 'Início da janela', 'timestamp'), c('windowEnd', 'Fim da janela', 'timestamp'), c('collectedAt', 'Coletada em', 'timestamp'), c('status', 'Situação'), c('volumes', 'Volumes', 'int'), c('municipality', 'Município'), c('branchId', 'Filial', 'id', true), c('clientId', 'Cliente', 'id', true), c('courierId', 'Entregador', 'id', true)],
  },
  {
    key: 'deliveries', label: 'Entregas', description: 'Última tentativa válida no período.', cut: 'occurredAt', admin: 'entregas.read', client: 'encomendas.read-client',
    filters: ['serviceId', 'status', 'branchId', 'clientId', 'courierId'],
    statuses: { requested: 'Solicitada', accepted: 'Aceita', 'in-operation': 'Em operação', delivered: 'Entregue', 'closed-partially': 'Encerrada parcialmente', returned: 'Devolvida', canceled: 'Cancelada' },
    columns: [c('ref', 'Referência'), c('trackingCode', 'Rastreio'), c('occurredAt', 'Tentativa em', 'timestamp'), c('status', 'Situação'), c('attemptedVolumes', 'Volumes tentados', 'int'), c('deliveredVolumes', 'Volumes entregues', 'int'), c('municipality', 'Município'), c('branchId', 'Filial', 'id', true), c('clientId', 'Cliente', 'id', true), c('courierId', 'Entregador', 'id', true)],
  },
  {
    key: 'custody', label: 'Custódia', description: 'Posição atual dos volumes sob custódia.', cut: 'volumeCode', admin: 'custodia.read',
    filters: ['branchId', 'clientId', 'status'],
    statuses: { 'no-custody': 'Sem custódia', 'at-depot': 'No depósito', 'with-courier': 'Com entregador', 'in-transfer': 'Em transferência' },
    columns: [c('volumeCode', 'Volume'), c('state', 'Situação'), c('lastMovedAt', 'Última movimentação', 'timestamp'), c('depotId', 'Depósito', 'id', true), c('holderKind', 'Detentor'), c('branchId', 'Filial', 'id', true), c('clientId', 'Cliente', 'id', true)],
  },
  {
    key: 'incidents', label: 'Ocorrências', description: 'Ocorrências registradas no período.', cut: 'occurredAt', admin: 'ocorrencias.read', client: 'ocorrencias.read-client',
    filters: ['status', 'branchId', 'clientId', 'serviceId'],
    statuses: { active: 'Abertas (todas)', open: 'Aberta', 'in-analysis': 'Em análise', 'awaiting-client': 'Aguardando cliente', resolved: 'Resolvida', reopened: 'Reaberta' },
    columns: [c('ref', 'Referência'), c('occurredAt', 'Ocorrida em', 'timestamp'), c('reason', 'Motivo'), c('status', 'Situação'), c('publicMessage', 'Mensagem ao cliente'), c('severity', 'Severidade', 'int', true), c('branchId', 'Filial', 'id', true), c('clientId', 'Cliente', 'id', true)],
  },
  {
    key: 'sla', label: 'SLA', description: 'Prazos por data de início ou de conclusão.', cut: 'startsAt', admin: 'indicadores.read-sla', client: 'encomendas.read-client',
    filters: ['status', 'serviceId', 'branchId', 'clientId', 'dateBasis', 'kind'],
    statuses: { active: 'No prazo', 'at-risk': 'Em risco', overdue: 'Atrasado', paused: 'Pausado', completed: 'Concluído', canceled: 'Cancelado' },
    columns: [c('ref', 'Referência'), c('kind', 'Tipo'), c('startsAt', 'Início', 'timestamp'), c('originalDueAt', 'Prazo original', 'timestamp'), c('effectiveDueAt', 'Prazo efetivo', 'timestamp'), c('completedAt', 'Concluído em', 'timestamp'), c('status', 'Situação'), c('onTimeOriginal', 'No prazo original', 'bool'), c('onTimeEffective', 'No prazo efetivo', 'bool'), c('branchId', 'Filial', 'id', true), c('clientId', 'Cliente', 'id', true)],
  },
  {
    key: 'billing', label: 'Faturamento', description: 'Faturas por início do período faturado.', cut: 'periodFrom', admin: 'faturamento.read', client: 'faturamento.read-client', financial: true,
    filters: ['status', 'branchId', 'clientId'],
    statuses: { draft: 'Rascunho', issued: 'Emitida', 'partially-paid': 'Paga parcialmente', paid: 'Paga', canceled: 'Cancelada' },
    columns: [c('number', 'Número'), c('periodFrom', 'Período de', 'date'), c('periodTo', 'Período até', 'date'), c('dueDate', 'Vencimento', 'date'), c('billedTotal', 'Total faturado', 'money'), c('balance', 'Saldo', 'money'), c('status', 'Situação'), c('branchId', 'Filial', 'id', true), c('clientId', 'Cliente', 'id', true)],
  },
  {
    key: 'commissions', label: 'Comissões', description: 'Comissões por competência.', cut: 'competence', admin: 'comissoes.read', financial: true,
    filters: ['status', 'branchId', 'courierId'],
    statuses: { pending: 'Pendente', eligible: 'Elegível', committed: 'Apurada', paid: 'Paga', reversed: 'Estornada' },
    columns: [c('competence', 'Competência', 'date'), c('courierId', 'Entregador', 'id'), c('eventType', 'Evento'), c('base', 'Base', 'money'), c('amount', 'Valor', 'money'), c('status', 'Situação'), c('settlementId', 'Acerto', 'id'), c('branchId', 'Filial', 'id')],
  },
];

export const reportType = (key: string | undefined) => REPORT_TYPES.find((t) => t.key === key);

const money = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' });

export function formatCell(col: ReportColumnDef, row: ReportRow, t: ReportTypeDef, labelId?: (key: string, id: string) => ReactNode): ReactNode {
  const v = row[col.key];
  if (v === null || v === undefined || v === '') return col.key === 'courierId' && t.key !== 'commissions' ? <span className="lf-muted">Restrito</span> : '—';
  switch (col.kind) {
    case 'timestamp':
      return formatDateTime(String(v));
    case 'date':
      return formatLocalDate(String(v).slice(0, 10));
    case 'int':
      return formatCount(Number(v));
    case 'money':
      return money.format(Number(v));
    case 'bool':
      return v ? 'Sim' : 'Não';
    case 'id':
      return labelId ? labelId(col.key, String(v)) : <span className="lf-code">{String(v).slice(0, 8)}</span>;
    default:
      if (col.key === 'status' || col.key === 'state') return t.statuses[String(v)] ?? String(v);
      if (col.key === 'kind' && t.key === 'sla') return v === 'pickup' ? 'Coleta' : 'Entrega';
      return String(v);
  }
}

/** Exportação assíncrona (M23): formato, 202 com processamento e link para acompanhar e baixar. */
export function ExportActions({ portal, type, filters, disabled }: { portal: 'admin' | 'cliente'; type: ReportTypeKey; filters: ReportFilter; disabled?: boolean }) {
  const toast = useToast();
  const qc = useQueryClient();
  const [format, setFormat] = useState<ExportFormat>('csv');
  const [key, renewKey] = useIdempotencyKey();
  const [done, setDone] = useState<string | null>(null);
  const id = useId();
  const jobs = portal === 'admin' ? '/admin/processamentos' : '/cliente/processamentos';
  const m = useMutation({
    mutationFn: () => reportsApi.export(portal, type, format, filters, key),
    onSuccess: (job) => {
      renewKey();
      setDone(job.id);
      void qc.invalidateQueries({ queryKey: ['jobs', portal] });
      toast.success('Exportação solicitada. Acompanhe em Processamentos.');
    },
  });
  return (
    <div className="lf-export">
      <div className="lf-export-row">
        <div className="lf-fselect lf-fselect--active">
          <label htmlFor={`${id}-fmt`}>Formato</label>
          <select id={`${id}-fmt`} value={format} onChange={(e) => setFormat(e.target.value as ExportFormat)}>
            <option value="csv">CSV (;)</option>
            <option value="xlsx">Planilha XLSX</option>
          </select>
          <Icon name="chevron" />
        </div>
        <Button variant="primary" size="sm" onClick={() => m.mutate()} loading={m.isPending} disabled={disabled}>
          <Icon name="download" />
          Exportar
        </Button>
      </div>
      {m.isError ? <MutationError error={m.error} /> : null}
      {done && !m.isError ? (
        <Alert tone="success" role="status" title="Exportação na fila">
          O arquivo fica disponível por 7 dias.{' '}
          <ButtonLink to={`${jobs}?detalhe=${encodeURIComponent(done)}`} variant="ghost" size="sm">
            Ver processamento
          </ButtonLink>
        </Alert>
      ) : null}
    </div>
  );
}

export { formatDate };
