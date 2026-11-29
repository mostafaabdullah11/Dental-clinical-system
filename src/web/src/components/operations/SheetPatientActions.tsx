import { useRef, useState, type FormEvent } from 'react';
import { api } from '../../api/client';
import type { PatientListItem } from '../../api/types';
import type { RegisteredPatientRef } from '../../lib/salesPatients';
import { registrationPrefill } from '../../lib/salesPatients';
import { Dialog } from '../Dialog';
import { ErrorBanner, Field } from '../Form';
import { RegistrationFields, usePatientRegistration } from '../patients/PatientRegistration';
import { DoctorSelect } from '../Pickers';
import { Icon } from '../ui/Icon';

/**
 * «تسجيل مريض جديد» from the Daily Sheet search (Owner decision 2026-11-15) — only after the search found nobody. The same registration as
 * the «تسجيل مريض جديد» page (fields, checks next to each field, the duplicate-phone note, one save), started with what was typed. Saving
 * registers the patient only: no appointment, arrival, Visit or money. A patient already registered on that phone can be used instead.
 */
export function SheetRegisterDialog({ term, onClose, onRegistered, onUseExisting }: {
  term: string;
  onClose: () => void;
  onRegistered: (patient: RegisteredPatientRef) => void;
  onUseExisting: (patient: PatientListItem) => void;
}) {
  const reg = usePatientRegistration(registrationPrefill(term));

  async function submit(event: FormEvent) {
    event.preventDefault();
    const created = await reg.register();
    if (created) {
      onRegistered(created);
    }
  }

  return (
    <Dialog labelledBy="sheet-register-title" onClose={onClose} className="sheet-register-dialog register-form" onSubmit={(e) => void submit(e)}>
      <h2 id="sheet-register-title">تسجيل مريض جديد</h2>
      <p className="hint">يُسجَّل ملف المريض فقط — بدون موعد أو حضور. الحقول المعلَّمة بـ * مطلوبة.</p>
      {!reg.fieldErrors && <ErrorBanner error={reg.error} />}
      {reg.submitted && Object.keys(reg.problems).length > 0 && (
        <div className="error" role="alert">
          راجع الحقول المعلَّمة باللون الأحمر.
        </div>
      )}
      <RegistrationFields reg={reg} onUseExisting={onUseExisting} />
      <div className="actions">
        <button type="submit" disabled={reg.busy}>
          {reg.busy ? 'جارٍ الحفظ…' : 'حفظ المريض'}
        </button>
        <button type="button" className="secondary" onClick={onClose} disabled={reg.busy}>
          إلغاء
        </button>
      </div>
    </Dialog>
  );
}

/**
 * «إضافة لليوم» for a registered patient with no appointment today who is at the clinic now (Owner decision 2026-11-15): the existing
 * walk-in path in one place — a regular appointment starting now with the chosen Doctor (the normal booking API, 30 minutes, the reason
 * the Doctor sees), then the patient's arrival (the normal arrival API, which puts them in that Doctor's waiting queue). Both are explicit
 * clicks of Reception; a retry after the booking only records the arrival (never a second appointment).
 */
export function AddToToday({ patient, onDone, onCancel }: {
  patient: PatientListItem;
  onDone: (message: string) => void;
  onCancel: () => void;
}) {
  const [doctorId, setDoctorId] = useState('');
  const [reason, setReason] = useState('');
  const [problem, setProblem] = useState<string | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const [booked, setBooked] = useState<{ id: string } | null>(null);
  const sending = useRef(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (sending.current) {
      return;
    }
    const missing = !booked && !doctorId ? 'اختر الطبيب.' : !booked && !reason.trim() ? 'اكتب سبب الزيارة (يظهر للطبيب).' : null;
    setProblem(missing);
    if (missing) {
      return;
    }
    sending.current = true;
    setBusy(true);
    setError(null);
    try {
      let appointment = booked;
      if (!appointment) {
        const now = new Date();
        now.setSeconds(0, 0);
        appointment = await api.post<{ id: string }>('/api/sales/appointments', {
          patientId: patient.id, doctorId, startAt: now.toISOString(), durationMinutes: 30, reason: reason.trim(), salesNotes: null, kind: 'Standard',
        });
        setBooked(appointment);
      }
      await api.post(`/api/sales/appointments/${appointment.id}/arrival`);
      onDone(`تم حجز موعد الآن وتسجيل حضور ${patient.fullName} — أصبح في قائمة انتظار الطبيب.`);
    } catch (e) {
      setError(e);
    } finally {
      sending.current = false;
      setBusy(false);
    }
  }

  return (
    <form className="add-today" onSubmit={(e) => void submit(e)} noValidate aria-label={`إضافة ${patient.fullName} لليوم`}>
      {booked ? (
        <p className="hint">تم حجز الموعد؛ اضغط «تسجيل الحضور» لإكمال تسجيل الحضور.</p>
      ) : (
        <>
          <Field label="الطبيب" field="doctorId" error={error}>
            <DoctorSelect value={doctorId} onChange={(id) => { setDoctorId(id); setProblem(null); }} />
          </Field>
          <Field label="سبب الزيارة (يظهر للطبيب)" field="reason" error={error}>
            <input value={reason} onChange={(e) => { setReason(e.target.value); setProblem(null); }} maxLength={500} placeholder="مثال: كشف" required />
          </Field>
        </>
      )}
      {problem && <small className="field-error">{problem}</small>}
      <ErrorBanner error={error} />
      <div className="add-today-actions">
        <button type="submit" disabled={busy}>
          <Icon name="userCheck" size={16} /> {busy ? 'جارٍ التسجيل…' : booked ? 'تسجيل الحضور' : 'حجز الآن وتسجيل الحضور'}
        </button>
        <button type="button" className="secondary" onClick={onCancel} disabled={busy}>
          إلغاء
        </button>
      </div>
      <p className="hint">موعد عادي يبدأ الآن (30 دقيقة) ثم يُسجَّل الحضور. لموعد في وقت آخر استخدم «حجز موعد».</p>
    </form>
  );
}
