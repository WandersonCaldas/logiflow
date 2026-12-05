import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useSearchParams } from 'react-router';

export const PAGE_SIZES = [25, 50, 100] as const;

export interface ListParams {
  page: number;
  pageSize: number;
  sort?: string;
  q?: string;
  filters: Record<string, string>;
}

/**
 * Estado de lista na URL (filtros, ordenação e página), como exige o cabeçalho de fila do design.
 * `q` só é enviado com 2–120 caracteres (contrato `Q` em docs/fundacao/api.md).
 */
export function useListParams(filterKeys: readonly string[] = [], defaults: { sort?: string } = {}) {
  const [sp, setSp] = useSearchParams();
  const page = Math.max(1, Number(sp.get('page')) || 1);
  const sizeRaw = Number(sp.get('pageSize'));
  const pageSize = (PAGE_SIZES as readonly number[]).includes(sizeRaw) ? sizeRaw : 25;
  const sort = sp.get('sort') ?? defaults.sort;
  const rawQ = sp.get('q') ?? '';
  const q = rawQ.trim().length >= 2 ? rawQ.trim().slice(0, 120) : undefined;
  const filtersKey = filterKeys.map((k) => `${k}=${sp.get(k) ?? ''}`).join('&');
  const filters = useMemo(() => {
    const f: Record<string, string> = {};
    for (const part of filtersKey.split('&')) {
      const [k, v] = part.split('=');
      if (k && v) f[k] = v;
    }
    return f;
  }, [filtersKey]);

  const update = useCallback(
    (changes: Record<string, string | number | undefined>, resetPage = true) => {
      setSp(
        (prev) => {
          const next = new URLSearchParams(prev);
          for (const [k, v] of Object.entries(changes)) {
            if (v === undefined || v === '') next.delete(k);
            else next.set(k, String(v));
          }
          if (resetPage && !('page' in changes)) next.delete('page');
          return next;
        },
        { replace: true },
      );
    },
    [setSp],
  );

  const toggleSort = useCallback(
    (key: string) => {
      const next = sort === key ? `-${key}` : key;
      update({ sort: next });
    },
    [sort, update],
  );

  const clearFilters = useCallback(() => {
    const changes: Record<string, undefined> = { q: undefined };
    for (const k of filterKeys) changes[k] = undefined;
    update(changes);
  }, [filterKeys, update]);

  const hasFilters = Boolean(rawQ) || Object.keys(filters).length > 0;

  return { page, pageSize, sort, q, rawQ, filters, update, toggleSort, clearFilters, hasFilters };
}

/** Campo de busca com debounce de 300 ms sincronizado com `q` na URL. */
export function useDebouncedSearch(rawQ: string, onCommit: (q: string) => void) {
  const [value, setValue] = useState(rawQ);
  const commit = useRef(onCommit);
  useEffect(() => {
    commit.current = onCommit;
  }, [onCommit]);
  const [prevRaw, setPrevRaw] = useState(rawQ);
  if (rawQ !== prevRaw) {
    setPrevRaw(rawQ);
    setValue(rawQ);
  }
  useEffect(() => {
    if (value === rawQ) return;
    const t = setTimeout(() => commit.current(value), 300);
    return () => clearTimeout(t);
  }, [value, rawQ]);
  return [value, setValue] as const;
}
