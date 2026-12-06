import { expect, test } from '@playwright/test';
import { expectAccessible, expectNoHorizontalScroll } from '../support/a11y';
import { mockApi } from '../support/mock-api';
import { navigate, signIn } from '../support/flows';

// PK-12 · M24 · trilha de auditoria (TL-24-01), solicitações de titulares (TL-24-02) e tratativa (TL-24-03).

async function enterAdmin(page: import('@playwright/test').Page) {
  const api = await mockApi(page, 'admin');
  await signIn(page);
  await page.getByRole('button', { name: 'Entrar em Transportes Exemplo Ltda.' }).click();
  await expect(page).toHaveURL(/\/admin$/);
  return api;
}

test.describe('Auditoria e privacidade', () => {
  test('trilha: lista mascarada, detalhe com diff e exportação', async ({ page }) => {
    const api = await enterAdmin(page);
    await navigate(page, 'Auditoria');
    await expect(page.getByRole('heading', { level: 1, name: 'Trilha de auditoria' })).toBeVisible();
    await expect(page.getByText('Serviço: retencao')).toBeVisible();
    await expectAccessible(page, 'trilha de auditoria');
    await expectNoHorizontalScroll(page);

    await page.getByRole('button', { name: /acesso\.membro\.reduzir/ }).click();
    const drawer = page.getByRole('dialog', { name: 'acesso.membro.reduzir' });
    await expect(drawer.getByText('corr-ficticia-0001')).toBeVisible();
    await expect(drawer.getByText('b***@exemplo.test').first()).toBeVisible();
    await expectAccessible(page, 'detalhe da trilha');
    await page.keyboard.press('Escape');
    await expect(drawer).toBeHidden();

    await page.getByRole('button', { name: 'Exportar' }).click();
    await expect(page.getByText('Exportação solicitada.')).toBeVisible();
    const exp = api.calls.find((c) => c.path === '/admin/auditoria/exportacoes');
    expect(exp?.headers['idempotency-key']).toMatch(/^[0-9a-f-]{36}$/);
    await expect(page.getByRole('link', { name: 'Processamentos' }).last()).toHaveAttribute('href', /\/admin\/processamentos\?detalhe=/);
  });

  test('privacidade: registro validado, inventário e tratativa com If-Match e dupla decisão', async ({ page }) => {
    const api = await enterAdmin(page);
    await navigate(page, 'Privacidade');
    await expect(page.getByRole('heading', { level: 1, name: 'Solicitações de titulares' })).toBeVisible();
    await expect(page.getByRole('heading', { name: 'Inventário e retenção' })).toBeVisible();
    await expect(page.getByText('Conta e vínculos de acesso')).toBeVisible();
    await expectAccessible(page, 'solicitações de titulares');
    await expectNoHorizontalScroll(page);

    await page.getByRole('button', { name: 'Registrar solicitação' }).first().click();
    const form = page.getByRole('dialog', { name: 'Registrar solicitação de titular' });
    await form.getByRole('button', { name: 'Registrar' }).click();
    await expect(form.getByRole('alert')).toContainText('Escolha o tipo.');
    await expectAccessible(page, 'registro de solicitação');
    await form.getByLabel('Tipo').selectOption('access');
    await form.getByLabel('Prazo').fill('2099-12-31');
    await form.getByLabel('Referência do titular').fill('titular@exemplo.test');
    await form.getByLabel('Canal').fill('E-mail do encarregado');
    await form.getByLabel('Motivo').fill('Pedido de acesso fictício');
    await form.getByRole('button', { name: 'Registrar' }).click();
    await expect(form).toBeHidden();
    const created = api.calls.find((c) => c.method === 'POST' && c.path === '/admin/privacidade/solicitacoes');
    expect(created?.headers['idempotency-key']).toBeTruthy();

    await page.getByRole('link', { name: 'PRV-20261130-A1B2C3' }).click();
    await expect(page.getByRole('heading', { level: 1, name: 'Solicitação PRV-20261130-A1B2C3' })).toBeVisible();
    await expect(page.getByText('t***@exemplo.test')).toBeVisible();
    await expect(page.getByRole('button', { name: 'Aprovar' })).toHaveCount(0);
    await expectAccessible(page, 'tratativa de privacidade');
    await expectNoHorizontalScroll(page);

    await page.getByRole('button', { name: 'Registrar verificação' }).click();
    const verify = page.getByRole('dialog', { name: 'Registrar verificação de identidade' });
    await verify.getByRole('button', { name: 'Registrar verificação' }).click();
    await expect(verify.getByRole('alert')).toContainText('Informe a referência da verificação.');
    await verify.getByLabel('Referência da verificação').fill('ATD-0001');
    await verify.getByLabel('Motivo').fill('Identidade conferida no atendimento');
    await verify.getByRole('button', { name: 'Registrar verificação' }).click();
    await expect(verify).toBeHidden();
    await expect(page.getByText('Identidade verificada')).toBeVisible();
    const act = api.calls.find((c) => c.path.endsWith('/acoes'));
    expect(act?.headers['if-match']).toBe('"v1"');

    await page.getByRole('button', { name: 'Propor decisão' }).click();
    const propose = page.getByRole('dialog', { name: 'Propor decisão' });
    await expect(propose.getByText('Dupla validação.')).toBeVisible();
    await expectAccessible(page, 'proposta com dupla validação');
    await propose.getByLabel('Decisão proposta').fill('Anonimizar contato do titular');
    await propose.getByLabel('Motivo').fill('Sem impedimento legal');
    await propose.getByRole('button', { name: 'Propor decisão' }).click();
    await expect(propose).toBeHidden();
    await expect(page.getByRole('button', { name: 'Aprovar' })).toBeVisible();

    await page.getByRole('button', { name: 'Aplicar retenção' }).click();
    const hold = page.getByRole('dialog', { name: 'Aplicar retenção legal' });
    await hold.getByLabel('Motivo').fill('Processo judicial fictício');
    await hold.getByRole('button', { name: 'Aplicar retenção' }).click();
    await expect(hold).toBeHidden();
    await expect(page.getByText('Retenção legal', { exact: true }).first()).toBeVisible();
    await expect(page.getByRole('button', { name: 'Liberar retenção' })).toBeVisible();
  });

  // PK-12 (fechamento) · retenção legal da empresa toda, de cliente ou por categoria.
  test('retenções legais: lista, aplicação por categoria e liberação com If-Match', async ({ page }) => {
    const api = await enterAdmin(page);
    await navigate(page, 'Privacidade');
    const panel = page.getByRole('region', { name: 'Retenções legais ativas' }).first();
    await expect(panel.getByText('Perícia fictícia em andamento')).toBeVisible();
    await expect(panel.getByText('Empresa toda')).toBeVisible();
    await expectAccessible(page, 'retenções legais');
    await expectNoHorizontalScroll(page);

    await page.getByRole('button', { name: 'Aplicar retenção legal' }).click();
    const dialog = page.getByRole('dialog', { name: 'Aplicar retenção legal' });
    await dialog.getByRole('button', { name: 'Aplicar retenção' }).click();
    await expect(dialog.getByRole('alert')).toContainText('Informe o motivo.');
    await expectAccessible(page, 'aplicar retenção legal');
    await dialog.getByLabel('Categoria de retenção (opcional)').selectOption('arquivos.resultado-job');
    await dialog.getByLabel('Motivo').fill('Auditoria fiscal fictícia');
    await dialog.getByRole('button', { name: 'Aplicar retenção' }).click();
    await expect(dialog).toBeHidden();
    const created = api.calls.find((c) => c.method === 'POST' && c.path === '/admin/privacidade/retencoes-legais');
    expect(created?.headers['idempotency-key']).toBeTruthy();
    await expect(panel.getByText('Auditoria fiscal fictícia')).toBeVisible();

    await panel.getByRole('button', { name: 'Liberar' }).first().click();
    const release = page.getByRole('dialog', { name: 'Liberar retenção legal' });
    await release.getByLabel('Motivo').fill('Perícia concluída');
    await release.getByRole('button', { name: 'Liberar retenção' }).click();
    await expect(release).toBeHidden();
    const call = api.calls.find((c) => c.path.endsWith('/liberar'));
    expect(call?.headers['if-match']).toBe('"v1"');
    await expect(panel.getByText('Perícia fictícia em andamento')).toBeHidden();
  });
});
