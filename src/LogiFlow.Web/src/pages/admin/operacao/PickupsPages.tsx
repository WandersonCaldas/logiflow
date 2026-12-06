import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { pickupsApi, shipmentsApi, type PickupDetail, type PickupView, type ShipmentDetail } from '../../../api/operacao';
import { isStale } from '../../../api/problem';
import type { Id } from '../../../api/types';
import { usePermissions } from '../../../auth/session';
import { Button } from '../../../components/Button';
import type { Column } from '../../../components/DataTable';
import { ConfirmDialog, Dialog } from '../../../components/Dialog';
import { Alert, ErrorState, LoadingState, StatusBadge } from '../../../components/feedback';
import { Checkbox, ErrorSummary, SelectField, TextField, TextareaField } from '../../../components/form';
import { FilterSearch, FilterSelect, ListBody, PageHeader } from '../../../components/Page';
import { Icon } from '../../../components/Icon';
import { useToast } from '../../../components/toast';
import { formatDateTime } from '../../../lib/format';
import { useDebouncedSearch, useListParams } from '../../../lib/listParams';
import { useFormErrors } from '../../../lib/useFormErrors';
import { MutationError } from '../../shared/common';
import { branchLabel, formatAddress, fromLocalInput, toLocalInput, useBranches, vehicleKinds } from '../cadastros/shared';
import {
  checkContact,
  checkWindow,
  contactLabels,
  ContactFieldset,
  defaultWindow,
  emptyContact,
  formatWindow,
  pickupStatus,
  pickupStatusOptions,
  serviceLabel,
  shortId,
  Timeline,
  toContact,
  toWindow,
  useIdempotencyKey,
  useServiceOptions,
  windowFromView,
  WindowFields,
  type ContactForm,
  type WindowForm,
} from '../../operacao/shared';
import { ActionDialog, checkPrice, clientLabel, emptyPrice, exceptionAvailable, PriceFields, priceLabels, useClientOptions, useFleetOptions, usePickupReasons, type PriceForm } from './common';

const LIST_KEY = ['admin', 'pickups'] as const;

// ------------------------------------------------------------------------------------------------ nova coleta

const PICKUP_LABELS: Record<string, string> = {
  ref: 'Referência',
  clientId: 'Cliente',
  branchId: 'Filial',
  serviceId: 'Serviço',
  expectedVolumes: 'Volumes previstos',
  notes: 'Observações',
  'window.startAt': 'Janela: início',
  'window.endAt': 'Janela: fim',
  ...contactLabels('origin', 'Origem'),
};

