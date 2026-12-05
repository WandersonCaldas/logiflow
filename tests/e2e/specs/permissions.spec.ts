import { expect, test } from '@playwright/test';
import { expectAccessible } from '../support/a11y';
import { mockApi } from '../support/mock-api';
import { isNarrow, signIn } from '../support/flows';

test.describe('Permissões na navegação', () => {
  test('menu filtrado, 403 em acesso direto e 404 dentro do portal', async ({ page }) => {
    await mockApi(page, 'restricted');
    await signIn(page);
    await page.getByRole('button', { name: /Entrar/ }).first().click();
    await expect(page).toHaveURL(/\/admin$/);

    if (isNarrow(page)) await page.getByRole('button', { name: 'Abrir menu' }).click();
    const nav = page.getByRole('navigation', { name: 'Navegação principal' }).last();
    await expect(nav.getByRole('link', { name: 'Filiais' })).toBeVisible();
    await expect(nav.getByRole('link', { name: 'Usuários e Perfis' })).toHaveCount(0);
    await expect(nav.getByRole('link', { name: 'Depósitos' })).toHaveCount(0);
    if (isNarrow(page)) await page.keyboard.press('Escape');

    await page.goto('/admin/acessos/usuarios');
    await expect(page.getByRole('heading', { name: 'Você não tem acesso a esta área.' })).toBeVisible();
    await expectAccessible(page, '403');

    await page.goto('/admin/nao-existe');
    await expect(page.getByRole('heading', { name: 'Não encontramos esta página.' })).toBeVisible();
  });
});
