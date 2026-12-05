import type { RouteObject } from 'react-router';
import { HomePage } from '../pages/HomePage';
import { DemoPage } from './pages/DemoPage';
import { DocsPage } from './pages/DocsPage';
import { FaqPage } from './pages/FaqPage';
import { LicensePage } from './pages/LicensePage';
import { PrivacyPage } from './pages/PrivacyPage';
import { SiteForbiddenPage, SiteNotFoundPage, SiteUnavailablePage } from './pages/ErrorPages';

/** Rotas do site público (M01), filhas de SiteLayout. O `*` final atende endereços públicos inexistentes. */
export const siteRoutes: RouteObject[] = [
  { index: true, element: <HomePage /> },
  { path: 'demonstracao', element: <DemoPage /> },
  { path: 'documentacao', element: <DocsPage /> },
  { path: 'perguntas', element: <FaqPage /> },
  { path: 'licenca', element: <LicensePage /> },
  { path: 'privacidade', element: <PrivacyPage /> },
  { path: 'acesso-negado', element: <SiteForbiddenPage /> },
  { path: 'indisponivel', element: <SiteUnavailablePage /> },
  { path: '*', element: <SiteNotFoundPage /> },
];
