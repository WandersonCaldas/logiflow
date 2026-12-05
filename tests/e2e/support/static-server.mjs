// Servidor estático mínimo para rodar a demo E2E sem a pilha Compose. Reproduz as regras de infra/nginx/web.conf:
// páginas públicas prerenderizadas (dir/index.html), 404 real, e shell da SPA (app.html) nas rotas de portal.
import { createServer } from 'node:http';
import { readFile, stat } from 'node:fs/promises';
import { extname, join, normalize, resolve } from 'node:path';

const root = resolve(process.argv[2] ?? '../../src/LogiFlow.Web/dist');
const port = Number(process.argv[3] ?? 4173);
const types = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.svg': 'image/svg+xml',
  '.woff2': 'font/woff2',
  '.woff': 'font/woff',
  '.json': 'application/json',
  '.xml': 'application/xml; charset=utf-8',
  '.txt': 'text/plain; charset=utf-8',
};
const portal = /^\/(admin|cliente|conta|entrar|recuperar-acesso|convite)(\/|$)/;
const internal = new Set(['/app.html', '/403.html', '/404.html', '/50x.html']);

async function isFile(f) {
  try {
    return (await stat(f)).isFile();
  } catch {
    return false;
  }
}

createServer(async (req, res) => {
  const url = new URL(req.url ?? '/', 'http://localhost');
  if (url.pathname.startsWith('/api/')) {
    res.writeHead(503, { 'Content-Type': 'application/problem+json' });
    res.end(JSON.stringify({ status: 503, code: 'INDISPONIVEL', detail: 'API indisponível no servidor estático.' }));
    return;
  }
  const path = decodeURIComponent(url.pathname);
  let status = 200;
  let file;
  if (portal.test(path)) file = join(root, 'app.html');
  else {
    const direct = normalize(join(root, path));
    const candidates = internal.has(path) || !direct.startsWith(root) ? [] : [direct, join(direct, 'index.html')];
    for (const c of candidates) if (!file && (await isFile(c))) file = c;
    if (!file) {
      status = 404;
      file = join(root, '404.html');
    }
  }
  const body = await readFile(file);
  res.writeHead(status, { 'Content-Type': types[extname(file)] ?? 'application/octet-stream', 'X-Content-Type-Options': 'nosniff' });
  res.end(body);
}).listen(port, '127.0.0.1');
