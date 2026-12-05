import { defineConfig, devices } from '@playwright/test';

/**
 * Demo E2E dos três shells (público, administrativo, cliente) com axe e viewports 320/768/1280/1920 (NT-13, NT-15).
 * - Na pilha Compose (serviço `e2e`): BASE_URL=http://localhost:8080 (Nginx → Vite/API).
 * - Sem a pilha: STATIC_DIR aponta para o build do frontend e um servidor estático local serve o SPA.
 * As specs de demo simulam `/api/v1` com dados fictícios; `real-api.spec.ts` usa a API real quando configurada.
 */
const staticDir = process.env.STATIC_DIR;
const baseURL = process.env.BASE_URL ?? (staticDir ? 'http://127.0.0.1:4173' : 'http://localhost:8080');

const viewports = [
  { name: 'mobile-320', viewport: { width: 320, height: 720 }, isMobile: false, hasTouch: true },
  { name: 'tablet-768', viewport: { width: 768, height: 1024 }, isMobile: false, hasTouch: true },
  { name: 'desktop-1280', viewport: { width: 1280, height: 800 } },
  { name: 'desktop-1920', viewport: { width: 1920, height: 1080 } },
];

export default defineConfig({
  testDir: './specs',
  fullyParallel: true,
  forbidOnly: Boolean(process.env.CI),
  retries: process.env.CI ? 1 : 0,
  workers: process.env.CI ? 2 : undefined,
  reporter: [['list'], ['html', { open: 'never', outputFolder: 'playwright-report' }]],
  timeout: 45_000,
  expect: { timeout: 10_000 },
  use: {
    baseURL,
    locale: 'pt-BR',
    timezoneId: 'America/Sao_Paulo',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  projects: viewports.map((v) => ({
    name: v.name,
    use: { ...devices['Desktop Chrome'], ...v, deviceScaleFactor: 1 },
  })),
  webServer: staticDir
    ? { command: `node support/static-server.mjs ${staticDir} 4173`, url: 'http://127.0.0.1:4173', reuseExistingServer: true, timeout: 30_000 }
    : undefined,
});
