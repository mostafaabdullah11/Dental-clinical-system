import { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { appointmentKindLabels, type DoctorAppointment } from '../../api/task3';
import { useAuth } from '../../auth/AuthContext';
import { ErrorBanner } from '../../components/Form';
import { AppointmentStatusBadge, Badge, EmptyState, Loading, PageHeader, Section, StatCard } from '../../components/ui';
import { type DoctorKpi, doctorKpis, upcomingAppointments } from '../../lib/doctorDay';
import { formatAge } from '../../lib/patients';
import { addDays, clinicToday, formatClinicTime, formatDate, isoToClinicLocal } from '../../lib/time';
import { useLoad } from '../../lib/useLoad';
import { useDoctorLive } from '../../live/DoctorLive';

const kpiIcons: Record<DoctorKpi['key'], 'queue' | 'check' | 'calendar'> = { waiting: 'queue', confirmed: 'calendar', completed: 'check' };

/**
 * The Doctor's start page (Owner decision 2026-10-31): exactly three live figures, the patients waiting now (main section), the
 * next few appointments and today's table. Navigation lives in the sidebar only. Every figure comes from the Doctor's own day
 * (live stream) and own appointments; no contact, CRM or Original Sales data reaches this page.
 */
export function DoctorHome() {
  const { me } = useAuth();
  const live = useDoctorLive();
  const zone = me?.clinicTimezone;
  const today = clinicToday(zone);
  const [now] = useState(() => new Date().toISOString());
  const later = useLoad<DoctorAppointment[]>(`/api/doctor/appointments?from=${encodeURIComponent(now)}&to=${encodeURIComponent(`${addDays(today, 15)}T00:00:00Z`)}`);
  const [error, setError] = useState<unknown>(null);

  const day = live?.today ?? null;
  const upcoming = useMemo(() => {
    const merged = new Map<string, DoctorAppointment>();
    [...(later.data ?? []), ...(day?.appointments ?? [])].forEach((a) => merged.set(a.id, a));
    return upcomingAppointments([...merged.values()], now);
  }, [later.data, day, now]);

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
      <PageHeader title={`أهلاً، ${me?.displayName ?? ''}`} lead={formatDate(today)} />
      {!day ? (
        <Loading />
      ) : (
        <>
          <div className="grid cols-3">
            {doctorKpis(day).map((k) => (
              <StatCard key={k.key} label={k.label} value={k.value} icon={kpiIcons[k.key]}
                tone={k.key === 'waiting' && k.value > 0 ? 'warning' : k.key === 'completed' && k.value > 0 ? 'success' : undefined} />
            ))}
          </div>

          <Section title="المرضى في الانتظار" sub="سجّل الاستقبال حضورهم — يتحدث تلقائياً">
            <ErrorBanner error={error} />
            {day.queue.length === 0 ? (
              <EmptyState title="لا يوجد مرضى في الانتظار الآن" hint="سيظهر المريض هنا فور تسجيل الاستقبال لحضوره." icon="queue" brand />
            ) : (
              <ul className="waiting-list">
                {day.queue.map((q) => (
                  <li key={q.appointmentId} className="waiting-card">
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
                        الموعد <strong className="time-cell">{formatClinicTime(q.startAt, zone)}</strong>
                      </span>
                      <span>
                        وصل <strong className="time-cell">{formatClinicTime(q.arrivedAt, zone)}</strong>
                      </span>
                    </div>
                    <button type="button" onClick={() => void start(q.patient.id, q.appointmentId)}>
                      بدء الكشف
                    </button>
                  </li>
                ))}
              </ul>
            )}
          </Section>

          <div className="grid cols-2 align-start">
            <Section title="المواعيد القادمة" sub="أقرب المواعيد المؤكدة والمحجوزة">
              {upcoming.length === 0 ? (
                <EmptyState title="لا توجد مواعيد قادمة" icon="calendar" />
              ) : (
                <table className="compact">
                  <tbody>
                    {upcoming.map((a) => (
                      <tr key={a.id}>
                        <td className="time-cell">
                          {isoToClinicLocal(a.startAt, zone).slice(0, 10) === today ? 'اليوم' : formatDate(isoToClinicLocal(a.startAt, zone).slice(0, 10))}{' '}
                          {formatClinicTime(a.startAt, zone)}
                        </td>
                        <td>
                          <Link to={`/patients/${a.patient.id}`}>{a.patient.fullName}</Link>
                          <div className="hint">{a.reason || appointmentKindLabels[a.kind]}</div>
                        </td>
                        <td>
                          <AppointmentStatusBadge status={a.status} />
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </Section>

            <Section title="جدول اليوم" sub={`${day.appointments.length} موعد`}>
              {day.appointments.length === 0 ? (
                <EmptyState title="لا توجد مواعيد اليوم" icon="calendar" />
              ) : (
                <table className="compact">
                  <tbody>
                    {day.appointments.map((a) => (
                      <tr key={a.id}>
                        <td className="time-cell">{formatClinicTime(a.startAt, zone)}</td>
                        <td>
                          <Link to={`/patients/${a.patient.id}`}>{a.patient.fullName}</Link>
                          <div className="hint">{a.reason}</div>
                        </td>
                        <td>
                          <AppointmentStatusBadge status={a.status} />
                          {a.arrivedAt && a.status !== 'Completed' && a.status !== 'InTreatment' && <Badge tone="info">وصل</Badge>}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </Section>
          </div>
        </>
      )}
    </>
  );
}
