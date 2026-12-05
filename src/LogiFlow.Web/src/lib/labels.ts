import type { FileStatus, InvitationStatus, JobStatus } from '../api/types';

export type Tone = 'success' | 'warning' | 'danger' | 'info' | 'neutral';

export interface StatusLabel {
  label: string;
  tone: Tone;
}

export const activeLabel = (active: boolean): StatusLabel =>
  active ? { label: 'Ativo', tone: 'success' } : { label: 'Inativo', tone: 'neutral' };

export const invitationStatus: Record<InvitationStatus, StatusLabel> = {
  pending: { label: 'Pendente', tone: 'warning' },
  accepted: { label: 'Aceito', tone: 'success' },
  revoked: { label: 'Revogado', tone: 'neutral' },
  expired: { label: 'Expirado', tone: 'neutral' },
};

export const jobStatus: Record<JobStatus, StatusLabel> = {
  queued: { label: 'Na fila', tone: 'info' },
  running: { label: 'Em execução', tone: 'info' },
  completed: { label: 'Concluído', tone: 'success' },
  partial: { label: 'Parcial', tone: 'warning' },
  failed: { label: 'Falhou', tone: 'danger' },
  canceled: { label: 'Cancelado', tone: 'neutral' },
  expired: { label: 'Expirado', tone: 'neutral' },
};

export const fileStatus: Record<FileStatus, StatusLabel> = {
  quarantined: { label: 'Em quarentena', tone: 'warning' },
  clean: { label: 'Liberado', tone: 'success' },
  rejected: { label: 'Rejeitado', tone: 'danger' },
  expired: { label: 'Expirado', tone: 'neutral' },
  removed: { label: 'Removido', tone: 'neutral' },
};

export const jobItemStatus: Record<string, StatusLabel> = {
  pending: { label: 'Pendente', tone: 'info' },
  queued: { label: 'Na fila', tone: 'info' },
  succeeded: { label: 'Processado', tone: 'success' },
  completed: { label: 'Processado', tone: 'success' },
  applied: { label: 'Aplicado', tone: 'success' },
  valid: { label: 'Válido', tone: 'success' },
  skipped: { label: 'Ignorado', tone: 'neutral' },
  failed: { label: 'Com pendência', tone: 'danger' },
  invalid: { label: 'Inválido', tone: 'danger' },
};

export function lookup(map: Record<string, StatusLabel>, key: string): StatusLabel {
  return map[key] ?? { label: key, tone: 'neutral' };
}

/** Tipos de processamento conhecidos; tipos novos aparecem pelo código. */
export const jobKinds: Record<string, string> = {
  import: 'Importação',
  'import-validate': 'Validação de importação',
  'import-apply': 'Aplicação de importação',
  report: 'Relatório',
  export: 'Exportação',
  documents: 'Documentos',
  labels: 'Etiquetas',
  optimization: 'Otimização de rotas',
  batch: 'Lote',
  invoice: 'Faturamento',
};

export const jobKindLabel = (k: string): string => jobKinds[k] ?? k;

export const filePurposes: Record<string, string> = {
  proof: 'Comprovante',
  incident: 'Ocorrência',
  custody: 'Custódia',
  privacy: 'Privacidade',
  finance: 'Financeiro',
  import: 'Importação',
};

export const UFS = [
  'AC', 'AL', 'AM', 'AP', 'BA', 'CE', 'DF', 'ES', 'GO', 'MA', 'MG', 'MS', 'MT', 'PA', 'PB', 'PE', 'PI', 'PR', 'RJ',
  'RN', 'RO', 'RR', 'RS', 'SC', 'SE', 'SP', 'TO',
] as const;

/** Fusos IANA brasileiros (RN-03-02). */
export const BR_TIMEZONES = [
  'America/Sao_Paulo',
  'America/Bahia',
  'America/Fortaleza',
  'America/Recife',
  'America/Belem',
  'America/Maceio',
  'America/Araguaina',
  'America/Manaus',
  'America/Cuiaba',
  'America/Campo_Grande',
  'America/Porto_Velho',
  'America/Boa_Vista',
  'America/Rio_Branco',
  'America/Eirunepe',
  'America/Santarem',
  'America/Noronha',
] as const;
