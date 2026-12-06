import { expect, test, type Page } from '@playwright/test';
import { expectAccessible, expectNoHorizontalScroll } from '../support/a11y';
import { mockApi } from '../support/mock-api';
import { mockCadastros } from '../support/mock-cadastros';
import { mockFinanceiro } from '../support/mock-financeiro';
import { navigate, signIn } from '../support/flows';

const req = (label: string) => `${label} (obrigatório)`;

/** Dispensa os avisos e volta ao topo antes do axe (avisos e o cabeçalho fixo cobrem alvos). */
async function settle(page: Page) {
  const toasts = page.getByRole('button', { name: 'Dispensar aviso' });
  while ((await toasts.count()) > 0) await toasts.first().click();
  await page.evaluate(() => window.scrollTo(0, 0));
}

async function check(page: Page, heading: string | RegExp, context: string) {
  await expect(page.getByRole('heading', { level: 1, name: heading })).toBeVisible();
  await settle(page);
  await expectAccessible(page, context);
  await expectNoHorizontalScroll(page);
}

async function enter(page: Page, context: 'admin' | 'client') {
  const state = await mockApi(page, 'admin');
  await mockCadastros(page, state);
  const api = await mockFinanceiro(page, state);
  await signIn(page);
  const name = context === 'admin' ? 'Entrar em Transportes Exemplo Ltda.' : 'Entrar em Loja Fictícia Comércio S.A.';
  await page.getByRole('button', { name }).click();
  await expect(page).toHaveURL(context === 'admin' ? /\/admin$/ : /\/cliente$/);
  return api;
}

