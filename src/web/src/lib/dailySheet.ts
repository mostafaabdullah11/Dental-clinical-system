// The Daily Sheet's display rules (Owner decision 2026-11-13). The server derives every figure from the records that own it; this
// module only decides how a row reads. Pure functions so the behaviour is unit-tested. Money stays decimal text (lib/decimal).
import type { DailySheetRow } from '../api/operations';
import type { SalesAppointment } from '../api/task3';
import type { Tone } from '../components/ui';
import { subtractMoney, sumMoney } from './decimal.ts';

export interface RowState {
  label: string;
  tone: Tone;
}

/**
 * Where the row stands, in the order of the day: confirmed → arrived → in treatment → done; a missed or cancelled appointment says so
 * and never shows treatment. Arrival is an event (its time), never a status.
 */
export function rowState(row: DailySheetRow): RowState {
  if (row.kind === 'Collection') {
    return { label: 'تحصيل فقط', tone: 'info' };
  }
  if (row.appointmentStatus === 'Cancelled') {
    return { label: 'ملغي', tone: 'neutral' };
  }
  if (row.appointmentStatus === 'NoShow') {
    return { label: 'لم يحضر', tone: 'danger' };
  }
  if (row.visitStatus === 'Finalized' || row.appointmentStatus === 'Completed') {
    return { label: 'تم الكشف', tone: 'success' };
  }
  if (row.visitStatus || row.appointmentStatus === 'InTreatment') {
    return { label: 'عند الطبيب', tone: 'info' };
  }
  if (row.arrivedAt) {
    return { label: 'وصل — في الانتظار', tone: 'warning' };
  }
  return { label: 'مؤكد', tone: 'info' };
}

/** الإجراء: the committed treatments of the Visit; nothing is shown for a Visit that has not started (no fabricated treatment). */
export function proceduresText(row: DailySheetRow): string {
  return row.procedures.length ? row.procedures.map((p) => p.name).join(' + ') : '—';
}

/** INSTA / V.C: InstaPay and Visa / Card together, with each part named when there is any. */
export function electronicParts(row: Pick<DailySheetRow, 'instaPay' | 'card'>): { total: string; parts: string[] } {
  const parts = [
    ...(isZero(row.instaPay) ? [] : [`إنستاباي ${row.instaPay}`]),
    ...(isZero(row.card) ? [] : [`فيزا ${row.card}`]),
  ];
  return { total: sumMoney([row.instaPay, row.card]), parts };
}

export const isZero = (value: string | null | undefined) => !value || /^-?0+(\.0+)?$/.test(value);

/**
 * The row's payment state (Owner decision 2026-11-15), derived from the ledger figures the server already sends — never typed in:
 * billed = التكلفة + الكشف of the row's own Visit, الباقي = what is still unpaid on it. Nothing billed (no finalized Visit, a payment-only
 * row, a follow-up without a fee) → no state. Nothing collected → «غير مدفوع»; some → «مدفوع جزئياً»; nothing left → «مدفوع بالكامل».
 */
export function paymentState(row: Pick<DailySheetRow, 'cost' | 'consultation' | 'remaining'>): RowState | null {
  if (row.remaining === null) {
    return null;
  }
  const billed = sumMoney([row.cost ?? '0.00', row.consultation ?? '0.00']);
  if (isZero(billed) || billed.startsWith('-')) {
    return null;
  }
  if (isZero(row.remaining) || row.remaining.startsWith('-')) {
    return { label: 'مدفوع بالكامل', tone: 'success' };
  }
  const collected = subtractMoney(billed, row.remaining);
  return isZero(collected) || collected.startsWith('-') ? { label: 'غير مدفوع', tone: 'danger' } : { label: 'مدفوع جزئياً', tone: 'warning' };
}

/** The column totals of the visible rows (each payment is on one row only, so the sum equals the day's collections). */
export function columnTotals(rows: DailySheetRow[]) {
  return {
    cost: sumMoney(rows.map((r) => r.cost ?? '0.00')),
    consultation: sumMoney(rows.map((r) => r.consultation ?? '0.00')),
    cash: sumMoney(rows.map((r) => r.cash)),
    instaPay: sumMoney(rows.map((r) => r.instaPay)),
    card: sumMoney(rows.map((r) => r.card)),
    remaining: sumMoney(rows.map((r) => r.remaining ?? '0.00')),
  };
}

/** Arabic-Indic digits, letter variants, case and spacing never decide whether a search matches. */
function normalize(text: string): string {
  return text
    .replace(/[٠-٩]/g, (d) => String(d.charCodeAt(0) - 0x0660))
    .replace(/[آأإ]/g, 'ا') // آ أ إ → ا
    .replace(/ى/g, 'ي') // ى → ي
    .replace(/ة/g, 'ه') // ة → ه
    .replace(/[ـً-ْ]/g, '') // tatweel and diacritics
    .replace(/\s+/g, '')
    .toLowerCase();
}

/**
 * The sheet's patient search (Owner decision 2026-11-14): the day's rows whose patient matches by name, patient code («P-000123»
 * or just «123») or phone (any 3+ consecutive digits). An empty search keeps every row.
 */
export function matchesSearch(row: DailySheetRow, query: string): boolean {
  const q = normalize(query);
  if (!q) {
    return true;
  }
  if (normalize(row.patient.fullName).includes(q) || normalize(row.patient.patientCode).includes(q)) {
    return true;
  }
  // Otherwise only a number can still match: the code's digits without leading zeros, or part of the phone.
  if (!/^[\d+-]+$/.test(q)) {
    return false;
  }
  const digits = q.replace(/\D/g, '');
  const codeDigits = row.patient.patientCode.replace(/\D/g, '').replace(/^0+/, '');
  const wanted = digits.replace(/^0+/, '');
  return (wanted !== '' && codeDigits.includes(wanted)) || (digits.length >= 3 && (row.phone ?? '').replace(/\D/g, '').includes(digits));
}

/** Patients whose file a Doctor has open now (GET /api/sales/doctor-presence): the rows the sheet shows in red. */
export function openFiles(presence: readonly { patientId: string }[]): Set<string> {
  return new Set(presence.map((p) => p.patientId));
}

/** One of the found patient's appointments today, and what Reception may do with it. */
export interface CheckInOption {
  appointment: SalesAppointment;
  /** `arrive`: «تسجيل حضور» (booked or confirmed, no arrival yet); `arrived`: already recorded; `closed`: nothing to record. */
  action: 'arrive' | 'arrived' | 'closed';
}

/**
 * Patient check-in from the sheet's search (Owner decision 2026-11-14): the patient's appointments of the clinic's today, by time. An
 * arrival is recorded only on a booked or confirmed appointment that has none yet — the same rule the server enforces (today, open,
 * one live arrival); a moved (rescheduled) appointment is not offered. Confirmation is not arrival.
 */
export function checkInOptions(todaysAppointments: readonly SalesAppointment[], patientId: string): CheckInOption[] {
  return todaysAppointments
    .filter((a) => a.patient.id === patientId && a.status !== 'Rescheduled')
    .sort((a, b) => a.startAt.localeCompare(b.startAt))
    .map((appointment) => ({
      appointment,
      action: appointment.arrivedAt
        ? 'arrived'
        : appointment.status === 'Scheduled' || appointment.status === 'Confirmed' ? 'arrive' : 'closed',
    }));
}
