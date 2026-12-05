import { useState } from 'react';
import { Link, useLocation, useSearchParams } from 'react-router';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { orgApi } from '../../../api/endpoints';
import type { Address, BranchView, Id } from '../../../api/types';
import type { VersionStatus } from '../../../api/cadastros-types';
import { usePermissions } from '../../../auth/session';
import { Checkbox, SelectField, TextField } from '../../../components/form';
import { useToast } from '../../../components/toast';
import { digitsOnly, formatCep } from '../../../lib/format';
import { UFS, type StatusLabel } from '../../../lib/labels';
import '../../../styles/cadastros.css';

/** Erros de formulário com id e mensagem por caminho (subconjunto de useFormErrors). */
export interface FieldErrors {
  id: (path: string) => string;
  error: (path: string) => string | undefined;
}

export const emptyAddr: Address = { cep: '', uf: '', municipality: '', street: '', number: '', district: '', complement: '' };

export const addressLabels = (prefix: string, legend = 'Endereço'): Record<string, string> => ({
  [`${prefix}.cep`]: `${legend}: CEP`,
  [`${prefix}.uf`]: `${legend}: UF`,
  [`${prefix}.municipality`]: `${legend}: município`,
  [`${prefix}.street`]: `${legend}: logradouro`,
  [`${prefix}.number`]: `${legend}: número`,
  [`${prefix}.complement`]: `${legend}: complemento`,
  [`${prefix}.district`]: `${legend}: bairro`,
  [`${prefix}.ibgeCode`]: `${legend}: código IBGE`,
});

export const addressFields = (prefix: string) => Object.keys(addressLabels(prefix));

/** Validação local do Address (tipos.md): CEP com 8 dígitos, UF e campos obrigatórios. */
export function checkAddress(a: Address, prefix: string): Record<string, string> {
  const e: Record<string, string> = {};
  if (digitsOnly(a.cep).length !== 8) e[`${prefix}.cep`] = 'Informe o CEP com 8 dígitos.';
  if (!a.uf) e[`${prefix}.uf`] = 'Escolha a UF.';
  if (!a.municipality.trim()) e[`${prefix}.municipality`] = 'Informe o município.';
  if (!a.street.trim()) e[`${prefix}.street`] = 'Informe o logradouro.';
  if (!a.number.trim()) e[`${prefix}.number`] = 'Informe o número ou S/N.';
  if (!a.district.trim()) e[`${prefix}.district`] = 'Informe o bairro.';
  return e;
}

/** Address no formato do contrato: CEP só com dígitos e opcionais vazios omitidos. */
export function toAddress(a: Address): Address {
  const out: Address = {
    cep: digitsOnly(a.cep, 8),
    uf: a.uf,
    municipality: a.municipality.trim(),
    street: a.street.trim(),
    number: a.number.trim(),
    district: a.district.trim(),
  };
  if (a.complement?.trim()) out.complement = a.complement.trim();
  if (a.ibgeCode?.trim()) out.ibgeCode = a.ibgeCode.trim();
  if (a.lat && a.lng) {
    out.lat = a.lat;
    out.lng = a.lng;
  }
  return out;
}

export function formatAddress(a: Address | undefined): string {
  if (!a) return '—';
  return `${a.street}, ${a.number}${a.complement ? ` ${a.complement}` : ''} · ${a.district} · ${a.municipality}/${a.uf} · ${formatCep(a.cep)}`;
}

