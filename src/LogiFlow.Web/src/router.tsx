import type { ReactElement } from 'react';
import { createBrowserRouter, Navigate, Outlet, type RouteObject } from 'react-router';
import { RequirePermission, RequirePortal, RequireSession, usePermissions, useSessionLifecycle } from './auth/session';
import { AuthLayout, PublicLayout } from './layouts/PublicLayouts';
import { siteRoutes } from './site/routes';
import { PortalShell } from './layouts/PortalShell';
import { PortalHome } from './pages/HomePortal';
import { NotFoundPage } from './pages/errors';
import { LoginPage } from './pages/auth/LoginPage';
import { ContextsPage } from './pages/auth/ContextsPage';
import { MfaEnrollPage } from './pages/auth/MfaSetup';
import { AccountPage } from './pages/auth/AccountPage';
import { RecoverPage } from './pages/auth/RecoverPage';
import { InvitePage } from './pages/auth/InvitePage';
import { UsersPage } from './pages/admin/UsersPage';
import { InvitationsPage } from './pages/admin/InvitationsPage';
import { RoleEditorPage, RolesPage } from './pages/admin/RolesPages';
import { ClientAccessPage } from './pages/admin/ClientAccessPage';
import { BranchesPage, CompanyPage, DepotsPage } from './pages/admin/OrgPages';
import { FilePage } from './pages/admin/FilePage';
import { NotificationsPage } from './pages/shared/NotificationsPage';
import { JobsPage } from './pages/shared/JobsPage';
import { TeamInvitationsPage, TeamPage } from './pages/client/TeamPage';
// PK-12 · M24
import { AuditTrailPage } from './pages/admin/AuditPages';
import { PrivacyCasePage, PrivacyCasesPage } from './pages/admin/PrivacyPages';

function Root() {
  useSessionLifecycle();
  return <Outlet />;
}

const guard = (caps: string[], el: ReactElement) => <RequirePermission any={caps}>{el}</RequirePermission>;

export const routes: RouteObject[] = [
  {
    element: <Root />,
    children: [
      // Site público (M01): prerenderizado no build e hidratado; inclui o 404 público (`*`).
      { element: <PublicLayout />, children: siteRoutes },
      {
        element: <AuthLayout />,
        children: [
          { path: 'entrar', element: <LoginPage /> },
          { path: 'recuperar-acesso', element: <RecoverPage /> },
          { path: 'convite', element: <InvitePage /> },
          { path: 'conta/contextos', element: <RequireSession stages={['context-required', 'ready']}><ContextsPage /></RequireSession> },
          { path: 'conta/mfa', element: <RequireSession><MfaEnrollPage /></RequireSession> },
          { path: 'conta', element: <RequireSession stages={['context-required', 'ready']}><AccountPage /></RequireSession> },
        ],
      },
      {
        path: 'admin',
        element: (
          <RequirePortal portal="admin">
            <PortalShell portal="admin" />
          </RequirePortal>
        ),
        children: [
          { index: true, element: <PortalHome portal="admin" /> },
          { path: 'acessos', element: guard(['acesso.read', 'acesso.read-roles'], <UsersOrRoles />) },
          { path: 'acessos/usuarios', element: guard(['acesso.read'], <UsersPage />) },
          { path: 'acessos/convites', element: guard(['acesso.invite'], <InvitationsPage />) },
          { path: 'acessos/perfis', element: guard(['acesso.read-roles'], <RolesPage />) },
          { path: 'acessos/perfis/:id', element: guard(['acesso.read-roles'], <RoleEditorPage />) },
          { path: 'cadastros/clientes/:id/acesso', element: guard(['acesso.provision-client'], <ClientAccessPage />) },
          { path: 'estrutura/empresa', element: guard(['organizacao.read'], <CompanyPage />) },
          { path: 'estrutura/filiais', element: guard(['organizacao.read-branches'], <BranchesPage />) },
          { path: 'estrutura/depositos', element: guard(['organizacao.read-depots'], <DepotsPage />) },
          { path: 'notificacoes', element: guard(['notificacoes.read'], <NotificationsPage portal="admin" />) },
          { path: 'processamentos', element: guard(['notificacoes.read-jobs'], <JobsPage portal="admin" />) },
          { path: 'arquivos/:id', element: guard(['notificacoes.read-file'], <FilePage />) },
          // PK-12 · M24 · Auditoria e privacidade
          { path: 'administracao/auditoria', element: guard(['auditoria.read'], <AuditTrailPage />) },
          { path: 'administracao/privacidade', element: guard(['auditoria.read-privacy'], <PrivacyCasesPage />) },
          { path: 'administracao/privacidade/:id', element: guard(['auditoria.read-privacy'], <PrivacyCasePage />) },
          { path: '*', element: <NotFoundPage backTo="/admin" backLabel="Voltar ao painel" /> },
        ],
      },
      {
        path: 'cliente',
        element: (
          <RequirePortal portal="client">
            <PortalShell portal="client" />
          </RequirePortal>
        ),
        children: [
          { index: true, element: <PortalHome portal="client" /> },
          { path: 'equipe', element: guard(['acesso.read-team'], <TeamPage />) },
          { path: 'equipe/convites', element: guard(['acesso.invite-team'], <TeamInvitationsPage />) },
          { path: 'notificacoes', element: guard(['notificacoes.read-client'], <NotificationsPage portal="client" />) },
          { path: 'processamentos', element: guard(['notificacoes.read-client-jobs'], <JobsPage portal="client" />) },
          { path: '*', element: <NotFoundPage backTo="/cliente" backLabel="Voltar ao painel" /> },
        ],
      },
    ],
  },
];

function UsersOrRoles() {
  const p = usePermissions();
  return <Navigate to={p.has('acesso.read') ? '/admin/acessos/usuarios' : '/admin/acessos/perfis'} replace />;
}

export function createRouter() {
  return createBrowserRouter(routes);
}
