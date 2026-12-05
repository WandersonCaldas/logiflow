import {
  useEffect,
  useId,
  useRef,
  type InputHTMLAttributes,
  type ReactNode,
  type Ref,
  type SelectHTMLAttributes,
  type TextareaHTMLAttributes,
} from 'react';
import { Icon } from './Icon';

/** ID do controle a partir do caminho do campo (usado pelos links do resumo de erros). */
export const fieldId = (formId: string, path: string) => `${formId}-${path.replace(/[^a-zA-Z0-9_-]/g, '-')}`;

interface FieldShellProps {
  id: string;
  label: ReactNode;
  required?: boolean;
  hint?: ReactNode;
  error?: string;
  children: (aria: { id: string; 'aria-describedby'?: string; 'aria-invalid'?: true; required?: boolean }) => ReactNode;
  className?: string;
}

/** Label explícito, indicação textual de obrigatório, dica e erro associados por aria-describedby. */
export function FieldShell({ id, label, required, hint, error, children, className }: FieldShellProps) {
  const hintId = hint ? `${id}-hint` : undefined;
  const errorId = error ? `${id}-error` : undefined;
  const describedBy = [hintId, errorId].filter(Boolean).join(' ') || undefined;
  return (
    <div className={['lf-field', className].filter(Boolean).join(' ')}>
      <label className="lf-label" htmlFor={id}>
        {label}
        {required ? <span className="lf-required"> (obrigatório)</span> : null}
      </label>
      {children({ id, 'aria-describedby': describedBy, 'aria-invalid': error ? true : undefined, required })}
      {hint ? (
        <span className="lf-hint" id={hintId}>
          {hint}
        </span>
      ) : null}
      {error ? (
        <span className="lf-field-error" id={errorId}>
          {error}
        </span>
      ) : null}
    </div>
  );
}

type BaseProps = { label: ReactNode; hint?: ReactNode; error?: string; id?: string; fieldClassName?: string };

export function TextField({
  label,
  hint,
  error,
  id,
  required,
  fieldClassName,
  className,
  ref,
  ...rest
}: BaseProps & InputHTMLAttributes<HTMLInputElement> & { ref?: Ref<HTMLInputElement> }) {
  const auto = useId();
  return (
    <FieldShell id={id ?? auto} label={label} hint={hint} error={error} required={required} className={fieldClassName}>
      {(aria) => <input ref={ref} className={['lf-input', className].filter(Boolean).join(' ')} {...aria} {...rest} />}
    </FieldShell>
  );
}

export function TextareaField({ label, hint, error, id, required, fieldClassName, ...rest }: BaseProps & TextareaHTMLAttributes<HTMLTextAreaElement>) {
  const auto = useId();
  return (
    <FieldShell id={id ?? auto} label={label} hint={hint} error={error} required={required} className={fieldClassName}>
      {(aria) => <textarea className="lf-textarea" {...aria} {...rest} />}
    </FieldShell>
  );
}

export interface Option {
  value: string;
  label: string;
  disabled?: boolean;
}

export function SelectField({
  label,
  hint,
  error,
  id,
  required,
  options,
  placeholder,
  fieldClassName,
  ...rest
}: BaseProps & SelectHTMLAttributes<HTMLSelectElement> & { options: Option[]; placeholder?: string }) {
  const auto = useId();
  return (
    <FieldShell id={id ?? auto} label={label} hint={hint} error={error} required={required} className={fieldClassName}>
      {(aria) => (
        <select className="lf-select" {...aria} {...rest}>
          {placeholder !== undefined ? <option value="">{placeholder}</option> : null}
          {options.map((o) => (
            <option key={o.value} value={o.value} disabled={o.disabled}>
              {o.label}
            </option>
          ))}
        </select>
      )}
    </FieldShell>
  );
}

export function Checkbox({ label, hint, ...rest }: { label: ReactNode; hint?: ReactNode } & Omit<InputHTMLAttributes<HTMLInputElement>, 'type'>) {
  const id = useId();
  const hintId = hint ? `${id}-hint` : undefined;
  return (
    <label className="lf-check" htmlFor={rest.id ?? id}>
      <input type="checkbox" id={rest.id ?? id} aria-describedby={hintId} {...rest} />
      <span>
        {label}
        {hint ? (
          <span className="lf-hint" id={hintId} style={{ display: 'block' }}>
            {hint}
          </span>
        ) : null}
      </span>
    </label>
  );
}

/**
 * Resumo de erros com links para os campos. Recebe foco quando aparece para que leitores de tela anunciem
 * a falha e o teclado alcance o primeiro campo.
 */
export function ErrorSummary({
  formId,
  fields,
  general,
  labels,
  title = 'Revise os campos indicados.',
}: {
  formId: string;
  fields: Record<string, string>;
  general: string[];
  labels?: Record<string, string>;
  title?: string;
}) {
  const ref = useRef<HTMLDivElement>(null);
  const entries = Object.entries(fields);
  const visible = entries.length > 0 || general.length > 0;
  useEffect(() => {
    if (visible) ref.current?.focus();
  }, [visible, fields, general]);
  if (!visible) return null;
  return (
    <div className="lf-alert lf-alert--danger" role="alert" tabIndex={-1} ref={ref} aria-labelledby={`${formId}-errors-title`}>
      <Icon name="alert" />
      <div>
        <strong id={`${formId}-errors-title`}>{title}</strong>
        <ul>
          {general.map((m, i) => (
            <li key={`g${i}`}>{m}</li>
          ))}
          {entries.map(([path, message]) => (
            <li key={path}>
              <a href={`#${fieldId(formId, path)}`}>
                {labels?.[path] ? `${labels[path]}: ` : ''}
                {message}
              </a>
            </li>
          ))}
        </ul>
      </div>
    </div>
  );
}
