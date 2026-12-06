import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { servicesApi } from '../../api/cadastros';
import type { VolumeInput, WindowInput } from '../../api/cadastros-types';
import type {
  ClientEventView,
  ContactAddress,
  DocumentStatus,
  EventView,
  HolderKind,
  PickupStatus,
  TrackingState,
  VolumeState,
  WindowView,
} from '../../api/operacao';
import type { Address, Id } from '../../api/types';
import { usePermissions } from '../../auth/session';
import { Button } from '../../components/Button';
import { TextField } from '../../components/form';
import { formatDateTime } from '../../lib/format';
import type { StatusLabel } from '../../lib/labels';
import { uuidv4 } from '../../lib/uuid';
import {
  AddressFieldset,
  EMAIL,
  addressLabels,
  checkAddress,
  decimalInput,
  emptyAddr,
  fromLocalInput,
  isE164,
  isPositiveDecimal,
  normalizePhone,
  toAddress,
  toLocalInput,
  type FieldErrors,
} from '../admin/cadastros/shared';
import '../../styles/operacao.css';

/** PK-04 · apoio comum das telas de coletas, encomendas e documentos (administração e portal do cliente). */

// ---------- Rótulos (cor nunca é o único indicador) ----------
export const pickupStatus: Record<PickupStatus, StatusLabel> = {
  requested: { label: 'Solicitada', tone: 'info' },
  scheduled: { label: 'Agendada', tone: 'info' },
  assigned: { label: 'Atribuída', tone: 'warning' },
  collected: { label: 'Coletada', tone: 'success' },
  failed: { label: 'Insucesso', tone: 'danger' },
  canceled: { label: 'Cancelada', tone: 'neutral' },
};

export const trackingState: Record<TrackingState, StatusLabel> = {
  requested: { label: 'Solicitada', tone: 'info' },
  accepted: { label: 'Aceita', tone: 'info' },
  'in-operation': { label: 'Em operação', tone: 'warning' },
  delivered: { label: 'Entregue', tone: 'success' },
  'closed-partially': { label: 'Concluída parcialmente', tone: 'warning' },
  returned: { label: 'Devolvida', tone: 'neutral' },
  canceled: { label: 'Cancelada', tone: 'neutral' },
};

export const volumeState: Record<VolumeState, StatusLabel> = {
  'no-custody': { label: 'Sem posse', tone: 'neutral' },
  'at-depot': { label: 'No depósito', tone: 'info' },
  'with-courier': { label: 'Com entregador', tone: 'warning' },
  'in-transfer': { label: 'Em transferência', tone: 'warning' },
  delivered: { label: 'Entregue', tone: 'success' },
  returned: { label: 'Devolvido', tone: 'neutral' },
  lost: { label: 'Extraviado', tone: 'danger' },
};

export const holderKind: Record<HolderKind, string> = {
  none: 'Sem posse (remetente)',
  depot: 'Depósito',
  courier: 'Entregador',
  transfer: 'Transferência',
  recipient: 'Destinatário',
  returned: 'Devolvido ao remetente',
  lost: 'Extraviado',
};

export const documentStatus: Record<DocumentStatus, StatusLabel> = {
  pending: { label: 'Em emissão', tone: 'info' },
  active: { label: 'Vigente', tone: 'success' },
  superseded: { label: 'Substituída', tone: 'neutral' },
  canceled: { label: 'Cancelada', tone: 'neutral' },
  failed: { label: 'Falhou', tone: 'danger' },
};

export const flagLabels: Record<string, StatusLabel> = {
  late: { label: 'Atrasada', tone: 'danger' },
  'coverage-exception': { label: 'Exceção de cobertura', tone: 'warning' },
};

export const documentKind: Record<string, string> = { waybill: 'Minuta', label: 'Etiqueta' };
export const documentFormat: Record<string, string> = { a4: 'A4', label100x150: '100 × 150 mm' };

