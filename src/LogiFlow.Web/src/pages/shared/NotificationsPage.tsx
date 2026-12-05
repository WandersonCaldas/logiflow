import { useState } from 'react';
import { Link } from 'react-router';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { notificationsApi, type PortalSegment } from '../../api/endpoints';
import { isStale } from '../../api/problem';
import type { NotificationView, Portal, PreferencesView } from '../../api/types';
import { usePermissions } from '../../auth/session';
import { Button } from '../../components/Button';
import type { Column } from '../../components/DataTable';
import { Alert, ErrorState, LoadingState, StatusBadge } from '../../components/feedback';
import { Checkbox } from '../../components/form';
import { ListBody, PageHeader } from '../../components/Page';
import { useToast } from '../../components/toast';
import { formatDateTime } from '../../lib/format';
import { useListParams } from '../../lib/listParams';
import { MutationError } from './common';

/**
 * Categorias com opt-in de e-mail (RN-23-01). Mesmas chaves validadas pelo backend
 * (NotificationCatalog.Categories); chaves desconhecidas recebidas da API também são exibidas.
 */
export const EMAIL_EVENTS: { key: string; label: string; portals: Portal[] }[] = [
  { key: 'incident', label: 'Ocorrência publicada', portals: ['admin', 'client'] },
  { key: 'pickup', label: 'Coleta aceita', portals: ['admin', 'client'] },
  { key: 'delivery', label: 'Eventos de entrega', portals: ['admin', 'client'] },
  { key: 'return', label: 'Eventos de devolução', portals: ['admin', 'client'] },
  { key: 'sla', label: 'Risco de prazo (SLA)', portals: ['admin'] },
  { key: 'invoice', label: 'Fatura emitida', portals: ['admin', 'client'] },
  { key: 'job', label: 'Processamento concluído', portals: ['admin', 'client'] },
];

const seg = (p: Portal): PortalSegment => (p === 'admin' ? 'admin' : 'cliente');

/** Resolve o link do recurso por tipo conhecido; destinos não são fornecidos pelo usuário. */
export function resourceLink(portal: Portal, n: NotificationView): string | undefined {
  if (!n.resourceType || !n.resourceId) return undefined;
  const base = portal === 'admin' ? '/admin' : '/cliente';
  switch (n.resourceType) {
    case 'job':
      return `${base}/processamentos?detalhe=${encodeURIComponent(n.resourceId)}`;
    case 'file':
      return portal === 'admin' ? `/admin/arquivos/${encodeURIComponent(n.resourceId)}` : undefined;
    default:
      return undefined;
  }
}

function Preferences({ portal }: { portal: Portal }) {
  const qc = useQueryClient();
  const toast = useToast();
  const key = ['notifications', seg(portal), 'preferences'];
  const q = useQuery({ queryKey: key, queryFn: () => notificationsApi.preferences(seg(portal)) });
  const [draft, setDraft] = useState<string[]>();
  const save = useMutation({
    mutationFn: (p: PreferencesView) => notificationsApi.savePreferences(seg(portal), p.version, draft ?? p.emailEvents),
    onSuccess: (saved) => {
      qc.setQueryData(key, saved);
      setDraft(undefined);
      toast.success('Preferências salvas.');
    },
  });
  if (q.isPending) return <LoadingState rows={3} />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const prefs = q.data;
  const selected = draft ?? prefs.emailEvents;
  const known = EMAIL_EVENTS.filter((e) => e.portals.includes(portal));
  const extra = prefs.emailEvents.filter((k) => !known.some((e) => e.key === k)).map((k) => ({ key: k, label: k }));
  return (
    <form
      className="lf-stack"
      onSubmit={(e) => {
        e.preventDefault();
        save.mutate(prefs);
      }}
    >
      <p className="lf-muted">Os avisos no portal são obrigatórios e continuam ativos. Escolha quais eventos também chegam por e-mail.</p>
      {!prefs.smtpAvailable ? <Alert tone="info">Envio de e-mail não está configurado nesta instalação. As preferências ficam salvas para quando estiver.</Alert> : null}
      <fieldset className="lf-fieldset">
        <legend>Receber por e-mail</legend>
        <div className="lf-stack-sm">
          {[...known, ...extra].map((ev) => (
            <Checkbox
              key={ev.key}
              label={ev.label}
              checked={selected.includes(ev.key)}
              onChange={(e) => setDraft(e.target.checked ? [...selected, ev.key] : selected.filter((k) => k !== ev.key))}
            />
          ))}
        </div>
      </fieldset>
      <MutationError
        error={save.error}
        onReload={
          isStale(save.error)
            ? () => {
                save.reset();
                void q.refetch();
              }
            : undefined
        }
      />
      <div className="lf-form-actions">
        <Button type="submit" variant="primary" loading={save.isPending} disabled={!draft}>
          Salvar preferências
        </Button>
      </div>
    </form>
  );
}

