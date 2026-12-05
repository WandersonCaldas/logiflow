import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router';
import { LoginPage } from '../pages/auth/LoginPage';
import { authStore } from '../auth/runtime';
import { queryClient } from '../lib/queryClient';

function setup() {
  authStore.clear();
  return render(
    <QueryClientProvider client={queryClient}>
      <MemoryRouter initialEntries={['/entrar']}>
        <Routes>
          <Route path="/entrar" element={<LoginPage />} />
          <Route path="/conta/contextos" element={<h1>Selecionar contexto</h1>} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

afterEach(() => {
  vi.unstubAllGlobals();
  authStore.clear();
});

describe('TL-02-01 · Entrar', () => {
  it('valida localmente e mostra resumo de erros com link para o campo', async () => {
    setup();
    await userEvent.click(screen.getByRole('button', { name: 'Entrar' }));
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Informe o e-mail.');
    expect(screen.getByRole('link', { name: /E-mail: Informe o e-mail\./ })).toHaveAttribute('href', '#login-email');
    expect(screen.getByLabelText(/E-mail/)).toHaveAttribute('aria-invalid', 'true');
  });

  it('pede o código TOTP quando a etapa é mfa-required e segue para a seleção de contexto', async () => {
    const fetch = vi
      .fn()
      .mockResolvedValueOnce(new Response(JSON.stringify({ stage: 'mfa-required' }), { status: 200 }))
      .mockResolvedValueOnce(new Response(JSON.stringify({ stage: 'context-required', accessToken: 'pre', tokenType: 'Bearer', expiresIn: 600 }), { status: 200 }));
    vi.stubGlobal('fetch', fetch);
    setup();
    await userEvent.type(screen.getByLabelText(/E-mail/), 'ana@exemplo.test');
    await userEvent.type(screen.getByLabelText(/Senha/), 'senha-ficticia-123');
    await userEvent.click(screen.getByRole('button', { name: 'Entrar' }));
    const code = await screen.findByLabelText(/Código de verificação/);
    await userEvent.type(code, '123456');
    await userEvent.click(screen.getByRole('button', { name: 'Confirmar código' }));
    expect(await screen.findByRole('heading', { name: 'Selecionar contexto' })).toBeInTheDocument();
    const body = JSON.parse(fetch.mock.calls[1]![1].body as string);
    expect(body).toEqual({ email: 'ana@exemplo.test', password: 'senha-ficticia-123', mfaCode: '123456' });
    expect(authStore.get()).toMatchObject({ status: 'context-required', accessToken: 'pre' });
  });

  it('mostra erro genérico do servidor sem revelar a existência da conta', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn().mockResolvedValue(
        new Response(JSON.stringify({ status: 401, code: 'SESSAO_INVALIDA', detail: 'E-mail, senha ou código inválidos.' }), { status: 401 }),
      ),
    );
    setup();
    await userEvent.type(screen.getByLabelText(/E-mail/), 'ana@exemplo.test');
    await userEvent.type(screen.getByLabelText(/Senha/), 'errada-errada-1');
    await userEvent.click(screen.getByRole('button', { name: 'Entrar' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('E-mail, senha ou código inválidos.');
  });
});
