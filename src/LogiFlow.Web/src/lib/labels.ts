import type { FileStatus, InvitationStatus, JobStatus, PrivacyCaseType, PrivacyStatus } from '../api/types';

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
  // PK-12 · M24
  'auditoria.exportacao': 'Exportação da trilha de auditoria',
  'privacidade.extrato': 'Extrato de dados do titular',
  // PK-04 · M09/M10/M11
  'documentos.emissao': 'Emissão de minutas e etiquetas',
  'documentos.lote': 'Documentos em lote',
  'coletas.lote': 'Coletas em lote',
  'encomendas.lote': 'Encomendas em lote',
  // PK-06 · M08
  'importacoes.validar': 'Validação de planilha',
  'importacoes.aplicar': 'Aplicação de planilha',
  // PK-11 · M20
  'indicadores.exportacao': 'Exportação de relatório',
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

// ---------- PK-12 · M24 · Auditoria e privacidade ----------
export const auditOutcome: Record<string, StatusLabel> = {
  success: { label: 'Sucesso', tone: 'success' },
  denied: { label: 'Negado', tone: 'warning' },
  failed: { label: 'Falhou', tone: 'danger' },
};

export const privacyStatus: Record<PrivacyStatus, StatusLabel> = {
  received: { label: 'Recebida', tone: 'info' },
  verified: { label: 'Verificada', tone: 'info' },
  'in-analysis': { label: 'Em análise', tone: 'warning' },
  approved: { label: 'Deferida', tone: 'success' },
  denied: { label: 'Recusada', tone: 'neutral' },
  executed: { label: 'Executada', tone: 'success' },
  responded: { label: 'Respondida', tone: 'success' },
  closed: { label: 'Encerrada', tone: 'neutral' },
};

export const privacyType: Record<PrivacyCaseType, string> = {
  access: 'Acesso',
  correction: 'Correção',
  portability: 'Portabilidade',
  block: 'Bloqueio',
  elimination: 'Eliminação (anonimização)',
};

export const privacyActionLabel: Record<string, string> = {
  receive: 'Recebida',
  verify: 'Identidade verificada',
  hold: 'Retenção legal aplicada',
  'release-hold': 'Retenção legal liberada',
  propose: 'Decisão proposta',
  approve: 'Decisão aprovada',
  reject: 'Solicitação recusada',
  execute: 'Decisão executada',
  respond: 'Resposta registrada',
};

/** PK-12 · escopo da retenção legal. */
export const legalHoldScope: Record<string, string> = {
  company: 'Empresa toda',
  client: 'Cliente',
  case: 'Solicitação de titular',
};

export const resourceTypes: Record<string, string> = {
  tenant: 'Empresa',
  branch: 'Filial',
  depot: 'Depósito',
  'iam.role': 'Perfil',
  'iam.membership': 'Vínculo',
  'iam.user_account': 'Conta',
  'iam.challenge': 'Convite ou recuperação',
  job: 'Processamento',
  file_asset: 'Arquivo',
  notification_preference: 'Preferência de aviso',
  privacy_case: 'Solicitação de titular',
  retention_policy: 'Política de retenção',
  // PK-04
  shipment: 'Encomenda',
  pickup: 'Coleta',
  volume: 'Volume',
  operational_document: 'Documento operacional',
};

export const resourceTypeLabel = (k: string): string => resourceTypes[k] ?? k;
