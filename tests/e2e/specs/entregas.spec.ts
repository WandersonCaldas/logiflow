import { expect, test, type Page } from '@playwright/test';
import { expectAccessible, expectNoHorizontalScroll } from '../support/a11y';
import { mockApi } from '../support/mock-api';
import { mockCadastros } from '../support/mock-cadastros';
import { mockOperacao } from '../support/mock-operacao';
import { mockEntregas, PROOF, SHIPMENT } from '../support/mock-entregas';
import { navigate, signIn } from '../support/flows';

async function check(page: Page, heading: string | RegExp, context: string) {
  await expect(page.getByRole('heading', { level: 1, name: heading })).toBeVisible();
  await settle(page);
  await expectAccessible(page, context);
  await expectNoHorizontalScroll(page);
}

/** Dispensa os avisos e volta ao topo antes do axe (avisos e o cabeçalho fixo cobrem alvos). */
async function settle(page: Page) {
  const toasts = page.getByRole('button', { name: 'Dispensar aviso' });
  while ((await toasts.count()) > 0) await toasts.first().click();
  await page.evaluate(() => window.scrollTo(0, 0));
}

async function enter(page: Page, context: 'admin' | 'client') {
  const state = await mockApi(page, 'admin');
  await mockCadastros(page, state);
  await mockOperacao(page, state);
  const api = await mockEntregas(page, state);
  await signIn(page);
  const name = context === 'admin' ? 'Entrar em Transportes Exemplo Ltda.' : 'Entrar em Loja Fictícia Comércio S.A.';
  await page.getByRole('button', { name }).click();
  await expect(page).toHaveURL(context === 'admin' ? /\/admin$/ : /\/cliente$/);
  return api;
}

