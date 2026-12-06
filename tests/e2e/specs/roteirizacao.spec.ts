import { expect, test, type Page } from '@playwright/test';
import { expectAccessible, expectNoHorizontalScroll } from '../support/a11y';
import { mockApi } from '../support/mock-api';
import { mockCadastros } from '../support/mock-cadastros';
import { mockOperacao } from '../support/mock-operacao';
import { MANIFEST_CLOSED, mockRoteirizacao, OPTIMIZATION, ROUTE_DRAFT } from '../support/mock-roteirizacao';
import { navigate, signIn } from '../support/flows';

async function check(page: Page, heading: string | RegExp, context: string) {
  await expect(page.getByRole('heading', { level: 1, name: heading })).toBeVisible();
  await expectAccessible(page, context);
  await expectNoHorizontalScroll(page);
}

/** Dispensa os avisos e volta ao topo antes do axe: avisos e o cabeçalho fixo cobrem alvos e geram falso target-size. */
async function settle(page: Page) {
  const toasts = page.getByRole('button', { name: 'Dispensar aviso' });
  while ((await toasts.count()) > 0) await toasts.first().click();
  await page.evaluate(() => window.scrollTo(0, 0));
}

async function enter(page: Page) {
  const state = await mockApi(page, 'admin');
  await mockCadastros(page, state);
  await mockOperacao(page, state);
  const api = await mockRoteirizacao(page, state);
  await signIn(page);
  await page.getByRole('button', { name: 'Entrar em Transportes Exemplo Ltda.' }).click();
  await expect(page).toHaveURL(/\/admin$/);
  return api;
}

