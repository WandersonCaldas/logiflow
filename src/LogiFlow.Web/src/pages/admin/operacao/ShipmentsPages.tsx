import { useEffect, useRef, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { jobsApi } from '../../../api/endpoints';
import { documentsApi, shipmentsApi, type DocumentKind, type DocumentView, type EventView, type ShipmentDetail, type ShipmentView, type VolumeView } from '../../../api/operacao';
import { pricingApi } from '../../../api/tarifas';
import { isApiError, isStale } from '../../../api/problem';
import type { Id, JobRef } from '../../../api/types';
import { usePermissions } from '../../../auth/session';
import { Button, ButtonLink } from '../../../components/Button'; // ButtonLink: PK-09
import { DataTable, type Column } from '../../../components/DataTable';
import { ConfirmDialog, Dialog } from '../../../components/Dialog';
import { Alert, ErrorState, LoadingState, StatusBadge } from '../../../components/feedback';
import { Checkbox, ErrorSummary, SelectField, TextareaField } from '../../../components/form';
import { FilterSearch, FilterSelect, ListBody, PageHeader } from '../../../components/Page';
import { Icon } from '../../../components/Icon';
import { useToast } from '../../../components/toast';
import { formatDateTime } from '../../../lib/format';
import { lookup } from '../../../lib/labels';
import { useDebouncedSearch, useListParams } from '../../../lib/listParams';
import { useFormErrors } from '../../../lib/useFormErrors';
import { MutationError } from '../../shared/common';
import { branchLabel, formatAddress, fromLocalInput, useBranches } from '../cadastros/shared';
import { formatMoney, partKindLabels } from '../financeiro/shared';
import {
  documentFormat,
  documentKind,
  documentStatus,
  flagLabels,
  formatVolumeSize,
  formatWindow,
  holderKind,
  serviceLabel,
  shortId,
  Timeline,
  toVolumes,
  trackingState,
  trackingStateOptions,
  useIdempotencyKey,
  useServiceOptions,
  volumeState,
} from '../../operacao/shared';
import { ShipmentForm } from '../../operacao/ShipmentForm';
import { ActionDialog, checkPrice, clientLabel, emptyPrice, exceptionAvailable, PriceFields, priceLabels, useClientOptions, type PriceForm } from './common';

const LIST_KEY = ['admin', 'shipments'] as const;
const detailKey = (id: Id) => [...LIST_KEY, 'detail', id] as const;

export function Flags({ flags }: { flags: string[] }) {
  if (flags.length === 0) return null;
  return (
    <span className="lf-flags">
      {flags.map((f) => (
        <StatusBadge key={f} {...lookup(flagLabels, f)} />
      ))}
    </span>
  );
}

// ------------------------------------------------------------------------------------------------ lista

/** TL-10-01 · Encomendas (`/admin/operacao/encomendas`). */
export function ShipmentsPage() {
  const perms = usePermissions();
  const list = useListParams(['status', 'branchId', 'clientId', 'serviceId'], { sort: '-createdAt' });
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const branches = useBranches();
  const clients = useClientOptions();
  const services = useServiceOptions('admin');
  const query = useQuery({
    queryKey: [...LIST_KEY, list.page, list.pageSize, list.sort, list.q, list.filters],
    queryFn: ({ signal }) =>
      shipmentsApi.list(
        {
          page: list.page,
          pageSize: list.pageSize,
          sort: list.sort,
          q: list.q,
          status: list.filters.status,
          branchId: list.filters.branchId,
          clientId: list.filters.clientId,
          serviceId: list.filters.serviceId,
        },
        signal,
      ),
    placeholderData: keepPreviousData,
  });
  const columns: Column<ShipmentView>[] = [
    {
      key: 'ref',
      header: 'Pedido',
      sortKey: 'ref',
      wrap: true,
      render: (s) => (
        <span className="lf-stack-sm">
          <Link to={`/admin/operacao/encomendas/${s.id}`}>{s.ref}</Link>
          <span className="lf-code lf-muted">{s.trackingCode}</span>
        </span>
      ),
    },
    { key: 'client', header: 'Cliente', wrap: true, render: (s) => clientLabel(clients.data, s.clientId) },
    { key: 'branch', header: 'Filial', render: (s) => branchLabel(branches.data, s.branchId) },
    { key: 'dest', header: 'Destino', wrap: true, render: (s) => s.destinationCity },
    { key: 'vol', header: 'Volumes', align: 'right', render: (s) => `${s.counts.delivered}/${s.counts.expected}` },
    { key: 'due', header: 'Prazo', sortKey: 'dueAt', muted: true, render: (s) => formatDateTime(s.dueAt) },
    {
      key: 'state',
      header: 'Situação',
      sortKey: 'trackingState',
      render: (s) => (
        <span className="lf-flags">
          <StatusBadge {...trackingState[s.trackingState]} />
          <Flags flags={s.flags} />
        </span>
      ),
    },
  ];
  const newButton = perms.has('encomendas.create') ? (
    <Link className="lf-btn lf-btn--primary" to="/admin/operacao/encomendas/nova">
      <Icon name="plus" />
      Nova encomenda
    </Link>
  ) : null;
  return (
    <div className="lf-page">
      <PageHeader title="Encomendas" crumbs={[{ label: 'Operação' }, { label: 'Encomendas' }]} count={query.data?.total} description="Pedidos de remessa, aceite com preço capturado, volumes, documentos e rastreamento." actions={newButton} />
      <ListBody
        query={query}
        search={<FilterSearch placeholder="Pedido, rastreio ou código de volume" value={search} onChange={setSearch} />}
        filters={
          <>
            <FilterSelect label="Situação" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={trackingStateOptions} />
            <FilterSelect label="Filial" value={list.filters.branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={(branches.data ?? []).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} />
            <FilterSelect label="Cliente" value={list.filters.clientId ?? ''} onChange={(e) => list.update({ clientId: e.target.value })} placeholder="Todos" options={(clients.data ?? []).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))} />
            <FilterSelect label="Serviço" value={list.filters.serviceId ?? ''} onChange={(e) => list.update({ serviceId: e.target.value })} placeholder="Todos" options={(services.data ?? []).map((s) => ({ value: s.id, label: s.code }))} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Encomendas', columns, rowKey: (s) => s.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhuma encomenda registrada."
        emptyText="Pedidos do portal do cliente e da operação aparecem aqui."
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

// ------------------------------------------------------------------------------------------------ nova

/** TL-10-02 · Nova encomenda (`/admin/operacao/encomendas/nova`). */
export function ShipmentNewPage() {
  const navigate = useNavigate();
  const qc = useQueryClient();
  const toast = useToast();
  const [key, renewKey] = useIdempotencyKey();
  const clients = useClientOptions();
  const branches = useBranches();
  const [clientId, setClientId] = useState('');
  const [branchId, setBranchId] = useState('');
  const client = clients.data?.find((c) => c.id === clientId);
  const m = useMutation({
    mutationFn: (v: { input: Parameters<typeof shipmentsApi.create>[0] }) => shipmentsApi.create(v.input, key),
  });
  return (
    <div className="lf-page">
      <PageHeader title="Nova encomenda" crumbs={[{ label: 'Operação' }, { label: 'Encomendas', to: '/admin/operacao/encomendas' }, { label: 'Nova' }]} description="O pedido fica solicitado até o aceite, que valida cobertura e captura o preço." />
      <section className="lf-panel">
        <div className="lf-panel-body">
          <ShipmentForm
            portal="admin"
            formId="encomenda"
            submitLabel="Registrar encomenda"
            busy={m.isPending}
            topLabels={{ clientId: 'Cliente', branchId: 'Filial' }}
            validateTop={() => {
              const e: Record<string, string> = {};
              if (!clientId) e.clientId = 'Escolha o cliente.';
              if (!branchId) e.branchId = 'Escolha a filial.';
              return e;
            }}
            top={(errors) => (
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
                  label="Filial comercial"
                  required
                  value={branchId}
                  onChange={(e) => setBranchId(e.target.value)}
                  placeholder="Selecione"
                  options={(branches.data ?? []).filter((b) => b.active && (!client || client.branchIds.includes(b.id))).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))}
                  error={errors.error('branchId')}
                />
              </div>
            )}
            onSubmit={(input, errors) =>
              m.mutate(
                { input: { ...input, clientId, branchId } },
                {
                  onSuccess: (s) => {
                    renewKey();
                    void qc.invalidateQueries({ queryKey: LIST_KEY });
                    toast.success(`Encomenda ${s.ref} registrada · rastreio ${s.trackingCode}.`);
                    void navigate(`/admin/operacao/encomendas/${s.id}`);
                  },
                  onError: (e) => errors.fromError(e),
                },
              )
            }
            onCancel={() => void navigate('/admin/operacao/encomendas')}
          />
        </div>
      </section>
    </div>
  );
}

// ------------------------------------------------------------------------------------------------ comandos

/** EP-10-05 · aceite: cotação apresentada (quando permitido), preço explícito do supervisor e exceção de cobertura. */
function AcceptShipmentDialog({ shipment, onClose, onReload }: { shipment: ShipmentDetail; onClose: () => void; onReload: () => void }) {
  const perms = usePermissions();
  const qc = useQueryClient();
  const toast = useToast();
  const errors = useFormErrors('aceite-encomenda', Object.keys(priceLabels));
  const [price, setPrice] = useState<PriceForm>(emptyPrice);
  const [allowException, setAllowException] = useState(false);
  const canQuote = perms.has('tarifas.quote');
  const quote = useQuery({
    queryKey: ['admin', 'shipments', 'accept-quote', shipment.id, shipment.version],
    queryFn: () =>
      pricingApi.quote({
        serviceId: shipment.serviceId,
        clientId: shipment.clientId,
        branchId: shipment.branchId,
        volumes: toVolumes(shipment.volumes),
        extraCodes: shipment.extraCodes,
      }),
    enabled: canQuote,
    retry: false,
  });
  const m = useMutation({
    mutationFn: () =>
      shipmentsApi.accept(shipment.id, shipment.version, {
        quoteId: !price.explicitPrice.trim() && quote.data ? quote.data.id : undefined,
        explicitPrice: price.explicitPrice.trim() || undefined,
        reason: price.reason.trim() || undefined,
        exception: price.exception ? { reason: price.exceptionReason.trim(), dueAt: fromLocalInput(price.exceptionDue) } : undefined,
      }),
    onSuccess: (d) => {
      toast.success(`Encomenda aceita. Prazo ${formatDateTime(d.dueAt)}.`);
      void qc.invalidateQueries({ queryKey: LIST_KEY });
      onClose();
    },
    onError: (e) => {
      if (exceptionAvailable(e)) setAllowException(true);
      if (isApiError(e) && e.status === 409 && !isStale(e)) void quote.refetch();
      if (!isStale(e)) errors.fromError(e);
    },
  });
  const submit = () => {
    if (errors.setLocal(checkPrice(price))) m.mutate();
  };
  return (
    <ActionDialog title="Aceitar encomenda" description={`${shipment.ref} · ${shipment.counts.expected} volume(s) · ${shipment.destinationCity}`} confirm="Aceitar e capturar preço" busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={priceLabels} />
      <MutationError error={isStale(m.error) ? m.error : null} onReload={onReload} />
      {canQuote ? (
        <section className="lf-stack-sm" aria-labelledby="aceite-cotacao" aria-live="polite">
          <h3 id="aceite-cotacao" className="lf-section-title">
            Preço pela tabela vigente
          </h3>
          {quote.isPending ? (
            <LoadingState rows={2} label="Calculando preço…" />
          ) : quote.isError ? (
            <Alert tone="warning">{isApiError(quote.error) && quote.error.code === 'TARIFA_AUSENTE' ? 'Não há tabela de preço vigente para este serviço, cliente e filial: o aceite será recusado sem preço explícito.' : 'Não foi possível calcular o preço agora. O servidor recalcula no aceite.'}</Alert>
          ) : (
            <>
              <p className="lf-quote-total">
                Total: <span data-testid="accept-quote-total">{formatMoney(quote.data.total)}</span>
              </p>
              <ul className="lf-hint">
                {quote.data.parts.map((p) => (
                  <li key={`${p.kind}-${p.code ?? p.label}`}>
                    {partKindLabels[p.kind] ?? p.label}: {formatMoney(p.amount)}
                  </li>
                ))}
              </ul>
              <p className="lf-hint">
                Tabela {quote.data.tariff.name} · versão {quote.data.tariff.revision}. Se a regra mudar até o aceite, o servidor recusa e mostra o valor atual.
              </p>
            </>
          )}
        </section>
      ) : (
        <p className="lf-hint">O preço é calculado pela tabela publicada vigente no momento do aceite e não muda depois.</p>
      )}
      <PriceFields value={price} onChange={setPrice} errors={errors} supervisor={perms.has('encomendas.accept') && perms.has('tarifas.adjust')} allowException={allowException} />
    </ActionDialog>
  );
}

/** Acompanha o processamento de emissão (202) até concluir e atualiza a lista de documentos. */
function useJobWatch(onDone: (status: string) => void) {
  const [job, setJob] = useState<JobRef>();
  const q = useQuery({
    queryKey: ['admin', 'jobs', 'watch', job?.id],
    queryFn: () => jobsApi.get('admin', job?.id ?? '', { pageSize: 25 }),
    enabled: !!job,
    refetchInterval: (query) => (query.state.data && !['queued', 'running'].includes(query.state.data.status) ? false : 1500),
  });
  const status = q.data?.status;
  const notified = useRef<string>(undefined);
  const done = useRef(onDone);
  useEffect(() => {
    done.current = onDone;
  });
  useEffect(() => {
    if (job && status && !['queued', 'running'].includes(status) && notified.current !== job.id) {
      notified.current = job.id;
      done.current(status);
    }
  }, [job, status]);
  return { job, setJob, status, detail: q.data };
}

const ISSUE_LABELS = { kind: 'Documento', volumeIds: 'Volumes', reason: 'Motivo da nova revisão' };

function IssueDialog({ shipment, kind, onClose, onQueued }: { shipment: ShipmentDetail; kind: DocumentKind; onClose: () => void; onQueued: (j: JobRef) => void }) {
  const errors = useFormErrors('emitir-documento', Object.keys(ISSUE_LABELS));
  const [volumeIds, setVolumeIds] = useState<Id[]>(() => shipment.volumes.map((v) => v.id));
  const [revision, setRevision] = useState(false);
  const [reason, setReason] = useState('');
  const m = useMutation({
    mutationFn: () =>
      documentsApi.issue(shipment.id, {
        kind,
        format: kind === 'waybill' ? 'a4' : 'label100x150',
        volumeIds: kind === 'label' && volumeIds.length !== shipment.volumes.length ? volumeIds : undefined,
        reason: revision ? reason.trim() : undefined,
      }),
    onSuccess: (j) => {
      onQueued(j);
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = {};
    if (kind === 'label' && volumeIds.length === 0) e.volumeIds = 'Escolha ao menos um volume.';
    if (revision && !reason.trim()) e.reason = 'Informe o motivo da nova revisão.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title={kind === 'waybill' ? 'Emitir minuta (A4)' : 'Emitir etiquetas (100 × 150 mm)'} description={`${shipment.ref} · ${shipment.trackingCode}`} confirm="Emitir" busy={m.isPending} onClose={onClose} onConfirm={submit}>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={ISSUE_LABELS} />
      {kind === 'label' ? (
        <fieldset className="lf-fieldset" id={errors.id('volumeIds')} tabIndex={-1}>
          <legend>Volumes</legend>
          <div className="lf-check-grid">
            {shipment.volumes.map((v) => (
              <div key={v.id} className="lf-check-card">
                <Checkbox label={`Volume ${v.ordinal}`} hint={v.code} checked={volumeIds.includes(v.id)} onChange={(e) => setVolumeIds(e.target.checked ? [...volumeIds, v.id] : volumeIds.filter((x) => x !== v.id))} />
              </div>
            ))}
          </div>
        </fieldset>
      ) : null}
      <Checkbox label="Gerar nova revisão (corrige o documento e substitui a via vigente)" hint="Sem marcar, a reimpressão devolve o mesmo documento, número e conteúdo." checked={revision} onChange={(e) => setRevision(e.target.checked)} />
      {revision ? <TextareaField id={errors.id('reason')} label="Motivo da nova revisão" required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} /> : null}
    </ActionDialog>
  );
}

// ------------------------------------------------------------------------------------------------ abas

type Tab = 'volumes' | 'events' | 'documents' | 'price';

function VolumesTab({ shipment }: { shipment: ShipmentDetail }) {
  const columns: Column<VolumeView>[] = [
    { key: 'ordinal', header: 'Nº', align: 'right', render: (v) => v.ordinal },
    { key: 'code', header: 'Código', wrap: true, render: (v) => <span className="lf-code">{v.code}</span> },
    { key: 'size', header: 'Peso e medidas', wrap: true, muted: true, render: formatVolumeSize },
    { key: 'state', header: 'Situação', render: (v) => <StatusBadge {...volumeState[v.state]} /> },
    { key: 'holder', header: 'Posse', wrap: true, render: (v) => holderKind[v.holder.kind] + (v.holder.locationLabel ? ` · ${v.holder.locationLabel}` : '') },
  ];
  return <DataTable caption="Volumes da encomenda" columns={columns} rows={shipment.volumes} rowKey={(v) => v.id} />;
}

function EventsTab({ shipment }: { shipment: ShipmentDetail }) {
  const q = useQuery({ queryKey: [...detailKey(shipment.id), 'events', shipment.version], queryFn: ({ signal }) => shipmentsApi.events(shipment.id, { pageSize: 100, sort: 'occurredAt' }, signal) });
  if (q.isPending) return <LoadingState rows={4} />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  return <Timeline events={q.data.items as EventView[]} />;
}

function DocumentsTab({ shipment, onIssue, watching }: { shipment: ShipmentDetail; onIssue?: (k: DocumentKind) => void; watching?: string }) {
  const perms = usePermissions();
  const [downloadError, setDownloadError] = useState<unknown>();
  const q = useQuery({ queryKey: [...detailKey(shipment.id), 'documents'], queryFn: ({ signal }) => documentsApi.list({ shipmentId: shipment.id, pageSize: 100, sort: '-createdAt' }, signal) });
  const canDownload = perms.has('minutas-etiquetas.download');
  const volumeOrdinal = (id: Id | null | undefined) => shipment.volumes.find((v) => v.id === id)?.ordinal;
  const columns: Column<DocumentView>[] = [
    { key: 'kind', header: 'Documento', render: (d) => `${documentKind[d.kind] ?? d.kind}${d.volumeId ? ` · volume ${volumeOrdinal(d.volumeId) ?? shortId(d.volumeId)}` : ''}` },
    { key: 'number', header: 'Número', wrap: true, render: (d) => <span className="lf-code">{d.number}</span> },
    { key: 'rev', header: 'Revisão', align: 'right', render: (d) => d.revision },
    { key: 'format', header: 'Formato', muted: true, render: (d) => documentFormat[d.format] ?? d.format },
    { key: 'status', header: 'Situação', render: (d) => <StatusBadge {...documentStatus[d.status]} /> },
    { key: 'issued', header: 'Emitido em', muted: true, render: (d) => formatDateTime(d.issuedAt) },
    {
      key: 'actions',
      header: 'Ações',
      hideHeader: true,
      actions: true,
      render: (d) =>
        canDownload && d.fileReady ? (
          <Button size="sm" variant="ghost" onClick={() => {
              setDownloadError(undefined);
              documentsApi.download(d).catch(setDownloadError);
            }}>
            <Icon name="download" />
            Baixar PDF<span className="lf-visually-hidden"> {documentKind[d.kind]} {d.number} revisão {d.revision}</span>
          </Button>
        ) : null,
    },
  ];
  return (
    <div className="lf-stack">
      {onIssue ? (
        <div className="lf-row">
          <Button variant="secondary" onClick={() => onIssue('waybill')}>
            <Icon name="printer" />
            Emitir minuta
          </Button>
          <Button variant="secondary" onClick={() => onIssue('label')}>
            <Icon name="printer" />
            Emitir etiquetas
          </Button>
        </div>
      ) : null}
      <MutationError error={downloadError} />
      {watching ? (
        <Alert tone="info" role="status">
          Emissão em processamento ({watching}). A lista é atualizada ao concluir.
        </Alert>
      ) : null}
      {q.isPending ? (
        <LoadingState rows={3} />
      ) : q.isError ? (
        <ErrorState error={q.error} onRetry={() => void q.refetch()} />
      ) : q.data.items.length === 0 ? (
        <p className="lf-hint">Nenhum documento emitido. Emita a minuta e as etiquetas após o aceite; o recolhimento exige etiqueta vigente.</p>
      ) : (
        <DataTable caption="Documentos operacionais" columns={columns} rows={q.data.items} rowKey={(d) => d.id} />
      )}
    </div>
  );
}

function PriceTab({ shipment }: { shipment: ShipmentDetail }) {
  const q = useQuery({ queryKey: [...detailKey(shipment.id), 'price', shipment.version], queryFn: ({ signal }) => pricingApi.shipmentPrice(shipment.id, signal), enabled: !!shipment.acceptedAt });
  if (!shipment.acceptedAt) return <p className="lf-hint">O preço é capturado no aceite.</p>;
  if (q.isPending) return <LoadingState rows={3} />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const s = q.data.snapshot;
  return (
    <div className="lf-stack">
      <p className="lf-quote-total">
        Total corrente: <span data-testid="shipment-price-total">{formatMoney(q.data.currentTotal)}</span>
      </p>
      <dl className="lf-dl">
        <dt>Capturado em</dt>
        <dd>{formatDateTime(s.acceptedAt)}</dd>
        <dt>Origem</dt>
        <dd>{s.tariffId ? `Tabela ${s.serviceCode} · versão ${s.tariffRevision}` : `Preço explícito${s.explicitReason ? ` · ${s.explicitReason}` : ''}`}</dd>
        <dt>Peso faturável</dt>
        <dd>{s.billableKg.replace('.', ',')} kg</dd>
        <dt>Faturado</dt>
        <dd>{q.data.invoiced ? 'Sim' : 'Não'}</dd>
      </dl>
      <DataTable
        caption="Composição do preço capturado"
        columns={[
          { key: 'label', header: 'Componente', wrap: true, render: (p) => partKindLabels[p.kind] ?? p.label },
          { key: 'amount', header: 'Valor', align: 'right', render: (p) => formatMoney(p.amount) },
        ]}
        rows={s.parts}
        rowKey={(p) => `${p.kind}-${p.code ?? p.label}`}
      />
      {q.data.adjustments.length ? (
        <DataTable
          caption="Ajustes registrados"
          columns={[
            { key: 'when', header: 'Data', render: (a) => formatDateTime(a.createdAt) },
            { key: 'reason', header: 'Motivo', wrap: true, render: (a) => a.reason },
            { key: 'amount', header: 'Valor', align: 'right', render: (a) => formatMoney(a.amount) },
          ]}
          rows={q.data.adjustments}
          rowKey={(a) => a.id}
        />
      ) : null}
      <p className="lf-hint">
        Ajustes são registrados no <Link to="/admin/financeiro/simulador">simulador</Link> com motivo e auditoria; o preço capturado não muda.
      </p>
    </div>
  );
}

// ------------------------------------------------------------------------------------------------ ficha

type Action = 'accept' | 'edit' | 'cancel' | DocumentKind;

/** TL-10-03 · Ficha da encomenda (`/admin/operacao/encomendas/:id`). */
export function ShipmentDetailPage() {
  const { id = '' } = useParams();
  const perms = usePermissions();
  const qc = useQueryClient();
  const toast = useToast();
  const [tab, setTab] = useState<Tab>('volumes');
  const [action, setAction] = useState<Action>();
  const [jobProblem, setJobProblem] = useState(false);
  const branches = useBranches();
  const clients = useClientOptions();
  const services = useServiceOptions('admin');
  const query = useQuery({ queryKey: detailKey(id), queryFn: ({ signal }) => shipmentsApi.get(id, signal) });
  const watch = useJobWatch((status) => {
    void qc.invalidateQueries({ queryKey: [...detailKey(id), 'documents'] });
    if (status === 'completed') toast.success('Documentos emitidos.');
    else setJobProblem(true);
  });
  const reload = () => {
    setAction(undefined);
    void qc.invalidateQueries({ queryKey: detailKey(id) });
  };
  const cancel = useMutation({
    mutationFn: ({ s, reason }: { s: ShipmentDetail; reason: string }) => shipmentsApi.cancel(s.id, s.version, reason),
    onSuccess: () => {
      toast.success('Encomenda cancelada.');
      void qc.invalidateQueries({ queryKey: LIST_KEY });
      setAction(undefined);
    },
  });
  const edit = useMutation({ mutationFn: ({ s, input }: { s: ShipmentDetail; input: Parameters<typeof shipmentsApi.patch>[2] }) => shipmentsApi.patch(s.id, s.version, input) });
  if (query.isPending) return <LoadingState rows={8} />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  const s = query.data;
  const anyCustody = s.volumes.some((v) => v.state !== 'no-custody');
  const can = {
    accept: perms.has('encomendas.accept') && s.trackingState === 'requested',
    edit: perms.has('encomendas.edit') && s.trackingState === 'requested',
    cancel: perms.has('encomendas.cancel') && ['requested', 'accepted'].includes(s.trackingState) && !anyCustody,
    issue: perms.has('minutas-etiquetas.issue') && !!s.acceptedAt && s.trackingState !== 'canceled',
  };
  const tabs: { id: Tab; label: string; visible: boolean }[] = [
    { id: 'volumes', label: `Volumes (${s.volumes.length})`, visible: true },
    { id: 'events', label: 'Eventos', visible: true },
    { id: 'documents', label: 'Documentos', visible: perms.has('minutas-etiquetas.read') },
    { id: 'price', label: 'Preço', visible: perms.has('tarifas.adjust') },
  ];
  const watching = watch.job && (!watch.status || ['queued', 'running'].includes(watch.status)) ? 'aguardando' : undefined;
  return (
    <div className="lf-page">
      <PageHeader
        title={`Encomenda ${s.ref}`}
        crumbs={[{ label: 'Operação' }, { label: 'Encomendas', to: '/admin/operacao/encomendas' }, { label: s.ref }]}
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
            {/* PK-09 · execução da entrega */}
            {perms.has('entregas.read') && s.acceptedAt ? (
              <ButtonLink variant="secondary" to={`/admin/operacao/entregas/${s.id}`}>
                Execução da entrega
              </ButtonLink>
            ) : null}
            <Button variant="secondary" onClick={() => window.print()}>
              <Icon name="printer" />
              Imprimir ficha
            </Button>
          </>
        }
      />
      <div className="lf-detail">
        <div className="lf-detail-main">
          <section className="lf-panel" aria-labelledby="encomenda-resumo">
            <div className="lf-panel-header">
              <h2 id="encomenda-resumo">Resumo</h2>
            </div>
            <div className="lf-panel-body lf-stack">
              <dl className="lf-dl lf-dl--grid">
                <div>
                  <dt>Cliente</dt>
                  <dd>{clientLabel(clients.data, s.clientId)}</dd>
                </div>
                <div>
                  <dt>Filial comercial</dt>
                  <dd>{branchLabel(branches.data, s.branchId)}</dd>
                </div>
                <div>
                  <dt>Serviço</dt>
                  <dd>{serviceLabel(services.data, s.serviceId)}</dd>
                </div>
                <div>
                  <dt>Janela desejada</dt>
                  <dd>{formatWindow(s.window)}</dd>
                </div>
                <div>
                  <dt>Aceita em</dt>
                  <dd>{formatDateTime(s.acceptedAt)}</dd>
                </div>
                <div>
                  <dt>Prazo</dt>
                  <dd>{formatDateTime(s.dueAt)}</dd>
                </div>
                <div>
                  <dt>Volumes</dt>
                  <dd>
                    {s.counts.expected} previstos · {s.counts.delivered} entregues · {s.counts.pending} pendentes
                  </dd>
                </div>
                <div>
                  <dt>Extras</dt>
                  <dd>{s.extraCodes.length ? s.extraCodes.join(', ') : '—'}</dd>
                </div>
                {s.pickupId ? (
                  <div>
                    <dt>Coleta</dt>
                    <dd>
                      <Link to={`/admin/operacao/coletas/${s.pickupId}`}>Abrir coleta vinculada</Link>
                    </dd>
                  </div>
                ) : null}
              </dl>
              <div className="lf-grid-2">
                <div className="lf-stack-sm">
                  <h3 className="lf-section-title">Remetente</h3>
                  <p>
                    <strong>{s.origin.name}</strong>
                    {s.origin.phone ? ` · ${s.origin.phone}` : ''}
                  </p>
                  <p className="lf-muted">{formatAddress(s.origin.address)}</p>
                </div>
                <div className="lf-stack-sm">
                  <h3 className="lf-section-title">Destinatário</h3>
                  <p>
                    <strong>{s.destination.name}</strong>
                    {s.destination.phone ? ` · ${s.destination.phone}` : ''}
                  </p>
                  <p className="lf-muted">{formatAddress(s.destination.address)}</p>
                </div>
              </div>
              {s.notes ? <p className="lf-muted">Observações: {s.notes}</p> : null}
            </div>
          </section>
          <section className="lf-panel" aria-label="Detalhes da encomenda">
            <div className="lf-panel-body lf-stack">
              <div className="lf-subtabs lf-no-print" role="tablist" aria-label="Seções da encomenda">
                {tabs
                  .filter((t) => t.visible)
                  .map((t) => (
                    <button key={t.id} type="button" role="tab" id={`encomenda-tab-${t.id}`} aria-controls={`encomenda-panel-${t.id}`} aria-selected={tab === t.id} onClick={() => setTab(t.id)}>
                      {t.label}
                    </button>
                  ))}
              </div>
              <div role="tabpanel" id={`encomenda-panel-${tab}`} aria-labelledby={`encomenda-tab-${tab}`}>
                {tab === 'volumes' ? <VolumesTab shipment={s} /> : null}
                {tab === 'events' ? <EventsTab shipment={s} /> : null}
                {tab === 'documents' ? (
                  <>
                    {jobProblem ? (
                      <Alert tone="danger" role="alert" title="Emissão com pendências.">
                        Alguns documentos não foram emitidos. Veja os itens em <Link to="/admin/processamentos">Processamentos</Link>.
                      </Alert>
                    ) : null}
                    <DocumentsTab shipment={s} onIssue={can.issue ? (k) => { setJobProblem(false); setAction(k); } : undefined} watching={watching} />
                  </>
                ) : null}
                {tab === 'price' ? <PriceTab shipment={s} /> : null}
              </div>
            </div>
          </section>
        </div>
        <aside className="lf-detail-side" aria-label="Ações da encomenda">
          {can.accept || can.edit || can.cancel || can.issue ? (
            <section className="lf-panel lf-actions-panel" aria-labelledby="encomenda-acoes">
              <div className="lf-panel-header">
                <h2 id="encomenda-acoes">Ações</h2>
              </div>
              <div className="lf-panel-body">
                {can.accept ? (
                  <Button variant="primary" onClick={() => setAction('accept')}>
                    Aceitar encomenda
                  </Button>
                ) : null}
                {can.issue ? (
                  <>
                    <Button variant="secondary" onClick={() => { setTab('documents'); setAction('waybill'); }}>
                      Emitir minuta
                    </Button>
                    <Button variant="secondary" onClick={() => { setTab('documents'); setAction('label'); }}>
                      Emitir etiquetas
                    </Button>
                  </>
                ) : null}
                {can.edit ? (
                  <Button variant="secondary" onClick={() => { edit.reset(); setAction('edit'); }}>
                    Alterar pedido
                  </Button>
                ) : null}
                {can.cancel ? (
                  <Button variant="danger" onClick={() => { cancel.reset(); setAction('cancel'); }}>
                    Cancelar encomenda
                  </Button>
                ) : null}
              </div>
            </section>
          ) : (
            <Alert tone="info">Nenhuma ação disponível para a situação atual ou para o seu perfil.</Alert>
          )}
          {s.flags.includes('coverage-exception') ? <Alert tone="warning" title="Exceção de cobertura">Atendimento fora da área autorizado por supervisor, com prazo combinado.</Alert> : null}
        </aside>
      </div>
      {action === 'accept' ? <AcceptShipmentDialog shipment={s} onClose={() => setAction(undefined)} onReload={reload} /> : null}
      {action === 'waybill' || action === 'label' ? <IssueDialog shipment={s} kind={action} onClose={() => setAction(undefined)} onQueued={(j) => watch.setJob(j)} /> : null}
      {action === 'edit' ? (
        <EditDialog
          shipment={s}
          busy={edit.isPending}
          error={edit.error}
          onReload={reload}
          onClose={() => setAction(undefined)}
          onSubmit={(input, errors) =>
            edit.mutate(
              { s, input },
              {
                onSuccess: () => {
                  toast.success('Pedido alterado.');
                  void qc.invalidateQueries({ queryKey: LIST_KEY });
                  setAction(undefined);
                },
                onError: (e) => !isStale(e) && errors.fromError(e),
              },
            )
          }
        />
      ) : null}
      <ConfirmDialog
        open={action === 'cancel'}
        onCancel={() => setAction(undefined)}
        onConfirm={(reason) => cancel.mutate({ s, reason })}
        title="Cancelar encomenda"
        confirmLabel="Cancelar encomenda"
        danger
        requireReason
        busy={cancel.isPending}
        error={cancel.error ? <MutationError error={cancel.error} onReload={reload} /> : undefined}
      >
        <p>
          A encomenda <strong>{s.ref}</strong> será cancelada. Reservas e documentos vigentes são invalidados e o prazo é encerrado. Com volume já em posse, o cancelamento é recusado.
        </p>
      </ConfirmDialog>
    </div>
  );
}

function EditDialog({
  shipment,
  busy,
  error,
  onReload,
  onClose,
  onSubmit,
}: {
  shipment: ShipmentDetail;
  busy: boolean;
  error: unknown;
  onReload: () => void;
  onClose: () => void;
  onSubmit: Parameters<typeof ShipmentForm>[0]['onSubmit'];
}) {
  return (
    <Dialog open onClose={onClose} title={`Alterar pedido ${shipment.ref}`} variant="wide" busy={busy} description="Alterações diretas são permitidas somente antes do aceite.">
      <ShipmentForm
        portal="admin"
        formId="alterar-encomenda"
        initial={shipment}
        submitLabel="Salvar alterações"
        busy={busy}
        general={<MutationError error={isStale(error) ? error : null} onReload={onReload} />}
        onSubmit={onSubmit}
        onCancel={onClose}
      />
    </Dialog>
  );
}