test.describe('PK-09 · Entregas, ocorrências, comprovantes e reversa', () => {
  test('resultado da entrega com comprovante, publicação, correção de endereço e decisão de reentrega', async ({ page }) => {
    const api = await enter(page, 'admin');

    // ---------- TL-16-01/02: lista e detalhe da entrega ----------
    await navigate(page, 'Entregas');
    await check(page, 'Entregas', 'lista de entregas');
    await page.getByRole('link', { name: 'PED-9001' }).click();
    await check(page, 'Entrega PED-9001', 'detalhe da entrega');
    await expect(page.getByText(/motivo AUSENTE/)).toBeVisible();

    await page.getByRole('button', { name: 'Registrar entrega' }).click();
    const finish = page.getByRole('dialog', { name: 'Registrar entrega' });
    await expect(finish).toBeVisible();
    await expect(finish.getByText(/entrega direta/).first()).toBeVisible();
    await expectAccessible(page, 'diálogo de registro de entrega');
    await finish.getByLabel(/Comprovante validado/).selectOption(PROOF);
    await finish.getByLabel(/Motivo da entrega direta/).fill('Destinatária encontrada no local');
    await finish.getByRole('button', { name: 'Registrar entrega' }).click();
    await expect(finish).toBeHidden();
    const call = api.calls.find((c) => c.path === `/admin/entregas/${SHIPMENT}/concluir`);
    expect(call?.headers['if-match']).toBe('"v5"');
    expect(call?.body).toMatchObject({ proofId: PROOF, directReason: 'Destinatária encontrada no local' });
    await expect(page.getByText('Entrega concluída.')).toBeVisible();

    // ---------- TL-18-02: comprovante vinculado → publicação ----------
    await page.locator('main').getByRole('link', { name: 'Comprovante', exact: true }).first().click();
    await check(page, /Comprovante LF9K2M9QW4XA/, 'detalhe do comprovante');
    await page.getByRole('button', { name: 'Publicar ao cliente' }).click();
    await expect(page.getByText('Comprovante publicado ao cliente.')).toBeVisible();

    // ---------- TL-17-01/02: ocorrência e decisão da correção ----------
    await navigate(page, 'Ocorrências');
    await check(page, 'Ocorrências', 'lista de ocorrências');
    await page.getByRole('link', { name: /AUSENTE · Destinatário ausente/ }).click();
    await check(page, 'Ocorrência AUSENTE', 'detalhe da ocorrência');
    await page.getByRole('button', { name: 'Decidir correção' }).click();
    const decide = page.getByRole('dialog', { name: 'Decidir correção de endereço' });
    await decide.getByLabel(/Motivo da decisão/).fill('Confirmado com o cliente');
    await decide.getByRole('button', { name: 'Aprovar correção' }).click();
    await expect(decide.getByText(/Confirme que a alteração pode gerar ajuste de preço/).first()).toBeVisible();
    await expectAccessible(page, 'decisão de correção com erro');
    await decide.getByRole('checkbox', { name: /ajuste de preço/ }).check();
    await decide.getByRole('button', { name: 'Aprovar correção' }).click();
    await expect(decide).toBeHidden();

    // ---------- TL-19-01/02: reversa ----------
    await navigate(page, 'Reversa');
    await check(page, 'Reversa', 'lista de reversa');
    await page.getByRole('link', { name: /Reentrega · LF9K2M9QW4XA/ }).click();
    await check(page, 'Reentrega · LF9K2M9QW4XA', 'detalhe da reentrega');
    await page.getByRole('button', { name: 'Decidir' }).click();
    const dlg = page.getByRole('dialog', { name: 'Decidir reentrega' });
    await expectAccessible(page, 'decisão de reentrega');
    await dlg.getByLabel(/Motivo da decisão/).fill('Nova janela combinada');
    await dlg.getByRole('button', { name: 'Aprovar' }).click();
    await expect(dlg).toBeHidden();
    const decided = api.calls.find((c) => c.path.endsWith('/decidir') && c.path.includes('/reversa/'));
    expect(decided?.body).toMatchObject({ decision: 'approve', attemptsGranted: 1 });
  });

  test('portal do cliente: ocorrências publicadas, comprovantes e pedido de reentrega', async ({ page }) => {
    const api = await enter(page, 'client');

    await navigate(page, 'Ocorrências');
    await check(page, 'Ocorrências', 'ocorrências do cliente');
    await expect(page.getByText('Requer sua ação')).toBeVisible();
    await page.getByRole('link', { name: 'Destinatário ausente' }).click();
    await check(page, 'Destinatário ausente', 'ocorrência publicada');
    await expect(page.getByText('Confirme o endereço para a nova tentativa.')).toBeVisible();
    await expect(page.getByText(/Portão fechado/)).toHaveCount(0);

    await navigate(page, 'Comprovantes');
    await check(page, 'Comprovantes', 'comprovantes do cliente');
    await expect(page.getByRole('button', { name: 'Baixar comprovante de PED-9001' })).toBeVisible();
    await expect(page.getByText(/Observação interna/)).toHaveCount(0);

    await navigate(page, 'Reentregas');
    await check(page, 'Reentregas e devoluções', 'reversa do cliente');
    await page.getByRole('link', { name: 'Solicitar reentrega' }).first().click();
    await check(page, 'Solicitar reentrega', 'nova reentrega');
    await page.getByRole('button', { name: 'Solicitar reentrega' }).click();
    await expect(page.getByText('Escolha o pedido.').first()).toBeVisible();
    await expectAccessible(page, 'nova reentrega com erros');
    await page.getByLabel(/^Pedido/).selectOption(SHIPMENT);
    await page.getByLabel(/Motivo/).fill('Estarei em casa amanhã');
    await page.getByRole('button', { name: 'Solicitar reentrega' }).click();
    await check(page, /Reentrega · PED-9001/, 'reentrega solicitada');
    expect(api.calls.find((c) => c.path === '/cliente/reentregas')?.body).toMatchObject({ shipmentId: SHIPMENT, volumeIds: [] });
  });
});
