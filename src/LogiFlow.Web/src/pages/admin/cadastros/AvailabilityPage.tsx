import { useState } from 'react';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { availabilityApi, couriersApi, vehiclesApi } from '../../../api/cadastros';
import type { AvailabilityInput, AvailabilityKind, AvailabilityView, CourierView, VehicleView } from '../../../api/cadastros-types';
import type { BranchView, Id } from '../../../api/types';
import { isApiError, isStale } from '../../../api/problem';
import { usePermissions } from '../../../auth/session';
import { Button } from '../../../components/Button';
import type { Column } from '../../../components/DataTable';
import { DataTable } from '../../../components/DataTable';
import { ConfirmDialog, Dialog } from '../../../components/Dialog';
import { Alert, EmptyState, ErrorState, LoadingState, StatusBadge } from '../../../components/feedback';
import { Checkbox, ErrorSummary, SelectField, TextareaField, TextField } from '../../../components/form';
import { FilterSelect, PageHeader } from '../../../components/Page';
import { useToast } from '../../../components/toast';
import { useListParams } from '../../../lib/listParams';
import { useFormErrors } from '../../../lib/useFormErrors';
import { uuidv4 } from '../../../lib/uuid';
import { MutationError } from '../../shared/common';
import { addDays, branchLabel, branchOptions, formatInZone, isoToLocal, localToIso, todayIn, useBranches, useEditParam, useToggle } from './shared';

const FIELDS = ['courierId', 'vehicleId', 'branchId', 'startAt', 'endAt', 'kind', 'reason'] as const;
const LABELS = { courierId: 'Entregador', vehicleId: 'Veículo', branchId: 'Filial', startAt: 'Início', endAt: 'Fim', kind: 'Tipo', reason: 'Motivo' };
const DEFAULT_TZ = 'America/Sao_Paulo';
const WEEKDAYS = ['Segunda', 'Terça', 'Quarta', 'Quinta', 'Sexta', 'Sábado', 'Domingo'];

export const kindLabel: Record<AvailabilityKind, { label: string; tone: 'success' | 'danger' }> = {
  available: { label: 'Disponível', tone: 'success' },
  blocked: { label: 'Bloqueio', tone: 'danger' },
};

/** Segunda-feira da semana (yyyy-MM-dd) que contém a data informada. */
export function weekStart(date: string): string {
  const [y, m, d] = date.split('-').map(Number);
  const dow = new Date(Date.UTC(y ?? 1970, (m ?? 1) - 1, d ?? 1)).getUTCDay();
  return addDays(date, -((dow + 6) % 7));
}

function formatDay(date: string): string {
  const [, m, d] = date.split('-');
  return `${d}/${m}`;
}

interface FormState {
  resource: 'courier' | 'vehicle';
  courierId: Id;
  vehicleId: Id;
  branchId: Id;
  startDate: string;
  startTime: string;
  endDate: string;
  endTime: string;
  kind: AvailabilityKind;
  reason: string;
  active: boolean;
}

export function validateAvailability(f: FormState): Record<string, string> {
  const e: Record<string, string> = {};
  if (!f.branchId) e.branchId = 'Escolha a filial.';
  if (f.resource === 'courier' && !f.courierId) e.courierId = 'Escolha o entregador.';
  if (f.resource === 'vehicle' && !f.vehicleId) e.vehicleId = 'Escolha o veículo.';
  if (!f.startDate || !f.startTime) e.startAt = 'Informe data e hora de início.';
  if (!f.endDate || !f.endTime) e.endAt = 'Informe data e hora de fim.';
  else if (!e.startAt && `${f.endDate}T${f.endTime}` <= `${f.startDate}T${f.startTime}`) e.endAt = 'O fim deve ser posterior ao início.';
  if (f.kind === 'blocked' && !f.reason.trim()) e.reason = 'Informe o motivo do bloqueio.';
  return e;
}

