import { useParams } from 'react-router';
import { useMutation, useQuery } from '@tanstack/react-query';
import { filesApi } from '../../api/endpoints';
import { isApiError } from '../../api/problem';
import { Button } from '../../components/Button';
import { ErrorState, LoadingState, StatusBadge } from '../../components/feedback';
import { PageHeader } from '../../components/Page';
import { formatBytes, formatDateTime } from '../../lib/format';
import { filePurposes, fileStatus } from '../../lib/labels';
import { NotFoundPage } from '../errors';
import { MutationError } from '../shared/common';

/** Ficha de arquivo (EP-23-14) com download autenticado (EP-23-15) somente quando liberado. */
export function FilePage() {
  const { id = '' } = useParams();
  const q = useQuery({
    queryKey: ['files', id],
    queryFn: () => filesApi.get(id),
    refetchInterval: (query) => (query.state.data?.state === 'quarantined' ? 3_000 : false),
  });
  const dl = useMutation({ mutationFn: () => filesApi.download(id, q.data?.safeName ?? 'arquivo') });
  if (q.isError && isApiError(q.error) && q.error.status === 404) return <NotFoundPage backTo="/admin/notificacoes" backLabel="Voltar às notificações" />;
  const f = q.data;
  return (
    <div className="lf-page">
      <PageHeader title={f?.safeName ?? 'Arquivo'} crumbs={[{ label: 'Notificações', to: '/admin/notificacoes' }, { label: 'Arquivo' }]} />
      <section className="lf-panel lf-panel-body lf-stack">
        {q.isPending ? (
          <LoadingState />
        ) : q.isError ? (
          <ErrorState error={q.error} onRetry={() => void q.refetch()} />
        ) : f ? (
          <>
            <dl className="lf-dl">
              <dt>Situação</dt>
              <dd>
                <StatusBadge {...fileStatus[f.state]} />
              </dd>
              <dt>Finalidade</dt>
              <dd>{filePurposes[f.purpose] ?? f.purpose}</dd>
              <dt>Tipo</dt>
              <dd>{f.mime}</dd>
              <dt>Tamanho</dt>
              <dd>{formatBytes(f.sizeBytes)}</dd>
              <dt>SHA-256</dt>
              <dd>
                <code>{f.sha256}</code>
              </dd>
              <dt>Enviado em</dt>
              <dd>{formatDateTime(f.createdAt)}</dd>
              {f.expiresAt ? (
                <>
                  <dt>Expira em</dt>
                  <dd>{formatDateTime(f.expiresAt)}</dd>
                </>
              ) : null}
            </dl>
            {f.state === 'clean' ? (
              <div>
                <Button variant="primary" onClick={() => dl.mutate()} loading={dl.isPending}>
                  Baixar arquivo
                </Button>
              </div>
            ) : f.state === 'quarantined' ? (
              <p className="lf-muted" role="status">
                Arquivo em verificação. O download fica disponível após a liberação.
              </p>
            ) : null}
            <MutationError error={dl.error} />
          </>
        ) : null}
      </section>
    </div>
  );
}
