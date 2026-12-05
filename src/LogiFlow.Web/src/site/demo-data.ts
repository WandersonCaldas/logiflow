import type { Tone } from '../lib/labels';

/**
 * Dados fictícios da landing e da demonstração (RN-01-01). Nomes, códigos, endereços e quantidades foram criados
 * para a demonstração; horários são textos fixos para que o HTML prerenderizado e o hidratado sejam idênticos.
 */

export interface Badge {
  label: string;
  tone: Tone;
}

export interface ManifestRow {
  id: string;
  code: string;
  team: string;
  area: string;
  stops: number;
  checked: number;
  volumes: number;
  dock: string;
  status: Badge;
}

export const depot = 'Depósito Centro';
export const shift = 'Turno da manhã · sex., 04/12';

export const manifests: ManifestRow[] = [
  { id: 'r1', code: 'RM-24120', team: 'Equipe Norte 03', area: 'Zona Norte', stops: 18, checked: 64, volumes: 64, dock: 'D2', status: { label: 'Em rota', tone: 'info' } },
  { id: 'r2', code: 'RM-24121', team: 'Equipe Centro 01', area: 'Centro', stops: 22, checked: 71, volumes: 71, dock: 'D1', status: { label: 'Conferido', tone: 'success' } },
  { id: 'r3', code: 'RM-24122', team: 'Equipe Sul 02', area: 'Zona Sul', stops: 15, checked: 37, volumes: 39, dock: 'D3', status: { label: 'Divergência', tone: 'warning' } },
  { id: 'r4', code: 'RM-24123', team: 'Equipe Leste 05', area: 'Zona Leste', stops: 12, checked: 9, volumes: 28, dock: 'D4', status: { label: 'Conferindo', tone: 'neutral' } },
  { id: 'r5', code: 'RM-24124', team: 'Equipe Oeste 04', area: 'Zona Oeste', stops: 17, checked: 0, volumes: 46, dock: 'D2', status: { label: 'Aguardando', tone: 'neutral' } },
];

export interface Metric {
  label: string;
  value: string;
  detail: string;
}

export const expeditionMetrics: Metric[] = [
  { label: 'Volumes no turno', value: '248', detail: '5 romaneios' },
  { label: 'Conferidos', value: '181', detail: '73% do turno' },
  { label: 'Divergências', value: '2', detail: 'RM-24122' },
  { label: 'Saídas até 9h', value: '3 de 5', detail: 'meta do turno' },
];

export interface ScanRow {
  id: string;
  time: string;
  volume: string;
  manifest: string;
  result: Badge;
}

export const scans: ScanRow[] = [
  { id: 's1', time: '08:41:12', volume: 'VOL-77310-2', manifest: 'RM-24123', result: { label: 'Conferido', tone: 'success' } },
  { id: 's2', time: '08:41:05', volume: 'VOL-77306-1', manifest: 'RM-24123', result: { label: 'Conferido', tone: 'success' } },
  { id: 's3', time: '08:40:57', volume: 'VOL-77291-3', manifest: 'RM-24122', result: { label: 'Fora do romaneio', tone: 'warning' } },
  { id: 's4', time: '08:40:44', volume: 'VOL-77288-1', manifest: 'RM-24123', result: { label: 'Conferido', tone: 'success' } },
];

export const dashboardMetrics: Metric[] = [
  { label: 'Encomendas do dia', value: '1.284', detail: '+6% sobre sexta anterior' },
  { label: 'Entregues no prazo', value: '96,2%', detail: 'SLA contratado: 95%' },
  { label: 'Ocorrências abertas', value: '12', detail: '4 sem responsável' },
  { label: 'Volumes em custódia', value: '3.410', detail: '2 depósitos' },
];

export interface QueueRow {
  id: string;
  item: string;
  reference: string;
  owner: string;
  due: string;
  status: Badge;
}

