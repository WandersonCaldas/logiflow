import { expect, test } from '@playwright/test';
import { expectAccessible, expectNoHorizontalScroll } from '../support/a11y';
import { mockApi } from '../support/mock-api';
import { isNarrow, navigate, signIn } from '../support/flows';

test.describe('Shell administrativo', () => {
  test('login, contexto e navegação pelas telas do PK-01', async ({ page }) => {
    const api = await mockApi(page, 'admin');
    await signIn(page);
    await expectAccessible(page, 'selecionar contexto');
    await page.getByRole('button', { name: 'Entrar em Transportes Exemplo Ltda.' }).click();
    await expect(page).toHaveURL(/\/admin$/);
    await expect(page.getByRole('heading', { level: 1, name: 'Olá, Ana' })).toBeVisible();
    await expectAccessible(page, 'painel administrativo');
    await expectNoHorizontalScroll(page);

    // O par CSRF pré-sessão acompanha o login e o contexto usa o token de pré-seleção.
    const login = api.calls.find((c) => c.path === '/auth/login');
    expect(login?.headers['x-csrf-token']).toMatch(/^[0-9a-f]{32}$/);

    await navigate(page, 'Filiais');
    await expect(page.getByRole('heading', { level: 1, name: 'Filiais' })).toBeVisible();
    await expect(page.getByRole('cell', { name: 'CTR' }).or(page.getByText('CTR', { exact: true })).first()).toBeVisible();
    await expectAccessible(page, 'filiais');
    await expectNoHorizontalScroll(page);

    await page.getByRole('button', { name: 'Nova filial' }).click();
    const dialog = page.getByRole('dialog', { name: 'Nova filial' });
    await expect(dialog).toBeVisible();
    await expectAccessible(page, 'formulário de filial');
    await dialog.getByRole('button', { name: 'Cadastrar filial' }).click();
    await expect(dialog.getByRole('alert')).toContainText('Informe o código.');
    await page.keyboard.press('Escape');
    await expect(dialog).toBeHidden();

    await navigate(page, 'Depósitos');
    await expect(page.getByRole('heading', { level: 1, name: 'Depósitos' })).toBeVisible();
    await expectAccessible(page, 'depósitos');

    await navigate(page, 'Empresa');
    await expect(page.locator('main').getByText('Transportes Exemplo Ltda.')).toBeVisible();
    await expectAccessible(page, 'minha empresa');

    await navigate(page, 'Usuários e Perfis');
    await expect(page.getByRole('heading', { level: 1, name: 'Usuários e perfis' })).toBeVisible();
    await page.getByRole('button', { name: 'Bruno Fictício' }).click();
    await expect(page.getByRole('dialog', { name: 'Bruno Fictício' })).toBeVisible();
    await expectAccessible(page, 'painel de vínculo');
    await page.keyboard.press('Escape');

    await page.getByRole('navigation', { name: 'Usuários e perfis' }).getByRole('link', { name: 'Perfis' }).click();
    await expect(page.getByRole('link', { name: 'Conferente noturno' })).toBeVisible();
    await expectAccessible(page, 'perfis');
    await page.getByRole('link', { name: 'Conferente noturno' }).click();
    await expect(page.getByRole('heading', { level: 1, name: 'Conferente noturno' })).toBeVisible();
    await expectAccessible(page, 'editor de perfil');

    await page.getByRole('banner').getByRole('link', { name: 'Notificações' }).click();
    await expect(page.getByRole('heading', { level: 1, name: 'Notificações' })).toBeVisible();
    await expectAccessible(page, 'notificações');

    await page.getByRole('banner').getByRole('link', { name: 'Processamentos' }).click();
    await expect(page.getByRole('heading', { level: 1, name: 'Processamentos' })).toBeVisible();
    await page.getByRole('button', { name: 'Importação', exact: true }).click();
    await expect(page.getByRole('dialog', { name: 'Importação' })).toBeVisible();
    await expectAccessible(page, 'detalhe do processamento');
    await page.keyboard.press('Escape');

    await page.getByRole('button', { name: /menu da conta/ }).click();
    await page.getByRole('link', { name: 'Minha conta' }).click();
    await expect(page.getByRole('heading', { level: 1, name: 'Minha conta' })).toBeVisible();
    await expectAccessible(page, 'minha conta');
    await expectNoHorizontalScroll(page);
  });

  test('teclado: link de salto, foco visível e saída da sessão', async ({ page }) => {
    await mockApi(page, 'admin');
    await signIn(page);
    await page.getByRole('button', { name: 'Entrar em Transportes Exemplo Ltda.' }).click();
    await expect(page).toHaveURL(/\/admin$/);
    await page.keyboard.press('Tab');
    const skip = page.getByRole('link', { name: 'Ir para o conteúdo' });
    await expect(skip).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(page.locator('#conteudo')).toBeFocused();

    if (!isNarrow(page)) {
      await page.getByRole('button', { name: 'Recolher menu lateral' }).click();
      await expect(page.getByRole('navigation', { name: 'Navegação principal' })).toBeHidden();
      await page.getByRole('button', { name: 'Mostrar menu lateral' }).click();
    }

    await page.getByRole('button', { name: /menu da conta/ }).click();
    await page.getByRole('button', { name: 'Sair' }).click();
    await expect(page).toHaveURL(/\/entrar$/);
    await page.goto('/admin');
    await expect(page).toHaveURL(/\/entrar$/);
  });
});
