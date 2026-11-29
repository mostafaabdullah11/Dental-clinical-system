import { useRef, useState, type FormEvent } from 'react';
import { Link, useLocation, useNavigate, useSearchParams } from 'react-router-dom';
import { api } from '../api/client';
import {
  appointmentKindLabels,
  type AppointmentKind, type SalesAppointment,
} from '../api/task3';
import { useAuth } from '../auth/AuthContext';
import { ErrorBanner, Field } from '../components/Form';
import { AppointmentStatusBadge, EmptyState, Loading, PageHeader, Section } from '../components/ui';
import { DoctorSelect, PatientPicker, type PickedPatient } from '../components/Pickers';
import { AppointmentActionButtons, AppointmentActionPanel, hasRowPanel, useAppointmentActions } from '../components/appointments/AppointmentActions';
import { CalendarButton, DateField, DurationField, SlotsHint, TimeField, useDoctorDay } from '../components/BookingControls';
import { Icon } from '../components/ui/Icon';
import { combineStart, durationLabel, durationProblem, formatLongDate, formatTime12, timeOptions, withCurrent } from '../lib/booking';
import { referralReason, referralStart, type ReferralBooking } from '../lib/referrals';
import { BOOKING_NOT_CREATED, bookingStart, leaveBooking } from '../lib/salesPatients';
import { addDays, clinicDayStartIso, clinicLocalToIso, clinicToday, formatClinicTime } from '../lib/time';
import { useLoad } from '../lib/useLoad';
import { useLiveReload } from '../live/LiveReload';

/**
 * FR-SCH-003..007, -010 (Sales / Reception and Manager): the day's appointments, booking with a manually entered
 * duration (overlaps allowed), Confirm / Cancel / No Show, reschedule (a new appointment; history kept) and — Sales only —
 * recording the patient's arrival (an event, never a status).
 */
export function AppointmentsPage() {
  const { me, can } = useAuth();
  const zone = me?.clinicTimezone;
  const [params] = useSearchParams();
  const location = useLocation();
  // Owner decision 2026-11-15: «حجز موعد» on a Doctor referral opens this form with the referred patient chosen and the referral shown.
  const referral = referralStart(params.get('patientId'), location.state);
  const start = referral ? { patient: referral.patient, handOff: false } : bookingStart(params.get('patientId'), location.state);
  const [day, setDay] = useState(() => clinicToday(zone));
  const [doctorFilter, setDoctorFilter] = useState('');
  const from = clinicDayStartIso(day, zone);
  const to = clinicDayStartIso(addDays(day, 1), zone);
  const listUrl = `/api/sales/appointments?from=${encodeURIComponent(from)}&to=${encodeURIComponent(to)}${doctorFilter ? `&doctorId=${doctorFilter}` : ''}`;
  const { data, error, reload } = useLoad<SalesAppointment[]>(listUrl);
  // Owner decision 2026-11-21: a booking, reschedule, arrival or status change made elsewhere shows without a refresh (the list only).
  useLiveReload(() => void reload());

  return (
    <>
      <PageHeader title="المواعيد" lead="حجز المواعيد ومتابعة اليوم: التأكيد، تسجيل الحضور، الإلغاء وإعادة الجدولة." />
      {can('Scheduling.Appointments.Book') && (
        <BookingForm key={start.patient?.id ?? 'none'} initialPatient={start.patient} handOff={start.handOff} referral={referral} onBooked={() => void reload()} />
      )}
      <ErrorBanner error={error} />
      <Section
        title="جدول المواعيد"
        sub={data ? `${data.length} موعد` : undefined}
        actions={
          <div className="schedule-filters">
            <div className="day-nav" role="group" aria-label="اليوم">
              <button type="button" className="secondary icon-button" aria-label="اليوم السابق" onClick={() => setDay(addDays(day, -1))}>
                ›
              </button>
              <CalendarButton value={day} onChange={setDay} placeholder="اختر اليوم" label="اختر اليوم" className="day-current" />
              <button type="button" className="secondary icon-button" aria-label="اليوم التالي" onClick={() => setDay(addDays(day, 1))}>
                ‹
              </button>
              {day !== clinicToday(zone) && (
                <button type="button" className="ghost" onClick={() => setDay(clinicToday(zone))}>
                  اليوم
                </button>
              )}
            </div>
            <label className="field doctor-filter">
              <span>الطبيب</span>
              <DoctorSelect value={doctorFilter} onChange={setDoctorFilter} required={false} />
            </label>
          </div>
        }
      >
        {!data && !error ? (
          <Loading />
        ) : data && data.length === 0 ? (
          <EmptyState title="لا توجد مواعيد في هذا اليوم" hint={doctorFilter ? 'جرّب إزالة فلتر الطبيب أو اختيار يوم آخر.' : 'اختر يوماً آخر من الأسهم أو التقويم.'} icon="calendar" />
        ) : (
          <table className="appointments-table">
            <thead>
              <tr>
                <th>الوقت</th>
                <th>المريض</th>
                <th>الطبيب</th>
                <th>السبب</th>
                <th>النوع</th>
                <th>الحالة</th>
                <th>الحضور</th>
                <th></th>
              </tr>
            </thead>
            <tbody>
              {data?.map((a) => (
                <AppointmentRow key={a.id} appointment={a} onChanged={() => void reload()} />
              ))}
            </tbody>
          </table>
        )}
      </Section>
    </>
  );
}

