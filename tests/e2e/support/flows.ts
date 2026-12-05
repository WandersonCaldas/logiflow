import { expect, type Page } from '@playwright/test';
import { credentials } from './mock-api';

export const isNarrow = (page: Page) => (page.viewportSize()?.width ?? 1280) < 1280;

export async function signIn(page: Page): Promise<void> {
  await page.goto('/entrar');
  await page.getByLabel('E-mail').fill(credentials.email);
  await page.getByLabel('Senha', { exact: false }).fill(credentials.password);
  await page.getByRole('button', { name: 'Entrar', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Selecionar contexto' })).toBeVisible();
}

/** Abre um item da navegação principal (menu modal abaixo de 1280 px). */
export async function navigate(page: Page, label: string): Promise<void> {
  if (isNarrow(page)) {
    await page.getByRole('button', { name: 'Abrir menu' }).click();
    const dialog = page.getByRole('dialog', { name: 'Menu' });
    // O menu modal também traz o contexto atual (ex.: "Todas as filiais"): restringe à navegação principal.
    await dialog.getByRole('navigation', { name: 'Navegação principal' }).getByRole('link', { name: label }).click();
  } else {
    await page.getByRole('navigation', { name: 'Navegação principal' }).getByRole('link', { name: label }).click();
  }
}
