import { useEffect, useMemo, useRef, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { pickupsApi, shipmentsApi } from '../../../api/operacao';
import { isStale } from '../../../api/problem';
import {
  manifestsApi,
  optimizationsApi,
  routesApi,
  type OptimizationView,
  type RouteDetail,
  type RouteInput,
  type RouteValidation,
  type RouteView,
  type StopInput,
  type StopKind,
  type StopStatus,
} from '../../../api/roteirizacao';
import type { Id } from '../../../api/types';
import { usePermissions } from '../../../auth/session';
import { Button, ButtonLink } from '../../../components/Button';
import type { Column } from '../../../components/DataTable';
import { ConfirmDialog, Dialog } from '../../../components/Dialog';
import { Alert, ErrorState, LoadingState, StatusBadge } from '../../../components/feedback';
import { Checkbox, ErrorSummary, SelectField, TextField } from '../../../components/form';
import { FilterSelect, ListBody, PageHeader } from '../../../components/Page';
import { Icon } from '../../../components/Icon';
import { useToast } from '../../../components/toast';
import { formatDateTime } from '../../../lib/format';
import { useListParams } from '../../../lib/listParams';
import { useFormErrors } from '../../../lib/useFormErrors';
import { uuidv4 } from '../../../lib/uuid';
import { MutationError } from '../../shared/common';
import { branchLabel, fromLocalInput, toLocalInput, useBranches } from '../cadastros/shared';
import { checkWindow, formatWindow, shortId, toWindow, useIdempotencyKey, windowFromView, type WindowForm } from '../../operacao/shared';
import { useFleetOptions } from './common';
import {
  coordInput,
  courierLabel,
  depotLabel,
  FilterDate,
  formatDay,
  formatDecimal,
  formatMinutes,
  routeStatus,
  routeStatusOptions,
  routingCodes,
  stopKind,
  stopStatus,
  today,
  useDepotOptions,
  vehicleLabel,
} from './routingShared';

const LIST_KEY = ['admin', 'routes'] as const;

/** Jornada padrão: 08:00–18:00 do dia (horário do navegador). */
function shiftOf(date: string, startHour = 8, endHour = 18): WindowForm {
  const pad = (n: number) => String(n).padStart(2, '0');
  return { start: `${date}T${pad(startHour)}:00`, end: `${date}T${pad(endHour)}:00` };
}

// ================================================================================================ TL-14-01

/** Demanda da filial: encomendas aceitas e coletas agendadas (candidatas a rota). */
function useDemand(branchId: Id | undefined) {
  const perms = usePermissions();
  const shipments = useQuery({
    queryKey: ['admin', 'routing', 'demand', 'shipments', branchId],
    queryFn: ({ signal }) => shipmentsApi.list({ branchId, status: 'accepted', pageSize: 100, sort: 'createdAt' }, signal),
    select: (p) => p.items,
    enabled: !!branchId && perms.has('encomendas.read'),
  });
  const pickups = useQuery({
    queryKey: ['admin', 'routing', 'demand', 'pickups', branchId],
    queryFn: ({ signal }) => pickupsApi.list({ branchId, status: 'scheduled', pageSize: 100, sort: 'windowStart' }, signal),
    select: (p) => p.items,
    enabled: !!branchId && perms.has('coletas.read'),
  });
  return { shipments, pickups };
}

/** TL-14-01 · Planejamento de rotas (`/admin/operacao/rotas`): rotas do dia, demanda da filial e ações. */
export function RoutesPage() {
  const perms = usePermissions();
  const branches = useBranches();
  const list = useListParams(['branchId', 'date', 'status', 'courierId'], { sort: 'windowStart' });
  const [proposing, setProposing] = useState(false);
  const branchId = list.filters.branchId;
  const { couriers, vehicles } = useFleetOptions(branchId, !!branchId);
  const depots = useDepotOptions(branchId);
  const demand = useDemand(branchId);
  const query = useQuery({
    queryKey: [...LIST_KEY, list.page, list.pageSize, list.sort, list.filters],
    queryFn: ({ signal }) =>
      routesApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, branchId, date: list.filters.date, status: list.filters.status, courierId: list.filters.courierId }, signal),
    placeholderData: keepPreviousData,
  });
  const columns: Column<RouteView>[] = [
    {
      key: 'route',
      header: 'Rota',
      wrap: true,
      render: (r) => (
        <Link to={`/admin/operacao/rotas/${r.id}`}>
          {formatDay(r.date)} · {courierLabel(couriers.data, r.courierId)}
        </Link>
      ),
    },
    { key: 'vehicle', header: 'Veículo', wrap: true, render: (r) => vehicleLabel(vehicles.data, r.vehicleId) },
    { key: 'window', header: 'Jornada', sortKey: 'windowStart', wrap: true, muted: true, render: (r) => formatWindow(r.window) },
    { key: 'stops', header: 'Paradas', align: 'right', render: (r) => r.stopsCount },
    { key: 'volumes', header: 'Volumes', align: 'right', render: (r) => r.volumeCount },
    { key: 'total', header: 'Tempo estimado', align: 'right', render: (r) => formatMinutes(r.totalMinutes) },
    { key: 'status', header: 'Situação', sortKey: 'status', render: (r) => <StatusBadge {...routeStatus[r.status]} /> },
    {
      key: 'manifest',
      header: 'Romaneio',
      actions: true,
      render: (r) =>
        r.manifestId && perms.has('romaneios.read') ? (
          <Link to={`/admin/operacao/romaneios/${r.manifestId}`} aria-label={`Abrir romaneio da rota de ${formatDay(r.date)}`}>
            Abrir romaneio
          </Link>
        ) : (
          '—'
        ),
    },
  ];
  const canEdit = perms.has('roteirizacao.edit');
  const canPropose = perms.has('roteirizacao.optimize');
  const actions = (
    <>
      {canPropose ? (
        <Button variant="secondary" onClick={() => setProposing(true)} disabled={!branchId}>
          Propor rotas
        </Button>
      ) : null}
      {canEdit ? (
        <ButtonLink variant="primary" to={`/admin/operacao/rotas/nova${branchId ? `?branchId=${branchId}&date=${list.filters.date ?? today()}` : ''}`}>
          <Icon name="plus" />
          Nova rota
        </ButtonLink>
      ) : null}
    </>
  );
  const demandCount = (demand.shipments.data?.length ?? 0) + (demand.pickups.data?.length ?? 0);
  return (
    <div className="lf-page">
      <PageHeader
        title="Planejamento de rotas"
        crumbs={[{ label: 'Operação' }, { label: 'Rotas' }]}
        count={query.data?.total}
        description="Rotas do dia com entregador, veículo e jornada reservados na publicação. Propostas automáticas entram como rascunho."
        actions={actions}
      />
      {canPropose && !branchId ? <p className="lf-hint">Escolha a filial para propor rotas e ver a demanda.</p> : null}
      <div className="lf-plan">
        <ListBody
          query={query}
          filters={
            <>
              <FilterSelect label="Filial" value={branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value, courierId: undefined })} placeholder="Todas" options={(branches.data ?? []).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} />
              <FilterDate label="Data" value={list.filters.date ?? ''} onChange={(v) => list.update({ date: v })} />
              <FilterSelect label="Situação" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={routeStatusOptions} />
              {branchId ? (
                <FilterSelect label="Entregador" value={list.filters.courierId ?? ''} onChange={(e) => list.update({ courierId: e.target.value })} placeholder="Todos" options={(couriers.data ?? []).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))} />
              ) : null}
            </>
          }
          activeFilters={Object.keys(list.filters).length}
          table={{ caption: 'Rotas', columns, rowKey: (r) => r.id, sort: list.sort, onSort: list.toggleSort }}
          emptyTitle="Nenhuma rota planejada."
          emptyText="Crie uma rota manual ou peça uma proposta automática para a filial e o dia."
          emptyAction={canEdit ? actions : undefined}
          filtered={list.hasFilters}
          onClearFilters={list.clearFilters}
          page={list.page}
          pageSize={list.pageSize}
          onPage={(c) => list.update(c, false)}
        />
        <aside className="lf-plan-side" aria-label="Demanda e recursos da filial">
          <section className="lf-panel" aria-labelledby="demanda-titulo">
            <div className="lf-panel-header">
              <h2 id="demanda-titulo">Demanda da filial</h2>
            </div>
            <div className="lf-panel-body lf-stack-sm">
              {!branchId ? (
                <p className="lf-hint">Filtre por filial para ver encomendas aceitas e coletas agendadas.</p>
              ) : demand.shipments.isPending || demand.pickups.isPending ? (
                <LoadingState rows={3} />
              ) : demandCount === 0 ? (
                <p className="lf-hint">Nenhuma encomenda aceita ou coleta agendada aguardando rota.</p>
              ) : (
                <>
                  <p>
                    {demand.shipments.data?.length ?? 0} encomenda(s) aceita(s) · {demand.pickups.data?.length ?? 0} coleta(s) agendada(s)
                  </p>
                  <ul className="lf-demand-list">
                    {(demand.pickups.data ?? []).slice(0, 5).map((p) => (
                      <li key={p.id}>
                        <span>
                          <strong>Coleta</strong> · <Link to={`/admin/operacao/coletas/${p.id}`}>{p.ref}</Link>
                        </span>
                        <span className="lf-muted">
                          {p.originCity} · {formatWindow(p.window)}
                        </span>
                      </li>
                    ))}
                    {(demand.shipments.data ?? []).slice(0, 8).map((s) => (
                      <li key={s.id}>
                        <span>
                          <strong>Entrega</strong> · <Link to={`/admin/operacao/encomendas/${s.id}`}>{s.ref}</Link>
                        </span>
                        <span className="lf-muted">
                          {s.destinationCity} · {s.counts.expected} vol.
                        </span>
                      </li>
                    ))}
                  </ul>
                  <p className="lf-hint">Itens já reservados por outra rota publicada são apontados na validação.</p>
                </>
              )}
            </div>
          </section>
          {branchId ? (
            <section className="lf-panel" aria-labelledby="recursos-titulo">
              <div className="lf-panel-header">
                <h2 id="recursos-titulo">Recursos da filial</h2>
              </div>
              <div className="lf-panel-body lf-stack-sm">
                <p>
                  {couriers.data?.length ?? 0} entregador(es) ativo(s) · {vehicles.data?.length ?? 0} veículo(s) ativo(s) · {depots.data?.length ?? 0} depósito(s)
                </p>
                <p className="lf-hint">Disponibilidade, bloqueios e reservas são conferidos na validação e na publicação.</p>
              </div>
            </section>
          ) : null}
        </aside>
      </div>
      {proposing && branchId ? <ProposeDialog branchId={branchId} date={list.filters.date ?? today()} onClose={() => setProposing(false)} /> : null}
    </div>
  );
}

