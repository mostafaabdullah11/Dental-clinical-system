import { useState, type FormEvent } from 'react';
import type { SalesAppointment } from '../../api/task3';
import { useAuth } from '../../auth/AuthContext';
import {
  combineStart, durationLabel, formatLongDate, formatTime12, rescheduleBody, rescheduleDefaults, rescheduleProblem, timeOptions, withCurrent,
  withoutAppointment, type RescheduleForm,
} from '../../lib/booking';
import { clinicLocalToIso, clinicToday, formatClinicTime } from '../../lib/time';
import { DateField, DurationField, SlotsHint, TimeField, useDoctorDay } from '../BookingControls';
import { Dialog } from '../Dialog';
import { ErrorBanner, Field } from '../Form';
import { DoctorSelect } from '../Pickers';
import { Icon } from '../ui/Icon';

/**
 * «إعادة جدولة» as a dialog (Owner decision 2026-11-21) with the SAME controls as «حجز موعد»: the patient fixed, the current Doctor, date,
 * time, duration, visit reason and Sales notes prefilled — no appointment type (the new appointment keeps the old one's). Saving is the
 * existing reschedule route (If-Match on the old appointment): the old one stays in the history as «أعيدت جدولته» and one new appointment
 * is created; the server refuses a second reschedule of the same appointment, and the button is locked while it is being saved. The time
 * list marks the Doctor's working hours (standing week or a published exception week) and overlaps with OTHER bookings — the appointment
 * being moved is left out of that check; overlaps stay allowed (FR-SCH-004).
 */
export function RescheduleDialog({ appointment: a, busy, error, onSubmit, onClose }: {
  appointment: SalesAppointment;
  busy: boolean;
  error: unknown;
  onSubmit: (body: object) => void;
  onClose: () => void;
}) {
  const { me } = useAuth();
  const zone = me?.clinicTimezone;
  const today = clinicToday(zone);
  const [original] = useState(() => rescheduleDefaults(a, zone));
  const [form, setForm] = useState<RescheduleForm>(original);
  const [problem, setProblem] = useState<string | null>(null);
  const set = <K extends keyof RescheduleForm>(key: K) => (value: RescheduleForm[K]) => {
    setProblem(null);
    setForm((f) => ({ ...f, [key]: value }));
  };
  const day = useDoctorDay(form.doctorId, form.date);
  const slots = day ? { ...day, booked: withoutAppointment(day.booked, a.id) } : null;
  const options = withCurrent(timeOptions(form.date, slots?.ranges ?? [], slots?.booked ?? [], Number(form.duration), zone), form.time);
  const start = combineStart(form.date, form.time);

  function submit(event: FormEvent) {
    event.preventDefault();
    const found = rescheduleProblem(form, original);
    setProblem(found);
    if (found || !start || busy) {
      return;
    }
    onSubmit(rescheduleBody(form, clinicLocalToIso(start, zone)));
  }

  return (
    <Dialog labelledBy="reschedule-title" onClose={onClose} className="reschedule-dialog booking-card" onSubmit={submit}>
      <div className="booking-head">
        <span className="booking-icon" aria-hidden="true">
          <Icon name="calendar" size={20} />
        </span>
        <h2 id="reschedule-title">إعادة جدولة موعد</h2>
      </div>
      <div className="reschedule-current" role="note">
        <span>
          <strong>{a.patient.fullName}</strong>
          <span className="muted"> — <bdi>{a.patient.patientCode}</bdi></span>
          {a.patient.phone && <span className="muted"> — <bdi className="ltr">{a.patient.phone}</bdi></span>}
        </span>
        <span className="muted">
          الموعد الحالي: {formatLongDate(original.date)} — {formatClinicTime(a.startAt, zone)} مع {a.doctor.name} ({durationLabel(a.durationMinutes)})
        </span>
      </div>
      <div className="booking-grid">
        <Field label="الطبيب" field="doctorId" error={error} className="wide">
          <DoctorSelect value={form.doctorId} onChange={set('doctorId')} />
        </Field>
        <Field label="التاريخ" field="startAt" error={error} className="wide">
          <DateField value={form.date} onChange={set('date')} today={today} />
        </Field>
        <div className="field">
          <span>الوقت</span>
          <TimeField value={form.time} onChange={set('time')} options={options} grouped={Boolean(form.doctorId && slots)} />
        </div>
        <Field label="مدة الموعد" field="durationMinutes" error={error}>
          <DurationField value={form.duration} onChange={set('duration')} />
        </Field>
        {form.doctorId && form.date && (
          <div className="slots-hint wide">
            <SlotsHint slots={slots} />
          </div>
        )}
        <Field label="سبب الزيارة (يظهر للطبيب)" field="reason" error={error} className="wide">
          <input value={form.reason} onChange={(e) => set('reason')(e.target.value)} maxLength={500} required />
        </Field>
        <Field label="ملاحظات المبيعات (لا تظهر للطبيب)" field="salesNotes" error={error} className="wide">
          <textarea rows={2} value={form.salesNotes} maxLength={1000} onChange={(e) => set('salesNotes')(e.target.value)} />
        </Field>
        <Field label="سبب إعادة الجدولة *" field="rescheduleReason" error={error} className="wide">
          <input value={form.rescheduleReason} maxLength={500} onChange={(e) => set('rescheduleReason')(e.target.value)}
            placeholder="مثال: طلب المريض تأجيل الموعد" />
        </Field>
      </div>
      {problem && (
        <div className="error" role="alert">
          {problem}
        </div>
      )}
      <ErrorBanner error={error} />
      <div className="actions">
        <button type="submit" disabled={busy}>
          {busy ? 'جارٍ الحفظ…' : 'حفظ الموعد الجديد'}
        </button>
        <button type="button" className="secondary" onClick={onClose} disabled={busy}>
          إلغاء
        </button>
      </div>
      <p className="hint">
        {start ? `الموعد الجديد: ${formatLongDate(form.date)} — ${formatTime12(form.time)}، ${durationLabel(Number(form.duration) || 0)}. ` : ''}
        يبقى الموعد القديم في السجل بحالة «أعيدت جدولته» ويُنشأ موعد جديد مرتبط به. يُسمح بتداخل المواعيد لنفس الطبيب.
      </p>
    </Dialog>
  );
}
