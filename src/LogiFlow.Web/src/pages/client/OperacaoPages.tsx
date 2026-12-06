import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { clientPickupsApi, clientShipmentsApi, type ClientPickupView, type ClientShipmentView } from '../../api/operacao';
import { useAuth, usePermissions } from '../../auth/session';
import { ConfirmDialog } from '../../components/Dialog';
import { Alert, ErrorState, LoadingState, StatusBadge } from '../../components/feedback';
import { ErrorSummary, SelectField, TextField, TextareaField } from '../../components/form';
import { FilterSearch, FilterSelect, ListBody, PageHeader } from '../../components/Page';
import { Button } from '../../components/Button';
import { Icon } from '../../components/Icon';
import { useToast } from '../../components/toast';
import { formatCep, formatDateTime } from '../../lib/format';
import { lookup } from '../../lib/labels';
import { useDebouncedSearch, useListParams } from '../../lib/listParams';
import { useFormErrors } from '../../lib/useFormErrors';
import { MutationError } from '../shared/common';
import { ClientShipmentAftercare } from './EntregasPages'; // PK-09
import { formatAddress } from '../admin/cadastros/shared';
import {
  checkContact,
  checkWindow,
  contactLabels,
  ContactFieldset,
  defaultWindow,
  emptyContact,
  flagLabels,
  formatWindow,
  pickupStatus,
  pickupStatusOptions,
  PublicTimeline,
  serviceLabel,
  toContact,
  toWindow,
  TrackingSteps,
  trackingState,
  trackingStateOptions,
  useIdempotencyKey,
  useServiceOptions,
  volumeState,
  WindowFields,
  type ContactForm,
  type WindowForm,
} from '../operacao/shared';
import { ShipmentForm } from '../operacao/ShipmentForm';

const SHIP_KEY = ['client', 'shipments'] as const;
const PICK_KEY = ['client', 'pickups'] as const;

function Flags({ flags }: { flags: string[] }) {
  return flags.length ? (
    <span className="lf-flags">
      {flags.map((f) => (
        <StatusBadge key={f} {...lookup(flagLabels, f)} />
      ))}
    </span>
  ) : null;
}

// ================================================================================================ encomendas

/** TL-10-04 · Meus pedidos (`/cliente/encomendas`): situação, prazo e rastreio. */
export function ClientShipmentsPage() {
  const perms = usePermissions();
  const list = useListParams(['status'], { sort: '-createdAt' });
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const query = useQuery({
    queryKey: [...SHIP_KEY, list.page, list.pageSize, list.sort, list.q, list.filters],
    queryFn: ({ signal }) => clientShipmentsApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, q: list.q, status: list.filters.status }, signal),
    placeholderData: keepPreviousData,
  });
  const newButton = perms.has('encomendas.create-client') ? (
    <Link className="lf-btn lf-btn--primary" to="/cliente/encomendas/nova">
      <Icon name="plus" />
      Novo pedido
    </Link>
  ) : null;
  return (
    <div className="lf-page">
      <PageHeader title="Pedidos de entrega" crumbs={[{ label: 'Operação' }, { label: 'Pedidos' }]} count={query.data?.total} description="Acompanhe a situação, o prazo e o rastreamento de cada pedido." actions={newButton} />
      <ListBody
        query={query}
        search={<FilterSearch placeholder="Pedido ou código de rastreio" value={search} onChange={setSearch} />}
        filters={<FilterSelect label="Situação" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={trackingStateOptions} />}
        activeFilters={Object.keys(list.filters).length}
        table={{
          caption: 'Pedidos de entrega',
          columns: [
            {
              key: 'ref',
              header: 'Pedido',
              sortKey: 'ref',
              wrap: true,
              render: (s: ClientShipmentView) => (
                <span className="lf-stack-sm">
                  <Link to={`/cliente/encomendas/${s.id}`}>{s.ref}</Link>
                  <span className="lf-code lf-muted">{s.trackingCode}</span>
                </span>
              ),
            },
            { key: 'dest', header: 'Destino', wrap: true, render: (s: ClientShipmentView) => s.destinationCity },
            { key: 'vol', header: 'Volumes', align: 'right', render: (s: ClientShipmentView) => `${s.counts.delivered}/${s.counts.expected}` },
            { key: 'due', header: 'Prazo', sortKey: 'dueAt', muted: true, render: (s: ClientShipmentView) => formatDateTime(s.dueAt) },
            {
              key: 'state',
              header: 'Situação',
              sortKey: 'trackingState',
              render: (s: ClientShipmentView) => (
                <span className="lf-flags">
                  <StatusBadge {...trackingState[s.trackingState]} />
                  <Flags flags={s.flags} />
                </span>
              ),
            },
          ],
          rowKey: (s: ClientShipmentView) => s.id,
          sort: list.sort,
          onSort: list.toggleSort,
        }}
        emptyTitle="Nenhum pedido ainda."
        emptyText="Crie um pedido de entrega para começar."
        emptyAction={newButton}
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
    </div>
  );
}

