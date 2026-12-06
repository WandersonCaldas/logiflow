import { expect, test, type Page } from '@playwright/test';
import { expectAccessible, expectNoHorizontalScroll } from '../support/a11y';
import { mockApi } from '../support/mock-api';
import { mockCadastros } from '../support/mock-cadastros';
import { CLOCK, mockIndicadores } from '../support/mock-indicadores';
import { navigate, signIn } from '../support/flows';

// PK-11 · M20 · painel operacional (TL-20-03), prazos (TL-20-01), relatórios (TL-20-05/06) e painel do cliente (TL-20-04).

async function check(page: Page, heading: string | RegExp, context: string) {
  await expect(page.getByRole('heading', { level: 1, name: heading })).toBeVisible();
  await settle(page);
  await expectAccessible(page, context);
  await expectNoHorizontalScroll(page);
}

async function settle(page: Page) {
  const toasts = page.getByRole('button', { name: 'Dispensar aviso' });
  while ((await toasts.count()) > 0) await toasts.first().click();
  await page.evaluate(() => window.scrollTo(0, 0));
}

async function enter(page: Page, context: 'admin' | 'client') {
  const state = await mockApi(page, 'admin');
  await mockCadastros(page, state);
  const api = await mockIndicadores(page, state);
  await signIn(page);
  const name = context === 'admin' ? 'Entrar em Transportes Exemplo Ltda.' : 'Entrar em Loja Fictícia Comércio S.A.';
  await page.getByRole('button', { name }).click();
  await expect(page).toHaveURL(context === 'admin' ? /\/admin$/ : /\/cliente$/);
  return api;
}

test.describe('PK-11 · Indicadores, prazos e relatórios', () => {
  test('painel → prazo atrasado → pausa e retomada → relatório com exportação', async ({ page }) => {
    const api = await enter(page, 'admin');

    // ---------- TL-20-03: painel com denominador zero e pendências ----------
    await check(page, 'Olá, Ana', 'painel operacional');
    await expect(page.getByText('Sem entregas no período')).toBeVisible();
    await expect(page.getByText('Tentativa sem sucesso: destinatário ausente.')).toBeVisible();
    await page.getByRole('link', { name: 'Prazos atrasados', exact: true }).click();

    // ---------- TL-20-01: prazos com pausa e retomada ----------
    await check(page, 'Prazos (SLA)', 'lista de prazos');
    await expect(page).toHaveURL(/status=overdue/);
    await expect(page.getByText('Atrasado há 35 min')).toBeVisible();
    await page.getByRole('button', { name: 'Pausar prazo LF9K2M9QW4XA' }).click();
    const pause = page.getByRole('dialog', { name: 'Pausar prazo' });
    await pause.getByRole('button', { name: 'Pausar' }).click();
    await expect(pause.getByText('Escolha o motivo da pausa.').first()).toBeVisible();
    await expectAccessible(page, 'pausa com erro');
    await pause.getByLabel(/Motivo/).selectOption('AGUARDA-CLIENTE');
    await pause.getByLabel(/Justificativa/).fill('Cliente pediu reagendamento');
    await pause.getByRole('button', { name: 'Pausar' }).click();
    await expect(pause).toBeHidden();
    const paused = api.calls.find((c) => c.path === `/admin/sla/${CLOCK}/pausar`);
    expect(paused?.headers['if-match']).toBe('"v3"');
    expect(paused?.headers['idempotency-key']).toMatch(/^[0-9a-f-]{36}$/);
    expect(paused?.body).toEqual({ reasonCode: 'AGUARDA-CLIENTE', reason: 'Cliente pediu reagendamento' });
    await expect(page.getByText('Prazo pausado.')).toBeVisible();

    await page.getByRole('button', { name: 'Retomar prazo LF9K2M9QW4XA' }).click();
    const resume = page.getByRole('dialog', { name: 'Retomar prazo' });
    await expect(resume.getByText(/elegíveis até agora/)).toBeVisible();
    await expectAccessible(page, 'diálogo de retomada');
    await resume.getByLabel(/Justificativa/).fill('Cliente respondeu');
    await resume.getByRole('button', { name: 'Retomar' }).click();
    await expect(resume).toBeHidden();
    await expect(page.getByText(/Prazo retomado\. Novo prazo efetivo/)).toBeVisible();

    // ---------- TL-20-05: relatórios e exportação ----------
    await navigate(page, 'Relatórios');
    await check(page, 'Relatórios', 'relatório de coletas');
    await expect(page.getByRole('cell', { name: 'COL-9001' })).toBeVisible();
    await page.getByRole('button', { name: 'SLA', exact: true }).click();
    await expect(page.getByRole('cell', { name: 'PED-9001' })).toBeVisible();
    await page.getByLabel('Formato').selectOption('xlsx');
    await page.getByRole('button', { name: 'Exportar' }).click();
    await expect(page.getByRole('link', { name: 'Ver processamento' })).toHaveAttribute('href', /\/admin\/processamentos\?detalhe=/);
    const exp = api.calls.find((c) => c.path === '/admin/relatorios/sla/exportacoes');
    expect(exp?.body).toMatchObject({ format: 'xlsx' });
    await settle(page);
    await expectAccessible(page, 'relatório de SLA exportado');
  });

  test('cliente: painel próprio e relatórios com histórico de exportações', async ({ page }) => {
    const api = await enter(page, 'client');
    await check(page, 'Olá, Ana', 'painel do cliente');
    await expect(page.getByText('80%')).toBeVisible();
    await expect(page.getByRole('link', { name: 'Ocorrências aguardando sua ação' })).toBeVisible();

    await navigate(page, 'Relatórios');
    await check(page, 'Relatórios', 'relatórios do cliente');
    await expect(page.getByRole('cell', { name: 'COL-9001' })).toBeVisible();
    await expect(page.getByRole('columnheader', { name: /Filial/ })).toHaveCount(0);
    await expect(page.getByRole('button', { name: 'Custódia' })).toHaveCount(0);
    await page.getByRole('button', { name: 'Exportar' }).click();
    await expect(page.getByRole('link', { name: 'Ver processamento' })).toHaveAttribute('href', /\/cliente\/processamentos\?detalhe=/);
    await expect(page.getByRole('button', { name: /Baixar/ })).toBeVisible();
    const list = api.calls.find((c) => c.path === '/cliente/relatorios/pickups');
    expect(list).toBeDefined();
    await settle(page);
    await expectAccessible(page, 'histórico de exportações');
  });
});
