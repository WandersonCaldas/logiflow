import { useId, useRef, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { jobsApi, orgApi } from '../../../api/endpoints';
import type { BlockReason, Decision, DispatchStatus, Discrepancy, ReconciliationStatus, ScanResult, TransferItemStatus, TransferStatus } from '../../../api/custodia';
import type { Holder } from '../../../api/operacao';
import type { Id, JobRef } from '../../../api/types';
import type { StatusLabel } from '../../../lib/labels';
import { useAuth, usePermissions } from '../../../auth/session';
import { Button } from '../../../components/Button';
import { Icon } from '../../../components/Icon';
import { holderKind, shortId } from '../../operacao/shared';
import { isScannable, normalizeScan } from './ScanPage';
import '../../../styles/custodia.css';

/** PK-07 · rótulos e apoio das telas de custódia (M12), expedição e transferências (M13). */

export const blockReason: Record<BlockReason, string> = {
  damaged: 'Avaria',
  unexpected: 'Origem inesperada',
  missing: 'Ausente na conferência',
  transfer: 'Faltante de transferência',
};

export const scanResult: Record<ScanResult, StatusLabel> = {
  ok: { label: 'Conferido', tone: 'success' },
  missing: { label: 'Ausente', tone: 'danger' },
  unexpected: { label: 'Excedente', tone: 'warning' },
  duplicate: { label: 'Duplicado', tone: 'neutral' },
  damaged: { label: 'Avariado', tone: 'danger' },
};

export const discrepancyReason: Record<Discrepancy['reason'], string> = {
  ok: 'Conferido',
  missing: 'Ausente',
  unexpected: 'Excedente',
  duplicate: 'Leitura duplicada',
  damaged: 'Avariado',
  ineligible: 'Inelegível (fora do depósito, bloqueado ou cancelado)',
  invalid: 'Leitura inválida',
};

export const decisionLabel: Record<Decision, string> = {
  'accept-count': 'Aceitar a contagem',
  'keep-blocked': 'Manter bloqueado',
  release: 'Liberar o bloqueio',
  'resolve-loss': 'Baixa por perda (M19)',
};

/** Decisões aplicáveis ao resultado do item (mesma regra do servidor; perda depende do M19). */
export function decisionsFor(result: ScanResult, hasVolume: boolean): Decision[] {
  if (result === 'ok') return [];
  if (result === 'missing') return ['keep-blocked', 'release'];
  return hasVolume ? ['accept-count', 'keep-blocked', 'release'] : ['accept-count'];
}

export const reconciliationStatus: Record<ReconciliationStatus, StatusLabel> = {
  open: { label: 'Com divergência', tone: 'warning' },
  resolved: { label: 'Encerrada', tone: 'success' },
};

export const dispatchStatus: Record<DispatchStatus, StatusLabel> = {
  open: { label: 'Em conferência', tone: 'info' },
  checked: { label: 'Conferida', tone: 'success' },
  released: { label: 'Liberada', tone: 'neutral' },
  canceled: { label: 'Cancelada', tone: 'neutral' },
};

export const transferStatus: Record<TransferStatus, StatusLabel> = {
  prepared: { label: 'Preparada', tone: 'info' },
  'in-transit': { label: 'Em trânsito', tone: 'warning' },
  partial: { label: 'Recebida em parte', tone: 'warning' },
  received: { label: 'Recebida', tone: 'success' },
  'closed-with-discrepancy': { label: 'Encerrada com divergência', tone: 'danger' },
  canceled: { label: 'Cancelada', tone: 'neutral' },
};

export const transferItemStatus: Record<TransferItemStatus, StatusLabel> = {
  planned: { label: 'Na relação', tone: 'info' },
  'in-transit': { label: 'Em trânsito', tone: 'warning' },
  received: { label: 'Recebido', tone: 'success' },
  resolved: { label: 'Faltante tratado', tone: 'danger' },
};

export const movementAction: Record<string, string> = {
  'pickup-collect': 'Coleta',
  'depot-receive': 'Recebimento no depósito',
  'depot-sort': 'Triagem',
  'reconciliation-accept': 'Aceite por conciliação',
  'transfer-ship': 'Embarque em transferência',
  'transfer-receive': 'Recebimento da transferência',
  'dispatch-release': 'Saída para entrega',
  'dispatch-load': 'Carga no veículo',
  delivery: 'Entrega',
  'return-receive': 'Retorno ao depósito',
  compensation: 'Lançamento compensatório',
};

export const dispatchStatusOptions = Object.entries(dispatchStatus).map(([value, s]) => ({ value, label: s.label }));
export const transferStatusOptions = Object.entries(transferStatus).map(([value, s]) => ({ value, label: s.label }));
export const reconciliationStatusOptions = Object.entries(reconciliationStatus).map(([value, s]) => ({ value, label: s.label }));

/** Posse legível: tipo, custodiante conhecido e posição de triagem. */
export function holderText(h: Holder, depots?: { id: Id; code: string; name: string }[]): string {
  const base = holderKind[h.kind];
  const who = h.kind === 'depot' ? (depots?.find((d) => d.id === h.id)?.code ?? shortId(h.id)) : h.id ? shortId(h.id) : '';
  return [base, who, h.locationLabel].filter(Boolean).join(' · ');
}

/** Tempo desde o último movimento, em linguagem curta. */
export function since(iso: string | null | undefined, now = Date.now()): string {
  if (!iso) return '—';
  const min = Math.max(0, Math.round((now - new Date(iso).getTime()) / 60_000));
  if (min < 60) return `${min} min`;
  const h = Math.floor(min / 60);
  if (h < 48) return `${h} h`;
  return `${Math.floor(h / 24)} d`;
}

/** Depósitos ativos visíveis no alcance (todas as filiais do vínculo). */
export function useScopeDepots() {
  const perms = usePermissions();
  return useQuery({
    queryKey: ['admin', 'depots', 'options', 'scope'],
    queryFn: ({ signal }) => orgApi.listDepots({ pageSize: 100, active: true, sort: 'code' }, signal),
    select: (p) => p.items,
    enabled: perms.has('organizacao.read-depots'),
    staleTime: 60_000,
  });
}

/** Filial no alcance do vínculo atual (define quem embarca e quem recebe uma transferência). */
export function useInScope() {
  const auth = useAuth();
  return (branchId: Id | undefined) => !!branchId && (auth.context?.allBranches === true || (auth.context?.branches ?? []).some((b) => b.id === branchId));
}

export const currentMembership = (auth: ReturnType<typeof useAuth>) => auth.context?.membershipId;

/** Acompanha um processamento (202) até concluir. */
export function useJob(job: JobRef | undefined) {
  return useQuery({
    queryKey: ['admin', 'jobs', 'watch', job?.id],
    queryFn: () => jobsApi.get('admin', job?.id ?? '', { pageSize: 25 }),
    enabled: !!job,
    refetchInterval: (q) => (q.state.data && !['queued', 'running'].includes(q.state.data.status) ? false : 1500),
  });
}

export interface ScanRead {
  code: string;
  damaged: boolean;
}

/**
 * Leitura contínua de códigos (leitor em modo teclado envia Enter) com marcação de avaria, lista removível e anúncio
 * da contagem. Não envia nada sozinha: o formulário dono decide quando conferir.
 */
export function ScanCollector({
  reads,
  onChange,
  label = 'Código lido ou digitado',
  allowDamaged = true,
  disabled,
  expected,
}: {
  reads: ScanRead[];
  onChange: (reads: ScanRead[]) => void;
  label?: string;
  allowDamaged?: boolean;
  disabled?: boolean;
  /** Códigos esperados: mostra o resumo dos faltantes e marca o que não estava previsto. */
  expected?: string[];
}) {
  const id = useId();
  const input = useRef<HTMLInputElement>(null);
  const [code, setCode] = useState('');
  const [damaged, setDamaged] = useState(false);
  const [error, setError] = useState<string>();
  const add = () => {
    const c = normalizeScan(code);
    if (!isScannable(c)) {
      setError('Código inválido: use de 4 a 40 letras e números, como impresso na etiqueta.');
      input.current?.focus();
      return;
    }
    setError(undefined);
    onChange([{ code: c, damaged }, ...reads]);
    setCode('');
    setDamaged(false);
    input.current?.focus();
  };
  const expectedSet = expected ? new Set(expected) : undefined;
  const readSet = new Set(reads.map((r) => r.code));
  const missing = expected?.filter((c) => !readSet.has(c)) ?? [];
  const counts = new Map<string, number>();
  for (const r of reads) counts.set(r.code, (counts.get(r.code) ?? 0) + 1);
  return (
    <div className="lf-stack-sm">
      <div className="lf-scan-form" role="group" aria-label="Leitura de códigos">
        <div className="lf-field">
          <label className="lf-label" htmlFor={id}>
            {label}
          </label>
          <input
            ref={input}
            id={id}
            className="lf-input"
            autoComplete="off"
            autoCapitalize="characters"
            spellCheck={false}
            maxLength={60}
            disabled={disabled}
            aria-describedby={error ? `${id}-error` : `${id}-hint`}
            aria-invalid={error ? true : undefined}
            value={code}
            onChange={(e) => setCode(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Enter') {
                e.preventDefault();
                add();
              }
            }}
          />
          <span className="lf-hint" id={`${id}-hint`}>
            O leitor envia o código seguido de Enter.
          </span>
          {error ? (
            <span className="lf-field-error" id={`${id}-error`}>
              {error}
            </span>
          ) : null}
        </div>
        <Button variant="secondary" onClick={add} disabled={disabled}>
          <Icon name="plus" />
          Adicionar leitura
        </Button>
      </div>
      {allowDamaged ? (
        <label className="lf-check">
          <input type="checkbox" checked={damaged} disabled={disabled} onChange={(e) => setDamaged(e.target.checked)} />
          <span>Próxima leitura com avaria</span>
        </label>
      ) : null}
      <p className="lf-hint" role="status" aria-live="polite">
        {reads.length === 0 ? 'Nenhuma leitura.' : `${reads.length} leitura(s), ${readSet.size} código(s) distinto(s).`}
        {expected ? ` ${missing.length} faltante(s) de ${expected.length} esperado(s).` : ''}
      </p>
      {reads.length > 0 ? (
        <ul className="lf-scan-reads" aria-label="Leituras">
          {reads.map((r, i) => (
            <li key={`${r.code}-${i}`}>
              <span className="lf-code">{r.code}</span>
              <span className="lf-scan-tags">
                {r.damaged ? <span className="lf-tag lf-tag--danger">avaria</span> : null}
                {(counts.get(r.code) ?? 0) > 1 ? <span className="lf-tag">repetido</span> : null}
                {expectedSet && !expectedSet.has(r.code) ? <span className="lf-tag lf-tag--warning">fora da lista</span> : null}
              </span>
              <Button size="sm" variant="ghost" disabled={disabled} onClick={() => onChange(reads.filter((_, j) => j !== i))} aria-label={`Remover leitura ${r.code}`}>
                <Icon name="close" />
              </Button>
            </li>
          ))}
        </ul>
      ) : null}
      {expected && missing.length > 0 && reads.length > 0 ? (
        <details className="lf-scan-missing">
          <summary>Faltantes ({missing.length})</summary>
          <ul>
            {missing.map((c) => (
              <li key={c} className="lf-code">
                {c}
              </li>
            ))}
          </ul>
        </details>
      ) : null}
    </div>
  );
}

/** Separa leituras em lidas (sem avaria) e avariadas para os comandos de conferência. */
export function splitReads(reads: ScanRead[]): { scannedCodes: string[]; damagedCodes: string[] } {
  return { scannedCodes: reads.filter((r) => !r.damaged).map((r) => r.code), damagedCodes: reads.filter((r) => r.damaged).map((r) => r.code) };
}

/** Lista de divergências agregadas (expedição e transferência). */
export function DiscrepancyList({ items }: { items: Discrepancy[] }) {
  if (items.length === 0) return null;
  return (
    <ul className="lf-discrepancies">
      {items.map((d, i) => (
        <li key={`${d.reason}-${d.code ?? 'x'}-${i}`}>
          <strong>{discrepancyReason[d.reason]}</strong>
          {d.code ? (
            <>
              {' · '}
              <span className="lf-code">{d.code}</span>
            </>
          ) : d.count > 1 || d.reason === 'unexpected' || d.reason === 'invalid' ? (
            ` · ${d.count} código(s) não reconhecido(s)`
          ) : null}
          {d.code && d.count > 1 ? ` · ${d.count}×` : null}
        </li>
      ))}
    </ul>
  );
}
