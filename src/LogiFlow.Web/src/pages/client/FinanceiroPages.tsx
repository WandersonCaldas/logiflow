import { Link, useLocation, useParams } from 'react-router';
import { keepPreviousData, useMutation, useQuery } from '@tanstack/react-query';
import { clientBillingApi, type ClientInvoiceView, type ClientLedgerView } from '../../api/financeiro';
import { usePermissions } from '../../auth/session';
import { Button } from '../../components/Button';
import type { Column } from '../../components/DataTable';
import { Alert, ErrorState, LoadingState, StatusBadge } from '../../components/feedback';
import { FilterSelect, ListBody, PageHeader } from '../../components/Page';
import { formatDateTime } from '../../lib/format';
import { useListParams } from '../../lib/listParams';
import { MutationError } from '../shared/common';
import { options } from '../operacao/entregasShared';
import { formatMoney } from '../admin/financeiro/shared';
import { formatLocalDate, formatPeriod, invoiceStatus, ledgerKind, overdueBadge, paymentMethods } from '../admin/financeiro/billingShared';

/** PK-10 · área financeira do cliente (TL-21-05/06): somente faturas publicadas e lançamentos aprovados. */

const CLIENT_KEY = ['client', 'billing'] as const;

const clientStatus = Object.fromEntries(Object.entries(invoiceStatus).filter(([k]) => k !== 'draft'));
const statusFilter = [...options(clientStatus), { value: 'overdue', label: 'Vencidas' }];

function FinanceTabs() {
  const { pathname } = useLocation();
  const tabs = [
    { to: '/cliente/financeiro', label: 'Faturas' },
    { to: '/cliente/financeiro/extrato', label: 'Extrato' },
  ];
  return (
    <nav className="lf-tabs" aria-label="Financeiro">
      {tabs.map((t) => (
        <Link key={t.to} to={t.to} aria-current={pathname === t.to ? 'page' : undefined}>
          {t.label}
        </Link>
      ))}
    </nav>
  );
}

