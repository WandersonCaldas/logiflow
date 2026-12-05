import { StrictMode } from 'react';
import { renderToString } from 'react-dom/server';
import { QueryClientProvider } from '@tanstack/react-query';
import { createStaticHandler, createStaticRouter, StaticRouterProvider } from 'react-router';
import { routes } from '../router';
import { queryClient } from '../lib/queryClient';
import { ToastProvider } from '../components/toast';
import { site } from './config';
import { pages, privatePrefixes, type PageMeta } from './seo';

/**
 * Entrada do prerender (RNF-14): renderiza as páginas do site com as mesmas rotas e provedores do cliente, para que
 * o HTML estático seja hidratado sem diferenças. Usada apenas no build (scripts/prerender.mjs), nunca em runtime.
 */
export async function render(path: string): Promise<string> {
  const handler = createStaticHandler(routes);
  const context = await handler.query(new Request(`http://prerender.local${path}`));
  if (context instanceof Response) throw new Error(`Rota ${path} respondeu com redirecionamento no prerender.`);
  const router = createStaticRouter(handler.dataRoutes, context);
  return renderToString(
    <StrictMode>
      <QueryClientProvider client={queryClient}>
        <ToastProvider>
          <StaticRouterProvider router={router} context={context} hydrate={false} />
        </ToastProvider>
      </QueryClientProvider>
    </StrictMode>,
  );
}

export { pages, privatePrefixes, site };
export type { PageMeta };
