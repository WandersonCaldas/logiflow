import { expect, test, type Page, type Response } from '@playwright/test';
import { expectAccessible, expectNoHorizontalScroll } from '../support/a11y';

/**
 * Site institucional (M01/PK-02): TE-01-01, TE-01-02, NT-13, NT-14 e NT-18 sobre o build servido pelo Nginx
 * (infra/nginx/web.conf) ou pelo servidor estático equivalente. O site não chama a API.
 */

const publicPages = [
  { path: '/', h1: 'Controle a operação, da coleta à entrega' },
  { path: '/demonstracao', h1: 'Um dia de operação, com dados fictícios' },
  { path: '/documentacao', h1: 'Instale, configure e opere' },
  { path: '/perguntas', h1: 'O que costumam perguntar' },
  { path: '/licenca', h1: 'Software livre, de ponta a ponta' },
  { path: '/privacidade', h1: 'Como esta instalação trata dados pessoais' },
];

/** Abre a página e espera a hidratação (o bundle é pedido depois do evento load). */
/** Build servido (prerender, sitemap, status HTTP reais) ou servidor de desenvolvimento do Vite. */
async function servesBuild(request: import('@playwright/test').APIRequestContext): Promise<boolean> {
  const res = await request.get('/sitemap.xml');
  return res.ok() && (res.headers()['content-type'] ?? '').includes('xml');
}

async function gotoSite(page: Page, path: string): Promise<Response | null> {
  const res = await page.goto(path);
  await expect(page.locator('html[data-lf-hydrated="true"]')).toBeAttached();
  return res;
}

const narrow = (page: Page) => (page.viewportSize()?.width ?? 1280) < 900;

async function openSiteNav(page: Page) {
  if (narrow(page)) {
    await page.locator('.lf-s-menu > summary').click();
    return page.getByRole('navigation', { name: 'Site (menu)' });
  }
  return page.getByRole('navigation', { name: 'Site', exact: true });
}