/** TL-23-01/02 · Notificações (`/admin/notificacoes`, `/cliente/notificacoes`). */
export function NotificationsPage({ portal }: { portal: Portal }) {
  const perms = usePermissions();
  const qc = useQueryClient();
  const toast = useToast();
  const list = useListParams(['unread']);
  const [showPrefs, setShowPrefs] = useState(false);
  const s = seg(portal);
  const canMark = perms.has(portal === 'admin' ? 'notificacoes.mark' : 'notificacoes.mark-client');
  const canPrefs = perms.has(portal === 'admin' ? 'notificacoes.preferences' : 'notificacoes.preferences-client');
  const query = useQuery({
    queryKey: ['notifications', s, 'list', list.page, list.pageSize, list.filters],
    queryFn: ({ signal }) => notificationsApi.list(s, { page: list.page, pageSize: list.pageSize, unread: list.filters.unread === 'true' ? true : undefined }, signal),
    placeholderData: keepPreviousData,
  });
  const mark = useMutation({
    mutationFn: (target: { ids: string[] } | { all: true }) => notificationsApi.markRead(s, target),
    onSuccess: (_d, target) => {
      if ('all' in target) toast.success('Todas as notificações foram marcadas como lidas.');
      void qc.invalidateQueries({ queryKey: ['notifications', s] });
    },
  });

  const columns: Column<NotificationView>[] = [
    { key: 'date', header: 'Data', muted: true, render: (n) => formatDateTime(n.deliveredAt) },
    {
      key: 'subject',
      header: 'Assunto',
      wrap: true,
      render: (n) => (
        <span className="lf-stack-sm" style={{ gap: 0 }}>
          <span style={{ fontWeight: n.readAt ? 400 : 600 }}>{n.title}</span>
          <span className="lf-muted">{n.body}</span>
        </span>
      ),
    },
    {
      key: 'resource',
      header: 'Recurso',
      render: (n) => {
        const to = resourceLink(portal, n);
        return to ? <Link to={to}>Abrir</Link> : <span className="lf-muted">—</span>;
      },
    },
    { key: 'read', header: 'Leitura', render: (n) => (n.readAt ? <StatusBadge label="Lida" tone="neutral" /> : <StatusBadge label="Não lida" tone="info" />) },
    {
      key: 'actions',
      header: 'Ações',
      hideHeader: true,
      actions: true,
      render: (n) =>
        !n.readAt && canMark ? (
          <Button size="sm" variant="ghost" onClick={() => mark.mutate({ ids: [n.id] })} disabled={mark.isPending}>
            Marcar como lida<span className="lf-visually-hidden">: {n.title}</span>
          </Button>
        ) : null,
    },
  ];

  return (
    <div className="lf-page">
      <PageHeader
        title="Notificações"
        count={query.data?.total}
        description={portal === 'client' ? 'Alertas publicados para o seu contexto.' : undefined}
        actions={
          <>
            {canPrefs ? (
              <Button variant="secondary" onClick={() => setShowPrefs((v) => !v)} aria-expanded={showPrefs} aria-controls="preferencias">
                Preferências
              </Button>
            ) : null}
            {canMark ? (
              <Button variant="primary" onClick={() => mark.mutate({ all: true })} loading={mark.isPending}>
                Marcar todas como lidas
              </Button>
            ) : null}
          </>
        }
      />
      {showPrefs && canPrefs ? (
        <section id="preferencias" className="lf-panel lf-panel-body" aria-label="Preferências de notificação">
          <Preferences portal={portal} />
        </section>
      ) : null}
      {mark.isError ? <MutationError error={mark.error} /> : null}
      <ListBody
        filters={
          <div className="lf-toolbar-check">
            <Checkbox label="Somente não lidas" checked={list.filters.unread === 'true'} onChange={(e) => list.update({ unread: e.target.checked ? 'true' : undefined })} />
          </div>
        }
        activeFilters={Object.keys(list.filters).length}
        query={query}
        table={{ caption: 'Notificações', columns, rowKey: (n) => n.id }}
        emptyTitle="Nenhuma notificação por aqui."
        emptyText="Avisos de ocorrências, coletas, entregas, prazos, faturas e processamentos aparecem nesta lista."
        filtered={list.hasFilters}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
    </div>
  );
}
