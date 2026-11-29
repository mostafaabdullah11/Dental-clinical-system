import { useState, type FormEvent } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { useAuth } from '../auth/AuthContext';
import { ErrorBanner } from '../components/Form';
import { RegistrationFields, usePatientRegistration } from '../components/patients/PatientRegistration';
import { PageHeader } from '../components/ui';
import { afterRegistration, type RegistrationEnd } from '../lib/salesPatients';

/**
 * Walk-In / Direct registration (FR-PAT-001; Owner decision 2026-11-01 for the layout): name, date of birth OR recorded age, contact
 * fields — grouped, two columns on a wide screen, each check next to its field. There is no Original Sales field. Owner decision
 * 2026-11-21: «التاريخ المرضي» (the existing structured intake, optional) can be filled in the same form and is saved with the patient in
 * one transaction; it can still be completed later on the patient file (booking never waits for it). Saving opens the new patient's file.
 * Sales / Reception and the Manager register here (Owner correction 2026-11-05; the Moderator has its own intake form). The form ends
 * with two choices: «حفظ المريض فقط» (no appointment) or «حفظ وحجز موعد» (the patient is saved first, then the existing booking form
 * opens with that patient chosen). An appointment is never required, and a saved patient is never saved twice. The fields, checks and
 * the single save are the shared registration (also used by the Daily Sheet's «تسجيل مريض جديد», Owner decision 2026-11-15).
 */
export function RegisterPatientPage() {
  const { can } = useAuth();
  const navigate = useNavigate();
  const reg = usePatientRegistration();
  const [pending, setPending] = useState<RegistrationEnd | null>(null);
  const canBook = can('Scheduling.Appointments.Book');

  /** Saves the patient once, then opens its file or the booking form; a booking problem later never touches the saved patient. */
  async function save(end: RegistrationEnd) {
    setPending(end);
    const created = await reg.register();
    setPending(null);
    if (created) {
      const next = afterRegistration(end, created);
      navigate(next.to, { state: next.state });
    }
  }

  function submit(event: FormEvent) {
    event.preventDefault();
    void save('save');
  }

  return (
    <>
      <PageHeader title="تسجيل مريض جديد" lead="الحقول المعلَّمة بـ * مطلوبة." />
      <form className="register-form" noValidate onSubmit={submit}>
        {!reg.fieldErrors && <ErrorBanner error={reg.error} />}
        {reg.submitted && Object.keys(reg.problems).length > 0 && (
          <div className="error" role="alert">
            راجع الحقول المعلَّمة باللون الأحمر.
          </div>
        )}

        <RegistrationFields reg={reg} />

        <div className="form-actions register-actions">
          {canBook && (
            <button type="button" disabled={reg.busy} onClick={() => void save('saveAndBook')}>
              {pending === 'saveAndBook' ? 'جارٍ الحفظ…' : 'حفظ وحجز موعد'}
            </button>
          )}
          <button type="submit" className={canBook ? 'secondary' : undefined} disabled={reg.busy}>
            {pending === 'save' ? 'جارٍ الحفظ…' : 'حفظ المريض فقط'}
          </button>
          <Link className="button ghost" to="/patients">
            إلغاء
          </Link>
        </div>
        <p className="hint register-actions-hint">
          «حفظ المريض فقط» يسجّل المريض بدون موعد ويفتح ملفه.{canBook && ' «حفظ وحجز موعد» يسجّله أولاً ثم يفتح حجز الموعد له مباشرة؛ الموعد اختياري.'}
        </p>
      </form>
    </>
  );
}