export const pickupStatusOptions = Object.entries(pickupStatus).map(([value, s]) => ({ value, label: s.label }));
export const trackingStateOptions = [
  ...Object.entries(trackingState).map(([value, s]) => ({ value, label: s.label })),
  { value: 'late', label: 'Atrasadas' },
];

export function formatWindow(w: WindowView | null | undefined): string {
  if (!w) return '—';
  return `${formatDateTime(w.startAt)} – ${formatDateTime(w.endAt)}`;
}

export const formatVolumeSize = (v: { weightKg: string; lengthCm: string; widthCm: string; heightCm: string }) =>
  `${v.weightKg.replace('.', ',')} kg · ${v.lengthCm.replace('.', ',')} × ${v.widthCm.replace('.', ',')} × ${v.heightCm.replace('.', ',')} cm`;

/** Rótulo curto do id (8 primeiros caracteres) quando a referência não está carregada. */
export const shortId = (id: Id | null | undefined) => (id ? id.slice(0, 8) : '—');

// ---------- Opções ----------
/** Serviços vigentes do administrativo (EP-06-06) ou do cliente (EP-06-09). */
export function useServiceOptions(portal: 'admin' | 'client') {
  const perms = usePermissions();
  return useQuery({
    queryKey: [portal, 'services', 'options', 'operacao'],
    queryFn: async ({ signal }) =>
      portal === 'admin'
        ? (await servicesApi.list({ pageSize: 100, sort: 'code' }, signal)).items.filter((s) => s.status === 'current').map((s) => ({ id: s.id, code: s.code, name: s.name }))
        : (await servicesApi.listClient({ pageSize: 100, sort: 'name' }, signal)).items.map((s) => ({ id: s.id, code: s.code, name: s.name })),
    enabled: portal === 'admin' ? perms.has('servicos.read') : true,
    staleTime: 60_000,
  });
}

export function serviceLabel(list: { id: Id; code: string; name: string }[] | undefined, id: Id): string {
  const s = list?.find((x) => x.id === id);
  return s ? `${s.code} · ${s.name}` : shortId(id);
}

// ---------- Contato com endereço ----------
export interface ContactForm {
  name: string;
  phone: string;
  email: string;
  address: Address;
}

export const emptyContact: ContactForm = { name: '', phone: '', email: '', address: emptyAddr };

export const contactLabels = (prefix: string, legend: string): Record<string, string> => ({
  [`${prefix}.name`]: `${legend}: nome`,
  [`${prefix}.phone`]: `${legend}: telefone`,
  [`${prefix}.email`]: `${legend}: e-mail`,
  ...addressLabels(`${prefix}.address`, legend),
});

export function checkContact(c: ContactForm, prefix: string): Record<string, string> {
  const e: Record<string, string> = { ...checkAddress(c.address, `${prefix}.address`) };
  if (!c.name.trim()) e[`${prefix}.name`] = 'Informe o nome.';
  if (c.phone.trim() && !isE164(c.phone)) e[`${prefix}.phone`] = 'Use o formato internacional, por exemplo +5511912345678.';
  if (c.email.trim() && !EMAIL.test(c.email.trim())) e[`${prefix}.email`] = 'Informe um e-mail válido.';
  return e;
}

export function toContact(c: ContactForm): ContactAddress {
  return {
    name: c.name.trim(),
    phone: c.phone.trim() ? normalizePhone(c.phone) : null,
    email: c.email.trim() || null,
    address: toAddress(c.address),
  };
}

