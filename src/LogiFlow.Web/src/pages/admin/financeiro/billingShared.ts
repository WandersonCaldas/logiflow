import { useQuery } from '@tanstack/react-query';
import { couriersApi } from '../../../api/cadastros';
import type {
  ChargeKind,
  ChargeStatus,
  CommissionEvent,
  CommissionStatus,
  InvoiceStatus,
  LedgerKind,
  LedgerStatus,
  PaymentMethod,
  SettlementStatus,
} from '../../../api/financeiro';
import type { Id } from '../../../api/types';
import { usePermissions } from '../../../auth/session';
import type { StatusLabel } from '../../../lib/labels';
import '../../../styles/operacao.css';
import '../../../styles/financeiro.css';

/** PK-10 · rótulos e validações locais do M21/M22 (espelham as regras do servidor; o servidor decide). */

export const chargeKind: Record<ChargeKind, string> = {
  freight: 'Frete',
  pickup: 'Coleta',
  adjustment: 'Ajuste de preço',
  redelivery: 'Reentrega',
  return: 'Devolução',
};

export const chargeStatus: Record<ChargeStatus, StatusLabel> = {
  pending: { label: 'Pendente', tone: 'warning' },
  eligible: { label: 'Elegível', tone: 'info' },
  invoiced: { label: 'Faturado', tone: 'success' },
  reversed: { label: 'Revertido', tone: 'neutral' },
};

export const pendingReasons: Record<string, string> = {
  'awaiting-outcome': 'Aguardando a entrega',
  'awaiting-approval': 'Aguardando decisão do ajuste',
  'awaiting-freight': 'Aguardando o frete da encomenda',
};

export const invoiceStatus: Record<InvoiceStatus, StatusLabel> = {
  draft: { label: 'Rascunho', tone: 'neutral' },
  issued: { label: 'Emitida', tone: 'info' },
  'partially-paid': { label: 'Paga em parte', tone: 'warning' },
  paid: { label: 'Paga', tone: 'success' },
  canceled: { label: 'Cancelada', tone: 'danger' },
};

export const overdueBadge: StatusLabel = { label: 'Vencida', tone: 'danger' };

export const ledgerKind: Record<LedgerKind | 'invoice', string> = {
  payment: 'Recebimento',
  credit: 'Crédito',
  debit: 'Débito',
  'payment-reversal': 'Estorno de recebimento',
  cancel: 'Cancelamento',
  invoice: 'Emissão da fatura',
};

export const ledgerStatus: Record<LedgerStatus, StatusLabel> = {
  proposed: { label: 'Aguardando decisão', tone: 'warning' },
  approved: { label: 'Aprovado', tone: 'success' },
  rejected: { label: 'Recusado', tone: 'neutral' },
};

export const paymentMethods: Record<PaymentMethod, string> = {
  pix: 'Pix',
  boleto: 'Boleto',
  transferencia: 'Transferência',
  dinheiro: 'Dinheiro',
  cartao: 'Cartão',
  outro: 'Outro',
};

export const commissionEvent: Record<CommissionEvent, string> = {
  pickup: 'Coleta',
  delivery: 'Entrega',
  attempt: 'Tentativa',
  return: 'Devolução',
  compensation: 'Compensação',
  'balance-carry': 'Saldo transportado',
};

export const policyEvents = { pickup: 'Coleta', delivery: 'Entrega', attempt: 'Tentativa', return: 'Devolução' } as const;

export const commissionStatus: Record<CommissionStatus, StatusLabel> = {
  pending: { label: 'Pendente', tone: 'warning' },
  eligible: { label: 'Elegível', tone: 'info' },
  committed: { label: 'Em acerto', tone: 'info' },
  paid: { label: 'Paga', tone: 'success' },
  reversed: { label: 'Revertida', tone: 'neutral' },
};