function AppointmentRow({ appointment: a, onChanged }: { appointment: SalesAppointment; onChanged: () => void }) {
  const { me } = useAuth();
  const zone = me?.clinicTimezone;
  const actions = useAppointmentActions(a, onChanged);

  return (
    <>
      <tr>
        <td className="time-cell" data-label="الوقت">
          <strong>{formatClinicTime(a.startAt, zone)}</strong>
          <small>{a.durationMinutes} دقيقة</small>
        </td>
        <td className="patient-cell" data-label="المريض">
          <Link to={`/patients/${a.patient.id}`}>{a.patient.fullName}</Link>
          <small>
            {a.patient.patientCode}
            {a.patient.phone && (
              <>
                {' · '}
                <span className="ltr">{a.patient.phone}</span>
              </>
            )}
          </small>
        </td>
        <td className="nowrap" data-label="الطبيب">{a.doctor.name}</td>
        <td data-label="السبب">
          {a.reason}
          {a.salesNotes && <div className="hint">ملاحظات: {a.salesNotes}</div>}
        </td>
        <td data-label="النوع">{appointmentKindLabels[a.kind]}</td>
        <td data-label="الحالة">
          <AppointmentStatusBadge status={a.status} />
          {a.previousAppointmentId && <div className="hint">بديل لموعد سابق</div>}
        </td>
        <td className="nowrap" data-label="الحضور">{a.arrivedAt ? <span className="badge tone-info">حضر {formatClinicTime(a.arrivedAt, zone)}</span> : '—'}</td>
        <td className="actions">
          <AppointmentActionButtons appointment={a} actions={actions} />
        </td>
      </tr>
      {hasRowPanel(actions) && (
        <tr>
          <td colSpan={8} className="row-panel">
            <AppointmentActionPanel appointment={a} actions={actions} />
          </td>
        </tr>
      )}
    </>
  );
}

/**
 * The one booking form. Opened from «حفظ وحجز موعد» (handOff) it starts with the patient just registered; leaving it or a refused
 * booking never touches that patient, and retrying only books (the patient is not registered again). Owner decision 2026-11-05 (UI only):
 * the start is chosen as a date and a time and joined into the same clinic-local value as before; the duration keeps the 1–480 rule.
 */
