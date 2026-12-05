import { useEffect, useState, type ReactNode } from 'react';
import { isApiError, problemMessage } from '../api/problem';
import type { StatusLabel, Tone } from '../lib/labels';
import { Button } from './Button';
import { Icon } from './Icon';

export function Alert({ tone = 'info', title, children, role }: { tone?: 'info' | 'success' | 'warning' | 'danger'; title?: ReactNode; children?: ReactNode; role?: 'alert' | 'status' }) {
  const icon = tone === 'success' ? 'check' : tone === 'info' ? 'info' : 'alert';
  return (
    <div className={`lf-alert lf-alert--${tone}`} role={role}>
      <Icon name={icon} />
      <div>
        {title ? <strong>{title}</strong> : null}
        {children ? <div>{children}</div> : null}
      </div>
    </div>
  );
}

/** Estado textual com cor de apoio: a cor nunca é o único indicador. */
export function StatusBadge({ label, tone }: { label: string; tone: Tone } | StatusLabel) {
  return <span className={`lf-badge lf-badge--${tone}`}>{label}</span>;
}

export function EmptyState({ title, children, action }: { title: string; children?: ReactNode; action?: ReactNode }) {
  return (
    <div className="lf-state">
      <h2>{title}</h2>
      {children ? <p>{children}</p> : null}
      {action}
    </div>
  );
}

/** Falha com mensagem, protocolo (traceId) e ação de retentar. */
export function ErrorState({ error, onRetry, title = 'Não foi possível carregar.' }: { error: unknown; onRetry?: () => void; title?: string }) {
  const traceId = isApiError(error) ? error.traceId : undefined;
  return (
    <div className="lf-state" role="alert">
      <h2>{title}</h2>
      <p>{problemMessage(error)}</p>
      {traceId ? (
        <p className="lf-hint">
          Protocolo <code>{traceId}</code>
        </p>
      ) : null}
      {onRetry ? (
        <Button variant="secondary" onClick={onRetry}>
          Tentar novamente
        </Button>
      ) : null}
    </div>
  );
}

/** Carregamento: preserva a estrutura e só mostra skeleton após 300 ms, evitando piscar. */
export function LoadingState({ rows = 4, label = 'Carregando…' }: { rows?: number; label?: string }) {
  const [show, setShow] = useState(false);
  useEffect(() => {
    const t = setTimeout(() => setShow(true), 300);
    return () => clearTimeout(t);
  }, []);
  return (
    <div className="lf-skeleton" role="status" aria-live="polite" aria-busy="true">
      <span className="lf-visually-hidden">{label}</span>
      {show
        ? Array.from({ length: rows }, (_, i) => <span key={i} style={{ width: `${90 - ((i * 17) % 40)}%` }} aria-hidden="true" />)
        : null}
    </div>
  );
}

export function Progress({ value, max, label }: { value: number; max: number; label: string }) {
  const pct = max > 0 ? Math.round((value / max) * 100) : 0;
  return (
    <span className="lf-progress">
      <progress value={value} max={max > 0 ? max : 1} aria-label={label} />
      <span className="lf-hint">
        {value}/{max} ({pct}%)
      </span>
    </span>
  );
}