/** Endereço com preenchimento manual integral (RN-04-02), erros por campo. */
export function AddressFieldset({
  value,
  onChange,
  errors,
  prefix,
  legend = 'Endereço',
}: {
  value: Address;
  onChange: (a: Address) => void;
  errors: FieldErrors;
  prefix: string;
  legend?: string;
}) {
  const set = (k: keyof Address) => (e: { target: { value: string } }) => onChange({ ...value, [k]: e.target.value });
  const p = (k: string) => `${prefix}.${k}`;
  return (
    <fieldset className="lf-form-section">
      <legend>{legend}</legend>
      <div className="lf-grid-2">
        <TextField id={errors.id(p('cep'))} label="CEP" required inputMode="numeric" autoComplete="postal-code" value={formatCep(value.cep)} onChange={(e) => onChange({ ...value, cep: digitsOnly(e.target.value, 8) })} error={errors.error(p('cep'))} />
        <SelectField id={errors.id(p('uf'))} label="UF" required value={value.uf} onChange={set('uf')} placeholder="Selecione" options={UFS.map((u) => ({ value: u, label: u }))} error={errors.error(p('uf'))} />
        <TextField id={errors.id(p('municipality'))} label="Município" required maxLength={200} value={value.municipality} onChange={set('municipality')} error={errors.error(p('municipality'))} />
        <TextField id={errors.id(p('ibgeCode'))} label="Código IBGE" hint="Opcional; deve ser coerente com a UF." inputMode="numeric" maxLength={7} value={value.ibgeCode ?? ''} onChange={(e) => onChange({ ...value, ibgeCode: digitsOnly(e.target.value, 7) })} error={errors.error(p('ibgeCode'))} />
        <TextField id={errors.id(p('district'))} label="Bairro" required maxLength={200} value={value.district} onChange={set('district')} error={errors.error(p('district'))} />
        <TextField id={errors.id(p('street'))} label="Logradouro" required maxLength={200} value={value.street} onChange={set('street')} error={errors.error(p('street'))} />
        <TextField id={errors.id(p('number'))} label="Número" required maxLength={20} value={value.number} onChange={set('number')} error={errors.error(p('number'))} />
        <TextField id={errors.id(p('complement'))} label="Complemento" maxLength={200} value={value.complement ?? ''} onChange={set('complement')} error={errors.error(p('complement'))} />
      </div>
    </fieldset>
  );
}

/** Estado de edição na URL (`?editar=<id>|novo`), como nas telas de estrutura. */
export function useEditParam(): [string | null, (id: string | null) => void] {
  const [sp, setSp] = useSearchParams();
  return [
    sp.get('editar'),
    (id) =>
      setSp((prev) => {
        const n = new URLSearchParams(prev);
        if (id) n.set('editar', id);
        else n.delete('editar');
        return n;
      }),
  ];
}

/** Filiais visíveis (EP-03-02) para filtros e formulários. */
export function useBranches() {
  const perms = usePermissions();
  return useQuery({
    queryKey: ['admin', 'branches', 'options'],
    queryFn: ({ signal }) => orgApi.listBranches({ pageSize: 100 }, signal),
    select: (p) => p.items,
    enabled: perms.has('organizacao.read-branches'),
    staleTime: 60_000,
  });
}

export function branchLabel(branches: BranchView[] | undefined, id: Id | undefined): string {
  if (!id) return '—';
  const b = branches?.find((x) => x.id === id);
  return b ? `${b.code} · ${b.name}` : id.slice(0, 8);
}

export const branchOptions = (branches: BranchView[] | undefined, keep?: Id[]) =>
  (branches ?? []).filter((b) => b.active || keep?.includes(b.id)).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }));

/** Lista de filiais com caixas de seleção (vínculo multi-filial). */
export function BranchChecks({
  branches,
  value,
  onChange,
  error,
  id,
  legend = 'Filiais',
}: {
  branches: BranchView[];
  value: Id[];
  onChange: (ids: Id[]) => void;
  error?: string;
  id: string;
  legend?: string;
}) {
  return (
    <fieldset className="lf-fieldset" id={id} aria-describedby={error ? `${id}-error` : undefined} tabIndex={-1}>
      <legend>
        {legend}
        <span className="lf-required"> (obrigatório)</span>
      </legend>
      <div className="lf-check-grid">
        {branches
          .filter((b) => b.active || value.includes(b.id))
          .map((b) => (
            <Checkbox
              key={b.id}
              label={`${b.code} · ${b.name}`}
              checked={value.includes(b.id)}
              onChange={(e) => onChange(e.target.checked ? [...value, b.id] : value.filter((x) => x !== b.id))}
            />
          ))}
      </div>
      {error ? (
        <span className="lf-field-error" id={`${id}-error`}>
          {error}
        </span>
      ) : null}
    </fieldset>
  );
}

