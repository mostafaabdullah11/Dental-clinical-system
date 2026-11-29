import { Fragment } from 'react';
import { Link } from 'react-router-dom';
import { appointmentStatusLabels, isOpenAppointment, type SalesAppointment, type SalesDoctorLookupItem } from '../../api/task3';
import { useAuth } from '../../auth/AuthContext';
import { formatDisplayDate, weekdayName } from '../../lib/calendar';
import { doctorTables, type DoctorTable } from '../../lib/schedule';
import { formatClinicTime } from '../../lib/time';
import { AppointmentActionButtons, AppointmentActionPanel, hasRowPanel, useAppointmentActions } from '../appointments/AppointmentActions';
import { EmptyState } from '../ui';
import { Icon } from '../ui/Icon';

/**
 * «مواعيد الأطباء اليوم» (Owner decision 2026-11-14, after the clinic's own per-Doctor Excel sheets): one table per active Doctor for
 * the day chosen in the Daily Sheet, every appointment by time — time, patient, phone, reason, Sales employee, status and the arrival
 * (an event shown beside the status, never a status). Actions are the existing ones (confirm, arrival, reschedule, cancel, no-show)
 * under the existing permissions; the data is the one appointments API every schedule view reads.
 */
export function DoctorDayTables({ day, isToday, appointments, doctors, onChanged }: {
  day: string;
  isToday: boolean;
  appointments: SalesAppointment[];
  doctors: SalesDoctorLookupItem[];
  onChanged: () => void;
}) {
  const { can } = useAuth();
  const tables = doctorTables(doctors, appointments);
  const busy = tables.filter((t) => t.rows.length > 0);
  const free = tables.filter((t) => t.rows.length === 0);
  const total = busy.reduce((sum, t) => sum + t.counts.total, 0);

  return (
    <section className="section doctor-tables-section" id="today" aria-labelledby="doctor-tables-title">
      <header>
        <div className="sheet-section-title">
          <span className="sheet-section-icon" aria-hidden="true">
            <Icon name="calendar" size={22} />
          </span>
          <div>
            <h2 id="doctor-tables-title">{isToday ? 'مواعيد الأطباء اليوم' : 'مواعيد الأطباء'}</h2>
            <span className="sub">
              {weekdayName(day)} {formatDisplayDate(day)} — {total} موعد عند {busy.length} {busy.length === 1 ? 'طبيب' : 'أطباء'}. يتغير التاريخ من أعلى الديلي شيت.
            </span>
          </div>
        </div>
        {can('Scheduling.Appointments.Book') && (
          <Link to="/appointments" className="button secondary">
            <Icon name="plus" size={16} /> حجز موعد
          </Link>
        )}
      </header>
      <div className="doctor-tables">
        {busy.length === 0 && <EmptyState title="لا توجد مواعيد في هذا اليوم" icon="calendar" />}
        {busy.map((t) => (
          <DoctorTableCard key={t.doctor.id} table={t} isToday={isToday} onChanged={onChanged} />
        ))}
        {free.length > 0 && (
          <p className="doctors-free">
            <Icon name="stethoscope" size={16} /> بلا مواعيد في هذا اليوم: {free.map((t) => t.doctor.name).join(' · ')}
          </p>
        )}
      </div>
    </section>
  );
}

function DoctorTableCard({ table: t, isToday, onChanged }: { table: DoctorTable; isToday: boolean; onChanged: () => void }) {
  const c = t.counts;
  return (
    <article className="doctor-table-card" aria-label={`مواعيد ${t.doctor.name}`}>
      <header className="doctor-table-head">
        <span className="doctor-avatar" aria-hidden="true">{t.doctor.name.replace(/^د\.?\s*/, '').trim().charAt(0)}</span>
        <h3>{t.doctor.name}</h3>
        <span className="doctor-table-count">{c.total} موعد</span>
        <span className="doctor-table-chips">
          {c.confirmed > 0 && <span className="appt-status" data-status="Confirmed">{c.confirmed} مؤكد</span>}
          {c.arrived > 0 && <span className="arrival-chip">{c.arrived} حضر</span>}
          {c.inTreatment > 0 && <span className="appt-status" data-status="InTreatment">{c.inTreatment} قيد العلاج</span>}
          {c.completed > 0 && <span className="appt-status" data-status="Completed">{c.completed} مكتمل</span>}
          {c.cancelled > 0 && <span className="appt-status" data-status="Cancelled">{c.cancelled} ملغي / لم يحضر</span>}
        </span>
      </header>
      <div className="table-scroll">
        <table className="doctor-day-table">
          <thead>
            <tr>
              <th>الوقت</th>
              <th>المريض</th>
              <th>رقم الهاتف</th>
              <th>سبب الزيارة</th>
              <th>السيلز</th>
              <th>الحالة</th>
              <th className="actions-head">إجراءات</th>
            </tr>
          </thead>
          <tbody>
            {t.rows.map((a) => (
              <DoctorTableRow key={a.id} appointment={a} isToday={isToday} onChanged={onChanged} />
            ))}
          </tbody>
        </table>
      </div>
    </article>
  );
}

function DoctorTableRow({ appointment: a, isToday, onChanged }: { appointment: SalesAppointment; isToday: boolean; onChanged: () => void }) {
  const { me } = useAuth();
  const zone = me?.clinicTimezone;
  const actions = useAppointmentActions(a, onChanged);
  const waiting = a.arrivedAt !== null && isOpenAppointment(a.status);
  return (
    <Fragment>
      <tr className={`appt-row${waiting ? ' waiting' : ''}`} data-status={a.status}>
        <td data-label="الوقت" className="appt-time">
          <strong>{formatClinicTime(a.startAt, zone)}</strong>
          <small>{a.durationMinutes} د</small>
        </td>
        <td data-label="المريض">
          <Link to={`/patients/${a.patient.id}`} className="sheet-name">{a.patient.fullName}</Link>
          <small className="appt-code">{a.patient.patientCode}</small>
        </td>
        <td data-label="رقم الهاتف" className="ltr phone-number">{a.patient.phone ?? '—'}</td>
        <td data-label="سبب الزيارة" className="appt-reason">
          {a.reason}
          {a.salesNotes && <small className="hint">{a.salesNotes}</small>}
        </td>
        <td data-label="السيلز">{a.salesName ?? <span className="muted">—</span>}</td>
        <td data-label="الحالة" className="appt-state">
          <span className="appt-status" data-status={a.status}>{appointmentStatusLabels[a.status] ?? a.status}</span>
          {a.arrivedAt && <span className="arrival-chip">حضر {formatClinicTime(a.arrivedAt, zone)}</span>}
        </td>
        <td className="appt-actions-cell">
          <div className="appt-actions">
            <AppointmentActionButtons appointment={a} actions={actions} arrivalToday={isToday} compact />
          </div>
        </td>
      </tr>
      {hasRowPanel(actions) && (
        <tr className="appt-panel-row">
          <td colSpan={7} className="row-panel">
            <AppointmentActionPanel appointment={a} actions={actions} />
          </td>
        </tr>
      )}
    </Fragment>
  );
}