export const actionQueue: QueueRow[] = [
  { id: 'q1', item: 'Endereço incompleto', reference: 'ENC-004812', owner: 'Sem responsável', due: '10:30', status: { label: 'Atrasa SLA', tone: 'danger' } },
  { id: 'q2', item: 'Divergência na conferência', reference: 'RM-24122', owner: 'Expedição Centro', due: '09:15', status: { label: 'Em análise', tone: 'warning' } },
  { id: 'q3', item: 'Coleta sem confirmação', reference: 'COL-1187', owner: 'Atendimento', due: '11:00', status: { label: 'Aberta', tone: 'info' } },
  { id: 'q4', item: 'Comprovante ilegível', reference: 'ENC-004655', owner: 'Equipe Sul 02', due: '12:00', status: { label: 'Aberta', tone: 'info' } },
];

/** Entregas concluídas por faixa horária (gráfico com alternativa tabular). */
export const deliveriesByHour: { hour: string; done: number; planned: number }[] = [
  { hour: '08h', done: 42, planned: 48 },
  { hour: '09h', done: 118, planned: 120 },
  { hour: '10h', done: 156, planned: 150 },
  { hour: '11h', done: 171, planned: 175 },
  { hour: '12h', done: 96, planned: 110 },
  { hour: '13h', done: 64, planned: 90 },
  { hour: '14h', done: 38, planned: 120 },
];

export interface TimelineEvent {
  id: string;
  when: string;
  title: string;
  detail: string;
  state: 'done' | 'current' | 'next';
}

export const tracking = {
  order: 'ENC-004812',
  client: 'Loja Fictícia Comércio S.A.',
  recipient: 'M. A. S. (destinatário fictício)',
  destination: 'Rua Exemplo, 120 · Bairro Modelo',
  promise: 'Hoje, até 18h',
  events: [
    { id: 'e1', when: 'qui., 03/12 · 16:20', title: 'Coletada', detail: 'Coleta COL-1179 no remetente, 2 volumes.', state: 'done' },
    { id: 'e2', when: 'qui., 03/12 · 19:05', title: 'Recebida no Depósito Centro', detail: 'Leitura de entrada e triagem para a Zona Norte.', state: 'done' },
    { id: 'e3', when: 'sex., 04/12 · 07:48', title: 'Saiu para entrega', detail: 'Romaneio RM-24120, parada 7 de 18.', state: 'current' },
    { id: 'e4', when: 'Previsto até 18h', title: 'Entrega e comprovante', detail: 'Comprovante publicado no portal após a baixa.', state: 'next' },
  ] satisfies TimelineEvent[],
  volumes: [
    { id: 'v1', code: 'VOL-77250-1', weight: '2,4 kg', status: { label: 'Em rota', tone: 'info' } as Badge },
    { id: 'v2', code: 'VOL-77250-2', weight: '0,8 kg', status: { label: 'Em rota', tone: 'info' } as Badge },
  ],
};

export const returnCase = {
  code: 'DEV-0091',
  order: 'ENC-004377',
  reason: 'Destinatário ausente após 3 tentativas',
  authorization: { label: 'Autorizada pelo cliente', tone: 'success' } as Badge,
  custody: [
    { id: 'c1', when: 'ter., 01/12 · 14:10', title: '3ª tentativa sem sucesso', detail: 'Ocorrência OC-2290 registrada pela Equipe Leste 05.', state: 'done' },
    { id: 'c2', when: 'ter., 01/12 · 18:32', title: 'Retorno ao Depósito Centro', detail: 'Leitura de retorno no fechamento do romaneio RM-24088.', state: 'done' },
    { id: 'c3', when: 'qua., 02/12 · 09:00', title: 'Devolução autorizada', detail: 'Cliente optou por devolução ao remetente.', state: 'done' },
    { id: 'c4', when: 'sex., 04/12 · 10:00', title: 'Coleta de devolução agendada', detail: 'Entrega ao remetente com comprovante de recebimento.', state: 'current' },
  ] satisfies TimelineEvent[],
  volumes: [
    { id: 'd1', code: 'VOL-76102-1', place: 'Depósito Centro · Prateleira R-04', since: '1 dia e 15 h', status: { label: 'Em custódia', tone: 'neutral' } as Badge },
  ],
};
