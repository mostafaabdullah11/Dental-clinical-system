import { useState } from 'react';
import { Link } from 'react-router-dom';
import { api } from '../../api/client';
import { appointmentStatusLabels, type SalesAppointment, type SalesDoctorLookupItem } from '../../api/task3';
import { useAuth } from '../../auth/AuthContext';
import { doctorBoards } from '../../lib/schedule';
import { formatClinicTime } from '../../lib/time';
import { ErrorBanner } from '../Form';
import { appointmentTone, Badge, EmptyState } from '../ui';
import { Icon } from '../ui/Icon';

/**
 * The day's appointments as one card per active Doctor (Owner decision 2026-11-13) — the same appointments, statuses and arrivals as
 * every other schedule view. Quick actions use the existing rules: confirm a booked appointment, record the patient's arrival (Sales /
 * Reception, today only), open the patient. Arrival is an event (its time), never a status.
 */
export function DoctorBoards({ appointments, doctors, isToday, onChanged }: {
  appointments: SalesAppointment[];
  doctors: SalesDoctorLookupItem[];
  isToday: boolean;
  onChanged: () => void;
}) {
  const { me, can } = useAuth();
  const zone = me?.clinicTimezone;
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const boards = doctorBoards(doctors, appointments);

  async function run(id: string, action: () => Promise<unknown>) {
    setError(null);
    setBusy(id);
    try {
      await action();
      onChanged();
    } catch (e) {
      setError(e);
    } finally {
      setBusy(null);
    }
  }

  if (boards.length === 0) {
    return <EmptyState title="لا يوجد أطباء نشطون" icon="stethoscope" />;
  }

  return (
    <>
      <ErrorBanner error={error} />
      <div className="doctor-boards">
        {boards.map((board) => (
          <article key={board.doctor.id} className="doctor-board">
            <header>
              <span className="doctor-avatar" aria-hidden="true">{board.doctor.name.replace(/^د\.?\s*/, '').trim().charAt(0)}</span>
              <div>
                <h3>{board.doctor.name}</h3>
                <span className="muted">
                  {board.active.length} موعد{board.waiting > 0 ? ` · ${board.waiting} في الانتظار` : ''}
                </span>
              </div>
            </header>
            {board.active.length === 0 && board.closed.length === 0 ? (
              <p className="board-empty">لا مواعيد في هذا اليوم.</p>
            ) : (
              <ol className="board-list">
                {[...board.active, ...board.closed].map((a) => {
                  const open = a.status === 'Scheduled' || a.status === 'Confirmed';
                  return (
                    <li key={a.id} className={`board-item status-${a.status}${a.arrivedAt && open ? ' arrived' : ''}`}>
                      <span className="board-time">
                        {formatClinicTime(a.startAt, zone)}
                        <small>{a.durationMinutes} د</small>
                      </span>
                      <span className="board-body">
                        <Link to={`/patients/${a.patient.id}`} className="board-patient">{a.patient.fullName}</Link>
                        <span className="row-note">{a.reason}{a.kind === 'ImplantFollowUp' ? ' · متابعة زراعة' : ''}</span>
                        <span className="board-badges">
                          <Badge tone={appointmentTone(a.status)}>{appointmentStatusLabels[a.status]}</Badge>
                          {a.arrivedAt && <Badge tone="success">وصل {formatClinicTime(a.arrivedAt, zone)}</Badge>}
                        </span>
                      </span>
                      <span className="board-actions">
                        {a.status === 'Scheduled' && can('Scheduling.Appointments.UpdateStatus') && (
                          <button type="button" className="secondary" disabled={busy === a.id}
                            onClick={() => void run(a.id, () => api.post(`/api/sales/appointments/${a.id}/status`, { status: 'Confirmed', reason: null }, a.version))}>
                            <Icon name="check" size={14} /> تأكيد
                          </button>
                        )}
                        {open && isToday && !a.arrivedAt && can('Scheduling.Arrival.Record') && (
                          <button type="button" disabled={busy === a.id} onClick={() => void run(a.id, () => api.post(`/api/sales/appointments/${a.id}/arrival`))}>
                            <Icon name="userCheck" size={14} /> وصل
                          </button>
                        )}
                      </span>
                    </li>
                  );
                })}
              </ol>
            )}
          </article>
        ))}
      </div>
    </>
  );
}
