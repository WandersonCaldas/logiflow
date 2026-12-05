import { forwardRef, type ButtonHTMLAttributes, type ReactNode } from 'react';
import { Link, type LinkProps } from 'react-router';

export type ButtonVariant = 'primary' | 'secondary' | 'ghost' | 'danger';

interface Common {
  variant?: ButtonVariant;
  size?: 'md' | 'sm';
  block?: boolean;
  icon?: boolean;
}

export function buttonClass({ variant = 'secondary', size = 'md', block, icon }: Common, extra?: string): string {
  return ['lf-btn', `lf-btn--${variant}`, size === 'sm' && 'lf-btn--sm', block && 'lf-btn--block', icon && 'lf-btn--icon', extra]
    .filter(Boolean)
    .join(' ');
}

export type ButtonProps = Common & ButtonHTMLAttributes<HTMLButtonElement> & { loading?: boolean; children?: ReactNode };

export const Button = forwardRef<HTMLButtonElement, ButtonProps>(function Button(
  { variant, size, block, icon, loading, className, children, disabled, type = 'button', ...rest },
  ref,
) {
  return (
    <button
      ref={ref}
      type={type}
      className={buttonClass({ variant, size, block, icon }, className)}
      disabled={disabled || loading}
      aria-busy={loading || undefined}
      {...rest}
    >
      {loading ? <span className="lf-spinner" aria-hidden="true" /> : null}
      {children}
    </button>
  );
});

export function ButtonLink({ variant, size, block, className, ...rest }: Common & LinkProps) {
  return <Link className={buttonClass({ variant, size, block }, className)} {...rest} />;
}
