import AxeBuilder from '@axe-core/playwright';
import { expect, type Page } from '@playwright/test';

/** Verificação axe (WCAG 2.2 A/AA) da página atual; falha listando regra, impacto e alvos. */
export async function expectAccessible(page: Page, context: string): Promise<void> {
  const result = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa']).analyze();
  const summary = result.violations.map((v) => `${v.id} (${v.impact}): ${v.nodes.map((n) => n.target.join(' ')).join(' | ')}`);
  expect(summary, `Violações de acessibilidade em ${context}`).toEqual([]);
}

/** Sem rolagem horizontal da página inteira (reflow a 320 px). */
export async function expectNoHorizontalScroll(page: Page): Promise<void> {
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  expect(overflow).toBeLessThanOrEqual(1);
}
