import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { settingsApi } from '../../../api/cadastros';
import type { BillingTrigger, SettingsInput, SettingsVersionView } from '../../../api/cadastros-types';
import { usePermissions } from '../../../auth/session';
import { Button } from '../../../components/Button';
import { Dialog } from '../../../components/Dialog';
import { Alert, ErrorState, LoadingState } from '../../../components/feedback';
import { Checkbox, ErrorSummary, SelectField, TextareaField, TextField } from '../../../components/form';
import { PageHeader } from '../../../components/Page';
import { useToast } from '../../../components/toast';
import { formatDateTime } from '../../../lib/format';
import { useFormErrors } from '../../../lib/useFormErrors';
import { MutationError } from '../../shared/common';
import { billingTriggerLabels } from '../cadastros/ClientsPage';
import { ConfigTabs, decimalInput, fromLocalInput } from '../cadastros/shared';

type Group = 'operacao' | 'financeiro' | 'roteirizacao';

interface FieldDef {
  key: keyof SettingsInput;
  label: string;
  group: Group;
  hint?: string;
  /** Inteiro [min, max] ou decimal com 2 casas [min, max]. */
  range?: { min: number; max: number; decimal?: boolean };
  unit?: string;
}

export const SETTINGS_FIELDS: FieldDef[] = [
  { key: 'allowCoverageException', label: 'Permitir exceção de cobertura', group: 'operacao', hint: 'Pedidos fora da área podem ser aceitos com motivo e autorização.' },
  { key: 'redeliveryRequestHours', label: 'Prazo para pedir reentrega', group: 'operacao', range: { min: 1, max: 720 }, unit: 'horas' },
  { key: 'maxExtraAttempts', label: 'Tentativas extras', group: 'operacao', range: { min: 0, max: 5 } },
  { key: 'maxBackdateHours', label: 'Retroação máxima de registros', group: 'operacao', range: { min: 0, max: 168 }, unit: 'horas' },
  { key: 'bulkLimit', label: 'Limite de itens por lote', group: 'operacao', range: { min: 1, max: 500 } },
  { key: 'billingTrigger', label: 'Condição de cobrança padrão', group: 'financeiro' },
  { key: 'travelFactor', label: 'Fator de percurso', group: 'roteirizacao', range: { min: 1, max: 3, decimal: true }, hint: 'Multiplica a distância em linha reta.' },
  { key: 'travelSpeedKmh', label: 'Velocidade média', group: 'roteirizacao', range: { min: 1, max: 120, decimal: true }, unit: 'km/h' },
  { key: 'defaultStopMinutes', label: 'Tempo padrão por parada', group: 'roteirizacao', range: { min: 1, max: 120 }, unit: 'min' },
];

const GROUPS: { id: Group; label: string }[] = [
  { id: 'operacao', label: 'Operação' },
  { id: 'financeiro', label: 'Financeiro' },
  { id: 'roteirizacao', label: 'Roteirização' },
];

const LABELS: Record<string, string> = Object.fromEntries([
  ...SETTINGS_FIELDS.map((f) => [`settings.${f.key}`, f.label]),
  ['effectiveAt', 'Vigência'],
  ['reason', 'Motivo'],
]);

const fmt = (n: number, decimal?: boolean) => (decimal ? n.toFixed(2).replace('.', ',') : String(n));

/** Limites de M25 (RN-25-01): faixas inteiras/decimais, vigência não retroativa e motivo obrigatório. */
export function validateSettings(s: SettingsInput, effectiveAt: string, reason: string, now = Date.now()): Record<string, string> {
  const e: Record<string, string> = {};
  for (const f of SETTINGS_FIELDS) {
    if (!f.range) continue;
    const raw = String(s[f.key]);
    const ok = f.range.decimal ? /^\d+(\.\d{1,2})?$/.test(raw) : /^\d+$/.test(raw);
    const n = Number(raw);
    if (!ok || n < f.range.min || n > f.range.max) {
      e[`settings.${f.key}`] = `Use ${f.range.decimal ? 'um valor com até 2 casas decimais' : 'um número inteiro'} entre ${fmt(f.range.min, f.range.decimal)} e ${fmt(f.range.max, f.range.decimal)}.`;
    }
  }
  if (!effectiveAt) e.effectiveAt = 'Informe a vigência.';
  else if (new Date(effectiveAt).getTime() < now - 60_000) e.effectiveAt = 'A vigência não pode estar no passado.';
  if (!reason.trim()) e.reason = 'Informe o motivo da alteração.';
  return e;
}

