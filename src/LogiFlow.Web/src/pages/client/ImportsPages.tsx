import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { clientImportsApi, type ClientImportView, type ImportKind } from '../../api/importacoes';
import { usePermissions } from '../../auth/session';
import type { Column } from '../../components/DataTable';
import { StatusBadge } from '../../components/feedback';
import { SelectField } from '../../components/form';
import { FilterSearch, FilterSelect, ListBody, PageHeader } from '../../components/Page';
import { useToast } from '../../components/toast';
import { formatDateTime } from '../../lib/format';
import { useDebouncedSearch, useListParams } from '../../lib/listParams';
import {
  ImportDetailBody,
  importKind,
  importsKey,
  importStatus,
  kindOptions,
  MAX_ROWS,
  MOVING,
  periodFrom,
  periodOptions,
  statusOptions,
  TemplateButtons,
  UploadForm,
} from '../importacoes/shared';

const LIST_KEY = importsKey('client');

/** Orientações do preenchimento (painel lateral do assistente). */
function Guide() {
  return (
    <aside className="lf-panel lf-import-guide" aria-labelledby="import-guia">
      <div className="lf-panel-header">
        <h2 id="import-guia">Como preencher</h2>
      </div>
      <div className="lf-panel-body lf-stack-sm">
        <ul>
          <li>Use o modelo baixado aqui: mantenha os nomes das colunas (a ordem pode mudar).</li>
          <li>Encomenda com vários volumes: repita a referência em uma linha por volume, com índices 1, 2, 3…</li>
          <li>Os dados de remetente e destinatário devem ser iguais em todas as linhas do mesmo pedido.</li>
          <li>Datas com fuso, por exemplo 2026-12-10T08:00:00-03:00. Decimais com vírgula ou ponto.</li>
          <li>Até {MAX_ROWS.toLocaleString('pt-BR')} linhas por arquivo, sem fórmulas nem células mescladas.</li>
          <li>A validação não cria pedidos: você confere a prévia e só então aplica.</li>
        </ul>
      </div>
    </aside>
  );
}

/** Assistente: 1 baixar modelo, 2 selecionar arquivo, 3 validar. A filial é a padrão do contrato. */
function Wizard() {
  const perms = usePermissions();
  const navigate = useNavigate();
  const toast = useToast();
  const qc = useQueryClient();
  const [kind, setKind] = useState<ImportKind>('shipments');
  const canStart = perms.has('importacoes.start-client');
  const canModel = perms.has('importacoes.download-client-model');
  if (!canStart && !canModel) return null;
  return (
    <section className="lf-panel" aria-labelledby="import-assistente">
      <div className="lf-panel-header">
        <h2 id="import-assistente">Importar planilha</h2>
      </div>
      <div className="lf-panel-body lf-stack">
        <SelectField label="O que você vai importar?" required value={kind} onChange={(e) => setKind(e.target.value as ImportKind)} options={kindOptions} fieldClassName="lf-import-filter" />
        <ol className="lf-import-steps">
          <li className="lf-import-step">
            <h3 className="lf-import-step-title">
              <span className="lf-import-step-number" aria-hidden="true">1</span> Baixe o modelo
            </h3>
            {canModel ? <TemplateButtons api={clientImportsApi} kind={kind} /> : <p className="lf-hint">Peça o modelo a quem administra a conta.</p>}
            <p className="lf-hint">Cada coluna traz uma explicação no cabeçalho do XLSX.</p>
          </li>
          <li className="lf-import-step">
            <h3 className="lf-import-step-title">
              <span className="lf-import-step-number" aria-hidden="true">2</span> Preencha e selecione
            </h3>
            <p className="lf-hint">Salve como XLSX ou CSV (UTF-8, separado por ponto e vírgula).</p>
          </li>
          <li className="lf-import-step">
            <h3 className="lf-import-step-title">
              <span className="lf-import-step-number" aria-hidden="true">3</span> Valide a prévia
            </h3>
            <p className="lf-hint">Você vê os erros por linha e coluna antes de criar qualquer pedido.</p>
          </li>
        </ol>
        {canStart ? (
          <UploadForm
            api={clientImportsApi}
            kind={kind}
            onStarted={(ref) => {
              toast.success('Arquivo recebido. A validação começou.');
              void qc.invalidateQueries({ queryKey: LIST_KEY });
              void navigate(`/cliente/importacoes/${ref.importId}`);
            }}
          />
        ) : null}
      </div>
    </section>
  );
}

