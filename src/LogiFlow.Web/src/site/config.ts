/** Identificação pública da instalação, definida no build (scripts/site-config.mjs). */
export interface SiteBuildConfig {
  /** Versão publicada (LOGIFLOW_VERSION). */
  version: string;
  /** Repositório do código-fonte (LOGIFLOW_SOURCE_URL). */
  sourceUrl: string;
  /** Commit ou tag do build (LOGIFLOW_SOURCE_REF); vazio quando não informado. */
  sourceRef: string;
  /** Árvore do código-fonte correspondente à versão buildada. */
  sourceTreeUrl: string;
  /** Origem pública absoluta para canonical, OG e sitemap (LOGIFLOW_SITE_ORIGIN). */
  origin: string;
  contactEmail: string;
  privacyController: string;
  privacyEmail: string;
}

declare const __LF_SITE__: SiteBuildConfig;

export const site: SiteBuildConfig = __LF_SITE__;

/** Referência curta do código correspondente (commit abreviado ou tag). */
export const sourceRefLabel = (c: SiteBuildConfig = site): string =>
  c.sourceRef ? (/^[0-9a-f]{40}$/i.test(c.sourceRef) ? c.sourceRef.slice(0, 7) : c.sourceRef) : 'main';

/** Arquivo do repositório na mesma referência do build. */
export const sourceFile = (path: string, c: SiteBuildConfig = site): string => `${c.sourceUrl}/blob/${c.sourceRef || 'main'}/${path}`;
