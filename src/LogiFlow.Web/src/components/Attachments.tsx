import { useEffect, useId, useRef, useState } from 'react';
import { useQueries } from '@tanstack/react-query';
import { filesApi } from '../api/endpoints';
import { problemMessage } from '../api/problem';
import type { FilePurpose, FileView, Id } from '../api/types';
import { formatBytes } from '../lib/format';
import { fileStatus } from '../lib/labels';
import { Button } from './Button';
import { StatusBadge } from './feedback';
import { Icon } from './Icon';

/** Tipos e limites aceitos (docs/fundacao/seguranca.md). */
export const FILE_LIMITS: Record<string, number> = {
  'image/jpeg': 10 * 1024 * 1024,
  'image/png': 10 * 1024 * 1024,
  'application/pdf': 15 * 1024 * 1024,
};

export function validateFile(f: File, accept: Record<string, number> = FILE_LIMITS): string | undefined {
  const max = accept[f.type];
  if (max === undefined) return `Formato não aceito. Envie ${Object.keys(accept).map((m) => (m.split('/')[1] ?? m).toUpperCase()).join(', ')}.`;
  if (f.size > max) return `Arquivo maior que o permitido (${formatBytes(max)}).`;
  return undefined;
}

interface Pending {
  key: string;
  name: string;
  size: number;
  type: string;
  progress: number;
  error?: string;
  file?: FileView;
}

/**
 * TL-23-05 · Componente de anexos: tipo, tamanho, porcentagem e quarentena. Envia por EP-23-13 e acompanha o estado
 * por EP-23-14 até o arquivo ser liberado. Remover só desfaz o vínculo no formulário antes de salvar.
 */
export function Attachments({
  purpose,
  ownerType,
  ownerId,
  branchId,
  clientId,
  value,
  onChange,
  label = 'Anexos',
  accept = FILE_LIMITS,
  max = 5,
}: {
  purpose: FilePurpose;
  ownerType?: string;
  ownerId?: Id;
  branchId?: Id;
  clientId?: Id;
  value: Id[];
  onChange: (ids: Id[]) => void;
  label?: string;
  accept?: Record<string, number>;
  max?: number;
}) {
  const inputId = useId();
  const inputRef = useRef<HTMLInputElement>(null);
  const [items, setItems] = useState<Pending[]>([]);
  const aborts = useRef(new Map<string, AbortController>());

  useEffect(() => {
    const map = aborts.current;
    return () => map.forEach((a) => a.abort());
  }, []);

  // Acompanha a quarentena dos arquivos enviados até um estado final.
  const polls = useQueries({
    queries: items
      .flatMap((i) => (i.file ? [i.file] : []))
      .map((file) => ({
        queryKey: ['files', file.id],
        queryFn: () => filesApi.get(file.id),
        initialData: file,
        refetchInterval: (q: { state: { data?: FileView } }) => (q.state.data?.state === 'quarantined' ? 3_000 : false),
      })),
  });
  const stateOf = (id: Id) => polls.find((p) => p.data?.id === id)?.data;

  const upload = (f: File) => {
    const key = `${f.name}-${f.size}-${Date.now()}`;
    const error = validateFile(f, accept);
    setItems((list) => [...list, { key, name: f.name, size: f.size, type: f.type, progress: 0, error }]);
    if (error) return;
    const ctrl = new AbortController();
    aborts.current.set(key, ctrl);
    filesApi
      .upload(f, { purpose, ownerType, ownerId, branchId, clientId }, (p) => setItems((l) => l.map((i) => (i.key === key ? { ...i, progress: p } : i))), ctrl.signal)
      .then((file) => {
        setItems((l) => l.map((i) => (i.key === key ? { ...i, progress: 1, file } : i)));
        onChange([...value, file.id]);
      })
      .catch((e: unknown) => {
        if (e instanceof DOMException && e.name === 'AbortError') return;
        setItems((l) => l.map((i) => (i.key === key ? { ...i, error: problemMessage(e) } : i)));
      })
      .finally(() => aborts.current.delete(key));
  };

  const remove = (it: Pending) => {
    aborts.current.get(it.key)?.abort();
    setItems((l) => l.filter((i) => i.key !== it.key));
    const removed = it.file?.id;
    if (removed) onChange(value.filter((id) => id !== removed));
  };

  const acceptAttr = Object.keys(accept).join(',');
  return (
    <div className="lf-field">
      <span className="lf-label" id={`${inputId}-label`}>
        {label}
      </span>
      <span className="lf-hint">
        {Object.entries(accept)
          .map(([m, s]) => `${(m.split('/')[1] ?? m).toUpperCase()} até ${formatBytes(s)}`)
          .join(' · ')}
        . Arquivos passam por verificação antes de serem liberados.
      </span>
      <ul className="lf-stack-sm" style={{ listStyle: 'none', margin: 0, padding: 0 }} aria-live="polite">
        {items.map((it) => {
          const current = it.file ? (stateOf(it.file.id) ?? it.file) : undefined;
          return (
            <li key={it.key} className="lf-choice-item" style={{ padding: '8px 12px' }}>
              <span className="lf-row" style={{ minWidth: 0 }}>
                <Icon name="file" />
                <span style={{ overflowWrap: 'anywhere' }}>{it.name}</span>
                <span className="lf-hint">
                  {it.type || 'tipo desconhecido'} · {formatBytes(it.size)}
                </span>
              </span>
              <span className="lf-row">
                {it.error ? (
                  <span className="lf-field-error">{it.error}</span>
                ) : current ? (
                  <StatusBadge {...fileStatus[current.state]} />
                ) : (
                  <span className="lf-progress" style={{ minWidth: 140 }}>
                    <progress value={it.progress} max={1} aria-label={`Envio de ${it.name}`} />
                    <span className="lf-hint">{Math.round(it.progress * 100)}%</span>
                  </span>
                )}
                <Button size="sm" variant="ghost" onClick={() => remove(it)}>
                  Remover<span className="lf-visually-hidden"> {it.name}</span>
                </Button>
              </span>
            </li>
          );
        })}
      </ul>
      {items.length < max ? (
        <div>
          <input
            ref={inputRef}
            id={inputId}
            type="file"
            accept={acceptAttr}
            className="lf-visually-hidden"
            aria-labelledby={`${inputId}-label`}
            onChange={(e) => {
              const f = e.target.files?.[0];
              if (f) upload(f);
              e.target.value = '';
            }}
          />
          <Button variant="secondary" size="sm" onClick={() => inputRef.current?.click()}>
            <Icon name="upload" /> Selecionar arquivo
          </Button>
        </div>
      ) : null}
    </div>
  );
}