function AvailabilityForm({
  slot,
  onClose,
  branches,
  couriers,
  vehicles,
  defaults,
}: {
  slot?: AvailabilityView;
  onClose: () => void;
  branches: BranchView[];
  couriers: CourierView[];
  vehicles: VehicleView[];
  defaults: { branchId?: Id; resourceId?: Id; date: string };
}) {
  const isNew = !slot;
  const qc = useQueryClient();
  const toast = useToast();
  const [id] = useState(() => slot?.id ?? uuidv4());
  const [form, setForm] = useState<FormState>(() => {
    if (slot) {
      const tz = branches.find((b) => b.id === slot.branchId)?.timezone ?? DEFAULT_TZ;
      const s = isoToLocal(slot.startAt, tz);
      const en = isoToLocal(slot.endAt, tz);
      return {
        resource: slot.vehicleId ? 'vehicle' : 'courier',
        courierId: slot.courierId ?? '',
        vehicleId: slot.vehicleId ?? '',
        branchId: slot.branchId,
        startDate: s.date,
        startTime: s.time,
        endDate: en.date,
        endTime: en.time,
        kind: slot.kind,
        reason: slot.reason ?? '',
        active: slot.active,
      };
    }
    const isVehicle = vehicles.some((v) => v.id === defaults.resourceId);
    const isCourier = couriers.some((c) => c.id === defaults.resourceId);
    const vehicleBranch = vehicles.find((v) => v.id === defaults.resourceId)?.branchId;
    return {
      resource: isVehicle ? 'vehicle' : 'courier',
      courierId: isCourier ? (defaults.resourceId ?? '') : '',
      vehicleId: isVehicle ? (defaults.resourceId ?? '') : '',
      branchId: vehicleBranch ?? defaults.branchId ?? '',
      startDate: defaults.date,
      startTime: '08:00',
      endDate: defaults.date,
      endTime: '18:00',
      kind: 'available',
      reason: '',
      active: true,
    };
  });
  const errors = useFormErrors('disponibilidade', FIELDS);
  const tz = branches.find((b) => b.id === form.branchId)?.timezone ?? DEFAULT_TZ;
  const m = useMutation({
    mutationFn: () => {
      const body: AvailabilityInput = {
        branchId: form.branchId,
        startAt: localToIso(form.startDate, form.startTime, tz),
        endAt: localToIso(form.endDate, form.endTime, tz),
        kind: form.kind,
        reason: form.reason.trim() || undefined,
        active: form.active,
      };
      if (form.resource === 'courier') body.courierId = form.courierId;
      else body.vehicleId = form.vehicleId;
      return availabilityApi.save(id, slot?.version, body);
    },
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ['admin', 'availability'] });
      toast.success(isNew ? 'Janela registrada.' : 'Janela salva.');
      onClose();
    },
    onError: (e) => (isStale(e) || (isApiError(e) && e.code === 'DEPENDENCIA_ATIVA') ? errors.clear() : errors.fromError(e)),
  });
  const submit = () => {
    if (errors.setLocal(validateAvailability(form))) m.mutate();
  };
  const branchCouriers = couriers.filter((c) => (c.active && (!form.branchId || c.branchIds.includes(form.branchId))) || c.id === form.courierId);
  const branchVehicles = vehicles.filter((v) => (v.active && (!form.branchId || v.branchId === form.branchId)) || v.id === form.vehicleId);
  const conflict = isApiError(m.error) && m.error.code === 'DEPENDENCIA_ATIVA';
  return (
    <Dialog
      open
      onClose={onClose}
      title={isNew ? 'Nova janela' : 'Editar janela'}
      description={`Horários no fuso da filial (${tz}).`}
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={m.isPending}>
            Cancelar
          </Button>
          <Button variant="primary" onClick={submit} loading={m.isPending}>
            {isNew ? 'Registrar janela' : 'Salvar'}
          </Button>
        </>
      }
    >
      <form className="lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); submit(); }}>
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={LABELS} />
        {conflict ? (
          <>
            <MutationError error={m.error} />
            <Alert tone="warning">Replaneje a rota afetada antes de confirmar o bloqueio.</Alert>
          </>
        ) : null}
        <MutationError error={isStale(m.error) ? m.error : null} onReload={() => { m.reset(); void qc.invalidateQueries({ queryKey: ['admin', 'availability'] }); onClose(); }} />
        <SelectField
          id={errors.id('branchId')}
          label="Filial"
          required
          disabled={!isNew}
          value={form.branchId}
          onChange={(e) => setForm({ ...form, branchId: e.target.value })}
          placeholder="Selecione"
          options={branchOptions(branches, slot ? [slot.branchId] : [])}
          error={errors.error('branchId')}
        />
        <fieldset className="lf-fieldset">
          <legend>Recurso</legend>
          <div className="lf-row">
            <label className="lf-check">
              <input type="radio" name="disponibilidade-recurso" checked={form.resource === 'courier'} disabled={!isNew} onChange={() => setForm({ ...form, resource: 'courier' })} />
              <span>Entregador</span>
            </label>
            <label className="lf-check">
              <input type="radio" name="disponibilidade-recurso" checked={form.resource === 'vehicle'} disabled={!isNew} onChange={() => setForm({ ...form, resource: 'vehicle' })} />
              <span>Veículo</span>
            </label>
          </div>
        </fieldset>
        {form.resource === 'courier' ? (
          <SelectField id={errors.id('courierId')} label="Entregador" required disabled={!isNew} value={form.courierId} onChange={(e) => setForm({ ...form, courierId: e.target.value })} placeholder="Selecione" options={branchCouriers.map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))} error={errors.error('courierId')} />
        ) : (
          <SelectField id={errors.id('vehicleId')} label="Veículo" required disabled={!isNew} value={form.vehicleId} onChange={(e) => setForm({ ...form, vehicleId: e.target.value })} placeholder="Selecione" options={branchVehicles.map((v) => ({ value: v.id, label: `${v.code}${v.plate ? ` · ${v.plate}` : ''}` }))} error={errors.error('vehicleId')} />
        )}
        <div className="lf-grid-2">
          <TextField id={errors.id('startAt')} label="Início: data" required type="date" value={form.startDate} onChange={(e) => setForm({ ...form, startDate: e.target.value, endDate: form.endDate < e.target.value ? e.target.value : form.endDate })} error={errors.error('startAt')} />
          <TextField id={`${errors.id('startAt')}-hora`} label="Início: hora" required type="time" value={form.startTime} onChange={(e) => setForm({ ...form, startTime: e.target.value })} />
          <TextField id={errors.id('endAt')} label="Fim: data" required type="date" value={form.endDate} onChange={(e) => setForm({ ...form, endDate: e.target.value })} error={errors.error('endAt')} />
          <TextField id={`${errors.id('endAt')}-hora`} label="Fim: hora" required type="time" value={form.endTime} onChange={(e) => setForm({ ...form, endTime: e.target.value })} />
        </div>
        <SelectField
          id={errors.id('kind')}
          label="Tipo"
          required
          hint="Bloqueio prevalece sobre disponibilidade no mesmo intervalo."
          value={form.kind}
          onChange={(e) => setForm({ ...form, kind: e.target.value as AvailabilityKind })}
          options={[
            { value: 'available', label: 'Disponível' },
            { value: 'blocked', label: 'Bloqueio' },
          ]}
          error={errors.error('kind')}
        />
        <TextareaField id={errors.id('reason')} label="Motivo" required={form.kind === 'blocked'} hint={form.kind === 'blocked' ? undefined : 'Opcional para disponibilidade.'} maxLength={1000} value={form.reason} onChange={(e) => setForm({ ...form, reason: e.target.value })} error={errors.error('reason')} />
        {!isNew ? <Checkbox label="Janela ativa" checked={form.active} onChange={(e) => setForm({ ...form, active: e.target.checked })} /> : null}
        <button type="submit" hidden />
      </form>
    </Dialog>
  );
}

