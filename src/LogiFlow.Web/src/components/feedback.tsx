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

/**
 * Ilustrações próprias dos estados (SVG, sem imagem externa): volume sobre a rota (vazio), lupa sobre a lista
 * (vazio filtrado) e rota interrompida com sinal de atenção (falha). Decorativas: o texto do estado é o conteúdo.
 */
function StateArt({ kind }: { kind: 'empty' | 'filtered' | 'error' }) {
  if (kind === 'error') {
    return (
      <svg className="lf-state-art lf-state-art--danger" width="144" height="104" viewBox="0 0 144 104" aria-hidden="true" focusable="false">
        <ellipse cx="72" cy="56" rx="62" ry="40" fill="var(--lf-danger-bg)" />
        <path d="M18 78h28a10 10 0 0 0 10-10v-4" fill="none" stroke="var(--lf-border-active)" strokeWidth="2" strokeDasharray="3 5" strokeLinecap="round" />
        <path d="M88 40v-4a10 10 0 0 1 10-10h28" fill="none" stroke="var(--lf-border-active)" strokeWidth="2" strokeDasharray="3 5" strokeLinecap="round" />
        <circle cx="14" cy="78" r="5" fill="var(--lf-surface)" stroke="var(--lf-primary)" strokeWidth="2" />
        <circle cx="130" cy="26" r="5" fill="var(--lf-surface)" stroke="var(--lf-primary)" strokeWidth="2" />
        <path d="M72 30 96 72H48L72 30Z" fill="var(--lf-surface)" stroke="var(--lf-danger)" strokeWidth="2.5" strokeLinejoin="round" />
        <path d="M72 46v12" stroke="var(--lf-danger)" strokeWidth="3" strokeLinecap="round" />
        <circle cx="72" cy="65" r="2" fill="var(--lf-danger)" />
      </svg>
    );
  }
  if (kind === 'filtered') {
    return (
      <svg className="lf-state-art" width="144" height="104" viewBox="0 0 144 104" aria-hidden="true" focusable="false">
        <ellipse cx="72" cy="56" rx="62" ry="40" fill="var(--lf-info-bg)" />
        <rect x="30" y="22" width="64" height="62" rx="6" fill="var(--lf-surface)" stroke="var(--lf-border-active)" strokeWidth="1.5" />
        <path d="M40 36h32M40 48h44M40 60h24M40 72h36" stroke="var(--lf-border)" strokeWidth="4" strokeLinecap="round" />
        <circle cx="90" cy="56" r="17" fill="var(--lf-surface)" fillOpacity="0.85" stroke="var(--lf-info)" strokeWidth="3" />
        <path d="m103 69 14 14" stroke="var(--lf-info)" strokeWidth="4.5" strokeLinecap="round" />
        <path d="M84 50l12 12M96 50 84 62" stroke="var(--lf-info)" strokeWidth="2" strokeLinecap="round" />
      </svg>
    );
  }
  return (
    <svg className="lf-state-art" width="144" height="104" viewBox="0 0 144 104" aria-hidden="true" focusable="false">
      <ellipse cx="72" cy="56" rx="62" ry="40" fill="var(--lf-accent-bg)" />
      <path d="M20 84h30a12 12 0 0 0 12-12v-6M96 34h12a12 12 0 0 0 12-12v-2" fill="none" stroke="var(--lf-border-active)" strokeWidth="2" strokeDasharray="3 5" strokeLinecap="round" />
      <circle cx="16" cy="84" r="5" fill="var(--lf-surface)" stroke="var(--lf-primary)" strokeWidth="2" />
      <path d="M120 4c-5.5 0-9 4-9 8.5 0 6 9 13.5 9 13.5s9-7.5 9-13.5C129 8 125.5 4 120 4Z" fill="var(--lf-primary)" />
      <circle cx="120" cy="12.5" r="3" fill="var(--lf-surface)" />
      <path d="M50 42 72 30l22 12v26L72 80 50 68V42Z" fill="var(--lf-surface)" stroke="var(--lf-primary)" strokeWidth="2" strokeLinejoin="round" />
      <path d="M50 42 72 54l22-12M72 54v26" fill="none" stroke="var(--lf-primary)" strokeWidth="2" strokeLinejoin="round" />
      <path d="M61 36l22 12v8" fill="none" stroke="var(--lf-accent)" strokeWidth="3" strokeLinecap="round" />
    </svg>
  );
}

export function EmptyState({ title, children, action, filtered }: { title: string; children?: ReactNode; action?: ReactNode; filtered?: boolean }) {
  return (
    <div className="lf-state">
      <StateArt kind={filtered ? 'filtered' : 'empty'} />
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
      <StateArt kind="error" />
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