// ------------------------------------------------------------------------------------------------ propor rotas

interface ResourceRow {
  key: string;
  courierId: Id;
  vehicleId: Id;
}

const PROPOSE_LABELS: Record<string, string> = {
  date: 'Data',
  depotId: 'Depósito',
  candidateStops: 'Paradas candidatas',
  resources: 'Recursos',
  'shift.startAt': 'Jornada: início',
  'shift.endAt': 'Jornada: fim',
};

/** EP-14-07 · pedido de proposta: demanda escolhida, recursos (entregador + veículo), depósito e jornada. */
function ProposeDialog({ branchId, date: initialDate, onClose }: { branchId: Id; date: string; onClose: () => void }) {
  const navigate = useNavigate();
  const errors = useFormErrors('propor-rotas', Object.keys(PROPOSE_LABELS));
  const [key] = useIdempotencyKey();
  const demand = useDemand(branchId);
  const { couriers, vehicles } = useFleetOptions(branchId, true);
  const depots = useDepotOptions(branchId);
  const [date, setDate] = useState(initialDate);
  const [shift, setShift] = useState<WindowForm>(() => shiftOf(initialDate));
  const [depotId, setDepotId] = useState('');
  const [excluded, setExcluded] = useState<Id[]>([]);
  const [resources, setResources] = useState<ResourceRow[]>([{ key: uuidv4(), courierId: '', vehicleId: '' }]);
  const m = useMutation({
    mutationFn: () => {
      const win = toWindow(shift);
      const stops: StopInput[] = [
        ...(demand.pickups.data ?? []).filter((p) => !excluded.includes(p.id)).map((p) => ({ id: uuidv4(), kind: 'pickup' as const, targetId: p.id, window: { startAt: p.window.startAt, endAt: p.window.endAt }, serviceMinutes: 10 })),
        ...(demand.shipments.data ?? []).filter((s) => !excluded.includes(s.id)).map((s) => ({ id: uuidv4(), kind: 'delivery' as const, targetId: s.id, volumeIds: [], window: win, serviceMinutes: 5 })),
      ];
      return optimizationsApi.request(
        {
          branchId,
          date,
          candidateStops: stops,
          resources: resources.map((r) => ({ courierId: r.courierId, vehicleId: r.vehicleId, startDepotId: depotId, endDepotId: depotId, window: win, breaks: [] })),
        },
        key,
      );
    },
    onSuccess: (job) => {
      onClose();
      void navigate(`/admin/operacao/roteirizacao/${job.id}`);
    },
    onError: (e) => errors.fromError(e),
  });
  const total = (demand.pickups.data?.length ?? 0) + (demand.shipments.data?.length ?? 0) - excluded.length;
  const submit = () => {
    const e: Record<string, string> = checkWindow(shift, 'shift');
    if (!date) e.date = 'Informe a data.';
    if (!depotId) e.depotId = 'Escolha o depósito de saída e retorno.';
    if (total <= 0) e.candidateStops = 'Escolha ao menos uma parada candidata.';
    if (resources.some((r) => !r.courierId || !r.vehicleId)) e.resources = 'Escolha entregador e veículo em cada recurso.';
    else if (new Set(resources.map((r) => r.courierId)).size !== resources.length || new Set(resources.map((r) => r.vehicleId)).size !== resources.length)
      e.resources = 'Cada entregador e veículo entra uma única vez.';
    if (errors.setLocal(e)) m.mutate();
  };
  const toggle = (id: Id, on: boolean) => setExcluded(on ? excluded.filter((x) => x !== id) : [...excluded, id]);
  return (
    <Dialog
      open
      onClose={onClose}
      variant="wide"
      title="Propor rotas"
      description="O motor local distribui a demanda escolhida entre os recursos. A proposta não reserva nada até ser aplicada e publicada."
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={m.isPending}>
            Cancelar
          </Button>
          <Button variant="primary" onClick={submit} loading={m.isPending}>
            Gerar proposta
          </Button>
        </>
      }
    >
      <form className="lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); submit(); }}>
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={PROPOSE_LABELS} />
        <div className="lf-grid-2">
          <TextField id={errors.id('date')} label="Data" type="date" required value={date} onChange={(e) => { setDate(e.target.value); if (e.target.value) setShift(shiftOf(e.target.value)); }} error={errors.error('date')} />
          <SelectField id={errors.id('depotId')} label="Depósito de saída e retorno" required value={depotId} onChange={(e) => setDepotId(e.target.value)} placeholder={depots.isPending ? 'Carregando…' : 'Selecione'} options={(depots.data ?? []).map((d) => ({ value: d.id, label: `${d.code} · ${d.name}` }))} hint="Sem coordenadas no depósito, as paradas não são estimadas." error={errors.error('depotId')} />
        </div>
        <div className="lf-grid-2">
          <TextField id={errors.id('shift.startAt')} label="Início da jornada" type="datetime-local" required value={shift.start} onChange={(e) => setShift({ ...shift, start: e.target.value })} error={errors.error('shift.startAt')} />
          <TextField id={errors.id('shift.endAt')} label="Fim da jornada" type="datetime-local" required value={shift.end} onChange={(e) => setShift({ ...shift, end: e.target.value })} error={errors.error('shift.endAt')} />
        </div>
        <fieldset className="lf-fieldset" id={errors.id('resources')} tabIndex={-1}>
          <legend>Recursos (entregador e veículo)</legend>
          {errors.error('resources') ? <p className="lf-field-error">{errors.error('resources')}</p> : null}
          <div className="lf-stack-sm">
            {resources.map((r, i) => (
              <div key={r.key} className="lf-grid-2">
                <SelectField label={`Entregador do recurso ${i + 1}`} value={r.courierId} onChange={(e) => setResources(resources.map((x) => (x.key === r.key ? { ...x, courierId: e.target.value } : x)))} placeholder={couriers.isPending ? 'Carregando…' : 'Selecione'} options={(couriers.data ?? []).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))} />
                <SelectField label={`Veículo do recurso ${i + 1}`} value={r.vehicleId} onChange={(e) => setResources(resources.map((x) => (x.key === r.key ? { ...x, vehicleId: e.target.value } : x)))} placeholder={vehicles.isPending ? 'Carregando…' : 'Selecione'} options={(vehicles.data ?? []).map((v) => ({ value: v.id, label: vehicleLabel(vehicles.data, v.id) }))} />
              </div>
            ))}
            <div className="lf-row">
              <Button size="sm" variant="ghost" onClick={() => setResources([...resources, { key: uuidv4(), courierId: '', vehicleId: '' }])} disabled={resources.length >= 30}>
                <Icon name="plus" />
                Adicionar recurso
              </Button>
              {resources.length > 1 ? (
                <Button size="sm" variant="ghost" onClick={() => setResources(resources.slice(0, -1))}>
                  Remover último recurso
                </Button>
              ) : null}
            </div>
          </div>
        </fieldset>
        <fieldset className="lf-fieldset" id={errors.id('candidateStops')} tabIndex={-1}>
          <legend>Paradas candidatas ({Math.max(0, total)})</legend>
          {errors.error('candidateStops') ? <p className="lf-field-error">{errors.error('candidateStops')}</p> : null}
          {demand.pickups.isPending || demand.shipments.isPending ? (
            <LoadingState rows={2} />
          ) : (
            <div className="lf-check-grid">
              {(demand.pickups.data ?? []).map((p) => (
                <div key={p.id} className="lf-check-card">
                  <Checkbox label={`Coleta ${p.ref}`} hint={`${p.originCity} · ${formatWindow(p.window)}`} checked={!excluded.includes(p.id)} onChange={(e) => toggle(p.id, e.target.checked)} />
                </div>
              ))}
              {(demand.shipments.data ?? []).map((s) => (
                <div key={s.id} className="lf-check-card">
                  <Checkbox label={`Entrega ${s.ref}`} hint={`${s.destinationCity} · ${s.counts.expected} vol.`} checked={!excluded.includes(s.id)} onChange={(e) => toggle(s.id, e.target.checked)} />
                </div>
              ))}
            </div>
          )}
          <p className="lf-hint">Entregas usam a jornada como janela; coletas usam a janela agendada. Coordenadas vêm do endereço quando existem.</p>
        </fieldset>
      </form>
    </Dialog>
  );
}