export function ContactFieldset({
  value,
  onChange,
  errors,
  prefix,
  legend,
}: {
  value: ContactForm;
  onChange: (c: ContactForm) => void;
  errors: FieldErrors;
  prefix: string;
  legend: string;
}) {
  return (
    <fieldset className="lf-form-section">
      <legend>{legend}</legend>
      <div className="lf-stack">
        <div className="lf-grid-3">
          <TextField id={errors.id(`${prefix}.name`)} label="Nome" required maxLength={200} autoComplete="off" value={value.name} onChange={(e) => onChange({ ...value, name: e.target.value })} error={errors.error(`${prefix}.name`)} />
          <TextField id={errors.id(`${prefix}.phone`)} label="Telefone" type="tel" inputMode="tel" maxLength={20} hint="Opcional. Formato +55DDNNNNNNNNN." value={value.phone} onChange={(e) => onChange({ ...value, phone: e.target.value })} error={errors.error(`${prefix}.phone`)} />
          <TextField id={errors.id(`${prefix}.email`)} label="E-mail" type="email" maxLength={254} hint="Opcional." value={value.email} onChange={(e) => onChange({ ...value, email: e.target.value })} error={errors.error(`${prefix}.email`)} />
        </div>
        <AddressFieldset value={value.address} onChange={(address) => onChange({ ...value, address })} errors={errors} prefix={`${prefix}.address`} legend={`Endereço (${legend.toLowerCase()})`} />
      </div>
    </fieldset>
  );
}

// ---------- Janela ----------
export interface WindowForm {
  start: string;
  end: string;
}

export const defaultWindow = (startHours = 2, hours = 4): WindowForm => ({
  start: toLocalInput(new Date(Date.now() + startHours * 3_600_000).toISOString()),
  end: toLocalInput(new Date(Date.now() + (startHours + hours) * 3_600_000).toISOString()),
});

export const windowFromView = (w: WindowView): WindowForm => ({ start: toLocalInput(w.startAt), end: toLocalInput(w.endAt) });

export function checkWindow(w: WindowForm, prefix: string, opts: { future?: boolean; optional?: boolean } = {}): Record<string, string> {
  const e: Record<string, string> = {};
  if (opts.optional && !w.start && !w.end) return e;
  const s = fromLocalInput(w.start);
  const f = fromLocalInput(w.end);
  if (!s) e[`${prefix}.startAt`] = 'Informe o início da janela.';
  if (!f) e[`${prefix}.endAt`] = 'Informe o fim da janela.';
  if (s && f && new Date(f) <= new Date(s)) e[`${prefix}.endAt`] = 'O fim deve ser depois do início.';
  if (s && f && new Date(f).getTime() - new Date(s).getTime() > 31 * 86_400_000) e[`${prefix}.endAt`] = 'A janela pode ter no máximo 31 dias.';
  if (opts.future && f && new Date(f) <= new Date()) e[`${prefix}.endAt`] = 'A janela precisa terminar no futuro.';
  return e;
}

export const toWindow = (w: WindowForm): WindowInput => ({ startAt: fromLocalInput(w.start), endAt: fromLocalInput(w.end) });

export function WindowFields({
  value,
  onChange,
  errors,
  prefix,
  legend,
  hint,
  required = true,
}: {
  value: WindowForm;
  onChange: (w: WindowForm) => void;
  errors: FieldErrors;
  prefix: string;
  legend: string;
  hint?: string;
  required?: boolean;
}) {
  return (
    <fieldset className="lf-fieldset">
      <legend>{legend}</legend>
      <div className="lf-grid-2">
        <TextField id={errors.id(`${prefix}.startAt`)} label="Início" type="datetime-local" required={required} value={value.start} onChange={(e) => onChange({ ...value, start: e.target.value })} error={errors.error(`${prefix}.startAt`)} />
        <TextField id={errors.id(`${prefix}.endAt`)} label="Fim" type="datetime-local" required={required} value={value.end} onChange={(e) => onChange({ ...value, end: e.target.value })} hint={hint ?? 'Horário do seu navegador.'} error={errors.error(`${prefix}.endAt`)} />
      </div>
    </fieldset>
  );
}

// ---------- Volumes ----------
export interface VolumeRow {
  weightKg: string;
  lengthCm: string;
  widthCm: string;
  heightCm: string;
}

export const emptyVolume: VolumeRow = { weightKg: '', lengthCm: '', widthCm: '', heightCm: '' };

export function volumeLabels(n: number): Record<string, string> {
  const l: Record<string, string> = { volumes: 'Volumes' };
  for (let i = 0; i < n; i++) {
    l[`volumes.${i}.weightKg`] = `Volume ${i + 1}: peso`;
    l[`volumes.${i}.lengthCm`] = `Volume ${i + 1}: comprimento`;
    l[`volumes.${i}.widthCm`] = `Volume ${i + 1}: largura`;
    l[`volumes.${i}.heightCm`] = `Volume ${i + 1}: altura`;
  }
  return l;
}

