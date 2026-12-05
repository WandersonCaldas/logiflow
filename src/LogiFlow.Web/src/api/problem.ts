import type { FieldError, ProblemDetails } from './types';

/** Erro de API no formato normativo (application/problem+json, docs/fundacao/api.md). */
export class ApiError extends Error {
  readonly status: number;
  readonly code: string;
  readonly traceId?: string;
  readonly errors: FieldError[];
  readonly currentVersion?: number;
  readonly dependencies?: unknown[];
  readonly retryAfterSeconds?: number;

  constructor(problem: ProblemDetails, retryAfterSeconds?: number) {
    super(problem.detail ?? problem.title ?? 'Não foi possível concluir.');
    this.name = 'ApiError';
    this.status = problem.status;
    this.code = problem.code ?? codeForStatus(problem.status);
    this.traceId = problem.traceId;
    this.errors = Array.isArray(problem.errors) ? problem.errors : [];
    this.currentVersion = problem.currentVersion;
    this.dependencies = problem.dependencies;
    this.retryAfterSeconds = retryAfterSeconds;
  }

  /** Erro de rede (sem resposta): status 0 e protocolo local. */
  static network(): ApiError {
    return new ApiError({
      status: 0,
      code: 'REDE',
      detail: 'Sem conexão com o servidor. Verifique a rede e tente novamente.',
    });
  }
}

export function isApiError(e: unknown): e is ApiError {
  return e instanceof ApiError;
}

function codeForStatus(status: number): string {
  switch (status) {
    case 400:
      return 'ENTRADA_INVALIDA';
    case 401:
      return 'SESSAO_INVALIDA';
    case 403:
      return 'SEM_PERMISSAO';
    case 404:
      return 'NAO_ENCONTRADO';
    case 409:
      return 'ESTADO_INVALIDO';
    case 410:
      return 'RESULTADO_EXPIRADO';
    case 412:
      return 'VERSAO_DESATUALIZADA';
    case 413:
      return 'ARQUIVO_GRANDE';
    case 415:
      return 'TIPO_NAO_SUPORTADO';
    case 422:
      return 'REGRA_VIOLADA';
    case 428:
      return 'PRECONDICAO_OBRIGATORIA';
    case 429:
      return 'LIMITE_REQUISICOES';
    case 503:
      return 'INDISPONIVEL';
    default:
      return status >= 500 ? 'ERRO_INTERNO' : 'ERRO';
  }
}

/** Lê a resposta de erro, aceitando problem+json, JSON comum ou corpo vazio. */
export async function readProblem(res: Response): Promise<ApiError> {
  let body: Partial<ProblemDetails> = {};
  try {
    const text = await res.text();
    if (text) body = JSON.parse(text) as Partial<ProblemDetails>;
  } catch {
    body = {};
  }
  const retry = res.headers.get('Retry-After');
  const retryAfter = retry && /^\d+$/.test(retry) ? Number(retry) : undefined;
  return new ApiError({ ...body, status: res.status, code: body.code ?? codeForStatus(res.status) }, retryAfter);
}

/**
 * Converte um JSON Pointer (RFC 6901) em caminho de campo do formulário: `/address/cep` → `address.cep`,
 * `/volumes/0/weightKg` → `volumes.0.weightKg`. Ponteiro raiz (`""` ou `/`) vira `""` (erro do formulário).
 */
export function pointerToPath(pointer: string): string {
  if (!pointer || pointer === '/') return '';
  const raw = pointer.startsWith('/') ? pointer.slice(1) : pointer;
  return raw
    .split('/')
    .map((seg) => seg.replace(/~1/g, '/').replace(/~0/g, '~'))
    .filter((seg) => seg.length > 0)
    .join('.');
}

export interface MappedErrors {
  /** Mensagem por caminho de campo; a primeira mensagem de cada campo prevalece. */
  fields: Record<string, string>;
  /** Mensagens sem campo correspondente no formulário (raiz ou campo desconhecido). */
  general: string[];
}

/**
 * Traduz `errors` do problem+json em mensagens por campo. `knownFields` limita os campos exibidos inline;
 * os demais vão para o resumo geral para que nenhuma mensagem se perca.
 */
export function mapFieldErrors(errors: FieldError[], knownFields?: readonly string[]): MappedErrors {
  const fields: Record<string, string> = {};
  const general: string[] = [];
  for (const e of errors) {
    const path = pointerToPath(e.field);
    const message = e.message || 'Valor inválido.';
    const lineSuffix = e.line != null ? ` (linha ${e.line})` : '';
    const known = path !== '' && (!knownFields || knownFields.includes(path));
    if (known) {
      if (!(path in fields)) fields[path] = message + lineSuffix;
    } else {
      general.push(message + lineSuffix);
    }
  }
  return { fields, general };
}

/** Mensagem de tela por código normativo, com o detalhe do servidor quando disponível. */
export function problemMessage(e: unknown): string {
  if (!isApiError(e)) return 'Não foi possível concluir. Tente novamente.';
  switch (e.code) {
    case 'REDE':
      return e.message;
    case 'SESSAO_INVALIDA':
      // Login usa o detalhe genérico do servidor; fora dele, sessão expirada.
      return e.message || 'Sua sessão terminou. Entre novamente para continuar.';
    case 'SEM_PERMISSAO':
      return e.message || 'Acesso restrito para o seu perfil.';
    case 'NAO_ENCONTRADO':
      return 'Registro não encontrado.';
    case 'VERSAO_DESATUALIZADA':
      return 'Alguém alterou o registro. Recarregue para comparar com a versão atual; seu rascunho foi mantido.';
    case 'PRECONDICAO_OBRIGATORIA':
      return 'Atualize a versão do registro antes de repetir o comando.';
    case 'LIMITE_REQUISICOES':
      return e.retryAfterSeconds
        ? `Muitas tentativas. Tente novamente em ${formatWait(e.retryAfterSeconds)}.`
        : 'Muitas tentativas. Aguarde alguns instantes e tente novamente.';
    case 'ERRO_INTERNO':
    case 'INDISPONIVEL':
      return 'Não foi possível concluir agora. Seus dados continuam na tela; tente novamente.';
    default:
      return e.message;
  }
}

function formatWait(seconds: number): string {
  if (seconds < 60) return `${seconds} s`;
  const minutes = Math.ceil(seconds / 60);
  return `${minutes} min`;
}

/** 412: alguém alterou o registro; a tela preserva o rascunho e oferece carregar a versão atual. */
export function isStale(e: unknown): e is ApiError {
  return isApiError(e) && e.code === 'VERSAO_DESATUALIZADA';
}
