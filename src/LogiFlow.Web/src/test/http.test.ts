import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { request } from '../api/http';
import { authApi, adminAccessApi } from '../api/endpoints';
import { authStore, onSessionLost } from '../auth/runtime';
import { UUID_V4 } from '../lib/uuid';

type Call = { url: string; init: RequestInit };

function json(body: unknown, status = 200, headers: Record<string, string> = {}) {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } });
}

function problem(status: number, code: string) {
  return new Response(JSON.stringify({ status, code, detail: 'x', traceId: 't' }), { status, headers: { 'Content-Type': 'application/problem+json' } });
}

let calls: Call[];
const header = (c: Call, name: string) => new Headers(c.init.headers).get(name);

beforeEach(() => {
  calls = [];
  authStore.clear();
});

afterEach(() => {
  vi.unstubAllGlobals();
});

function stubFetch(responder: (url: string, init: RequestInit) => Response | Promise<Response>) {
  vi.stubGlobal(
    'fetch',
    vi.fn(async (url: string, init: RequestInit) => {
      calls.push({ url, init });
      return responder(url, init);
    }),
  );
}

describe('cliente HTTP', () => {
  it('login gera o par CSRF pré-sessão (cookie lf_csrf + cabeçalho igual) sem Idempotency-Key', async () => {
    stubFetch(() => json({ stage: 'mfa-required' }));
    await authApi.login({ email: 'ana@exemplo.test', password: 'senha-ficticia-123' });
    const csrf = header(calls[0]!, 'X-CSRF-Token');
    expect(csrf).toMatch(/^[0-9a-f]{32}$/);
    expect(document.cookie).toContain(`lf_csrf=${csrf}`);
    expect(header(calls[0]!, 'Idempotency-Key')).toBeNull();
    expect(header(calls[0]!, 'Authorization')).toBeNull();
  });

  it('não sobrescreve o cookie CSRF vinculado à sessão', async () => {
    document.cookie = 'lf_csrf=valor-da-familia-0123456789; Path=/';
    stubFetch(() => json({ stage: 'mfa-required' }));
    await authApi.login({ email: 'ana@exemplo.test', password: 'x' });
    expect(header(calls[0]!, 'X-CSRF-Token')).toBe('valor-da-familia-0123456789');
  });

  it('mutação envia Bearer, Idempotency-Key UUID v4 e If-Match com o ETag da versão', async () => {
    authStore.apply({ stage: 'ready', accessToken: 'tok', expiresIn: 600 });
    stubFetch(() => json({ id: 'u1' }));
    await adminAccessApi.updateUser('u1', 7, { roleId: 'r1', branchIds: ['b1'], active: true });
    await adminAccessApi.invite({ email: 'novo@exemplo.test', roleId: 'r1', branchIds: ['b1'], delivery: 'manual' });
    expect(header(calls[0]!, 'Authorization')).toBe('Bearer tok');
    expect(header(calls[0]!, 'If-Match')).toBe('"v7"');
    expect(calls[0]!.init.method).toBe('PATCH');
    expect(header(calls[1]!, 'Idempotency-Key')).toMatch(UUID_V4);
  });

  it('criação por PUT usa If-None-Match: *', async () => {
    authStore.apply({ stage: 'ready', accessToken: 'tok', expiresIn: 600 });
    stubFetch(() => json({ id: 'r9' }));
    await adminAccessApi.saveRole('r9', undefined, { name: 'Conferente', permissions: ['acesso.read'], active: true });
    expect(header(calls[0]!, 'If-None-Match')).toBe('*');
    expect(header(calls[0]!, 'If-Match')).toBeNull();
  });

  it('em 401 renova uma vez e repete com a mesma Idempotency-Key', async () => {
    document.cookie = 'lf_csrf=familia-abcdef0123456789; Path=/';
    authStore.apply({ stage: 'ready', accessToken: 'expirado', expiresIn: 600 });
    let first = true;
    stubFetch((url) => {
      if (url === '/api/v1/auth/refresh') return json({ stage: 'ready', accessToken: 'renovado', expiresIn: 600 });
      if (first) {
        first = false;
        return problem(401, 'SESSAO_INVALIDA');
      }
      return json({ id: 'inv' }, 201);
    });
    await adminAccessApi.invite({ email: 'x@exemplo.test', roleId: 'r', branchIds: ['b'], delivery: 'manual' });
    expect(calls.map((c) => c.url)).toEqual(['/api/v1/admin/convites', '/api/v1/auth/refresh', '/api/v1/admin/convites']);
    expect(header(calls[1]!, 'X-CSRF-Token')).toBe('familia-abcdef0123456789');
    expect(header(calls[2]!, 'Authorization')).toBe('Bearer renovado');
    expect(header(calls[2]!, 'Idempotency-Key')).toBe(header(calls[0]!, 'Idempotency-Key'));
  });

  it('sem refresh possível, limpa a sessão e notifica a casca', async () => {
    document.cookie = 'lf_csrf=familia-abcdef0123456789; Path=/';
    authStore.apply({ stage: 'ready', accessToken: 'expirado', expiresIn: 600 });
    const lost = vi.fn();
    onSessionLost(lost);
    stubFetch(() => problem(401, 'SESSAO_INVALIDA'));
    await expect(request('/admin/empresa')).rejects.toMatchObject({ status: 401, code: 'SESSAO_INVALIDA' });
    expect(lost).toHaveBeenCalledTimes(1);
    expect(authStore.get().status).toBe('anonymous');
  });

  it('erro de validação vira ApiError com errors por JSON Pointer', async () => {
    stubFetch(() =>
      json({ status: 400, code: 'MODELO_INVALIDO', detail: 'Revise os campos informados.', errors: [{ field: '/email', code: 'invalido', message: 'E-mail inválido.' }] }, 400),
    );
    await expect(request('/auth/senhas/solicitar', { method: 'POST', body: { email: 'x' } })).rejects.toMatchObject({
      code: 'MODELO_INVALIDO',
      errors: [{ field: '/email', code: 'invalido', message: 'E-mail inválido.' }],
    });
  });

  it('monta a query string omitindo filtros vazios', async () => {
    authStore.apply({ stage: 'ready', accessToken: 'tok', expiresIn: 600 });
    stubFetch(() => json({ items: [], page: 1, pageSize: 25, total: 0 }));
    await adminAccessApi.listUsers({ page: 2, pageSize: 50, q: 'ana', status: '', roleId: undefined });
    expect(calls[0]!.url).toBe('/api/v1/admin/usuarios?page=2&pageSize=50&q=ana');
  });
});
