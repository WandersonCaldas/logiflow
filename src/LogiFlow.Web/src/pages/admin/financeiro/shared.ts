import { useQuery } from '@tanstack/react-query';
import { areasApi, clientsApi, servicesApi } from '../../../api/cadastros';
import type { Id } from '../../../api/types';
import type { MoneyPart, TariffBand, TariffExtra, TariffInput, TariffSituation } from '../../../api/tarifas';
import { usePermissions } from '../../../auth/session';
import type { StatusLabel } from '../../../lib/labels';
import '../../../styles/financeiro.css';

/** PK-05 · apoio comum das telas do M07 (rótulos, formatação BRL e validação local espelhando RN-07-01/02). */

export const situationLabels: Record<TariffSituation, StatusLabel> = {
  draft: { label: 'Rascunho', tone: 'neutral' },
  scheduled: { label: 'Prevista', tone: 'info' },
  current: { label: 'Vigente', tone: 'success' },
  expired: { label: 'Expirada', tone: 'warning' },
};

export const partKindLabels: Record<string, string> = {
  base: 'Frete base',
  excess: 'Excedente',
  minimum: 'Complemento ao mínimo',
  extra: 'Extra',
  explicit: 'Preço explícito',
  adjustment: 'Ajuste',
};

const brl = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' });

/** "15.00" → "R$ 15,00" (valor do contrato em string com ponto). */
export function formatMoney(v: string | number | null | undefined): string {
  if (v === null || v === undefined || v === '') return '—';
  const n = typeof v === 'number' ? v : Number(v);
  return Number.isFinite(n) ? brl.format(n) : String(v);
}

/** "1.5" → "1,5" para exibição de pesos e medidas. */
export function formatDecimal(v: string | null | undefined, unit = ''): string {
  if (v === null || v === undefined || v === '') return '—';
  return `${v.replace('.', ',')}${unit ? ` ${unit}` : ''}`;
}

/** Decimal não negativo com escala máxima (ex.: "12", "12.5", "0.005" com escala 3). */
export function isDecimal(v: string, scale: number, allowNegative = false): boolean {
  const re = new RegExp(`^${allowNegative ? '-?' : ''}\\d{1,9}(\\.\\d{1,${scale}})?$`);
  return re.test(v.trim());
}

/** Permite sinal negativo (extras e ajustes), vírgula como separador e descarta outros caracteres. */
export const signedDecimalInput = (v: string) => {
  const neg = v.trim().startsWith('-');
  const body = v.replace(',', '.').replace(/[^\d.]/g, '');
  return neg ? `-${body}` : body;
};

/** Linha do editor de faixas: o início é derivado do fim da anterior (contíguas a partir de zero). */
export interface BandRow {
  toKg: string;
  base: string;
  minimum: string;
  allowanceKg: string;
  ratePerKg: string;
}

export const emptyBand: BandRow = { toKg: '', base: '', minimum: '0', allowanceKg: '0', ratePerKg: '0' };

/** Converte as linhas em TariffBand[] contíguas (início = fim da anterior; primeira em 0; última aberta). */
export function toBands(rows: BandRow[]): TariffBand[] {
  return rows.map((r, i) => ({
    fromKg: i === 0 ? '0' : rows[i - 1]?.toKg.trim() || '0',
    toKg: i === rows.length - 1 ? null : r.toKg.trim() || null,
    base: r.base.trim(),
    minimum: r.minimum.trim(),
    allowanceKg: r.allowanceKg.trim(),
    ratePerKg: r.ratePerKg.trim(),
  }));
}

export function fromBands(bands: TariffBand[]): BandRow[] {
  return bands.map((b) => ({ toKg: b.toKg ?? '', base: b.base, minimum: b.minimum, allowanceKg: b.allowanceKg, ratePerKg: b.ratePerKg }));
}

const CODE = /^[A-Za-z0-9._-]{1,40}$/;

/**
 * Validação local do rascunho (o servidor é decisivo). Chaves no formato de caminho do formulário
 * (`bands.0.toKg`, `extras.1.code`) para casar com os erros do servidor.
 */