// ================================================================================================ TL-14-02

interface StopRow {
  id: Id;
  kind: StopKind;
  targetId: Id;
  label: string;
  volumeIds: Id[];
  start: string;
  end: string;
  travel: string;
  service: string;
  lat: string;
  lng: string;
  eta?: string;
  estimated?: boolean;
  km?: string | null;
  status?: StopStatus;
}

interface HeaderForm {
  branchId: Id;
  startDepotId: Id;
  endDepotId: Id;
  courierId: Id;
  vehicleId: Id;
  shift: WindowForm;
  returnMinutes: string;
  breaks: WindowForm[];
}

function fromDetail(d: RouteDetail): { header: HeaderForm; stops: StopRow[] } {
  return {
    header: {
      branchId: d.branchId,
      startDepotId: d.startDepotId,
      endDepotId: d.endDepotId,
      courierId: d.courierId,
      vehicleId: d.vehicleId,
      shift: windowFromView(d.window),
      returnMinutes: d.returnTravelEstimated ? '' : String(d.returnTravelMinutes),
      breaks: d.breaks.map(windowFromView),
    },
    stops: d.stops.map((s) => ({
      id: s.id,
      kind: s.kind,
      targetId: s.targetId,
      label: s.label,
      volumeIds: s.volumeIds,
      start: toLocalInput(s.window.startAt),
      end: toLocalInput(s.window.endAt),
      travel: s.travelEstimated ? '' : String(s.travelMinutes),
      service: String(s.serviceMinutes),
      lat: s.coordinates ? String(s.coordinates.lat) : '',
      lng: s.coordinates ? String(s.coordinates.lng) : '',
      eta: s.eta,
      estimated: s.travelEstimated,
      km: s.kmEstimate,
      status: s.status,
    })),
  };
}

const HEADER_LABELS: Record<string, string> = {
  branchId: 'Filial',
  startDepotId: 'Depósito de saída',
  endDepotId: 'Depósito de retorno',
  courierId: 'Entregador',
  vehicleId: 'Veículo',
  'window.startAt': 'Jornada: início',
  'window.endAt': 'Jornada: fim',
  returnTravelMinutes: 'Minutos de retorno',
  stops: 'Paradas',
  breaks: 'Pausas',
};

function stopLabels(n: number, breaks: number): Record<string, string> {
  const l: Record<string, string> = { ...HEADER_LABELS };
  for (let i = 0; i < n; i++) {
    const p = `Parada ${i + 1}`;
    l[`stops.${i}.id`] = `${p}: identificador`;
    l[`stops.${i}.targetId`] = `${p}: alvo`;
    l[`stops.${i}.volumeIds`] = `${p}: volumes`;
    l[`stops.${i}.window`] = `${p}: janela`;
    l[`stops.${i}.window.startAt`] = `${p}: início da janela`;
    l[`stops.${i}.window.endAt`] = `${p}: fim da janela`;
    l[`stops.${i}.travelMinutes`] = `${p}: deslocamento`;
    l[`stops.${i}.serviceMinutes`] = `${p}: serviço`;
    l[`stops.${i}.coordinates`] = `${p}: coordenadas`;
  }
  for (let i = 0; i < breaks; i++) {
    l[`breaks.${i}`] = `Pausa ${i + 1}`;
    l[`breaks.${i}.endAt`] = `Pausa ${i + 1}: fim`;
  }
  return l;
}

const intOrNull = (v: string) => (v.trim() === '' ? null : Number(v));


/** Mensagem da validação com o rótulo da parada (ponteiro `/stops/N/...`). */
function issueText(e: { field: string; code: string; message: string }): string {
  const code = routingCodes[e.code];
  return code && !e.message.includes(code) ? `${e.message} (${code})` : e.message;
}

type RouteAction = 'publish' | 'unpublish' | 'archive' | 'add';

