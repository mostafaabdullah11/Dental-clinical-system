import { useState } from 'react';
import { Link } from 'react-router-dom';
import { api } from '../api/client';
import { type DoctorSchedule } from '../api/task3';
import { useAuth } from '../auth/AuthContext';
import { ErrorBanner } from '../components/Form';
import { AppointmentStatusBadge, Badge, EmptyState, LoadError, Loading, PageHeader, Section } from '../components/ui';
import { formatAge } from '../lib/patients';
import { weekdayLabels, weekdayOrder } from '../lib/procedures';
import { addDays, clinicLocalToIso, clinicToday, formatClinicTime, formatDate, isoToClinicLocal } from '../lib/time';
import { useLoad } from '../lib/useLoad';
import { useDoctorLive } from '../live/DoctorLive';

/** FR-SCH-011 (Doctor): today's arrived patients, live from the Reception handoff, and starting the Visit from it. */
export function DoctorQueuePage() {
  const { me } = useAuth();
  const live = useDoctorLive();
  const [error, setError] = useState<unknown>(null);
  const zone = me?.clinicTimezone;
  const queue = live?.today?.queue;

  async function start(patientId: string, appointmentId: string) {
    setError(null);
    try {
      await live?.startVisit(patientId, appointmentId);
    } catch (e) {
      setError(e);
      void live?.refresh();
    }
  }

  return (
    <>
      <PageHeader title="قائمة الانتظار" lead="المرضى الذين سجّل الاستقبال حضورهم اليوم، بترتيب الوصول. تتحدث القائمة تلقائياً." />
      <ErrorBanner error={error} />
      {!queue ? (
        <Loading />
      ) : queue.length === 0 ? (
        <Section title="لا أحد في الانتظار">
          <EmptyState title="لا يوجد مرضى في الانتظار" hint="سيظهر المريض هنا فور تسجيل حضوره." icon="queue" brand />
        </Section>
      ) : (
        <ul className="waiting-list">
          {queue.map((q, index) => (
            <li key={q.appointmentId} className="waiting-card">
              <span className="waiting-order">{index + 1}</span>
              <div className="waiting-main">
                <Link to={`/patients/${q.patient.id}`} className="waiting-name">
                  {q.patient.fullName}
                </Link>
                <span className="muted">
                  {q.patient.patientCode} · {formatAge(q.patient.ageDisplay)}
                </span>
                {q.reason && <span className="waiting-reason">{q.reason}</span>}
              </div>
              <div className="waiting-times">
                <span>
                  الموعد <strong className="time-cell">{formatClinicTime(q.startAt, zone)}</strong> ({q.durationMinutes} دقيقة)
                </span>
                <span>
                  وصل <strong className="time-cell">{formatClinicTime(q.arrivedAt, zone)}</strong>
                </span>
              </div>
              <div className="actions">
                <button type="button" onClick={() => void start(q.patient.id, q.appointmentId)}>
                  بدء الكشف
                </button>
                <Link className="button secondary" to={`/patients/${q.patient.id}`}>
                  ملف المريض
                </Link>
              </div>
            </li>
          ))}
        </ul>
      )}
    </>
  );
}

/**
 * «جدولي» — read-only (Owner decision 2026-10-31): the working hours the Manager defined and the week's own appointments. The
 * Doctor never edits working days or hours; only a follow-up the Doctor booked can be moved (FR-SCH-008).
 */
