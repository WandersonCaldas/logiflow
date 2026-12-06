import { useId, useRef, useState, type ReactNode } from 'react';
import { Link } from 'react-router';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  type ClientImportDetail,
  type ImportDetail,
  type ImportFieldError,
  type ImportFormat,
  type ImportJobRef,
  type ImportKind,
  type ImportMode,
  type ImportRowView,
  type ImportsApi,
  type ImportStatus,
  type RowResult,
  type StartInput,
} from '../../api/importacoes';
import { isApiError, problemMessage } from '../../api/problem';
import type { Id } from '../../api/types';
import { Button } from '../../components/Button';
import { DataTable, Pagination, type Column } from '../../components/DataTable';
import { ConfirmDialog } from '../../components/Dialog';
import { Alert, EmptyState, ErrorState, LoadingState, Progress, StatusBadge } from '../../components/feedback';
import { FieldShell, SelectField } from '../../components/form';
import { Icon } from '../../components/Icon';
import { useToast } from '../../components/toast';
import { formatBytes, formatDateTime } from '../../lib/format';
import type { StatusLabel } from '../../lib/labels';
import { MutationError } from '../shared/common';
import { useIdempotencyKey } from '../operacao/shared';
import '../../styles/operacao.css';
import '../../styles/importacoes.css';

/** PK-06 · M08 · apoio comum das telas de importação dos dois portais. */

export type Portal = 'admin' | 'client';

export const MAX_FILE = 10 * 1024 * 1024;
export const MAX_ROWS = 10_000;

export const importStatus: Record<ImportStatus, StatusLabel> = {
  received: { label: 'Recebido', tone: 'neutral' },
  validating: { label: 'Validando', tone: 'info' },
  ready: { label: 'Pronto para aplicar', tone: 'info' },
  invalid: { label: 'Com erros', tone: 'warning' },
  applying: { label: 'Aplicando', tone: 'info' },
  completed: { label: 'Concluído', tone: 'success' },
  partial: { label: 'Parcial', tone: 'warning' },
  failed: { label: 'Falhou', tone: 'danger' },
};

export const rowResult: Record<RowResult, StatusLabel> = {
  valid: { label: 'Válida', tone: 'success' },
  invalid: { label: 'Inválida', tone: 'danger' },
  applied: { label: 'Aplicada', tone: 'success' },
  skipped: { label: 'Ignorada', tone: 'neutral' },
  failed: { label: 'Falhou', tone: 'danger' },
};

export const importKind: Record<ImportKind, string> = { shipments: 'Encomendas', pickups: 'Coletas' };

export const kindOptions = Object.entries(importKind).map(([value, label]) => ({ value, label }));
export const statusOptions = Object.entries(importStatus).map(([value, s]) => ({ value, label: s.label }));
export const resultOptions = Object.entries(rowResult).map(([value, s]) => ({ value, label: s.label }));

/** Filtro de data por período relativo (dias), convertido em `from` na consulta. */
export const periodOptions = [
  { value: '1', label: 'Últimas 24 horas' },
  { value: '7', label: 'Últimos 7 dias' },
  { value: '30', label: 'Últimos 30 dias' },
];

export function periodFrom(days: string | undefined, now: Date = new Date()): string | undefined {
  const n = Number(days);
  if (!days || !Number.isInteger(n) || n <= 0) return undefined;
  return new Date(now.getTime() - n * 86_400_000).toISOString();
}

