import { useState, type ReactNode } from 'react';
import { Link, useLocation } from 'react-router';
import { isApiError, problemMessage } from '../../api/problem';
import { Button } from '../../components/Button';
import { Alert } from '../../components/feedback';
import { formatDateTime } from '../../lib/format';

export interface TabDef {
  to: string;
  label: string;
  visible: boolean;
}

/** Abas de seção que preservam a URL. */
export function Tabs({ tabs, label }: { tabs: TabDef[]; label: string }) {
  const { pathname } = useLocation();
  const visible = tabs.filter((t) => t.visible);
  if (visible.length < 2) return null;
  return (
    <nav className="lf-tabs" aria-label={label}>
      {visible.map((t) => (
        <Link key={t.to} to={t.to} aria-current={pathname === t.to || pathname.startsWith(`${t.to}/`) ? 'page' : undefined}>
          {t.label}
        </Link>
      ))}
    </nav>
  );
}

/** Código exibido uma única vez (convite manual, recuperação manual), com cópia e validade. */
export function OneTimeCode({ title, code, expiresAt, children }: { title: string; code: string; expiresAt?: string; children?: ReactNode }) {
  const [copied, setCopied] = useState(false);
  return (
    <Alert tone="warning" title={title} role="status">
      <div className="lf-stack-sm">
        <p>{children ?? 'Repasse por canal verificado. O código não será exibido novamente.'}</p>
        <div className="lf-secret" aria-label="Código">
          {code}
        </div>
        {expiresAt ? <span className="lf-hint">Válido até {formatDateTime(expiresAt)}.</span> : null}
        <div className="lf-row">
          <Button size="sm" variant="secondary" onClick={() => void navigator.clipboard?.writeText(code).then(() => setCopied(true))}>
            Copiar código
          </Button>
          {copied ? <span className="lf-hint">Copiado.</span> : null}
        </div>
      </div>
    </Alert>
  );
}

/** Falha de mutação com orientação do código normativo; 412 oferece recarregar preservando o rascunho. */
export function MutationError({ error, onReload }: { error: unknown; onReload?: () => void }) {
  if (!error) return null;
  const stale = isApiError(error) && error.code === 'VERSAO_DESATUALIZADA';
  const deps = isApiError(error) && error.code === 'DEPENDENCIA_ATIVA' ? error.dependencies : undefined;
  const trace = isApiError(error) && error.traceId && error.status >= 500 ? error.traceId : undefined;
  return (
    <Alert tone="danger" role="alert" title={stale ? 'Versão desatualizada.' : undefined}>
      <p>{problemMessage(error)}</p>
      {deps && deps.length > 0 ? (
        <ul>
          {deps.map((d, i) => (
            <li key={i}>{describeDependency(d)}</li>
          ))}
        </ul>
      ) : null}
      {trace ? (
        <p className="lf-hint">
          Protocolo <code>{trace}</code>
        </p>
      ) : null}
      {stale && onReload ? (
        <div style={{ marginTop: 8 }}>
          <Button size="sm" variant="secondary" onClick={onReload}>
            Carregar versão atual
          </Button>
        </div>
      ) : null}
    </Alert>
  );
}

function describeDependency(d: unknown): string {
  if (typeof d === 'string') return d;
  if (d && typeof d === 'object') {
    const o = d as Record<string, unknown>;
    const kind = typeof o.kind === 'string' ? o.kind : typeof o.type === 'string' ? o.type : 'Dependência';
    const count = typeof o.count === 'number' ? ` (${o.count})` : '';
    const label = typeof o.label === 'string' ? `: ${o.label}` : '';
    return `${kind}${label}${count}`;
  }
  return String(d);
}