/** TL-10-05 · Novo pedido do cliente (`/cliente/encomendas/nova`): filial padrão inferida no servidor. */
export function ClientShipmentNewPage() {
  const navigate = useNavigate();
  const qc = useQueryClient();
  const toast = useToast();
  const [key, renewKey] = useIdempotencyKey();
  const m = useMutation({ mutationFn: (input: Parameters<typeof clientShipmentsApi.create>[0]) => clientShipmentsApi.create(input, key) });
  return (
    <div className="lf-page">
      <PageHeader title="Novo pedido de entrega" crumbs={[{ label: 'Operação' }, { label: 'Pedidos', to: '/cliente/encomendas' }, { label: 'Novo' }]} description="O pedido é analisado pela transportadora, que confirma a cobertura, o prazo e o preço no aceite." />
      <section className="lf-panel">
        <div className="lf-panel-body">
          <ShipmentForm
            portal="client"
            formId="pedido"
            submitLabel="Enviar pedido"
            busy={m.isPending}
            onSubmit={(input, errors) =>
              m.mutate(input, {
                onSuccess: (s) => {
                  renewKey();
                  void qc.invalidateQueries({ queryKey: SHIP_KEY });
                  toast.success(`Pedido ${s.ref} enviado · rastreio ${s.trackingCode}.`);
                  void navigate(`/cliente/encomendas/${s.id}`);
                },
                onError: (e) => errors.fromError(e),
              })
            }
            onCancel={() => void navigate('/cliente/encomendas')}
          />
        </div>
      </section>
    </div>
  );
}

