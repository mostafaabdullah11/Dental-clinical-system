import { useEffect, useRef, type FormEvent, type ReactNode } from 'react';

/**
 * An in-page dialog shell (no native dialogs): Escape and the backdrop close it; focus moves to its first field. With `onSubmit` it is a
 * form whose fields are checked by the dialog itself (Arabic messages under each field, not the browser's bubbles).
 */
export function Dialog({ labelledBy, onClose, children, className, onSubmit }: {
  labelledBy: string;
  onClose: () => void;
  children: ReactNode;
  className?: string;
  onSubmit?: (event: FormEvent) => void;
}) {
  const ref = useRef<HTMLDivElement>(null);

  useEffect(() => {
    ref.current?.querySelector<HTMLElement>('[data-autofocus], input, select, textarea, button')?.focus();
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        onClose();
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [onClose]);

  const props = { className: `dialog ${className ?? ''}`, role: 'dialog', 'aria-modal': true, 'aria-labelledby': labelledBy } as const;
  return (
    <div className="dialog-backdrop" role="presentation" ref={ref} onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      {onSubmit ? (
        <form {...props} onSubmit={onSubmit} noValidate>
          {children}
        </form>
      ) : (
        <div {...props}>{children}</div>
      )}
    </div>
  );
}
