// The day's schedule grouped by Doctor (Owner decision 2026-11-13). Pure functions so the grouping is unit-tested; the appointments
// come from the one appointments API every schedule view uses.
import type { SalesAppointment, SalesDoctorLookupItem } from '../api/task3';

export interface DoctorBoard {
  doctor: { id: string; name: string };
  /** Scheduled, Confirmed, In Treatment and Completed — by start time. */
  active: SalesAppointment[];
  /** Cancelled and No Show — kept at the end, never hidden (history stays visible). */
  closed: SalesAppointment[];
  /** Patients who arrived and are not yet with the Doctor. */
  waiting: number;
}

const closedStatuses = new Set(['Cancelled', 'NoShow']);

/**
 * One board per active Doctor (in the lookup's order), plus a board for any Doctor of the day's appointments who is no longer in the
 * active list (an appointment never disappears). A Rescheduled appointment is shown under its new date only.
 */
export function doctorBoards(doctors: SalesDoctorLookupItem[], appointments: SalesAppointment[]): DoctorBoard[] {
  const visible = appointments.filter((a) => a.status !== 'Rescheduled');
  const known = new Map(doctors.map((d) => [d.id, d.name]));
  for (const a of visible) {
    if (!known.has(a.doctor.id)) {
      known.set(a.doctor.id, a.doctor.name);
    }
  }
  return [...known].map(([id, name]) => {
    const own = visible.filter((a) => a.doctor.id === id).sort((x, y) => x.startAt.localeCompare(y.startAt));
    return {
      doctor: { id, name },
      active: own.filter((a) => !closedStatuses.has(a.status)),
      closed: own.filter((a) => closedStatuses.has(a.status)),
      waiting: own.filter((a) => a.arrivedAt && (a.status === 'Scheduled' || a.status === 'Confirmed')).length,
    };
  });
}

/** The figures of «إدارة اليوم» that come from the day's appointments (arrival is counted from the arrival event, not a status). */
export function dayCounts(appointments: SalesAppointment[]) {
  const live = appointments.filter((a) => a.status !== 'Rescheduled');
  return {
    confirmed: live.filter((a) => a.status === 'Confirmed').length,
    arrived: live.filter((a) => a.arrivedAt !== null).length,
    completed: live.filter((a) => a.status === 'Completed').length,
    waiting: live.filter((a) => a.arrivedAt && (a.status === 'Scheduled' || a.status === 'Confirmed')).length,
  };
}

export interface DoctorTable {
  doctor: { id: string; name: string };
  /** Every appointment of the Doctor on the day, by start time; a moved one stays as history on its old date («أعيدت جدولته»). */
  rows: SalesAppointment[];
  counts: { total: number; confirmed: number; arrived: number; inTreatment: number; completed: number; cancelled: number };
}

/**
 * «مواعيد الأطباء اليوم» on the Sales home (Owner decision 2026-11-14): one table per active Doctor (the lookup's order), Doctors
 * with appointments first, plus any Doctor of the day's appointments who is no longer active (an appointment never disappears). Each
 * table holds only that Doctor's appointments, all of them, ordered by time. Arrival is counted from the arrival event, not a status.
 */
export function doctorTables(doctors: SalesDoctorLookupItem[], appointments: SalesAppointment[]): DoctorTable[] {
  const known = new Map(doctors.map((d) => [d.id, d.name]));
  for (const a of appointments) {
    if (!known.has(a.doctor.id)) {
      known.set(a.doctor.id, a.doctor.name);
    }
  }
  const tables = [...known].map(([id, name], order) => {
    const rows = appointments.filter((a) => a.doctor.id === id).sort((x, y) => x.startAt.localeCompare(y.startAt) || x.id.localeCompare(y.id));
    const live = rows.filter((a) => a.status !== 'Rescheduled');
    return {
      order,
      table: {
        doctor: { id, name },
        rows,
        counts: {
          total: live.length,
          confirmed: live.filter((a) => a.status === 'Confirmed').length,
          arrived: live.filter((a) => a.arrivedAt !== null).length,
          inTreatment: live.filter((a) => a.status === 'InTreatment').length,
          completed: live.filter((a) => a.status === 'Completed').length,
          cancelled: live.filter((a) => a.status === 'Cancelled' || a.status === 'NoShow').length,
        },
      },
    };
  });
  return tables
    .sort((x, y) => Number(x.table.rows.length === 0) - Number(y.table.rows.length === 0) || x.order - y.order)
    .map((t) => t.table);
}
