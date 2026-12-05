// Configuração de build do site público (RNF-14, RNF-18). Lida do ambiente no `vite build` e no prerender.
// Nada aqui é segredo: são identificadores públicos da instalação.
import { readFileSync } from 'node:fs';

const pkg = JSON.parse(readFileSync(new URL('../package.json', import.meta.url), 'utf8'));

const clean = (v) => (typeof v === 'string' && v.trim() ? v.trim() : undefined);
const trimSlash = (v) => v.replace(/\/+$/, '');

/** @returns {import('../src/site/config').SiteBuildConfig} */
export function siteBuildConfig(env = process.env) {
  const sourceUrl = trimSlash(clean(env.LOGIFLOW_SOURCE_URL) ?? 'https://github.com/WandersonCaldas/logiflow');
  const sourceRef = clean(env.LOGIFLOW_SOURCE_REF) ?? '';
  return {
    version: clean(env.LOGIFLOW_VERSION) ?? pkg.version,
    sourceUrl,
    sourceRef,
    // Árvore do código correspondente à versão buildada; sem referência, aponta o ramo principal.
    sourceTreeUrl: `${sourceUrl}/tree/${sourceRef || 'main'}`,
    origin: trimSlash(clean(env.LOGIFLOW_SITE_ORIGIN) ?? 'https://logiflow.exemplo.test'),
    contactEmail: clean(env.LOGIFLOW_CONTACT_EMAIL) ?? 'contato@exemplo.test',
    privacyController: clean(env.LOGIFLOW_PRIVACY_CONTROLLER) ?? 'Transportes Exemplo Ltda. (controlador fictício)',
    privacyEmail: clean(env.LOGIFLOW_PRIVACY_EMAIL) ?? 'privacidade@exemplo.test',
  };
}