/** Códigos de falha do lote em linguagem de tela. */
const failureText: Record<string, string> = {
  ARQUIVO_REJEITADO: 'O arquivo foi recusado na verificação de segurança e não foi processado.',
  ARQUIVO_PENDENTE: 'A verificação de segurança do arquivo não terminou a tempo. Envie o arquivo de novo.',
  ERRO_TRANSITORIO: 'Parte dos pedidos não foi aplicada por uma falha temporária. Você pode retentar sem duplicar.',
  MODELO_INVALIDO: 'O arquivo não segue o modelo. Baixe o modelo atual e copie os dados para ele.',
  ENTRADA_INVALIDA: 'Nenhuma linha pôde ser aceita. Corrija os erros e envie um novo arquivo.',
  LOTE_GRANDE: `O arquivo tem mais de ${MAX_ROWS.toLocaleString('pt-BR')} linhas.`,
  TIPO_NAO_SUPORTADO: 'O arquivo não é um CSV ou XLSX aceito.',
};

export const failureMessage = (code: string | null | undefined) => (code ? (failureText[code] ?? `Falha no processamento (${code}).`) : undefined);

/** Estados em que o lote ainda muda sozinho (a ficha é consultada periodicamente). */
export const MOVING: ReadonlySet<ImportStatus> = new Set(['received', 'validating', 'applying']);

export const importsKey = (portal: Portal) => [portal, 'imports'] as const;

export function fileError(f: File): string | undefined {
  const ext = f.name.toLowerCase().split('.').pop();
  if (ext !== 'csv' && ext !== 'xlsx') return 'Envie um arquivo CSV ou XLSX gerado a partir do modelo.';
  if (f.size === 0) return 'O arquivo está vazio.';
  if (f.size > MAX_FILE) return `O arquivo tem ${formatBytes(f.size)}; o limite é ${formatBytes(MAX_FILE)}.`;
  return undefined;
}

// ------------------------------------------------------------------------------------------------ modelo

/** Botões de download do modelo (CSV e XLSX) do tipo escolhido. */
export function TemplateButtons({ api, kind, size = 'sm' }: { api: ImportsApi; kind: ImportKind; size?: 'sm' | 'md' }) {
  const [busy, setBusy] = useState<ImportFormat>();
  const [error, setError] = useState<unknown>();
  const get = async (format: ImportFormat) => {
    setBusy(format);
    setError(undefined);
    try {
      await api.template(kind, format);
    } catch (e) {
      setError(e);
    } finally {
      setBusy(undefined);
    }
  };
  return (
    <span className="lf-row lf-import-templates">
      {error ? <span className="lf-field-error" role="alert">{problemMessage(error)}</span> : null}
      <Button size={size} variant="secondary" onClick={() => void get('xlsx')} loading={busy === 'xlsx'}>
        <Icon name="download" /> Modelo XLSX<span className="lf-visually-hidden"> de {importKind[kind].toLowerCase()}</span>
      </Button>
      <Button size={size} variant="ghost" onClick={() => void get('csv')} loading={busy === 'csv'}>
        <Icon name="download" /> Modelo CSV<span className="lf-visually-hidden"> de {importKind[kind].toLowerCase()}</span>
      </Button>
    </span>
  );
}

// ------------------------------------------------------------------------------------------------ envio