export function DoctorSchedulePage() {
  const { me } = useAuth();
  const zone = me?.clinicTimezone;
  const [weekStart, setWeekStart] = useState(() => clinicToday(zone));
  const { data, error, reload } = useLoad<DoctorSchedule>(`/api/doctor/schedule?weekStart=${weekStart}`);
  const days = Array.from({ length: 7 }, (_, i) => addDays(weekStart, i));
  const today = clinicToday(zone);

  return (
    <>
      <PageHeader title="جدولي" lead="ساعات العمل يحددها المدير. هذه الصفحة للعرض فقط." />
      {error ? <LoadError error={error} /> : null}
      {!data && !error && <Loading />}
      {data && (
        <>
          <Section title="ساعات العمل الأسبوعية" sub="كما حددها المدير">
            {data.workingHours.length === 0 ? (
              <p className="body-pad hint">لم يحدد المدير ساعات عمل أسبوعية بعد.</p>
            ) : (
              <ul className="week-hours">
                {weekdayOrder.map((d) => {
                  const ranges = data.workingHours.filter((h) => h.weekday === d);
                  return (
                    <li key={d} className={ranges.length ? 'on' : 'off'}>
                      <strong>{weekdayLabels[d]}</strong>
                      {ranges.length ? <TimeRanges ranges={ranges} /> : <span>إجازة</span>}
                    </li>
                  );
                })}
              </ul>
            )}
          </Section>

          <div className="week-nav">
            <button type="button" className="secondary" onClick={() => setWeekStart(addDays(weekStart, -7))}>
              الأسبوع السابق
            </button>
            <input type="date" value={weekStart} onChange={(e) => e.target.value && setWeekStart(e.target.value)} aria-label="بداية الأسبوع" />
            <button type="button" className="secondary" onClick={() => setWeekStart(addDays(weekStart, 7))}>
              الأسبوع التالي
            </button>
            <button type="button" className="ghost" onClick={() => setWeekStart(today)}>
              اليوم
            </button>
          </div>

          <div className="week-days">
            {days.map((d) => {
              const ranges = data.ranges.filter((r) => r.date === d);
              const appointments = data.appointments.filter((a) => isoToClinicLocal(a.startAt, zone).slice(0, 10) === d);
              return (
                <section className={`day-card${d === today ? ' today' : ''}`} key={d}>
                  <header>
                    <strong>{formatDate(d)}</strong>
                    <span className="hint">{ranges.length ? <TimeRanges ranges={ranges} /> : 'لا ساعات عمل'}</span>
                  </header>
                  {appointments.length === 0 ? (
                    <p className="hint">لا مواعيد.</p>
                  ) : (
                    <ul className="day-appointments">
                      {appointments.map((a) => (
                        <li key={a.id}>
                          <span className="time-cell">{formatClinicTime(a.startAt, zone)}</span>
                          <span className="grow">
                            <Link to={`/patients/${a.patient.id}`}>{a.patient.fullName}</Link>
                            <span className="hint"> · {a.durationMinutes} د · {a.reason}</span>
                          </span>
                          <AppointmentStatusBadge status={a.status} />
                          {a.arrivedAt && (a.status === 'Scheduled' || a.status === 'Confirmed') && <Badge tone="info">وصل</Badge>}
                          {a.canReschedule && <DoctorReschedule id={a.id} version={a.version} duration={a.durationMinutes} onDone={() => void reload()} />}
                        </li>
                      ))}
                    </ul>
                  )}
                </section>
              );
            })}
          </div>
        </>
      )}
    </>
  );
}

/** Each range is one left-to-right unit («09:00 – 13:00») so the RTL page never reorders the times. */
function TimeRanges({ ranges }: { ranges: { start: string; end: string }[] }) {
  return (
    <span className="time-ranges">
      {ranges.map((r) => (
        <span key={r.start} className="ltr time-range">
          {r.start.slice(0, 5)} – {r.end.slice(0, 5)}
        </span>
      ))}
    </span>
  );
}

/** FR-SCH-008: moving a follow-up the Doctor booked (never the working schedule). */
function DoctorReschedule({ id, version, duration, onDone }: { id: string; version: string; duration: number; onDone: () => void }) {
  const { me } = useAuth();
  const [open, setOpen] = useState(false);
  const [start, setStart] = useState('');
  const [minutes, setMinutes] = useState(String(duration));
  const [reason, setReason] = useState('');
  const [error, setError] = useState<unknown>(null);

  if (!open) {
    return (
      <button type="button" className="link" onClick={() => setOpen(true)}>
        نقل موعد المتابعة
      </button>
    );
  }

  async function save() {
    setError(null);
    try {
      await api.post(`/api/doctor/appointments/${id}/reschedule`,
        { startAt: clinicLocalToIso(start, me?.clinicTimezone), durationMinutes: Number(minutes), rescheduleReason: reason }, version);
      setOpen(false);
      onDone();
    } catch (e) {
      setError(e);
    }
  }

  return (
    <div className="inline wrap reschedule">
      <input type="datetime-local" value={start} onChange={(e) => setStart(e.target.value)} aria-label="الموعد الجديد" />
      <input type="number" min={1} max={480} value={minutes} onChange={(e) => setMinutes(e.target.value)} aria-label="المدة بالدقائق" className="short" />
      <input value={reason} onChange={(e) => setReason(e.target.value)} placeholder="سبب النقل" />
      <button type="button" onClick={() => void save()} disabled={!start || !reason.trim()}>
        حفظ
      </button>
      <button type="button" className="ghost" onClick={() => setOpen(false)}>
        إلغاء
      </button>
      <ErrorBanner error={error} />
    </div>
  );
}
