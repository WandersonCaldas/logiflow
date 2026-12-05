import { useState } from 'react';
import { useMutation, useQuery } from '@tanstack/react-query';
import { clientsApi, eligibilityApi, servicesApi } from '../api/cadastros';
import type { EligibilityView, Operation, VolumeInput } from '../api/cadastros-types';
import type { Address, Id } from '../api/types';
import { pointerToPath } from '../api/problem';
import { usePermissions } from '../auth/session';
import { useFormErrors } from '../lib/useFormErrors';
import { AddressFieldset, addressLabels, checkAddress, decimalInput, emptyAddr, fromLocalInput, isPositiveDecimal, toAddress, useBranches } from '../pages/admin/cadastros/shared';
import { Button } from './Button';
import { Alert } from './feedback';
import { ErrorSummary, SelectField, TextField } from './form';
import { MutationError } from '../pages/shared/common';

const BASE_LABELS: Record<string, string> = {
  clientId: 'Cliente',
  branchId: 'Filial',
  serviceId: 'Serviço',
  operation: 'Operação',
  expectedVolumes: 'Volumes previstos',
  window: 'Janela',
  'window.startAt': 'Janela: início',
  'window.endAt': 'Janela: fim',
  ...addressLabels('address'),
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

/** Rótulo legível de um ponteiro do resultado de elegibilidade. */
export function eligibilityFieldLabel(pointer: string, volumes = 20): string {
  const path = pointerToPath(pointer);
  return { ...BASE_LABELS, ...volumeLabels(volumes) }[path] ?? (path.startsWith('volumes') ? 'Volumes' : path || 'Pedido');
}

const CODE_TEXT: Record<string, string> = {
  FORA_COBERTURA: 'Endereço fora da área de cobertura.',
  REGRA_VIOLADA: 'O pedido não atende às restrições do serviço.',
};

/** Resultado da consulta: motivo por campo, alternativas e dica de exceção (somente administração). */
export function EligibilityResult({ result, portal }: { result: EligibilityView; portal: 'admin' | 'client' }) {
  const exception = portal === 'admin' && result.fields.some((f) => f.code === 'excecao-disponivel');
  const reasons = result.fields.filter((f) => f.code !== 'excecao-disponivel');
  return (
    <div className="lf-eligibility-result lf-stack-sm" role="status" aria-live="polite">
      {result.eligible ? (
        <Alert tone="success" title="Elegível.">
          O endereço está coberto e o pedido atende às restrições do serviço.
        </Alert>
      ) : (
        <Alert tone="danger" title="Não elegível.">
          <p>{(result.code && CODE_TEXT[result.code]) ?? 'O pedido não pode ser atendido com estes dados.'}</p>
          {reasons.length > 0 ? (
            <ul>
              {reasons.map((f, i) => (
                <li key={i}>
                  <strong>{eligibilityFieldLabel(f.field)}:</strong> {f.message}
                </li>
              ))}
            </ul>
          ) : null}
        </Alert>
      )}
      {exception ? (
        <Alert tone="warning" title="Exceção de cobertura disponível.">
          A política da empresa permite aceitar este pedido como exceção autorizada, com motivo registrado.
        </Alert>
      ) : null}
      {result.alternatives.length > 0 ? (
        <div>
          <p>
            <strong>Serviços alternativos elegíveis:</strong>
          </p>
          <ul>
            {result.alternatives.map((a) => (
              <li key={a.id}>{a.name}</li>
            ))}
          </ul>
        </div>
      ) : !result.eligible ? (
        <p className="lf-hint">Nenhum serviço alternativo atende a este pedido.</p>
      ) : null}
    </div>
  );
}

interface VolumeRow {
  weightKg: string;
  lengthCm: string;
  widthCm: string;
  heightCm: string;
}

const emptyVolume: VolumeRow = { weightKg: '', lengthCm: '', widthCm: '', heightCm: '' };

/**
 * TL-06-03 · Consulta de elegibilidade (cobertura, restrições do serviço e janela) sem mutação. Reutilizável pela
 * administração (com cliente e filial) e pelo portal do cliente; PK-04 incorpora nas telas de coleta e remessa.
 */
export function EligibilityPanel({
  portal,
  initial,
  onResult,
}: {
  portal: 'admin' | 'client';
  initial?: { clientId?: Id; branchId?: Id; serviceId?: Id; address?: Address; operation?: Operation };
  onResult?: (r: EligibilityView) => void;
}) {
  const perms = usePermissions();
  const [clientId, setClientId] = useState(initial?.clientId ?? '');
  const [branchId, setBranchId] = useState(initial?.branchId ?? '');
  const [serviceId, setServiceId] = useState(initial?.serviceId ?? '');
  const [operation, setOperation] = useState<Operation>(initial?.operation ?? 'delivery');
  const [address, setAddress] = useState<Address>(initial?.address ?? emptyAddr);
  const [expected, setExpected] = useState('');
  const [volumes, setVolumes] = useState<VolumeRow[]>([]);
  const [windowStart, setWindowStart] = useState('');
  const [windowEnd, setWindowEnd] = useState('');
  const labels = { ...BASE_LABELS, ...volumeLabels(volumes.length) };
  const errors = useFormErrors(`elegibilidade-${portal}`, Object.keys(labels));
  const branches = useBranches();
  const clients = useQuery({
    queryKey: ['admin', 'clients', 'options'],
    queryFn: ({ signal }) => clientsApi.list({ pageSize: 100, sort: 'code' }, signal),
    select: (p) => p.items,
    enabled: portal === 'admin' && perms.has('clientes.read'),
    staleTime: 60_000,
  });
  const services = useQuery({
    queryKey: [portal, 'services', 'options'],
    queryFn: async ({ signal }) => {
      if (portal === 'client') return (await servicesApi.listClient({ pageSize: 100, sort: 'name' }, signal)).items.map((s) => ({ id: s.id, label: `${s.name}` }));
      const p = await servicesApi.list({ pageSize: 100, sort: 'code', active: true }, signal);
      return p.items.filter((s) => s.status === 'current').map((s) => ({ id: s.id, label: `${s.code} · ${s.name}` }));
    },
    enabled: portal === 'client' ? perms.has('servicos.read-client') || perms.has('servicos.check-client') : perms.has('servicos.read'),
    staleTime: 60_000,
  });
  const m = useMutation({
    mutationFn: () => {
      const common = {
        address: toAddress(address),
        serviceId,
        operation,
        expectedVolumes: expected ? Number(expected) : undefined,
        volumes: volumes.length
          ? volumes.map<VolumeInput>((v, i) => ({ ordinal: i + 1, weightKg: v.weightKg, lengthCm: v.lengthCm, widthCm: v.widthCm, heightCm: v.heightCm }))
          : undefined,
        window: windowStart && windowEnd ? { startAt: fromLocalInput(windowStart), endAt: fromLocalInput(windowEnd) } : undefined,
      };
      return portal === 'admin' ? eligibilityApi.admin({ ...common, clientId, branchId }) : eligibilityApi.client(common);
    },
    onSuccess: (r) => {
      errors.clear();
      onResult?.(r);
    },
    onError: (e) => errors.fromError(e),
  });
  const validate = () => {
    const e = checkAddress(address, 'address');
    if (portal === 'admin' && !clientId) e.clientId = 'Escolha o cliente.';
    if (portal === 'admin' && !branchId) e.branchId = 'Escolha a filial.';
    if (!serviceId) e.serviceId = 'Escolha o serviço.';
    if (expected && (!/^\d+$/.test(expected) || Number(expected) < 1)) e.expectedVolumes = 'Informe um número inteiro maior que zero.';
    volumes.forEach((v, i) => {
      if (!isPositiveDecimal(v.weightKg, 3)) e[`volumes.${i}.weightKg`] = 'Informe o peso em kg.';
      if (!isPositiveDecimal(v.lengthCm, 2)) e[`volumes.${i}.lengthCm`] = 'Informe o comprimento em cm.';
      if (!isPositiveDecimal(v.widthCm, 2)) e[`volumes.${i}.widthCm`] = 'Informe a largura em cm.';
      if (!isPositiveDecimal(v.heightCm, 2)) e[`volumes.${i}.heightCm`] = 'Informe a altura em cm.';
    });
    if ((windowStart && !windowEnd) || (!windowStart && windowEnd)) e.window = 'Informe início e fim da janela, ou deixe ambos vazios.';
    else if (windowStart && windowEnd <= windowStart) e['window.endAt'] = 'O fim deve ser posterior ao início.';
    return e;
  };
  const submit = () => {
    m.reset();
    if (errors.setLocal(validate())) m.mutate();
  };
  const setVol = (i: number, k: keyof VolumeRow, v: string) => setVolumes(volumes.map((x, j) => (j === i ? { ...x, [k]: decimalInput(v) } : x)));
  return (
    <form className="lf-stack" noValidate aria-label="Consulta de elegibilidade" onSubmit={(e) => { e.preventDefault(); submit(); }}>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={labels} />
      <div className="lf-grid-2">
        {portal === 'admin' ? (
          <>
            <SelectField id={errors.id('clientId')} label="Cliente" required value={clientId} onChange={(e) => setClientId(e.target.value)} placeholder="Selecione" options={(clients.data ?? []).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))} error={errors.error('clientId')} />
            <SelectField id={errors.id('branchId')} label="Filial" required value={branchId} onChange={(e) => setBranchId(e.target.value)} placeholder="Selecione" options={(branches.data ?? []).filter((b) => b.active).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} error={errors.error('branchId')} />
          </>
        ) : null}
        <SelectField id={errors.id('serviceId')} label="Serviço" required value={serviceId} onChange={(e) => setServiceId(e.target.value)} placeholder="Selecione" options={(services.data ?? []).map((s) => ({ value: s.id, label: s.label }))} error={errors.error('serviceId')} />
        <SelectField
          id={errors.id('operation')}
          label="Operação"
          required
          value={operation}
          onChange={(e) => setOperation(e.target.value as Operation)}
          options={[
            { value: 'delivery', label: 'Entrega' },
            { value: 'pickup', label: 'Coleta' },
          ]}
          error={errors.error('operation')}
        />
      </div>
      <AddressFieldset prefix="address" legend="Endereço" value={address} onChange={setAddress} errors={errors} />
      <fieldset className="lf-form-section">
        <legend>Carga e janela (opcional)</legend>
        <div className="lf-stack">
          <TextField id={errors.id('expectedVolumes')} label="Volumes previstos" inputMode="numeric" value={expected} onChange={(e) => setExpected(e.target.value.replace(/\D/g, ''))} error={errors.error('expectedVolumes')} />
          {volumes.map((v, i) => (
            <div key={i} className="lf-volume-row" role="group" aria-label={`Volume ${i + 1}`}>
              <TextField id={errors.id(`volumes.${i}.weightKg`)} label="Peso (kg)" inputMode="decimal" value={v.weightKg} onChange={(e) => setVol(i, 'weightKg', e.target.value)} error={errors.error(`volumes.${i}.weightKg`)} />
              <TextField id={errors.id(`volumes.${i}.lengthCm`)} label="Compr. (cm)" inputMode="decimal" value={v.lengthCm} onChange={(e) => setVol(i, 'lengthCm', e.target.value)} error={errors.error(`volumes.${i}.lengthCm`)} />
              <TextField id={errors.id(`volumes.${i}.widthCm`)} label="Largura (cm)" inputMode="decimal" value={v.widthCm} onChange={(e) => setVol(i, 'widthCm', e.target.value)} error={errors.error(`volumes.${i}.widthCm`)} />
              <TextField id={errors.id(`volumes.${i}.heightCm`)} label="Altura (cm)" inputMode="decimal" value={v.heightCm} onChange={(e) => setVol(i, 'heightCm', e.target.value)} error={errors.error(`volumes.${i}.heightCm`)} />
              <Button size="sm" variant="ghost" onClick={() => setVolumes(volumes.filter((_, j) => j !== i))}>
                Remover<span className="lf-visually-hidden"> volume {i + 1}</span>
              </Button>
            </div>
          ))}
          {volumes.length < 20 ? (
            <div>
              <Button size="sm" variant="secondary" onClick={() => setVolumes([...volumes, emptyVolume])}>
                Adicionar volume
              </Button>
            </div>
          ) : null}
          <div className="lf-grid-2" id={errors.id('window')} tabIndex={-1}>
            <TextField id={errors.id('window.startAt')} label="Janela: início" type="datetime-local" value={windowStart} onChange={(e) => setWindowStart(e.target.value)} error={errors.error('window.startAt') ?? errors.error('window')} />
            <TextField id={errors.id('window.endAt')} label="Janela: fim" type="datetime-local" value={windowEnd} onChange={(e) => setWindowEnd(e.target.value)} error={errors.error('window.endAt')} />
          </div>
        </div>
      </fieldset>
      <div>
        <Button type="submit" variant="primary" loading={m.isPending}>
          Consultar elegibilidade
        </Button>
      </div>
      {m.data ? <EligibilityResult result={m.data} portal={portal} /> : null}
      {m.isError && errors.general.length === 0 && Object.keys(errors.fields).length === 0 ? <MutationError error={m.error} /> : null}
    </form>
  );
}
