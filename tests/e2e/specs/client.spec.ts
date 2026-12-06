import { expect, test } from '@playwright/test';
import { expectAccessible, expectNoHorizontalScroll } from '../support/a11y';
import { mockApi } from '../support/mock-api';
import { navigate, signIn } from '../support/flows';

test.describe('Shell do cliente', () => {
  test('contexto do cliente, equipe, notificações e processamentos', async ({ page }) => {
    await mockApi(page, 'admin');
    await signIn(page);
    await page.getByRole('button', { name: 'Entrar em Loja Fictícia Comércio S.A.' }).click();
    await expect(page).toHaveURL(/\/cliente$/);
    // A seleção de contexto ainda pode estar desmontando quando a URL muda.
    await expect(page.getByRole('button', { name: /^Entrar em / })).toHaveCount(0);
    await expect(page.locator('main').getByText(/Loja Fictícia Comércio S.A./)).toBeVisible();
    await expectAccessible(page, 'painel do cliente');
    await expectNoHorizontalScroll(page);

    await navigate(page, 'Equipe');
    await expect(page.getByRole('heading', { level: 1, name: 'Equipe' })).toBeVisible();
    await expect(page.getByText('diego@loja.exemplo.test')).toBeVisible();
    await expectAccessible(page, 'equipe do cliente');
    await page.getByRole('button', { name: 'Convidar pessoa' }).first().click();
    await expect(page.getByRole('dialog', { name: 'Convidar pessoa da equipe' })).toBeVisible();
    await expectAccessible(page, 'convite da equipe');
    await page.keyboard.press('Escape');

    await page.getByRole('banner').getByRole('link', { name: 'Notificações' }).click();
    await expect(page.getByRole('heading', { level: 1, name: 'Notificações' })).toBeVisible();
    await page.getByRole('button', { name: 'Preferências' }).click();
    await expect(page.getByText('Envio de e-mail não está configurado')).toBeVisible();
    await expectAccessible(page, 'notificações do cliente');

    await page.getByRole('banner').getByRole('link', { name: 'Processamentos' }).click();
    await expect(page.getByRole('heading', { level: 1, name: 'Meus processamentos' })).toBeVisible();
    await expectAccessible(page, 'processamentos do cliente');
  });

  test('portal administrativo fica restrito no contexto do cliente', async ({ page }) => {
    await mockApi(page, 'admin');
    await signIn(page);
    await page.getByRole('button', { name: 'Entrar em Loja Fictícia Comércio S.A.' }).click();
    await expect(page).toHaveURL(/\/cliente$/);
    await page.getByRole('button', { name: /menu da conta/ }).click();
    await page.getByRole('link', { name: 'Trocar contexto' }).click();
    await expect(page.getByRole('heading', { name: 'Selecionar contexto' })).toBeVisible();
    await page.getByRole('button', { name: 'Entrar em Transportes Exemplo Ltda.' }).click();
    await expect(page).toHaveURL(/\/admin$/);
  });
});
