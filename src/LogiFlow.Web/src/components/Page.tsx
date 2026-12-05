import { useEffect, useRef, type ReactNode } from 'react';
import { Link } from 'react-router';
import type { UseQueryResult } from '@tanstack/react-query';
import type { Page as PageOf } from '../api/types';
import { formatCount } from '../lib/format';
import { Button } from './Button';
import { DataTable, Pagination, type DataTableProps } from './DataTable';
import { EmptyState, ErrorState, LoadingState } from './feedback';

export interface Crumb {
  label: string;
  to?: string;
}

/** Cabeçalho de página: breadcrumbs, título (foco ao navegar), descrição e ações. */
export function PageHeader({ title, description, actions, crumbs }: { title: string; description?: ReactNode; actions?: ReactNode; crumbs?: Crumb[] }) {
  const ref = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    document.title = `${title} · LogiFlow`;
  }, [title]);
  return (
    <header className="lf-page-header">
      <div className="lf-stack-sm" style={{ gap: 2, minWidth: 0 }}>
        {crumbs && crumbs.length > 0 ? (
          <nav className="lf-breadcrumbs" aria-label="Trilha">
            <ol>
              {crumbs.map((c) => (
                <li key={c.label}>{c.to ? <Link to={c.to}>{c.label}</Link> : c.label}</li>
              ))}
            </ol>
          </nav>
        ) : null}
        <h1 ref={ref} tabIndex={-1}>
          {title}
        </h1>
        {description ? <p>{description}</p> : null}
      </div>
      {actions ? <div className="lf-row">{actions}</div> : null}
    </header>
  );
}

/**
 * Corpo de lista paginada: carregamento sem saltos, falha com retentar e protocolo, vazio inicial com ação
 * autorizada, vazio filtrado com limpar filtros, contagem anunciada e paginação.
 */
export function ListBody<T>({
  query,
  table,
  emptyTitle,
  emptyText,
  emptyAction,
  filtered,
  onClearFilters,
  page,
  pageSize,
  onPage,
}: {
  query: UseQueryResult<PageOf<T>>;
  table: Omit<DataTableProps<T>, 'rows'>;
  emptyTitle: string;
  emptyText?: string;
  emptyAction?: ReactNode;
  filtered: boolean;
  onClearFilters: () => void;
  page: number;
  pageSize: number;
  onPage: (changes: { page?: number; pageSize?: number }) => void;
}) {
  const data = query.data;
  return (
    <section className="lf-stack-sm" aria-label={table.caption}>
      <p className="lf-visually-hidden" role="status" aria-live="polite">
        {data ? `${formatCount(data.total)} ${data.total === 1 ? 'registro encontrado' : 'registros encontrados'}.` : ''}
      </p>
      {query.isPending ? (
        <div className="lf-panel">
          <LoadingState rows={6} />
        </div>
      ) : query.isError ? (
        <div className="lf-panel">
          <ErrorState error={query.error} onRetry={() => void query.refetch()} />
        </div>
      ) : data && data.items.length === 0 ? (
        <div className="lf-panel">
          {filtered ? (
            <EmptyState
              title="Nenhum registro com esses filtros."
              action={
                <Button variant="secondary" onClick={onClearFilters}>
                  Limpar filtros
                </Button>
              }
            />
          ) : (
            <EmptyState title={emptyTitle} action={emptyAction}>
              {emptyText}
            </EmptyState>
          )}
        </div>
      ) : data ? (
        <>
          <DataTable {...table} rows={data.items} />
          <Pagination page={page} pageSize={pageSize} total={data.total} onChange={onPage} />
        </>
      ) : null}
    </section>
  );
}