function BookingForm({ initialPatient, handOff, referral, onBooked }: {
  initialPatient: PickedPatient | null;
  handOff: boolean;
  referral: ReferralBooking | null;
  onBooked: () => void;
}) {
  const { me } = useAuth();
  const navigate = useNavigate();
  const zone = me?.clinicTimezone;
  const today = clinicToday(zone);
  const [patient, setPatient] = useState<PickedPatient | null>(initialPatient);
  const [bookedFor, setBookedFor] = useState<PickedPatient | null>(null);
  const [doctorId, setDoctorId] = useState('');
  const [date, setDate] = useState('');
  const [time, setTime] = useState('');
  const [duration, setDuration] = useState('30');
  const [reason, setReason] = useState(() => (referral ? referralReason(referral) : ''));
  const [salesNotes, setSalesNotes] = useState('');
  const [busy, setBusy] = useState(false);
  const sending = useRef(false);
  const [error, setError] = useState<unknown>(null);
  const [missing, setMissing] = useState<string | null>(null);
  const [done, setDone] = useState('');
  const searchUrl = me?.role === 'MANAGER' ? '/api/manager/patients/search' : '/api/sales/patients/search';
  const slots = useDoctorDay(doctorId, date);
  const options = withCurrent(timeOptions(date, slots?.ranges ?? [], slots?.booked ?? [], Number(duration), zone), time);
  const start = combineStart(date, time);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    setDone('');
    setMissing(!date ? 'اختر تاريخ الموعد.' : !time ? 'اختر وقت الموعد.' : durationProblem(duration));
    if (!start || durationProblem(duration) || sending.current) {
      return;
    }
    // One booking per click: a second click while the first is on its way books nothing (no duplicate appointment).
    sending.current = true;
    setBusy(true);
    try {
      await api.post('/api/sales/appointments', {
        patientId: patient?.id,
        doctorId,
        startAt: clinicLocalToIso(start, zone),
        durationMinutes: duration ? Number(duration) : null,
        reason,
        salesNotes: salesNotes.trim() || null,
        // Owner decision 2026-11-15: no appointment-type field — every booking from this form is a regular appointment (the API's own
        // default). Implant follow-ups are booked by the Doctor from the Visit; a rescheduled appointment keeps its original type.
        kind: 'Standard' satisfies AppointmentKind,
      });
      setDone('تم حجز الموعد.');
      setBookedFor(patient);
      setReason('');
      setSalesNotes('');
      onBooked();
    } catch (e) {
      setError(e);
    } finally {
      sending.current = false;
      setBusy(false);
    }
  }

  return (
    <form className="card booking-card" onSubmit={(e) => void submit(e)}>
      <div className="booking-head">
        <span className="booking-icon" aria-hidden="true">
          <Icon name="calendar" size={20} />
        </span>
        <h2>حجز موعد</h2>
      </div>
      {handOff && initialPatient && !bookedFor && (
        <div className="handoff-note" role="status">
          <span>
            تم حفظ المريض «{initialPatient.fullName}» برقم الملف {initialPatient.patientCode}. اختر الطبيب والموعد لإكمال الحجز، أو اترك الحجز لوقت
            لاحق.
          </span>
          <button type="button" className="secondary" onClick={() => {
            const next = leaveBooking(initialPatient);
            navigate(next.to, { state: next.state });
          }}>
            إلغاء الحجز
          </button>
        </div>
      )}
      {referral && (
        <div className="referral-note" role="note">
          <Icon name="refer" size={18} />
          <span>
            حجز من تحويل <strong>{referral.doctorName}</strong> — الجهة: <strong>{referral.destination}</strong> — السبب: {referral.reason}
            {referral.instructions ? ` — تعليمات المتابعة: ${referral.instructions}` : ''}. اختر الطبيب المناسب للخدمة المطلوبة.
          </span>
          <Link to="/referrals">العودة إلى التحويلات</Link>
        </div>
      )}
      <div className="booking-grid">
        <Field label="المريض" field="patientId" error={error} className="wide">
          <PatientPicker searchUrl={searchUrl} value={patient} onChange={setPatient} />
        </Field>
        <Field label="الطبيب" field="doctorId" error={error} className="wide">
          <DoctorSelect value={doctorId} onChange={setDoctorId} />
        </Field>
        <Field label="التاريخ" field="startAt" error={error} className="wide">
          <DateField value={date} onChange={setDate} today={today} />
        </Field>
        <div className="field">
          <span>الوقت</span>
          <TimeField value={time} onChange={setTime} options={options} grouped={Boolean(doctorId && slots)} />
        </div>
        <Field label="مدة الموعد" field="durationMinutes" error={error}>
          <DurationField value={duration} onChange={setDuration} />
        </Field>
        {doctorId && date && (
          <div className="slots-hint wide">
            <SlotsHint slots={slots} />
          </div>
        )}
        <Field label="سبب الزيارة (يظهر للطبيب)" field="reason" error={error} className="wide">
          <input value={reason} onChange={(e) => setReason(e.target.value)} required placeholder="مثال: كشف أول، متابعة علاج عصب" />
        </Field>
        <Field label="ملاحظات المبيعات (لا تظهر للطبيب)" field="salesNotes" error={error} className="wide">
          <textarea rows={2} value={salesNotes} onChange={(e) => setSalesNotes(e.target.value)} />
        </Field>
      </div>
      {missing && (
        <div className="error" role="alert">
          {missing}
        </div>
      )}
      <ErrorBanner error={error} />
      {handOff && error !== null && <p className="hint">{BOOKING_NOT_CREATED} بعد. صحّح بيانات الموعد ثم أعد المحاولة؛ لن يُسجَّل المريض مرة أخرى.</p>}
      {done && (
        <div className="ok">
          {done}
          {bookedFor && (
            <>
              {' '}
              <Link to={`/patients/${bookedFor.id}`}>فتح ملف المريض</Link>
            </>
          )}
        </div>
      )}
      <div className="form-actions booking-actions">
        <button type="submit" disabled={!patient || busy}>
          {busy ? 'جارٍ الحجز…' : 'حجز الموعد'}
        </button>
        <p className="hint">
          {start ? `الموعد: ${formatLongDate(date)} — ${formatTime12(time)}، ${durationLabel(Number(duration) || 0)}. ` : ''}
          يُسمح بتداخل المواعيد لنفس الطبيب. الحجز لا يتطلب استكمال التاريخ المرضي.
        </p>
      </div>
    </form>
  );
}
