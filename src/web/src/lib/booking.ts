// The booking form's date / time / duration controls (Owner decision 2026-11-05, UI only). Pure functions (no React, no network) so the
// behaviour is unit-tested. They only present choices: the start still travels as the same clinic-local "YYYY-MM-DDTHH:mm" turned into
// an ISO instant, the duration as minutes 1–480, and the server's booking rules decide (overlaps stay allowed, FR-SCH-004).
import { isoToClinicLocal } from './time.ts';

export const TIME_STEP_MINUTES = 5;
export const DURATION_MIN = 1;
export const DURATION_MAX = 480;
export const DURATION_PRESETS = [15, 20, 30, 45, 60, 90, 120] as const;

/** The existing booking value: date and time joined exactly as the former datetime-local input produced it. */
export function combineStart(date: string, time: string): string | null {
  return date && time ? `${date}T${time}` : null;
}

export function splitStart(local: string): { date: string; time: string } {
  const [date = '', time = ''] = local.split('T');
  return { date, time: time.slice(0, 5) };
}

const toMinutes = (hhmm: string) => {
  const [h = 0, m = 0] = hhmm.split(':').map(Number);
  return h * 60 + m;
};

const toHhmm = (minutes: number) => `${String(Math.floor(minutes / 60)).padStart(2, '0')}:${String(minutes % 60).padStart(2, '0')}`;

/** "18:30" → "٠٦:٣٠ م": the same Arabic clock the appointment table shows. */
export function formatTime12(hhmm: string): string {
  const [h = 0, m = 0] = hhmm.split(':').map(Number);
  return new Date(Date.UTC(2000, 0, 1, h, m)).toLocaleTimeString('ar-EG', { timeZone: 'UTC', hour: '2-digit', minute: '2-digit' });
}

export interface TimeOption {
  value: string;
  label: string;
  inHours: boolean;
  overlapsBooked: boolean;
}

interface DayRange {
  date: string;
  start: string;
  end: string;
}

interface BookedRange {
  startAt: string;
  effectiveEndAt: string;
}

/**
 * Every start time of the day in 5-minute steps, each marked by the Doctor's working hours that day (the Manager's standing week or a
 * published exception week, as the server returns them) and by an overlap with an already-booked range. Guidance only: nothing is
 * removed, because the booking rules (not this list) decide, and overlapping bookings are allowed.
 */
export function timeOptions(day: string, ranges: readonly DayRange[], booked: readonly BookedRange[], durationMinutes: number,
  zone: string | null | undefined): TimeOption[] {
  const hours = ranges.filter((r) => r.date === day).map((r) => [toMinutes(r.start), toMinutes(r.end)] as const);
  const taken = booked
    .map((b) => [isoToClinicLocal(b.startAt, zone), isoToClinicLocal(b.effectiveEndAt, zone)] as const)
    .map(([s, e]) => [s.slice(0, 10) < day ? 0 : s.slice(0, 10) > day ? 24 * 60 : toMinutes(s.slice(11, 16)),
      e.slice(0, 10) > day ? 24 * 60 : e.slice(0, 10) < day ? 0 : toMinutes(e.slice(11, 16))] as const);
  const length = Math.max(durationMinutes || 0, 1);
  const options: TimeOption[] = [];
  for (let t = 0; t < 24 * 60; t += TIME_STEP_MINUTES) {
    const value = toHhmm(t);
    options.push({
      value,
      label: formatTime12(value),
      inHours: hours.some(([s, e]) => t >= s && t < e),
      overlapsBooked: taken.some(([s, e]) => t < e && t + length > s),
    });
  }
  return options;
}

/** A start that is not on the 5-minute grid (an older or edited value) is kept as its own choice, never silently changed. */
export function withCurrent(options: TimeOption[], current: string): TimeOption[] {
  if (!current || options.some((o) => o.value === current)) {
    return options;
  }
  return [{ value: current, label: formatTime12(current), inHours: false, overlapsBooked: false }, ...options];
}

export function durationLabel(minutes: number): string {
  if (minutes === 60) {
    return 'ساعة';
  }
  if (minutes === 90) {
    return 'ساعة ونصف';
  }
  if (minutes === 120) {
    return 'ساعتان';
  }
  return `${minutes} دقيقة`;
}