/** TL-14-02 · Editor de rota (`/admin/operacao/rotas/:id` e `/nova`). */
export function RouteEditorPage() {
  const { id: param = 'nova' } = useParams();
  const isNew = param === 'nova';
  const [newId] = useState(() => uuidv4());
  const id = isNew ? newId : param;
  const query = useQuery({ queryKey: [...LIST_KEY, 'detail', id], queryFn: ({ signal }) => routesApi.get(id, signal), enabled: !isNew });
  if (!isNew && query.isPending) return <LoadingState rows={8} />;
  if (!isNew && query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  return <RouteEditor key={isNew ? 'nova' : `${id}`} id={id} detail={isNew ? undefined : query.data} />;
}

function RouteEditor({ id, detail }: { id: Id; detail?: RouteDetail }) {
  const perms = usePermissions();
  const qc = useQueryClient();
  const toast = useToast();
  const navigate = useNavigate();
  const branches = useBranches();
  const initial = useMemo(() => {
    if (detail) return fromDetail(detail);
    const sp = new URLSearchParams(window.location.search);
    const date = sp.get('date') || today();
    return {
      header: { branchId: sp.get('branchId') ?? '', startDepotId: '', endDepotId: '', courierId: '', vehicleId: '', shift: shiftOf(date), returnMinutes: '', breaks: [] } as HeaderForm,
      stops: [] as StopRow[],
    };
  }, [detail]);
  const [header, setHeader] = useState<HeaderForm>(initial.header);
  const [stops, setStops] = useState<StopRow[]>(initial.stops);
  const [dirty, setDirty] = useState(false);
  const [moved, setMoved] = useState<{ id: Id; dir: 'up' | 'down' }>();
  const [announce, setAnnounce] = useState('');
  const [validation, setValidation] = useState<RouteValidation>();
  const [action, setAction] = useState<RouteAction>();
  const moveRefs = useRef(new Map<string, HTMLButtonElement | null>());
  const [manifestKey] = useIdempotencyKey();

  // Nova versão do servidor (após salvar ou recarregar) substitui o formulário.
  const [seenVersion, setSeenVersion] = useState(detail?.version);
  if (detail && detail.version !== seenVersion) {
    setSeenVersion(detail.version);
    const f = fromDetail(detail);
    setHeader(f.header);
    setStops(f.stops);
    setDirty(false);
  }

  useEffect(() => {
    if (!moved) return;
    // Na ponta da lista o botão da mesma direção fica desabilitado (não recebe foco): usa o da direção oposta.
    const same = moveRefs.current.get(`${moved.id}:${moved.dir}`);
    const other = moveRefs.current.get(`${moved.id}:${moved.dir === 'up' ? 'down' : 'up'}`);
    (same && !same.disabled ? same : other)?.focus();
  }, [moved, stops]);

  const labels = stopLabels(stops.length, header.breaks.length);
  const errors = useFormErrors('rota', Object.keys(labels));
  const { couriers, vehicles } = useFleetOptions(header.branchId || undefined, !!header.branchId);
  const depots = useDepotOptions(header.branchId || undefined);
  const status = detail?.status ?? 'draft';
  const editable = perms.has('roteirizacao.edit') && status === 'draft';
  const update = (h: Partial<HeaderForm>) => {
    setHeader({ ...header, ...h });
    setDirty(true);
  };
  const updateStop = (sid: Id, s: Partial<StopRow>) => {
    setStops(stops.map((x) => (x.id === sid ? { ...x, ...s } : x)));
    setDirty(true);
  };
  const move = (index: number, dir: 'up' | 'down') => {
    const to = dir === 'up' ? index - 1 : index + 1;
    if (to < 0 || to >= stops.length) return;
    const next = [...stops];
    const [item] = next.splice(index, 1);
    if (!item) return;
    next.splice(to, 0, item);
    setStops(next);
    setDirty(true);
    setMoved({ id: item.id, dir });
    setAnnounce(`${item.label} movida para a posição ${to + 1} de ${next.length}.`);
  };

  const body = (): RouteInput => ({
    branchId: header.branchId,
    startDepotId: header.startDepotId,
    endDepotId: header.endDepotId,
    courierId: header.courierId,
    vehicleId: header.vehicleId,
    window: toWindow(header.shift),
    breaks: header.breaks.map(toWindow),
    returnTravelMinutes: intOrNull(header.returnMinutes),
    stops: stops.map((s) => ({
      id: s.id,
      kind: s.kind,
      targetId: s.targetId,
      volumeIds: s.kind === 'delivery' ? s.volumeIds : [],
      window: { startAt: fromLocalInput(s.start), endAt: fromLocalInput(s.end) },
      coordinates: s.lat.trim() && s.lng.trim() ? { lat: s.lat.trim(), lng: s.lng.trim() } : null,
      travelMinutes: intOrNull(s.travel),
      serviceMinutes: Number(s.service),
    })),
  });

  const save = useMutation({
    mutationFn: () => routesApi.save(id, detail?.version, body()),
    onSuccess: (d) => {
      qc.setQueryData([...LIST_KEY, 'detail', id], d);
      void qc.invalidateQueries({ queryKey: LIST_KEY, exact: false });
      setValidation(undefined);
      toast.success(detail ? 'Rota salva.' : 'Rota criada como rascunho.');
      if (!detail) void navigate(`/admin/operacao/rotas/${id}`, { replace: true });
    },
    onError: (e) => !isStale(e) && errors.fromError(e),
  });
  const validate = useMutation({ mutationFn: () => routesApi.validate(id), onSuccess: setValidation });
  const reload = () => {
    setAction(undefined);
    void qc.invalidateQueries({ queryKey: [...LIST_KEY, 'detail', id] });
  };
  const command = useMutation({
    mutationFn: ({ kind, reason }: { kind: 'publish' | 'unpublish' | 'archive'; reason?: string }) => {
      const version = detail?.version ?? 0;
      return kind === 'publish' ? routesApi.publish(id, version) : kind === 'unpublish' ? routesApi.unpublish(id, version, reason ?? '') : routesApi.archive(id, version, reason ?? '');
    },
    onSuccess: (d, v) => {
      qc.setQueryData([...LIST_KEY, 'detail', id], d);
      void qc.invalidateQueries({ queryKey: LIST_KEY, exact: false });
      setAction(undefined);
      setValidation(undefined);
      toast.success(v.kind === 'publish' ? 'Rota publicada; entregador, veículo e volumes reservados.' : v.kind === 'unpublish' ? 'Rota despublicada; reservas liberadas.' : 'Rota arquivada.');
    },
  });
  const createManifest = useMutation({
    mutationFn: () => manifestsApi.create(id, manifestKey),
    onSuccess: (m) => {
      void qc.invalidateQueries({ queryKey: LIST_KEY, exact: false });
      toast.success(`Romaneio ${m.number} criado.`);
      void navigate(`/admin/operacao/romaneios/${m.id}`);
    },
  });

  const submit = () => {
    const e: Record<string, string> = {};
    if (!header.branchId) e.branchId = 'Escolha a filial.';
    if (!header.startDepotId) e.startDepotId = 'Escolha o depósito de saída.';
    if (!header.endDepotId) e.endDepotId = 'Escolha o depósito de retorno.';
    if (!header.courierId) e.courierId = 'Escolha o entregador.';
    if (!header.vehicleId) e.vehicleId = 'Escolha o veículo.';
    Object.assign(e, checkWindow(header.shift, 'window'));
    if (header.returnMinutes.trim() && !/^\d{1,4}$/.test(header.returnMinutes.trim())) e.returnTravelMinutes = 'Informe minutos inteiros (0 a 1.440) ou deixe em branco para estimar.';
    stops.forEach((s, i) => {
      Object.assign(e, checkWindow({ start: s.start, end: s.end }, `stops.${i}.window`));
      if (s.travel.trim() && !/^\d{1,4}$/.test(s.travel.trim())) e[`stops.${i}.travelMinutes`] = 'Minutos inteiros ou em branco para estimar.';
      if (!/^\d{1,4}$/.test(s.service.trim())) e[`stops.${i}.serviceMinutes`] = 'Informe a duração do serviço em minutos.';
      if ((s.lat.trim() === '') !== (s.lng.trim() === '')) e[`stops.${i}.coordinates`] = 'Informe latitude e longitude, ou nenhuma.';
    });
    if (errors.setLocal(e)) save.mutate();
  };

  const title = detail ? `Rota de ${formatDay(detail.date)}` : 'Nova rota';
  const can = {
    publish: !!detail && perms.has('roteirizacao.publish') && status === 'draft',
    unpublish: !!detail && perms.has('roteirizacao.unpublish') && status === 'published',
    archive: !!detail && perms.has('roteirizacao.unpublish') && status === 'draft',
    validate: !!detail && perms.has('roteirizacao.validate') && status === 'draft',
    manifest: !!detail && status === 'published' && !detail.manifestId && perms.has('romaneios.create'),
  };
  const lastError = command.error ?? createManifest.error;
  return (
    <div className="lf-page">
      <PageHeader
        title={title}
        crumbs={[{ label: 'Operação' }, { label: 'Rotas', to: '/admin/operacao/rotas' }, { label: detail ? formatDay(detail.date) : 'Nova' }]}
        description={
          detail ? (
            <span className="lf-row">
              <StatusBadge {...routeStatus[status]} />
              <span>
                {branchLabel(branches.data, detail.branchId)} · {detail.stopsCount} parada(s) · {formatMinutes(detail.totalMinutes)}
              </span>
            </span>
          ) : (
            'Monte a sequência de paradas; o rascunho não reserva recursos até a publicação.'
          )
        }
      />
      <p className="lf-visually-hidden" role="status" aria-live="polite">
        {announce}
      </p>
      {detail?.statusReason ? <Alert tone="info" title="Último motivo registrado">{detail.statusReason}</Alert> : null}
      {lastError ? <MutationError error={lastError} onReload={reload} /> : null}
      <div className="lf-detail">
        <div className="lf-detail-main">
          <form className="lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); if (editable) submit(); }}>
            <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={labels} />
            {isStale(save.error) ? <MutationError error={save.error} onReload={reload} /> : null}
            <section className="lf-panel" aria-labelledby="rota-cabecalho">
              <div className="lf-panel-header">
                <h2 id="rota-cabecalho">Recursos e jornada</h2>
              </div>
              <div className="lf-panel-body lf-stack">
                <fieldset className="lf-fieldset" disabled={!editable}>
                  <legend className="lf-visually-hidden">Recursos e jornada</legend>
                  <div className="lf-stack">
                    <div className="lf-grid-2">
                      <SelectField id={errors.id('branchId')} label="Filial" required value={header.branchId} disabled={!!detail} onChange={(e) => update({ branchId: e.target.value, startDepotId: '', endDepotId: '', courierId: '', vehicleId: '' })} placeholder={branches.isPending ? 'Carregando…' : 'Selecione'} options={(branches.data ?? []).filter((b) => b.active || b.id === header.branchId).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} hint={detail ? 'A filial da rota não muda.' : undefined} error={errors.error('branchId')} />
                      <SelectField id={errors.id('courierId')} label="Entregador" required value={header.courierId} onChange={(e) => update({ courierId: e.target.value })} placeholder={header.branchId ? 'Selecione' : 'Escolha a filial'} options={(couriers.data ?? []).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))} error={errors.error('courierId')} />
                      <SelectField id={errors.id('vehicleId')} label="Veículo" required value={header.vehicleId} onChange={(e) => update({ vehicleId: e.target.value })} placeholder={header.branchId ? 'Selecione' : 'Escolha a filial'} options={(vehicles.data ?? []).map((v) => ({ value: v.id, label: `${vehicleLabel(vehicles.data, v.id)} · ${formatDecimal(v.kg)} kg · ${v.packages} vol.` }))} error={errors.error('vehicleId')} />
                      <SelectField id={errors.id('startDepotId')} label="Depósito de saída" required value={header.startDepotId} onChange={(e) => update({ startDepotId: e.target.value, endDepotId: header.endDepotId || e.target.value })} placeholder={header.branchId ? 'Selecione' : 'Escolha a filial'} options={(depots.data ?? []).map((d) => ({ value: d.id, label: `${d.code} · ${d.name}` }))} error={errors.error('startDepotId')} />
                      <SelectField id={errors.id('endDepotId')} label="Depósito de retorno" required value={header.endDepotId} onChange={(e) => update({ endDepotId: e.target.value })} placeholder={header.branchId ? 'Selecione' : 'Escolha a filial'} options={(depots.data ?? []).map((d) => ({ value: d.id, label: `${d.code} · ${d.name}` }))} error={errors.error('endDepotId')} />
                      <TextField id={errors.id('returnTravelMinutes')} label="Retorno ao depósito (min)" inputMode="numeric" value={header.returnMinutes} onChange={(e) => update({ returnMinutes: e.target.value.replace(/\D/g, '') })} hint="Em branco: estimado por coordenadas." error={errors.error('returnTravelMinutes')} />
                    </div>
                    <div className="lf-grid-2">
                      <TextField id={errors.id('window.startAt')} label="Início da jornada" type="datetime-local" required value={header.shift.start} onChange={(e) => update({ shift: { ...header.shift, start: e.target.value } })} error={errors.error('window.startAt')} />
                      <TextField id={errors.id('window.endAt')} label="Fim da jornada" type="datetime-local" required value={header.shift.end} onChange={(e) => update({ shift: { ...header.shift, end: e.target.value } })} hint="Horário do seu navegador; até 24 horas." error={errors.error('window.endAt')} />
                    </div>
                    <div className="lf-stack-sm" id={errors.id('breaks')} tabIndex={-1}>
                      <h3 className="lf-section-title">Pausas</h3>
                      {header.breaks.length === 0 ? <p className="lf-hint">Sem pausas. Pausas não coincidem com deslocamento nem serviço.</p> : null}
                      {header.breaks.map((b, i) => (
                        <div key={i} className="lf-grid-3">
                          <TextField id={errors.id(`breaks.${i}`)} label={`Pausa ${i + 1}: início`} type="datetime-local" value={b.start} onChange={(e) => update({ breaks: header.breaks.map((x, j) => (j === i ? { ...x, start: e.target.value } : x)) })} error={errors.error(`breaks.${i}`)} />
                          <TextField id={errors.id(`breaks.${i}.endAt`)} label={`Pausa ${i + 1}: fim`} type="datetime-local" value={b.end} onChange={(e) => update({ breaks: header.breaks.map((x, j) => (j === i ? { ...x, end: e.target.value } : x)) })} error={errors.error(`breaks.${i}.endAt`)} />
                          {editable ? (
                            <Button size="sm" variant="ghost" className="lf-align-end" onClick={() => update({ breaks: header.breaks.filter((_, j) => j !== i) })}>
                              Remover pausa {i + 1}
                            </Button>
                          ) : null}
                        </div>
                      ))}
                      {editable && header.breaks.length < 10 ? (
                        <div>
                          <Button size="sm" variant="ghost" onClick={() => update({ breaks: [...header.breaks, { start: header.shift.start, end: header.shift.start }] })}>
                            <Icon name="plus" />
                            Adicionar pausa
                          </Button>
                        </div>
                      ) : null}
                    </div>
                  </div>
                </fieldset>
              </div>
            </section>

            <section className="lf-panel" aria-labelledby="rota-paradas">
              <div className="lf-panel-header lf-row-between">
                <h2 id="rota-paradas">Paradas ({stops.length})</h2>
                {editable ? (
                  <Button size="sm" variant="secondary" onClick={() => setAction('add')} disabled={!header.branchId}>
                    <Icon name="plus" />
                    Adicionar parada
                  </Button>
                ) : null}
              </div>
              <div className="lf-panel-body lf-stack" id={errors.id('stops')} tabIndex={-1}>
                {stops.length === 0 ? (
                  <p className="lf-hint">Nenhuma parada. Adicione entregas, coletas agendadas ou retornos ao depósito.</p>
                ) : (
                  <ol className="lf-stops" aria-label="Sequência de paradas">
                    {stops.map((s, i) => (
                      <li key={s.id} className="lf-stop" data-moved={moved?.id === s.id || undefined}>
                        <span className="lf-stop-ordinal" aria-hidden="true">
                          {i + 1}
                        </span>
                        <div className="lf-stop-body">
                          <div className="lf-stop-head">
                            <strong>
                              <span className="lf-visually-hidden">Parada {i + 1}: </span>
                              {stopKind[s.kind]} · {s.label}
                            </strong>
                            {s.status && s.status !== 'planned' ? <StatusBadge {...stopStatus[s.status]} /> : null}
                          </div>
                          <div className="lf-stop-meta">
                            {s.eta && !dirty ? <span>Chegada estimada {formatDateTime(s.eta)}</span> : null}
                            {s.estimated && !dirty ? <span>Deslocamento estimado{s.km ? ` · ${formatDecimal(s.km)} km` : ''}</span> : null}
                            {s.kind === 'delivery' ? <span>{s.volumeIds.length > 0 ? `${s.volumeIds.length} volume(s)` : 'Todos os volumes pendentes'}</span> : null}
                          </div>
                          <fieldset className="lf-fieldset lf-fieldset--plain" disabled={!editable}>
                            <legend className="lf-visually-hidden">Dados da parada {i + 1}</legend>
                            <div className="lf-stop-fields">
                              <TextField id={errors.id(`stops.${i}.window.startAt`)} label="Janela: início" type="datetime-local" value={s.start} onChange={(e) => updateStop(s.id, { start: e.target.value })} error={errors.error(`stops.${i}.window.startAt`) ?? errors.error(`stops.${i}.window`)} />
                              <TextField id={errors.id(`stops.${i}.window.endAt`)} label="Janela: fim" type="datetime-local" value={s.end} onChange={(e) => updateStop(s.id, { end: e.target.value })} error={errors.error(`stops.${i}.window.endAt`)} />
                              <TextField id={errors.id(`stops.${i}.travelMinutes`)} label="Deslocamento (min)" inputMode="numeric" value={s.travel} onChange={(e) => updateStop(s.id, { travel: e.target.value.replace(/\D/g, '') })} hint="Em branco: estimado." error={errors.error(`stops.${i}.travelMinutes`)} />
                              <TextField id={errors.id(`stops.${i}.serviceMinutes`)} label="Serviço (min)" inputMode="numeric" required value={s.service} onChange={(e) => updateStop(s.id, { service: e.target.value.replace(/\D/g, '') })} error={errors.error(`stops.${i}.serviceMinutes`)} />
                            </div>
                            <details className="lf-details">
                              <summary>Coordenadas {s.lat && s.lng ? `(${s.lat}, ${s.lng})` : '(do endereço, se houver)'}</summary>
                              <div className="lf-grid-2">
                                <TextField id={errors.id(`stops.${i}.coordinates`)} label="Latitude" inputMode="decimal" value={s.lat} onChange={(e) => { const v = coordInput(e.target.value); if (v !== undefined) updateStop(s.id, { lat: v }); }} error={errors.error(`stops.${i}.coordinates`)} />
                                <TextField label="Longitude" inputMode="decimal" value={s.lng} onChange={(e) => { const v = coordInput(e.target.value); if (v !== undefined) updateStop(s.id, { lng: v }); }} />
                              </div>
                            </details>
                          </fieldset>
                        </div>
                        {editable ? (
                          <div className="lf-stop-actions">
                            <Button ref={(el) => { moveRefs.current.set(`${s.id}:up`, el); }} size="sm" variant="ghost" disabled={i === 0} onClick={() => move(i, 'up')} aria-label={`Subir parada ${i + 1} (${s.label})`}>
                              Subir
                            </Button>
                            <Button ref={(el) => { moveRefs.current.set(`${s.id}:down`, el); }} size="sm" variant="ghost" disabled={i === stops.length - 1} onClick={() => move(i, 'down')} aria-label={`Descer parada ${i + 1} (${s.label})`}>
                              Descer
                            </Button>
                            <Button size="sm" variant="ghost" onClick={() => { setStops(stops.filter((x) => x.id !== s.id)); setDirty(true); setAnnounce(`${s.label} removida da rota.`); }} aria-label={`Remover parada ${i + 1} (${s.label})`}>
                              Remover
                            </Button>
                          </div>
                        ) : null}
                      </li>
                    ))}
                  </ol>
                )}
              </div>
            </section>
            <button type="submit" hidden />
          </form>
        </div>
        <aside className="lf-detail-side" aria-label="Resumo e ações da rota">
          {detail ? (
            <section className="lf-panel" aria-labelledby="rota-resumo">
              <div className="lf-panel-header">
                <h2 id="rota-resumo">Resumo</h2>
              </div>
              <div className="lf-panel-body lf-stack-sm">
                <dl className="lf-route-metrics">
                  <div>
                    <dt>Tempo total</dt>
                    <dd>{formatMinutes(detail.totalMinutes)}</dd>
                  </div>
                  <div>
                    <dt>Retorno</dt>
                    <dd>
                      {formatMinutes(detail.returnTravelMinutes)}
                      {detail.returnTravelEstimated ? ' (estimado)' : ''}
                    </dd>
                  </div>
                  <div>
                    <dt>Pico de peso</dt>
                    <dd>{formatDecimal(detail.peakKg)} kg</dd>
                  </div>
                  <div>
                    <dt>Pico de volumes</dt>
                    <dd>{detail.peakVolumes}</dd>
                  </div>
                </dl>
                <p className="lf-hint">
                  Estimativa por distância em linha reta × fator {formatDecimal(detail.estimate.travelFactor)} a {formatDecimal(detail.estimate.travelSpeedKmh)} km/h. Não substitui as janelas.
                </p>
                {dirty ? <Alert tone="warning">Há alterações não salvas. Salve para recalcular a rota.</Alert> : null}
              </div>
            </section>
          ) : null}
          {validation ? (
            <section className="lf-panel" aria-labelledby="rota-validacao" aria-live="polite">
              <div className="lf-panel-header">
                <h2 id="rota-validacao">Validação</h2>
              </div>
              <div className="lf-panel-body lf-stack-sm">
                {validation.valid ? (
                  <Alert tone="success" title="Rota viável.">
                    {formatMinutes(validation.estimatedMinutes)} · pico {formatDecimal(validation.peakKg)} kg · {validation.peakVolumes} volume(s).
                  </Alert>
                ) : (
                  <Alert tone="danger" title={`${validation.errors.length} pendência(s) antes de publicar.`}>
                    <ul className="lf-issues">
                      {validation.errors.map((e, i) => (
                        <li key={i}>{issueText(e)}</li>
                      ))}
                    </ul>
                  </Alert>
                )}
              </div>
            </section>
          ) : null}
          <section className="lf-panel lf-actions-panel" aria-labelledby="rota-acoes">
            <div className="lf-panel-header">
              <h2 id="rota-acoes">Ações</h2>
            </div>
            <div className="lf-panel-body">
              {editable ? (
                <Button variant={dirty || !detail ? 'primary' : 'secondary'} onClick={submit} loading={save.isPending}>
                  {detail ? 'Salvar rascunho' : 'Criar rascunho'}
                </Button>
              ) : null}
              {can.validate ? (
                <Button variant="secondary" onClick={() => validate.mutate()} loading={validate.isPending} disabled={dirty}>
                  Validar
                </Button>
              ) : null}
              {can.publish ? (
                <Button variant={dirty ? 'secondary' : 'primary'} onClick={() => { command.reset(); setAction('publish'); }} disabled={dirty}>
                  Publicar
                </Button>
              ) : null}
              {can.manifest ? (
                <Button variant="primary" onClick={() => createManifest.mutate()} loading={createManifest.isPending}>
                  Criar romaneio
                </Button>
              ) : null}
              {detail?.manifestId && perms.has('romaneios.read') ? (
                <ButtonLink variant="secondary" to={`/admin/operacao/romaneios/${detail.manifestId}`}>
                  Abrir romaneio
                </ButtonLink>
              ) : null}
              {can.unpublish ? (
                <Button variant="danger" onClick={() => { command.reset(); setAction('unpublish'); }}>
                  Despublicar
                </Button>
              ) : null}
              {can.archive ? (
                <Button variant="danger" onClick={() => { command.reset(); setAction('archive'); }} disabled={dirty}>
                  Arquivar
                </Button>
              ) : null}
              {dirty && detail ? <p className="lf-hint">Salve as alterações para validar ou publicar.</p> : null}
              {!editable && !can.unpublish && !can.manifest ? <p className="lf-hint">Rota somente leitura na situação atual ou para o seu perfil.</p> : null}
            </div>
          </section>
        </aside>
      </div>
      {action === 'add' ? (
        <AddStopDialog
          branchId={header.branchId}
          shift={header.shift}
          used={stops.map((s) => s.targetId)}
          onClose={() => setAction(undefined)}
          onAdd={(rows) => {
            setStops([...stops, ...rows]);
            setDirty(true);
            setAction(undefined);
            setAnnounce(`${rows.length} parada(s) adicionada(s) ao fim da rota.`);
          }}
        />
      ) : null}
      {detail ? (
        <>
          <ConfirmDialog
            open={action === 'publish'}
            onCancel={() => setAction(undefined)}
            onConfirm={() => command.mutate({ kind: 'publish' })}
            title="Publicar rota"
            confirmLabel="Publicar e reservar"
            busy={command.isPending}
            error={command.error ? <MutationError error={command.error} onReload={reload} /> : undefined}
          >
            <p>
              A rota será validada no servidor. Viável, ela reserva <strong>{courierLabel(couriers.data, detail.courierId)}</strong>, o veículo{' '}
              <strong>{vehicleLabel(vehicles.data, detail.vehicleId)}</strong> e os volumes de {formatWindow(detail.window)}. Coletas da rota passam para o entregador.
            </p>
          </ConfirmDialog>
          <ConfirmDialog
            open={action === 'unpublish'}
            onCancel={() => setAction(undefined)}
            onConfirm={(reason) => command.mutate({ kind: 'unpublish', reason })}
            title="Despublicar rota"
            confirmLabel="Despublicar"
            danger
            requireReason
            busy={command.isPending}
            error={command.error ? <MutationError error={command.error} onReload={reload} /> : undefined}
          >
            <p>As reservas serão liberadas, as coletas voltam para agendadas e o romaneio ainda não liberado é cancelado. Após a saída, a despublicação é recusada.</p>
          </ConfirmDialog>
          <ConfirmDialog
            open={action === 'archive'}
            onCancel={() => setAction(undefined)}
            onConfirm={(reason) => command.mutate({ kind: 'archive', reason })}
            title="Arquivar rota"
            confirmLabel="Arquivar"
            danger
            requireReason
            busy={command.isPending}
            error={command.error ? <MutationError error={command.error} onReload={reload} /> : undefined}
          >
            <p>O rascunho deixa de aparecer no planejamento ativo. Esta ação não pode ser desfeita.</p>
          </ConfirmDialog>
        </>
      ) : null}
    </div>
  );
}

