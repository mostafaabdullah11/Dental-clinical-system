// Sales / Reception «المرضى» (Owner decision 2026-11-01): recent patients by default, search on demand, «عرض المزيد» paging, and the
// Walk-In registration form's field checks. Pure functions (no React, no network) so the behaviour is unit-tested; the server stays the
// source of truth for every rule.
import type { PagedResult } from '../api/types';

export const RECENT_PAGE_SIZE = 10;

/** Recent patients are shown whenever there is no active search (an empty / cleared box returns to them, no reload). */
export function listMode(query: string, hasResults: boolean): 'recent' | 'search' {
  return query.trim() && hasResults ? 'search' : 'recent';
}

/** «عرض المزيد»: page 1 replaces the list, every next page is appended (10 → 20 → 30 …). */
export function appendPage<T extends { id: string }>(current: readonly T[], result: PagedResult<T>): T[] {
  if (result.page === 1) {
    return [...result.items];
  }
  const seen = new Set(current.map((x) => x.id));
  return [...current, ...result.items.filter((x) => !seen.has(x.id))];
}

export function hasMore(loaded: number, total: number | null): boolean {
  return total !== null && loaded < total;
}

const digits = (phone: string) => phone.replace(/\D/g, '');

/**
 * The registered patient whose phone is exactly the one being typed (from the existing Sales search), so Reception sees a possible
 * duplicate before saving. Informational only — registration is not blocked (the server has no duplicate rule).
 */
export function samePhone<T extends { phone?: string | null }>(patients: readonly T[], phone: string): T | null {
  const wanted = digits(phone);
  return wanted.length >= 6 ? patients.find((p) => p.phone && digits(p.phone) === wanted) ?? null : null;
}

export interface RegistrationForm {
  fullName: string;
  dateOfBirth: string;
  age: string;
  phone: string;
  whatsapp: string;
  email: string;
  address: string;
  crmNotes: string;
}

export type AgeMode = 'dob' | 'age';

/**
 * The server's FR-PAT-001 checks, field by field, so each message appears next to its field before saving: a name, a date of birth
 * (not in the future) OR a recorded age 0–120, and the contact lengths. No new rule — the server repeats every check.
 */
export function registrationProblems(form: RegistrationForm, mode: AgeMode, today: string): Partial<Record<keyof RegistrationForm, string>> {
  const problems: Partial<Record<keyof RegistrationForm, string>> = {};
  if (!form.fullName.trim()) {
    problems.fullName = 'اكتب اسم المريض.';
  } else if (form.fullName.trim().length > 200) {
    problems.fullName = 'الاسم أطول من 200 حرف.';
  }
  if (mode === 'dob') {
    if (!form.dateOfBirth) {
      problems.dateOfBirth = 'اختر تاريخ الميلاد، أو سجّل العمر فقط.';
    } else if (form.dateOfBirth > today) {
      problems.dateOfBirth = 'تاريخ الميلاد لا يكون في المستقبل.';
    }
  } else {
    const age = Number(form.age.trim());
    if (!/^\d{1,3}$/.test(form.age.trim()) || age > 120) {
      problems.age = 'العمر رقم صحيح من 0 إلى 120.';
    }
  }
  const tooLong: [keyof RegistrationForm, number, string][] = [
    ['phone', 32, 'رقم الهاتف أطول من المسموح.'], ['whatsapp', 32, 'رقم الواتساب أطول من المسموح.'], ['email', 254, 'البريد الإلكتروني أطول من المسموح.'],
    ['address', 500, 'العنوان أطول من 500 حرف.'], ['crmNotes', 2000, 'الملاحظات أطول من 2000 حرف.'],
  ];
  for (const [field, max, message] of tooLong) {
    if (form[field].trim().length > max) {
      problems[field] = message;
    }
  }
  return problems;
}

/** The request body of POST /api/sales/patients (FR-PAT-001): DOB or recorded age, empty contact fields as null. */
export function registrationBody(form: RegistrationForm, mode: AgeMode) {
  const orNull = (value: string) => (value.trim() ? value.trim() : null);
  return {
    fullName: form.fullName.trim(),
    dateOfBirth: mode === 'dob' ? orNull(form.dateOfBirth) : null,
    ageYearsRecorded: mode === 'age' && form.age.trim() ? Number.parseInt(form.age, 10) : null,
    phone: orNull(form.phone),
    whatsapp: orNull(form.whatsapp),
    email: orNull(form.email),
    address: orNull(form.address),
    crmNotes: orNull(form.crmNotes),
  };
}

/**
 * The two endings of the registration form (Owner correction 2026-11-05). An appointment is always optional: «حفظ المريض فقط» saves the
 * patient and opens the file; «حفظ وحجز موعد» saves the patient first, then opens the existing booking form with that patient chosen.
 */
export type RegistrationEnd = 'save' | 'saveAndBook';

export interface RegisteredPatientRef {
  id: string;
  patientCode: string;
  fullName: string;
}

/** What the patient file shows on arrival: the new registration, and whether a booking was left undone. */
export interface PatientFileState {
  registered?: string;
  bookingSkipped?: boolean;
}

/** The hand-off to the existing booking form (the same booking rules and API as any booking). */
export interface BookingHandOff {
  bookingFor: RegisteredPatientRef;
}

export const BOOKING_NOT_CREATED = 'تم حفظ المريض، ولم يتم إنشاء الموعد';

export function afterRegistration(end: RegistrationEnd, patient: RegisteredPatientRef): { to: string; state: PatientFileState | BookingHandOff } {
  return end === 'saveAndBook'
    ? { to: `/appointments?patientId=${encodeURIComponent(patient.id)}`, state: { bookingFor: patient } }
    : { to: `/patients/${encodeURIComponent(patient.id)}`, state: { registered: patient.fullName } };
}

/**
 * The patient the booking form starts with: the patient just registered when handed over (its code and name shown), otherwise the
 * `?patientId=` of a patient-file link, as before. A hand-off for another patient than the URL's is ignored.
 */
export function bookingStart(patientId: string | null, state: unknown): { patient: RegisteredPatientRef | null; handOff: boolean } {
  const handed = (state as Partial<BookingHandOff> | null)?.bookingFor;
  if (handed && handed.id && (!patientId || handed.id === patientId)) {
    return { patient: handed, handOff: true };
  }
  return { patient: patientId ? { id: patientId, patientCode: '', fullName: 'المريض المختار' } : null, handOff: false };
}

/** Leaving the hand-off without booking: the patient stays registered and its file says no appointment was made. */
export function leaveBooking(patient: RegisteredPatientRef): { to: string; state: PatientFileState } {
  return { to: `/patients/${encodeURIComponent(patient.id)}`, state: { registered: patient.fullName, bookingSkipped: true } };
}

/**
 * The Daily Sheet's «تسجيل مريض جديد» after a search found nobody (Owner decision 2026-11-15): what was typed starts the form — a phone
 * (digits, at least 6) as the phone, a patient code as nothing (codes are given by the system), anything else as the name.
 */
export function registrationPrefill(term: string): Partial<RegistrationForm> {
  const text = term.trim();
  const digitsOnly = text.replace(/[\s+\-()]/g, '');
  if (/^\d{6,}$/.test(digitsOnly)) {
    return { phone: digitsOnly };
  }
  if (/^p-?\d+$/i.test(text) || text.length < 2) {
    return {};
  }
  return { fullName: text };
}