/** TL-08-03 · Importar planilha (`/cliente/importacoes`): assistente e histórico do cliente. */
export function ClientImportsPage() {
  const list = useListParams(['status', 'kind', 'period'], { sort: '-createdAt' });
  const [search, setSearch] = useDebouncedSearch(list.rawQ, (q) => list.update({ q }));
  const query = useQuery({
    queryKey: [...LIST_KEY, list.page, list.pageSize, list.sort, list.q, list.filters],
    queryFn: ({ signal }) =>
      clientImportsApi.list(
        { page: list.page, pageSize: list.pageSize, sort: list.sort, q: list.q, status: list.filters.status, kind: list.filters.kind, from: periodFrom(list.filters.period) },
        signal,
      ),
    placeholderData: keepPreviousData,
    refetchInterval: (q) => (q.state.data?.items.some((i) => MOVING.has(i.status)) ? 5_000 : false),
  });
  const columns: Column<ClientImportView>[] = [
    { key: 'createdAt', header: 'Data', sortKey: 'createdAt', render: (i) => <Link to={`/cliente/importacoes/${i.id}`}>{formatDateTime(i.createdAt)}</Link> },
    { key: 'kind', header: 'Tipo', sortKey: 'kind', render: (i) => importKind[i.kind] },
    { key: 'file', header: 'Arquivo', wrap: true, muted: true, render: (i) => i.fileName },
    { key: 'status', header: 'Situação', sortKey: 'status', render: (i) => <StatusBadge {...importStatus[i.status]} /> },
    { key: 'counts', header: 'Válidas/erros', align: 'right', render: (i) => `${i.valid}/${Math.max(0, i.total - i.valid)}` },
    { key: 'applied', header: 'Aplicadas', align: 'right', render: (i) => i.applied },
  ];
  return (
    <div className="lf-page">
      <PageHeader title="Importar planilha" crumbs={[{ label: 'Operação' }, { label: 'Importar' }]} count={query.data?.total} description="Crie vários pedidos de uma vez a partir do modelo da LogiFlow." />
      <div className="lf-import-layout">
        <Wizard />
        <Guide />
      </div>
      <ListBody
        query={query}
        search={<FilterSearch placeholder="Nome do arquivo" value={search} onChange={setSearch} />}
        filters={
          <>
            <FilterSelect label="Situação" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={statusOptions} />
            <FilterSelect label="Tipo" value={list.filters.kind ?? ''} onChange={(e) => list.update({ kind: e.target.value })} placeholder="Todos" options={kindOptions} />
            <FilterSelect label="Período" value={list.filters.period ?? ''} onChange={(e) => list.update({ period: e.target.value })} placeholder="Qualquer data" options={periodOptions} />
          </>
        }
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Histórico de importações', columns, rowKey: (i) => i.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhuma planilha enviada."
        emptyText="Os arquivos que você enviar aparecem aqui com a prévia e o resultado."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
    </div>
  );
}

/** TL-08-04 · Resultado da planilha (`/cliente/importacoes/:id`). */
export function ClientImportDetailPage() {
  const { id = '' } = useParams();
  const perms = usePermissions();
  return (
    <ImportDetailBody
      api={clientImportsApi}
      portal="client"
      id={id}
      canApply={perms.has('importacoes.apply-client')}
      header={(d) => (
        <PageHeader
          title={`Planilha de ${importKind[d.kind].toLowerCase()}`}
          crumbs={[{ label: 'Operação' }, { label: 'Importar', to: '/cliente/importacoes' }, { label: d.fileName }]}
          description={
            <span className="lf-row">
              <StatusBadge {...importStatus[d.status]} />
              <span>Enviada em {formatDateTime(d.createdAt)}</span>
            </span>
          }
        />
      )}
    />
  );
}