test.describe('PK-10 · Faturamento, recebimentos e comissões', () => {
  test('fatura: rascunho com encargos elegíveis, emissão, recebimento e decisão de ajuste', async ({ page }) => {
    const api = await enter(page, 'admin');

    // ---------- TL-21-01 · encargos ----------
    await navigate(page, 'Encargos');
    await check(page, 'Encargos', 'encargos');
    await expect(page.getByText('Frete da encomenda PED-0001').first()).toBeVisible();

    // ---------- TL-21-02 · faturas e rascunho ----------
    await navigate(page, 'Faturas');
    await check(page, 'Faturas', 'faturas');
    await page.getByRole('button', { name: 'Nova fatura' }).click();
    let dialog = page.getByRole('dialog', { name: 'Nova fatura' });
    await expect(dialog).toBeVisible();
    await dialog.getByRole('button', { name: 'Criar rascunho' }).click();
    await expect(dialog.getByRole('alert').first()).toContainText('Escolha a filial.');
    await dialog.getByLabel(req('Filial')).selectOption({ label: 'CTR · Centro' });
    await dialog.getByLabel(req('Cliente')).selectOption({ label: 'LOJA-01 · Loja Fictícia Comércio S.A.' });
    await dialog.getByLabel('Selecionar todos (2)').check();
    await expect(dialog.getByText(/Total R\$\s40,00/)).toBeVisible();
    await expectAccessible(page, 'nova fatura');
    await dialog.getByRole('button', { name: 'Criar rascunho' }).click();
    await check(page, 'Rascunho de fatura', 'rascunho de fatura');
    const create = api.calls.find((c) => c.method === 'POST' && c.path === '/admin/faturas');
    expect(create?.headers['idempotency-key']).toBeTruthy();
    expect((create?.body as { chargeIds: string[] }).chargeIds).toHaveLength(2);

    // ---------- TL-21-03 · emissão ----------
    await page.getByRole('button', { name: 'Emitir fatura' }).click();
    dialog = page.getByRole('dialog', { name: 'Emitir fatura' });
    await expect(dialog).toBeVisible();
    await dialog.getByRole('button', { name: 'Emitir' }).click();
    await check(page, /^Fatura FAT-CTR-2026-/, 'fatura emitida');
    expect(api.calls.find((c) => c.path.endsWith('/emitir'))?.headers['if-match']).toBe('"v1"');

    // ---------- EP-21-07 · recebimento ----------
    await page.getByRole('button', { name: 'Registrar recebimento' }).click();
    dialog = page.getByRole('dialog', { name: 'Registrar recebimento' });
    await dialog.getByLabel(req('Forma')).selectOption('pix');
    await dialog.getByLabel(req('Referência externa')).fill('PIX-E2E-2');
    await expectAccessible(page, 'registrar recebimento');
    await dialog.getByRole('button', { name: 'Registrar recebimento' }).click();
    await expect(dialog).toBeHidden();
    await expect(page.getByText('PIX-E2E-2', { exact: false })).toBeVisible();

    // ---------- EP-21-10 · decisão de ajuste proposto por outra pessoa ----------
    await navigate(page, 'Faturas');
    await page.getByRole('link', { name: 'FAT-CTR-2026-000001' }).click();
    await check(page, 'Fatura FAT-CTR-2026-000001', 'fatura com proposta');
    await page.getByRole('button', { name: 'Decidir' }).click();
    dialog = page.getByRole('dialog', { name: 'Decidir proposta' });
    await dialog.getByLabel(req('Decisão'), { exact: true }).selectOption('approve');
    await dialog.getByLabel(req('Motivo da decisão')).fill('Desconto conferido');
    await dialog.getByRole('button', { name: 'Registrar decisão' }).click();
    await expect(dialog).toBeHidden();
    await expect(page.getByText('FAT-CTR-2026-000001/A01')).toBeVisible();

    // ---------- TL-21-04 · contas a receber ----------
    await navigate(page, 'Contas a receber');
    await check(page, 'Contas a receber', 'contas a receber');
    await expect(page.getByRole('link', { name: 'Ver faturas' })).toBeVisible();
  });

  test('comissões: políticas, simulação e aprovação do acerto', async ({ page }) => {
    const api = await enter(page, 'admin');

    await navigate(page, 'Políticas de comissão');
    await check(page, 'Políticas de comissão', 'políticas de comissão');
    await page.getByRole('button', { name: 'Nova versão' }).click();
    let dialog = page.getByRole('dialog', { name: 'Nova versão de política' });
    await dialog.getByLabel(req('Valor (R$)')).fill('3.50');
    await expectAccessible(page, 'editor de política');
    await dialog.getByRole('button', { name: 'Criar versão' }).click();
    await expect(dialog).toBeHidden();
    expect(api.calls.find((c) => c.method === 'PUT')?.headers['if-none-match']).toBe('*');

    await navigate(page, 'Comissões');
    await check(page, 'Lançamentos de comissão', 'lançamentos de comissão');
    await page.getByRole('button', { name: 'Simular' }).click();
    dialog = page.getByRole('dialog', { name: 'Simular comissão' });
    await dialog.getByLabel(req('Filial')).selectOption({ label: 'CTR · Centro' });
    await dialog.getByLabel(req('Entregador')).selectOption({ label: 'E01 · Paulo Entregador' });
    await dialog.getByRole('button', { name: 'Simular' }).click();
    await expect(dialog.getByText(/Comissão simulada: R\$\s3,00/)).toBeVisible();
    await dialog.getByRole('button', { name: 'Cancelar' }).click();

    await navigate(page, 'Acertos');
    await check(page, 'Acertos de comissão', 'acertos');
    await page.getByRole('link', { name: /^\d{2}\/\d{2}\/\d{4} a / }).first().click();
    await check(page, /^Acerto · /, 'acerto fechado');
    await page.getByRole('button', { name: 'Aprovar acerto' }).click();
    dialog = page.getByRole('dialog', { name: 'Aprovar acerto' });
    await dialog.getByLabel(/Motivo/).fill('Conferido com os comprovantes');
    await dialog.getByRole('button', { name: 'Aprovar' }).click();
    await expect(page.getByRole('button', { name: 'Registrar pagamento' })).toBeVisible();
    expect(api.calls.find((c) => c.path.endsWith('/aprovar'))?.headers['if-match']).toBe('"v2"');
  });

  test('portal do cliente: faturas publicadas, detalhe com saldo discriminado e extrato', async ({ page }) => {
    await enter(page, 'client');
    await navigate(page, 'Faturas e extrato');
    await check(page, 'Financeiro', 'financeiro do cliente');
    await page.getByRole('link', { name: 'FAT-CTR-2026-000001' }).click();
    await check(page, 'Fatura FAT-CTR-2026-000001', 'detalhe financeiro do cliente');
    await expect(page.getByText('Créditos aplicados')).toBeVisible();
    await expect(page.getByRole('button', { name: 'Baixar PDF' })).toBeVisible();
    await expect(page.getByText('Desconto comercial fictício')).toHaveCount(0);
    await navigate(page, 'Faturas e extrato');
    await page.getByRole('link', { name: 'Extrato', exact: true }).click();
    await check(page, 'Financeiro', 'extrato do cliente');
    await expect(page.getByText('Emissão da fatura').first()).toBeVisible();
  });
});