export function checkVolumes(rows: VolumeRow[]): Record<string, string> {
  const e: Record<string, string> = {};
  if (rows.length === 0) e.volumes = 'Informe ao menos um volume.';
  rows.forEach((v, i) => {
    if (!isPositiveDecimal(v.weightKg, 3)) e[`volumes.${i}.weightKg`] = 'Informe o peso em kg (até 3 casas).';
    if (!isPositiveDecimal(v.lengthCm, 2)) e[`volumes.${i}.lengthCm`] = 'Informe o comprimento em cm.';
    if (!isPositiveDecimal(v.widthCm, 2)) e[`volumes.${i}.widthCm`] = 'Informe a largura em cm.';
    if (!isPositiveDecimal(v.heightCm, 2)) e[`volumes.${i}.heightCm`] = 'Informe a altura em cm.';
  });
  return e;
}

export const toVolumes = (rows: VolumeRow[]): VolumeInput[] =>
  rows.map((v, i) => ({ ordinal: i + 1, weightKg: v.weightKg.trim(), lengthCm: v.lengthCm.trim(), widthCm: v.widthCm.trim(), heightCm: v.heightCm.trim() }));

export function VolumesEditor({ rows, onChange, errors, max = 100 }: { rows: VolumeRow[]; onChange: (rows: VolumeRow[]) => void; errors: FieldErrors; max?: number }) {
  const set = (i: number, k: keyof VolumeRow, v: string) => onChange(rows.map((x, j) => (j === i ? { ...x, [k]: decimalInput(v) } : x)));
  return (
    <fieldset className="lf-fieldset" id={errors.id('volumes')} tabIndex={-1}>
      <legend>Volumes ({rows.length})</legend>
      <div className="lf-stack">
        {rows.map((v, i) => (
          <div key={i} className="lf-volume-row" role="group" aria-label={`Volume ${i + 1}`}>
            <TextField id={errors.id(`volumes.${i}.weightKg`)} label="Peso (kg)" required inputMode="decimal" value={v.weightKg} onChange={(e) => set(i, 'weightKg', e.target.value)} error={errors.error(`volumes.${i}.weightKg`)} />
            <TextField id={errors.id(`volumes.${i}.lengthCm`)} label="Compr. (cm)" required inputMode="decimal" value={v.lengthCm} onChange={(e) => set(i, 'lengthCm', e.target.value)} error={errors.error(`volumes.${i}.lengthCm`)} />
            <TextField id={errors.id(`volumes.${i}.widthCm`)} label="Largura (cm)" required inputMode="decimal" value={v.widthCm} onChange={(e) => set(i, 'widthCm', e.target.value)} error={errors.error(`volumes.${i}.widthCm`)} />
            <TextField id={errors.id(`volumes.${i}.heightCm`)} label="Altura (cm)" required inputMode="decimal" value={v.heightCm} onChange={(e) => set(i, 'heightCm', e.target.value)} error={errors.error(`volumes.${i}.heightCm`)} />
            {rows.length > 1 ? (
              <Button size="sm" variant="ghost" onClick={() => onChange(rows.filter((_, j) => j !== i))}>
                Remover<span className="lf-visually-hidden"> volume {i + 1}</span>
              </Button>
            ) : null}
          </div>
        ))}
        {rows.length < max ? (
          <div className="lf-row">
            <Button size="sm" variant="secondary" onClick={() => onChange([...rows, { ...emptyVolume }])}>
              Adicionar volume
            </Button>
            {rows.length > 0 ? (
              <Button size="sm" variant="ghost" onClick={() => onChange([...rows, { ...(rows[rows.length - 1] ?? emptyVolume) }])}>
                Repetir o último
              </Button>
            ) : null}
          </div>
        ) : null}
      </div>
    </fieldset>
  );
}

