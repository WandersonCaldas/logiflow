import { useEffect, useId, useRef, useState, type ChangeEvent, type ReactNode } from 'react';
import { Link } from 'react-router';
import type { UseQueryResult } from '@tanstack/react-query';
import type { Page as PageOf } from '../api/types';
import { formatCount } from '../lib/format';
import { Button } from './Button';
import { DataTable, Pagination, type DataTableProps } from './DataTable';
import { EmptyState, ErrorState, LoadingState } from './feedback';
import { Icon } from './Icon';
import type { Option } from './form';

export interface Crumb {
  label: string;
  to?: string;
}

/**
 * Cabeçalho de página (cabeçalho de fila): breadcrumbs, título (foco ao navegar), total escopado ao lado do título,
 * descrição e ação primária à direita.
 */
export function PageHeader({
  title,
  description,
  actions,
  crumbs,
  count,
}: {
  title: string;
  description?: ReactNode;
  actions?: ReactNode;
  crumbs?: Crumb[];
  /** Total escopado da lista (exibido ao lado do título). */
  count?: number;
}) {
  const ref = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    document.title = `${title} · LogiFlow`;
  }, [title]);
  return (
    <header className="lf-page-header">
      <div className="lf-page-heading">
        {crumbs && crumbs.length > 0 ? (
          <nav className="lf-breadcrumbs" aria-label="Trilha">
            <ol>
              {crumbs.map((c) => (
                <li key={c.label}>{c.to ? <Link to={c.to}>{c.label}</Link> : c.label}</li>
              ))}
            </ol>
          </nav>
        ) : null}
        <div className="lf-title-row">
          <h1 ref={ref} tabIndex={-1}>
            {title}
          </h1>
          {count !== undefined ? (
            <span className="lf-title-count">
              {formatCount(count)}
              <span className="lf-visually-hidden"> {count === 1 ? 'registro' : 'registros'} no escopo</span>
            </span>
          ) : null}
        </div>
        {description ? <p>{description}</p> : null}
      </div>
      {actions ? <div className="lf-page-actions">{actions}</div> : null}
    </header>
  );
}

/** Busca compacta da barra de filtros: ícone, rótulo acessível e atalho `/` (data-scope-search). */
export function FilterSearch({
  value,
  onChange,
  placeholder = 'Pesquisar',
  label = 'Pesquisar',
}: {
  value: string;
  onChange: (value: string) => void;
  placeholder?: string;
  label?: string;
}) {
  const id = useId();
  return (
    <div className="lf-search">
      <label htmlFor={id} className="lf-visually-hidden">
        {label}
      </label>
      <Icon name="search" />
      <input
        id={id}
        className="lf-input"
        type="search"
        data-scope-search
        placeholder={placeholder}
        value={value}
        onChange={(e) => onChange(e.target.value)}
      />
    </div>
  );
}

/** Seleção compacta com rótulo embutido (visível e associado ao controle). */
export function FilterSelect({
  label,
  value,
  onChange,
  options,
  placeholder = 'Todos',
}: {
  label: string;
  value: string;
  onChange: (e: ChangeEvent<HTMLSelectElement>) => void;
  options: Option[];
  placeholder?: string;
}) {
  const id = useId();
  return (
    <div className={`lf-fselect${value ? ' lf-fselect--active' : ''}`}>
      <label htmlFor={id}>{label}</label>
      <select id={id} value={value} onChange={onChange}>
        <option value="">{placeholder}</option>
        {options.map((o) => (
          <option key={o.value} value={o.value} disabled={o.disabled}>
            {o.label}
          </option>
        ))}
      </select>
      <Icon name="chevron" />
    </div>
  );
}

/**
 * Lista paginada em um único painel: barra de filtros integrada (busca, seleções, limpar filtros; em telas estreitas
 * as seleções ficam num painel aberto por "Filtros"), carregamento sem saltos, falha com retentar e protocolo, vazio
 * inicial com ação autorizada, vazio filtrado com limpar filtros, contagem anunciada e paginação.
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
  search,
  filters,
  activeFilters = 0,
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
  /** Campo de busca (FilterSearch). */
  search?: ReactNode;
  /** Seleções de filtro (FilterSelect). */
  filters?: ReactNode;
  /** Quantidade de seleções ativas (mostrada no botão "Filtros" em telas estreitas). */
  activeFilters?: number;
}) {
  const data = query.data;
  const [open, setOpen] = useState(false);
  const panelId = useId();
  const hasToolbar = Boolean(search || filters || filtered);
  return (
    <section className="lf-list" aria-label={table.caption}>
      <p className="lf-visually-hidden" role="status" aria-live="polite">
        {data ? `${formatCount(data.total)} ${data.total === 1 ? 'registro encontrado' : 'registros encontrados'}.` : ''}
      </p>
      {hasToolbar ? (
        <div className="lf-list-toolbar">
          {search}
          {filters ? (
            <>
              <Button
                size="sm"
                variant="secondary"
                className="lf-filter-toggle"
                aria-expanded={open}
                aria-controls={panelId}
                onClick={() => setOpen((o) => !o)}
              >
                <Icon name="filter" />
                Filtros
                {activeFilters > 0 ? (
                  <span className="lf-filter-count">
                    {activeFilters}
                    <span className="lf-visually-hidden"> {activeFilters === 1 ? 'ativo' : 'ativos'}</span>
                  </span>
                ) : null}
              </Button>
              <div id={panelId} className="lf-list-filters" data-open={open || undefined} role="group" aria-label="Filtros">
                {filters}
              </div>
            </>
          ) : null}
          {filtered ? (
            <Button size="sm" variant="ghost" className="lf-clear-filters" onClick={onClearFilters}>
              <Icon name="close" />
              Limpar filtros
            </Button>
          ) : null}
        </div>
      ) : null}
      {query.isPending ? (
        <LoadingState rows={6} />
      ) : query.isError ? (
        <ErrorState error={query.error} onRetry={() => void query.refetch()} />
      ) : data && data.items.length === 0 ? (
        filtered ? (
          <EmptyState
            filtered
            title="Nenhum registro com esses filtros."
            action={
              <Button variant="secondary" onClick={onClearFilters}>
                Limpar filtros
              </Button>
            }
          >
            Ajuste a busca ou limpe os filtros para ver todos os registros.
          </EmptyState>
        ) : (
          <EmptyState title={emptyTitle} action={emptyAction}>
            {emptyText}
          </EmptyState>
        )
      ) : data ? (
        <>
          <DataTable {...table} rows={data.items} flush />
          <Pagination page={page} pageSize={pageSize} total={data.total} onChange={onPage} />
        </>
      ) : null}
    </section>
  );
}
