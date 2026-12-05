import { expect, test, type Locator, type Page } from '@playwright/test';
import { expectAccessible, expectNoHorizontalScroll } from '../support/a11y';
import { mockApi } from '../support/mock-api';
import { mockCadastros } from '../support/mock-cadastros';
import { navigate, signIn } from '../support/flows';

const req = (label: string) => `${label} (obrigatório)`;

async function fillAddress(scope: Locator, cep: string) {
  await scope.getByLabel(req('CEP'), { exact: true }).fill(cep);
  await scope.getByLabel(req('UF'), { exact: true }).selectOption('SP');
  await scope.getByLabel(req('Município'), { exact: true }).fill('São Paulo');
  await scope.getByLabel(req('Bairro'), { exact: true }).fill('Centro');
  await scope.getByLabel(req('Logradouro'), { exact: true }).fill('Rua Fictícia');
  await scope.getByLabel(req('Número'), { exact: true }).fill('10');
}

async function check(page: Page, heading: string, context: string) {
  await expect(page.getByRole('heading', { level: 1, name: heading })).toBeVisible();
  await expectAccessible(page, context);
  await expectNoHorizontalScroll(page);
}

test.describe('PK-03 · Cadastros e configurações (administração)', () => {
  test('clientes, destinatários, frota, áreas, serviços e configurações', async ({ page }) => {
    const state = await mockApi(page, 'admin');
    const api = await mockCadastros(page, state);
    await signIn(page);
    await page.getByRole('button', { name: 'Entrar em Transportes Exemplo Ltda.' }).click();
    await expect(page).toHaveURL(/\/admin$/);

    // ---------- Clientes: cadastro com portal habilitado leva ao convite do administrador do cliente ----------
    await navigate(page, 'Clientes');
    await check(page, 'Clientes', 'clientes');
    await expect(page.getByText('Loja Fictícia Comércio S.A.').first()).toBeVisible();
    await page.getByRole('button', { name: 'Novo cliente' }).first().click();
    let dialog = page.getByRole('dialog', { name: 'Novo cliente' });
    await expect(dialog).toBeVisible();
    await expectAccessible(page, 'editor de cliente');
    await dialog.getByRole('button', { name: 'Cadastrar cliente' }).click();
    await expect(dialog.getByRole('alert').first()).toContainText('Escolha ao menos uma filial.');
    await dialog.getByLabel(req('Código'), { exact: true }).fill('ATAC-03');
    await dialog.getByLabel(req('Nome'), { exact: true }).fill('Atacado Amostra Ltda.');
    await dialog.getByLabel('CTR · Centro').check();
    await fillAddress(dialog, '01001000');
    await dialog.getByLabel(/^Portal do cliente habilitado/).check();
    await dialog.getByRole('button', { name: 'Cadastrar cliente' }).click();
    await expect(dialog.getByText('Portal do cliente habilitado.')).toBeVisible();
    const created = api.calls.find((c) => c.method === 'PUT' && c.path.startsWith('/admin/clientes/'));
    expect(created?.headers['if-none-match']).toBe('*');
    expect(created?.body).toMatchObject({ code: 'ATAC-03', branchIds: [expect.any(String)], portalEnabled: true });
    await dialog.getByRole('link', { name: 'Convidar administrador do cliente' }).click();
    await expect(page).toHaveURL(/\/admin\/cadastros\/clientes\/[0-9a-f-]+\/acesso$/);
    await check(page, 'Acesso inicial do cliente', 'acesso inicial do cliente');
    await expect(page.getByText('ATAC-03 · Atacado Amostra Ltda.').first()).toBeVisible();

    // ---------- Destinatários do cliente ----------
    await navigate(page, 'Destinatários');
    await expect(page.getByRole('heading', { level: 1, name: 'Destinatários' })).toBeVisible();
    await page.getByLabel('Cliente', { exact: true }).selectOption({ label: 'LOJA-01 · Loja Fictícia Comércio S.A.' });
    await expect(page.getByText('Maria Destinatária').first()).toBeVisible();
    await check(page, 'Destinatários', 'destinatários');
    await page.getByRole('button', { name: 'Novo destinatário' }).first().click();
    dialog = page.getByRole('dialog', { name: 'Novo destinatário' });
    await dialog.getByRole('button', { name: 'Cadastrar destinatário' }).click();
    await expect(dialog.getByRole('alert').first()).toContainText('Informe o nome.');
    await expectAccessible(page, 'editor de destinatário');
    await page.keyboard.press('Escape');
    await expect(dialog).toBeHidden();

    // ---------- Entregadores → disponibilidade do entregador ----------
    await navigate(page, 'Entregadores');
    await expect(page.getByText('Paulo Entregador').first()).toBeVisible();
    await check(page, 'Entregadores', 'entregadores');
    await page.getByRole('link', { name: 'Disponibilidade de E01' }).click();
    await expect(page).toHaveURL(/resourceId=/);
    await expect(page.getByText(/Manutenção fictícia/).first()).toBeVisible();
    await check(page, 'Disponibilidade', 'disponibilidade (semana)');
    await page.getByRole('tab', { name: 'Tabela' }).click();
    await expect(page.getByRole('table', { name: 'Janelas da semana' })).toBeVisible();
    await expectAccessible(page, 'disponibilidade (tabela)');
    await page.getByRole('button', { name: 'Nova janela' }).first().click();
    dialog = page.getByRole('dialog', { name: 'Nova janela' });
    await dialog.getByLabel(req('Filial'), { exact: true }).selectOption({ label: 'CTR · Centro' });
    await dialog.getByLabel(req('Tipo'), { exact: true }).selectOption('blocked');
    await dialog.getByRole('button', { name: 'Registrar janela' }).click();
    await expect(dialog.getByRole('alert').first()).toContainText('Informe o motivo do bloqueio.');
    await dialog.getByLabel(req('Motivo'), { exact: true }).fill('Bloqueio sobre rota publicada');
    await dialog.getByRole('button', { name: 'Registrar janela' }).click();
    await expect(dialog.getByText('Replaneje a rota afetada antes de confirmar o bloqueio.')).toBeVisible();
    await expectAccessible(page, 'bloqueio com rota publicada');
    await page.keyboard.press('Escape');

    // ---------- Veículos ----------
    await navigate(page, 'Veículos');
    await expect(page.getByText('ABC1D23').first()).toBeVisible();
    await check(page, 'Veículos', 'veículos');

    // ---------- Áreas: prévia de sobreposição e consulta de cobertura ----------
    await navigate(page, 'Áreas');
    await check(page, 'Áreas de cobertura', 'áreas');
    await page.getByRole('button', { name: 'Nova faixa' }).first().click();
    dialog = page.getByRole('dialog', { name: 'Nova faixa de CEP' });
    await dialog.getByLabel(req('Filial'), { exact: true }).selectOption({ label: 'CTR · Centro' });
    await dialog.getByLabel(req('CEP inicial'), { exact: true }).fill('01050000');
    await dialog.getByLabel(req('CEP final'), { exact: true }).fill('01149999');
    await expect(dialog.getByText('Empate')).toBeVisible();
    await dialog.getByLabel(req('CEP final'), { exact: true }).fill('01069999');
    await expect(dialog.getByText(/a menor faixa vence/).first()).toBeVisible();
    await expectAccessible(page, 'editor de área');
    await page.keyboard.press('Escape');
    await page.getByRole('button', { name: 'Consultar cobertura' }).click();
    dialog = page.getByRole('dialog', { name: 'Consultar cobertura' });
    await dialog.getByLabel(req('Cliente'), { exact: true }).selectOption({ label: 'LOJA-01 · Loja Fictícia Comércio S.A.' });
    await dialog.getByLabel(req('Filial'), { exact: true }).selectOption({ label: 'CTR · Centro' });
    await dialog.getByLabel(req('Serviço'), { exact: true }).selectOption({ label: 'EXP · Expresso' });
    await fillAddress(dialog, '20000000');
    await dialog.getByRole('button', { name: 'Consultar elegibilidade' }).click();
    await expect(dialog.getByText('Não elegível.')).toBeVisible();
    await expect(dialog.getByText('Exceção de cobertura disponível.')).toBeVisible();
    await expect(dialog.getByRole('listitem').filter({ hasText: 'Econômico' })).toBeVisible();
    const consult = api.calls.find((c) => c.path === '/admin/elegibilidade');
    expect(consult?.headers['idempotency-key']).toBeUndefined();
    await expectAccessible(page, 'consulta de cobertura');
    await page.keyboard.press('Escape');

    // ---------- Serviços: publicar nova versão ----------
    await navigate(page, 'Serviços');
    await check(page, 'Serviços', 'serviços');
    await page.getByRole('button', { name: /^Nova versão de EXP / }).click();
    dialog = page.getByRole('dialog', { name: 'Nova versão de EXP' });
    await expectAccessible(page, 'editor de serviço');
    await dialog.getByRole('tab', { name: 'Prazos' }).click();
    await dialog.getByLabel(req('Vigência a partir de'), { exact: true }).fill('2999-01-01T08:00');
    await dialog.getByRole('button', { name: 'Publicar versão' }).click();
    await expect(dialog).toBeHidden();
    const published = api.calls.find((c) => c.method === 'PUT' && c.path.startsWith('/admin/servicos/'));
    expect(published?.headers['if-none-match']).toBe('*');
    expect(published?.path).not.toContain('b0000000-0000-4000-8000-000000000001');
    await expect(page.getByText('Prevista').first()).toBeVisible();

    // ---------- Configurações e abas ----------
    await navigate(page, 'Configurações');
    await check(page, 'Configurações', 'configurações da operação');
    await expect(page.getByText('48 horas')).toBeVisible();
    await page.getByRole('tab', { name: 'Roteirização' }).click();
    await expect(page.getByText('1,30')).toBeVisible();
    const tabs = page.getByRole('navigation', { name: 'Configurações' });
    await tabs.getByRole('link', { name: 'Calendários' }).click();
    await check(page, 'Calendários', 'calendários');
    await page.getByRole('button', { name: 'Novo calendário' }).first().click();
    dialog = page.getByRole('dialog', { name: 'Novo calendário' });
    await expect(dialog.getByRole('heading', { name: 'Próximos 14 dias' })).toBeVisible();
    await expectAccessible(page, 'editor de calendário');
    await page.keyboard.press('Escape');
    await tabs.getByRole('link', { name: 'Motivos' }).click();
    await expect(page.getByText('Destinatário ausente')).toBeVisible();
    await check(page, 'Motivos', 'motivos');
    await tabs.getByRole('link', { name: 'Prazos de SLA' }).click();
    await expect(page.getByText('SLA-24H').first()).toBeVisible();
    await check(page, 'Prazos de SLA', 'prazos de SLA');
  });
});