/** Ativa/inativa por PUT completo com motivo; 409 DEPENDENCIA_ATIVA lista as dependências. */
export function useToggle<T extends { id: Id; active: boolean }>(
  save: (item: T, reason: string) => Promise<unknown>,
  invalidate: readonly unknown[],
  labels: { on: string; off: string },
) {
  const qc = useQueryClient();
  const toast = useToast();
  const [target, setTarget] = useState<T>();
  const m = useMutation({
    mutationFn: ({ item, reason }: { item: T; reason: string }) => save(item, reason),
    onSuccess: (_d, { item }) => {
      toast.success(item.active ? labels.off : labels.on);
      setTarget(undefined);
      void qc.invalidateQueries({ queryKey: invalidate });
    },
  });
  return { target, setTarget, m };
}

export const activeFilterOptions = (fem = false) => [
  { value: 'true', label: fem ? 'Ativas' : 'Ativos' },
  { value: 'false', label: fem ? 'Inativas' : 'Inativos' },
];

export const boolFilter = (v: string | undefined) => (v === undefined ? undefined : v === 'true');

export const versionStatus: Record<VersionStatus, StatusLabel> = {
  scheduled: { label: 'Prevista', tone: 'info' },
  current: { label: 'Vigente', tone: 'success' },
  superseded: { label: 'Substituída', tone: 'neutral' },
  ended: { label: 'Encerrada', tone: 'warning' },
};

export const vehicleKinds: Record<string, string> = {
  walking: 'A pé',
  bicycle: 'Bicicleta',
  motorcycle: 'Motocicleta',
  car: 'Carro',
  van: 'Utilitário (van)',
  truck: 'Caminhão',
};

export const serviceKinds: Record<string, string> = { pickup: 'Coleta', delivery: 'Entrega', both: 'Coleta e entrega' };

export const reasonCategories: Record<string, string> = {
  delivery: 'Entrega',
  pickup: 'Coleta',
  return: 'Devolução',
  sla: 'SLA (pausa)',
  custody: 'Custódia',
};

export const proofKindLabels: Record<string, string> = {
  signature: 'Assinatura',
  photo: 'Foto',
  document: 'Documento do recebedor',
  manual: 'Registro manual',
};

/** Telefone E.164 (tipos.md); números +55 exigem DDD e 8 ou 9 dígitos. */
export function isE164(v: string): boolean {
  const s = v.replace(/[\s()-]/g, '');
  if (!/^\+[1-9]\d{7,14}$/.test(s)) return false;
  return !s.startsWith('+55') || s.length === 13 || s.length === 14;
}

export const normalizePhone = (v: string) => v.replace(/[\s()-]/g, '');

export const EMAIL = /^[^@\s]{1,64}@[^@\s]+\.[^@\s]+$/;

/** Decimal positivo em texto com escala máxima. */
export function isPositiveDecimal(v: string, scale: number): boolean {
  const re = new RegExp(`^\\d+(\\.\\d{1,${scale}})?$`);
  return re.test(v.trim()) && Number(v) > 0;
}

/** Aceita vírgula decimal digitada e devolve ponto (contrato). */
export const decimalInput = (v: string) => v.replace(',', '.').replace(/[^\d.]/g, '');

// ---------- Datas no fuso da filial ----------

/** Deslocamento (minutos) do fuso IANA no instante informado. */
export function tzOffsetMinutes(timeZone: string, at: Date): number {
  const part = new Intl.DateTimeFormat('en-US', { timeZone, timeZoneName: 'longOffset' })
    .formatToParts(at)
    .find((p) => p.type === 'timeZoneName')?.value;
  const m = /GMT([+-])(\d{2}):?(\d{2})?/.exec(part ?? '');
  if (!m) return 0;
  const sign = m[1] === '-' ? -1 : 1;
  return sign * (Number(m[2]) * 60 + Number(m[3] ?? 0));
}

