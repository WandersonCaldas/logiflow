/// <reference types="vitest/config" />
import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';
import { siteBuildConfig } from './scripts/site-config.mjs';

// Dev: servido atrás do Nginx (infra/nginx/dev.conf), que encaminha /api para a API e / para o Vite.
// Build: `npm run build` gera o cliente, o bundle SSR do site e o HTML prerenderizado (scripts/prerender.mjs).
export default defineConfig({
  plugins: [react()],
  define: {
    __LF_SITE__: JSON.stringify(siteBuildConfig()),
  },
  server: {
    host: '0.0.0.0',
    port: 5173,
    strictPort: true,
    allowedHosts: true,
    hmr: { clientPort: Number(process.env.LOGIFLOW_PORT ?? 7100) },
  },
  build: {
    target: 'es2023',
    sourcemap: false,
  },
  test: {
    environment: 'jsdom',
    globals: false,
    setupFiles: ['./src/test/setup.ts'],
    css: false,
    restoreMocks: true,
  },
});
