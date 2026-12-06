import { expect, test, type Page } from '@playwright/test';
import { expectAccessible, expectNoHorizontalScroll } from '../support/a11y';
import { mockApi } from '../support/mock-api';
import { mockCadastros } from '../support/mock-cadastros';
import { mockOperacao } from '../support/mock-operacao';
import { mockImportacoes } from '../support/mock-importacoes';
import { navigate, signIn } from '../support/flows';

const req = (label: string) => `${label} (obrigatório)`;
const csv = (body: string) => ({ name: 'pedidos.csv', mimeType: 'text/csv', buffer: Buffer.from(`﻿${body}`, 'utf8') });

async function check(page: Page, heading: string | RegExp, context: string) {
  await expect(page.getByRole('heading', { level: 1, name: heading })).toBeVisible();
  await expectAccessible(page, context);
  await expectNoHorizontalScroll(page);
}

async function setup(page: Page) {
  const state = await mockApi(page, 'admin');
  await mockCadastros(page, state);
  await mockOperacao(page, state);
  return mockImportacoes(page, state);
}

test.describe('PK-06 · Importações (administração)', () => {
  test('modelo, envio com cliente e filial, prévia com erros por linha e aplicação somente das válidas', async ({ page }) => {
    const api = await setup(page);
    await signIn(page);
    await page.getByRole('button', { name: 'Entrar em Transportes Exemplo Ltda.' }).click();
    await expect(page).toHaveURL(/\/admin$/);

    // ---------- TL-08-01 ----------
    await navigate(page, 'Importações');
    await check(page, 'Importações', 'lista de importações');
    const table = page.getByRole('table', { name: 'Importações' });
    await expect(table.getByText('pedidos-novembro.xlsx')).toBeVisible();
    await expect(table.getByText('Carlos Cliente (portal do cliente)')).toBeVisible();

    const download = page.waitForEvent('download');
    await page.getByRole('button', { name: /Modelo XLSX/ }).click();
    expect((await download).suggestedFilename()).toBe('modelo-encomendas-v1.xlsx');

    // Sem cliente e filial, o envio é bloqueado na tela.
    const input = page.locator('input[type="file"]');
    await input.setInputFiles(csv('referencia;servico\r\nPED-501;EXPRESSO\r\n'));
    await page.getByRole('button', { name: 'Enviar e validar' }).click();
    await expect(page.getByText('Selecione o cliente e a filial antes de enviar.')).toBeVisible();
    expect(api.calls.some((c) => c.method === 'POST')).toBe(false);

    await page.getByLabel(req('Cliente')).selectOption({ label: 'LOJA-01 · Loja Fictícia Comércio S.A.' });
    await expect(page.getByLabel(req('Filial'))).not.toHaveValue('');
    // Cabeçalho fora do modelo: erro com a coluna apontada.
    await input.setInputFiles(csv('referencia;coluna_errada\r\nPED-501;x\r\n'));
    await page.getByRole('button', { name: 'Enviar e validar' }).click();
    await expect(page.getByRole('alert').filter({ hasText: 'Coluna obrigatória ausente.' })).toBeVisible();
    await expectAccessible(page, 'erro de modelo');

    await input.setInputFiles(csv('referencia;servico\r\nPED-501;EXPRESSO\r\n'));
    await page.getByRole('button', { name: 'Enviar e validar' }).click();

    // ---------- TL-08-02 ----------
    await check(page, 'Importação de encomendas', 'validação da importação');
    const start = api.calls.find((c) => c.method === 'POST' && c.path === '/admin/importacoes');
    expect(start?.headers['idempotency-key']).toBeTruthy();
    expect(start?.body).toContain('name="clientId"');
    expect(start?.body).toContain('name="kind"');
    const rows = page.getByRole('table', { name: 'Linhas do arquivo' });
    await expect(rows.getByText('Informe o CEP com 8 dígitos', { exact: false })).toBeVisible();
    await expect(rows.getByText('123', { exact: true })).toBeVisible();
    await expect(page.getByText('Há linhas com erro.')).toBeVisible();
    await expectAccessible(page, 'prévia com erros');

    const errors = page.waitForEvent('download');
    await page.getByRole('button', { name: /Baixar erros/ }).click();
    expect((await errors).suggestedFilename()).toMatch(/^erros-.*\.csv$/);

    await page.getByLabel('Resultado').selectOption('invalid');
    await expect(rows.getByText('PED-501')).toHaveCount(0);
    await page.getByLabel('Resultado').selectOption('');

    await page.getByRole('button', { name: 'Aplicar somente válidas (2)' }).click();
    const dialog = page.getByRole('dialog', { name: 'Aplicar somente válidas' });
    await expectAccessible(page, 'confirmação da aplicação');
    await dialog.getByRole('button', { name: 'Aplicar' }).click();
    await expect(dialog).toBeHidden();
    const confirm = api.calls.find((c) => c.path.endsWith('/confirmar'));
    expect(confirm?.headers['if-match']).toMatch(/^"v\d+"$/);
    expect(JSON.parse(confirm?.body ?? '{}')).toEqual({ mode: 'only-valid' });
    await expect(page.getByText('Lote aplicado.', { exact: false })).toBeVisible({ timeout: 15_000 });
    await expect(rows.getByRole('link', { name: /^Encomenda / }).first()).toBeVisible();
    await expect(rows.getByText('Ignorada')).toBeVisible();
  });
});