/** Data e hora locais (fuso da filial) → timestamp ISO com offset explícito. */
export function localToIso(date: string, time: string, timeZone: string): string {
  const [y, mo, d] = date.split('-').map(Number);
  const [h, mi] = time.split(':').map(Number);
  const guess = Date.UTC(y ?? 1970, (mo ?? 1) - 1, d ?? 1, h ?? 0, mi ?? 0);
  let off = tzOffsetMinutes(timeZone, new Date(guess));
  off = tzOffsetMinutes(timeZone, new Date(guess - off * 60_000));
  const sign = off < 0 ? '-' : '+';
  const abs = Math.abs(off);
  const hh = String(Math.floor(abs / 60)).padStart(2, '0');
  const mm = String(abs % 60).padStart(2, '0');
  return `${date}T${time}:00${sign}${hh}:${mm}`;
}

/** Partes locais (yyyy-MM-dd e HH:mm) de um instante no fuso informado. */
export function isoToLocal(iso: string, timeZone: string): { date: string; time: string } {
  const parts = new Intl.DateTimeFormat('en-CA', {
    timeZone,
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
    hourCycle: 'h23',
  }).formatToParts(new Date(iso));
  const get = (t: string) => parts.find((p) => p.type === t)?.value ?? '00';
  return { date: `${get('year')}-${get('month')}-${get('day')}`, time: `${get('hour')}:${get('minute')}` };
}

export function formatInZone(iso: string, timeZone: string): string {
  const l = isoToLocal(iso, timeZone);
  const [y, m, d] = l.date.split('-');
  return `${d}/${m}/${y} ${l.time}`;
}

/** Data local de hoje (yyyy-MM-dd) no fuso informado. */
export function todayIn(timeZone: string, now = new Date()): string {
  return isoToLocal(now.toISOString(), timeZone).date;
}

export function addDays(date: string, n: number): string {
  const [y, m, d] = date.split('-').map(Number);
  const t = new Date(Date.UTC(y ?? 1970, (m ?? 1) - 1, (d ?? 1) + n));
  return t.toISOString().slice(0, 10);
}

/** Valor para input datetime-local a partir de um ISO (horário do navegador). */
export function toLocalInput(iso: string | undefined): string {
  const d = iso ? new Date(iso) : new Date(Date.now() + 60 * 60_000);
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

/** datetime-local (horário do navegador) → ISO UTC. */
export function fromLocalInput(v: string): string {
  const d = new Date(v);
  return Number.isNaN(d.getTime()) ? '' : d.toISOString();
}

// ---------- Abas de Configurações ----------

export function ConfigTabs() {
  const p = usePermissions();
  const { pathname } = useLocation();
  const tabs = [
    { to: '/admin/configuracoes', label: 'Operação', visible: p.has('configuracoes.read'), exact: true },
    { to: '/admin/configuracoes/calendarios', label: 'Calendários', visible: p.has('configuracoes.read-calendar') },
    { to: '/admin/configuracoes/motivos', label: 'Motivos', visible: p.has('configuracoes.read-reasons') },
    { to: '/admin/configuracoes/prazos', label: 'Prazos de SLA', visible: p.has('indicadores.read-policy') },
  ].filter((t) => t.visible);
  if (tabs.length < 2) return null;
  return (
    <nav className="lf-tabs" aria-label="Configurações">
      {tabs.map((t) => (
        <Link key={t.to} to={t.to} aria-current={pathname === t.to || (!t.exact && pathname.startsWith(`${t.to}/`)) ? 'page' : undefined}>
          {t.label}
        </Link>
      ))}
    </nav>
  );
}

/** Primeira aba de Configurações visível para o perfil. */
export function firstConfigPath(has: (c: string) => boolean): string {
  if (has('configuracoes.read')) return '/admin/configuracoes';
  if (has('configuracoes.read-calendar')) return '/admin/configuracoes/calendarios';
  if (has('configuracoes.read-reasons')) return '/admin/configuracoes/motivos';
  return '/admin/configuracoes/prazos';
}
