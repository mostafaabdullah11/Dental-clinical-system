import { useRef, useState, type FormEvent, type ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { ApiError, api } from '../api/client';
import { fieldMessageFor } from '../api/messages';
import { useAuth } from '../auth/AuthContext';
import { ErrorBanner } from '../components/Form';
import { PageHeader } from '../components/ui';
import { Icon, type IconName } from '../components/ui/Icon';
import {
  assignedMessage, duplicateWarning, emptyLead, emptyPatient, leadBody, leadProblems, patientBody, patientProblems, shouldCheckPhone,
  type IntakeLeadForm, type IntakePatientForm, type IntakeSalesEmployee, type PhoneCheck,
} from '../lib/intake';
import type { AgeMode } from '../lib/salesPatients';
import { clinicToday } from '../lib/time';
import { useLoad } from '../lib/useLoad';

/**
 * The Moderator's whole workspace (Owner decision 2026-11-03): register a new Lead or a new patient and assign it, at once, to the Sales /
 * Reception employee responsible for it. Nothing else is shown or routed for this role; the server enforces the same boundary.
 */
export function ModeratorHome() {
  const { me } = useAuth();
  return (
    <section className="intake-home">
      <PageHeader title={`أهلاً، ${me?.displayName ?? ''}`} lead="سجّل كل شخص جديد وأسنده إلى موظف المبيعات المسؤول عنه." />
      <h2 className="intake-heading">تسجيل جديد</h2>
      <div className="intake-actions">
        <IntakeAction to="/intake/lead" icon="userPlus" title="إضافة عميل محتمل" hint="شخص مهتم بخدمة ولم يصبح مريضاً بعد." />
        <IntakeAction to="/intake/patient" icon="user" title="إضافة مريض" hint="مريض جديد يُسجَّل مباشرة في العيادة." />
      </div>
    </section>
  );
}

function IntakeAction({ to, icon, title, hint }: { to: string; icon: IconName; title: string; hint: string }) {
  return (
    <Link to={to} className="intake-action">
      <span className="intake-action-icon" aria-hidden="true">
        <Icon name={icon} size={26} />
      </span>
      <span className="intake-action-text">
        <strong>+ {title}</strong>
        <span>{hint}</span>
      </span>
    </Link>
  );
}

/** One input with its label, the required (or optional) mark and its message right under it. */
function IntakeField({ label, message, hint, optional = false, children }: {
  label: string; message?: string | null; hint?: string; optional?: boolean; children: ReactNode;
}) {
  return (
    <label className={`field${message ? ' invalid' : ''}`}>
      <span>
        {label} {optional ? <span className="optional-mark">اختياري</span> : <b className="required" aria-label="مطلوب">*</b>}
      </span>
      {children}
      {message ? <small className="field-error">{message}</small> : hint && <small className="hint">{hint}</small>}
    </label>
  );
}

/** The required assignment: active Sales / Reception employees only (the server's list; no Doctor, Manager or Moderator). */
function SalesSelect({ value, onChange, message }: { value: string; onChange: (id: string) => void; message?: string | null }) {
  const { data, error } = useLoad<IntakeSalesEmployee[]>('/api/moderator/sales-employees');
  return (
    <IntakeField label="موظف المبيعات المسؤول" message={message ?? (error ? 'تعذّر تحميل قائمة موظفي المبيعات. أعد تحميل الصفحة.' : null)}
      hint="يظهر التسجيل عنده فوراً، ولا يحتاج إلى أي موافقة.">
      <select className="intake-sales" value={value} onChange={(e) => onChange(e.target.value)} aria-invalid={Boolean(message)}>
        <option value="">اختر موظف المبيعات…</option>
        {data?.map((s) => (
          <option key={s.id} value={s.id}>
            {s.name}
          </option>
        ))}
      </select>
    </IntakeField>
  );
}

/**
 * Shared form state of the two intake forms: client checks shown once a field is left (or on saving), the server's field messages, the
 * informational duplicate-phone check (the Moderator confirms before saving a duplicate) and the success message with a reset.
 */
function useIntakeForm<T extends { phone: string }>(empty: T, problemsOf: (form: T) => Partial<Record<keyof T, string>>,
  serverField: (key: keyof T) => string) {
  const [form, setForm] = useState<T>(empty);
  const [touched, setTouched] = useState<Partial<Record<keyof T, boolean>>>({});
  const [submitted, setSubmitted] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const [done, setDone] = useState<string | null>(null);
  const [check, setCheck] = useState<{ phone: string; result: PhoneCheck | null } | null>(null);
  const [confirmed, setConfirmed] = useState(false);
  const firstInput = useRef<HTMLInputElement>(null);
  const problems = problemsOf(form);

  const set = <K extends keyof T>(key: K) => (value: T[K]) => {
    setForm((f) => ({ ...f, [key]: value }));
    setDone(null);
    if (key === 'phone') {
      setCheck(null);
      setConfirmed(false);
    }
  };
  const blur = (key: keyof T) => () => setTouched((t) => ({ ...t, [key]: true }));

  function messageOf(key: keyof T): string | null {
    if ((touched[key] || submitted) && problems[key]) {
      return problems[key]!;
    }
    const codes = error instanceof ApiError ? error.fieldErrors[serverField(key)] ?? [] : [];
    if (!codes.length) {
      return null;
    }
    return serverField(key) === 'salesEmployeeId' ? 'اختر موظف مبيعات نشطاً من القائمة.' : fieldMessageFor(codes[0]!);
  }

  /** The server's duplicate check for the typed phone (once per phone); a failure never blocks registration. */
  async function checkPhone(): Promise<PhoneCheck | null> {
    const phone = form.phone.trim();
    if (check?.phone === phone) {
      return check.result;
    }
    let result: PhoneCheck | null = null;
    if (shouldCheckPhone(phone)) {
      try {
        result = await api.post<PhoneCheck>('/api/moderator/phone-check', { phone });
      } catch {
        result = null;
      }
    }
    setCheck({ phone, result });
    return result;
  }

  async function submit(event: FormEvent, url: string, body: unknown, kind: 'lead' | 'patient') {
    event.preventDefault();
    setSubmitted(true);
    setError(null);
    setDone(null);
    if (Object.keys(problems).length > 0) {
      return;
    }
    setBusy(true);
    try {
      if (duplicateWarning(await checkPhone()) && !confirmed) {
        return;
      }
      const created = await api.post<{ assignedTo: IntakeSalesEmployee; patientCode?: string }>(url, body);
      const message = assignedMessage(kind, created.assignedTo.name);
      setDone(created.patientCode ? `${message} — رقم الملف ${created.patientCode}` : message);
      setForm(empty);
      setTouched({});
      setSubmitted(false);
      setCheck(null);
      setConfirmed(false);
      firstInput.current?.focus();
    } catch (e) {
      setError(e);
    } finally {
      setBusy(false);
    }
  }

  const warning = check?.phone === form.phone.trim() ? duplicateWarning(check.result) : null;
  const fieldErrors = error instanceof ApiError && Object.keys(error.fieldErrors).length > 0;
  return { form, set, blur, messageOf, checkPhone, submit, busy, done, error: fieldErrors ? null : error, warning, confirmed, setConfirmed, firstInput, submitted, problems };
}

/** A possible duplicate is shown before saving; saving it anyway needs an explicit confirmation (the server has no duplicate rule). */
function DuplicateNote({ warning, confirmed, onConfirm, kind }: { warning: string; confirmed: boolean; onConfirm: (v: boolean) => void; kind: string }) {
  return (
    <div className="duplicate-note intake-duplicate" role="status">
      <Icon name="alert" size={16} />
      <span>{warning} تأكد أنه {kind} جديد قبل الحفظ.</span>
      <label className="checkbox">
        <input type="checkbox" checked={confirmed} onChange={(e) => onConfirm(e.target.checked)} /> تأكدت، سجّله على أي حال
      </label>
    </div>
  );
}

export function IntakeLeadPage() {
  const f = useIntakeForm<IntakeLeadForm>(emptyLead, leadProblems, (key) => key);

  return (
    <>
      <PageHeader title="إضافة عميل محتمل" lead="رقم الهاتف وموظف المبيعات المسؤول — والاسم إن كان معروفاً. باقي المتابعة يقوم بها موظف المبيعات." />
      <form className="register-form intake-form" noValidate onSubmit={(e) => void f.submit(e, '/api/moderator/leads', leadBody(f.form), 'lead')}>
        {f.done && (
          <div className="ok" role="status">
            {f.done}
          </div>
        )}
        <ErrorBanner error={f.error} />
        <section className="form-section">
          <div className="intake-fields">
            <IntakeField label="رقم الهاتف" message={f.messageOf('phone')}>
              <input ref={f.firstInput} className="ltr" inputMode="tel" value={f.form.phone} onChange={(e) => f.set('phone')(e.target.value)}
                onBlur={() => { f.blur('phone')(); void f.checkPhone(); }} maxLength={32} autoComplete="off" placeholder="01xxxxxxxxx"
                aria-invalid={Boolean(f.messageOf('phone'))} />
            </IntakeField>
            {f.warning && <DuplicateNote warning={f.warning} confirmed={f.confirmed} onConfirm={f.setConfirmed} kind="عميل" />}
            <IntakeField label="الاسم" optional message={f.messageOf('name')} hint="اتركه فارغاً إن لم يكن معروفاً؛ يضيفه موظف المبيعات لاحقاً.">
              <input value={f.form.name} onChange={(e) => f.set('name')(e.target.value)} onBlur={f.blur('name')} maxLength={200}
                autoComplete="off" placeholder="مثال: محمد أحمد" aria-invalid={Boolean(f.messageOf('name'))} />
            </IntakeField>
            <SalesSelect value={f.form.salesEmployeeId} onChange={f.set('salesEmployeeId')} message={f.messageOf('salesEmployeeId')} />
          </div>
        </section>
        <div className="form-actions">
          <button type="submit" disabled={f.busy}>
            {f.busy ? 'جارٍ الحفظ…' : 'حفظ وإسناد'}
          </button>
          <Link className="button ghost" to="/">
            رجوع
          </Link>
        </div>
      </form>
    </>
  );
}

const patientServerField: Record<keyof IntakePatientForm, string> = {
  fullName: 'fullName', dateOfBirth: 'dateOfBirth', age: 'ageYearsRecorded', phone: 'phone', salesEmployeeId: 'salesEmployeeId',
};

export function IntakePatientPage() {
  const { me } = useAuth();
  const [mode, setMode] = useState<AgeMode>('dob');
  const today = clinicToday(me?.clinicTimezone);
  const f = useIntakeForm<IntakePatientForm>(emptyPatient, (form) => patientProblems(form, mode, today), (key) => patientServerField[key]);

  return (
    <>
      <PageHeader title="إضافة مريض" lead="بيانات التسجيل الأساسية فقط. لا تُسجَّل هنا أي بيانات طبية أو مواعيد أو مدفوعات." />
      <form className="register-form intake-form" noValidate
        onSubmit={(e) => void f.submit(e, '/api/moderator/patients', patientBody(f.form, mode), 'patient')}>
        {f.done && (
          <div className="ok" role="status">
            {f.done}
          </div>
        )}
        <ErrorBanner error={f.error} />
        <section className="form-section">
          <div className="intake-fields">
            <IntakeField label="الاسم الكامل" message={f.messageOf('fullName')}>
              <input ref={f.firstInput} value={f.form.fullName} onChange={(e) => f.set('fullName')(e.target.value)} onBlur={f.blur('fullName')}
                maxLength={200} autoComplete="off" placeholder="الاسم كما في البطاقة" aria-invalid={Boolean(f.messageOf('fullName'))} />
            </IntakeField>
            <div className="field">
              <span>
                العمر <b className="required" aria-label="مطلوب">*</b>
              </span>
              <div className="segmented" role="radiogroup" aria-label="طريقة تسجيل العمر">
                <button type="button" role="radio" aria-checked={mode === 'dob'} className={mode === 'dob' ? 'active' : ''} onClick={() => setMode('dob')}>
                  تاريخ الميلاد
                </button>
                <button type="button" role="radio" aria-checked={mode === 'age'} className={mode === 'age' ? 'active' : ''} onClick={() => setMode('age')}>
                  العمر فقط
                </button>
              </div>
            </div>
            {mode === 'dob' ? (
              <IntakeField label="تاريخ الميلاد" message={f.messageOf('dateOfBirth')}>
                <input type="date" value={f.form.dateOfBirth} max={today} onChange={(e) => f.set('dateOfBirth')(e.target.value)} onBlur={f.blur('dateOfBirth')}
                  aria-invalid={Boolean(f.messageOf('dateOfBirth'))} />
              </IntakeField>
            ) : (
              <IntakeField label="العمر بالسنوات" message={f.messageOf('age')} hint="عند عدم معرفة تاريخ الميلاد (0–120).">
                <input inputMode="numeric" value={f.form.age} onChange={(e) => f.set('age')(e.target.value)} onBlur={f.blur('age')} maxLength={3}
                  placeholder="مثال: 32" aria-invalid={Boolean(f.messageOf('age'))} />
              </IntakeField>
            )}
            <IntakeField label="رقم الهاتف" message={f.messageOf('phone')}>
              <input className="ltr" inputMode="tel" value={f.form.phone} onChange={(e) => f.set('phone')(e.target.value)}
                onBlur={() => { f.blur('phone')(); void f.checkPhone(); }} maxLength={32} autoComplete="off" placeholder="01xxxxxxxxx"
                aria-invalid={Boolean(f.messageOf('phone'))} />
            </IntakeField>
            {f.warning && <DuplicateNote warning={f.warning} confirmed={f.confirmed} onConfirm={f.setConfirmed} kind="مريض" />}
            <SalesSelect value={f.form.salesEmployeeId} onChange={f.set('salesEmployeeId')} message={f.messageOf('salesEmployeeId')} />
          </div>
        </section>
        <div className="form-actions">
          <button type="submit" disabled={f.busy}>
            {f.busy ? 'جارٍ الحفظ…' : 'حفظ وإسناد'}
          </button>
          <Link className="button ghost" to="/">
            رجوع
          </Link>
        </div>
      </form>
    </>
  );
}
