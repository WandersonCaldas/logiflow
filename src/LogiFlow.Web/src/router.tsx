import type { ReactElement } from 'react';
import { createBrowserRouter, Navigate, Outlet, type RouteObject } from 'react-router';
import { RequirePermission, RequirePortal, RequireSession, usePermissions, useSessionLifecycle } from './auth/session';
import { AuthLayout, PublicLayout } from './layouts/PublicLayouts';
import { siteRoutes } from './site/routes';
import { PortalShell } from './layouts/PortalShell';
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

// ---- PK-03 · imports ----
import { ClientsPage } from './pages/admin/cadastros/ClientsPage';
import { RecipientsPage } from './pages/admin/cadastros/RecipientsPage';
import { CouriersPage } from './pages/admin/cadastros/CouriersPage';
import { AvailabilityPage } from './pages/admin/cadastros/AvailabilityPage';
import { VehiclesPage } from './pages/admin/cadastros/VehiclesPage';
import { AreasPage } from './pages/admin/cadastros/AreasPage';
import { ServicesPage } from './pages/admin/cadastros/ServicesPage';
import { firstConfigPath } from './pages/admin/cadastros/shared';
import { SettingsPage } from './pages/admin/config/SettingsPage';
import { CalendarsPage } from './pages/admin/config/CalendarsPage';
import { ReasonsPage } from './pages/admin/config/ReasonsPage';
import { SlaPoliciesPage } from './pages/admin/config/SlaPoliciesPage';
import { BookPage } from './pages/client/BookPage';
import { CoveragePage } from './pages/client/CoveragePage';
// ---- fim PK-03 ----
// ---- PK-05 · imports ----
import { TariffsPage } from './pages/admin/financeiro/TariffsPage';
import { SimulatorPage } from './pages/admin/financeiro/SimulatorPage';
// ---- fim PK-05 ----
// ---- PK-04 · imports ----
import { PickupDetailPage, PickupsPage } from './pages/admin/operacao/PickupsPages';
import { ShipmentDetailPage, ShipmentNewPage, ShipmentsPage } from './pages/admin/operacao/ShipmentsPages';
import { ScanPage } from './pages/admin/operacao/ScanPage';
import {
  ClientPickupDetailPage,
  ClientPickupNewPage,
  ClientPickupsPage,
  ClientShipmentDetailPage,
  ClientShipmentNewPage,
  ClientShipmentsPage,
} from './pages/client/OperacaoPages';
// ---- fim PK-04 ----
// ---- PK-06 · imports ----
import { ImportDetailPage, ImportsPage } from './pages/admin/operacao/ImportsPages';
import { ClientImportDetailPage, ClientImportsPage } from './pages/client/ImportsPages';
// ---- fim PK-06 ----
// ---- PK-08 · imports ----
import { OptimizationPage, RouteEditorPage, RoutesPage } from './pages/admin/operacao/RoutesPages';
import { ManifestDetailPage, ManifestsPage } from './pages/admin/operacao/ManifestsPages';
// ---- fim PK-08 ----
// ---- PK-07 · imports ----
import { CustodyPositionPage, CustodyStationPage, CustodyVolumePage, ReconciliationDetailPage, ReconciliationsPage } from './pages/admin/operacao/CustodyPages';
import { DispatchDetailPage, DispatchQueuePage } from './pages/admin/operacao/DispatchPages';
import { TransferDetailPage, TransferNewPage, TransfersPage } from './pages/admin/operacao/TransferPages';
// ---- fim PK-07 ----
// ---- PK-09 · imports ----
import { DeliveriesPage, DeliveryDetailPage, ProofDetailPage, ProofsPage } from './pages/admin/operacao/EntregasPages';
import { IncidentDetailPage, IncidentsPage, ReverseDetailPage, ReversePage } from './pages/admin/operacao/PosEntregaPages';
import {
  ClientIncidentDetailPage,
  ClientIncidentsPage,
  ClientProofsPage,
  ClientRedeliveryNewPage,
  ClientReverseDetailPage,
  ClientReversePage,
} from './pages/client/EntregasPages';
// ---- fim PK-09 ----
// ---- PK-11 · imports ----
import { AdminHome } from './pages/admin/indicadores/DashboardPage';
import { SlaPage } from './pages/admin/indicadores/SlaPage';
import { ReportsPage } from './pages/indicadores/ReportsPage';
import { ClientHome, ClientReportsPage } from './pages/client/IndicadoresPages';
// ---- fim PK-11 ----
// ---- PK-10 · imports ----
import { ChargesPage, InvoiceDetailPage, InvoicesPage, ReceivablesPage } from './pages/admin/financeiro/BillingPages';
import { CommissionsPage, PoliciesPage, SettlementDetailPage, SettlementsPage } from './pages/admin/financeiro/CommissionPages';
import { ClientFinancePage, ClientInvoicePage, ClientStatementPage } from './pages/client/FinanceiroPages';
// ---- fim PK-10 ----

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
          { index: true, element: <AdminHome /> }, // PK-11 · painel operacional (TL-20-03) ou painel-base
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
          // ---- PK-03 · Cadastros e Configurações ----
          { path: 'cadastros/clientes', element: guard(['clientes.read'], <ClientsPage />) },
          { path: 'cadastros/destinatarios', element: guard(['clientes.read-recipients'], <RecipientsPage />) },
          { path: 'cadastros/entregadores', element: guard(['frota.read'], <CouriersPage />) },
          { path: 'cadastros/disponibilidade', element: guard(['frota.read-availability'], <AvailabilityPage />) },
          { path: 'cadastros/veiculos', element: guard(['frota.read-vehicles'], <VehiclesPage />) },
          { path: 'cadastros/areas', element: guard(['servicos.read-areas'], <AreasPage />) },
          { path: 'cadastros/servicos', element: guard(['servicos.read'], <ServicesPage />) },
          { path: 'configuracoes', element: guard(['configuracoes.read', 'configuracoes.read-calendar', 'configuracoes.read-reasons', 'indicadores.read-policy'], <ConfigIndex />) },
          { path: 'configuracoes/calendarios', element: guard(['configuracoes.read-calendar'], <CalendarsPage />) },
          { path: 'configuracoes/motivos', element: guard(['configuracoes.read-reasons'], <ReasonsPage />) },
          { path: 'configuracoes/prazos', element: guard(['indicadores.read-policy'], <SlaPoliciesPage />) },
          // ---- fim PK-03 ----
          // ---- PK-05 · Financeiro (M07) ----
          { path: 'financeiro/tarifas', element: guard(['tarifas.read'], <TariffsPage />) },
          { path: 'financeiro/simulador', element: guard(['tarifas.quote', 'tarifas.adjust'], <SimulatorPage />) },
          // ---- fim PK-05 ----
          // ---- PK-04 · Operação (M09/M10/M11) ----
          { path: 'operacao/coletas', element: guard(['coletas.read'], <PickupsPage />) },
          { path: 'operacao/coletas/:id', element: guard(['coletas.read'], <PickupDetailPage />) },
          { path: 'operacao/encomendas', element: guard(['encomendas.read'], <ShipmentsPage />) },
          { path: 'operacao/encomendas/nova', element: guard(['encomendas.create'], <ShipmentNewPage />) },
          { path: 'operacao/encomendas/:id', element: guard(['encomendas.read'], <ShipmentDetailPage />) },
          { path: 'operacao/leitura', element: guard(['minutas-etiquetas.scan'], <ScanPage />) },
          // ---- fim PK-04 ----
          // ---- PK-06 · Importações (M08) ----
          { path: 'operacao/importacoes', element: guard(['importacoes.read'], <ImportsPage />) },
          { path: 'operacao/importacoes/:id', element: guard(['importacoes.read'], <ImportDetailPage />) },
          // ---- fim PK-06 ----
          // ---- PK-08 · Planejamento, roteirização e romaneios (M14/M15) ----
          { path: 'operacao/rotas', element: guard(['roteirizacao.read'], <RoutesPage />) },
          { path: 'operacao/rotas/nova', element: guard(['roteirizacao.edit'], <RouteEditorPage />) },
          { path: 'operacao/rotas/:id', element: guard(['roteirizacao.read'], <RouteEditorPage />) },
          { path: 'operacao/roteirizacao/:id', element: guard(['roteirizacao.read-proposals'], <OptimizationPage />) },
          { path: 'operacao/romaneios', element: guard(['romaneios.read'], <ManifestsPage />) },
          { path: 'operacao/romaneios/:id', element: guard(['romaneios.read'], <ManifestDetailPage />) },
          // ---- fim PK-08 ----
          // ---- PK-07 · Custódia, conferência, transferências e expedição (M12/M13) ----
          { path: 'operacao/custodia', element: guard(['custodia.read'], <CustodyPositionPage />) },
          { path: 'operacao/custodia/estacao', element: guard(['custodia.receive', 'custodia.reconcile'], <CustodyStationPage />) },
          { path: 'operacao/custodia/volumes/:id', element: guard(['custodia.read'], <CustodyVolumePage />) },
          { path: 'operacao/custodia/conciliacoes', element: guard(['custodia.read'], <ReconciliationsPage />) },
          { path: 'operacao/custodia/conciliacoes/:id', element: guard(['custodia.read'], <ReconciliationDetailPage />) },
          { path: 'operacao/expedicao', element: guard(['expedicao.read'], <DispatchQueuePage />) },
          { path: 'operacao/expedicao/:id', element: guard(['expedicao.read'], <DispatchDetailPage />) },
          { path: 'operacao/transferencias', element: guard(['expedicao.read-transfer'], <TransfersPage />) },
          { path: 'operacao/transferencias/novo', element: guard(['expedicao.create-transfer'], <TransferNewPage />) },
          { path: 'operacao/transferencias/:id', element: guard(['expedicao.read-transfer'], <TransferDetailPage />) },
          // ---- fim PK-07 ----
          // ---- PK-09 · Entregas, ocorrências, comprovantes e reversa (M16–M19) ----
          { path: 'operacao/entregas', element: guard(['entregas.read'], <DeliveriesPage />) },
          { path: 'operacao/entregas/:id', element: guard(['entregas.read'], <DeliveryDetailPage />) },
          { path: 'operacao/ocorrencias', element: guard(['ocorrencias.read'], <IncidentsPage />) },
          { path: 'operacao/ocorrencias/:id', element: guard(['ocorrencias.read'], <IncidentDetailPage />) },
          { path: 'operacao/comprovantes', element: guard(['comprovantes.read'], <ProofsPage />) },
          { path: 'operacao/comprovantes/:id', element: guard(['comprovantes.read'], <ProofDetailPage />) },
          { path: 'operacao/reversa', element: guard(['reversa.read'], <ReversePage />) },
          { path: 'operacao/reversa/:id', element: guard(['reversa.read'], <ReverseDetailPage />) },
          // ---- fim PK-09 ----
          // ---- PK-11 · Indicadores (M20) ----
          { path: 'indicadores/sla', element: guard(['indicadores.read-sla'], <SlaPage />) },
          { path: 'indicadores/relatorios', element: guard(['indicadores.read-report'], <ReportsPage portal="admin" />) },
          // ---- fim PK-11 ----
          // ---- PK-10 · Faturamento, recebimentos e comissões (M21/M22) ----
          { path: 'financeiro/encargos', element: guard(['faturamento.read-charges'], <ChargesPage />) },
          { path: 'financeiro/faturas', element: guard(['faturamento.read'], <InvoicesPage />) },
          { path: 'financeiro/faturas/:id', element: guard(['faturamento.read'], <InvoiceDetailPage />) },
          { path: 'financeiro/recebiveis', element: guard(['faturamento.read-receivables'], <ReceivablesPage />) },
          { path: 'financeiro/politicas-comissao', element: guard(['comissoes.read-policy'], <PoliciesPage />) },
          { path: 'financeiro/comissoes', element: guard(['comissoes.read'], <CommissionsPage />) },
          { path: 'financeiro/acertos', element: guard(['comissoes.read-lots'], <SettlementsPage />) },
          { path: 'financeiro/acertos/:id', element: guard(['comissoes.read-lots'], <SettlementDetailPage />) },
          // ---- fim PK-10 ----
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
          { index: true, element: <ClientHome /> }, // PK-11 · painel do cliente (TL-20-04) ou painel-base
          { path: 'equipe', element: guard(['acesso.read-team'], <TeamPage />) },
          { path: 'equipe/convites', element: guard(['acesso.invite-team'], <TeamInvitationsPage />) },
          { path: 'notificacoes', element: guard(['notificacoes.read-client'], <NotificationsPage portal="client" />) },
          { path: 'processamentos', element: guard(['notificacoes.read-client-jobs'], <JobsPage portal="client" />) },
          // ---- PK-03 · Cadastros do cliente ----
          { path: 'destinatarios', element: guard(['clientes.read-book'], <BookPage />) },
          { path: 'cobertura', element: guard(['servicos.check-client'], <CoveragePage />) },
          // ---- fim PK-03 ----
          // ---- PK-04 · Operação do cliente (M09/M10) ----
          { path: 'coletas', element: guard(['coletas.read-client'], <ClientPickupsPage />) },
          { path: 'coletas/nova', element: guard(['coletas.create-client'], <ClientPickupNewPage />) },
          { path: 'coletas/:id', element: guard(['coletas.read-client'], <ClientPickupDetailPage />) },
          { path: 'encomendas', element: guard(['encomendas.read-client'], <ClientShipmentsPage />) },
          { path: 'encomendas/nova', element: guard(['encomendas.create-client'], <ClientShipmentNewPage />) },
          { path: 'encomendas/:id', element: guard(['encomendas.read-client'], <ClientShipmentDetailPage />) },
          // ---- fim PK-04 ----
          // ---- PK-06 · Importações do cliente (M08) ----
          { path: 'importacoes', element: guard(['importacoes.read-client'], <ClientImportsPage />) },
          { path: 'importacoes/:id', element: guard(['importacoes.read-client'], <ClientImportDetailPage />) },
          // ---- fim PK-06 ----
          // ---- PK-09 · Pós-entrega do cliente (M17–M19) ----
          { path: 'ocorrencias', element: guard(['ocorrencias.read-client'], <ClientIncidentsPage />) },
          { path: 'ocorrencias/:id', element: guard(['ocorrencias.read-client'], <ClientIncidentDetailPage />) },
          { path: 'comprovantes', element: guard(['comprovantes.read-client'], <ClientProofsPage />) },
          { path: 'reversa', element: guard(['reversa.read-client'], <ClientReversePage />) },
          { path: 'reversa/:id', element: guard(['reversa.read-client'], <ClientReverseDetailPage />) },
          { path: 'reentregas/nova', element: guard(['reversa.request-client'], <ClientRedeliveryNewPage />) },
          // ---- fim PK-09 ----
          // ---- PK-11 · Indicadores do cliente (M20) ----
          { path: 'relatorios', element: guard(['indicadores.read-client-report'], <ClientReportsPage />) },
          // ---- fim PK-11 ----
          // ---- PK-10 · Financeiro do cliente (M21) ----
          { path: 'financeiro', element: guard(['faturamento.read-client'], <ClientFinancePage />) },
          { path: 'financeiro/extrato', element: guard(['faturamento.read-client'], <ClientStatementPage />) },
          { path: 'financeiro/faturas/:id', element: guard(['faturamento.read-client'], <ClientInvoicePage />) },
          // ---- fim PK-10 ----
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

// ---- PK-03 · Configurações: primeira aba visível ----
function ConfigIndex() {
  const p = usePermissions();
  return p.has('configuracoes.read') ? <SettingsPage /> : <Navigate to={firstConfigPath(p.has)} replace />;
}
// ---- fim PK-03 ----

export function createRouter() {
  return createBrowserRouter(routes);
}
