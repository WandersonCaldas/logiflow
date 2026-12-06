import { useRef, useState } from 'react';
import { Link } from 'react-router';
import { useMutation } from '@tanstack/react-query';
import { documentsApi, type VolumeView } from '../../../api/operacao';
import { isApiError } from '../../../api/problem';
import { Button } from '../../../components/Button';
import { Alert, StatusBadge } from '../../../components/feedback';
import { PageHeader } from '../../../components/Page';
import { formatDateTime } from '../../../lib/format';
import { MutationError } from '../../shared/common';
import { formatVolumeSize, holderKind, trackingState, volumeState } from '../../operacao/shared';

interface Read {
  at: string;
  code: string;
  volume?: VolumeView;
  notFound?: boolean;
}

/** Normalização local igual à do servidor: aparado, maiúsculas, somente letras e dígitos (teclado e QR). */
export const normalizeScan = (raw: string) => raw.trim().toUpperCase();
export const isScannable = (code: string) => /^[A-Z0-9]{4,40}$/.test(code);

/**
 * TL-11-02 · Estação de leitura (`/admin/operacao/leitura`): leitor de código de barras ou QR em modo teclado (o
 * leitor "digita" o código e envia Enter) ou digitação manual. Mostra o volume autorizado, sua posse e a encomenda.
 */
export function ScanPage() {
  const input = useRef<HTMLInputElement>(null);
  const [code, setCode] = useState('');
  const [localError, setLocalError] = useState<string>();
  const [history, setHistory] = useState<Read[]>([]);
  const m = useMutation({
    mutationFn: (c: string) => documentsApi.scan(c),
    onSuccess: (volume, c) => setHistory((h) => [{ at: new Date().toISOString(), code: c, volume }, ...h].slice(0, 10)),
    onError: (e, c) => {
      if (isApiError(e) && e.status === 404) setHistory((h) => [{ at: new Date().toISOString(), code: c, notFound: true }, ...h].slice(0, 10));
    },
    onSettled: () => {
      setCode('');
      input.current?.focus();
    },
  });
  const submit = () => {
    const c = normalizeScan(code);
    if (!isScannable(c)) {
      setLocalError('Código inválido: use de 4 a 40 letras e números, como impresso na etiqueta.');
      input.current?.focus();
      return;
    }
    setLocalError(undefined);
    m.mutate(c);
  };
  const last = history[0];
  const v = last?.volume;
  return (
    <div className="lf-page">
      <PageHeader title="Leitura de volumes" crumbs={[{ label: 'Operação' }, { label: 'Leitura' }]} description="Leia a etiqueta com o leitor (código de barras ou QR) ou digite o código. Só volumes do seu alcance são exibidos." />
      <section className="lf-panel" aria-labelledby="leitura-form">
        <div className="lf-panel-body lf-stack">
          <h2 id="leitura-form" className="lf-section-title">
            Código do volume
          </h2>
          <form className="lf-scan-form" noValidate onSubmit={(e) => { e.preventDefault(); submit(); }}>
            <div className="lf-field">
              <label className="lf-label" htmlFor="scan-code">
                Código lido ou digitado
              </label>
              <input
                ref={input}
                id="scan-code"
                className="lf-input"
                autoComplete="off"
                autoCapitalize="characters"
                spellCheck={false}
                maxLength={60}
                // A estação existe para receber a leitura: foco inicial no campo.
                autoFocus
                aria-describedby={localError ? 'scan-code-error' : 'scan-code-hint'}
                aria-invalid={localError ? true : undefined}
                value={code}
                onChange={(e) => setCode(e.target.value)}
              />
              <span className="lf-hint" id="scan-code-hint">
                O leitor envia o código seguido de Enter. Minúsculas e espaços são ajustados.
              </span>
              {localError ? (
                <span className="lf-field-error" id="scan-code-error">
                  {localError}
                </span>
              ) : null}
            </div>
            <Button type="submit" variant="primary" loading={m.isPending}>
              Consultar
            </Button>
          </form>
          {m.isError && !(isApiError(m.error) && m.error.status === 404) ? <MutationError error={m.error} /> : null}
        </div>
      </section>
      <section aria-live="polite" aria-labelledby="leitura-resultado" className="lf-stack-sm">
        <h2 id="leitura-resultado" className="lf-section-title">
          Resultado
        </h2>
        {!last ? (
          <p className="lf-hint">Nenhuma leitura nesta sessão.</p>
        ) : last.notFound ? (
          <Alert tone="warning" role="alert" title="Volume não encontrado.">
            O código <span className="lf-code">{last.code}</span> não existe ou não pertence ao seu alcance.
          </Alert>
        ) : v ? (
          <div className="lf-panel" data-testid="scan-result">
            <div className="lf-panel-header">
              <h3 className="lf-code-lg">{v.code}</h3>
              <StatusBadge {...volumeState[v.state]} />
            </div>
            <div className="lf-panel-body">
              <dl className="lf-dl lf-dl--grid">
                <div>
                  <dt>Volume</dt>
                  <dd>
                    {v.ordinal} de {v.shipmentVolumes ?? '?'}
                  </dd>
                </div>
                <div>
                  <dt>Encomenda</dt>
                  <dd>
                    <Link to={`/admin/operacao/encomendas/${v.shipmentId}`}>{v.shipmentTrackingCode ?? 'Abrir encomenda'}</Link>
                    {v.shipmentState ? (
                      <>
                        {' '}
                        <StatusBadge {...trackingState[v.shipmentState]} />
                      </>
                    ) : null}
                  </dd>
                </div>
                <div>
                  <dt>Posse</dt>
                  <dd>{holderKind[v.holder.kind]}{v.holder.locationLabel ? ` · ${v.holder.locationLabel}` : ''}</dd>
                </div>
                <div>
                  <dt>Peso e medidas</dt>
                  <dd>{formatVolumeSize(v)}</dd>
                </div>
              </dl>
            </div>
          </div>
        ) : null}
      </section>
      {history.length > 1 ? (
        <section className="lf-panel" aria-labelledby="leitura-historico">
          <div className="lf-panel-header">
            <h2 id="leitura-historico">Leituras recentes</h2>
          </div>
          <ul className="lf-panel-body lf-scan-history">
            {history.slice(1).map((r, i) => (
              <li key={`${r.at}-${i}`}>
                <span className="lf-code">{r.code}</span>
                <span className="lf-hint">
                  {r.notFound ? 'não encontrado' : r.volume ? `volume ${r.volume.ordinal} · ${volumeState[r.volume.state].label}` : ''} · {formatDateTime(r.at)}
                </span>
              </li>
            ))}
          </ul>
        </section>
      ) : null}
    </div>
  );
}