test.describe('PK-06 · Importações (portal do cliente)', () => {
  test('assistente com guia, filtros do histórico e resultado com IDs operacionais', async ({ page }) => {
    const api = await setup(page);
    await signIn(page);
    await page.getByRole('button', { name: 'Entrar em Loja Fictícia Comércio S.A.' }).click();
    await expect(page).toHaveURL(/\/cliente$/);

    // ---------- TL-08-03 ----------
    await navigate(page, 'Importar');
    await check(page, 'Importar planilha', 'importar planilha');
    await expect(page.getByRole('heading', { name: 'Como preencher' })).toBeVisible();
    await expect(page.getByRole('table', { name: 'Histórico de importações' }).getByText('pedidos-novembro.xlsx')).toBeVisible();
    const toggle = page.getByRole('button', { name: /^Filtros/ });
    if (await toggle.isVisible()) await toggle.click();
    await page.getByLabel('Situação').selectOption('failed');
    await expect(page.getByText('Nenhum registro com esses filtros.')).toBeVisible();
    await page.getByRole('button', { name: 'Limpar filtros' }).first().click();
    await expect(page.getByRole('table', { name: 'Histórico de importações' })).toBeVisible();

    await page.getByLabel(req('O que você vai importar?')).selectOption('pickups');
    const download = page.waitForEvent('download');
    await page.getByRole('button', { name: /Modelo CSV/ }).click();
    expect((await download).suggestedFilename()).toBe('modelo-coletas-v1.csv');

    const input = page.locator('input[type="file"]');
    await input.setInputFiles({ name: 'coletas.pdf', mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.4') });
    await expect(page.getByText(/Envie um arquivo CSV ou XLSX/)).toBeVisible();
    await input.setInputFiles(csv('referencia;servico\r\nCOL-501;EXPRESSO\r\n'));
    await page.getByRole('button', { name: 'Enviar e validar' }).click();

    // ---------- TL-08-04 ----------
    await check(page, 'Planilha de coletas', 'prévia da planilha');
    const start = api.calls.find((c) => c.method === 'POST' && c.path === '/cliente/importacoes');
    expect(start?.body).not.toContain('name="clientId"');
    expect(start?.body).not.toContain('name="branchId"');
    await expect(page.getByRole('table', { name: 'Linhas do arquivo' }).getByText('COL-502')).toBeVisible();
    // Tudo válido só aparece sem erros; aplica as válidas.
    await expect(page.getByRole('button', { name: 'Aplicar tudo' })).toHaveCount(0);
    await page.getByRole('button', { name: 'Aplicar somente válidas (1)' }).click();
    await page.getByRole('dialog', { name: 'Aplicar somente válidas' }).getByRole('button', { name: 'Aplicar' }).click();
    await expect(page.getByText('Lote aplicado.', { exact: false })).toBeVisible({ timeout: 15_000 });
    const link = page.getByRole('table', { name: 'Linhas do arquivo' }).getByRole('link', { name: /^Coleta / });
    await expect(link).toHaveAttribute('href', /^\/cliente\/coletas\//);
    await expectAccessible(page, 'resultado da planilha');
    await expectNoHorizontalScroll(page);
  });
});