/** TL-21-05 · Financeiro do cliente: faturas (`/cliente/financeiro`). */
export function ClientFinancePage() {
  const list = useListParams(['status'], { sort: '-issuedAt' });
  const query = useQuery({
    queryKey: [...CLIENT_KEY, 'invoices', list.page, list.pageSize, list.sort, list.filters],
    queryFn: ({ signal }) => clientBillingApi.list({ page: list.page, pageSize: list.pageSize, sort: list.sort, ...list.filters }, signal),
    placeholderData: keepPreviousData,
  });
  const columns: Column<ClientInvoiceView>[] = [
    { key: 'number', header: 'Número', sortKey: 'number', render: (i) => <Link to={`/cliente/financeiro/faturas/${i.id}`}>{i.number}</Link> },
    { key: 'period', header: 'Competência', sortKey: 'period', muted: true, render: (i) => formatPeriod(i.period) },
    { key: 'due', header: 'Vencimento', sortKey: 'dueDate', render: (i) => formatLocalDate(i.dueDate) },
    { key: 'total', header: 'Total', sortKey: 'billedTotal', align: 'right', render: (i) => formatMoney(i.billedTotal) },
    { key: 'balance', header: 'Saldo', sortKey: 'balance', align: 'right', render: (i) => formatMoney(i.balance) },
    {
      key: 'status',
      header: 'Situação',
      wrap: true,
      render: (i) => (
        <span className="lf-row">
          <StatusBadge {...invoiceStatus[i.status]} />
          {i.overdue ? <StatusBadge {...overdueBadge} /> : null}
        </span>
      ),
    },
  ];
  return (
    <div className="lf-page">
      <PageHeader title="Financeiro" crumbs={[{ label: 'Financeiro' }]} count={query.data?.total} description="Faturas emitidas para a sua empresa, com saldo e situação atualizados." />
      <FinanceTabs />
      <ListBody
        query={query}
        filters={<FilterSelect label="Situação" value={list.filters.status ?? ''} onChange={(e) => list.update({ status: e.target.value })} placeholder="Todas" options={statusFilter} />}
        activeFilters={Object.keys(list.filters).length}
        table={{ caption: 'Faturas', columns, rowKey: (i) => i.id, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhuma fatura emitida."
        emptyText="As faturas aparecem aqui assim que forem emitidas."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
    </div>
  );
}

const signed = (e: ClientLedgerView) => (e.kind === 'payment' || e.kind === 'credit' || e.kind === 'cancel' ? `− ${formatMoney(e.amount)}` : formatMoney(e.amount));

/** TL-21-05 · Extrato do cliente (`/cliente/financeiro/extrato`). */
export function ClientStatementPage() {
  const list = useListParams([], { sort: '-occurredAt' });
  const query = useQuery({
    queryKey: [...CLIENT_KEY, 'statement', list.page, list.pageSize, list.sort],
    queryFn: ({ signal }) => clientBillingApi.statement({ page: list.page, pageSize: list.pageSize, sort: list.sort }, signal),
    placeholderData: keepPreviousData,
  });
  const columns: Column<ClientLedgerView>[] = [
    { key: 'occurred', header: 'Data', sortKey: 'occurredAt', render: (e) => formatDateTime(e.occurredAt) },
    { key: 'kind', header: 'Lançamento', render: (e) => ledgerKind[e.kind] ?? e.kind },
    { key: 'invoice', header: 'Fatura', render: (e) => <Link to={`/cliente/financeiro/faturas/${e.invoiceId}`}>{e.invoiceNumber ?? 'Fatura'}</Link> },
    { key: 'method', header: 'Forma', muted: true, render: (e) => (e.method ? (paymentMethods[e.method as keyof typeof paymentMethods] ?? e.method) : '—') },
    { key: 'amount', header: 'Valor', align: 'right', render: signed },
  ];
  return (
    <div className="lf-page">
      <PageHeader title="Financeiro" crumbs={[{ label: 'Financeiro', to: '/cliente/financeiro' }, { label: 'Extrato' }]} count={query.data?.total} description="Emissões, recebimentos e ajustes aprovados, em ordem cronológica." />
      <FinanceTabs />
      <ListBody
        query={query}
        table={{ caption: 'Extrato', columns, rowKey: (e) => `${e.kind}:${e.id}`, sort: list.sort, onSort: list.toggleSort }}
        emptyTitle="Nenhum lançamento."
        emptyText="Emissões e recebimentos aparecem aqui."
        filtered={false}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
    </div>
  );
}

/** TL-21-06 · Detalhe financeiro do cliente (`/cliente/financeiro/faturas/:id`). */
export function ClientInvoicePage() {
  const { id = '' } = useParams();
  const perms = usePermissions();
  const query = useQuery({ queryKey: [...CLIENT_KEY, 'invoice', id], queryFn: ({ signal }) => clientBillingApi.get(id, signal) });
  const pdf = useMutation({ mutationFn: () => clientBillingApi.download(id, query.data?.number ?? null) });
  if (query.isPending) return <LoadingState rows={6} />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  const inv = query.data;
  return (
    <div className="lf-page">
      <PageHeader
        title={`Fatura ${inv.number ?? ''}`}
        crumbs={[{ label: 'Financeiro', to: '/cliente/financeiro' }, { label: inv.number ?? 'Fatura' }]}
        description={
          <span className="lf-row">
            <StatusBadge {...invoiceStatus[inv.status]} />
            {inv.overdue ? <StatusBadge {...overdueBadge} /> : null}
          </span>
        }
        actions={
          perms.has('faturamento.download-client') ? (
            inv.pdfAvailable ? (
              <Button variant="primary" onClick={() => pdf.mutate()} loading={pdf.isPending}>
                Baixar PDF
              </Button>
            ) : (
              <span className="lf-hint" role="status">
                PDF em geração
              </span>
            )
          ) : null
        }
      />
      <MutationError error={pdf.error} />
      <div className="lf-detail">
        <div className="lf-detail-main">
          <section className="lf-panel" aria-labelledby="cf-itens">
            <div className="lf-panel-header">
              <h2 id="cf-itens">Itens</h2>
              <span className="lf-panel-count">{inv.items.length}</span>
            </div>
            <div className="lf-table-wrap lf-table-wrap--flush" role="region" aria-label="Itens da fatura" tabIndex={0}>
              <table className="lf-table lf-table--stack">
                <caption className="lf-visually-hidden">Itens da fatura</caption>
                <thead>
                  <tr>
                    <th scope="col">Descrição</th>
                    <th scope="col" className="lf-num">
                      Valor
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {inv.items.map((i, n) => (
                    <tr key={n}>
                      <td data-label="Descrição">{i.description}</td>
                      <td data-label="Valor" className="lf-num">
                        {formatMoney(i.amount)}
                      </td>
                    </tr>
                  ))}
                </tbody>
                <tfoot>
                  <tr>
                    <th scope="row">Total faturado</th>
                    <td data-label="Total" className="lf-num">
                      <strong>{formatMoney(inv.billedTotal)}</strong>
                    </td>
                  </tr>
                </tfoot>
              </table>
            </div>
          </section>
          <section className="lf-panel" aria-labelledby="cf-recebimentos">
            <div className="lf-panel-header">
              <h2 id="cf-recebimentos">Recebimentos e ajustes</h2>
            </div>
            {inv.ledger.length === 0 ? (
              <p className="lf-panel-body lf-hint">Nenhum recebimento registrado.</p>
            ) : (
              <ul className="lf-panel-body lf-stack-sm">
                {inv.ledger.map((e) => (
                  <li key={e.id} className="lf-row-between">
                    <span>
                      <strong>{ledgerKind[e.kind] ?? e.kind}</strong>
                      <span className="lf-hint">
                        {' '}
                        · {formatDateTime(e.occurredAt)}
                        {e.method ? ` · ${paymentMethods[e.method as keyof typeof paymentMethods] ?? e.method}` : ''}
                      </span>
                    </span>
                    <strong>{signed(e)}</strong>
                  </li>
                ))}
              </ul>
            )}
          </section>
        </div>
        <aside className="lf-detail-side" aria-label="Saldo da fatura">
          <section className="lf-panel" aria-labelledby="cf-saldo">
            <div className="lf-panel-header">
              <h2 id="cf-saldo">Saldo</h2>
            </div>
            <div className="lf-panel-body">
              <dl className="lf-dl">
                <div>
                  <dt>Competência</dt>
                  <dd>{formatPeriod(inv.period)}</dd>
                </div>
                <div>
                  <dt>Emitida em</dt>
                  <dd>{formatDateTime(inv.issuedAt)}</dd>
                </div>
                <div>
                  <dt>Vencimento</dt>
                  <dd>{formatLocalDate(inv.dueDate)}</dd>
                </div>
                <div>
                  <dt>Total faturado</dt>
                  <dd>{formatMoney(inv.billedTotal)}</dd>
                </div>
                <div>
                  <dt>Débitos aplicados</dt>
                  <dd>{formatMoney(inv.debits)}</dd>
                </div>
                <div>
                  <dt>Créditos aplicados</dt>
                  <dd>− {formatMoney(inv.credits)}</dd>
                </div>
                <div>
                  <dt>Recebido</dt>
                  <dd>− {formatMoney(inv.netPayments)}</dd>
                </div>
                <div>
                  <dt>Saldo</dt>
                  <dd className="lf-fin-total">{formatMoney(inv.balance)}</dd>
                </div>
              </dl>
              {inv.status === 'canceled' ? <Alert tone="info">Fatura cancelada.</Alert> : null}
            </div>
          </section>
        </aside>
      </div>
    </div>
  );
}