/** TL-10-06 · Rastreamento do pedido (`/cliente/encomendas/:id`) com comprovante para impressão. */
export function ClientShipmentDetailPage() {
  const { id = '' } = useParams();
  const qc = useQueryClient();
  const toast = useToast();
  const auth = useAuth();
  const services = useServiceOptions('client');
  const [canceling, setCanceling] = useState(false);
  const query = useQuery({ queryKey: [...SHIP_KEY, 'detail', id], queryFn: ({ signal }) => clientShipmentsApi.get(id, signal) });
  const events = useQuery({
    queryKey: [...SHIP_KEY, 'detail', id, 'events', query.data?.version],
    queryFn: ({ signal }) => clientShipmentsApi.events(id, { pageSize: 100 }, signal),
    enabled: !!query.data,
  });
  const cancel = useMutation({
    mutationFn: ({ version, reason }: { version: number; reason: string }) => clientShipmentsApi.cancel(id, version, reason),
    onSuccess: () => {
      toast.success('Pedido cancelado.');
      setCanceling(false);
      void qc.invalidateQueries({ queryKey: SHIP_KEY });
    },
  });
  if (query.isPending) return <LoadingState rows={8} />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  const s = query.data;
  const d = s.destination;
  const clientName = auth.context?.clientName ?? '';
  return (
    <div className="lf-page">
      <PageHeader
        title={`Pedido ${s.ref}`}
        crumbs={[{ label: 'Operação' }, { label: 'Pedidos', to: '/cliente/encomendas' }, { label: s.ref }]}
        description={
          <span className="lf-row">
            <StatusBadge {...trackingState[s.trackingState]} />
            <Flags flags={s.flags} />
            <span>
              Rastreio <span className="lf-code">{s.trackingCode}</span>
            </span>
          </span>
        }
        actions={
          <>
            <Button variant="secondary" onClick={() => window.print()}>
              <Icon name="printer" />
              Imprimir comprovante
            </Button>
            {s.eligibleActions.includes('cancel') ? (
              <Button variant="danger" onClick={() => { cancel.reset(); setCanceling(true); }}>
                Cancelar pedido
              </Button>
            ) : null}
          </>
        }
      />
      <p className="lf-print-only">
        {clientName ? `${clientName} · ` : ''}Comprovante emitido em {formatDateTime(new Date().toISOString())}. Documento sem valor fiscal.
      </p>
      <section className="lf-panel" aria-labelledby="pedido-etapas">
        <div className="lf-panel-header">
          <h2 id="pedido-etapas">Andamento</h2>
        </div>
        <div className="lf-panel-body">
          <TrackingSteps state={s.trackingState} />
        </div>
      </section>
      <div className="lf-detail">
        <div className="lf-detail-main">
          <section className="lf-panel" aria-labelledby="pedido-rastreio">
            <div className="lf-panel-header">
              <h2 id="pedido-rastreio">Rastreamento</h2>
            </div>
            <div className="lf-panel-body">
              {events.isPending ? <LoadingState rows={3} /> : events.isError ? <ErrorState error={events.error} onRetry={() => void events.refetch()} /> : <PublicTimeline events={events.data.items} />}
            </div>
          </section>
        </div>
        <div className="lf-detail-side">
          <section className="lf-panel" aria-labelledby="pedido-resumo">
            <div className="lf-panel-header">
              <h2 id="pedido-resumo">Resumo</h2>
            </div>
            <div className="lf-panel-body">
              <dl className="lf-dl">
                <dt>Serviço</dt>
                <dd>{serviceLabel(services.data, s.serviceId)}</dd>
                <dt>Criado em</dt>
                <dd>{formatDateTime(s.createdAt)}</dd>
                <dt>Aceito em</dt>
                <dd>{formatDateTime(s.acceptedAt)}</dd>
                <dt>Prazo</dt>
                <dd>{formatDateTime(s.dueAt)}</dd>
                <dt>Janela</dt>
                <dd>{formatWindow(s.window)}</dd>
                <dt>Destino</dt>
                <dd>
                  {d.street}, {d.number}
                  {d.complement ? ` ${d.complement}` : ''} · {d.district} · {d.municipality}/{d.uf} · {formatCep(d.cep)}
                </dd>
              </dl>
            </div>
          </section>
          <section className="lf-panel" aria-labelledby="pedido-volumes">
            <div className="lf-panel-header">
              <h2 id="pedido-volumes">Volumes ({s.volumes.length})</h2>
            </div>
            <ul className="lf-panel-body lf-scan-history">
              {s.volumes.map((v) => (
                <li key={v.ordinal}>
                  <span>Volume {v.ordinal}</span>
                  <StatusBadge {...volumeState[v.state]} />
                </li>
              ))}
            </ul>
          </section>
          {/* PK-09 · pós-entrega */}
          <ClientShipmentAftercare shipmentId={s.id} active={s.trackingState === 'accepted' || s.trackingState === 'in-operation'} />
        </div>
      </div>
      <ConfirmDialog
        open={canceling}
        onCancel={() => setCanceling(false)}
        onConfirm={(reason) => cancel.mutate({ version: s.version, reason })}
        title="Cancelar pedido"
        confirmLabel="Cancelar pedido"
        danger
        requireReason
        busy={cancel.isPending}
        error={cancel.error ? <MutationError error={cancel.error} onReload={() => { setCanceling(false); void query.refetch(); }} /> : undefined}
      >
        <p>
          O pedido <strong>{s.ref}</strong> ainda não foi aceito e será cancelado. Depois do aceite, o cancelamento é feito pela transportadora.
        </p>
      </ConfirmDialog>
    </div>
  );
}

// ================================================================================================ coletas

/** TL-09-03 · Coletas do cliente (`/cliente/coletas`). */
export function ClientPickupsPage() {
  const perms = usePermissions();
  const list = useListParams(['status'], { sort: '-createdAt' });
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const query = useQuery({
    queryKey: [...PICK_KEY, list.page, list.pageSize, list.sort, list.q, list.filters],
    queryFn: ({ signal }) => clientPickupsApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, q: list.q, status: list.filters.status }, signal),
    placeholderData: keepPreviousData,
  });
  const newButton = perms.has('coletas.create-client') ? (
    <Link className="lf-btn lf-btn--primary" to="/cliente/coletas/nova">
      <Icon name="plus" />
      Solicitar coleta
    </Link>
  ) : null;
  return (
    <div className="lf-page">
      <PageHeader title="Coletas" crumbs={[{ label: 'Operação' }, { label: 'Coletas' }]} count={query.data?.total} description="Solicite a retirada dos volumes no seu endereço e acompanhe o agendamento." actions={newButton} />
      <ListBody
        query={query}
        search={<FilterSearch placeholder="Referência" value={search} onChange={setSearch} />}
        filters={<FilterSelect label="Situação" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={pickupStatusOptions} />}
        activeFilters={Object.keys(list.filters).length}
        table={{
          caption: 'Coletas',
          columns: [
            { key: 'ref', header: 'Referência', sortKey: 'ref', wrap: true, render: (p: ClientPickupView) => <Link to={`/cliente/coletas/${p.id}`}>{p.ref}</Link> },
            { key: 'city', header: 'Origem', wrap: true, render: (p: ClientPickupView) => p.originCity },
            { key: 'window', header: 'Janela', sortKey: 'windowStart', wrap: true, muted: true, render: (p: ClientPickupView) => formatWindow(p.window) },
            { key: 'expected', header: 'Volumes', align: 'right', render: (p: ClientPickupView) => p.expectedVolumes },
            { key: 'status', header: 'Situação', sortKey: 'status', render: (p: ClientPickupView) => <StatusBadge {...pickupStatus[p.status]} /> },
          ],
          rowKey: (p: ClientPickupView) => p.id,
          sort: list.sort,
          onSort: list.toggleSort,
        }}
        emptyTitle="Nenhuma coleta solicitada."
        emptyAction={newButton}
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
    </div>
  );
}

