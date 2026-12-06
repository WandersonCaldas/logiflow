import { expect, test, type Locator, type Page } from '@playwright/test';
import { expectAccessible, expectNoHorizontalScroll } from '../support/a11y';
import { mockApi } from '../support/mock-api';
import { mockCadastros } from '../support/mock-cadastros';
import { mockOperacao } from '../support/mock-operacao';
import { navigate, signIn } from '../support/flows';

const req = (label: string) => `${label} (obrigatório)`;

async function check(page: Page, heading: string | RegExp, context: string) {
  await expect(page.getByRole('heading', { level: 1, name: heading })).toBeVisible();
  await expectAccessible(page, context);
  await expectNoHorizontalScroll(page);
}

async function fillContact(scope: Locator, name: string) {
  await scope.getByLabel(req('Nome')).first().fill(name);
  await scope.getByLabel(req('CEP')).fill('01001000');
  await scope.getByLabel(req('UF')).selectOption('SP');
  await scope.getByLabel(req('Município')).fill('São Paulo');
  await scope.getByLabel(req('Bairro')).fill('Centro');
  await scope.getByLabel(req('Logradouro')).fill('Rua das Amostras');
  await scope.getByLabel(req('Número')).fill('100');
}

test.describe('PK-04 · Operação (administração)', () => {
  test('aceite com preço, etiquetas, leitura, agendamento, atribuição e recolhimento com posse', async ({ page }) => {
    const state = await mockApi(page, 'admin');
    await mockCadastros(page, state);
    const api = await mockOperacao(page, state);
    await signIn(page);
    await page.getByRole('button', { name: 'Entrar em Transportes Exemplo Ltda.' }).click();
    await expect(page).toHaveURL(/\/admin$/);

    // ---------- TL-10-01/03: encomendas, aceite e documentos ----------
    await navigate(page, 'Encomendas');
    await check(page, 'Encomendas', 'lista de encomendas');
    await page.getByRole('link', { name: 'PED-1001' }).click();
    await check(page, 'Encomenda PED-1001', 'ficha da encomenda');
    await page.getByRole('button', { name: 'Aceitar encomenda' }).click();
    let dialog = page.getByRole('dialog', { name: 'Aceitar encomenda' });
    await expect(dialog.getByTestId('accept-quote-total')).toHaveText(/R\$\s15,00/);
    await expectAccessible(page, 'aceite da encomenda');
    await dialog.getByRole('button', { name: 'Aceitar e capturar preço' }).click();
    await expect(dialog).toBeHidden();
    const accept = api.calls.find((c) => c.path.endsWith('/aceitar') && c.path.includes('encomendas'));
    expect(accept?.headers['if-match']).toBe('"v1"');
    expect(accept?.headers['idempotency-key']).toBeTruthy();
    expect(accept?.body).toEqual({ quoteId: 'q0000000-0000-4000-8000-000000000004' });
    await expect(page.getByRole('heading', { level: 1, name: 'Encomenda PED-1001' })).toBeVisible();
    await expect(page.locator('.lf-page-header').getByText('Aceita')).toBeVisible();

    await page.getByRole('button', { name: 'Emitir etiquetas' }).first().click();
    dialog = page.getByRole('dialog', { name: 'Emitir etiquetas (100 × 150 mm)' });
    await expectAccessible(page, 'emissão de etiquetas');
    await dialog.getByRole('button', { name: 'Emitir' }).click();
    await expect(dialog).toBeHidden();
    const docs = page.getByRole('table', { name: 'Documentos operacionais' });
    await expect(docs.getByText('VA7K2M9QW4XB1', { exact: true })).toBeVisible();
    await expect(docs.getByText('VA7K2M9QW4XB2', { exact: true })).toBeVisible();
    await expectAccessible(page, 'documentos da encomenda');
    await expectNoHorizontalScroll(page);
    const download = page.waitForEvent('download');
    await docs.getByRole('button', { name: /Baixar PDF/ }).first().click();
    expect((await download).suggestedFilename()).toBe('etiqueta.pdf');

    await page.getByRole('tab', { name: 'Eventos' }).click();
    await expect(page.getByText('Pedido aceito · total R$ 15,00')).toBeVisible();

    // ---------- TL-11-02: estação de leitura ----------
    await navigate(page, 'Leitura de volumes');
    await check(page, 'Leitura de volumes', 'estação de leitura');
    const code = page.getByLabel('Código lido ou digitado');
    await code.fill('va7k2m9qw4xb2');
    await code.press('Enter');
    const result = page.getByTestId('scan-result');
    await expect(result.getByText('VA7K2M9QW4XB2')).toBeVisible();
    await expect(result.getByText('2 de 2')).toBeVisible();
    // Após cada leitura o campo volta a receber o foco, pronto para o próximo volume.
    await expect(code).toBeFocused();
    await expect(code).toHaveValue('');
    await code.fill('NAOEXISTE99');
    await code.press('Enter');
    await expect(page.getByText('Volume não encontrado.')).toBeVisible();
    await expectAccessible(page, 'resultado da leitura');

    // ---------- TL-09-01/02: coleta ----------
    await navigate(page, 'Coletas');
    await check(page, 'Coletas', 'lista de coletas');
    await page.getByRole('link', { name: 'COL-2001' }).click();
    await check(page, 'Coleta COL-2001', 'ficha da coleta');
    await page.getByRole('button', { name: 'Aceitar e agendar' }).click();
    dialog = page.getByRole('dialog', { name: 'Aceitar e agendar coleta' });
    await expectAccessible(page, 'aceite da coleta');
    await dialog.getByRole('button', { name: 'Aceitar e agendar' }).click();
    await expect(dialog).toBeHidden();
    await expect(page.locator('.lf-page-header').getByText('Agendada')).toBeVisible();

    await page.getByRole('button', { name: 'Atribuir entregador e veículo' }).click();
    dialog = page.getByRole('dialog', { name: 'Atribuir coleta' });
    await dialog.getByLabel(req('Entregador')).selectOption({ label: 'E01 · Paulo Entregador' });
    await dialog.getByLabel(req('Veículo')).selectOption({ index: 1 });
    await expectAccessible(page, 'atribuição da coleta');
    await dialog.getByRole('button', { name: 'Atribuir e reservar' }).click();
    await expect(dialog).toBeHidden();
    await expect(page.locator('.lf-page-header').getByText('Atribuída')).toBeVisible();

    await page.getByRole('button', { name: 'Registrar recolhimento' }).click();
    dialog = page.getByRole('dialog', { name: 'Registrar recolhimento' });
    await dialog.getByRole('checkbox', { name: /PED-1002/ }).check();
    await dialog.getByRole('button', { name: /Marcar todos\s*os volumes de PED-1002/ }).click();
    await expectAccessible(page, 'recolhimento da coleta');
    await expectNoHorizontalScroll(page);
    await dialog.getByRole('button', { name: 'Registrar recolhimento' }).click();
    await expect(dialog).toBeHidden();
    await expect(page.locator('.lf-page-header').getByText('Coletada')).toBeVisible();
    const collect = api.calls.find((c) => c.path.endsWith('/recolher'));
    expect(collect?.headers['if-match']).toBe('"v3"');
    expect(collect?.body).toMatchObject({ shipmentIds: ['e4000000-0000-4000-8000-000000000002'], volumeIds: ['e4000000-0000-4000-8000-000000000001'] });
    await expect(page.getByText('Coletados 1 volume(s)')).toBeVisible();
    await page.getByRole('link', { name: /Encomenda e4000000/ }).click();
    await expect(page.getByRole('heading', { level: 1, name: 'Encomenda PED-1002' })).toBeVisible();
    await expect(page.getByText('Com entregador')).toBeVisible();
  });
});

