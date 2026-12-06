import { useId } from 'react';
import { useQuery } from '@tanstack/react-query';
import { orgApi } from '../../../api/endpoints';
import type { CourierView, VehicleView } from '../../../api/cadastros-types';
import type { ManifestStatus, RouteStatus, StopKind, StopStatus } from '../../../api/roteirizacao';
import type { Id } from '../../../api/types';
import { usePermissions } from '../../../auth/session';
import type { StatusLabel } from '../../../lib/labels';
import { shortId } from '../../operacao/shared';
import { vehicleKinds } from '../cadastros/shared';
import '../../../styles/roteirizacao.css';

/** PK-08 · rótulos e apoio comum de rotas, roteirização e romaneios (cor nunca é o único indicador). */

export const routeStatus: Record<RouteStatus, StatusLabel> = {
  draft: { label: 'Rascunho', tone: 'neutral' },
  published: { label: 'Publicada', tone: 'info' },
  executing: { label: 'Em execução', tone: 'warning' },
  completed: { label: 'Concluída', tone: 'success' },
  canceled: { label: 'Arquivada', tone: 'neutral' },
};

export const manifestStatus: Record<ManifestStatus, StatusLabel> = {
  draft: { label: 'Rascunho', tone: 'neutral' },
  closed: { label: 'Fechado', tone: 'info' },
  executing: { label: 'Em execução', tone: 'warning' },
  finished: { label: 'Encerrado', tone: 'success' },
  canceled: { label: 'Cancelado', tone: 'neutral' },
};

export const stopKind: Record<StopKind, string> = { pickup: 'Coleta', delivery: 'Entrega', return: 'Retorno ao depósito' };

export const stopStatus: Record<StopStatus, StatusLabel> = {
  planned: { label: 'Planejada', tone: 'neutral' },
  executed: { label: 'Executada', tone: 'success' },
  failed: { label: 'Sem sucesso', tone: 'danger' },
};

/** Motivos de recusa do motor (RN-14-02) e da validação. */
export const routingCodes: Record<string, string> = {
  SEM_COORDENADA: 'Sem coordenadas',
  SEM_RECURSO: 'Sem recurso',
  CAPACIDADE: 'Capacidade do veículo',
  JANELA: 'Janela inviável',
  PRECEDENCIA: 'Coleta precedente não alocada',
  LIMITE_PROCESSAMENTO: 'Limite de processamento',
  JORNADA: 'Fora da jornada',
  reservado: 'Recurso já reservado',
};

export const routeStatusOptions = Object.entries(routeStatus).map(([value, s]) => ({ value, label: s.label }));
export const manifestStatusOptions = Object.entries(manifestStatus).map(([value, s]) => ({ value, label: s.label }));

/** Minutos em texto curto: "45 min", "2 h 05 min". */
export function formatMinutes(n: number | null | undefined): string {
  if (n == null) return '—';
  if (n < 60) return `${n} min`;
  const h = Math.floor(n / 60);
  const m = n % 60;
  return m === 0 ? `${h} h` : `${h} h ${String(m).padStart(2, '0')} min`;
}

export const formatDecimal = (v: string | number | null | undefined) => (v == null || v === '' ? '—' : String(v).replace('.', ','));

/** Data ISO (aaaa-mm-dd) para dd/mm/aaaa. */
export function formatDay(date: string | null | undefined): string {
  if (!date) return '—';
  const [y, m, d] = date.split('-');
  return `${d}/${m}/${y}`;
}

/** Coordenada decimal com até 6 casas (sinal opcional); devolve undefined para digitação inválida. */
export function coordInput(raw: string): string | undefined {
  const v = raw.replace(',', '.').trim();
  return /^-?\d{0,3}(\.\d{0,6})?$/.test(v) ? v : undefined;
}

/** Hoje no fuso do navegador (aaaa-mm-dd). */
export function today(now = new Date()): string {
  const y = now.getFullYear();
  const m = String(now.getMonth() + 1).padStart(2, '0');
  const d = String(now.getDate()).padStart(2, '0');
  return `${y}-${m}-${d}`;
}

export function courierLabel(list: CourierView[] | undefined, id: Id | undefined | null): string {
  const c = list?.find((x) => x.id === id);
  return c ? `${c.code} · ${c.name}` : shortId(id);
}

export function vehicleLabel(list: VehicleView[] | undefined, id: Id | undefined | null): string {
  const v = list?.find((x) => x.id === id);
  return v ? `${v.code} · ${vehicleKinds[v.kind] ?? v.kind}${v.plate ? ` · ${v.plate}` : ''}` : shortId(id);
}

export function useDepotOptions(branchId: Id | undefined) {
  const perms = usePermissions();
  return useQuery({
    queryKey: ['admin', 'depots', 'options', branchId],
    queryFn: ({ signal }) => orgApi.listDepots({ pageSize: 100, branchId, active: true }, signal),
    select: (p) => p.items,
    enabled: !!branchId && perms.has('organizacao.read-depots'),
    staleTime: 60_000,
  });
}

export function depotLabel(list: { id: Id; code: string; name: string }[] | undefined, id: Id | undefined | null): string {
  const d = list?.find((x) => x.id === id);
  return d ? `${d.code} · ${d.name}` : shortId(id);
}

/** Filtro de data compacto com rótulo visível (mesma linguagem das seleções de filtro). */
export function FilterDate({ label, value, onChange }: { label: string; value: string; onChange: (v: string) => void }) {
  const id = useId();
  return (
    <div className="lf-fdate">
      <label htmlFor={id}>{label}</label>
      <input id={id} type="date" value={value} onChange={(e) => onChange(e.target.value)} />
    </div>
  );
}
