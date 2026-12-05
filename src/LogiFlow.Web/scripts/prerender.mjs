// Prerender estático do site público (RNF-14, RNF-18). Roda no fim de `npm run build`, depois do build do cliente
// (dist/) e do bundle SSR (dist-ssr/). Gera o HTML de cada página pública com metadados próprios, o shell dos portais
// (app.html), as páginas de erro do Nginx, sitemap.xml, robots.txt e os textos de licença. Nada roda em runtime.
import { existsSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync, copyFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { createHash } from 'node:crypto';

const webRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const dist = join(webRoot, 'dist');
const ssrDir = join(webRoot, 'dist-ssr');
const licenseFile = process.env.LOGIFLOW_LICENSE_FILE ?? resolve(webRoot, '../../LICENSE');

const ssr = await import(pathToFileURL(join(ssrDir, 'entry-server.js')).href);
const { pages, privatePrefixes, site } = ssr;
const template = readFileSync(join(dist, 'index.html'), 'utf8');

const esc = (s) => String(s).replace(/&/g, '&amp;').replace(/"/g, '&quot;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
const absolute = (path) => (path === '/' ? `${site.origin}/` : `${site.origin}${path}`);

// Pré-carrega as fontes do primeiro quadro (título em Instrument Serif e corpo em Inter, subconjunto latino).
const assets = readdirSync(join(dist, 'assets'));
const preloadFonts = [/^instrument-serif-latin-400-normal-.*\.woff2$/, /^inter-latin-400-normal-.*\.woff2$/]
  .map((re) => assets.find((f) => re.test(f)))
  .filter(Boolean)
  .map((f) => `<link rel="preload" href="/assets/${f}" as="font" type="font/woff2" crossorigin />`);

// Hidratação depois do carregamento: o HTML já é a página completa, então o bundle do cliente só é pedido após o
// evento load. Assim CSS, fontes e o primeiro quadro não disputam banda com o JavaScript (RNF-14: LCP no celular).
// Arquivo externo e com hash: compatível com a CSP `script-src 'self'` da produção.
const mainScript = template.match(/<script type="module" crossorigin src="([^"]+)"><\/script>/);
if (!mainScript) throw new Error('Script principal não encontrado em dist/index.html.');
const bootCode = `// Gerado por scripts/prerender.mjs: hidrata a página prerenderizada após o carregamento.\nconst start = () => import(${JSON.stringify(mainScript[1])});\nif (document.readyState === 'complete') start();\nelse addEventListener('load', () => setTimeout(start, 0), { once: true });\n`;
const bootFile = `assets/site-boot-${createHash('sha256').update(bootCode).digest('hex').slice(0, 10)}.js`;
writeFileSync(join(dist, bootFile), bootCode);
const siteTemplate = template
  .replace(mainScript[0], `<script type="module" src="/${bootFile}"></script>`)
  .replace(/\s*<link rel="modulepreload"[^>]*>/g, '');

function head(meta, { canonical = true } = {}) {
  const url = absolute(meta.path);
  return [
    `<title>${esc(meta.title)}</title>`,
    `<meta name="description" content="${esc(meta.description)}" />`,
    `<meta name="robots" content="${meta.index ? 'index, follow' : 'noindex, follow'}" />`,
    canonical ? `<link rel="canonical" href="${esc(url)}" />` : '',
    `<meta property="og:type" content="website" />`,
    `<meta property="og:site_name" content="LogiFlow" />`,
    `<meta property="og:locale" content="pt_BR" />`,
    `<meta property="og:title" content="${esc(meta.title)}" />`,
    `<meta property="og:description" content="${esc(meta.description)}" />`,
    `<meta property="og:url" content="${esc(url)}" />`,
    `<meta name="twitter:card" content="summary" />`,
    `<meta name="generator" content="LogiFlow ${esc(site.version)}" />`,
    ...preloadFonts,
  ]
    .filter(Boolean)
    .join('\n    ');
}

function page(meta, body, { scripts = true, canonical = true } = {}) {
  let html = siteTemplate
    .replace(/<title>[\s\S]*?<\/title>\s*/, '')
    .replace(/<meta name="description"[^>]*>\s*/, '')
    .replace(/\s*<noscript>[\s\S]*?<\/noscript>/, '')
    .replace('</head>', `  ${head(meta, { canonical })}\n  </head>`)
    .replace('<div id="root"></div>', `<div id="root">${body}</div>`);
  // Páginas de erro do Nginx são servidas em qualquer URL: ficam estáticas, sem hidratação.
  if (!scripts) html = html.replace(/\s*<script type="module"[^>]*><\/script>/g, '').replace(/\s*<link rel="modulepreload"[^>]*>/g, '');
  return html;
}

function write(rel, content) {
  const file = join(dist, rel);
  mkdirSync(dirname(file), { recursive: true });
  writeFileSync(file, content);
  return rel;
}

const written = [bootFile];
const outFor = (path) => (path === '/' ? 'index.html' : `${path.slice(1)}/index.html`);

// 1. Páginas públicas indexáveis e páginas de erro roteáveis.
for (const meta of Object.values(pages)) {
  const body = await ssr.render(meta.path);
  if (!body.includes('<main')) throw new Error(`Prerender de ${meta.path} sem <main>.`);
  if (meta.path === '/404') {
    written.push(write('404.html', page(meta, body, { canonical: false })));
    continue;
  }
  written.push(write(outFor(meta.path), page(meta, body)));
  if (meta.path === '/acesso-negado') written.push(write('403.html', page(meta, body, { scripts: false, canonical: false })));
  if (meta.path === '/indisponivel') written.push(write('50x.html', page(meta, body, { scripts: false, canonical: false })));
}

// 2. Shell dos portais e telas de sessão (SPA): sem conteúdo, fora de indexação.
written.push(
  write(
    'app.html',
    template
      .replace(/<title>[\s\S]*?<\/title>/, '<title>LogiFlow</title>')
      .replace('</head>', '  <meta name="robots" content="noindex, nofollow" />\n  </head>'),
  ),
);

// 3. sitemap.xml e robots.txt: só rotas públicas; áreas de sessão e portal excluídas.
const indexable = Object.values(pages).filter((p) => p.index);
written.push(
  write(
    'sitemap.xml',
    `<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">\n${indexable
      .map((p) => `  <url><loc>${esc(absolute(p.path))}</loc></url>`)
      .join('\n')}\n</urlset>\n`,
  ),
);
written.push(
  write(
    'robots.txt',
    `User-agent: *\nAllow: /\n${privatePrefixes.map((p) => `Disallow: ${p}`).join('\n')}\n\nSitemap: ${absolute('/sitemap.xml')}\n`,
  ),
);

// 4. Licença do projeto, licenças das fontes e avisos de terceiros (RNF-18, NT-18).
if (!existsSync(licenseFile)) throw new Error(`LICENSE não encontrado em ${licenseFile}; defina LOGIFLOW_LICENSE_FILE.`);
const agpl = readFileSync(licenseFile, 'utf8');
if (!agpl.includes('GNU AFFERO GENERAL PUBLIC LICENSE')) throw new Error('LICENSE não contém o texto da AGPL-3.0.');
written.push(write('licencas/LICENSE.txt', agpl));

const nm = join(webRoot, 'node_modules');
for (const [font, file] of [
  ['@fontsource/inter', 'OFL-inter.txt'],
  ['@fontsource/instrument-serif', 'OFL-instrument-serif.txt'],
  ['@fontsource/ibm-plex-mono', 'OFL-ibm-plex-mono.txt'],
]) {
  mkdirSync(join(dist, 'licencas'), { recursive: true });
  copyFileSync(join(nm, font, 'LICENSE'), join(dist, 'licencas', file));
  written.push(`licencas/${file}`);
}

const pkg = JSON.parse(readFileSync(join(webRoot, 'package.json'), 'utf8'));
const seen = new Map();
const queue = Object.keys(pkg.dependencies ?? {});
while (queue.length) {
  const name = queue.shift();
  if (seen.has(name)) continue;
  const dir = join(nm, name);
  if (!existsSync(join(dir, 'package.json'))) continue; // dependência opcional não instalada
  const meta = JSON.parse(readFileSync(join(dir, 'package.json'), 'utf8'));
  const licenseName = readdirSync(dir).find((f) => /^(licen[cs]e|copying)(\.(md|txt))?$/i.test(f));
  seen.set(name, {
    name,
    version: meta.version,
    license: typeof meta.license === 'string' ? meta.license : (meta.license?.type ?? 'desconhecida'),
    text: licenseName ? readFileSync(join(dir, licenseName), 'utf8').trim() : '(texto da licença não incluído no pacote)',
  });
  queue.push(...Object.keys(meta.dependencies ?? {}));
}
const notices = [...seen.values()].sort((a, b) => a.name.localeCompare(b.name));
written.push(
  write(
    'licencas/terceiros.txt',
    [
      `Avisos de terceiros do frontend do LogiFlow ${site.version}`,
      `Código-fonte correspondente: ${site.sourceTreeUrl}`,
      `Licença do LogiFlow: AGPL-3.0 (/licencas/LICENSE.txt)`,
      '',
      ...notices.map((n) => `${'='.repeat(72)}\n${n.name} ${n.version} — ${n.license}\n${'='.repeat(72)}\n${n.text}\n`),
    ].join('\n'),
  ),
);

rmSync(ssrDir, { recursive: true, force: true });
console.log(`prerender: ${written.length} arquivos gerados em dist/ (origem ${site.origin}, versão ${site.version}).`);
for (const f of written) console.log(`  ${f}`);
// O bundle SSR importa o runtime de sessão (BroadcastChannel), que mantém o processo vivo: encerra explicitamente.
process.exit(0);
