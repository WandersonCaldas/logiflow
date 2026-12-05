import { expect, test } from '@playwright/test';

/**
 * Fumaça contra a API real (pilha Compose com dados fictícios). Ativada com E2E_EMAIL e E2E_PASSWORD de uma conta
 * de demonstração; sem elas, é ignorada para não depender de seed.
 */
const email = process.env.E2E_EMAIL;
const password = process.env.E2E_PASSWORD;

test.describe('API real', () => {
  test.skip(!email || !password, 'Defina E2E_EMAIL e E2E_PASSWORD para a fumaça contra a API real.');

  test('login real chega à seleção de contexto ou ao portal', async ({ page }) => {
    await page.goto('/entrar');
    await page.getByLabel('E-mail').fill(email ?? '');
    await page.getByLabel('Senha', { exact: false }).fill(password ?? '');
    await page.getByRole('button', { name: 'Entrar', exact: true }).click();
    await expect(page).toHaveURL(/\/(conta\/contextos|conta\/mfa|admin|cliente)/);
    const cookies = await page.context().cookies();
    expect(cookies.find((c) => c.name === 'lf_refresh')?.httpOnly).toBe(true);
    expect(cookies.find((c) => c.name === 'lf_csrf')?.httpOnly).toBe(false);
  });
});