/** EP-09-03 · solicitação administrativa de coleta (cliente, filial, origem, janela e volumes previstos). */
function PickupCreateDialog({ onClose }: { onClose: () => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  const navigate = useNavigate();
  const errors = useFormErrors('coleta', Object.keys(PICKUP_LABELS));
  const [key, renewKey] = useIdempotencyKey();
  const clients = useClientOptions();
  const branches = useBranches();
  const services = useServiceOptions('admin');
  const [ref, setRef] = useState('');
  const [clientId, setClientId] = useState('');
  const [branchId, setBranchId] = useState('');
  const [serviceId, setServiceId] = useState('');
  const [expected, setExpected] = useState('1');
  const [notes, setNotes] = useState('');
  const [origin, setOrigin] = useState<ContactForm>(emptyContact);
  const [win, setWin] = useState<WindowForm>(() => defaultWindow());
  const client = clients.data?.find((c) => c.id === clientId);
  const m = useMutation({
    mutationFn: () =>
      pickupsApi.create(
        { ref: ref.trim(), clientId, branchId, serviceId, expectedVolumes: Number(expected), notes: notes.trim() || undefined, origin: toContact(origin), window: toWindow(win) },
        key,
      ),
    onSuccess: (p) => {
      renewKey();
      void qc.invalidateQueries({ queryKey: LIST_KEY });
      toast.success(`Coleta ${p.ref} solicitada.`);
      onClose();
      void navigate(`/admin/operacao/coletas/${p.id}`);
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = { ...checkContact(origin, 'origin'), ...checkWindow(win, 'window', { future: true }) };
    if (!ref.trim()) e.ref = 'Informe a referência do pedido de coleta.';
    if (!clientId) e.clientId = 'Escolha o cliente.';
    if (!branchId) e.branchId = 'Escolha a filial.';
    if (!serviceId) e.serviceId = 'Escolha o serviço.';
    const n = Number(expected);
    if (!Number.isInteger(n) || n < 1 || n > 1000) e.expectedVolumes = 'Informe de 1 a 1.000 volumes.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <Dialog
      open
      onClose={onClose}
      variant="wide"
      title="Nova coleta"
      description="A coleta fica solicitada até ser aceita e agendada pela operação."
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={m.isPending}>
            Cancelar
          </Button>
          <Button variant="primary" onClick={submit} loading={m.isPending}>
            Solicitar coleta
          </Button>
        </>
      }
    >
      <form className="lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); submit(); }}>
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={PICKUP_LABELS} />
        <div className="lf-grid-2">
          <SelectField
            id={errors.id('clientId')}
            label="Cliente"
            required
            value={clientId}
            onChange={(e) => {
              setClientId(e.target.value);
              const c = clients.data?.find((x) => x.id === e.target.value);
              if (c?.defaultBranchId) setBranchId(c.defaultBranchId);
            }}
            placeholder={clients.isPending ? 'Carregando…' : 'Selecione'}
            options={(clients.data ?? []).filter((c) => c.active).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))}
            error={errors.error('clientId')}
          />
          <SelectField
            id={errors.id('branchId')}
            label="Filial"
            required
            value={branchId}
            onChange={(e) => setBranchId(e.target.value)}
            placeholder="Selecione"
            options={(branches.data ?? []).filter((b) => b.active && (!client || client.branchIds.includes(b.id))).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))}
            error={errors.error('branchId')}
          />
          <TextField id={errors.id('ref')} label="Referência" required maxLength={100} hint="Única por cliente." value={ref} onChange={(e) => setRef(e.target.value)} error={errors.error('ref')} />
          <SelectField id={errors.id('serviceId')} label="Serviço" required value={serviceId} onChange={(e) => setServiceId(e.target.value)} placeholder="Selecione" options={(services.data ?? []).map((s) => ({ value: s.id, label: `${s.code} · ${s.name}` }))} error={errors.error('serviceId')} />
          <TextField id={errors.id('expectedVolumes')} label="Volumes previstos" required inputMode="numeric" value={expected} onChange={(e) => setExpected(e.target.value.replace(/\D/g, '').slice(0, 4))} error={errors.error('expectedVolumes')} />
        </div>
        <ContactFieldset value={origin} onChange={setOrigin} errors={errors} prefix="origin" legend="Origem" />
        <WindowFields value={win} onChange={setWin} errors={errors} prefix="window" legend="Janela de coleta" />
        <TextareaField id={errors.id('notes')} label="Observações" maxLength={1000} value={notes} onChange={(e) => setNotes(e.target.value)} error={errors.error('notes')} />
        <button type="submit" hidden />
      </form>
    </Dialog>
  );
}

// ------------------------------------------------------------------------------------------------ lista