function display(f: FieldDef, s: SettingsInput): string {
  const v = s[f.key];
  if (f.key === 'allowCoverageException') return v ? 'Permitida' : 'Não permitida';
  if (f.key === 'billingTrigger') return billingTriggerLabels[v as BillingTrigger] ?? String(v);
  const text = f.range?.decimal ? String(v).replace('.', ',') : String(v);
  return f.unit ? `${text} ${f.unit}` : text;
}

const fieldLabel = (key: string) => SETTINGS_FIELDS.find((f) => f.key === key)?.label ?? key;

function nowLocal(): string {
  const d = new Date(Date.now() + 5 * 60_000);
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

export function SettingsEditor({ current, onClose }: { current: SettingsVersionView; onClose: () => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  const [s, setS] = useState<SettingsInput>(current.settings);
  const [effective, setEffective] = useState(nowLocal);
  const [reason, setReason] = useState('');
  const errors = useFormErrors('configuracoes', Object.keys(LABELS));
  const m = useMutation({
    mutationFn: () =>
      settingsApi.publish({
        settings: { ...s, redeliveryRequestHours: Number(s.redeliveryRequestHours), maxExtraAttempts: Number(s.maxExtraAttempts), maxBackdateHours: Number(s.maxBackdateHours), bulkLimit: Number(s.bulkLimit), defaultStopMinutes: Number(s.defaultStopMinutes) },
        effectiveAt: fromLocalInput(effective),
        reason: reason.trim(),
      }),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ['admin', 'settings'] });
      toast.success('Nova versão das configurações publicada.');
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    if (errors.setLocal(validateSettings(s, effective ? fromLocalInput(effective) : '', reason))) m.mutate();
  };
  const input = (f: FieldDef) => {
    const path = `settings.${f.key}`;
    if (f.key === 'allowCoverageException') {
      return <Checkbox key={f.key} label={f.label} hint={f.hint} checked={s.allowCoverageException} onChange={(e) => setS({ ...s, allowCoverageException: e.target.checked })} />;
    }
    if (f.key === 'billingTrigger') {
      return (
        <SelectField key={f.key} id={errors.id(path)} label={f.label} required value={s.billingTrigger} onChange={(e) => setS({ ...s, billingTrigger: e.target.value as BillingTrigger })} options={Object.entries(billingTriggerLabels).map(([value, label]) => ({ value, label }))} error={errors.error(path)} />
      );
    }
    const r = f.range;
    return (
      <TextField
        key={f.key}
        id={errors.id(path)}
        label={f.unit ? `${f.label} (${f.unit})` : f.label}
        required
        inputMode={r?.decimal ? 'decimal' : 'numeric'}
        hint={`${f.hint ? `${f.hint} ` : ''}Entre ${fmt(r?.min ?? 0, r?.decimal)} e ${fmt(r?.max ?? 0, r?.decimal)}.`}
        value={String(s[f.key])}
        onChange={(e) => setS({ ...s, [f.key]: r?.decimal ? decimalInput(e.target.value) : e.target.value.replace(/\D/g, '') })}
        error={errors.error(path)}
      />
    );
  };
  return (
    <Dialog
      open
      onClose={onClose}
      variant="wide"
      title="Publicar nova versão das configurações"
      description="A versão vigente permanece até a data informada; operações já registradas guardam a versão aplicada."
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={m.isPending}>
            Cancelar
          </Button>
          <Button variant="primary" onClick={submit} loading={m.isPending}>
            Publicar versão
          </Button>
        </>
      }
    >
      <form className="lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); submit(); }}>
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={LABELS} />
        {m.isError && errors.general.length === 0 && Object.keys(errors.fields).length === 0 ? <MutationError error={m.error} /> : null}
        {GROUPS.map((g) => (
          <fieldset key={g.id} className="lf-form-section">
            <legend>{g.label}</legend>
            <div className="lf-grid-2">{SETTINGS_FIELDS.filter((f) => f.group === g.id).map(input)}</div>
          </fieldset>
        ))}
        <fieldset className="lf-form-section">
          <legend>Publicação</legend>
          <div className="lf-grid-2">
            <TextField id={errors.id('effectiveAt')} label="Vigência a partir de" required type="datetime-local" hint="Horário do seu navegador." value={effective} onChange={(e) => setEffective(e.target.value)} error={errors.error('effectiveAt')} />
          </div>
          <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
        </fieldset>
        <button type="submit" hidden />
      </form>
    </Dialog>
  );
}