export const isPresetDuration = (value: string) => DURATION_PRESETS.some((d) => String(d) === value);

/** The existing rule (1–480 whole minutes), stated next to the field; the server repeats it. */
export function durationProblem(value: string): string | null {
  const minutes = Number(value);
  return /^\d{1,3}$/.test(value.trim()) && minutes >= DURATION_MIN && minutes <= DURATION_MAX ? null : 'المدة رقم صحيح من 1 إلى 480 دقيقة.';
}

/** Today, tomorrow and the rest of the week as quick date choices. */
export function quickDays(today: string, count = 7): { date: string; label: string }[] {
  const [y = 0, m = 1, d = 1] = today.split('-').map(Number);
  return Array.from({ length: count }, (_, i) => {
    const date = new Date(Date.UTC(y, m - 1, d + i)).toISOString().slice(0, 10);
    const label = i === 0 ? 'اليوم' : i === 1 ? 'غداً'
      : new Date(Date.UTC(y, m - 1, d + i)).toLocaleDateString('ar-EG', { timeZone: 'UTC', weekday: 'long' });
    return { date, label };
  });
}

/** "2026-11-05" → "الخميس، ٥ نوفمبر ٢٠٢٦". */
export function formatLongDate(date: string): string {
  const [y = 0, m = 1, d = 1] = date.split('-').map(Number);
  return new Date(Date.UTC(y, m - 1, d)).toLocaleDateString('ar-EG', { timeZone: 'UTC', weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
}

/** The reschedule dialog's values (Owner decision 2026-11-21): the same controls as «حجز موعد», started from the appointment being moved. */
export interface RescheduleForm {
  doctorId: string;
  date: string;
  time: string;
  duration: string;
  reason: string;
  salesNotes: string;
  rescheduleReason: string;
}

/** The appointment as it is now: its Doctor, clinic-local date and time, duration, visit reason and Sales notes (never its type). */
export function rescheduleDefaults(a: { doctor: { id: string }; startAt: string; durationMinutes: number; reason: string; salesNotes: string | null },
  zone: string | null | undefined): RescheduleForm {
  const { date, time } = splitStart(isoToClinicLocal(a.startAt, zone));
  return { doctorId: a.doctor.id, date, time, duration: String(a.durationMinutes), reason: a.reason, salesNotes: a.salesNotes ?? '', rescheduleReason: '' };
}

/** The first problem to show, or null. Moving to exactly the same Doctor, time and duration is not a reschedule. */
export function rescheduleProblem(form: RescheduleForm, original: RescheduleForm): string | null {
  if (!form.doctorId) {
    return 'اختر الطبيب.';
  }
  if (!form.date) {
    return 'اختر تاريخ الموعد الجديد.';
  }
  if (!form.time) {
    return 'اختر وقت الموعد الجديد.';
  }
  const duration = durationProblem(form.duration);
  if (duration) {
    return duration;
  }
  if (!form.reason.trim()) {
    return 'اكتب سبب الزيارة (يظهر للطبيب).';
  }
  if (!form.rescheduleReason.trim()) {
    return 'اكتب سبب إعادة الجدولة (يُحفظ في سجل الموعد).';
  }
  if (form.doctorId === original.doctorId && form.date === original.date && form.time === original.time && Number(form.duration) === Number(original.duration)) {
    return 'اختر موعداً مختلفاً عن الموعد الحالي (الطبيب أو التاريخ أو الوقت أو المدة).';
  }
  return null;
}

/** POST /api/sales/appointments/{id}/reschedule — the existing route; the type is never sent (the new appointment keeps it). */
export function rescheduleBody(form: RescheduleForm, startIso: string) {
  return {
    startAt: startIso,
    durationMinutes: Number(form.duration),
    doctorId: form.doctorId,
    reason: form.reason.trim(),
    rescheduleReason: form.rescheduleReason.trim(),
    salesNotes: form.salesNotes.trim(),
  };
}

/** The Doctor's booked ranges without the appointment being moved, so it never "overlaps" with itself. */
export function withoutAppointment<T extends { appointmentId: string }>(booked: readonly T[], appointmentId: string): T[] {
  return booked.filter((b) => b.appointmentId !== appointmentId);
}
