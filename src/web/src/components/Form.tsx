import type { ReactNode } from 'react';
import { ApiError } from '../api/client';
import { fieldMessageFor, messageFor } from '../api/messages';

/** An API error (by its code) or a client-side check message (a plain Arabic string). */
export function ErrorBanner({ error }: { error: unknown }) {
  if (!error) {
    return null;
  }
  const text = typeof error === 'string' ? error : messageFor(error instanceof ApiError ? error.code : 'internal_error');
  return (
    <div className="error" role="alert">
      {text}
    </div>
  );
}

/** A labelled control with its server-side field message. `className` only places it in a layout (e.g. `wide` in a form grid). */
export function Field({ label, field, error, className, children }: { label: string; field: string; error?: unknown; className?: string; children: ReactNode }) {
  const codes = error instanceof ApiError ? error.fieldErrors[field] ?? [] : [];
  return (
    <label className={className ? `field ${className}` : 'field'}>
      <span>{label}</span>
      {children}
      {codes.map((code) => (
        <small key={code} className="field-error">
          {fieldMessageFor(code)}
        </small>
      ))}
    </label>
  );
}

export function StatusBadge({ active }: { active: boolean }) {
  return <span className={active ? 'badge on' : 'badge off'}>{active ? 'نشط' : 'غير نشط'}</span>;
}
