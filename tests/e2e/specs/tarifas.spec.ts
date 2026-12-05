import { expect, test, type Page } from '@playwright/test';
import { expectAccessible, expectNoHorizontalScroll } from '../support/a11y';
import { mockApi } from '../support/mock-api';
import { mockCadastros } from '../support/mock-cadastros';
import { mockTarifas, SHIPMENT_ID } from '../support/mock-tarifas';
import { navigate, signIn } from '../support/flows';

const req = (label: string) => `${label} (obrigatório)`;

async function check(page: Page, heading: string, context: string) {
  await expect(page.getByRole('heading', { level: 1, name: heading })).toBeVisible();
  await expectAccessible(page, context);
  await expectNoHorizontalScroll(page);
}

test.describe('PK-05 · Tarifas, simulação e ajuste (administração)', () => {
  test('nova versão de tabela, publicação com motivo, simulação e ajuste por encomenda', async ({ page }) => {
    const state = await mockApi(page, 'admin');
    await mockCadastros(page, state);
    const api = await mockTarifas(page, state);
    await signIn(page);
    await page.getByRole('button', { name: 'Entrar em Transportes Exemplo Ltda.' }).click();
    await expect(page).toHaveURL(/\/admin$/);

    // ---------- TL-07-01: tabelas de preço ----------
    await navigate(page, 'Tarifas');
    await check(page, 'Tabelas de preços', 'tabelas de preço');
    await expect(page.getByText('Tabela geral Expresso').first()).toBeVisible();
    await page.getByRole('button', { name: /Nova versão\s*de Tabela geral Expresso/ }).click();
    let dialog = page.getByRole('dialog', { name: 'Nova versão de Tabela geral Expresso' });
    await expect(dialog).toBeVisible();
    await expectAccessible(page, 'editor de tabela de preço');
    await dialog.getByRole('button', { name: 'Salvar rascunho' }).click();
    await expect(dialog.getByRole('alert').first()).toContainText('Informe o início da vigência.');
    await dialog.getByLabel(req('Início da vigência'), { exact: true }).fill('2099-01-01T08:00');
    await dialog.getByRole('tab', { name: /Faixas de peso/ }).click();
    await dialog.getByLabel(req('Frete base (R$)')).first().fill('13.00');
    await expectAccessible(page, 'faixas de peso');
    await dialog.getByRole('tab', { name: /Extras/ }).click();
    await expect(dialog.getByLabel(req('Código')).first()).toHaveValue('SEGURO');
    await dialog.getByRole('button', { name: 'Salvar rascunho' }).click();
    await expect(dialog).toBeHidden();
    const put = api.calls.find((c) => c.method === 'PUT');
    expect(put?.headers['if-none-match']).toBe('*');
    expect(put?.body).toMatchObject({ bands: [{ fromKg: '0', toKg: '10', base: '13.00' }, { fromKg: '10', toKg: '30' }, { fromKg: '30', toKg: null }] });

    await page.getByRole('button', { name: /^Publicar\s/ }).first().click();
    dialog = page.getByRole('dialog', { name: 'Publicar versão da tabela' });
    await expect(dialog).toBeVisible();
    await dialog.getByLabel(/Motivo da aprovação/).fill('Reajuste anual aprovado pela diretoria');
    await dialog.getByRole('button', { name: 'Publicar' }).click();
    await expect(dialog).toBeHidden();
    const publish = api.calls.find((c) => c.path.endsWith('/publicar'));
    expect(publish?.headers['if-match']).toBe('"v1"');
    expect(publish?.headers['idempotency-key']).toBeTruthy();
    await expect(page.getByRole('table', { name: /Versões de tabelas de preço/ }).getByText('Prevista')).toBeVisible();

    // ---------- TL-07-02: simulador ----------
    await navigate(page, 'Simulador');
    await check(page, 'Simulador de preço', 'simulador de preço');
    const form = page.getByRole('form', { name: 'Simulação de preço' });
    await form.getByLabel(req('Serviço')).selectOption({ label: 'EXP · Expresso' });
    await form.getByLabel(req('Cliente')).selectOption({ label: 'LOJA-01 · Loja Fictícia Comércio S.A.' });
    await form.getByLabel(req('Filial')).selectOption({ index: 1 });
    await form.getByLabel(req('Peso (kg)')).fill('3');
    await form.getByLabel(req('Compr. (cm)')).fill('20');
    await form.getByLabel(req('Largura (cm)')).fill('20');
    await form.getByLabel(req('Altura (cm)')).fill('15');
    await form.getByLabel('Códigos de extras (opcional)').fill('SEGURO');
    await form.getByRole('button', { name: 'Simular preço' }).click();
    await expect(page.getByTestId('quote-total')).toHaveText(/R\$\s15,00/);
    await expect(page.getByRole('table', { name: /Composição do preço/ })).toBeVisible();
    await expectAccessible(page, 'resultado da simulação');
    await expectNoHorizontalScroll(page);

    // ---------- EP-07-06: ajuste por encomenda ----------
    await page.getByLabel('Encomenda (identificador)').fill(SHIPMENT_ID);
    await page.getByRole('button', { name: 'Consultar preço' }).click();
    await expect(page.getByTestId('shipment-current-total')).toHaveText(/15,00/);
    const adj = page.getByRole('form', { name: 'Registrar ajuste' });
    await adj.getByLabel(/Valor do ajuste/).fill('-2,50');
    await adj.getByLabel(/Motivo/).fill('Avaria parcial comprovada');
    await adj.getByRole('button', { name: 'Registrar ajuste' }).click();
    await expect(page.getByTestId('shipment-current-total')).toHaveText(/12,50/);
    const post = api.calls.find((c) => c.path.endsWith('/ajustes-de-preco'));
    expect(post?.headers['if-match']).toBe('"v4"');
    expect(post?.body).toEqual({ delta: '-2.50', reason: 'Avaria parcial comprovada' });
    await expectAccessible(page, 'ajuste por encomenda');
  });
});