export const settlementStatus: Record<SettlementStatus, StatusLabel> = {
  draft: { label: 'Rascunho', tone: 'neutral' },
  closed: { label: 'Fechado', tone: 'info' },
  approved: { label: 'Aprovado', tone: 'warning' },
  paid: { label: 'Pago', tone: 'success' },
  'balance-carried': { label: 'Saldo transportado', tone: 'info' },
  canceled: { label: 'Descartado', tone: 'danger' },
};

export const policySituation: Record<string, StatusLabel> = {
  scheduled: { label: 'Prevista', tone: 'info' },
  current: { label: 'Vigente', tone: 'success' },
  ended: { label: 'Encerrada', tone: 'neutral' },
};

export const commissionPending: Record<string, string> = {
  'no-policy': 'Sem política vigente para o entregador, evento e data.',
};

/** Valor monetário com até 2 casas (positivo; `signed` aceita sinal negativo). */
export function isMoney(v: string, opts: { signed?: boolean; allowZero?: boolean } = {}): boolean {
  const t = v.trim();
  if (!new RegExp(`^${opts.signed ? '-?' : ''}\\d{1,9}(\\.\\d{1,2})?$`).test(t)) return false;
  return opts.allowZero ? true : Number(t) !== 0;
}

/** Percentual de 0 a 100 com até 4 casas. */
export function isPct(v: string): boolean {
  const t = v.trim();
  return /^\d{1,3}(\.\d{1,4})?$/.test(t) && Number(t) > 0 && Number(t) <= 100;
}

/** Soma em centavos para evitar erro de ponto flutuante. */
export function sumMoney(values: string[]): string {
  const cents = values.reduce((acc, v) => acc + Math.round(Number(v) * 100), 0);
  const sign = cents < 0 ? '-' : '';
  const abs = Math.abs(cents);
  return `${sign}${Math.floor(abs / 100)}.${String(abs % 100).padStart(2, '0')}`;
}

/** "2026-12-06" → "06/12/2026" (data local do contrato, sem fuso). */
export function formatLocalDate(d: string | null | undefined): string {
  if (!d) return '—';
  const [y, m, day] = d.split('-');
  return y && m && day ? `${day}/${m}/${y}` : d;
}

/** Período [início, fim) exibido com o fim inclusivo. */
export function formatPeriod(p: { from: string; to: string }): string {
  const end = new Date(`${p.to}T00:00:00Z`);
  end.setUTCDate(end.getUTCDate() - 1);
  return `${formatLocalDate(p.from)} a ${formatLocalDate(end.toISOString().slice(0, 10))}`;
}

/** Fim inclusivo informado no formulário → fim excluído do DateRange. */
export function exclusiveEnd(inclusive: string): string {
  const d = new Date(`${inclusive}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + 1);
  return d.toISOString().slice(0, 10);
}

/** Primeiro dia do mês e último dia do mês da data local dada (AAAA-MM-DD). */
export function monthBounds(today: string): { from: string; to: string } {
  const [y, m] = today.split('-').map(Number) as [number, number];
  const last = new Date(Date.UTC(y, m, 0)).getUTCDate();
  const mm = String(m).padStart(2, '0');
  return { from: `${y}-${mm}-01`, to: `${y}-${mm}-${String(last).padStart(2, '0')}` };
}

export function useCourierOptions() {
  const perms = usePermissions();
  return useQuery({
    queryKey: ['admin', 'couriers', 'options', 'all'],
    queryFn: ({ signal }) => couriersApi.list({ pageSize: 100, sort: 'name' }, signal),
    select: (p) => p.items,
    enabled: perms.has('frota.read'),
    staleTime: 60_000,
  });
}

export function courierLabel(list: { id: Id; code: string; name: string }[] | undefined, id: Id, fallback?: string | null): string {
  const c = list?.find((x) => x.id === id);
  return c ? `${c.code} · ${c.name}` : (fallback ?? id.slice(0, 8));
}
