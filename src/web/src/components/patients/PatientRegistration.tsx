import { useRef, useState, type ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { ApiError, api, newIdempotencyKey } from '../../api/client';
import { fieldMessageFor } from '../../api/messages';
import type { ManagerPatient, MedicalAnswers, PagedResult, PatientListItem, SalesPatient } from '../../api/types';
import { useAuth } from '../../auth/AuthContext';
import { answeredCount, emptyAnswers, intakeToSend } from '../../lib/patients';
import { MedicalAnswersFields } from './MedicalAnswersFields';
import { registrationBody, registrationProblems, samePhone, type AgeMode, type RegistrationForm, type RegisteredPatientRef } from '../../lib/salesPatients';
import { clinicToday } from '../../lib/time';
import { Icon } from '../ui/Icon';

type FieldName = keyof RegistrationForm;

/** Which server field error belongs to which input (the age input carries the server's ageYearsRecorded). */
const serverField: Record<FieldName, string> = {
  fullName: 'fullName', dateOfBirth: 'dateOfBirth', age: 'ageYearsRecorded', phone: 'phone', whatsapp: 'whatsapp', email: 'email', address: 'address',
  crmNotes: 'crmNotes',
};

const emptyForm: RegistrationForm = { fullName: '', dateOfBirth: '', age: '', phone: '', whatsapp: '', email: '', address: '', crmNotes: '' };

/**
 * The one Walk-In / Direct registration (FR-PAT-001) — the fields, their checks next to each field, the phone duplicate check and a save
 * that happens once — shared by «تسجيل مريض جديد» (the page) and the Daily Sheet's «تسجيل مريض جديد» (Owner decision 2026-11-15).
 * Saving registers the patient only: never an appointment, an arrival, a Visit or money.
 * Owner decision 2026-11-21: «التاريخ المرضي» can be filled in the same form (the existing structured intake, optional, partial allowed) by
 * a user holding the intake key; the patient and the intake are then saved together in ONE transaction (…/patients/with-medical-history),
 * so a refused intake never leaves a patient without it or a history without a patient. One Idempotency-Key per form: a retry after a lost
 * response returns the patient already registered, never a second one. The Moderator has its own form and never sees this section.
 */
export function usePatientRegistration(initial?: Partial<RegistrationForm>) {
  const { me, can } = useAuth();
  const [mode, setMode] = useState<AgeMode>('dob');
  const [form, setForm] = useState<RegistrationForm>({ ...emptyForm, ...initial });
  const [touched, setTouched] = useState<Partial<Record<FieldName, boolean>>>({});
  const [submitted, setSubmitted] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const [duplicate, setDuplicate] = useState<PatientListItem | null>(null);
  const [medical, setMedical] = useState<MedicalAnswers>(emptyAnswers);
  const [medicalOpen, setMedicalOpen] = useState(false);
  const saved = useRef(false);
  const key = useRef(newIdempotencyKey());
  const isManager = me?.role === 'MANAGER';
  const canIntake = can('Patients.MedicalHistory.EditIntake');

  const problems = registrationProblems(form, mode, clinicToday(me?.clinicTimezone));
  const set = (key: FieldName) => (value: string) => setForm((f) => ({ ...f, [key]: value }));
  const blur = (key: FieldName) => () => setTouched((t) => ({ ...t, [key]: true }));

  /** The client check once the field was left (or on saving), otherwise the server's message for that field. */
  function messageOf(key: FieldName): string | null {
    if ((touched[key] || submitted) && problems[key]) {
      return problems[key]!;
    }
    const codes = error instanceof ApiError ? error.fieldErrors[serverField[key]] ?? error.fieldErrors[`patient.${serverField[key]}`] ?? [] : [];
    return codes.length ? fieldMessageFor(codes[0]!) : null;
  }

  /** The existing contact search, by phone, once the phone is entered: a possible duplicate is shown, never blocking. */
  async function checkPhone() {
    setTouched((t) => ({ ...t, phone: true }));
    setDuplicate(null);
    if (form.phone.trim().replace(/\D/g, '').length < 6) {
      return;
    }
    try {
      const found = await api.post<PagedResult<PatientListItem>>(isManager ? '/api/manager/patients/search' : '/api/sales/patients/search',
        { query: form.phone.trim(), page: 1, pageSize: 10 });
      setDuplicate(samePhone(found.items, form.phone));
    } catch {
      // The check is a convenience; the registration itself is unaffected.
    }
  }

  /** Registers the patient once (a second click or a retry never registers again); null when a check or the server refused it. */
  async function register(): Promise<RegisteredPatientRef | null> {
    setSubmitted(true);
    setError(null);
    if (Object.keys(problems).length > 0 || busy || saved.current) {
      return null;
    }
    setBusy(true);
    try {
      const body = registrationBody(form, mode);
      const intake = intakeToSend(medical, canIntake);
      const base = isManager ? '/api/manager/patients' : '/api/sales/patients';
      const response = intake
        ? await api.postKeyed<ManagerPatient | SalesPatient>(`${base}/with-medical-history`, { patient: body, medicalHistory: intake }, key.current)
        : await api.postKeyed<ManagerPatient | SalesPatient>(base, body, key.current);
      const created = 'patient' in response ? response.patient : response;
      saved.current = true;
      return { id: created.id, patientCode: created.patientCode, fullName: created.fullName };
    } catch (e) {
      setError(e);
      return null;
    } finally {
      setBusy(false);
    }
  }

  const fieldErrors = error instanceof ApiError && Object.keys(error.fieldErrors).length > 0;
  const medicalProblem = error instanceof ApiError && Object.keys(error.fieldErrors).some((f) => f.startsWith('medicalHistory'))
    ? 'راجع حقل «آخر زيارة لطبيب الأسنان» (200 حرف كحد أقصى).'
    : null;
  return {
    form, set, blur, mode, setMode, messageOf, problems, submitted, error, fieldErrors, busy, duplicate, setDuplicate, checkPhone, register,
    canIntake, medical, setMedical, medicalOpen, setMedicalOpen, medicalProblem,
  };
}

export type PatientRegistration = ReturnType<typeof usePatientRegistration>;

/** One input with its label, a required mark and its message right under it (client check first, then the server's). */
function FormField({ label, required = false, hint, message, wide = false, children }: {
  label: string;
  required?: boolean;
  hint?: string;
  message?: string | null;
  wide?: boolean;
  children: ReactNode;
}) {
  return (
    <label className={`field${wide ? ' wide' : ''}${message ? ' invalid' : ''}`}>
      <span>
        {label} {required ? <b className="required" aria-label="مطلوب">*</b> : <small className="optional">(اختياري)</small>}
      </span>
      {children}
      {message ? <small className="field-error">{message}</small> : hint && <small className="hint">{hint}</small>}
    </label>
  );
}

/**
 * The registration's two sections — basic data (name, date of birth OR recorded age) and contact data (with the duplicate-phone note) —
 * exactly as on the registration page. `onUseExisting`, when given, offers continuing with the patient already registered on that phone.
 */
export function RegistrationFields({ reg, onUseExisting }: {
  reg: PatientRegistration;
  onUseExisting?: (patient: PatientListItem) => void;
}) {
  const { form, set, blur, mode, setMode, messageOf, duplicate, setDuplicate, checkPhone } = reg;
  return (
    <>
      <section className="form-section" aria-labelledby="reg-basic">
        <h2 id="reg-basic">
          <Icon name="user" size={18} /> البيانات الأساسية
        </h2>
        <div className="form-grid">
          <FormField label="الاسم الكامل" required wide message={messageOf('fullName')}>
            <input value={form.fullName} onChange={(e) => set('fullName')(e.target.value)} onBlur={blur('fullName')} maxLength={200} autoComplete="off"
              aria-invalid={Boolean(messageOf('fullName'))} placeholder="الاسم كما في البطاقة" />
          </FormField>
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
            <FormField label="تاريخ الميلاد" required message={messageOf('dateOfBirth')}>
              <input type="date" value={form.dateOfBirth} onChange={(e) => set('dateOfBirth')(e.target.value)} onBlur={blur('dateOfBirth')}
                aria-invalid={Boolean(messageOf('dateOfBirth'))} />
            </FormField>
          ) : (
            <FormField label="العمر بالسنوات" required hint="عند عدم معرفة تاريخ الميلاد (0–120)." message={messageOf('age')}>
              <input inputMode="numeric" value={form.age} onChange={(e) => set('age')(e.target.value)} onBlur={blur('age')} maxLength={3}
                aria-invalid={Boolean(messageOf('age'))} placeholder="مثال: 32" />
            </FormField>
          )}
        </div>
      </section>

      <section className="form-section" aria-labelledby="reg-contact">
        <h2 id="reg-contact">
          <Icon name="phone" size={18} /> بيانات التواصل
        </h2>
        <div className="form-grid">
          <FormField label="رقم الهاتف" message={messageOf('phone')}>
            <input className="ltr" inputMode="tel" value={form.phone} onChange={(e) => { set('phone')(e.target.value); setDuplicate(null); }}
              onBlur={() => void checkPhone()} autoComplete="off" placeholder="01xxxxxxxxx" aria-invalid={Boolean(messageOf('phone'))} />
          </FormField>
          <FormField label="واتساب" message={messageOf('whatsapp')}>
            <input className="ltr" inputMode="tel" value={form.whatsapp} onChange={(e) => set('whatsapp')(e.target.value)} onBlur={blur('whatsapp')}
              autoComplete="off" placeholder="01xxxxxxxxx" />
            {form.phone.trim() && form.whatsapp.trim() !== form.phone.trim() && (
              <button type="button" className="link field-shortcut" onClick={() => set('whatsapp')(form.phone.trim())}>
                نفس رقم الهاتف
              </button>
            )}
          </FormField>
          {duplicate && (
            <div className="duplicate-note wide" role="status">
              <Icon name="alert" size={16} />
              <span>
                يوجد مريض مسجّل بنفس رقم الهاتف: <strong>{duplicate.fullName}</strong> ({duplicate.patientCode}). تأكد أنه ليس نفس المريض قبل الحفظ.
              </span>
              {onUseExisting ? (
                <button type="button" className="secondary" onClick={() => onUseExisting(duplicate)}>
                  استخدام هذا المريض
                </button>
              ) : (
                <Link to={`/patients/${duplicate.id}`}>فتح ملفه</Link>
              )}
            </div>
          )}
          <FormField label="البريد الإلكتروني" message={messageOf('email')}>
                <input className="ltr" type="email" value={form.email} onChange={(e) => set('email')(e.target.value)} onBlur={blur('email')} autoComplete="off" />
              </FormField>
              <FormField label="العنوان" message={messageOf('address')}>
                <input value={form.address} onChange={(e) => set('address')(e.target.value)} onBlur={blur('address')} autoComplete="off" />
              </FormField>
              <FormField label="ملاحظات التواصل" wide hint="مثل أفضل وقت للاتصال. لا تكتب هنا بيانات طبية." message={messageOf('crmNotes')}>
                <textarea rows={2} value={form.crmNotes} onChange={(e) => set('crmNotes')(e.target.value)} onBlur={blur('crmNotes')} />
              </FormField>
        </div>
      </section>

      {reg.canIntake && <MedicalHistorySection reg={reg} />}
    </>
  );
}

