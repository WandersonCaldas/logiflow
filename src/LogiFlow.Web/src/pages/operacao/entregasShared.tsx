import type {
  AttemptOutcome,
  CorrectionStatus,
  IncidentStatus,
  ProofKind,
  ProofMethod,
  ProofStatus,
  ReverseKind,
  ReverseStatus,
  ReverseVolumeState,
} from '../../api/entregas';
import type { Holder, VolumeState } from '../../api/operacao';
import type { Id } from '../../api/types';
import { Checkbox } from '../../components/form';
import { StatusBadge } from '../../components/feedback';
import type { StatusLabel } from '../../lib/labels';
import { fromLocalInput, toLocalInput } from '../admin/cadastros/shared';
import { holderKind, volumeState } from './shared';

/** PK-09 · rótulos e componentes comuns de entregas, ocorrências, comprovantes e reversa (cor nunca é o único indicador). */

export const attemptOutcome: Record<AttemptOutcome, StatusLabel> = {
  success: { label: 'Entregue', tone: 'success' },
  failure: { label: 'Sem sucesso', tone: 'danger' },
  reversal: { label: 'Compensação', tone: 'neutral' },
};

export const incidentStatus: Record<IncidentStatus, StatusLabel> = {
  open: { label: 'Aberta', tone: 'warning' },
  'in-analysis': { label: 'Em análise', tone: 'info' },
  'awaiting-client': { label: 'Aguardando cliente', tone: 'warning' },
  resolved: { label: 'Resolvida', tone: 'success' },
  reopened: { label: 'Reaberta', tone: 'danger' },
};

export const correctionStatus: Record<CorrectionStatus, StatusLabel> = {
  pending: { label: 'Pendente', tone: 'warning' },
  approved: { label: 'Aprovada', tone: 'success' },
  rejected: { label: 'Recusada', tone: 'neutral' },
};

export const proofStatus: Record<ProofStatus, StatusLabel> = {
  draft: { label: 'Rascunho', tone: 'neutral' },
  validated: { label: 'Validado', tone: 'info' },
  linked: { label: 'Vinculado', tone: 'success' },
  published: { label: 'Publicado', tone: 'success' },
  invalidated: { label: 'Invalidado', tone: 'danger' },
};

export const proofKind: Record<ProofKind, string> = { delivery: 'Entrega', return: 'Devolução' };

export const proofMethod: Record<ProofMethod, string> = {
  signature: 'Assinatura',
  photo: 'Foto',
  document: 'Documento do recebedor',
  manual: 'Registro manual',
};

export const reverseKind: Record<ReverseKind, string> = { redelivery: 'Reentrega', return: 'Devolução', loss: 'Perda' };

export const reverseStatus: Record<ReverseStatus, StatusLabel> = {
  requested: { label: 'Solicitada', tone: 'info' },
  approved: { label: 'Aprovada', tone: 'info' },
  rejected: { label: 'Recusada', tone: 'neutral' },
  scheduled: { label: 'Programada', tone: 'info' },
  executing: { label: 'Em execução', tone: 'warning' },
  partial: { label: 'Parcial', tone: 'warning' },
  completed: { label: 'Concluída', tone: 'success' },
  canceled: { label: 'Cancelada', tone: 'neutral' },
};

export const reverseVolumeState: Record<ReverseVolumeState, StatusLabel> = {
  pending: { label: 'Pendente', tone: 'warning' },
  scheduled: { label: 'Programado', tone: 'info' },
  delivered: { label: 'Entregue', tone: 'success' },
  returned: { label: 'Devolvido', tone: 'neutral' },
  lost: { label: 'Extraviado', tone: 'danger' },
  released: { label: 'Liberado', tone: 'neutral' },
};

export const severityLabel = (n: number) => (n >= 4 ? 'Crítica' : n === 3 ? 'Alta' : n === 2 ? 'Média' : 'Baixa');

export const options = (map: Record<string, StatusLabel | string>) =>
  Object.entries(map).map(([value, s]) => ({ value, label: typeof s === 'string' ? s : s.label }));

export interface PickableVolume {
  id: Id;
  code: string;
  ordinal: number;
  state: VolumeState;
  holder?: Holder;
}

/**
 * Seleção de volumes por código. `blocked` devolve o motivo de indisponibilidade (exibido como dica e com o item
 * desabilitado), para que a regra de posse fique visível antes do envio.
 */
export function VolumePicker({
  id,
  legend,
  volumes,
  value,
  onChange,
  blocked,
  error,
}: {
  id: string;
  legend: string;
  volumes: PickableVolume[];
  value: Id[];
  onChange: (ids: Id[]) => void;
  blocked?: (v: PickableVolume) => string | undefined;
  error?: string;
}) {
  const available = volumes.filter((v) => !blocked?.(v));
  const all = available.length > 0 && available.every((v) => value.includes(v.id));
  return (
    <fieldset className="lf-fieldset" id={id} tabIndex={-1} aria-describedby={error ? `${id}-error` : undefined}>
      <legend>
        {legend} ({value.length} de {volumes.length})
      </legend>
      {available.length > 1 ? (
        <Checkbox label="Selecionar todos os disponíveis" checked={all} onChange={(e) => onChange(e.target.checked ? available.map((v) => v.id) : [])} />
      ) : null}
      <div className="lf-check-grid">
        {volumes.map((v) => {
          const reason = blocked?.(v);
          return (
            <div key={v.id} className="lf-check-card">
              <Checkbox
                label={`Volume ${v.ordinal} · ${v.code}`}
                hint={reason ?? `${volumeState[v.state].label}${v.holder ? ` · ${holderKind[v.holder.kind]}` : ''}`}
                checked={value.includes(v.id)}
                disabled={!!reason}
                onChange={(e) => onChange(e.target.checked ? [...value, v.id] : value.filter((x) => x !== v.id))}
              />
            </div>
          );
        })}
      </div>
      {error ? (
        <p className="lf-field-error" id={`${id}-error`}>
          {error}
        </p>
      ) : null}
    </fieldset>
  );
}

/** Códigos dos volumes (na ordem da encomenda) para listas e históricos. */
export function volumeCodes(ids: Id[], volumes: { id: Id; code: string; ordinal: number }[]): string {
  const known = volumes.filter((v) => ids.includes(v.id)).sort((a, b) => a.ordinal - b.ordinal);
  const missing = ids.length - known.length;
  return [...known.map((v) => v.code), ...(missing > 0 ? [`+${missing}`] : [])].join(', ') || '—';
}

export function VolumeStateBadge({ state }: { state: VolumeState }) {
  return <StatusBadge {...volumeState[state]} />;
}

/** Momento informado no formulário (não pode estar no futuro, com tolerância de 5 min). */
export function checkOccurred(v: string, field = 'occurredAt'): Record<string, string> {
  const iso = fromLocalInput(v);
  if (!iso) return { [field]: 'Informe o momento do registro.' };
  if (new Date(iso) > new Date(Date.now() + 5 * 60_000)) return { [field]: 'O momento não pode estar no futuro.' };
  return {};
}

export const nowLocal = () => toLocalInput(new Date().toISOString());
