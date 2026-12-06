import type { ReactNode } from 'react';
import { useQuery } from '@tanstack/react-query';
import { clientsApi, couriersApi, reasonsApi, vehiclesApi } from '../../../api/cadastros';
import { isApiError } from '../../../api/problem';
import type { Id } from '../../../api/types';
import { usePermissions } from '../../../auth/session';
import { Button } from '../../../components/Button';
import { Dialog } from '../../../components/Dialog';
import { Checkbox, TextField, TextareaField } from '../../../components/form';
import type { FieldErrors } from '../cadastros/shared';
import { decimalInput } from '../cadastros/shared';

/** PK-04 · apoio das telas administrativas de operação: opções de cadastro e campos de preço/exceção. */

export function useClientOptions() {
  const perms = usePermissions();
  return useQuery({
    queryKey: ['admin', 'clients', 'options'],
    queryFn: ({ signal }) => clientsApi.list({ pageSize: 100, sort: 'code' }, signal),
    select: (p) => p.items,
    enabled: perms.has('clientes.read'),
    staleTime: 60_000,
  });
}

export function clientLabel(list: { id: Id; code: string; name: string }[] | undefined, id: Id): string {
  const c = list?.find((x) => x.id === id);
  return c ? `${c.code} · ${c.name}` : id.slice(0, 8);
}

export function useFleetOptions(branchId: Id | undefined, enabled: boolean) {
  const perms = usePermissions();
  const couriers = useQuery({
    queryKey: ['admin', 'couriers', 'options', branchId],
    queryFn: ({ signal }) => couriersApi.list({ pageSize: 100, branchId, active: true, sort: 'name' }, signal),
    select: (p) => p.items,
    enabled: enabled && !!branchId && perms.has('frota.read'),
  });
  const vehicles = useQuery({
    queryKey: ['admin', 'vehicles', 'options', branchId],
    queryFn: ({ signal }) => vehiclesApi.list({ pageSize: 100, branchId, active: true, sort: 'code' }, signal),
    select: (p) => p.items,
    enabled: enabled && !!branchId && perms.has('frota.read-vehicles'),
  });
  return { couriers, vehicles };
}

export function usePickupReasons(enabled: boolean) {
  const perms = usePermissions();
  return useQuery({
    queryKey: ['admin', 'reasons', 'pickup'],
    queryFn: ({ signal }) => reasonsApi.list({ pageSize: 100, category: 'pickup', active: true, sort: 'code' }, signal),
    select: (p) => p.items,
    enabled: enabled && perms.has('configuracoes.read-reasons'),
    staleTime: 60_000,
  });
}

/** O servidor sinaliza que a exceção de cobertura é admitida (configuração ligada e só a cobertura falhou). */
export const exceptionAvailable = (e: unknown) => isApiError(e) && e.errors.some((f) => f.code === 'excecao-disponivel');

export interface PriceForm {
  explicitPrice: string;
  reason: string;
  exception: boolean;
  exceptionReason: string;
  exceptionDue: string;
}

export const emptyPrice: PriceForm = { explicitPrice: '', reason: '', exception: false, exceptionReason: '', exceptionDue: '' };

export const priceLabels: Record<string, string> = {
  explicitPrice: 'Preço explícito',
  reason: 'Motivo do preço explícito',
  'exception.reason': 'Motivo da exceção',
  'exception.dueAt': 'Prazo da exceção',
  exception: 'Exceção de cobertura',
};

export function checkPrice(p: PriceForm): Record<string, string> {
  const e: Record<string, string> = {};
  if (p.explicitPrice.trim() && !/^\d{1,7}(\.\d{1,2})?$/.test(p.explicitPrice.trim())) e.explicitPrice = 'Informe o valor com até 2 casas, por exemplo 25.90.';
  if (p.explicitPrice.trim() && !p.reason.trim() && !p.exception) e.reason = 'Informe o motivo do preço explícito.';
  if (p.exception) {
    if (!p.exceptionReason.trim()) e['exception.reason'] = 'Informe o motivo da exceção.';
    if (!p.exceptionDue) e['exception.dueAt'] = 'Informe o prazo combinado.';
    if (!p.explicitPrice.trim()) e.explicitPrice = 'A exceção exige preço explícito.';
  }
  return e;
}

/** Preço explícito (supervisor) e exceção de cobertura, quando admitida pelo servidor. */
export function PriceFields({
  value,
  onChange,
  errors,
  supervisor,
  allowException,
  hint,
}: {
  value: PriceForm;
  onChange: (p: PriceForm) => void;
  errors: FieldErrors;
  supervisor: boolean;
  allowException: boolean;
  hint?: string;
}) {
  if (!supervisor) return null;
  return (
    <fieldset className="lf-fieldset">
      <legend>Preço explícito (supervisor)</legend>
      <div className="lf-stack">
        <div className="lf-grid-2">
          <TextField id={errors.id('explicitPrice')} label="Valor (R$)" inputMode="decimal" hint={hint ?? 'Vazio: aplica a tabela publicada vigente.'} value={value.explicitPrice} onChange={(e) => onChange({ ...value, explicitPrice: decimalInput(e.target.value) })} error={errors.error('explicitPrice')} />
          <TextField id={errors.id('reason')} label="Motivo do preço explícito" maxLength={1000} value={value.reason} onChange={(e) => onChange({ ...value, reason: e.target.value })} error={errors.error('reason')} />
        </div>
        {allowException ? (
          <>
            <Checkbox label="Registrar exceção de cobertura" hint="Endereço fora da área: exige motivo, prazo combinado e preço explícito." checked={value.exception} onChange={(e) => onChange({ ...value, exception: e.target.checked })} />
            {value.exception ? (
              <div className="lf-grid-2">
                <TextareaField id={errors.id('exception.reason')} label="Motivo da exceção" required maxLength={1000} value={value.exceptionReason} onChange={(e) => onChange({ ...value, exceptionReason: e.target.value })} error={errors.error('exception.reason')} />
                <TextField id={errors.id('exception.dueAt')} label="Prazo combinado" type="datetime-local" required value={value.exceptionDue} onChange={(e) => onChange({ ...value, exceptionDue: e.target.value })} error={errors.error('exception.dueAt')} />
              </div>
            ) : null}
          </>
        ) : null}
      </div>
    </fieldset>
  );
}

/** Diálogo de comando com formulário (Enter envia), Cancelar e ação principal. */
export function ActionDialog({
  title,
  description,
  confirm,
  busy,
  danger,
  wide,
  onClose,
  onConfirm,
  children,
}: {
  title: string;
  description?: string;
  confirm: string;
  busy: boolean;
  danger?: boolean;
  wide?: boolean;
  onClose: () => void;
  onConfirm: () => void;
  children: ReactNode;
}) {
  return (
    <Dialog
      open
      onClose={onClose}
      title={title}
      description={description}
      variant={wide ? 'wide' : 'default'}
      busy={busy}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={busy}>
            Cancelar
          </Button>
          <Button variant={danger ? 'danger' : 'primary'} onClick={onConfirm} loading={busy}>
            {confirm}
          </Button>
        </>
      }
    >
      <form className="lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); onConfirm(); }}>
        {children}
        <button type="submit" hidden />
      </form>
    </Dialog>
  );
}

