import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { importsApi, type ImportDetail, type ImportKind, type ImportView } from '../../../api/importacoes';
import { usePermissions } from '../../../auth/session';
import type { Column } from '../../../components/DataTable';
import { StatusBadge } from '../../../components/feedback';
import { SelectField } from '../../../components/form';
import { FilterSearch, FilterSelect, ListBody, PageHeader } from '../../../components/Page';
import { useToast } from '../../../components/toast';
import { formatDateTime } from '../../../lib/format';
import { useDebouncedSearch, useListParams } from '../../../lib/listParams';
import { branchLabel, useBranches } from '../cadastros/shared';
import {
  ImportDetailBody,
  importKind,
  importsKey,
  importStatus,
  kindOptions,
  MOVING,
  periodFrom,
  periodOptions,
  statusOptions,
  TemplateButtons,
  UploadForm,
} from '../../importacoes/shared';
import { clientLabel, useClientOptions } from './common';

const LIST_KEY = importsKey('admin');

/** Envio administrativo: cliente, filial e tipo antes do modelo e do arquivo (TL-08-01). */
function UploadPanel() {
  const perms = usePermissions();
  const navigate = useNavigate();
  const toast = useToast();
  const qc = useQueryClient();
  const clients = useClientOptions();
  const branches = useBranches();
  const [clientId, setClientId] = useState('');
  const [branchId, setBranchId] = useState('');
  const [kind, setKind] = useState<ImportKind>('shipments');
  const client = clients.data?.find((c) => c.id === clientId);
  const canStart = perms.has('importacoes.start');
  const canModel = perms.has('importacoes.download-model');
  if (!canStart && !canModel) return null;
  return (
    <section className="lf-panel" aria-labelledby="import-novo">
      <div className="lf-panel-header">
        <h2 id="import-novo">Nova importação</h2>
        {canModel ? <TemplateButtons api={importsApi} kind={kind} /> : null}
      </div>
      <div className="lf-panel-body lf-stack">
        <div className="lf-grid-3">
          <SelectField label="Tipo" required value={kind} onChange={(e) => setKind(e.target.value as ImportKind)} options={kindOptions} />
          {canStart ? (
            <>
              <SelectField
                label="Cliente"
                required
                value={clientId}
                onChange={(e) => {
                  setClientId(e.target.value);
                  const c = clients.data?.find((x) => x.id === e.target.value);
                  setBranchId(c?.defaultBranchId ?? '');
                }}
                placeholder={clients.isPending ? 'Carregando…' : 'Selecione'}
                options={(clients.data ?? []).filter((c) => c.active).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))}
              />
              <SelectField
                label="Filial"
                required
                value={branchId}
                onChange={(e) => setBranchId(e.target.value)}
                placeholder="Selecione"
                options={(branches.data ?? []).filter((b) => b.active && (!client || client.branchIds.includes(b.id))).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))}
              />
            </>
          ) : null}
        </div>
        {canStart ? (
          <UploadForm
            api={importsApi}
            kind={kind}
            extra={{ clientId, branchId }}
            ready={!!clientId && !!branchId}
            notReady="Selecione o cliente e a filial antes de enviar."
            onStarted={(ref) => {
              toast.success('Arquivo recebido. A validação começou.');
              void qc.invalidateQueries({ queryKey: LIST_KEY });
              void navigate(`/admin/operacao/importacoes/${ref.importId}`);
            }}
          />
        ) : (
          <p className="lf-hint">Seu perfil pode baixar os modelos, mas não enviar arquivos.</p>
        )}
      </div>
    </section>
  );
}

