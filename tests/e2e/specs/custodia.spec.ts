import { expect, test, type Page } from '@playwright/test';
import { expectAccessible, expectNoHorizontalScroll } from '../support/a11y';
import { mockApi } from '../support/mock-api';
import { mockCadastros } from '../support/mock-cadastros';
import { mockOperacao } from '../support/mock-operacao';
import { mockRoteirizacao } from '../support/mock-roteirizacao';
import { mockCustodia, RECONCILIATION, TRANSFER } from '../support/mock-custodia';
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
  await mockRoteirizacao(page, state);
  const api = await mockCustodia(page, state);
  await signIn(page);
  await page.getByRole('button', { name: 'Entrar em Transportes Exemplo Ltda.' }).click();
  await expect(page).toHaveURL(/\/admin$/);
  return api;
}

async function read(scope: Page | ReturnType<Page['getByRole']>, code: string) {
  const input = scope.getByLabel('Código lido ou digitado');
  await input.fill(code);
  await input.press('Enter');
}

test.describe('PK-07 · Custódia, conferência, expedição e transferências', () => {
  test('posição, estação de leitura, extrato e tratativa da conciliação', async ({ page }) => {
    const api = await enter(page);

    // ---------- TL-12-01: posição de custódia ----------
    await navigate(page, 'Custódia');
    await check(page, 'Posição de custódia', 'posição de custódia');
    await expect(page.getByRole('link', { name: 'VC7K2M9QW4X1' })).toBeVisible();

    // ---------- TL-12-02: estação de leitura (recebimento) ----------
    await page.getByRole('link', { name: 'Estação de leitura' }).click();
    await check(page, 'Estação de leitura', 'estação de leitura');
    await page.getByLabel(/^Depósito/).selectOption({ label: 'DEP-01 · Depósito Centro' });
    await read(page, 'vc7k2m9qw4x5');
    await expect(page.getByText('Recebido no depósito.')).toBeVisible();
    const receive = api.calls.find((c) => c.path.endsWith('/receber'));
    expect(receive?.headers['if-match']).toBe('"v1"');
    expect(receive?.headers['idempotency-key']).toBeTruthy();
    await settle(page);
    await expectAccessible(page, 'estação com resultado da leitura');

    // ---------- TL-12-03: extrato do volume ----------
    await page.goBack();
    await check(page, 'Posição de custódia', 'posição de custódia (retorno)');
    await page.getByRole('link', { name: 'VC7K2M9QW4X1' }).click();
    await check(page, 'Volume VC7K2M9QW4X1', 'extrato do volume');
    await page.getByRole('button', { name: /^Compensar/ }).click();
    await expect(page.getByRole('dialog', { name: 'Compensar movimento' })).toBeVisible();
    await expectAccessible(page, 'diálogo de compensação');
    await page.getByRole('dialog', { name: 'Compensar movimento' }).getByRole('button', { name: 'Cancelar' }).click();

    // ---------- TL-12-04: conciliação e tratativa ----------
    await page.goBack();
    await page.getByRole('link', { name: 'Conciliações' }).click();
    await check(page, 'Conciliação física', 'lista de conciliações');
    await page.getByRole('link', { name: /\d{2}\/\d{2}\/\d{4}/ }).first().click();
    await check(page, /^Conciliação de/, 'detalhe da conciliação');
    await page.getByLabel(/^Decisão para volume /).selectOption('keep-blocked');
    await page.getByLabel('Decisão para VZ9X8C7V6B5N').selectOption('accept-count');
    await page.getByLabel('Motivo da tratativa').fill('Contagem conferida pelo supervisor');
    await page.getByRole('button', { name: 'Registrar tratativa' }).click();
    await expect(page.getByRole('button', { name: 'Registrar tratativa' })).toHaveCount(0);
    expect(api.calls.find((c) => c.path === `/admin/custodia/conciliacoes/${RECONCILIATION}/resolver`)?.headers['if-match']).toBe('"v2"');
    await settle(page);
    await expectAccessible(page, 'conciliação tratada');
    await expectNoHorizontalScroll(page);
  });

  test('expedição: abertura do romaneio fechado, conferência e liberação; transferência embarca e recebe', async ({ page }) => {
    const api = await enter(page);

    // ---------- TL-13-01/02: fila e conferência de saída ----------
    await navigate(page, 'Expedição');
    await check(page, 'Fila de expedição', 'fila de expedição');
    await page.getByRole('button', { name: /^Abrir expedição/ }).first().click();
    await check(page, 'Expedição ROM-CTR-2026-000001', 'conferência de saída');
    await read(page, 'VR8K2M9QW4X1');
    await page.getByRole('button', { name: 'Conferir leituras' }).click();
    await page.getByRole('button', { name: 'Liberar saída' }).click();
    const release = page.getByRole('dialog', { name: 'Liberar saída' });
    await expectAccessible(page, 'confirmação da liberação');
    await release.getByRole('button', { name: 'Liberar' }).click();
    await expect(page.getByText('Expedição liberada')).toBeVisible();
    expect(api.calls.find((c) => c.path.endsWith('/conferir'))?.headers['if-match']).toBe('"v1"');
    expect(api.calls.find((c) => c.path.endsWith('/liberar'))?.headers['if-match']).toBe('"v2"');
    await settle(page);
    await expectAccessible(page, 'expedição liberada');
    await expectNoHorizontalScroll(page);

    // ---------- TL-13-03/04: transferência entre unidades ----------
    await navigate(page, 'Transferências');
    await check(page, 'Transferências', 'lista de transferências');
    await page.getByRole('link', { name: 'TRF-CTR-2026-000001' }).click();
    await check(page, 'Transferência TRF-CTR-2026-000001', 'ficha da transferência');
    await page.getByRole('button', { name: 'Embarcar' }).click();
    const ship = page.getByRole('dialog', { name: 'Embarcar transferência' });
    await read(ship, 'VT7K2M9QW4X1');
    await read(ship, 'VT7K2M9QW4X2');
    await expect(ship.getByText(/0 faltante\(s\) de 2 esperado\(s\)/)).toBeVisible();
    await expectAccessible(page, 'diálogo de embarque');
    await ship.getByRole('button', { name: 'Confirmar embarque' }).click();
    await expect(ship).toBeHidden();
    expect(api.calls.find((c) => c.path === `/admin/transferencias/${TRANSFER}/embarcar`)?.headers['if-match']).toBe('"v1"');

    await page.getByRole('button', { name: 'Receber chegada' }).click();
    const arrival = page.getByRole('dialog', { name: 'Receber chegada' });
    await read(arrival, 'VT7K2M9QW4X1');
    await arrival.getByRole('button', { name: 'Registrar chegada' }).click();
    await expect(arrival).toBeHidden();
    await expect(page.getByText('Divergências da última leitura')).toBeVisible();
    await expect(page.getByRole('button', { name: 'Imprimir relação' })).toBeVisible();
    await settle(page);
    await expectAccessible(page, 'transferência com chegada parcial');
    await expectNoHorizontalScroll(page);
  });
});