const PICKUP_LABELS: Record<string, string> = {
  ref: 'Referência',
  serviceId: 'Serviço',
  expectedVolumes: 'Volumes previstos',
  notes: 'Observações',
  'window.startAt': 'Janela: início',
  'window.endAt': 'Janela: fim',
  ...contactLabels('origin', 'Local de coleta'),
};

/** TL-09-04 · Solicitar coleta (`/cliente/coletas/nova`). */
export function ClientPickupNewPage() {
  const navigate = useNavigate();
  const qc = useQueryClient();
  const toast = useToast();
  const services = useServiceOptions('client');
  const errors = useFormErrors('solicitar-coleta', Object.keys(PICKUP_LABELS));
  const [key, renewKey] = useIdempotencyKey();
  const [ref, setRef] = useState('');
  const [serviceId, setServiceId] = useState('');
  const [expected, setExpected] = useState('1');
  const [notes, setNotes] = useState('');
  const [origin, setOrigin] = useState<ContactForm>(emptyContact);
  const [win, setWin] = useState<WindowForm>(() => defaultWindow(24, 4));
  const m = useMutation({
    mutationFn: () => clientPickupsApi.create({ ref: ref.trim(), serviceId, expectedVolumes: Number(expected), notes: notes.trim() || undefined, origin: toContact(origin), window: toWindow(win) }, key),
    onSuccess: (p) => {
      renewKey();
      void qc.invalidateQueries({ queryKey: PICK_KEY });
      toast.success(`Coleta ${p.ref} solicitada. Avisaremos o agendamento.`);
      void navigate(`/cliente/coletas/${p.id}`);
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = { ...checkContact(origin, 'origin'), ...checkWindow(win, 'window', { future: true }) };
    if (!ref.trim()) e.ref = 'Informe a referência da coleta.';
    if (!serviceId) e.serviceId = 'Escolha o serviço.';
    const n = Number(expected);
    if (!Number.isInteger(n) || n < 1 || n > 1000) e.expectedVolumes = 'Informe de 1 a 1.000 volumes.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <div className="lf-page">
      <PageHeader title="Solicitar coleta" crumbs={[{ label: 'Operação' }, { label: 'Coletas', to: '/cliente/coletas' }, { label: 'Nova' }]} description="Informe onde e quando retirar os volumes. A transportadora confirma o agendamento." />
      <section className="lf-panel">
        <div className="lf-panel-body">
          <form className="lf-stack" noValidate aria-label="Solicitar coleta" onSubmit={(e) => { e.preventDefault(); submit(); }}>
            <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={PICKUP_LABELS} />
            <div className="lf-grid-3">
              <TextField id={errors.id('ref')} label="Referência" required maxLength={100} value={ref} onChange={(e) => setRef(e.target.value)} error={errors.error('ref')} />
              <SelectField id={errors.id('serviceId')} label="Serviço" required value={serviceId} onChange={(e) => setServiceId(e.target.value)} placeholder={services.isPending ? 'Carregando…' : 'Selecione'} options={(services.data ?? []).map((s) => ({ value: s.id, label: `${s.code} · ${s.name}` }))} error={errors.error('serviceId')} />
              <TextField id={errors.id('expectedVolumes')} label="Volumes previstos" required inputMode="numeric" value={expected} onChange={(e) => setExpected(e.target.value.replace(/\D/g, '').slice(0, 4))} error={errors.error('expectedVolumes')} />
            </div>
            <ContactFieldset value={origin} onChange={setOrigin} errors={errors} prefix="origin" legend="Local de coleta" />
            <WindowFields value={win} onChange={setWin} errors={errors} prefix="window" legend="Janela para retirada" />
            <TextareaField id={errors.id('notes')} label="Observações" maxLength={1000} hint="Ponto de referência, portaria, horário de recebimento." value={notes} onChange={(e) => setNotes(e.target.value)} error={errors.error('notes')} />
            <div className="lf-row">
              <Button type="submit" variant="primary" loading={m.isPending}>
                Solicitar coleta
              </Button>
              <Button variant="secondary" onClick={() => void navigate('/cliente/coletas')} disabled={m.isPending}>
                Cancelar
              </Button>
            </div>
          </form>
        </div>
      </section>
    </div>
  );
}

/** TL-09-05 · Coleta do cliente (`/cliente/coletas/:id`): agendamento publicado e cancelamento antes do aceite. */
export function ClientPickupDetailPage() {
  const { id = '' } = useParams();
  const perms = usePermissions();
  const qc = useQueryClient();
  const toast = useToast();
  const services = useServiceOptions('client');
  const [canceling, setCanceling] = useState(false);
  const query = useQuery({ queryKey: [...PICK_KEY, 'detail', id], queryFn: ({ signal }) => clientPickupsApi.get(id, signal) });
  const cancel = useMutation({
    mutationFn: ({ version, reason }: { version: number; reason: string }) => clientPickupsApi.cancel(id, version, reason),
    onSuccess: () => {
      toast.success('Coleta cancelada.');
      setCanceling(false);
      void qc.invalidateQueries({ queryKey: PICK_KEY });
    },
  });
  if (query.isPending) return <LoadingState rows={6} />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  const p = query.data;
  const canCancel = perms.has('coletas.cancel-client') && p.status === 'requested';
  return (
    <div className="lf-page">
      <PageHeader
        title={`Coleta ${p.ref}`}
        crumbs={[{ label: 'Operação' }, { label: 'Coletas', to: '/cliente/coletas' }, { label: p.ref }]}
        description={<StatusBadge {...pickupStatus[p.status]} />}
        actions={
          canCancel ? (
            <Button variant="danger" onClick={() => { cancel.reset(); setCanceling(true); }}>
              Cancelar coleta
            </Button>
          ) : null
        }
      />
      {p.status === 'scheduled' || p.status === 'assigned' ? <Alert tone="info">Coleta agendada para {formatWindow(p.window)}. Após o agendamento, alterações são feitas pela transportadora.</Alert> : null}
      <div className="lf-detail">
        <div className="lf-detail-main">
          <section className="lf-panel" aria-labelledby="coleta-cliente-historico">
            <div className="lf-panel-header">
              <h2 id="coleta-cliente-historico">Acompanhamento</h2>
            </div>
            <div className="lf-panel-body">
              <PublicTimeline events={p.timeline} />
            </div>
          </section>
        </div>
        <div className="lf-detail-side">
          <section className="lf-panel" aria-labelledby="coleta-cliente-resumo">
            <div className="lf-panel-header">
              <h2 id="coleta-cliente-resumo">Resumo</h2>
            </div>
            <div className="lf-panel-body">
              <dl className="lf-dl">
                <dt>Serviço</dt>
                <dd>{serviceLabel(services.data, p.serviceId)}</dd>
                <dt>Janela</dt>
                <dd>{formatWindow(p.window)}</dd>
                <dt>Volumes</dt>
                <dd>{p.expectedVolumes}</dd>
                <dt>Local</dt>
                <dd>
                  {p.origin.name} · {formatAddress(p.origin.address)}
                </dd>
                {p.notes ? (
                  <>
                    <dt>Observações</dt>
                    <dd>{p.notes}</dd>
                  </>
                ) : null}
                <dt>Coletada em</dt>
                <dd>{formatDateTime(p.collectedAt)}</dd>
              </dl>
            </div>
          </section>
        </div>
      </div>
      <ConfirmDialog
        open={canceling}
        onCancel={() => setCanceling(false)}
        onConfirm={(reason) => cancel.mutate({ version: p.version, reason })}
        title="Cancelar coleta"
        confirmLabel="Cancelar coleta"
        danger
        requireReason
        busy={cancel.isPending}
        error={cancel.error ? <MutationError error={cancel.error} onReload={() => { setCanceling(false); void query.refetch(); }} /> : undefined}
      >
        <p>
          A coleta <strong>{p.ref}</strong> ainda não foi agendada e será cancelada.
        </p>
      </ConfirmDialog>
    </div>
  );
}