// ---------- Linha do tempo ----------
/** Linha do tempo operacional (administração): ordem de ocorrência, ator e alterações mascaradas. */
export function Timeline({ events, empty = 'Nenhum evento registrado.' }: { events: EventView[]; empty?: string }) {
  if (events.length === 0) return <p className="lf-hint">{empty}</p>;
  return (
    <ol className="lf-timeline">
      {events.map((e) => (
        <li key={e.id} className="lf-timeline-item">
          <span className="lf-timeline-dot" aria-hidden="true" />
          <div className="lf-timeline-body">
            <p className="lf-timeline-title">{e.summary}</p>
            <p className="lf-hint">
              <time dateTime={e.occurredAt}>{formatDateTime(e.occurredAt)}</time>
              {e.recordedAt !== e.occurredAt ? <> · registrado {formatDateTime(e.recordedAt)}</> : null} · nº {e.sequence}
            </p>
            {e.changes && e.changes.length > 0 ? (
              <ul className="lf-timeline-changes">
                {e.changes.map((c) => (
                  <li key={c.field}>
                    <code>{c.field}</code>: {c.before ?? '—'} → {c.after ?? '—'}
                  </li>
                ))}
              </ul>
            ) : null}
          </div>
        </li>
      ))}
    </ol>
  );
}

/** Rastreamento publicado ao cliente (rótulos públicos, sem dados internos). */
export function PublicTimeline({ events, empty = 'Ainda não há movimentações publicadas.' }: { events: ClientEventView[]; empty?: string }) {
  if (events.length === 0) return <p className="lf-hint">{empty}</p>;
  return (
    <ol className="lf-timeline lf-timeline--public">
      {events.map((e, i) => (
        <li key={`${e.eventType}-${e.occurredAt}-${i}`} className="lf-timeline-item" aria-current={i === events.length - 1 ? 'step' : undefined}>
          <span className="lf-timeline-dot" aria-hidden="true" />
          <div className="lf-timeline-body">
            <p className="lf-timeline-title">{e.label}</p>
            <p className="lf-hint">
              <time dateTime={e.occurredAt}>{formatDateTime(e.occurredAt)}</time>
              {e.municipality ? <> · {e.municipality}</> : null}
            </p>
            {e.detail ? <p>{e.detail}</p> : null}
          </div>
        </li>
      ))}
    </ol>
  );
}

/** Etapas do rastreamento do cliente (solicitado → aceito → em operação → concluído). */
export function TrackingSteps({ state }: { state: TrackingState }) {
  const steps: { key: string; label: string }[] = [
    { key: 'requested', label: 'Solicitado' },
    { key: 'accepted', label: 'Aceito' },
    { key: 'in-operation', label: 'Em operação' },
    { key: 'done', label: state === 'returned' ? 'Devolvido' : state === 'closed-partially' ? 'Concluído parcialmente' : 'Entregue' },
  ];
  if (state === 'canceled') return <p className="lf-tracking-canceled">Pedido cancelado.</p>;
  const index = state === 'requested' ? 0 : state === 'accepted' ? 1 : state === 'in-operation' ? 2 : 3;
  return (
    <ol className="lf-steps" aria-label="Etapas do pedido">
      {steps.map((s, i) => (
        <li key={s.key} className={i < index ? 'lf-step lf-step--done' : i === index ? 'lf-step lf-step--current' : 'lf-step'} aria-current={i === index ? 'step' : undefined}>
          <span className="lf-step-mark" aria-hidden="true">
            {i + 1}
          </span>
          <span>
            {s.label}
            <span className="lf-visually-hidden">{i < index ? ' (concluída)' : i === index ? ' (etapa atual)' : ' (pendente)'}</span>
          </span>
        </li>
      ))}
    </ol>
  );
}

/** Chave de idempotência estável por formulário: repetir o envio não duplica o comando (troca após sucesso). */
export function useIdempotencyKey(): [string, () => void] {
  const [key, setKey] = useState(() => uuidv4());
  return [key, () => setKey(uuidv4())];
}
