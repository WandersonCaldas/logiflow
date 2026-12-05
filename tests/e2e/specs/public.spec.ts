import { expect, test } from '@playwright/test';
import { expectAccessible, expectNoHorizontalScroll } from '../support/a11y';
import { mockApi } from '../support/mock-api';

test.describe('Shell público', () => {
  test.beforeEach(async ({ page }) => {
    await mockApi(page);
  });

  test('página inicial com exemplo fictício e acesso ao login', async ({ page }) => {
    await page.goto('/');
    await expect(page.getByRole('heading', { level: 1, name: 'Controle a operação, da coleta à entrega' })).toBeVisible();
    await expect(page.getByRole('table', { name: /Romaneios do turno/ })).toBeAttached();
    await expectAccessible(page, 'página inicial');
    await expectNoHorizontalScroll(page);
    await page.getByRole('navigation', { name: 'Acesso aos portais' }).getByRole('link', { name: 'Entrar' }).click();
    await expect(page).toHaveURL(/\/entrar$/);
    await expect(page.getByRole('heading', { name: 'Entrar' })).toBeVisible();
    await expectAccessible(page, 'entrar');
    await expectNoHorizontalScroll(page);
  });

  test('recuperar acesso e aceitar convite são acessíveis', async ({ page }) => {
    await page.goto('/recuperar-acesso');
    await expect(page.getByRole('heading', { name: 'Recuperar acesso' })).toBeVisible();
    await expectAccessible(page, 'recuperar acesso');
    await page.getByRole('button', { name: 'Enviar instruções' }).click();
    await expect(page.getByRole('alert')).toContainText('Informe o e-mail da conta.');
    await page.goto('/convite');
    await expect(page.getByRole('heading', { name: 'Aceitar convite' })).toBeVisible();
    await expectAccessible(page, 'aceitar convite');
  });

  test('rota inexistente mostra 404 com saída', async ({ page }) => {
    await page.goto('/rota-inexistente');
    await expect(page.getByRole('heading', { name: 'Não encontramos esta página.' })).toBeVisible();
    await expectAccessible(page, '404');
    await page.getByRole('link', { name: 'Ir para o início' }).click();
    await expect(page).toHaveURL(/\/$/);
  });

  test('portal sem sessão leva ao login', async ({ page }) => {
    await page.goto('/admin/estrutura/filiais');
    await expect(page).toHaveURL(/\/entrar$/);
  });
});