/** TL-05-02 · Disponibilidade e bloqueios (`/admin/cadastros/disponibilidade`). */
export function AvailabilityPage() {
  const perms = usePermissions();
  const canManage = perms.has('frota.manage-availability');
  const list = useListParams(['branchId', 'resourceId', 'semana', 'visao']);
  const [editing, setEditing] = useEditParam();
  const branches = useBranches();
  const branchId = list.filters.branchId;
  const tz = branches.data?.find((b) => b.id === branchId)?.timezone ?? branches.data?.[0]?.timezone ?? DEFAULT_TZ;
  const from = list.filters.semana ?? weekStart(todayIn(tz));
  const to = addDays(from, 7);
  const view = list.filters.visao === 'tabela' ? 'tabela' : 'semana';
  const couriers = useQuery({
    queryKey: ['admin', 'couriers', 'options'],
    queryFn: ({ signal }) => couriersApi.list({ pageSize: 100, sort: 'code' }, signal),
    select: (p) => p.items,
    enabled: perms.has('frota.read'),
    staleTime: 60_000,
  });
  const vehicles = useQuery({
    queryKey: ['admin', 'vehicles', 'options'],
    queryFn: ({ signal }) => vehiclesApi.list({ pageSize: 100, sort: 'code' }, signal),
    select: (p) => p.items,
    enabled: perms.has('frota.read-vehicles'),
    staleTime: 60_000,
  });
  const query = useQuery({
    queryKey: ['admin', 'availability', branchId, list.filters.resourceId, from, list.page, list.pageSize],
    queryFn: ({ signal }) =>
      availabilityApi.list({ branchId, resourceId: list.filters.resourceId, from, to, sort: 'startAt', page: list.page, pageSize: 100 }, signal),
    placeholderData: keepPreviousData,
  });
  const resourceLabel = (a: { courierId?: Id; vehicleId?: Id }) => {
    if (a.courierId) {
      const c = couriers.data?.find((x) => x.id === a.courierId);
      return c ? `${c.code} · ${c.name}` : 'Entregador';
    }
    const v = vehicles.data?.find((x) => x.id === a.vehicleId);
    return v ? `Veículo ${v.code}` : 'Veículo';
  };
  const zoneOf = (a: AvailabilityView) => branches.data?.find((b) => b.id === a.branchId)?.timezone ?? tz;
  const toggle = useToggle<AvailabilityView>(
    (a, reason) =>
      availabilityApi.save(a.id, a.version, {
        branchId: a.branchId,
        courierId: a.courierId,
        vehicleId: a.vehicleId,
        startAt: a.startAt,
        endAt: a.endAt,
        kind: a.kind,
        reason: a.kind === 'blocked' ? a.reason : reason || a.reason,
        active: !a.active,
      }),
    ['admin', 'availability'],
    { on: 'Janela reativada.', off: 'Janela desativada.' },
  );
  const items = query.data?.items ?? [];
  const days = Array.from({ length: 7 }, (_, i) => addDays(from, i));
  const resourceOptions = [
    ...(couriers.data ?? []).map((c) => ({ value: c.id, label: `Entregador ${c.code} · ${c.name}` })),
    ...(vehicles.data ?? []).map((v) => ({ value: v.id, label: `Veículo ${v.code}` })),
  ];
  const actions = (a: AvailabilityView) =>
    canManage ? (
      <span className="lf-row-actions">
        <Button size="sm" variant="ghost" onClick={() => setEditing(a.id)}>
          Editar<span className="lf-visually-hidden"> janela de {resourceLabel(a)} em {formatInZone(a.startAt, zoneOf(a))}</span>
        </Button>
        <Button size="sm" variant="ghost" onClick={() => toggle.setTarget(a)}>
          {a.active ? 'Desativar' : 'Reativar'}
          <span className="lf-visually-hidden"> janela de {resourceLabel(a)} em {formatInZone(a.startAt, zoneOf(a))}</span>
        </Button>
      </span>
    ) : null;
  const columns: Column<AvailabilityView>[] = [
    { key: 'start', header: 'Início', sortKey: 'startAt', render: (a) => formatInZone(a.startAt, zoneOf(a)) },
    { key: 'end', header: 'Fim', render: (a) => formatInZone(a.endAt, zoneOf(a)) },
    { key: 'resource', header: 'Recurso', wrap: true, render: resourceLabel },
    { key: 'branch', header: 'Filial', wrap: true, render: (a) => branchLabel(branches.data, a.branchId) },
    { key: 'kind', header: 'Tipo', render: (a) => <StatusBadge {...kindLabel[a.kind]} /> },
    { key: 'reason', header: 'Motivo', wrap: true, muted: true, render: (a) => a.reason ?? '—' },
    { key: 'status', header: 'Estado', render: (a) => <StatusBadge {...(a.active ? { label: 'Ativa', tone: 'success' as const } : { label: 'Inativa', tone: 'neutral' as const })} /> },
    { key: 'actions', header: 'Ações', hideHeader: true, actions: true, render: actions },
  ];
  const editingSlot = editing && editing !== 'novo' ? items.find((a) => a.id === editing) : undefined;
  const ready = !branches.isPending || !perms.has('organizacao.read-branches');
  return (
    <div className="lf-page lf-cadastros">
      <PageHeader
        title="Disponibilidade"
        crumbs={[{ label: 'Cadastros' }, { label: 'Disponibilidade' }]}
        description="Janelas de disponibilidade e bloqueios de entregadores e veículos, no fuso de cada filial."
        actions={
          canManage ? (
            <Button variant="primary" onClick={() => setEditing('novo')}>
              Nova janela
            </Button>
          ) : null
        }
      />
      <section className="lf-list" aria-label="Agenda">
        <div className="lf-list-toolbar">
          <FilterSelect label="Filial" value={branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={(branches.data ?? []).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} />
          <FilterSelect label="Recurso" value={list.filters.resourceId ?? ''} onChange={(e) => list.update({ resourceId: e.target.value })} placeholder="Todos" options={resourceOptions} />
          <div className="lf-row" role="group" aria-label="Semana">
            <Button size="sm" variant="secondary" onClick={() => list.update({ semana: addDays(from, -7) })}>
              Semana anterior
            </Button>
            <span aria-live="polite">
              {formatDay(from)} a {formatDay(addDays(from, 6))}
            </span>
            <Button size="sm" variant="secondary" onClick={() => list.update({ semana: addDays(from, 7) })}>
              Próxima semana
            </Button>
          </div>
        </div>
        <div className="lf-subtabs" role="tablist" aria-label="Visualização">
          <button type="button" role="tab" aria-selected={view === 'semana'} onClick={() => list.update({ visao: undefined })}>
            Semana
          </button>
          <button type="button" role="tab" aria-selected={view === 'tabela'} onClick={() => list.update({ visao: 'tabela' })}>
            Tabela
          </button>
        </div>
        {query.isPending ? (
          <LoadingState rows={4} />
        ) : query.isError ? (
          <ErrorState error={query.error} onRetry={() => void query.refetch()} />
        ) : items.length === 0 ? (
          <EmptyState title="Nenhuma janela nesta semana." action={canManage ? <Button variant="primary" onClick={() => setEditing('novo')}>Nova janela</Button> : undefined}>
            Recurso ativo sem janela registrada fica indisponível para rotas.
          </EmptyState>
        ) : view === 'semana' ? (
          <div className="lf-week">
            {days.map((d, i) => {
              const daySlots = items.filter((a) => {
                const z = zoneOf(a);
                const s = isoToLocal(a.startAt, z).date;
                const e = isoToLocal(new Date(new Date(a.endAt).getTime() - 1).toISOString(), z).date;
                return s <= d && e >= d;
              });
              return (
                <section key={d} className="lf-week-day" aria-label={`${WEEKDAYS[i]}, ${formatDay(d)}`}>
                  <h3>
                    {WEEKDAYS[i]} <span className="lf-hint">{formatDay(d)}</span>
                  </h3>
                  {daySlots.length === 0 ? (
                    <p className="lf-hint">Sem janelas.</p>
                  ) : (
                    <ul>
                      {daySlots.map((a) => {
                        const z = zoneOf(a);
                        const s = isoToLocal(a.startAt, z);
                        const e = isoToLocal(a.endAt, z);
                        return (
                          <li key={a.id} className={`lf-slot${a.kind === 'blocked' ? ' lf-slot--blocked' : ''}`}>
                            <strong>
                              {s.date === d ? s.time : '00:00'}–{e.date === d ? e.time : '24:00'}
                            </strong>{' '}
                            {kindLabel[a.kind].label}
                            {a.active ? '' : ' (inativa)'}
                            <br />
                            {resourceLabel(a)}
                            {a.reason ? ` · ${a.reason}` : ''}
                          </li>
                        );
                      })}
                    </ul>
                  )}
                </section>
              );
            })}
          </div>
        ) : (
          <DataTable caption="Janelas da semana" columns={columns} rows={items} rowKey={(a) => a.id} flush />
        )}
        {query.data && query.data.total > items.length ? <p className="lf-hint">Exibindo as primeiras {items.length} de {query.data.total} janelas; filtre por filial ou recurso.</p> : null}
      </section>
      {canManage && ready && (editing === 'novo' || editingSlot) ? (
        <AvailabilityForm
          key={editingSlot ? `${editingSlot.id}:${editingSlot.version}` : 'novo'}
          slot={editingSlot}
          onClose={() => setEditing(null)}
          branches={branches.data ?? []}
          couriers={couriers.data ?? []}
          vehicles={vehicles.data ?? []}
          defaults={{ branchId: branchId ?? (branches.data?.length === 1 ? branches.data[0]?.id : undefined), resourceId: list.filters.resourceId, date: from > todayIn(tz) ? from : todayIn(tz) }}
        />
      ) : null}
      <ConfirmDialog
        open={toggle.target !== undefined}
        onCancel={() => {
          toggle.setTarget(undefined);
          toggle.m.reset();
        }}
        onConfirm={(reason) => toggle.target && toggle.m.mutate({ item: toggle.target, reason })}
        title={toggle.target?.active ? 'Desativar janela' : 'Reativar janela'}
        confirmLabel={toggle.target?.active ? 'Desativar janela' : 'Reativar janela'}
        danger={toggle.target?.active}
        busy={toggle.m.isPending}
        error={<MutationError error={toggle.m.error} />}
      >
        {toggle.target ? `${resourceLabel(toggle.target)} · ${formatInZone(toggle.target.startAt, zoneOf(toggle.target))} a ${formatInZone(toggle.target.endAt, zoneOf(toggle.target))}.` : ''}
      </ConfirmDialog>
    </div>
  );
}
