import { useEffect } from 'react';
import { site } from './config';

export interface PageMeta {
  /** Caminho canônico (sem barra final, exceto a raiz). */
  path: string;
  title: string;
  description: string;
  /** Página indexável e presente no sitemap. */
  index: boolean;
}

/** Metadados por página pública (RNF-14). A ordem define o sitemap. */
export const pages = {
  home: {
    path: '/',
    title: 'LogiFlow · Controle a operação, da coleta à entrega',
    description:
      'TMS de código aberto para distribuição urbana e última milha: coleta, custódia por volume, expedição, entrega e conciliação em portais administrativo e do cliente.',
    index: true,
  },
  demo: {
    path: '/demonstracao',
    title: 'Demonstração interativa · LogiFlow',
    description:
      'Veja painel, expedição, rastreamento do cliente e devolução do LogiFlow com dados fictícios, somente leitura e navegação por teclado.',
    index: true,
  },
  docs: {
    path: '/documentacao',
    title: 'Documentação · LogiFlow',
    description:
      'Instale o LogiFlow com Docker Compose, encontre guias por tarefa, a referência da API e o código-fonte correspondente a cada versão.',
    index: true,
  },
  faq: {
    path: '/perguntas',
    title: 'Perguntas frequentes · LogiFlow',
    description: 'Respostas sobre hospedagem, licença AGPL-3.0, portais, rastreamento e impressão de etiquetas no LogiFlow.',
    index: true,
  },
  license: {
    path: '/licenca',
    title: 'Licença e código-fonte · LogiFlow',
    description: 'O LogiFlow é software livre sob AGPL-3.0. Baixe o código-fonte correspondente à versão publicada e consulte os avisos de terceiros.',
    index: true,
  },
  privacy: {
    path: '/privacidade',
    title: 'Aviso de privacidade · LogiFlow',
    description: 'Como esta instalação do LogiFlow trata dados pessoais: controlador, finalidades, dados, retenção, destinatários e canal para direitos.',
    index: true,
  },
  forbidden: {
    path: '/acesso-negado',
    title: 'Acesso restrito · LogiFlow',
    description: 'Você não tem permissão para acessar este endereço.',
    index: false,
  },
  unavailable: {
    path: '/indisponivel',
    title: 'Serviço indisponível · LogiFlow',
    description: 'O LogiFlow está temporariamente indisponível. Tente novamente em instantes.',
    index: false,
  },
  notFound: {
    path: '/404',
    title: 'Página não encontrada · LogiFlow',
    description: 'O endereço solicitado não existe ou mudou.',
    index: false,
  },
} satisfies Record<string, PageMeta>;

export type PageKey = keyof typeof pages;

/** Rotas privadas e de sessão: fora do sitemap e bloqueadas no robots.txt. */
export const privatePrefixes = ['/admin', '/cliente', '/conta', '/entrar', '/recuperar-acesso', '/convite', '/api/'] as const;

export const absoluteUrl = (path: string, origin = site.origin): string => (path === '/' ? `${origin}/` : `${origin}${path}`);

/** Atualiza a tag do seletor (`meta[name="x"]`, `meta[property="x"]`, `link[rel="x"]`), criando-a se faltar. */
function setMeta(selector: string, attr: 'content' | 'href', value: string) {
  let el = document.head.querySelector(selector);
  if (!el) {
    const m = /^(meta|link)\[(\w+)="([^"]+)"\]$/.exec(selector);
    const [, tag, key, keyValue] = m ?? [];
    if (!tag || !key || !keyValue) return;
    el = document.createElement(tag);
    el.setAttribute(key, keyValue);
    document.head.appendChild(el);
  }
  el.setAttribute(attr, value);
}

/**
 * Atualiza título, descrição, canonical e Open Graph na navegação do cliente. O HTML inicial já traz os mesmos
 * valores pelo prerender (scripts/prerender.mjs), então nada muda na carga inicial.
 */
export function usePageMeta(key: PageKey): void {
  useEffect(() => {
    const meta: PageMeta = pages[key];
    const url = absoluteUrl(meta.path);
    document.title = meta.title;
    setMeta('meta[name="description"]', 'content', meta.description);
    setMeta('link[rel="canonical"]', 'href', url);
    setMeta('meta[property="og:title"]', 'content', meta.title);
    setMeta('meta[property="og:description"]', 'content', meta.description);
    setMeta('meta[property="og:url"]', 'content', url);
    setMeta('meta[name="robots"]', 'content', meta.index ? 'index, follow' : 'noindex, follow');
  }, [key]);
}
