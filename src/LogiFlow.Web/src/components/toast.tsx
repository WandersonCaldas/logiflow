import { createContext, useCallback, useContext, useMemo, useRef, useState, type ReactNode } from 'react';
import { Icon } from './Icon';

interface Toast {
  id: number;
  message: string;
}

interface ToastApi {
  /** Confirmação de sucesso no contexto. Erros de campo e pendências críticas não usam toast. */
  success: (message: string) => void;
}

const ToastContext = createContext<ToastApi>({ success: () => {} });

export function ToastProvider({ children }: { children: ReactNode }) {
  const [toasts, setToasts] = useState<Toast[]>([]);
  const seq = useRef(0);
  const dismiss = useCallback((id: number) => setToasts((t) => t.filter((x) => x.id !== id)), []);
  const success = useCallback(
    (message: string) => {
      const id = ++seq.current;
      setToasts((t) => [...t.slice(-2), { id, message }]);
      setTimeout(() => dismiss(id), 6000);
    },
    [dismiss],
  );
  const api = useMemo(() => ({ success }), [success]);
  return (
    <ToastContext.Provider value={api}>
      {children}
      <div role="status" aria-live="polite" aria-atomic="false">
        <ul className="lf-toasts">
          {toasts.map((t) => (
            <li key={t.id} className="lf-toast">
              <span className="lf-row" style={{ flexWrap: 'nowrap', alignItems: 'flex-start' }}>
                <Icon name="check" style={{ marginTop: 3, flex: 'none' }} />
                <span>{t.message}</span>
              </span>
              <button type="button" className="lf-btn lf-btn--ghost lf-btn--sm" onClick={() => dismiss(t.id)} aria-label="Dispensar aviso">
                <Icon name="close" />
              </button>
            </li>
          ))}
        </ul>
      </div>
    </ToastContext.Provider>
  );
}

export const useToast = () => useContext(ToastContext);
