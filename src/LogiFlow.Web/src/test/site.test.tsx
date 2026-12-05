import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, it } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes } from 'react-router';
import { render as prerender } from '../site/entry-server';
import { pages, privatePrefixes } from '../site/seo';
import { site, sourceRefLabel } from '../site/config';
import { DemoPage, demoViews } from '../site/pages/DemoPage';
import { thirdParty } from '../site/pages/LicensePage';
import { returnCase, tracking } from '../site/demo-data';
import pkg from '../../package.json';

const indexable = Object.values(pages).filter((p) => p.index);

describe('M01 · metadados (RNF-14)', () => {
  it('cada página tem caminho, título e descrição próprios', () => {
    const all = Object.values(pages);
    expect(new Set(all.map((p) => p.path)).size).toBe(all.length);
    expect(new Set(all.map((p) => p.title)).size).toBe(all.length);
    for (const p of all) {
      expect(p.title).toMatch(/LogiFlow/);
      expect(p.description.length).toBeGreaterThanOrEqual(40);
      expect(p.description.length).toBeLessThanOrEqual(170);
    }
  });

  it('nenhuma rota indexável cai em área privada ou de sessão', () => {
    expect(indexable.map((p) => p.path)).toEqual(['/', '/demonstracao', '/documentacao', '/perguntas', '/licenca', '/privacidade']);
    for (const p of indexable) for (const priv of privatePrefixes) expect(p.path.startsWith(priv)).toBe(false);
    for (const priv of ['/admin', '/cliente', '/conta', '/entrar']) expect(privatePrefixes).toContain(priv);
  });
});

describe('M01 · prerender (TE-01-02)', () => {
  it.each(indexable.map((p) => p.path))('HTML de %s tem conteúdo principal, navegação e rodapé com versão', async (path) => {
    const html = await prerender(path);
    expect(html).toContain('<main id="conteudo"');
    expect(html).toMatch(/<h1[^>]*>/);
    expect(html).toContain('aria-label="Site"');
    expect(html).toContain('href="/entrar"');
    expect(html).toContain(`Versão publicada <strong class="lf-mono">${site.version}</strong>`);
    expect(html).toContain(`href="${site.sourceTreeUrl}"`);
    expect(html).toContain('href="/privacidade"');
    expect(html).toContain('href="/licenca"');
    expect(html).toContain('href="/documentacao"');
  });

  it('landing prerenderizada traz título, fluxo de cinco passos e quatro segmentos', async () => {
    const html = await prerender('/');
    expect(html).toContain('Controle a operação, <em>da coleta à entrega</em>');
    expect(html.match(/class="lf-s-flow-step"/g)).toHaveLength(5);
    expect(html.match(/class="lf-s-segment-art"/g)).toHaveLength(4);
    expect(html).toContain('AGPL-3.0');
    expect(html).toContain('Dados fictícios');
  });

  it('endereço público inexistente renderiza o 404 do site', async () => {
    const html = await prerender('/nao-existe');
    expect(html).toContain('Não encontramos esta página.');
  });
});

describe('M01 · demonstração (TE-01-01, RN-01-01)', () => {
  function renderDemo() {
    return render(
      <MemoryRouter initialEntries={['/demonstracao']}>
        <Routes>
          <Route path="/demonstracao" element={<DemoPage />} />
        </Routes>
      </MemoryRouter>,
    );
  }

  it('alterna as quatro telas com setas, Home e End e mostra só o painel ativo', async () => {
    const user = userEvent.setup();
    renderDemo();
    const tabs = screen.getAllByRole('tab');
    expect(tabs.map((t) => t.textContent)).toEqual(demoViews.map((v) => `${v.portal}${v.label}`));
    expect(tabs[0]).toHaveAttribute('aria-selected', 'true');
    tabs[0]!.focus();
    await user.keyboard('{ArrowRight}');
    expect(screen.getByRole('tab', { name: /Expedição/ })).toHaveAttribute('aria-selected', 'true');
    expect(screen.getByRole('tab', { name: /Expedição/ })).toHaveFocus();
    expect(within(screen.getByRole('tabpanel')).getByText('O que acontece nesta tela')).toBeInTheDocument();
    await user.keyboard('{End}');
    expect(screen.getByRole('tab', { name: /Devolução/ })).toHaveAttribute('aria-selected', 'true');
    await user.keyboard('{ArrowRight}');
    expect(screen.getByRole('tab', { name: /Painel/ })).toHaveAttribute('aria-selected', 'true');
    await user.keyboard('{ArrowLeft}');
    expect(screen.getByRole('tab', { name: /Devolução/ })).toHaveAttribute('aria-selected', 'true');
    expect(screen.getAllByRole('tabpanel')).toHaveLength(1);
  });

  it('identifica os dados como fictícios', () => {
    renderDemo();
    expect(screen.getByText(/Empresas, encomendas, pessoas e endereços são fictícios/)).toBeInTheDocument();
    expect(screen.getAllByText('Dados fictícios').length).toBeGreaterThan(0);
    expect(tracking.client).toMatch(/Fictícia/);
    expect(tracking.recipient).toMatch(/fictício/);
    expect(JSON.stringify({ tracking, returnCase })).not.toMatch(/@(?!exemplo\.test)/);
  });
});

describe('M01 · licença (RNF-18)', () => {
  const nm = resolve(process.cwd(), 'node_modules');

  it('avisos de terceiros cobrem todas as dependências de runtime com a licença declarada no pacote', () => {
    const covered = new Set(thirdParty.map((t) => t.pkg as string));
    covered.add('react-dom'); // "React e React DOM"
    expect([...covered].sort()).toEqual(Object.keys(pkg.dependencies).sort());
    for (const t of thirdParty) {
      const meta = JSON.parse(readFileSync(resolve(nm, t.pkg, 'package.json'), 'utf8')) as { license: string };
      expect(meta.license, t.pkg).toBe(t.license);
    }
  });

  it('LICENSE da raiz é o texto oficial da AGPL-3.0', () => {
    const text = readFileSync(resolve(process.cwd(), '../../LICENSE'), 'utf8');
    expect(text).toContain('GNU AFFERO GENERAL PUBLIC LICENSE');
    expect(text).toContain('Version 3, 19 November 2007');
    expect(text).toContain('END OF TERMS AND CONDITIONS');
    expect(pkg.license).toBe('AGPL-3.0-only');
  });

  it('referência do código correspondente é identificável', () => {
    expect(site.sourceTreeUrl).toMatch(/^https:\/\/.+\/tree\/.+/);
    expect(sourceRefLabel({ ...site, sourceRef: '0123456789abcdef0123456789abcdef01234567' })).toBe('0123456');
    expect(sourceRefLabel({ ...site, sourceRef: 'v1.2.0' })).toBe('v1.2.0');
    expect(sourceRefLabel({ ...site, sourceRef: '' })).toBe('main');
  });
});