test.describe('Site público', () => {
  test.beforeEach(async ({ page }) => {
    // O site é estático: qualquer chamada à API é erro.
    await page.route('**/api/v1/**', (route) => route.abort());
  });

  for (const p of publicPages) {
    test(`página ${p.path}: título, axe, reflow e rodapé`, async ({ page }) => {
      const res = await gotoSite(page, p.path);
      expect(res?.status()).toBe(200);
      await expect(page.getByRole('heading', { level: 1, name: p.h1 })).toBeVisible();
      await expectAccessible(page, p.path);
      await expectNoHorizontalScroll(page);
      const footer = page.getByRole('contentinfo');
      await expect(footer.getByRole('link', { name: 'Documentação' })).toBeVisible();
      await expect(footer.getByRole('link', { name: 'Licença AGPL-3.0' })).toBeVisible();
      await expect(footer.getByRole('link', { name: 'Aviso de privacidade' })).toBeVisible();
      await expect(footer).toContainText(/Versão publicada \S+/);
      await expect(footer.getByRole('link', { name: /código-fonte correspondente/ })).toHaveAttribute('href', /^https:\/\/.+\/tree\/.+/);
    });
  }

  test('navegação do cabeçalho leva às seções e páginas', async ({ page }) => {
    await gotoSite(page, '/');
    let nav = await openSiteNav(page);
    await nav.getByRole('link', { name: 'Como funciona' }).click();
    await expect(page.getByRole('heading', { level: 2, name: 'Cinco passos, uma única trilha' })).toBeInViewport();
    nav = await openSiteNav(page);
    await nav.getByRole('link', { name: 'Documentação' }).click();
    await expect(page).toHaveURL(/\/documentacao$/);
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Instale, configure e opere');
    await expect(page).toHaveTitle('Documentação · LogiFlow');
    await expect(page.locator('link[rel="canonical"]')).toHaveAttribute('href', /\/documentacao$/);
    nav = await openSiteNav(page);
    await nav.getByRole('link', { name: 'Demonstração' }).click();
    await expect(page).toHaveURL(/\/demonstracao$/);
    await expect(page).toHaveTitle('Demonstração interativa · LogiFlow');
  });

  test('landing: fluxo de cinco passos, segmentos, open source e CTA', async ({ page }) => {
    await gotoSite(page, '/');
    const flow = page.locator('#como-funciona ol.lf-s-flow > li');
    await expect(flow).toHaveCount(5);
    await expect(page.locator('#como-funciona h3')).toHaveText(['Solicitar', 'Organizar', 'Expedir', 'Entregar', 'Conciliar']);
    await expect(page.locator('#segmentos h3')).toHaveText(['Transportadoras urbanas', 'Operadores de distribuição', 'Varejo', 'Comércio eletrônico']);
    await expect(page.locator('#codigo-aberto')).toContainText('AGPL-3.0');
    await expect(page.getByRole('link', { name: /Código no GitHub/ })).toHaveAttribute('href', /^https:\/\//);
    // RN-01-01: recortes de interface identificam os dados como fictícios.
    await expect(page.locator('.lf-s-hero .lf-s-tag')).toHaveText('Dados fictícios');
    await page.getByRole('link', { name: 'Ver demonstração' }).first().click();
    await expect(page).toHaveURL(/\/demonstracao$/);
  });

  test('passo do fluxo abre a tela correspondente da demonstração', async ({ page }) => {
    await gotoSite(page, '/');
    await page.getByRole('link', { name: /na demonstração \(passo Expedir\)/ }).click();
    await expect(page).toHaveURL(/\/demonstracao#expedicao$/);
    await expect(page.getByRole('tab', { name: /Expedição/ })).toHaveAttribute('aria-selected', 'true');
    await expect(page.getByRole('tabpanel', { name: /Expedição/ })).toBeVisible();
  });

  test('acesso aos portais leva à entrada', async ({ page }) => {
    await gotoSite(page, '/');
    await page.getByRole('navigation', { name: 'Portais' }).getByRole('link', { name: /Portal do cliente/ }).click();
    await expect(page).toHaveURL(/\/entrar$/);
  });

  test('perguntas usam acordeões nativos e levam à privacidade', async ({ page }) => {
    await gotoSite(page, '/perguntas');
    const q = page.getByText('Existe uma página pública de rastreamento?');
    await q.click();
    await expect(page.getByText('O acompanhamento das encomendas fica no portal do cliente')).toBeVisible();
    await page.locator('main').getByRole('link', { name: 'aviso de privacidade', exact: true }).click();
    await expect(page).toHaveURL(/\/privacidade$/);
    await expect(page.getByText('Controlador', { exact: true })).toBeVisible();
  });

  test('404 público com contexto e saída', async ({ page, request }) => {
    const res = await gotoSite(page, '/pagina-que-nao-existe');
    // Status HTTP 404 real vem do Nginx do build; o Vite dev responde 200 com o mesmo conteúdo.
    if (await servesBuild(request)) expect(res?.status()).toBe(404);
    await expect(page.getByRole('heading', { level: 1, name: 'Não encontramos esta página.' })).toBeVisible();
    await expectAccessible(page, '404');
    await expectNoHorizontalScroll(page);
    await expect(page.locator('meta[name="robots"]')).toHaveAttribute('content', /noindex/);
    await page.getByRole('link', { name: 'Ir para o início' }).click();
    await expect(page).toHaveURL(/\/$/);
  });

  test('páginas de acesso restrito e indisponível', async ({ page }) => {
    await gotoSite(page, '/acesso-negado');
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Este endereço não está disponível para você.');
    await expect(page.getByRole('main').getByRole('link', { name: 'Entrar nos portais' })).toHaveAttribute('href', '/entrar');
    await expectAccessible(page, '403');
    await gotoSite(page, '/indisponivel');
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('O LogiFlow está indisponível no momento.');
    await expectAccessible(page, 'indisponível');
    await expectNoHorizontalScroll(page);
  });
});

test.describe('Teclado e demonstração (TE-01-01)', () => {
  for (const width of [360, 1440]) {
    test(`a ${width} px: pular para o conteúdo, chegar ao fluxo e alternar a demonstração pelo teclado`, async ({ page }) => {
      await page.setViewportSize({ width, height: 900 });
      await gotoSite(page, '/');
      await page.keyboard.press('Tab');
      const skip = page.getByRole('link', { name: 'Ir para o conteúdo' });
      await expect(skip).toBeFocused();
      await page.keyboard.press('Enter');
      await expect(page).toHaveURL(/#conteudo$/);

      // Navega pelo teclado até o primeiro link do fluxo.
      const flowLink = page.getByRole('link', { name: /na demonstração \(passo Solicitar\)/ });
      for (let i = 0; i < 40 && !(await flowLink.evaluate((el) => el === document.activeElement)); i++) await page.keyboard.press('Tab');
      await expect(flowLink).toBeFocused();
      await expect(page.getByRole('heading', { name: 'Cinco passos, uma única trilha' })).toBeAttached();
      await page.keyboard.press('Enter');
      await expect(page).toHaveURL(/\/demonstracao#rastreamento$/);
      await expect(page.locator('html[data-lf-hydrated="true"]')).toBeAttached();

      const tab = (name: RegExp) => page.getByRole('tab', { name });
      await expect(tab(/Rastreamento do cliente/)).toHaveAttribute('aria-selected', 'true');
      await tab(/Rastreamento do cliente/).focus();
      await page.keyboard.press('ArrowRight');
      await expect(tab(/Devolução/)).toBeFocused();
      await expect(tab(/Devolução/)).toHaveAttribute('aria-selected', 'true');
      await expect(page.getByRole('tabpanel', { name: /Devolução/ })).toContainText('DEV-0091');
      await page.keyboard.press('ArrowRight');
      await expect(tab(/Painel/)).toHaveAttribute('aria-selected', 'true');
      await page.keyboard.press('End');
      await expect(tab(/Devolução/)).toHaveAttribute('aria-selected', 'true');
      await page.keyboard.press('Home');
      await expect(tab(/Painel/)).toHaveAttribute('aria-selected', 'true');
      await page.keyboard.press('ArrowRight');
      await expect(tab(/Expedição/)).toHaveAttribute('aria-selected', 'true');
      // Tab entra no painel ativo; os demais ficam ocultos.
      await page.keyboard.press('Tab');
      await expect(page.getByRole('tabpanel', { name: /Expedição/ })).toBeFocused();
      await expect(page.locator('[role="tabpanel"]:visible')).toHaveCount(1);
      // Descrição textual abaixo do painel e dados fictícios.
      await expect(page.getByRole('tabpanel', { name: /Expedição/ })).toContainText('O que acontece nesta tela');
      await expect(page.getByText('Empresas, encomendas, pessoas e endereços são fictícios.')).toBeVisible();
      await expectAccessible(page, `demonstração a ${width}px`);
      await expectNoHorizontalScroll(page);
    });
  }

  test('menu do cabeçalho em tela estreita abre, navega e fecha com Esc', async ({ page }) => {
    await page.setViewportSize({ width: 360, height: 800 });
    await gotoSite(page, '/licenca');
    const summary = page.locator('.lf-s-menu > summary');
    await summary.focus();
    await page.keyboard.press('Enter');
    const menu = page.getByRole('navigation', { name: 'Site (menu)' });
    await expect(menu).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(menu).toBeHidden();
    await expect(summary).toBeFocused();
    await page.keyboard.press('Enter');
    await menu.getByRole('link', { name: 'Demonstração' }).click();
    await expect(page).toHaveURL(/\/demonstracao$/);
    await expect(menu).toBeHidden();
  });

  test('zoom de 200% em 1280 px (640 px CSS) mantém o conteúdo sem rolagem horizontal', async ({ page }) => {
    await page.setViewportSize({ width: 640, height: 800 });
    for (const p of publicPages) {
      await gotoSite(page, p.path);
      await expect(page.getByRole('heading', { level: 1, name: p.h1 })).toBeVisible();
      await expectNoHorizontalScroll(page);
    }
  });

  test('movimento reduzido desliga animações do site', async ({ page }) => {
    await page.emulateMedia({ reducedMotion: 'reduce' });
    await gotoSite(page, '/');
    const anim = await page.locator('.lf-s-live-dot').first().evaluate((el) => getComputedStyle(el, '::after').animationName);
    expect(anim).toBe('none');
    const smooth = await page.evaluate(() => getComputedStyle(document.documentElement).scrollBehavior);
    expect(smooth).toBe('auto');
  });
});

test.describe('HTML prerenderizado, SEO e licença (TE-01-02, NT-14, NT-18)', () => {
  // Só existe no build (npm run build → prerender, sitemap, robots, licenças). No Vite dev o bloco é pulado.
  test.beforeAll(async ({ request }) => {
    test.skip(!(await servesBuild(request)), 'Servidor de desenvolvimento (Vite): verificações de build executadas sobre o dist (STATIC_DIR) ou a imagem web.');
  });
  test.use({ javaScriptEnabled: false });

  for (const p of publicPages) {
    test(`sem JavaScript, ${p.path} traz conteúdo, navegação e metadados`, async ({ page, request }) => {
      await page.goto(p.path);
      await expect(page.getByRole('heading', { level: 1, name: p.h1 })).toBeVisible();
      await expect(page.getByRole('navigation', { name: 'Acesso aos portais' })).toBeAttached();
      await expect(page.locator('main')).not.toBeEmpty();
      const html = await (await request.get(p.path)).text();
      expect(html).toMatch(/<title>[^<]+· LogiFlow|<title>LogiFlow · /);
      expect(html).toMatch(/<meta name="description" content="[^"]{60,}"/);
      expect(html).toMatch(new RegExp(`<link rel="canonical" href="https://[^"]+${p.path === '/' ? '/' : p.path}"`));
      expect(html).toMatch(/<meta property="og:title" content="[^"]+"/);
      expect(html).toMatch(/<meta property="og:description" content="[^"]+"/);
      expect(html).toMatch(/<meta property="og:url" content="https:\/\/[^"]+"/);
      expect(html).toContain('<meta name="robots" content="index, follow"');
      expect(html).toContain('<html lang="pt-BR">');
    });
  }

  test('sitemap inclui as rotas públicas e exclui as privadas', async ({ request }) => {
    const res = await request.get('/sitemap.xml');
    expect(res.status()).toBe(200);
    const xml = await res.text();
    const locs = [...xml.matchAll(/<loc>([^<]+)<\/loc>/g)].map((m) => new URL(m[1] ?? '').pathname);
    expect(locs).toEqual(['/', '/demonstracao', '/documentacao', '/perguntas', '/licenca', '/privacidade']);
    for (const priv of ['/admin', '/cliente', '/conta', '/entrar', '/recuperar-acesso', '/convite', '/acesso-negado', '/indisponivel']) {
      expect(locs.some((l) => l.startsWith(priv))).toBe(false);
    }
  });

  test('robots.txt bloqueia portais e sessão e aponta o sitemap', async ({ request }) => {
    const txt = await (await request.get('/robots.txt')).text();
    for (const priv of ['/admin', '/cliente', '/conta', '/entrar', '/recuperar-acesso', '/convite', '/api/']) expect(txt).toContain(`Disallow: ${priv}`);
    expect(txt).toMatch(/Sitemap: https:\/\/\S+\/sitemap\.xml/);
  });

  test('rotas de portal recebem o shell da SPA sem indexação', async ({ request }) => {
    for (const path of ['/admin', '/cliente/equipe', '/conta', '/entrar']) {
      const res = await request.get(path);
      expect(res.status()).toBe(200);
      const html = await res.text();
      expect(html).toContain('<div id="root"></div>');
      expect(html).toContain('noindex');
    }
  });

  test('licença AGPL-3.0, fontes e avisos de terceiros acessíveis pelo site', async ({ page, request }) => {
    const agpl = await (await request.get('/licencas/LICENSE.txt')).text();
    expect(agpl).toContain('GNU AFFERO GENERAL PUBLIC LICENSE');
    expect(agpl).toContain('Version 3, 19 November 2007');
    for (const f of ['OFL-inter.txt', 'OFL-instrument-serif.txt', 'OFL-ibm-plex-mono.txt']) {
      expect(await (await request.get(`/licencas/${f}`)).text()).toContain('SIL OPEN FONT LICENSE Version 1.1');
    }
    const notices = await (await request.get('/licencas/terceiros.txt')).text();
    for (const dep of ['react ', 'react-dom ', 'react-router ', '@tanstack/react-query ']) expect(notices).toContain(dep);
    await page.goto('/licenca');
    await expect(page.getByRole('link', { name: 'Texto completo da licença' })).toHaveAttribute('href', '/licencas/LICENSE.txt');
    await expect(page.getByRole('link', { name: 'Abrir o código desta versão' })).toHaveAttribute('href', /\/tree\/.+/);
  });
});