test.describe('PK-04 · Operação (portal do cliente)', () => {
  test('novo pedido, rastreamento, comprovante impresso e coleta com cancelamento', async ({ page }) => {
    const state = await mockApi(page, 'admin');
    await mockCadastros(page, state);
    const api = await mockOperacao(page, state);
    await signIn(page);
    await page.getByRole('button', { name: 'Entrar em Loja Fictícia Comércio S.A.' }).click();
    await expect(page).toHaveURL(/\/cliente$/);

    await navigate(page, 'Pedidos');
    await check(page, 'Pedidos de entrega', 'pedidos do cliente');
    await page.getByRole('link', { name: 'Novo pedido' }).first().click();
    await check(page, 'Novo pedido de entrega', 'novo pedido do cliente');
    const form = page.getByRole('form', { name: 'Enviar pedido' });
    await form.getByRole('button', { name: 'Enviar pedido' }).click();
    await expect(form.getByRole('alert').first()).toContainText('Informe a referência do pedido.');
    await form.getByLabel(req('Referência')).fill('PED-CLI-1');
    await form.getByLabel(req('Serviço')).selectOption({ label: 'EXP · Expresso' });
    await fillContact(form.getByRole('group', { name: 'Remetente', exact: true }), 'Loja Fictícia');
    await fillContact(form.getByRole('group', { name: 'Destinatário', exact: true }), 'João Recebedor');
    const vol = form.getByRole('group', { name: 'Volume 1' });
    await vol.getByLabel(req('Peso (kg)')).fill('2,5');
    await vol.getByLabel(req('Compr. (cm)')).fill('30');
    await vol.getByLabel(req('Largura (cm)')).fill('20');
    await vol.getByLabel(req('Altura (cm)')).fill('10');
    await form.getByRole('button', { name: 'Enviar pedido' }).click();
    await check(page, 'Pedido PED-CLI-1', 'rastreamento do pedido');
    const create = api.calls.find((c) => c.method === 'POST' && c.path === '/cliente/encomendas');
    expect(create?.headers['idempotency-key']).toBeTruthy();
    expect(create?.body).toMatchObject({ ref: 'PED-CLI-1', volumes: [{ ordinal: 1, weightKg: '2.5', lengthCm: '30' }] });
    expect(create?.body).not.toHaveProperty('branchId');
    await expect(page.getByRole('list', { name: 'Etapas do pedido' })).toBeVisible();
    await expect(page.getByText('Pedido recebido')).toBeVisible();

    // Comprovante: a impressão esconde a casca e mostra o cabeçalho do documento.
    await page.emulateMedia({ media: 'print' });
    await expect(page.locator('.lf-sidebar')).toBeHidden();
    await expect(page.getByText(/Comprovante emitido em/)).toBeVisible();
    await page.emulateMedia({ media: 'screen' });

    await page.getByRole('button', { name: 'Cancelar pedido' }).click();
    const cancel = page.getByRole('dialog', { name: 'Cancelar pedido' });
    await cancel.getByLabel(/Motivo/).fill('Pedido em duplicidade');
    await cancel.getByRole('button', { name: 'Cancelar pedido' }).click();
    await expect(cancel).toBeHidden();
    await expect(page.getByText('Pedido cancelado.').first()).toBeVisible();

    await navigate(page, 'Coletas');
    await check(page, 'Coletas', 'coletas do cliente');
    await page.getByRole('link', { name: 'Solicitar coleta' }).first().click();
    await check(page, 'Solicitar coleta', 'solicitação de coleta');
    const pform = page.getByRole('form', { name: 'Solicitar coleta' });
    await pform.getByLabel(req('Referência')).fill('COL-CLI-1');
    await pform.getByLabel(req('Serviço')).selectOption({ label: 'EXP · Expresso' });
    await pform.getByLabel(req('Volumes previstos')).fill('3');
    await fillContact(pform.getByRole('group', { name: 'Local de coleta', exact: true }), 'Expedição Loja');
    await pform.getByRole('button', { name: 'Solicitar coleta' }).click();
    await check(page, 'Coleta COL-CLI-1', 'coleta do cliente');
    await expect(page.getByText('Coleta solicitada').first()).toBeVisible();
    await page.getByRole('button', { name: 'Cancelar coleta' }).click();
    const pc = page.getByRole('dialog', { name: 'Cancelar coleta' });
    await pc.getByLabel(/Motivo/).fill('Retirada no balcão');
    await pc.getByRole('button', { name: 'Cancelar coleta' }).click();
    await expect(pc).toBeHidden();
    await expect(page.locator('.lf-page-header').getByText('Cancelada')).toBeVisible();
  });
});
