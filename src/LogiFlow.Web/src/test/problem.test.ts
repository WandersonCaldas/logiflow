import { describe, expect, it } from 'vitest';
import { ApiError, mapFieldErrors, pointerToPath, problemMessage, readProblem } from '../api/problem';

describe('pointerToPath', () => {
  it.each([
    ['/email', 'email'],
    ['/address/cep', 'address.cep'],
    ['/volumes/0/weightKg', 'volumes.0.weightKg'],
    ['/a~1b/c~0d', 'a/b.c~d'],
    ['/', ''],
    ['', ''],
  ])('%s → %s', (pointer, path) => {
    expect(pointerToPath(pointer)).toBe(path);
  });
});

describe('mapFieldErrors', () => {
  it('associa mensagens aos campos conhecidos e manda o restante para o resumo', () => {
    const mapped = mapFieldErrors(
      [
        { field: '/email', code: 'invalido', message: 'Informe um e-mail válido.' },
        { field: '/email', code: 'duplicado', message: 'Segunda mensagem ignorada.' },
        { field: '/address/cep', code: 'invalido', message: 'Informe o CEP com 8 dígitos.' },
        { field: '/', code: 'regra', message: 'Revise o formulário.' },
        { field: '/desconhecido', code: 'x', message: 'Campo fora da tela.', line: 3 },
      ],
      ['email', 'address.cep'],
    );
    expect(mapped.fields).toEqual({ email: 'Informe um e-mail válido.', 'address.cep': 'Informe o CEP com 8 dígitos.' });
    expect(mapped.general).toEqual(['Revise o formulário.', 'Campo fora da tela. (linha 3)']);
  });
});

describe('readProblem', () => {
  it('lê problem+json com código, traceId, versão e Retry-After', async () => {
    const res = new Response(
      JSON.stringify({ type: 'x', title: 'Limite', status: 429, code: 'LIMITE_REQUISICOES', detail: 'Muitas tentativas.', traceId: 'abc' }),
      { status: 429, headers: { 'Content-Type': 'application/problem+json', 'Retry-After': '90' } },
    );
    const e = await readProblem(res);
    expect(e).toBeInstanceOf(ApiError);
    expect(e.code).toBe('LIMITE_REQUISICOES');
    expect(e.traceId).toBe('abc');
    expect(e.retryAfterSeconds).toBe(90);
    expect(problemMessage(e)).toBe('Muitas tentativas. Tente novamente em 2 min.');
  });

  it('deduz o código pelo status quando o corpo está vazio', async () => {
    const e = await readProblem(new Response(null, { status: 412 }));
    expect(e.code).toBe('VERSAO_DESATUALIZADA');
    expect(problemMessage(e)).toMatch(/Alguém alterou o registro/);
  });

  it('erro de rede tem mensagem com caminho de retorno', () => {
    expect(problemMessage(ApiError.network())).toMatch(/Sem conexão/);
  });
});