/** TL-25-01 · Configurações da operação (`/admin/configuracoes`). */
export function SettingsPage() {
  const perms = usePermissions();
  const canManage = perms.has('configuracoes.manage');
  const [group, setGroup] = useState<Group>('operacao');
  const [editing, setEditing] = useState(false);
  const q = useQuery({ queryKey: ['admin', 'settings'], queryFn: () => settingsApi.current() });
  const data = q.data;
  return (
    <div className="lf-page lf-cadastros">
      <PageHeader
        title="Configurações"
        crumbs={[{ label: 'Administração' }, { label: 'Configurações' }]}
        description="Parâmetros da empresa versionados por vigência."
        actions={
          canManage && data ? (
            <Button variant="primary" onClick={() => setEditing(true)}>
              Publicar nova versão
            </Button>
          ) : null
        }
      />
      <ConfigTabs />
      {q.isPending ? (
        <LoadingState rows={6} />
      ) : q.isError ? (
        <ErrorState error={q.error} onRetry={() => void q.refetch()} />
      ) : data ? (
        <div className="lf-stack">
          <section className="lf-panel lf-stack-sm" aria-label="Versão vigente">
            <dl className="lf-dl lf-dl--grid">
              <div>
                <dt>Revisão</dt>
                <dd>{data.revision}</dd>
              </div>
              <div>
                <dt>Vigente desde</dt>
                <dd>{formatDateTime(data.effectiveAt)}</dd>
              </div>
              <div>
                <dt>Motivo</dt>
                <dd>{data.reason || '—'}</dd>
              </div>
            </dl>
            {data.upcoming ? (
              <Alert tone="info" title="Versão agendada.">
                A revisão {data.upcoming.revision} entra em vigor em {formatDateTime(data.upcoming.effectiveAt)}.
              </Alert>
            ) : null}
          </section>
          <section className="lf-panel" aria-label="Parâmetros">
            <div className="lf-subtabs" role="tablist" aria-label="Grupos de parâmetros">
              {GROUPS.map((g) => (
                <button key={g.id} type="button" role="tab" id={`cfg-tab-${g.id}`} aria-controls={`cfg-panel-${g.id}`} aria-selected={group === g.id} onClick={() => setGroup(g.id)}>
                  {g.label}
                </button>
              ))}
            </div>
            <div role="tabpanel" id={`cfg-panel-${group}`} aria-labelledby={`cfg-tab-${group}`}>
              <dl className="lf-dl lf-dl--grid">
                {SETTINGS_FIELDS.filter((f) => f.group === group).map((f) => (
                  <div key={f.key}>
                    <dt>{f.label}</dt>
                    <dd>{display(f, data.settings)}</dd>
                  </div>
                ))}
              </dl>
            </div>
          </section>
          <section className="lf-panel lf-stack-sm" aria-labelledby="cfg-changes">
            <h2 id="cfg-changes" className="lf-section-title">
              Alterações desta versão
            </h2>
            {data.changes.length === 0 ? (
              <p className="lf-hint">Sem alterações em relação à versão anterior.</p>
            ) : (
              <ul>
                {data.changes.map((c) => (
                  <li key={c.field}>
                    <strong>{fieldLabel(c.field)}:</strong> {c.before ?? '—'} → {c.after ?? '—'}
                  </li>
                ))}
              </ul>
            )}
          </section>
        </div>
      ) : null}
      {editing && data ? <SettingsEditor current={data} onClose={() => setEditing(false)} /> : null}
    </div>
  );
}
