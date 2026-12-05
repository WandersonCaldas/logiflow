import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { pricingApi, type QuoteView, type ShipmentPriceView } from '../../../api/tarifas';
import type { VolumeInput } from '../../../api/cadastros-types';
import { isApiError } from '../../../api/problem';
import { usePermissions } from '../../../auth/session';
import { Button } from '../../../components/Button';
import { DataTable, type Column } from '../../../components/DataTable';
import { Alert, LoadingState } from '../../../components/feedback';
import { Checkbox, ErrorSummary, SelectField, TextField } from '../../../components/form';
import { PageHeader } from '../../../components/Page';
import { useToast } from '../../../components/toast';
import { formatDateTime } from '../../../lib/format';
import { useFormErrors } from '../../../lib/useFormErrors';
import { uuidv4 } from '../../../lib/uuid';
import { MutationError } from '../../shared/common';
import { decimalInput, isPositiveDecimal, useBranches } from '../cadastros/shared';
import { formatDecimal, formatMoney, isDecimal, partKindLabels, signedDecimalInput, useTariffOptions } from './shared';
import type { MoneyPart } from '../../../api/tarifas';

interface VolumeRow {
  weightKg: string;
  lengthCm: string;
  widthCm: string;
  heightCm: string;
}

const emptyVolume: VolumeRow = { weightKg: '', lengthCm: '', widthCm: '', heightCm: '' };

const BASE_LABELS: Record<string, string> = {
  serviceId: 'Serviço',
  clientId: 'Cliente',
  branchId: 'Filial',
  areaId: 'Área',
  volumes: 'Volumes',
  extraCodes: 'Extras',
};

function volumeLabels(n: number): Record<string, string> {
  const l: Record<string, string> = {};
  for (let i = 0; i < n; i++) {
    l[`volumes.${i}.weightKg`] = `Volume ${i + 1}: peso`;
    l[`volumes.${i}.lengthCm`] = `Volume ${i + 1}: comprimento`;
    l[`volumes.${i}.widthCm`] = `Volume ${i + 1}: largura`;
    l[`volumes.${i}.heightCm`] = `Volume ${i + 1}: altura`;
  }
  return l;
}

const partColumns: Column<MoneyPart>[] = [
  { key: 'kind', header: 'Componente', render: (p) => partKindLabels[p.kind] ?? p.kind },
  { key: 'label', header: 'Descrição', wrap: true, render: (p) => p.label },
  { key: 'amount', header: 'Valor', align: 'right', render: (p) => formatMoney(p.amount) },
];

/** Resultado da simulação: composição, faixa, vigência aplicada, pesos e validade. */
export function QuoteResult({ quote }: { quote: QuoteView }) {
  const t = quote.tariff;
  return (
    <section className="lf-stack" aria-labelledby="simulacao-resultado" role="status" aria-live="polite">
      <h2 id="simulacao-resultado" className="lf-section-title">
        Resultado da simulação
      </h2>
      <p className="lf-quote-total">
        Total: <span data-testid="quote-total">{formatMoney(quote.total)}</span>
      </p>
      <dl className="lf-dl">
        <dt>Tabela aplicada</dt>
        <dd>
          {t.name} · {t.serviceCode} · versão {t.revision}
        </dd>
        <dt>Vigência</dt>
        <dd>
          {formatDateTime(t.from)} – {t.until ? formatDateTime(t.until) : 'sem fim'}
        </dd>
        <dt>Faixa</dt>
        <dd>
          {quote.band.index + 1}ª · {formatDecimal(quote.band.fromKg, 'kg')} – {quote.band.toKg ? formatDecimal(quote.band.toKg, 'kg') : 'em diante'}
        </dd>
        <dt>Peso real</dt>
        <dd>{formatDecimal(quote.actualKg, 'kg')}</dd>
        <dt>Peso cubado</dt>
        <dd>
          {formatDecimal(quote.volumetricKg, 'kg')} ({formatDecimal(quote.cubicM, 'm³')} × {formatDecimal(t.volumetricFactor)})
        </dd>
        <dt>Peso faturável</dt>
        <dd>{formatDecimal(quote.billableKg, 'kg')}</dd>
        <dt>Válida até</dt>
        <dd>{formatDateTime(quote.expiresAt)}</dd>
      </dl>
      <DataTable caption="Composição do preço" columns={partColumns} rows={quote.parts} rowKey={(p) => `${p.kind}-${p.code ?? p.label}`} />
      <p className="lf-hint">A simulação não reserva preço: no aceite, vale a tabela publicada naquele momento; o preço aceito fica registrado e não muda.</p>
    </section>
  );
}

