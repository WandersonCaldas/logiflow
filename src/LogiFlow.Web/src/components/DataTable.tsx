import type { ReactNode } from 'react';
import { PAGE_SIZES } from '../lib/listParams';
import { formatCount } from '../lib/format';
import { Button } from './Button';
import { Icon } from './Icon';

export interface Column<T> {
  key: string;
  header: string;
  render: (row: T) => ReactNode;
  /** Campo de ordenação aceito pela API (`sort`). */
  sortKey?: string;
  align?: 'left' | 'right';
  /** Quebra códigos e nomes longos. */
  wrap?: boolean;
  /** Cabeçalho oculto visualmente (ações). */
  hideHeader?: boolean;
  /** Coluna de ações da linha: alinhada à direita e, em telas estreitas, rodapé do cartão. */
  actions?: boolean;
  /** Texto secundário (muted). */
  muted?: boolean;
}

export interface DataTableProps<T> {
  caption: string;
  columns: Column<T>[];
  rows: T[];
  rowKey: (row: T) => string;
  sort?: string;
  onSort?: (key: string) => void;
  density?: 'compact' | 'comfortable';
  /** Sem borda própria (dentro do painel da lista). */
  flush?: boolean;
}

function sortState(sort: string | undefined, key: string): 'ascending' | 'descending' | 'none' {
  if (sort === key) return 'ascending';
  if (sort === `-${key}`) return 'descending';
  return 'none';
}

/**
 * Tabela operacional com semântica HTML, cabeçalho fixo, ordenação por botão com `aria-sort` e versão empilhada
 * com rótulos em telas estreitas (≤767 px).
 */
export function DataTable<T>({ caption, columns, rows, rowKey, sort, onSort, density = 'compact', flush }: DataTableProps<T>) {
  return (
    // Região rolável focável e rotulada: rolagem horizontal alcançável por teclado.
    <div className={`lf-table-wrap${flush ? ' lf-table-wrap--flush' : ''}`} role="region" aria-label={caption} tabIndex={0}>
      <table className={`lf-table lf-table--stack${density === 'comfortable' ? ' lf-table--comfortable' : ''}`}>
        <caption className="lf-visually-hidden">{caption}</caption>
        <thead>
          <tr>
            {columns.map((c) => {
              const state = c.sortKey ? sortState(sort, c.sortKey) : undefined;
              return (
                <th
                  key={c.key}
                  scope="col"
                  aria-sort={state}
                  className={c.actions ? 'lf-col-actions' : c.align === 'right' ? 'lf-num' : undefined}
                >
                  {c.hideHeader ? (
                    <span className="lf-visually-hidden">{c.header}</span>
                  ) : c.sortKey && onSort ? (
                    <button type="button" className="lf-sort" onClick={() => onSort(c.sortKey ?? c.key)}>
                      {c.header}
                      <Icon name={state === 'ascending' ? 'sortAsc' : state === 'descending' ? 'sortDesc' : 'sortNone'} />
                      <span className="lf-visually-hidden">
                        {state === 'ascending' ? ', ordem crescente' : state === 'descending' ? ', ordem decrescente' : ', ordenar'}
                      </span>
                    </button>
                  ) : (
                    c.header
                  )}
                </th>
              );
            })}
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <tr key={rowKey(r)}>
              {columns.map((c) => (
                <td
                  key={c.key}
                  data-label={c.hideHeader ? '' : c.header}
                  className={
                    [c.align === 'right' && 'lf-num', c.wrap && 'lf-wrap', c.muted && 'lf-cell-muted', c.actions && 'lf-col-actions']
                      .filter(Boolean)
                      .join(' ') || undefined
                  }
                >
                  {c.render(r)}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

export function Pagination({
  page,
  pageSize,
  total,
  onChange,
}: {
  page: number;
  pageSize: number;
  total: number;
  onChange: (changes: { page?: number; pageSize?: number }) => void;
}) {
  const pages = Math.max(1, Math.ceil(total / pageSize));
  const from = total === 0 ? 0 : (page - 1) * pageSize + 1;
  const to = Math.min(total, page * pageSize);
  return (
    <nav className="lf-pagination" aria-label="Paginação">
      <span className="lf-pagination-range">
        {formatCount(from)}–{formatCount(to)} de {formatCount(total)}
      </span>
      <div className="lf-pagination-controls">
        <label className="lf-pagination-size">
          <span>Itens por página</span>
          <select className="lf-select" value={pageSize} onChange={(e) => onChange({ pageSize: Number(e.target.value), page: 1 })}>
            {PAGE_SIZES.map((s) => (
              <option key={s} value={s}>
                {s}
              </option>
            ))}
          </select>
        </label>
        <span className="lf-pagination-page" aria-current="page">
          Página {page} de {pages}
        </span>
        <Button size="sm" variant="secondary" icon disabled={page <= 1} onClick={() => onChange({ page: page - 1 })} aria-label="Página anterior">
          <Icon name="chevronLeft" />
        </Button>
        <Button size="sm" variant="secondary" icon disabled={page >= pages} onClick={() => onChange({ page: page + 1 })} aria-label="Próxima página">
          <Icon name="chevronRight" />
        </Button>
      </div>
    </nav>
  );
}
