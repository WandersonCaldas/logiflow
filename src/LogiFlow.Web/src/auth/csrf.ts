/**
 * Anti-CSRF de dupla apresentação (src/LogiFlow.Api/Infrastructure/Security/Csrf.cs).
 * Com sessão, o servidor grava `lf_csrf` (HMAC da família) e o frontend repete o valor em `X-CSRF-Token`.
 * Antes da sessão (login, recuperação, aceite de convite), o navegador gera o par no próprio domínio.
 */
export const CSRF_COOKIE = 'lf_csrf';
export const CSRF_HEADER = 'X-CSRF-Token';

export function readCookie(name: string): string | undefined {
  const prefix = `${name}=`;
  for (const part of document.cookie.split(';')) {
    const c = part.trim();
    if (c.startsWith(prefix)) return decodeURIComponent(c.slice(prefix.length));
  }
  return undefined;
}

export function readCsrf(): string | undefined {
  const v = readCookie(CSRF_COOKIE);
  return v && v.length > 0 ? v : undefined;
}

/** Garante o par pré-sessão sem sobrescrever o cookie vinculado a uma sessão existente. */
export function ensurePreSessionCsrf(): string {
  const existing = readCsrf();
  if (existing) return existing;
  const bytes = crypto.getRandomValues(new Uint8Array(16));
  const value = Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('');
  const secure = location.protocol === 'https:' ? '; Secure' : '';
  document.cookie = `${CSRF_COOKIE}=${value}; Path=/; SameSite=Strict${secure}`;
  return value;
}