test.describe('PK-03 · Portal do cliente', () => {
  test('agenda de destinatários e consulta de cobertura', async ({ page }) => {
    const state = await mockApi(page, 'admin');
    const api = await mockCadastros(page, state);
    await signIn(page);
    await page.getByRole('button', { name: 'Entrar em Loja Fictícia Comércio S.A.' }).click();
    await expect(page).toHaveURL(/\/cliente$/);

    await navigate(page, 'Destinatários');
    await expect(page.getByText('João Recebedor').first()).toBeVisible();
    await check(page, 'Destinatários', 'agenda de destinatários');
    await page.getByRole('button', { name: 'Novo destinatário' }).first().click();
    const dialog = page.getByRole('dialog', { name: 'Novo destinatário' });
    await dialog.getByLabel(req('Nome'), { exact: true }).fill('Ana Fictícia');
    await fillAddress(dialog, '01002000');
    await expectAccessible(page, 'editor da agenda');
    await dialog.getByRole('button', { name: 'Cadastrar destinatário' }).click();
    await expect(dialog).toBeHidden();
    const put = api.calls.find((c) => c.method === 'PUT' && c.path.startsWith('/cliente/destinatarios/'));
    expect(put?.headers['if-none-match']).toBe('*');
    expect(put?.body).toMatchObject({ name: 'Ana Fictícia', active: true });
    await expect(page.getByText('Ana Fictícia').first()).toBeVisible();

    await navigate(page, 'Cobertura');
    await check(page, 'Cobertura', 'cobertura');
    await expect(page.getByRole('table', { name: 'Serviços disponíveis' })).toBeVisible();
    const form = page.getByRole('form', { name: 'Consulta de elegibilidade' });
    await form.getByLabel(req('Serviço'), { exact: true }).selectOption({ label: 'Expresso' });
    await fillAddress(form, '01001000');
    await form.getByRole('button', { name: 'Consultar elegibilidade' }).click();
    await expect(form.getByText('Elegível.')).toBeVisible();
    await expectAccessible(page, 'resultado da cobertura');
    await expectNoHorizontalScroll(page);
  });
});