export function validateTariff(form: TariffInput): Record<string, string> {
  const e: Record<string, string> = {};
  if (!form.name.trim()) e.name = 'Informe o nome da tabela.';
  if (!form.serviceId) e.serviceId = 'Escolha o serviço.';
  if (form.areaId && !form.branchId) e.areaId = 'Tarifa por área exige a filial da área.';
  if (!form.from) e.from = 'Informe o início da vigência.';
  if (form.from && form.until && new Date(form.until).getTime() <= new Date(form.from).getTime()) e.until = 'O fim deve ser posterior ao início.';
  if (!isDecimal(form.volumetricFactor, 3)) e.volumetricFactor = 'Informe o fator (kg/m³) com até 3 casas decimais.';
  if (form.bands.length === 0) e.bands = 'Informe ao menos uma faixa.';
  form.bands.forEach((b, i) => {
    const last = i === form.bands.length - 1;
    if (!last) {
      if (!b.toKg || !isDecimal(b.toKg, 3)) e[`bands.${i}.toKg`] = 'Informe o fim da faixa em kg.';
      else if (Number(b.toKg) <= Number(b.fromKg)) e[`bands.${i}.toKg`] = `O fim deve ser maior que ${b.fromKg.replace('.', ',')} kg.`;
    }
    if (!isDecimal(b.base, 2)) e[`bands.${i}.base`] = 'Informe o frete base em reais.';
    if (!isDecimal(b.minimum, 2)) e[`bands.${i}.minimum`] = 'Informe o mínimo em reais (0 se não houver).';
    if (!isDecimal(b.allowanceKg, 3)) e[`bands.${i}.allowanceKg`] = 'Informe a franquia em kg (0 se não houver).';
    if (!isDecimal(b.ratePerKg, 2)) e[`bands.${i}.ratePerKg`] = 'Informe o valor por kg excedente (0 se não houver).';
  });
  const codes = new Set<string>();
  form.extras.forEach((x: TariffExtra, i) => {
    const code = x.code.trim().toUpperCase();
    if (!CODE.test(code)) e[`extras.${i}.code`] = 'Use letras, números, ponto, hífen ou sublinhado.';
    else if (codes.has(code)) e[`extras.${i}.code`] = 'Código repetido nesta versão.';
    codes.add(code);
    if (!x.label.trim()) e[`extras.${i}.label`] = 'Informe a descrição.';
    if (!isDecimal(x.amount, 2, true)) e[`extras.${i}.amount`] = 'Informe o valor em reais (negativo para desconto).';
  });
  return e;
}

/** Soma dos componentes (confere com o total do servidor; usada no resumo). */
export const sumParts = (parts: MoneyPart[]) => parts.reduce((s, p) => s + Math.round(Number(p.amount) * 100), 0) / 100;

/** Opções de serviço (versões vigentes ou previstas), clientes e áreas para os seletores do M07. */
export function useTariffOptions(branchId?: Id) {
  const perms = usePermissions();
  const services = useQuery({
    queryKey: ['admin', 'services', 'options', 'tariff'],
    queryFn: ({ signal }) => servicesApi.list({ pageSize: 100, sort: 'code' }, signal),
    select: (p) => p.items.filter((s) => s.status === 'current' || s.status === 'scheduled'),
    enabled: perms.has('servicos.read'),
    staleTime: 60_000,
  });
  const clients = useQuery({
    queryKey: ['admin', 'clients', 'options'],
    queryFn: ({ signal }) => clientsApi.list({ pageSize: 100, sort: 'code' }, signal),
    select: (p) => p.items,
    enabled: perms.has('clientes.read'),
    staleTime: 60_000,
  });
  const areas = useQuery({
    queryKey: ['admin', 'areas', 'options', branchId],
    queryFn: ({ signal }) => areasApi.list({ pageSize: 100, branchId, active: true, sort: 'firstCep' }, signal),
    select: (p) => p.items,
    enabled: perms.has('servicos.read-areas') && !!branchId,
    staleTime: 60_000,
  });
  return { services, clients, areas, canReadAreas: perms.has('servicos.read-areas') };
}
