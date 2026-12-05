import { useState } from 'react';
import { useParams } from 'react-router';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { adminAccessApi } from '../../api/endpoints';
import type { Delivery, InvitationView } from '../../api/types';
import { useAuth, usePermissions } from '../../auth/session';
import { Button } from '../../components/Button';
import type { Column } from '../../components/DataTable';
import { ConfirmDialog, Dialog } from '../../components/Dialog';
import { Alert, StatusBadge } from '../../components/feedback';
import { ErrorSummary, TextField } from '../../components/form';
import { ListBody, PageHeader } from '../../components/Page';
import { useToast } from '../../components/toast';
import { formatDateTime } from '../../lib/format';
import { invitationStatus } from '../../lib/labels';
import { useListParams } from '../../lib/listParams';
import { useFormErrors } from '../../lib/useFormErrors';
import { MutationError, OneTimeCode } from '../shared/common';
import { DeliveryChoice, EMAIL_RE } from './access-shared';

/**
 * TL-02-09 · Acesso inicial do cliente (`/admin/cadastros/clientes/:id/acesso`). Identifica empresa e cliente antes de
 * confirmar; emite, reemite após revogação e cancela convite pendente (EP-02-33/34/35).
 */
export function ClientAccessPage() {
  const { id = '' } = useParams();
  const auth = useAuth();
  const perms = usePermissions();
  const qc = useQueryClient();
  const toast = useToast();
  const list = useListParams();
  const [issuing, setIssuing] = useState(false);
  const [email, setEmail] = useState('');
  const [delivery, setDelivery] = useState<Delivery>('manual');
  const [issued, setIssued] = useState<InvitationView>();
  const [target, setTarget] = useState<InvitationView>();
  const errors = useFormErrors('acesso-cliente', ['email']);

  // Cadastro de clientes é do M04 (PK-03); sem ele, a tela identifica o cliente pelo código.
  const client = useQuery({ queryKey: ['admin', 'clients', id], queryFn: () => adminAccessApi.getClient(id), enabled: perms.has('clientes.read'), retry: false });
  const clientName = client.data?.name ?? `Cliente ${id.slice(0, 8)}`;

  const query = useQuery({
    queryKey: ['admin', 'client-invites', id, list.page, list.pageSize],
    queryFn: ({ signal }) => adminAccessApi.listClientInvites(id, { page: list.page, pageSize: list.pageSize }, signal),
    placeholderData: keepPreviousData,
  });
  const pending = query.data?.items.find((i) => i.status === 'pending');
  const accepted = query.data?.items.find((i) => i.status === 'accepted');

  const issue = useMutation({
    mutationFn: () => adminAccessApi.inviteClientAdmin(id, { email: email.trim(), delivery }),
    onSuccess: (inv) => {
      setIssued(inv);
      void qc.invalidateQueries({ queryKey: ['admin', 'client-invites', id] });
    },
    onError: errors.fromError,
  });
  const revoke = useMutation({
    mutationFn: ({ inviteId, reason }: { inviteId: string; reason: string }) => adminAccessApi.revokeClientInvite(id, inviteId, reason),
    onSuccess: () => {
      toast.success('Convite cancelado.');
      setTarget(undefined);
      void qc.invalidateQueries({ queryKey: ['admin', 'client-invites', id] });
    },
  });

  const closeIssue = () => {
    setIssuing(false);
    setIssued(undefined);
    setEmail('');
    errors.clear();
    issue.reset();
  };

  const columns: Column<InvitationView>[] = [
    { key: 'email', header: 'E-mail', wrap: true, render: (i) => i.email },
    { key: 'status', header: 'Situação', render: (i) => <StatusBadge {...invitationStatus[i.status]} /> },
    { key: 'expires', header: 'Expira em', render: (i) => formatDateTime(i.expiresAt) },
    {
      key: 'actions',
      header: 'Ações',
      hideHeader: true,
      actions: true,
      render: (i) =>
        i.status === 'pending' ? (
          <Button size="sm" variant="ghost" onClick={() => setTarget(i)}>
            Cancelar convite
          </Button>
        ) : null,
    },
  ];

  return (
    <div className="lf-page">
      <PageHeader
        title="Acesso inicial do cliente"
        crumbs={[{ label: 'Cadastros' }, { label: 'Clientes' }, { label: clientName }, { label: 'Acesso' }]}
        description={`${auth.context?.tenantName ?? ''} · ${clientName}`}
        actions={
          !pending ? (
            <Button variant="primary" onClick={() => setIssuing(true)}>
              {query.data && query.data.total > 0 ? 'Emitir novo convite' : 'Emitir convite'}
            </Button>
          ) : null
        }
      />
      {accepted ? (
        <Alert tone="success" title="Administrador inicial ativo.">
          {accepted.email} aceitou o convite. Convites seguintes são geridos pelo administrador do cliente.
        </Alert>
      ) : pending ? (
        <Alert tone="warning" title="Convite pendente.">
          Aguardando aceite de {pending.email} até {formatDateTime(pending.expiresAt)}.
        </Alert>
      ) : null}
      <ListBody
        query={query}
        table={{ caption: 'Convites de acesso do cliente', columns, rowKey: (i) => i.id }}
        emptyTitle="Nenhum convite emitido para este cliente."
        emptyText="O cliente precisa estar ativo e com o portal habilitado."
        filtered={false}
        onClearFilters={list.clearFilters}
        page={list.page}
        pageSize={list.pageSize}
        onPage={(c) => list.update(c, false)}
      />
      <Dialog
        open={issuing}
        onClose={closeIssue}
        title="Emitir convite do administrador do cliente"
        description={`Empresa ${auth.context?.tenantName ?? ''} · Cliente ${clientName}`}
        busy={issue.isPending}
        footer={
          issued ? (
            <Button variant="primary" onClick={closeIssue}>
              Concluir
            </Button>
          ) : (
            <>
              <Button variant="secondary" onClick={closeIssue} disabled={issue.isPending}>
                Cancelar
              </Button>
              <Button
                variant="primary"
                loading={issue.isPending}
                onClick={() => {
                  if (errors.setLocal(EMAIL_RE.test(email.trim()) ? {} : { email: 'Informe um e-mail válido.' })) issue.mutate();
                }}
              >
                Emitir convite
              </Button>
            </>
          )
        }
      >
        {issued ? (
          issued.manualCode ? (
            <OneTimeCode title={`Convite emitido para ${issued.email}.`} code={issued.manualCode} expiresAt={issued.expiresAt} />
          ) : (
            <p role="status">Convite enviado para {issued.email}.</p>
          )
        ) : (
          <div className="lf-stack">
            <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={{ email: 'E-mail' }} />
            <TextField id={errors.id('email')} label="E-mail do administrador do cliente" type="email" required maxLength={254} value={email} onChange={(e) => setEmail(e.target.value)} error={errors.error('email')} />
            <DeliveryChoice value={delivery} onChange={setDelivery} />
          </div>
        )}
      </Dialog>
      <ConfirmDialog
        open={target !== undefined}
        onCancel={() => {
          setTarget(undefined);
          revoke.reset();
        }}
        onConfirm={(reason) => target && revoke.mutate({ inviteId: target.id, reason })}
        title="Cancelar convite"
        confirmLabel="Cancelar convite"
        danger
        requireReason
        busy={revoke.isPending}
        error={<MutationError error={revoke.error} />}
      >
        O convite de <strong>{target?.email}</strong> para {clientName} deixará de funcionar. Depois é possível emitir um novo código.
      </ConfirmDialog>
    </div>
  );
}