// ------------------------------------------------------------------------------------------------ adicionar parada

/** Escolha de alvos: encomendas aceitas, coletas agendadas ou depósito de retorno (mesma filial). */
function AddStopDialog({ branchId, shift, used, onClose, onAdd }: { branchId: Id; shift: WindowForm; used: Id[]; onClose: () => void; onAdd: (rows: StopRow[]) => void }) {
  const [kind, setKind] = useState<StopKind>('delivery');
  const [selected, setSelected] = useState<Id[]>([]);
  const [error, setError] = useState<string>();
  const demand = useDemand(branchId);
  const depots = useDepotOptions(branchId);
  const options: { id: Id; label: string; hint: string; start: string; end: string }[] =
    kind === 'delivery'
      ? (demand.shipments.data ?? []).filter((s) => !used.includes(s.id)).map((s) => ({ id: s.id, label: `${s.ref} · ${s.trackingCode}`, hint: `${s.destinationCity} · ${s.counts.expected} vol.`, start: shift.start, end: shift.end }))
      : kind === 'pickup'
        ? (demand.pickups.data ?? []).filter((p) => !used.includes(p.id)).map((p) => ({ id: p.id, label: p.ref, hint: `${p.originCity} · ${formatWindow(p.window)}`, start: toLocalInput(p.window.startAt), end: toLocalInput(p.window.endAt) }))
        : (depots.data ?? []).map((d) => ({ id: d.id, label: `${d.code} · ${d.name}`, hint: d.sortingLabel, start: shift.start, end: shift.end }));
  const loading = kind === 'delivery' ? demand.shipments.isPending : kind === 'pickup' ? demand.pickups.isPending : depots.isPending;
  const confirm = () => {
    if (selected.length === 0) {
      setError('Escolha ao menos um item.');
      return;
    }
    onAdd(
      options
        .filter((o) => selected.includes(o.id))
        .map((o) => ({ id: uuidv4(), kind, targetId: o.id, label: o.label, volumeIds: [], start: o.start, end: o.end, travel: '', service: kind === 'pickup' ? '10' : '5', lat: '', lng: '' })),
    );
  };
  return (
    <Dialog
      open
      onClose={onClose}
      variant="wide"
      title="Adicionar parada"
      description="Os itens entram no fim da sequência; reordene com Subir e Descer."
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>
            Cancelar
          </Button>
          <Button variant="primary" onClick={confirm}>
            Adicionar {selected.length > 0 ? `(${selected.length})` : ''}
          </Button>
        </>
      }
    >
      <div className="lf-stack">
        <SelectField
          label="Tipo de parada"
          value={kind}
          onChange={(e) => {
            setKind(e.target.value as StopKind);
            setSelected([]);
            setError(undefined);
          }}
          options={[
            { value: 'delivery', label: 'Entrega (encomenda aceita)' },
            { value: 'pickup', label: 'Coleta (agendada)' },
            { value: 'return', label: 'Retorno ao depósito' },
          ]}
        />
        <fieldset className="lf-fieldset">
          <legend>{kind === 'delivery' ? 'Encomendas aceitas' : kind === 'pickup' ? 'Coletas agendadas' : 'Depósitos da filial'}</legend>
          {error ? (
            <p className="lf-field-error" role="alert">
              {error}
            </p>
          ) : null}
          {loading ? (
            <LoadingState rows={2} />
          ) : options.length === 0 ? (
            <p className="lf-hint">Nenhum item disponível.</p>
          ) : (
            <div className="lf-check-grid">
              {options.map((o) => (
                <div key={o.id} className="lf-check-card">
                  <Checkbox label={o.label} hint={o.hint} checked={selected.includes(o.id)} onChange={(e) => setSelected(e.target.checked ? [...selected, o.id] : selected.filter((x) => x !== o.id))} />
                </div>
              ))}
            </div>
          )}
        </fieldset>
      </div>
    </Dialog>
  );
}