/**
 * «التاريخ المرضي» — collapsed until asked for, optional, partial allowed. The same questions as the patient file's intake; nothing is
 * sent when nothing was answered. The Doctor later reads exactly this intake (read-only) in the patient workspace.
 */
function MedicalHistorySection({ reg }: { reg: PatientRegistration }) {
  const answered = answeredCount(reg.medical);
  return (
    <section className={`form-section medical-section${reg.medicalOpen ? ' open' : ''}`} aria-labelledby="reg-medical">
      <h2 id="reg-medical">
        <button type="button" className="section-toggle" aria-expanded={reg.medicalOpen} aria-controls="reg-medical-body"
          onClick={() => reg.setMedicalOpen(!reg.medicalOpen)}>
          <Icon name="clipboard" size={18} /> التاريخ المرضي <small className="optional">(اختياري)</small>
          {answered > 0 && <span className="chip-count">{answered}</span>}
          <Icon name="chevronDown" size={16} />
        </button>
      </h2>
      {!reg.medicalOpen ? (
        <p className="hint">
          {answered > 0 ? `تمت الإجابة على ${answered} — سيُحفظ مع المريض.` : 'يمكن تسجيل المريض بدونه واستكماله لاحقاً من ملفه. الحجز لا يتوقف عليه.'}{' '}
          <button type="button" className="link" onClick={() => reg.setMedicalOpen(true)}>
            {answered > 0 ? 'عرض / تعديل' : 'إضافة التاريخ المرضي الآن'}
          </button>
        </p>
      ) : (
        <div id="reg-medical-body">
          <MedicalAnswersFields answers={reg.medical} onChange={reg.setMedical} idPrefix="reg-med" />
          {reg.medicalProblem && <small className="field-error">{reg.medicalProblem}</small>}
        </div>
      )}
    </section>
  );
}