test.describe('PK-08 · Rotas, roteirização e romaneios', () => {
  test('planejamento, reordenação pelo teclado, publicação, romaneio e fechamento com PDF', async ({ page }) => {
    const api = await enter(page);

    // ---------- TL-14-01: planejamento de rotas e demanda da filial ----------
    await navigate(page, 'Rotas');
    await check(page, 'Planejamento de rotas', 'planejamento de rotas');
    const toggle = page.getByRole('button', { name: /^Filtros/ });
    if (await toggle.isVisible()) await toggle.click();
    await page.getByLabel('Filial', { exact: true }).selectOption({ label: 'CTR · Centro' });
    await expect(page.getByRole('heading', { name: 'Demanda da filial' })).toBeVisible();
    await expect(page.getByText(/encomenda\(s\) aceita\(s\)/)).toBeVisible();
    await expectAccessible(page, 'planejamento com demanda da filial');
    await expectNoHorizontalScroll(page);
    await page.getByRole('row').filter({ hasText: 'Rascunho' }).getByRole('link').first().click();

    // ---------- TL-14-02: editor com movimentação de paradas pelo teclado ----------
    await check(page, 'Rota de 10/12/2026', 'editor de rota');
    const list = page.getByRole('list', { name: 'Sequência de paradas' });
    await expect(list.getByRole('listitem').first()).toContainText('LF7K2M9QW4XA');
    const down = list.getByRole('button', { name: /Descer parada 1/ });
    await down.focus();
    await page.keyboard.press('Enter');
    await expect(list.getByRole('listitem').first()).toContainText('LF3N8P5RT6YC');
    await expect(page.locator('p[aria-live="polite"]')).toContainText('movida para a posição 2 de 2');
    // O foco acompanha a parada movida (agora na posição 2, onde a ação disponível é subir).
    await expect(page.locator(':focus')).toHaveAccessibleName(/Subir parada 2/);
    await expect(page.getByRole('button', { name: 'Publicar' })).toBeDisabled();
    await page.getByRole('button', { name: 'Salvar rascunho' }).click();
    await expect(page.getByRole('button', { name: 'Publicar' })).toBeEnabled();
    const put = api.calls.find((c) => c.method === 'PUT' && c.path.endsWith(ROUTE_DRAFT));
    expect(put?.headers['if-match']).toBe('"v1"');
    expect((put?.body as { stops: { id: string }[] }).stops.map((s) => s.id)).toEqual(['5e800000-0000-4000-8000-000000000002', '5e800000-0000-4000-8000-000000000001']);

    await page.getByRole('button', { name: 'Validar' }).click();
    await expect(page.getByText('Rota viável.')).toBeVisible();
    await settle(page);
    await expectAccessible(page, 'editor com validação');

    await page.getByRole('button', { name: 'Publicar' }).click();
    const publish = page.getByRole('dialog', { name: 'Publicar rota' });
    await expectAccessible(page, 'confirmação de publicação');
    await publish.getByRole('button', { name: 'Publicar e reservar' }).click();
    await expect(publish).toBeHidden();
    expect(api.calls.find((c) => c.path.endsWith('/publicar'))?.headers['if-match']).toBe('"v2"');
    await expect(page.getByRole('button', { name: 'Salvar rascunho' })).toHaveCount(0);
    await expect(page.getByRole('button', { name: /Descer/ })).toHaveCount(0);

    // ---------- TL-15-02: romaneio criado a partir da rota publicada ----------
    await page.getByRole('button', { name: 'Criar romaneio' }).click();
    await check(page, /^Romaneio ROM-CTR-2026-000002$/, 'romaneio em rascunho');
    expect(api.calls.find((c) => c.method === 'POST' && c.path === '/admin/romaneios')?.headers['idempotency-key']).toBeTruthy();
    await page.getByRole('button', { name: 'Fechar e gerar PDF' }).click();
    const close = page.getByRole('dialog', { name: 'Fechar romaneio' });
    await expectAccessible(page, 'confirmação de fechamento');
    await close.getByRole('button', { name: 'Fechar e gerar PDF' }).click();
    await expect(close).toBeHidden();
    const pdf = page.getByRole('button', { name: /Baixar PDF \(revisão 1\)/ });
    await expect(pdf).toBeVisible();
    await expectAccessible(page, 'romaneio fechado');
    await expectNoHorizontalScroll(page);
    const download = page.waitForEvent('download');
    await pdf.click();
    expect((await download).suggestedFilename()).toBe('romaneio-ROM-CTR-2026-000002-r1.pdf');
    await page.getByRole('tab', { name: /Retorno/ }).click();
    await expect(page.getByRole('tabpanel')).toBeVisible();
    await settle(page);
    await expectAccessible(page, 'aba de retorno');
  });

  test('proposta automática e lote de impressão de romaneios', async ({ page }) => {
    const api = await enter(page);

    // ---------- TL-14-03: proposta com recusas e aplicação como rascunho ----------
    await page.goto(`/admin/operacao/roteirizacao/${OPTIMIZATION}`);
    await check(page, 'Proposta de rotas', 'proposta de rotas');
    await expect(page.getByText('Sem coordenadas', { exact: true })).toBeVisible();
    await page.getByRole('button', { name: 'Aplicar 1 rota(s) como rascunho' }).click();
    await expect(page.getByText('Rascunhos criados.')).toBeVisible();
    const apply = api.calls.find((c) => c.path.endsWith('/aplicar'));
    expect(apply?.headers['if-match']).toBe('"v2"');
    expect(apply?.headers['idempotency-key']).toBeTruthy();
    await expect(page.getByText('Aplicada')).toBeVisible();
    await expectAccessible(page, 'proposta aplicada');

    // ---------- TL-15-01: romaneios com seleção e PDF único do lote ----------
    await navigate(page, 'Romaneios');
    await check(page, 'Romaneios', 'lista de romaneios');
    const print = page.getByRole('button', { name: /Imprimir selecionados/ });
    await expect(print).toBeDisabled();
    await page.getByRole('checkbox', { name: /Selecionar ROM-CTR-2026-000001/ }).check();
    await page.getByRole('button', { name: /Imprimir selecionados \(1\)/ }).click();
    await expect(page.getByText('Lote pronto.')).toBeVisible();
    const body = api.calls.find((c) => c.path === '/admin/romaneios/impressao')?.body as { items: { id: string; version: number; action: string }[] };
    expect(body.items).toEqual([expect.objectContaining({ id: MANIFEST_CLOSED, version: 1, action: 'imprimir' })]);
    await expectAccessible(page, 'lote de impressão pronto');
    await expectNoHorizontalScroll(page);
    const download = page.waitForEvent('download');
    await page.getByRole('button', { name: /Baixar/ }).first().click();
    expect((await download).suggestedFilename()).toBe('romaneios-lote.pdf');
  });
});