/** TL-09-01 · Coletas (`/admin/operacao/coletas`). */
export function PickupsPage() {
  const perms = usePermissions();
  const list = useListParams(['status', 'branchId', 'clientId'], { sort: '-createdAt' });
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const [creating, setCreating] = useState(false);
  const branches = useBranches();
  const clients = useClientOptions();
  const query = useQuery({
    queryKey: [...LIST_KEY, list.page, list.pageSize, list.sort, list.q, list.filters],
    queryFn: ({ signal }) =>
      pickupsApi.list(
        { page: list.page, pageSize: list.pageSize, sort: list.sort, q: list.q, status: list.filters.status, branchId: list.filters.branchId, clientId: list.filters.clientId },
        signal,
      ),
    placeholderData: keepPreviousData,
  });
  const columns: Column<PickupView>[] = [
    { key: 'ref', header: 'Referência', sortKey: 'ref', wrap: true, render: (p) => <Link to={`/admin/operacao/coletas/${p.id}`}>{p.ref}</Link> },
    { key: 'client', header: 'Cliente', wrap: true, render: (p) => clientLabel(clients.data, p.clientId) },
    { key: 'branch', header: 'Filial', render: (p) => branchLabel(branches.data, p.branchId) },
    { key: 'city', header: 'Origem', wrap: true, render: (p) => p.originCity },
    { key: 'window', header: 'Janela', sortKey: 'windowStart', wrap: true, muted: true, render: (p) => formatWindow(p.window) },
    { key: 'expected', header: 'Volumes', align: 'right', render: (p) => p.expectedVolumes },
    { key: 'status', header: 'Situação', sortKey: 'status', render: (p) => <StatusBadge {...pickupStatus[p.status]} /> },
  ];
  const canCreate = perms.has('coletas.create');
  const newButton = canCreate ? (
    <Button variant="primary" onClick={() => setCreating(true)}>
      <Icon name="plus" />
      Nova coleta
    </Button>
  ) : null;
  return (
    <div className="lf-page">
      <PageHeader title="Coletas" crumbs={[{ label: 'Operação' }, { label: 'Coletas' }]} count={query.data?.total} description="Solicitações, agendamento, atribuição e recolhimento com posse por volume." actions={newButton} />
      <ListBody
        query={query}
        search={<FilterSearch placeholder="Referência" value={search} onChange={setSearch} />}
        filters={
          <>
            <FilterSelect label="Situação" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={pickupStatusOptions} />
            <FilterSelect label="Filial" value={list.filters.branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={(branches.data ?? []).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} />
            <FilterSelect label="Cliente" value={list.filters.clientId ?? ''} onChange={(e) => list.update({ clientId: e.target.value })} placeholder="Todos" options={(clients.data ?? []).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Coletas', columns, rowKey: (p) => p.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhuma coleta registrada."
        emptyText="Solicitações do portal do cliente e da operação aparecem aqui."
        emptyAction={newButton}
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      {creating ? <PickupCreateDialog onClose={() => setCreating(false)} /> : null}
    </div>
  );
}

// ------------------------------------------------------------------------------------------------ ações

type Action = 'accept' | 'reschedule' | 'assign' | 'collect' | 'fail' | 'cancel';

function useCommand<T>(pickup: PickupDetail, run: (p: PickupDetail) => Promise<T>, success: string, onDone: () => void, onError?: (e: unknown) => void) {
  const qc = useQueryClient();
  const toast = useToast();
  return useMutation({
    mutationFn: () => run(pickup),
    onSuccess: () => {
      toast.success(success);
      void qc.invalidateQueries({ queryKey: LIST_KEY });
      onDone();
    },
    onError,
  });
}

function StaleAware({ error, onReload }: { error: unknown; onReload: () => void }) {
  return <MutationError error={isStale(error) ? error : null} onReload={onReload} />;
}

const ACCEPT_LABELS = { 'window.startAt': 'Janela: início', 'window.endAt': 'Janela: fim', ...priceLabels };

/** EP-09-04 · aceitar e agendar (elegibilidade, preço da coleta e relógio de SLA). */
function AcceptDialog({ pickup, onClose, onReload }: { pickup: PickupDetail; onClose: () => void; onReload: () => void }) {
  const perms = usePermissions();
  const errors = useFormErrors('aceite-coleta', Object.keys(ACCEPT_LABELS));
  const [win, setWin] = useState<WindowForm>(() => windowFromView(pickup.window));
  const [price, setPrice] = useState<PriceForm>(emptyPrice);
  const [allowException, setAllowException] = useState(false);
  const m = useCommand(
    pickup,
    (p) =>
      pickupsApi.accept(p.id, p.version, {
        window: toWindow(win),
        explicitPrice: price.explicitPrice.trim() || undefined,
        reason: price.reason.trim() || undefined,
        exception: price.exception ? { reason: price.exceptionReason.trim(), dueAt: fromLocalInput(price.exceptionDue) } : undefined,
      }),
    'Coleta aceita e agendada.',
    onClose,
    (e) => {
      if (exceptionAvailable(e)) setAllowException(true);
      if (!isStale(e)) errors.fromError(e);
    },
  );
  const submit = () => {
    const e = { ...checkWindow(win, 'window', { future: true }), ...checkPrice(price) };
    if (win.start && new Date(fromLocalInput(win.start)) <= new Date()) e['window.startAt'] = 'O início do agendamento precisa estar no futuro.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Aceitar e agendar coleta" description={`${pickup.ref} · ${pickup.originCity}`} confirm="Aceitar e agendar" busy={m.isPending} onClose={onClose} onConfirm={submit}>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={ACCEPT_LABELS} />
      <StaleAware error={m.error} onReload={onReload} />
      <WindowFields value={win} onChange={setWin} errors={errors} prefix="window" legend="Janela agendada" hint="Precisa caber no calendário da filial e começar no futuro." />
      <PriceFields value={price} onChange={setPrice} errors={errors} supervisor={perms.has('coletas.schedule') && perms.has('tarifas.adjust')} allowException={allowException} hint="Vazio: extra COLETA da tabela vigente, quando houver; senão, incluída no frete." />
      {allowException ? null : <p className="lf-hint">A cobertura do endereço é verificada no aceite. Fora da área, a coleta é recusada, salvo exceção autorizada.</p>}
    </ActionDialog>
  );
}

function RescheduleDialog({ pickup, onClose, onReload }: { pickup: PickupDetail; onClose: () => void; onReload: () => void }) {
  const labels = { 'window.startAt': 'Janela: início', 'window.endAt': 'Janela: fim', reason: 'Motivo' };
  const errors = useFormErrors('reagendar-coleta', Object.keys(labels));
  const [win, setWin] = useState<WindowForm>(() => windowFromView(pickup.window));
  const [reason, setReason] = useState('');
  const m = useCommand(pickup, (p) => pickupsApi.reschedule(p.id, p.version, { window: toWindow(win), reason: reason.trim() }), 'Coleta reagendada.', onClose, (e) => !isStale(e) && errors.fromError(e));
  const submit = () => {
    const e = checkWindow(win, 'window', { future: true });
    if (!reason.trim()) e.reason = 'Informe o motivo do reagendamento.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Reagendar coleta" description={`${pickup.ref} · janela atual ${formatWindow(pickup.window)}`} confirm="Reagendar" busy={m.isPending} onClose={onClose} onConfirm={submit}>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={labels} />
      <StaleAware error={m.error} onReload={onReload} />
      {pickup.status === 'assigned' ? <Alert tone="warning">A atribuição atual será desfeita e a reserva do entregador e do veículo, liberada.</Alert> : null}
      <WindowFields value={win} onChange={setWin} errors={errors} prefix="window" legend="Nova janela" />
      <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
    </ActionDialog>
  );
}

function AssignDialog({ pickup, onClose, onReload }: { pickup: PickupDetail; onClose: () => void; onReload: () => void }) {
  const labels = { courierId: 'Entregador', vehicleId: 'Veículo', 'window.startAt': 'Janela: início', 'window.endAt': 'Janela: fim' };
  const errors = useFormErrors('atribuir-coleta', Object.keys(labels));
  const { couriers, vehicles } = useFleetOptions(pickup.branchId, true);
  const [courierId, setCourierId] = useState(pickup.courierId ?? '');
  const [vehicleId, setVehicleId] = useState(pickup.vehicleId ?? '');
  const [win, setWin] = useState<WindowForm>(() => windowFromView(pickup.window));
  const m = useCommand(pickup, (p) => pickupsApi.assign(p.id, p.version, { courierId, vehicleId, window: toWindow(win) }), 'Coleta atribuída; entregador e veículo reservados.', onClose, (e) => !isStale(e) && errors.fromError(e));
  const submit = () => {
    const e = checkWindow(win, 'window');
    if (!courierId) e.courierId = 'Escolha o entregador.';
    if (!vehicleId) e.vehicleId = 'Escolha o veículo.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Atribuir coleta" description={`${pickup.ref} · ${formatWindow(pickup.window)}`} confirm="Atribuir e reservar" busy={m.isPending} onClose={onClose} onConfirm={submit}>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={labels} />
      <StaleAware error={m.error} onReload={onReload} />
      <div className="lf-grid-2">
        <SelectField id={errors.id('courierId')} label="Entregador" required value={courierId} onChange={(e) => setCourierId(e.target.value)} placeholder={couriers.isPending ? 'Carregando…' : 'Selecione'} options={(couriers.data ?? []).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))} hint="Ativos e habilitados na filial." error={errors.error('courierId')} />
        <SelectField id={errors.id('vehicleId')} label="Veículo" required value={vehicleId} onChange={(e) => setVehicleId(e.target.value)} placeholder={vehicles.isPending ? 'Carregando…' : 'Selecione'} options={(vehicles.data ?? []).map((v) => ({ value: v.id, label: `${v.code} · ${vehicleKinds[v.kind] ?? v.kind}${v.plate ? ` · ${v.plate}` : ''} · ${v.packages} vol.` }))} error={errors.error('vehicleId')} />
      </div>
      <WindowFields value={win} onChange={setWin} errors={errors} prefix="window" legend="Período reservado" hint="Disponibilidade e conflitos são conferidos no servidor." />
    </ActionDialog>
  );
}

/** EP-09-08 · recolhimento: encomendas aceitas do mesmo cliente/filial e volumes etiquetados identificados. */
function CollectDialog({ pickup, onClose, onReload }: { pickup: PickupDetail; onClose: () => void; onReload: () => void }) {
  const labels = { shipmentIds: 'Encomendas', volumeIds: 'Volumes', occurredAt: 'Momento do recolhimento', discrepancyReason: 'Motivo da divergência' };
  const errors = useFormErrors('recolher-coleta', Object.keys(labels));
  const [key, renewKey] = useIdempotencyKey();
  const [selected, setSelected] = useState<Id[]>([]);
  const [volumes, setVolumes] = useState<Id[]>([]);
  const [occurred, setOccurred] = useState(() => toLocalInput(new Date().toISOString()));
  const [discrepancy, setDiscrepancy] = useState('');
  const candidates = useQuery({
    queryKey: ['admin', 'shipments', 'collect-candidates', pickup.id],
    queryFn: ({ signal }) => shipmentsApi.list({ clientId: pickup.clientId, branchId: pickup.branchId, status: 'accepted', pageSize: 100, sort: '-createdAt' }, signal),
    select: (p) => p.items,
  });
  const details = useQuery({
    queryKey: ['admin', 'shipments', 'collect-details', selected],
    queryFn: ({ signal }) => Promise.all(selected.map((id) => shipmentsApi.get(id, signal))),
    enabled: selected.length > 0,
  });
  const m = useCommand(
    pickup,
    (p) => pickupsApi.collect(p.id, p.version, { shipmentIds: selected, volumeIds: volumes, occurredAt: fromLocalInput(occurred), discrepancyReason: discrepancy.trim() || undefined }, key),
    'Recolhimento registrado; posse transferida ao entregador.',
    () => {
      renewKey();
      onClose();
    },
    (e) => !isStale(e) && errors.fromError(e),
  );
  const toggleShipment = (s: Id, on: boolean) => {
    setSelected(on ? [...selected, s] : selected.filter((x) => x !== s));
    if (!on) {
      const d = details.data?.find((x) => x.id === s);
      if (d) setVolumes(volumes.filter((v) => !d.volumes.some((dv) => dv.id === v)));
    }
  };
  const selectAll = (d: ShipmentDetail) => setVolumes([...new Set([...volumes, ...d.volumes.map((v) => v.id)])]);
  const differs = volumes.length > 0 && volumes.length !== pickup.expectedVolumes;
  const submit = () => {
    const e: Record<string, string> = {};
    if (selected.length === 0) e.shipmentIds = 'Escolha ao menos uma encomenda aceita.';
    if (volumes.length === 0) e.volumeIds = 'Identifique os volumes recolhidos.';
    if (!fromLocalInput(occurred)) e.occurredAt = 'Informe o momento do recolhimento.';
    else if (new Date(fromLocalInput(occurred)) > new Date(Date.now() + 5 * 60_000)) e.occurredAt = 'O momento não pode estar no futuro.';
    if (differs && !discrepancy.trim()) e.discrepancyReason = 'A quantidade difere da prevista: informe o motivo.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Registrar recolhimento" description={`${pickup.ref} · ${pickup.expectedVolumes} volume(s) previsto(s)`} confirm="Registrar recolhimento" busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={labels} />
      <StaleAware error={m.error} onReload={onReload} />
      <fieldset className="lf-fieldset" id={errors.id('shipmentIds')} tabIndex={-1}>
        <legend>Encomendas aceitas do cliente nesta filial</legend>
        {candidates.isPending ? (
          <LoadingState rows={2} />
        ) : candidates.isError ? (
          <ErrorState error={candidates.error} onRetry={() => void candidates.refetch()} />
        ) : candidates.data.length === 0 ? (
          <p className="lf-hint">Nenhuma encomenda aceita disponível. Aceite as encomendas e emita as etiquetas antes do recolhimento.</p>
        ) : (
          <div className="lf-check-grid">
            {candidates.data.map((s) => (
              <div key={s.id} className="lf-check-card">
                <Checkbox label={`${s.ref} · ${s.counts.expected} vol.`} hint={`${s.trackingCode} · ${s.destinationCity}`} checked={selected.includes(s.id)} onChange={(e) => toggleShipment(s.id, e.target.checked)} />
              </div>
            ))}
          </div>
        )}
      </fieldset>
      {selected.length > 0 ? (
        <fieldset className="lf-fieldset" id={errors.id('volumeIds')} tabIndex={-1}>
          <legend>
            Volumes recolhidos ({volumes.length} de {pickup.expectedVolumes} previstos)
          </legend>
          {details.isPending ? (
            <LoadingState rows={2} />
          ) : details.isError ? (
            <ErrorState error={details.error} onRetry={() => void details.refetch()} />
          ) : (
            <div className="lf-stack">
              {details.data.map((d) => (
                <div key={d.id} className="lf-stack-sm">
                  <div className="lf-row-between">
                    <strong>{d.ref}</strong>
                    <Button size="sm" variant="ghost" onClick={() => selectAll(d)}>
                      Marcar todos<span className="lf-visually-hidden"> os volumes de {d.ref}</span>
                    </Button>
                  </div>
                  <div className="lf-check-grid">
                    {d.volumes.map((v) => (
                      <div key={v.id} className="lf-check-card">
                        <Checkbox
                          label={`Volume ${v.ordinal}`}
                          hint={v.code}
                          checked={volumes.includes(v.id)}
                          onChange={(e) => setVolumes(e.target.checked ? [...volumes, v.id] : volumes.filter((x) => x !== v.id))}
                        />
                      </div>
                    ))}
                  </div>
                </div>
              ))}
            </div>
          )}
        </fieldset>
      ) : null}
      <div className="lf-grid-2">
        <TextField id={errors.id('occurredAt')} label="Momento do recolhimento" required type="datetime-local" value={occurred} onChange={(e) => setOccurred(e.target.value)} hint="Registro retroativo limitado pela configuração da operação." error={errors.error('occurredAt')} />
        {differs ? <TextareaField id={errors.id('discrepancyReason')} label="Motivo da divergência" required maxLength={1000} value={discrepancy} onChange={(e) => setDiscrepancy(e.target.value)} error={errors.error('discrepancyReason')} /> : null}
      </div>
      <p className="lf-hint">Cada volume precisa de etiqueta vigente. A posse passa ao entregador atribuído e o prazo da coleta é encerrado.</p>
    </ActionDialog>
  );
}

function FailDialog({ pickup, onClose, onReload }: { pickup: PickupDetail; onClose: () => void; onReload: () => void }) {
  const labels = { reasonCode: 'Motivo', occurredAt: 'Momento', notes: 'Observações' };
  const errors = useFormErrors('insucesso-coleta', Object.keys(labels));
  const reasons = usePickupReasons(true);
  const [code, setCode] = useState('');
  const [occurred, setOccurred] = useState(() => toLocalInput(new Date().toISOString()));
  const [notes, setNotes] = useState('');
  const m = useCommand(pickup, (p) => pickupsApi.fail(p.id, p.version, { reasonCode: code.trim().toUpperCase(), occurredAt: fromLocalInput(occurred), notes: notes.trim() || undefined }), 'Insucesso registrado. Reagende a coleta.', onClose, (e) => !isStale(e) && errors.fromError(e));
  const submit = () => {
    const e: Record<string, string> = {};
    if (!code.trim()) e.reasonCode = 'Escolha o motivo do insucesso.';
    if (!fromLocalInput(occurred)) e.occurredAt = 'Informe o momento.';
    if (errors.setLocal(e)) m.mutate();
  };
  const usable = reasons.data && reasons.data.length > 0;
  return (
    <ActionDialog title="Registrar insucesso" description={pickup.ref} confirm="Registrar insucesso" danger busy={m.isPending} onClose={onClose} onConfirm={submit}>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={labels} />
      <StaleAware error={m.error} onReload={onReload} />
      <div className="lf-grid-2">
        {usable ? (
          <SelectField id={errors.id('reasonCode')} label="Motivo" required value={code} onChange={(e) => setCode(e.target.value)} placeholder="Selecione" options={reasons.data.map((r) => ({ value: r.code, label: `${r.code} · ${r.label}` }))} error={errors.error('reasonCode')} />
        ) : (
          <TextField id={errors.id('reasonCode')} label="Código do motivo" required maxLength={40} className="lf-input--mono" hint="Motivo ativo da categoria Coleta (Configurações › Motivos)." value={code} onChange={(e) => setCode(e.target.value)} error={errors.error('reasonCode')} />
        )}
        <TextField id={errors.id('occurredAt')} label="Momento" required type="datetime-local" value={occurred} onChange={(e) => setOccurred(e.target.value)} error={errors.error('occurredAt')} />
      </div>
      <TextareaField id={errors.id('notes')} label="Observações" maxLength={1000} value={notes} onChange={(e) => setNotes(e.target.value)} error={errors.error('notes')} />
      <p className="lf-hint">O prazo da coleta continua correndo até o novo agendamento.</p>
    </ActionDialog>
  );
}


// ------------------------------------------------------------------------------------------------ ficha

/** TL-09-02 · Ficha da coleta (`/admin/operacao/coletas/:id`): resumo, linha do tempo e ações permitidas pelo estado. */
export function PickupDetailPage() {
  const { id = '' } = useParams();
  const perms = usePermissions();
  const qc = useQueryClient();
  const toast = useToast();
  const [action, setAction] = useState<Action>();
  const branches = useBranches();
  const clients = useClientOptions();
  const services = useServiceOptions('admin');
  const query = useQuery({ queryKey: [...LIST_KEY, 'detail', id], queryFn: ({ signal }) => pickupsApi.get(id, signal) });
  const { couriers, vehicles } = useFleetOptions(query.data?.branchId, !!query.data?.courierId);
  const reload = () => {
    setAction(undefined);
    void qc.invalidateQueries({ queryKey: [...LIST_KEY, 'detail', id] });
  };
  const cancel = useMutation({
    mutationFn: ({ p, reason }: { p: PickupDetail; reason: string }) => pickupsApi.cancel(p.id, p.version, reason),
    onSuccess: () => {
      toast.success('Coleta cancelada.');
      void qc.invalidateQueries({ queryKey: LIST_KEY });
      setAction(undefined);
    },
  });
  if (query.isPending) return <LoadingState rows={8} />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  const p = query.data;
  const can = {
    accept: perms.has('coletas.schedule') && p.status === 'requested',
    reschedule: perms.has('coletas.schedule') && ['scheduled', 'assigned', 'failed'].includes(p.status),
    assign: perms.has('coletas.execute') && ['scheduled', 'assigned'].includes(p.status),
    collect: perms.has('coletas.execute') && p.status === 'assigned',
    fail: perms.has('coletas.execute') && ['scheduled', 'assigned'].includes(p.status),
    cancel: perms.has('coletas.cancel') && ['requested', 'scheduled', 'assigned', 'failed'].includes(p.status),
  };
  const anyAction = Object.values(can).some(Boolean);
  const courier = couriers.data?.find((c) => c.id === p.courierId);
  const vehicle = vehicles.data?.find((v) => v.id === p.vehicleId);
  return (
    <div className="lf-page">
      <PageHeader
        title={`Coleta ${p.ref}`}
        crumbs={[{ label: 'Operação' }, { label: 'Coletas', to: '/admin/operacao/coletas' }, { label: p.ref }]}
        description={
          <span className="lf-row">
            <StatusBadge {...pickupStatus[p.status]} />
            <span>
              {clientLabel(clients.data, p.clientId)} · {branchLabel(branches.data, p.branchId)}
            </span>
          </span>
        }
      />
      <div className="lf-detail">
        <div className="lf-detail-main">
          <section className="lf-panel" aria-labelledby="coleta-resumo">
            <div className="lf-panel-header">
              <h2 id="coleta-resumo">Resumo</h2>
            </div>
            <div className="lf-panel-body">
              <dl className="lf-dl lf-dl--grid">
                <div>
                  <dt>Serviço</dt>
                  <dd>{serviceLabel(services.data, p.serviceId)}</dd>
                </div>
                <div>
                  <dt>Janela</dt>
                  <dd>{formatWindow(p.window)}</dd>
                </div>
                <div>
                  <dt>Volumes previstos</dt>
                  <dd>{p.expectedVolumes}</dd>
                </div>
                <div>
                  <dt>Volumes recolhidos</dt>
                  <dd>{p.collectedVolumes ?? '—'}</dd>
                </div>
                <div>
                  <dt>Entregador</dt>
                  <dd>{p.courierId ? (courier ? `${courier.code} · ${courier.name}` : shortId(p.courierId)) : 'Não atribuído'}</dd>
                </div>
                <div>
                  <dt>Veículo</dt>
                  <dd>{p.vehicleId ? (vehicle ? `${vehicle.code}${vehicle.plate ? ` · ${vehicle.plate}` : ''}` : shortId(p.vehicleId)) : '—'}</dd>
                </div>
                <div>
                  <dt>Recolhida em</dt>
                  <dd>{formatDateTime(p.collectedAt)}</dd>
                </div>
                <div>
                  <dt>Atualizada em</dt>
                  <dd>{formatDateTime(p.updatedAt)}</dd>
                </div>
              </dl>
              {p.exception ? (
                <Alert tone="warning" title="Exceção de cobertura">
                  {p.exception.reason} · prazo {formatDateTime(p.exception.dueAt)}
                </Alert>
              ) : null}
              {p.discrepancyReason ? <Alert tone="warning" title="Divergência de volumes">{p.discrepancyReason}</Alert> : null}
              {p.failureReasonCode ? <Alert tone="danger" title="Último insucesso">Motivo {p.failureReasonCode}</Alert> : null}
            </div>
          </section>
          <section className="lf-panel" aria-labelledby="coleta-origem">
            <div className="lf-panel-header">
              <h2 id="coleta-origem">Origem</h2>
            </div>
            <div className="lf-panel-body lf-stack-sm">
              <p>
                <strong>{p.origin.name}</strong>
                {p.origin.phone ? ` · ${p.origin.phone}` : ''}
                {p.origin.email ? ` · ${p.origin.email}` : ''}
              </p>
              <p>{formatAddress(p.origin.address)}</p>
              {p.notes ? <p className="lf-muted">Observações: {p.notes}</p> : null}
            </div>
          </section>
          {p.shipmentIds.length > 0 ? (
            <section className="lf-panel" aria-labelledby="coleta-encomendas">
              <div className="lf-panel-header">
                <h2 id="coleta-encomendas">Encomendas recolhidas</h2>
              </div>
              <ul className="lf-panel-body">
                {p.shipmentIds.map((s) => (
                  <li key={s}>
                    <Link to={`/admin/operacao/encomendas/${s}`}>Encomenda {shortId(s)}</Link>
                  </li>
                ))}
              </ul>
            </section>
          ) : null}
          <section className="lf-panel" aria-labelledby="coleta-historico">
            <div className="lf-panel-header">
              <h2 id="coleta-historico">Linha do tempo</h2>
            </div>
            <div className="lf-panel-body">
              <Timeline events={p.timeline} />
            </div>
          </section>
        </div>
        <aside className="lf-detail-side" aria-label="Ações da coleta">
          {anyAction ? (
            <section className="lf-panel lf-actions-panel" aria-labelledby="coleta-acoes">
              <div className="lf-panel-header">
                <h2 id="coleta-acoes">Ações</h2>
              </div>
              <div className="lf-panel-body">
                {can.accept ? (
                  <Button variant="primary" onClick={() => setAction('accept')}>
                    Aceitar e agendar
                  </Button>
                ) : null}
                {can.assign ? (
                  <Button variant={p.status === 'scheduled' ? 'primary' : 'secondary'} onClick={() => setAction('assign')}>
                    {p.status === 'assigned' ? 'Reatribuir' : 'Atribuir entregador e veículo'}
                  </Button>
                ) : null}
                {can.collect ? (
                  <Button variant="primary" onClick={() => setAction('collect')}>
                    Registrar recolhimento
                  </Button>
                ) : null}
                {can.reschedule ? (
                  <Button variant="secondary" onClick={() => setAction('reschedule')}>
                    Reagendar
                  </Button>
                ) : null}
                {can.fail ? (
                  <Button variant="secondary" onClick={() => setAction('fail')}>
                    Registrar insucesso
                  </Button>
                ) : null}
                {can.cancel ? (
                  <Button variant="danger" onClick={() => { cancel.reset(); setAction('cancel'); }}>
                    Cancelar coleta
                  </Button>
                ) : null}
              </div>
            </section>
          ) : (
            <Alert tone="info">Nenhuma ação disponível para a situação atual ou para o seu perfil.</Alert>
          )}
        </aside>
      </div>
      {action === 'accept' ? <AcceptDialog pickup={p} onClose={() => setAction(undefined)} onReload={reload} /> : null}
      {action === 'reschedule' ? <RescheduleDialog pickup={p} onClose={() => setAction(undefined)} onReload={reload} /> : null}
      {action === 'assign' ? <AssignDialog pickup={p} onClose={() => setAction(undefined)} onReload={reload} /> : null}
      {action === 'collect' ? <CollectDialog pickup={p} onClose={() => setAction(undefined)} onReload={reload} /> : null}
      {action === 'fail' ? <FailDialog pickup={p} onClose={() => setAction(undefined)} onReload={reload} /> : null}
      <ConfirmDialog
        open={action === 'cancel'}
        onCancel={() => setAction(undefined)}
        onConfirm={(reason) => cancel.mutate({ p, reason })}
        title="Cancelar coleta"
        confirmLabel="Cancelar coleta"
        danger
        requireReason
        busy={cancel.isPending}
        error={cancel.error ? <MutationError error={cancel.error} onReload={reload} /> : undefined}
      >
        <p>
          A coleta <strong>{p.ref}</strong> será cancelada e eventuais reservas de entregador e veículo, liberadas. Coletas já recolhidas não podem ser canceladas.
        </p>
      </ConfirmDialog>
    </div>
  );
}
