import { useState, type ReactNode } from 'react';
import type { ShipmentDetail, ShipmentInput } from '../../api/operacao';
import { Button } from '../../components/Button';
import { Checkbox, ErrorSummary, SelectField, TextField, TextareaField } from '../../components/form';
import { useFormErrors } from '../../lib/useFormErrors';
import {
  checkContact,
  checkVolumes,
  checkWindow,
  contactLabels,
  ContactFieldset,
  defaultWindow,
  emptyContact,
  emptyVolume,
  toContact,
  toVolumes,
  toWindow,
  useServiceOptions,
  volumeLabels,
  VolumesEditor,
  windowFromView,
  WindowFields,
  type ContactForm,
  type VolumeRow,
  type WindowForm,
} from './shared';

export type FormErrorsApi = ReturnType<typeof useFormErrors>;

const BASE_LABELS: Record<string, string> = {
  ref: 'Referência',
  serviceId: 'Serviço',
  notes: 'Observações',
  extraCodes: 'Extras',
  'window.startAt': 'Janela: início',
  'window.endAt': 'Janela: fim',
  ...contactLabels('origin', 'Remetente'),
  ...contactLabels('destination', 'Destinatário'),
};

const fromDetail = (c: ShipmentDetail['origin']): ContactForm => ({ name: c.name, phone: c.phone ?? '', email: c.email ?? '', address: { ...c.address } });

/**
 * Formulário de pedido de remessa (ShipmentInput) compartilhado entre administração e portal do cliente: referência,
 * serviço, remetente, destinatário, volumes, janela opcional, extras e observações, com validação local espelhando o
 * servidor e erros por campo vindos do problem+json.
 */
export function ShipmentForm({
  portal,
  formId,
  initial,
  top,
  topLabels = {},
  validateTop,
  onSubmit,
  onCancel,
  busy,
  submitLabel,
  general,
}: {
  portal: 'admin' | 'client';
  formId: string;
  initial?: ShipmentDetail;
  top?: (errors: FormErrorsApi) => ReactNode;
  topLabels?: Record<string, string>;
  validateTop?: () => Record<string, string>;
  onSubmit: (input: ShipmentInput, errors: FormErrorsApi) => void;
  onCancel?: () => void;
  busy: boolean;
  submitLabel: string;
  general?: ReactNode;
}) {
  const services = useServiceOptions(portal);
  const [ref, setRef] = useState(initial?.ref ?? '');
  const [serviceId, setServiceId] = useState(initial?.serviceId ?? '');
  const [origin, setOrigin] = useState<ContactForm>(initial ? fromDetail(initial.origin) : emptyContact);
  const [destination, setDestination] = useState<ContactForm>(initial ? fromDetail(initial.destination) : emptyContact);
  const [rows, setRows] = useState<VolumeRow[]>(
    initial?.volumes.length ? initial.volumes.map((v) => ({ weightKg: v.weightKg, lengthCm: v.lengthCm, widthCm: v.widthCm, heightCm: v.heightCm })) : [{ ...emptyVolume }],
  );
  const [useWindow, setUseWindow] = useState(Boolean(initial?.window));
  const [win, setWin] = useState<WindowForm>(() => (initial?.window ? windowFromView(initial.window) : defaultWindow(24, 8)));
  const [notes, setNotes] = useState(initial?.notes ?? '');
  const [extras, setExtras] = useState((initial?.extraCodes ?? []).join(', '));
  const labels = { ...BASE_LABELS, ...volumeLabels(rows.length), ...topLabels };
  const errors = useFormErrors(formId, Object.keys(labels));
  const submit = () => {
    const e: Record<string, string> = {
      ...(validateTop?.() ?? {}),
      ...checkContact(origin, 'origin'),
      ...checkContact(destination, 'destination'),
      ...checkVolumes(rows),
      ...(useWindow ? checkWindow(win, 'window', { future: true }) : {}),
    };
    if (!ref.trim()) e.ref = 'Informe a referência do pedido.';
    if (!serviceId) e.serviceId = 'Escolha o serviço.';
    const codes = extras.split(/[,\s]+/).map((c) => c.trim().toUpperCase()).filter(Boolean);
    if (codes.some((c) => !/^[A-Z0-9_-]{1,40}$/.test(c))) e.extraCodes = 'Use códigos de extras separados por vírgula (letras, números, _ ou -).';
    if (!errors.setLocal(e)) return;
    onSubmit(
      {
        ref: ref.trim(),
        serviceId,
        origin: toContact(origin),
        destination: toContact(destination),
        volumes: toVolumes(rows),
        window: useWindow ? toWindow(win) : undefined,
        notes: notes.trim() || undefined,
        extraCodes: codes,
      },
      errors,
    );
  };
  return (
    <form className="lf-stack" noValidate aria-label={submitLabel} onSubmit={(e) => { e.preventDefault(); submit(); }}>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={labels} />
      {general}
      {top ? top(errors) : null}
      <div className="lf-grid-2">
        <TextField id={errors.id('ref')} label="Referência" required maxLength={100} hint="Seu número do pedido. Única por cliente; repetir com o mesmo conteúdo não duplica." value={ref} onChange={(e) => setRef(e.target.value)} error={errors.error('ref')} />
        <SelectField
          id={errors.id('serviceId')}
          label="Serviço"
          required
          value={serviceId}
          onChange={(e) => setServiceId(e.target.value)}
          placeholder={services.isPending ? 'Carregando…' : 'Selecione'}
          options={(services.data ?? []).map((s) => ({ value: s.id, label: `${s.code} · ${s.name}` }))}
          error={errors.error('serviceId')}
        />
      </div>
      <ContactFieldset value={origin} onChange={setOrigin} errors={errors} prefix="origin" legend="Remetente" />
      <ContactFieldset value={destination} onChange={setDestination} errors={errors} prefix="destination" legend="Destinatário" />
      <VolumesEditor rows={rows} onChange={setRows} errors={errors} />
      <div className="lf-stack-sm">
        <Checkbox label="Informar janela de entrega desejada" checked={useWindow} onChange={(e) => setUseWindow(e.target.checked)} />
        {useWindow ? <WindowFields value={win} onChange={setWin} errors={errors} prefix="window" legend="Janela de entrega" /> : null}
      </div>
      <div className="lf-grid-2">
        <TextField id={errors.id('extraCodes')} label="Extras (opcional)" hint="Códigos da tabela de preço, separados por vírgula (ex.: SEGURO)." value={extras} onChange={(e) => setExtras(e.target.value)} error={errors.error('extraCodes')} />
        <TextareaField id={errors.id('notes')} label="Observações" maxLength={1000} value={notes} onChange={(e) => setNotes(e.target.value)} error={errors.error('notes')} />
      </div>
      <div className="lf-row">
        <Button type="submit" variant="primary" loading={busy}>
          {submitLabel}
        </Button>
        {onCancel ? (
          <Button variant="secondary" onClick={onCancel} disabled={busy}>
            Cancelar
          </Button>
        ) : null}
      </div>
    </form>
  );
}