/** Erros do envio: resumo do problema e, quando houver, a lista de colunas ou linhas apontadas. */
export function UploadError({ error }: { error: unknown }) {
  if (!error) return null;
  const items = isApiError(error) ? error.errors : [];
  return (
    <Alert tone="danger" role="alert" title={isApiError(error) ? (failureMessage(error.code) ?? undefined) : undefined}>
      <p>{problemMessage(error)}</p>
      {items.length > 0 ? (
        <ul className="lf-import-problems">
          {items.slice(0, 20).map((e, i) => (
            <li key={i}>
              {e.field && e.field !== '/file' ? <code>{e.field.replace(/^\//, '')}</code> : null} {e.message}
              {e.line ? ` (linha ${e.line})` : ''}
            </li>
          ))}
        </ul>
      ) : null}
    </Alert>
  );
}

/**
 * Seleção do arquivo com verificação local (formato e tamanho), progresso do envio e chave de idempotência estável:
 * repetir após falha de rede não cria outro lote.
 */
export function UploadForm({
  api,
  kind,
  extra,
  ready = true,
  notReady,
  onStarted,
  submitLabel = 'Enviar e validar',
}: {
  api: ImportsApi;
  kind: ImportKind;
  /** Campos adicionais do envio (cliente e filial no portal administrativo). */
  extra?: Omit<StartInput, 'file' | 'kind'>;
  ready?: boolean;
  notReady?: string;
  onStarted: (ref: ImportJobRef) => void;
  submitLabel?: string;
}) {
  const inputId = useId();
  const inputRef = useRef<HTMLInputElement>(null);
  const [file, setFile] = useState<File>();
  const [localError, setLocalError] = useState<string>();
  const [progress, setProgress] = useState<number>();
  const [key, renewKey] = useIdempotencyKey();
  const m = useMutation({
    mutationFn: (f: File) => api.start({ file: f, kind, ...extra }, key, setProgress),
    onSuccess: (ref) => {
      renewKey();
      setFile(undefined);
      setProgress(undefined);
      onStarted(ref);
    },
    onError: () => setProgress(undefined),
  });
  const choose = (f: File | undefined) => {
    m.reset();
    renewKey();
    setFile(f);
    setLocalError(f ? fileError(f) : undefined);
  };
  const submit = () => {
    if (!ready) {
      setLocalError(notReady);
      return;
    }
    if (!file) {
      setLocalError('Selecione o arquivo preenchido.');
      return;
    }
    const err = fileError(file);
    setLocalError(err);
    if (!err) m.mutate(file);
  };
  return (
    <div className="lf-stack-sm">
      <FieldShell id={inputId} label="Arquivo preenchido" required hint={`CSV (UTF-8, ponto e vírgula) ou XLSX · até ${formatBytes(MAX_FILE)} e ${MAX_ROWS.toLocaleString('pt-BR')} linhas.`} error={localError}>
        {(aria) => (
        <div className="lf-import-file">
          <input
            ref={inputRef}
            {...aria}
            type="file"
            accept=".csv,.xlsx,text/csv,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
            className="lf-visually-hidden"
            onChange={(e) => {
              choose(e.target.files?.[0]);
              e.target.value = '';
            }}
          />
          <Button variant="secondary" onClick={() => inputRef.current?.click()} disabled={m.isPending}>
            <Icon name="upload" /> {file ? 'Trocar arquivo' : 'Selecionar arquivo'}
          </Button>
          {file ? (
            <span className="lf-row lf-import-file-name">
              <Icon name="file" />
              <span>{file.name}</span>
              <span className="lf-hint">{formatBytes(file.size)}</span>
            </span>
          ) : (
            <span className="lf-hint">Nenhum arquivo selecionado.</span>
          )}
        </div>
        )}
      </FieldShell>
      {progress !== undefined && m.isPending ? (
        <span className="lf-progress" aria-live="polite">
          <progress value={progress} max={1} aria-label="Envio do arquivo" />
          <span className="lf-hint">{Math.round(progress * 100)}%</span>
        </span>
      ) : null}
      <UploadError error={m.error} />
      <div>
        <Button variant="primary" onClick={submit} loading={m.isPending}>
          {submitLabel}
        </Button>
      </div>
    </div>
  );
}

// ------------------------------------------------------------------------------------------------ ficha

type AnyDetail = ImportDetail | ClientImportDetail;

/** Uma entrada da tabela: a linha do arquivo com um dos seus erros (ou sem erro). */
interface Entry {
  key: string;
  row: ImportRowView;
  error?: ImportFieldError;
  first: boolean;
}

function entries(rows: ImportRowView[]): Entry[] {
  return rows.flatMap((row): Entry[] =>
    row.errors.length === 0
      ? [{ key: `${row.line}`, row, first: true }]
      : row.errors.map((error, i) => ({ key: `${row.line}-${i}`, row, error, first: i === 0 })),
  );
}

function operationalPath(portal: Portal, kind: ImportKind, id: Id) {
  const segment = kind === 'pickups' ? 'coletas' : 'encomendas';
  return portal === 'admin' ? `/admin/operacao/${segment}/${id}` : `/cliente/${segment}/${id}`;
}

function Summary({ d }: { d: AnyDetail }) {
  const done = d.counts.applied + d.counts.failed + d.counts.skipped;
  return (
    <dl className="lf-import-counts">
      <div>
        <dt>Linhas</dt>
        <dd>{d.total}</dd>
      </div>
      <div className="lf-import-count--ok">
        <dt>Válidas</dt>
        <dd>{d.valid}</dd>
      </div>
      <div className="lf-import-count--bad">
        <dt>Com erro</dt>
        <dd>{d.counts.invalid}</dd>
      </div>
      <div className="lf-import-count--ok">
        <dt>Aplicadas</dt>
        <dd>{d.counts.applied}</dd>
      </div>
      <div className="lf-import-count--bad">
        <dt>Falharam</dt>
        <dd>{d.counts.failed}</dd>
      </div>
      <div>
        <dt>Ignoradas</dt>
        <dd>{d.counts.skipped}</dd>
        {d.status === 'applying' && d.total > 0 ? <Progress value={done} max={d.total - d.counts.invalid} label="Aplicação do lote" /> : null}
      </div>
    </dl>
  );
}

/**
 * Corpo das fichas TL-08-02 e TL-08-04: resumo, situação, tabela de linhas com filtro por resultado, baixar erros,
 * aplicar (somente válidas ou tudo válido) e retentar falhas transitórias. Consulta a ficha enquanto o lote muda.
 */
export function ImportDetailBody({
  api,
  portal,
  id,
  canApply,
  header,
  aside,
}: {
  api: ImportsApi;
  portal: Portal;
  id: Id;
  canApply: boolean;
  header: (d: AnyDetail) => ReactNode;
  aside?: (d: AnyDetail) => ReactNode;
}) {
  const qc = useQueryClient();
  const toast = useToast();
  const [result, setResult] = useState('');
  const [page, setPage] = useState({ page: 1, pageSize: 25 });
  const [confirm, setConfirm] = useState<ImportMode | 'retry'>();
  const [applyKey, renewApplyKey] = useIdempotencyKey();
  const key = [...importsKey(portal), 'detail', id];
  const query = useQuery({
    queryKey: [...key, result, page.page, page.pageSize],
    queryFn: ({ signal }) => (api.get as (id: Id, r: object, s?: AbortSignal) => Promise<AnyDetail>)(id, { result: result || undefined, page: page.page, pageSize: page.pageSize, sort: 'line' }, signal),
    placeholderData: keepPreviousData,
    refetchInterval: (q) => (q.state.data && MOVING.has(q.state.data.status) ? 2_000 : false),
  });
  const reload = () => void qc.invalidateQueries({ queryKey: key });
  const command = useMutation({
    mutationFn: ({ d, action }: { d: AnyDetail; action: ImportMode | 'retry' }) =>
      action === 'retry' ? api.retry(d.id, d.version, applyKey) : api.confirm(d.id, d.version, action, applyKey),
    onSuccess: (_, { action }) => {
      renewApplyKey();
      setConfirm(undefined);
      toast.success(action === 'retry' ? 'Retentativa iniciada.' : 'Aplicação iniciada. Acompanhe o resultado nesta tela.');
      void qc.invalidateQueries({ queryKey: importsKey(portal) });
    },
  });
  const [downloading, setDownloading] = useState(false);
  const [downloadError, setDownloadError] = useState<unknown>();
  const downloadErrors = async () => {
    setDownloading(true);
    setDownloadError(undefined);
    try {
      await api.errors(id);
    } catch (e) {
      setDownloadError(e);
    } finally {
      setDownloading(false);
    }
  };

  if (query.isPending) return <LoadingState rows={8} />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  const d = query.data;
  const moving = MOVING.has(d.status);
  const hasErrors = d.counts.invalid + d.counts.failed > 0;
  const can = {
    onlyValid: canApply && d.status === 'ready' && d.valid > 0,
    allValid: canApply && d.status === 'ready' && d.valid === d.total && d.total > 0,
    retry: canApply && d.retryable,
  };
  const columns: Column<Entry>[] = [
    { key: 'line', header: 'Linha', align: 'right', render: (e) => (e.first ? e.row.line : '') },
    { key: 'ref', header: 'Referência', wrap: true, render: (e) => (e.first ? (e.row.reference ?? '—') : '') },
    { key: 'volume', header: 'Volume', align: 'right', render: (e) => (e.first ? (e.row.volumeIndex ?? '—') : '') },
    { key: 'result', header: 'Resultado', render: (e) => (e.first ? <StatusBadge {...rowResult[e.row.result]} /> : '') },
    { key: 'field', header: 'Campo', render: (e) => (e.error ? <code className="lf-code">{e.error.field.replace(/^\//, '')}</code> : '—') },
    { key: 'value', header: 'Valor', wrap: true, muted: true, render: (e) => e.error?.value ?? '—' },
    {
      key: 'message',
      header: 'Mensagem',
      wrap: true,
      render: (e) =>
        e.error ? (
          e.error.message
        ) : e.row.createdId ? (
          <Link to={operationalPath(portal, d.kind, e.row.createdId)}>
            {d.kind === 'pickups' ? 'Coleta' : 'Encomenda'} {e.row.createdId.slice(0, 8)}
          </Link>
        ) : (
          '—'
        ),
    },
  ];
  const rows = entries(d.rows.items);
  return (
    <div className="lf-page">
      {header(d)}
      <div className="lf-detail">
        <div className="lf-detail-main">
          <section className="lf-panel" aria-labelledby="import-resumo">
            <div className="lf-panel-header">
              <h2 id="import-resumo">Resumo</h2>
              <StatusBadge {...importStatus[d.status]} />
            </div>
            <div className="lf-panel-body lf-stack-sm">
              <Summary d={d} />
              <p className="lf-hint">
                {importKind[d.kind]} · {d.fileName} · modelo {d.templateVersion} · enviado em {formatDateTime(d.createdAt)}
                {d.finishedAt ? ` · concluído em ${formatDateTime(d.finishedAt)}` : ''}
              </p>
              <div aria-live="polite">
                {d.status === 'received' || d.status === 'validating' ? (
                  <Alert tone="info">Validando o arquivo. A prévia não cria pedidos; esta tela se atualiza sozinha.</Alert>
                ) : null}
                {d.status === 'applying' ? <Alert tone="info">Aplicando os pedidos válidos. Esta tela se atualiza sozinha.</Alert> : null}
                {d.status === 'ready' && d.counts.invalid > 0 ? (
                  <Alert tone="warning" title="Há linhas com erro.">
                    Aplicar somente as válidas ignora as linhas com erro (e o pedido inteiro, quando uma das linhas dele tem erro). Para aplicar tudo, corrija o arquivo e envie de novo.
                  </Alert>
                ) : null}
                {d.status === 'ready' && d.counts.invalid === 0 ? <Alert tone="success">Todas as linhas estão válidas. Nenhum pedido foi criado ainda.</Alert> : null}
                {d.status === 'invalid' ? (
                  <Alert tone="warning" title="Nenhuma linha pode ser aplicada.">
                    {failureMessage(d.failureCode) ?? 'Corrija os erros e envie um novo arquivo.'}
                  </Alert>
                ) : null}
                {d.status === 'completed' ? <Alert tone="success">Lote aplicado. Os pedidos criados estão vinculados às linhas.</Alert> : null}
                {d.status === 'partial' || d.status === 'failed' ? (
                  <Alert tone={d.status === 'failed' ? 'danger' : 'warning'}>{failureMessage(d.failureCode) ?? 'Algumas linhas não foram aplicadas. Veja os erros abaixo.'}</Alert>
                ) : null}
              </div>
            </div>
          </section>
          <section className="lf-panel" aria-labelledby="import-linhas">
            <div className="lf-panel-header">
              <h2 id="import-linhas">Linhas</h2>
              <div className="lf-row">
                <SelectField
                  label="Resultado"
                  value={result}
                  onChange={(e) => {
                    setResult(e.target.value);
                    setPage((p) => ({ ...p, page: 1 }));
                  }}
                  placeholder="Todos"
                  options={resultOptions}
                  fieldClassName="lf-import-filter"
                />
              </div>
            </div>
            {rows.length === 0 ? (
              <div className="lf-panel-body">
                <EmptyState title={result ? 'Nenhuma linha com este resultado.' : moving ? 'As linhas aparecem ao fim da validação.' : 'Nenhuma linha registrada.'} filtered={!!result} />
              </div>
            ) : (
              <>
                <DataTable caption="Linhas do arquivo" columns={columns} rows={rows} rowKey={(e) => e.key} flush />
                <Pagination page={page.page} pageSize={page.pageSize} total={d.rows.total} onChange={(c) => setPage((p) => ({ page: c.page ?? 1, pageSize: c.pageSize ?? p.pageSize }))} />
              </>
            )}
          </section>
        </div>
        <aside className="lf-detail-side" aria-label="Ações do lote">
          <section className="lf-panel lf-actions-panel" aria-labelledby="import-acoes">
            <div className="lf-panel-header">
              <h2 id="import-acoes">Ações</h2>
            </div>
            <div className="lf-panel-body">
              {can.allValid ? (
                <Button variant="primary" onClick={() => { command.reset(); setConfirm('all-valid'); }}>
                  Aplicar tudo
                </Button>
              ) : null}
              {can.onlyValid && !can.allValid ? (
                <Button variant="primary" onClick={() => { command.reset(); setConfirm('only-valid'); }}>
                  Aplicar somente válidas ({d.valid})
                </Button>
              ) : null}
              {can.retry ? (
                <Button variant="primary" onClick={() => { command.reset(); setConfirm('retry'); }}>
                  Retentar falhas temporárias
                </Button>
              ) : null}
              <Button variant="secondary" onClick={() => void downloadErrors()} loading={downloading} disabled={!hasErrors}>
                <Icon name="download" /> Baixar erros (CSV)
              </Button>
              {downloadError ? <MutationError error={downloadError} /> : null}
              {!canApply ? <p className="lf-hint">Seu perfil pode consultar o lote, mas não aplicá-lo.</p> : null}
            </div>
          </section>
          {aside?.(d)}
        </aside>
      </div>
      <ConfirmDialog
        open={confirm !== undefined}
        onCancel={() => setConfirm(undefined)}
        onConfirm={() => confirm && command.mutate({ d, action: confirm })}
        title={confirm === 'retry' ? 'Retentar falhas temporárias' : confirm === 'all-valid' ? 'Aplicar tudo' : 'Aplicar somente válidas'}
        confirmLabel={confirm === 'retry' ? 'Retentar' : 'Aplicar'}
        busy={command.isPending}
        error={command.error ? <MutationError error={command.error} onReload={reload} /> : undefined}
      >
        {confirm === 'retry' ? (
          <p>Os pedidos que falharam por instabilidade serão processados de novo. Pedidos já criados não são duplicados.</p>
        ) : confirm === 'all-valid' ? (
          <p>
            Serão criados os pedidos das <strong>{d.total}</strong> linhas do arquivo. A operação não pode ser desfeita pelo lote.
          </p>
        ) : (
          <p>
            Serão criados os pedidos das <strong>{d.valid}</strong> linhas válidas; as <strong>{d.counts.invalid}</strong> linhas com erro serão ignoradas.
          </p>
        )}
      </ConfirmDialog>
    </div>
  );
}