/** Seção do TL-07-02 para ajuste de preço por encomenda já aceita (EP-07-06), com motivo e auditoria. */
function ShipmentAdjustment() {
  const qc = useQueryClient();
  const toast = useToast();
  const [shipmentInput, setShipmentInput] = useState('');
  const [shipmentId, setShipmentId] = useState('');
  const [delta, setDelta] = useState('');
  const [reason, setReason] = useState('');
  const [key, setKey] = useState(() => uuidv4());
  const labels = { shipmentId: 'Encomenda', delta: 'Valor do ajuste', reason: 'Motivo' };
  const errors = useFormErrors('ajuste', Object.keys(labels));
  const price = useQuery({
    queryKey: ['admin', 'shipment-price', shipmentId],
    queryFn: ({ signal }) => pricingApi.shipmentPrice(shipmentId, signal),
    enabled: !!shipmentId,
    retry: false,
  });
  const m = useMutation({
    mutationFn: (p: ShipmentPriceView) => pricingApi.adjust(p.shipmentId, p.shipmentVersion, delta.trim(), reason.trim(), key),
    onSuccess: () => {
      toast.success('Ajuste registrado com o motivo informado.');
      setDelta('');
      setReason('');
      setKey(uuidv4());
      errors.clear();
      void qc.invalidateQueries({ queryKey: ['admin', 'shipment-price', shipmentId] });
    },
    onError: (e) => errors.fromError(e),
  });
  const load = () => {
    const id = shipmentInput.trim();
    const e: Record<string, string> = {};
    if (!/^[0-9a-f-]{36}$/i.test(id)) e.shipmentId = 'Informe o identificador da encomenda (UUID).';
    if (errors.setLocal(e)) {
      m.reset();
      setShipmentId(id);
    }
  };
  const submit = (p: ShipmentPriceView) => {
    const e: Record<string, string> = {};
    if (!isDecimal(delta, 2, true) || Number(delta) === 0) e.delta = 'Informe o valor em reais, diferente de zero (negativo para desconto).';
    if (reason.trim().length < 5) e.reason = 'Descreva o motivo (mínimo de 5 caracteres).';
    if (errors.setLocal(e)) m.mutate(p);
  };
  const p = price.data;
  return (
    <section className="lf-stack" aria-labelledby="ajuste-titulo">
      <h2 id="ajuste-titulo" className="lf-section-title">
        Ajuste de preço por encomenda
      </h2>
      <p className="lf-hint">Para encomendas já aceitas. O preço capturado não é alterado: o ajuste gera um lançamento separado, com motivo e auditoria.</p>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={labels} />
      <form className="lf-grid-2" noValidate onSubmit={(e) => { e.preventDefault(); load(); }} aria-label="Localizar encomenda">
        <TextField id={errors.id('shipmentId')} label="Encomenda (identificador)" className="lf-input--mono" value={shipmentInput} onChange={(e) => setShipmentInput(e.target.value)} error={errors.error('shipmentId')} />
        <div className="lf-form-actions-inline">
          <Button type="submit" variant="secondary">
            Consultar preço
          </Button>
        </div>
      </form>
      {shipmentId && price.isPending ? <LoadingState rows={2} label="Carregando preço da encomenda…" /> : null}
      {price.isError ? <MutationError error={price.error} /> : null}
      {p ? (
        <div className="lf-stack">
          <dl className="lf-dl">
            <dt>Preço aceito</dt>
            <dd>
              {formatMoney(p.snapshot.total)} em {formatDateTime(p.snapshot.acceptedAt)}
              {p.snapshot.tariffRevision ? ` · tabela versão ${p.snapshot.tariffRevision}` : ''}
              {p.snapshot.explicitReason ? ` · preço explícito: ${p.snapshot.explicitReason}` : ''}
            </dd>
            <dt>Total atual</dt>
            <dd data-testid="shipment-current-total">{formatMoney(p.currentTotal)}</dd>
            <dt>Ajustes</dt>
            <dd>
              {p.adjustments.length === 0 ? (
                'Nenhum'
              ) : (
                <ul className="lf-plain-list">
                  {p.adjustments.map((a) => (
                    <li key={a.id}>
                      {formatMoney(a.amount)} · {a.competence} · {a.reason}
                    </li>
                  ))}
                </ul>
              )}
            </dd>
          </dl>
          {p.invoiced ? <Alert tone="warning">Encomenda já faturada: o ajuste exige o fluxo de faturamento (dupla decisão).</Alert> : null}
          <form className="lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); submit(p); }} aria-label="Registrar ajuste">
            <div className="lf-grid-2">
              <TextField id={errors.id('delta')} label="Valor do ajuste (R$)" required inputMode="decimal" value={delta} onChange={(e) => setDelta(signedDecimalInput(e.target.value))} hint="Negativo para desconto." error={errors.error('delta')} />
              <TextField id={errors.id('reason')} label="Motivo" required maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
            </div>
            {m.isError && errors.general.length === 0 && Object.keys(errors.fields).length === 0 ? <MutationError error={m.error} /> : null}
            <div>
              <Button type="submit" variant="primary" loading={m.isPending}>
                Registrar ajuste
              </Button>
            </div>
          </form>
        </div>
      ) : null}
    </section>
  );
}