/** TL-08-01 · Importações da empresa (`/admin/operacao/importacoes`). */
export function ImportsPage() {
  const list = useListParams(['status', 'kind', 'branchId', 'clientId', 'period'], { sort: '-createdAt' });
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const branches = useBranches();
  const clients = useClientOptions();
  const query = useQuery({
    queryKey: [...LIST_KEY, list.page, list.pageSize, list.sort, list.q, list.filters],
    queryFn: ({ signal }) =>
      importsApi.list(
        {
          page: list.page,
          pageSize: list.pageSize,
          sort: list.sort,
          q: list.q,
          status: list.filters.status,
          kind: list.filters.kind,
          branchId: list.filters.branchId,
          clientId: list.filters.clientId,
          from: periodFrom(list.filters.period),
        },
        signal,
      ),
    placeholderData: keepPreviousData,
    refetchInterval: (q) => (q.state.data?.items.some((i) => MOVING.has(i.status)) ? 5_000 : false),
  });
  const columns: Column<ImportView>[] = [
    { key: 'createdAt', header: 'Data', sortKey: 'createdAt', render: (i) => <Link to={`/admin/operacao/importacoes/${i.id}`}>{formatDateTime(i.createdAt)}</Link> },
    { key: 'client', header: 'Cliente', wrap: true, render: (i) => i.clientName ?? clientLabel(clients.data, i.clientId) },
    { key: 'branch', header: 'Filial', render: (i) => i.branchName ?? branchLabel(branches.data, i.branchId) },
    { key: 'actor', header: 'Autor', wrap: true, muted: true, render: (i) => `${i.actorName ?? '—'}${i.channel === 'client' ? ' (portal do cliente)' : ''}` },
    { key: 'kind', header: 'Modelo', sortKey: 'kind', wrap: true, render: (i) => `${importKind[i.kind]} · ${i.format.toUpperCase()} ${i.templateVersion}` },
    { key: 'file', header: 'Arquivo', wrap: true, muted: true, render: (i) => i.fileName },
    { key: 'status', header: 'Estado', sortKey: 'status', render: (i) => <StatusBadge {...importStatus[i.status]} /> },
    { key: 'counts', header: 'Válidas/erros', align: 'right', sortKey: 'total', render: (i) => `${i.valid}/${Math.max(0, i.total - i.valid)}` },
  ];
  return (
    <div className="lf-page">
      <PageHeader
        title="Importações"
        crumbs={[{ label: 'Operação' }, { label: 'Importações' }]}
        count={query.data?.total}
        description="Pedidos de encomenda e coleta em lote por planilha: prévia sem criar pedidos, confirmação e retentativa sem duplicar."
      />
      <UploadPanel />
      <ListBody
        query={query}
        search={<FilterSearch placeholder="Nome do arquivo" value={search} onChange={setSearch} />}
        filters={
          <>
            <FilterSelect label="Estado" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todos" options={statusOptions} />
            <FilterSelect label="Tipo" value={list.filters.kind ?? ''} onChange={(e) => list.update({ kind: e.target.value })} placeholder="Todos" options={kindOptions} />
            <FilterSelect label="Período" value={list.filters.period ?? ''} onChange={(e) => list.update({ period: e.target.value })} placeholder="Qualquer data" options={periodOptions} />
            <FilterSelect label="Filial" value={list.filters.branchId ?? ''} onChange={(e) => list.update({ branchId: e.target.value })} placeholder="Todas" options={(branches.data ?? []).map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} />
            <FilterSelect label="Cliente" value={list.filters.clientId ?? ''} onChange={(e) => list.update({ clientId: e.target.value })} placeholder="Todos" options={(clients.data ?? []).map((c) => ({ value: c.id, label: `${c.code} · ${c.name}` }))} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Importações', columns, rowKey: (i) => i.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhuma importação registrada."
        emptyText="Baixe o modelo, preencha e envie o arquivo para validar antes de criar os pedidos."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
    </div>
  );
}

/** TL-08-02 · Validação de importação (`/admin/operacao/importacoes/:id`). */
export function ImportDetailPage() {
  const { id = '' } = useParams();
  const perms = usePermissions();
  return (
    <ImportDetailBody
      api={importsApi}
      portal="admin"
      id={id}
      canApply={perms.has('importacoes.apply')}
      header={(raw) => {
        const d = raw as ImportDetail;
        return (
          <PageHeader
            title={`Importação de ${importKind[d.kind].toLowerCase()}`}
            crumbs={[{ label: 'Operação' }, { label: 'Importações', to: '/admin/operacao/importacoes' }, { label: d.fileName }]}
            description={
              <span className="lf-row">
                <StatusBadge {...importStatus[d.status]} />
                <span>
                  {d.clientName ?? d.clientId.slice(0, 8)} · {d.branchName ?? d.branchId.slice(0, 8)} · por {d.actorName ?? '—'}
                  {d.channel === 'client' ? ' no portal do cliente' : ''}
                </span>
              </span>
            }
          />
        );
      }}
    />
  );
}
