import { useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { clientExecutionApi, type ClientIncidentView, type ClientProofView, type ClientReverseView } from '../../api/entregas';
import { clientShipmentsApi } from '../../api/operacao';
import type { Address, Id } from '../../api/types';
import { usePermissions } from '../../auth/session';
import { Button, ButtonLink } from '../../components/Button';
import type { Column } from '../../components/DataTable';
import { Alert, ErrorState, LoadingState, StatusBadge } from '../../components/feedback';
import { Checkbox, ErrorSummary, SelectField, TextareaField } from '../../components/form';
import { FilterSelect, ListBody, PageHeader } from '../../components/Page';
import { Icon } from '../../components/Icon';
import { useToast } from '../../components/toast';
import { formatDateTime } from '../../lib/format';
import { useListParams } from '../../lib/listParams';
import { useFormErrors } from '../../lib/useFormErrors';
import { MutationError } from '../shared/common';
import { ActionDialog } from '../admin/operacao/common';
import { addressLabels, AddressFieldset, checkAddress, emptyAddr, formatAddress, toAddress } from '../admin/cadastros/shared';
import { checkWindow, defaultWindow, formatWindow, PublicTimeline, toWindow, useIdempotencyKey, WindowFields, type WindowForm } from '../operacao/shared';
import { correctionStatus, incidentStatus, options, proofKind, reverseKind, reverseStatus } from '../operacao/entregasShared';

/** PK-09 · portal do cliente: ocorrências publicadas, comprovantes publicados, reversa e solicitações. */

const KEY = ['client', 'execution'] as const;

// ================================================================================================ ocorrências

/** TL-17-03 · Ocorrências do cliente (`/cliente/ocorrencias`): somente mensagens publicadas. */
export function ClientIncidentsPage() {
  const list = useListParams(['status', 'needsAction'], { sort: '-occurredAt' });
  const query = useQuery({
    queryKey: [...KEY, 'incidents', list.page, list.pageSize, list.filters],
    queryFn: ({ signal }) =>
      clientExecutionApi.incidents({ page: list.page, pageSize: list.pageSize, status: list.filters.status, needsAction: list.filters.needsAction ? true : undefined }, signal),
    placeholderData: keepPreviousData,
  });
  const columns: Column<ClientIncidentView>[] = [
    { key: 'reason', header: 'Ocorrência', wrap: true, render: (i) => <Link to={`/cliente/ocorrencias/${i.id}`}>{i.publicReason}</Link> },
    { key: 'ref', header: 'Pedido', wrap: true, render: (i) => `${i.shipmentRef} · ${i.trackingCode}` },
    { key: 'occurred', header: 'Ocorrida em', muted: true, render: (i) => formatDateTime(i.occurredAt) },
    {
      key: 'status',
      header: 'Situação',
      wrap: true,
      render: (i) => (
        <span className="lf-row">
          <StatusBadge {...incidentStatus[i.status]} />
          {i.needsAction ? <StatusBadge label="Requer sua ação" tone="warning" /> : null}
        </span>
      ),
    },
  ];
  return (
    <div className="lf-page">
      <PageHeader title="Ocorrências" crumbs={[{ label: 'Operação' }, { label: 'Ocorrências' }]} count={query.data?.total} description="Situações publicadas pela transportadora sobre os seus pedidos." />
      <ListBody
        query={query}
        filters={
          <>
            <FilterSelect label="Situação" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={options(incidentStatus)} />
            <FilterSelect label="Ação" value={list.filters.needsAction ?? ''} onChange={(e) => list.update({ needsAction: e.target.value })} placeholder="Todas" options={[{ value: 'true', label: 'Requer minha ação' }]} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Ocorrências publicadas', columns, rowKey: (i) => i.id }}
        emptyTitle="Nenhuma ocorrência publicada."
        emptyText="Quando houver uma situação que precise da sua atenção, ela aparece aqui."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
    </div>
  );
}

/** TL-17-04 · detalhe da ocorrência publicada, com atalho para correção de endereço quando a ação é do cliente. */
export function ClientIncidentDetailPage() {
  const { id = '' } = useParams();
  const query = useQuery({ queryKey: [...KEY, 'incident', id], queryFn: ({ signal }) => clientExecutionApi.incident(id, signal) });
  if (query.isPending) return <LoadingState rows={5} />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  const i = query.data;
  return (
    <div className="lf-page">
      <PageHeader
        title={i.publicReason}
        crumbs={[{ label: 'Operação' }, { label: 'Ocorrências', to: '/cliente/ocorrencias' }, { label: i.trackingCode }]}
        description={
          <span className="lf-row">
            <StatusBadge {...incidentStatus[i.status]} />
            <span>
              Pedido <Link to={`/cliente/encomendas/${i.shipmentId}`}>{i.shipmentRef}</Link> · rastreio <span className="lf-code">{i.trackingCode}</span>
            </span>
          </span>
        }
      />
      <section className="lf-panel" aria-labelledby="ocorrencia-mensagem">
        <div className="lf-panel-header">
          <h2 id="ocorrencia-mensagem">Mensagem da transportadora</h2>
        </div>
        <div className="lf-panel-body lf-stack">
          <p>{i.publicMessage}</p>
          <p className="lf-hint">Ocorrida em {formatDateTime(i.occurredAt)}</p>
          {i.needsAction ? (
            <Alert tone="warning" title="Sua ação é necessária">
              Confira os dados do pedido e, se preciso, solicite a correção do endereço na tela do pedido.{' '}
              <Link to={`/cliente/encomendas/${i.shipmentId}`}>Abrir pedido</Link>
            </Alert>
          ) : null}
        </div>
      </section>
      <section className="lf-panel" aria-labelledby="ocorrencia-andamento">
        <div className="lf-panel-header">
          <h2 id="ocorrencia-andamento">Andamento</h2>
        </div>
        <div className="lf-panel-body">
          <PublicTimeline events={i.timeline} />
        </div>
      </section>
    </div>
  );
}

// ================================================================================================ comprovantes

/** TL-18-03 · Comprovantes publicados (`/cliente/comprovantes`), com PDF sem dados internos. */
export function ClientProofsPage() {
  const list = useListParams(['kind', 'shipmentId'], { sort: '-publishedAt' });
  const download = useMutation({ mutationFn: (p: ClientProofView) => clientExecutionApi.downloadProof(p) });
  const perms = usePermissions();
  const query = useQuery({
    queryKey: [...KEY, 'proofs', list.page, list.pageSize, list.filters],
    queryFn: ({ signal }) => clientExecutionApi.proofs({ page: list.page, pageSize: list.pageSize, kind: list.filters.kind, shipmentId: list.filters.shipmentId }, signal),
    placeholderData: keepPreviousData,
  });
  const columns: Column<ClientProofView>[] = [
    { key: 'ref', header: 'Pedido', wrap: true, render: (p) => <Link to={`/cliente/encomendas/${p.shipmentId}`}>{`${p.shipmentRef} · ${p.trackingCode}`}</Link> },
    { key: 'kind', header: 'Tipo', render: (p) => `${proofKind[p.kind]} · rev. ${p.revision}` },
    { key: 'occurred', header: 'Momento', muted: true, render: (p) => formatDateTime(p.occurredAt) },
    { key: 'published', header: 'Publicado em', muted: true, render: (p) => formatDateTime(p.publishedAt) },
    {
      key: 'pdf',
      header: 'PDF',
      render: (p) =>
        p.pdfAvailable && perms.has('comprovantes.download-client') ? (
          <Button size="sm" variant="secondary" onClick={() => download.mutate(p)} aria-label={`Baixar comprovante de ${p.shipmentRef}`}>
            <Icon name="download" />
            Baixar
          </Button>
        ) : (
          <span className="lf-hint">Indisponível</span>
        ),
    },
  ];
  return (
    <div className="lf-page">
      <PageHeader title="Comprovantes" crumbs={[{ label: 'Operação' }, { label: 'Comprovantes' }]} count={query.data?.total} description="Comprovantes de entrega e devolução publicados pela transportadora." />
      {download.error ? <MutationError error={download.error} /> : null}
      <ListBody
        query={query}
        filters={<FilterSelect label="Tipo" value={list.filters.kind ?? ''} onChange={(e) => list.update({ kind: e.target.value })} placeholder="Todos" options={options(proofKind)} />}
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Comprovantes publicados', columns, rowKey: (p) => p.id }}
        emptyTitle="Nenhum comprovante publicado."
        emptyText="Os comprovantes ficam disponíveis após a conferência da entrega."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
    </div>
  );
}

// ================================================================================================ reversa

/** TL-19-03 · Reentregas e devoluções do cliente (`/cliente/reversa`). */
export function ClientReversePage() {
  const perms = usePermissions();
  const list = useListParams(['status', 'kind'], { sort: '-createdAt' });
  const query = useQuery({
    queryKey: [...KEY, 'reverse', list.page, list.pageSize, list.filters],
    queryFn: ({ signal }) => clientExecutionApi.reverse({ page: list.page, pageSize: list.pageSize, status: list.filters.status, kind: list.filters.kind }, signal),
    placeholderData: keepPreviousData,
  });
  const columns: Column<ClientReverseView>[] = [
    { key: 'kind', header: 'Solicitação', wrap: true, render: (c) => <Link to={`/cliente/reversa/${c.id}`}>{`${reverseKind[c.kind]} · ${c.shipmentRef}`}</Link> },
    { key: 'tracking', header: 'Rastreio', render: (c) => <span className="lf-code">{c.trackingCode}</span> },
    { key: 'window', header: 'Janela', wrap: true, muted: true, render: (c) => formatWindow(c.window) },
    { key: 'status', header: 'Situação', render: (c) => <StatusBadge {...reverseStatus[c.status]} /> },
  ];
  const newButton = perms.has('reversa.request-client') ? (
    <ButtonLink variant="primary" to="/cliente/reentregas/nova">
      <Icon name="plus" />
      Solicitar reentrega
    </ButtonLink>
  ) : null;
  return (
    <div className="lf-page">
      <PageHeader title="Reentregas e devoluções" crumbs={[{ label: 'Operação' }, { label: 'Reentregas e devoluções' }]} count={query.data?.total} description="Acompanhe as novas tentativas e devoluções dos seus pedidos." actions={newButton} />
      <ListBody
        query={query}
        filters={
          <>
            <FilterSelect label="Tipo" value={list.filters.kind ?? ''} onChange={(e) => list.update({ kind: e.target.value })} placeholder="Todos" options={options(reverseKind)} />
            <FilterSelect label="Situação" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={options(reverseStatus)} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Reentregas e devoluções', columns, rowKey: (c) => c.id }}
        emptyTitle="Nenhuma solicitação."
        emptyText="Após uma tentativa sem sucesso, você pode pedir uma nova entrega."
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

/** TL-19-04 · detalhe público da reentrega ou devolução. */
export function ClientReverseDetailPage() {
  const { id = '' } = useParams();
  const query = useQuery({ queryKey: [...KEY, 'reverse', 'detail', id], queryFn: ({ signal }) => clientExecutionApi.reverseCase(id, signal) });
  if (query.isPending) return <LoadingState rows={5} />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  const c = query.data;
  return (
    <div className="lf-page">
      <PageHeader
        title={`${reverseKind[c.kind]} · ${c.shipmentRef}`}
        crumbs={[{ label: 'Operação' }, { label: 'Reentregas e devoluções', to: '/cliente/reversa' }, { label: c.trackingCode }]}
        description={
          <span className="lf-row">
            <StatusBadge {...reverseStatus[c.status]} />
            <span>
              Pedido <Link to={`/cliente/encomendas/${c.shipmentId}`}>{c.shipmentRef}</Link>
            </span>
          </span>
        }
      />
      <section className="lf-panel" aria-labelledby="reversa-resumo">
        <div className="lf-panel-header">
          <h2 id="reversa-resumo">Resumo</h2>
        </div>
        <div className="lf-panel-body">
          <dl className="lf-dl lf-dl--grid">
            <div>
              <dt>Motivo</dt>
              <dd>{c.publicReason}</dd>
            </div>
            <div>
              <dt>Janela</dt>
              <dd>{formatWindow(c.window)}</dd>
            </div>
            <div>
              <dt>Volumes</dt>
              <dd>
                {c.counts.resolved} concluído(s) de {c.counts.pending + c.counts.resolved}
              </dd>
            </div>
            {c.destinationCity ? (
              <div>
                <dt>Destino</dt>
                <dd>{c.destinationCity}</dd>
              </div>
            ) : null}
          </dl>
        </div>
      </section>
      <section className="lf-panel" aria-labelledby="reversa-andamento">
        <div className="lf-panel-header">
          <h2 id="reversa-andamento">Andamento</h2>
        </div>
        <div className="lf-panel-body">
          <PublicTimeline events={c.timeline} />
        </div>
      </section>
    </div>
  );
}

const REDELIVERY_LABELS = { shipmentId: 'Pedido', reason: 'Motivo', 'window.startAt': 'Janela: início', 'window.endAt': 'Janela: fim' };

/** TL-19-05 · nova reentrega pelo portal (até 48 h após a tentativa sem sucesso; volumes com insucesso vigente). */
export function ClientRedeliveryNewPage() {
  const [sp] = useSearchParams();
  const navigate = useNavigate();
  const toast = useToast();
  const qc = useQueryClient();
  const errors = useFormErrors('nova-reentrega', Object.keys(REDELIVERY_LABELS));
  const [key, renewKey] = useIdempotencyKey();
  const [shipmentId, setShipmentId] = useState(sp.get('shipmentId') ?? '');
  const [reason, setReason] = useState('');
  const [withWindow, setWithWindow] = useState(false);
  const [win, setWin] = useState<WindowForm>(() => defaultWindow(24, 4));
  const shipments = useQuery({
    queryKey: ['client', 'shipments', 'redelivery-options'],
    queryFn: ({ signal }) => clientShipmentsApi.list({ status: 'in-operation', pageSize: 100, sort: '-createdAt' }, signal),
    select: (p) => p.items,
  });
  const m = useMutation({
    mutationFn: () => clientExecutionApi.requestRedelivery({ shipmentId, volumeIds: [], reason: reason.trim(), window: withWindow ? toWindow(win) : null }, key),
    onSuccess: (c) => {
      renewKey();
      void qc.invalidateQueries({ queryKey: KEY });
      toast.success('Reentrega solicitada. A transportadora vai confirmar a nova janela.');
      void navigate(`/cliente/reversa/${c.id}`);
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e: Record<string, string> = withWindow ? checkWindow(win, 'window', { future: true }) : {};
    if (!shipmentId) e.shipmentId = 'Escolha o pedido.';
    if (!reason.trim()) e.reason = 'Conte o que mudou para a nova tentativa.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <div className="lf-page">
      <PageHeader title="Solicitar reentrega" crumbs={[{ label: 'Operação' }, { label: 'Reentregas e devoluções', to: '/cliente/reversa' }, { label: 'Nova reentrega' }]} description="Disponível por até 48 horas após uma tentativa de entrega sem sucesso." />
      <section className="lf-panel">
        <form className="lf-panel-body lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); submit(); }}>
          <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={REDELIVERY_LABELS} />
          <SelectField
            id={errors.id('shipmentId')}
            label="Pedido"
            required
            value={shipmentId}
            onChange={(e) => setShipmentId(e.target.value)}
            placeholder={shipments.isPending ? 'Carregando…' : 'Selecione'}
            options={[
              ...(shipments.data ?? []).map((s) => ({ value: s.id, label: `${s.ref} · ${s.trackingCode} · ${s.destinationCity}` })),
              ...(shipmentId && !shipments.data?.some((s) => s.id === shipmentId) ? [{ value: shipmentId, label: 'Pedido selecionado' }] : []),
            ]}
            hint="Todos os volumes com tentativa sem sucesso entram na reentrega."
            error={errors.error('shipmentId')}
          />
          <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
          <Checkbox label="Sugerir uma janela de entrega" checked={withWindow} onChange={(e) => setWithWindow(e.target.checked)} />
          {withWindow ? <WindowFields value={win} onChange={setWin} errors={errors} prefix="window" legend="Janela sugerida" /> : null}
          <div className="lf-row">
            <Button variant="secondary" onClick={() => void navigate(-1)} disabled={m.isPending}>
              Voltar
            </Button>
            <Button variant="primary" type="submit" loading={m.isPending}>
              Solicitar reentrega
            </Button>
          </div>
        </form>
      </section>
    </div>
  );
}

// ================================================================================================ painel no pedido

const CORRECTION_LABELS = { reason: 'Motivo', ...addressLabels('address', 'Novo endereço') };

function ClientCorrectionDialog({ shipmentId, onClose }: { shipmentId: Id; onClose: () => void }) {
  const toast = useToast();
  const qc = useQueryClient();
  const errors = useFormErrors('correcao-endereco', Object.keys(CORRECTION_LABELS));
  const [key, renewKey] = useIdempotencyKey();
  const [addr, setAddr] = useState<Address>(emptyAddr);
  const [reason, setReason] = useState('');
  const m = useMutation({
    mutationFn: () => clientExecutionApi.requestCorrection(shipmentId, { address: toAddress(addr), reason: reason.trim() }, key),
    onSuccess: () => {
      renewKey();
      void qc.invalidateQueries({ queryKey: KEY });
      toast.success('Correção enviada para análise da transportadora.');
      onClose();
    },
    onError: (e) => errors.fromError(e),
  });
  const submit = () => {
    const e = checkAddress(addr, 'address');
    if (!reason.trim()) e.reason = 'Explique a correção.';
    if (errors.setLocal(e)) m.mutate();
  };
  return (
    <ActionDialog title="Corrigir endereço de entrega" description="A alteração passa por análise e pode gerar ajuste de preço." confirm="Enviar correção" busy={m.isPending} onClose={onClose} onConfirm={submit} wide>
      <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={CORRECTION_LABELS} />
      <AddressFieldset value={addr} onChange={setAddr} errors={errors} prefix="address" legend="Novo endereço" />
      <TextareaField id={errors.id('reason')} label="Motivo" required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} error={errors.error('reason')} />
    </ActionDialog>
  );
}

/** Painel de pós-entrega no pedido do cliente: comprovantes, reentrega e correção de endereço. */
export function ClientShipmentAftercare({ shipmentId, active }: { shipmentId: Id; active: boolean }) {
  const perms = usePermissions();
  const [correcting, setCorrecting] = useState(false);
  const corrections = useQuery({
    queryKey: [...KEY, 'corrections', shipmentId],
    queryFn: ({ signal }) => clientExecutionApi.corrections(shipmentId, signal),
    enabled: perms.has('ocorrencias.read-corrections'),
  });
  const items = corrections.data?.items ?? [];
  const pending = items.some((c) => c.status === 'pending');
  const show = perms.any(['comprovantes.read-client', 'reversa.request-client', 'ocorrencias.request-client', 'ocorrencias.read-corrections']);
  if (!show) return null;
  return (
    <section className="lf-panel" aria-labelledby="pedido-pos-entrega">
      <div className="lf-panel-header">
        <h2 id="pedido-pos-entrega">Entrega e comprovantes</h2>
      </div>
      <div className="lf-panel-body lf-stack-sm">
        {perms.has('comprovantes.read-client') ? <Link to={`/cliente/comprovantes?shipmentId=${shipmentId}`}>Ver comprovantes publicados</Link> : null}
        {active && perms.has('reversa.request-client') ? <Link to={`/cliente/reentregas/nova?shipmentId=${shipmentId}`}>Solicitar reentrega</Link> : null}
        {items.map((c) => (
          <p key={c.id} className="lf-row">
            <StatusBadge {...correctionStatus[c.status]} />
            <span className="lf-hint">
              Correção para {formatAddress(c.proposedAddress)} · {formatDateTime(c.createdAt)}
            </span>
          </p>
        ))}
        {active && !pending && perms.has('ocorrencias.request-client') ? (
          <div>
            <Button size="sm" variant="secondary" onClick={() => setCorrecting(true)}>
              Corrigir endereço
            </Button>
          </div>
        ) : null}
      </div>
      {correcting ? <ClientCorrectionDialog shipmentId={shipmentId} onClose={() => setCorrecting(false)} /> : null}
    </section>
  );
}