// ================================================================================================ TL-14-03

/** TL-14-03 · Resultado da roteirização (`/admin/operacao/roteirizacao/:id`): rotas propostas, recusas e aplicação. */
export function OptimizationPage() {
  const { id = '' } = useParams();
  const perms = usePermissions();
  const qc = useQueryClient();
  const toast = useToast();
  const [selected, setSelected] = useState<Id[]>();
  const [key, renewKey] = useIdempotencyKey();
  const [created, setCreated] = useState<RouteView[]>();
  const query = useQuery({
    queryKey: ['admin', 'optimizations', id],
    queryFn: ({ signal }) => optimizationsApi.get(id, signal),
    refetchInterval: (q) => (q.state.data && !['queued', 'running'].includes(q.state.data.state) ? false : 1500),
  });
  const branches = useBranches();
  const o = query.data;
  const { couriers, vehicles } = useFleetOptions(o?.branchId, !!o);
  const depots = useDepotOptions(o?.branchId);
  const apply = useMutation({
    mutationFn: ({ v, ids }: { v: OptimizationView; ids: Id[] }) => optimizationsApi.apply(v.id, v.version, ids, key),
    onSuccess: (routes) => {
      renewKey();
      setCreated(routes);
      setSelected([]);
      void qc.invalidateQueries({ queryKey: ['admin', 'optimizations', id] });
      void qc.invalidateQueries({ queryKey: LIST_KEY, exact: false });
      toast.success(`${routes.length} rascunho(s) criado(s).`);
    },
  });
  if (query.isPending) return <LoadingState rows={6} />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  const v = query.data;
  const pending = ['queued', 'running'].includes(v.state);
  const available = v.routes.filter((r) => !r.applied);
  const chosen = selected ?? available.map((r) => r.id);
  const canApply = perms.has('roteirizacao.edit') && v.state === 'completed';
  return (
    <div className="lf-page">
      <PageHeader
        title="Proposta de rotas"
        crumbs={[{ label: 'Operação' }, { label: 'Rotas', to: '/admin/operacao/rotas' }, { label: 'Proposta' }]}
        description={`${branchLabel(branches.data, v.branchId)} · ${formatDay(v.date)} · ${v.engineVersion} · política ${v.policyVersion}`}
      />
      {pending ? (
        <Alert tone="info" role="status" title="Processando a proposta.">
          O motor local está distribuindo as paradas. Esta página é atualizada ao concluir.
        </Alert>
      ) : v.state !== 'completed' ? (
        <Alert tone="danger" title="A roteirização não foi concluída.">
          Revise os dados de entrada e peça uma nova proposta. Detalhes em <Link to={`/admin/processamentos/${v.id}`}>Processamentos</Link>.
        </Alert>
      ) : (
        <p className="lf-hint">
          {v.routes.length} rota(s) proposta(s) · {v.unassigned.length} parada(s) não alocada(s)
          {v.durationMs != null ? ` · processada em ${(v.durationMs / 1000).toFixed(1).replace('.', ',')} s` : ''}. Aplicar cria rascunhos editáveis; nada é reservado até a publicação.
        </p>
      )}
      {created && created.length > 0 ? (
        <Alert tone="success" title="Rascunhos criados.">
          <ul className="lf-issues">
            {created.map((r) => (
              <li key={r.id}>
                <Link to={`/admin/operacao/rotas/${r.id}`}>
                  {courierLabel(couriers.data, r.courierId)} · {r.stopsCount} parada(s)
                </Link>
              </li>
            ))}
          </ul>
        </Alert>
      ) : null}
      {apply.error ? <MutationError error={apply.error} onReload={() => void query.refetch()} /> : null}
      {v.state === 'completed' ? (
        <div className="lf-detail">
          <div className="lf-detail-main">
            {v.routes.length === 0 ? <Alert tone="warning">Nenhuma rota pôde ser montada com os recursos informados.</Alert> : null}
            {v.routes.map((r, i) => (
              <section key={r.id} className="lf-panel" aria-labelledby={`proposta-${r.id}`}>
                <div className="lf-panel-header lf-row-between">
                  <h2 id={`proposta-${r.id}`}>
                    Rota {i + 1} · {courierLabel(couriers.data, r.resource.courierId)}
                  </h2>
                  {r.applied ? <StatusBadge label="Aplicada" tone="success" /> : null}
                </div>
                <div className="lf-panel-body lf-proposal">
                  {canApply && !r.applied ? (
                    <Checkbox label="Aplicar esta rota como rascunho" checked={chosen.includes(r.id)} onChange={(e) => setSelected(e.target.checked ? [...chosen, r.id] : chosen.filter((x) => x !== r.id))} />
                  ) : null}
                  <p>
                    {vehicleLabel(vehicles.data, r.resource.vehicleId)} · saída {depotLabel(depots.data, r.resource.startDepotId)} · {formatWindow(r.resource.window)}
                  </p>
                  <dl className="lf-route-metrics">
                    <div>
                      <dt>Paradas</dt>
                      <dd>{r.stops.length}</dd>
                    </div>
                    <div>
                      <dt>Tempo estimado</dt>
                      <dd>{formatMinutes(r.validation.estimatedMinutes)}</dd>
                    </div>
                    <div>
                      <dt>Pico de peso</dt>
                      <dd>{formatDecimal(r.validation.peakKg)} kg</dd>
                    </div>
                    <div>
                      <dt>Pico de volumes</dt>
                      <dd>{r.validation.peakVolumes}</dd>
                    </div>
                  </dl>
                  <ol>
                    {r.stops.map((s) => (
                      <li key={s.id}>
                        {stopKind[s.kind]} {shortId(s.targetId)} · janela {formatWindow(s.window)}
                        {s.eta ? ` · chegada estimada ${formatDateTime(s.eta)}` : ''}
                      </li>
                    ))}
                  </ol>
                </div>
              </section>
            ))}
          </div>
          <aside className="lf-detail-side" aria-label="Recusas e aplicação">
            <section className="lf-panel" aria-labelledby="proposta-recusas">
              <div className="lf-panel-header">
                <h2 id="proposta-recusas">Não alocadas ({v.unassigned.length})</h2>
              </div>
              <div className="lf-panel-body">
                {v.unassigned.length === 0 ? (
                  <p className="lf-hint">Todas as paradas foram alocadas.</p>
                ) : (
                  <ul className="lf-demand-list">
                    {v.unassigned.map((u) => (
                      <li key={u.stopId}>
                        <strong>{routingCodes[u.code] ?? u.code}</strong>
                        <span className="lf-muted">{u.detail}</span>
                      </li>
                    ))}
                  </ul>
                )}
              </div>
            </section>
            {canApply && available.length > 0 ? (
              <section className="lf-panel lf-actions-panel" aria-labelledby="proposta-acoes">
                <div className="lf-panel-header">
                  <h2 id="proposta-acoes">Aplicar</h2>
                </div>
                <div className="lf-panel-body">
                  <Button variant="primary" onClick={() => apply.mutate({ v, ids: chosen })} loading={apply.isPending} disabled={chosen.length === 0}>
                    Aplicar {chosen.length} rota(s) como rascunho
                  </Button>
                  <p className="lf-hint">Se pedidos, volumes ou recursos mudaram desde a proposta, a aplicação é recusada; gere outra proposta.</p>
                </div>
              </section>
            ) : null}
          </aside>
        </div>
      ) : null}
    </div>
  );
}