/** TL-07-02 · Simulador de preço (`/admin/financeiro/simulador`) e ajuste por encomenda. */
export function SimulatorPage() {
  const perms = usePermissions();
  const canQuote = perms.has('tarifas.quote');
  const canAdjust = perms.has('tarifas.adjust');
  const [serviceId, setServiceId] = useState('');
  const [clientId, setClientId] = useState('');
  const [branchId, setBranchId] = useState('');
  const [areaId, setAreaId] = useState('');
  const [volumes, setVolumes] = useState<VolumeRow[]>([{ ...emptyVolume }]);
  const [extras, setExtras] = useState<string[]>([]);
  const [extraText, setExtraText] = useState('');
  const labels = { ...BASE_LABELS, ...volumeLabels(volumes.length) };
  const errors = useFormErrors('simulacao', Object.keys(labels));
  const branches = useBranches();
  const { services, clients, areas, canReadAreas } = useTariffOptions(branchId || undefined);
  const m = useMutation({
    mutationFn: (codes: string[]) =>
      pricingApi.quote({
        serviceId,
        clientId,
        branchId,
        areaId: areaId || undefined,
        volumes: volumes.map<VolumeInput>((v, i) => ({ ordinal: i + 1, weightKg: v.weightKg, lengthCm: v.lengthCm, widthCm: v.widthCm, heightCm: v.heightCm })),
        extraCodes: codes,
      }),
    onSuccess: () => errors.clear(),
    onError: (e) => errors.fromError(e),
  });
  const available = m.data?.availableExtras ?? [];
  const codes = () =>
    available.length
      ? extras
      : extraText
          .split(/[,\s]+/)
          .map((c) => c.trim().toUpperCase())
          .filter(Boolean);
  const validate = () => {
    const e: Record<string, string> = {};
    if (!serviceId) e.serviceId = 'Escolha o serviço.';
    if (!clientId) e.clientId = 'Escolha o cliente.';
    if (!branchId) e.branchId = 'Escolha a filial.';
    if (volumes.length === 0) e.volumes = 'Informe ao menos um volume.';
    volumes.forEach((v, i) => {
      if (!isPositiveDecimal(v.weightKg, 3)) e[`volumes.${i}.weightKg`] = 'Informe o peso em kg (até 3 casas).';
      if (!isPositiveDecimal(v.lengthCm, 2)) e[`volumes.${i}.lengthCm`] = 'Informe o comprimento em cm.';
      if (!isPositiveDecimal(v.widthCm, 2)) e[`volumes.${i}.widthCm`] = 'Informe a largura em cm.';
      if (!isPositiveDecimal(v.heightCm, 2)) e[`volumes.${i}.heightCm`] = 'Informe a altura em cm.';
    });
    return e;
  };
  const submit = () => {
    if (errors.setLocal(validate())) m.mutate(codes());
  };
  const setVol = (i: number, k: keyof VolumeRow, v: string) => setVolumes(volumes.map((x, j) => (j === i ? { ...x, [k]: decimalInput(v) } : x)));
  const absent = isApiError(m.error) && m.error.code === 'TARIFA_AUSENTE';
  return (
    <div className="lf-page">
      <PageHeader
        title="Simulador de preço"
        crumbs={[{ label: 'Financeiro' }, { label: 'Simulador' }]}
        description="Calcula o frete pela tabela publicada mais específica para o cliente, a filial e a área, sem criar encomenda."
      />
      {canQuote ? (
        <form className="lf-stack" noValidate aria-label="Simulação de preço" onSubmit={(e) => { e.preventDefault(); submit(); }}>
          <ErrorSummary formId={errors.formId} fields={errors.fields} general={absent ? [] : errors.general} labels={labels} />
          <div className="lf-grid-2">
            <SelectField id={errors.id('serviceId')} label="Serviço" required value={serviceId} onChange={(e) => setServiceId(e.target.value)} placeholder="Selecione" options={(services.data ?? []).filter((s) => s.status === 'current').map((s) => ({ value: s.id, label: `${s.code} · ${s.name}` }))} error={errors.error('serviceId')} />
            <SelectField id={errors.id('clientId')} label="Cliente" required value={clientId} onChange={(e) => setClientId(e.target.value)} placeholder="Selecione" options={(clients.data ?? []).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))} error={errors.error('clientId')} />
            <SelectField
              id={errors.id('branchId')}
              label="Filial"
              required
              value={branchId}
              onChange={(e) => {
                setBranchId(e.target.value);
                setAreaId('');
              }}
              placeholder="Selecione"
              options={(branches.data ?? []).filter((b) => b.active).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))}
              error={errors.error('branchId')}
            />
            {canReadAreas ? (
              <SelectField
                id={errors.id('areaId')}
                label="Área (opcional)"
                value={areaId}
                onChange={(e) => setAreaId(e.target.value)}
                disabled={!branchId}
                placeholder={branchId ? 'Sem área específica' : 'Escolha a filial primeiro'}
                options={(areas.data ?? []).map((a) => ({ value: a.id, label: `${a.municipality}/${a.uf} · ${a.firstCep}–${a.lastCep}` }))}
                error={errors.error('areaId')}
              />
            ) : null}
          </div>
          <fieldset className="lf-fieldset" id={errors.id('volumes')} tabIndex={-1}>
            <legend>Volumes</legend>
            <div className="lf-stack">
              {volumes.map((v, i) => (
                <div key={i} className="lf-volume-row" role="group" aria-label={`Volume ${i + 1}`}>
                  <TextField id={errors.id(`volumes.${i}.weightKg`)} label="Peso (kg)" required inputMode="decimal" value={v.weightKg} onChange={(e) => setVol(i, 'weightKg', e.target.value)} error={errors.error(`volumes.${i}.weightKg`)} />
                  <TextField id={errors.id(`volumes.${i}.lengthCm`)} label="Compr. (cm)" required inputMode="decimal" value={v.lengthCm} onChange={(e) => setVol(i, 'lengthCm', e.target.value)} error={errors.error(`volumes.${i}.lengthCm`)} />
                  <TextField id={errors.id(`volumes.${i}.widthCm`)} label="Largura (cm)" required inputMode="decimal" value={v.widthCm} onChange={(e) => setVol(i, 'widthCm', e.target.value)} error={errors.error(`volumes.${i}.widthCm`)} />
                  <TextField id={errors.id(`volumes.${i}.heightCm`)} label="Altura (cm)" required inputMode="decimal" value={v.heightCm} onChange={(e) => setVol(i, 'heightCm', e.target.value)} error={errors.error(`volumes.${i}.heightCm`)} />
                  {volumes.length > 1 ? (
                    <Button size="sm" variant="ghost" onClick={() => setVolumes(volumes.filter((_, j) => j !== i))}>
                      Remover<span className="lf-visually-hidden"> volume {i + 1}</span>
                    </Button>
                  ) : null}
                </div>
              ))}
              {volumes.length < 100 ? (
                <div>
                  <Button size="sm" variant="secondary" onClick={() => setVolumes([...volumes, { ...emptyVolume }])}>
                    Adicionar volume
                  </Button>
                </div>
              ) : null}
            </div>
          </fieldset>
          <fieldset className="lf-fieldset" id={errors.id('extraCodes')} tabIndex={-1}>
            <legend>Extras</legend>
            {available.length ? (
              <div className="lf-stack-sm">
                {available.map((x) => (
                  <Checkbox
                    key={x.code}
                    label={`${x.label} (${formatMoney(x.amount)})`}
                    checked={extras.includes(x.code)}
                    onChange={(e) => setExtras(e.target.checked ? [...extras, x.code] : extras.filter((c) => c !== x.code))}
                  />
                ))}
              </div>
            ) : (
              <TextField id={errors.id('extraCodes.text')} label="Códigos de extras (opcional)" hint="Separe por vírgula. Após a primeira simulação, os extras da tabela aplicada aparecem para seleção." value={extraText} onChange={(e) => setExtraText(e.target.value)} error={errors.error('extraCodes')} />
            )}
          </fieldset>
          <div>
            <Button type="submit" variant="primary" loading={m.isPending}>
              Simular preço
            </Button>
          </div>
          {absent ? (
            <Alert tone="warning" role="alert" title="Sem tabela de preço.">
              Não há tabela publicada e vigente para este serviço, cliente e filial. Publique uma versão em Tarifas.
            </Alert>
          ) : null}
          {m.isError && !absent && errors.general.length === 0 && Object.keys(errors.fields).length === 0 ? <MutationError error={m.error} /> : null}
          {m.data && !m.isError ? <QuoteResult quote={m.data} /> : null}
        </form>
      ) : null}
      {canAdjust ? <ShipmentAdjustment /> : null}
    </div>
  );
}
