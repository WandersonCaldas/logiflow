import { useEffect, useId, useRef, useState, type ReactNode, type RefObject } from 'react';
import { Button } from './Button';
import { Icon } from './Icon';
import { TextareaField } from './form';

export interface DialogProps {
  open: boolean;
  onClose: () => void;
  title: ReactNode;
  description?: ReactNode;
  children?: ReactNode;
  footer?: ReactNode;
  variant?: 'default' | 'wide' | 'drawer' | 'nav';
  /** Elemento que recebe o foco ao abrir; padrão: primeiro controle do corpo. */
  initialFocus?: RefObject<HTMLElement | null>;
  /** Impede fechar por Esc enquanto uma operação está em andamento. */
  busy?: boolean;
}

/**
 * Diálogo modal nativo (`<dialog>.showModal()`): conteúdo externo inerte, Esc fecha quando seguro, foco inicial
 * controlado e retorno ao invocador ao fechar. Título e descrição são associados por aria-labelledby/describedby.
 */
export function Dialog({ open, onClose, title, description, children, footer, variant = 'default', initialFocus, busy }: DialogProps) {
  const ref = useRef<HTMLDialogElement>(null);
  const invoker = useRef<Element | null>(null);
  const titleId = useId();
  const descId = useId();

  useEffect(() => {
    const d = ref.current;
    if (!d || !open) return;
    invoker.current = document.activeElement;
    if (typeof d.showModal === 'function') {
      if (!d.open) d.showModal();
    } else {
      d.setAttribute('open', '');
    }
    const target = initialFocus?.current ?? d.querySelector<HTMLElement>('.lf-dialog-body [autofocus], .lf-dialog-body input, .lf-dialog-body select, .lf-dialog-body textarea, .lf-dialog-body button, .lf-dialog-footer button');
    (target ?? d).focus();
    return () => {
      if (typeof d.close === 'function' && d.open) d.close();
      const back = invoker.current;
      if (back instanceof HTMLElement && document.contains(back)) back.focus();
    };
  }, [open, initialFocus]);

  if (!open) return null;

  const cls = ['lf-dialog', variant !== 'default' && `lf-dialog--${variant}`].filter(Boolean).join(' ');
  return (
    <dialog
      ref={ref}
      className={cls}
      aria-labelledby={titleId}
      aria-describedby={description ? descId : undefined}
      onCancel={(e) => {
        e.preventDefault();
        if (!busy) onClose();
      }}
      tabIndex={-1}
    >
      <div className="lf-dialog-inner">
        <div className="lf-dialog-header">
          <div>
            <h2 id={titleId}>{title}</h2>
            {description ? <p id={descId}>{description}</p> : null}
          </div>
          <Button variant="ghost" icon onClick={onClose} disabled={busy} aria-label="Fechar">
            <Icon name="close" size={20} />
          </Button>
        </div>
        <div className="lf-dialog-body">{children}</div>
        {footer ? <div className="lf-dialog-footer">{footer}</div> : null}
      </div>
    </dialog>
  );
}

export interface ConfirmDialogProps {
  open: boolean;
  onCancel: () => void;
  onConfirm: (reason: string) => void;
  /** Léxico da operação: "Revogar convite", "Inativar filial"… */
  title: string;
  /** Identificação do alvo e consequências. */
  children: ReactNode;
  confirmLabel: string;
  danger?: boolean;
  /** Motivo obrigatório (texto até 1.000 caracteres). */
  requireReason?: boolean;
  reasonLabel?: string;
  busy?: boolean;
  error?: ReactNode;
}

/** Confirmação crítica: foco inicial em Cancelar, motivo quando exigido e consequências explícitas. */
export function ConfirmDialog({
  open,
  onCancel,
  onConfirm,
  title,
  children,
  confirmLabel,
  danger,
  requireReason,
  reasonLabel = 'Motivo',
  busy,
  error,
}: ConfirmDialogProps) {
  const cancelRef = useRef<HTMLButtonElement>(null);
  const [reason, setReason] = useState('');
  const [reasonError, setReasonError] = useState<string>();

  // Reinicia o motivo a cada abertura (ajuste de estado durante a renderização).
  const [wasOpen, setWasOpen] = useState(open);
  if (open !== wasOpen) {
    setWasOpen(open);
    if (open) {
      setReason('');
      setReasonError(undefined);
    }
  }

  const submit = () => {
    const r = reason.trim();
    if (requireReason && r.length === 0) {
      setReasonError('Informe o motivo.');
      return;
    }
    onConfirm(r);
  };

  return (
    <Dialog
      open={open}
      onClose={onCancel}
      title={title}
      initialFocus={cancelRef}
      busy={busy}
      footer={
        <>
          <Button ref={cancelRef} variant="secondary" onClick={onCancel} disabled={busy}>
            Cancelar
          </Button>
          <Button variant={danger ? 'danger' : 'primary'} onClick={submit} loading={busy}>
            {confirmLabel}
          </Button>
        </>
      }
    >
      <div className="lf-stack">
        <div>{children}</div>
        {requireReason ? (
          <TextareaField
            label={reasonLabel}
            required
            maxLength={1000}
            value={reason}
            onChange={(e) => setReason(e.target.value)}
            error={reasonError}
          />
        ) : null}
        {error}
      </div>
    </Dialog>
  );
}
