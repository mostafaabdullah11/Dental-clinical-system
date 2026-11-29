// The Moderator's intake (Owner decisions 2026-11-03 and 2026-11-13): the field checks of its two forms, the request bodies and the
// messages. A Lead needs its phone and its Sales employee; its name is optional (often only a number arrives from an advert or
// WhatsApp) and is never replaced by a made-up name. Pure functions (no React, no network) so the behaviour is unit-tested; the server
// repeats every check and stays the source of truth.
import { registrationProblems, type AgeMode } from './salesPatients.ts';

/** An active Sales / Reception employee the Moderator may assign to (GET /api/moderator/sales-employees): id and name only. */
export interface IntakeSalesEmployee {
  id: string;
  name: string;
}

export interface IntakeLeadForm {
  name: string;
  phone: string;
  salesEmployeeId: string;
}

export interface IntakePatientForm {
  fullName: string;
  dateOfBirth: string;
  age: string;
  phone: string;
  salesEmployeeId: string;
}

/** POST /api/moderator/phone-check: yes / no only, never whose. */
export interface PhoneCheck {
  patientExists: boolean;
  leadExists: boolean;
}

export const emptyLead: IntakeLeadForm = { name: '', phone: '', salesEmployeeId: '' };
export const emptyPatient: IntakePatientForm = { fullName: '', dateOfBirth: '', age: '', phone: '', salesEmployeeId: '' };

/** Phones stay free text up to 32 characters (the existing rule); the Moderator must enter one. */
function phoneProblem(phone: string): string | undefined {
  if (!phone.trim()) {
    return 'اكتب رقم الهاتف.';
  }
  return phone.trim().length > 32 ? 'رقم الهاتف أطول من المسموح.' : undefined;
}

const salesProblem = (id: string) => (id ? undefined : 'اختر موظف المبيعات المسؤول.');

type Problems<T> = Partial<Record<keyof T, string>>;

function compact<T>(problems: Problems<T>): Problems<T> {
  return Object.fromEntries(Object.entries(problems).filter(([, message]) => message)) as Problems<T>;
}

export function leadProblems(form: IntakeLeadForm): Problems<IntakeLeadForm> {
  const name = form.name.trim();
  return compact<IntakeLeadForm>({
    name: name.length > 200 ? 'الاسم أطول من 200 حرف.' : undefined,
    phone: phoneProblem(form.phone),
    salesEmployeeId: salesProblem(form.salesEmployeeId),
  });
}

/** The patient registration rules as they are (name, date of birth OR age 0–120, no future date) plus the phone and the assignment. */
export function patientProblems(form: IntakePatientForm, mode: AgeMode, today: string): Problems<IntakePatientForm> {
  const identity = registrationProblems(
    { fullName: form.fullName, dateOfBirth: form.dateOfBirth, age: form.age, phone: '', whatsapp: '', email: '', address: '', crmNotes: '' }, mode, today);
  return compact<IntakePatientForm>({
    fullName: identity.fullName,
    dateOfBirth: identity.dateOfBirth,
    age: identity.age,
    phone: phoneProblem(form.phone),
    salesEmployeeId: salesProblem(form.salesEmployeeId),
  });
}

export function leadBody(form: IntakeLeadForm) {
  return { name: form.name.trim() || null, phone: form.phone.trim(), salesEmployeeId: form.salesEmployeeId };
}

export function patientBody(form: IntakePatientForm, mode: AgeMode) {
  return {
    fullName: form.fullName.trim(),
    dateOfBirth: mode === 'dob' && form.dateOfBirth ? form.dateOfBirth : null,
    ageYearsRecorded: mode === 'age' && form.age.trim() ? Number.parseInt(form.age, 10) : null,
    phone: form.phone.trim(),
    salesEmployeeId: form.salesEmployeeId,
  };
}

/** The same threshold as the server's match: fewer than six digits never match, so no check is sent. */
export const shouldCheckPhone = (phone: string) => phone.replace(/\D/g, '').length >= 6;

export function duplicateWarning(check: PhoneCheck | null): string | null {
  if (!check) {
    return null;
  }
  if (check.patientExists && check.leadExists) {
    return 'رقم الهاتف مسجّل بالفعل لمريض ولعميل محتمل.';
  }
  if (check.patientExists) {
    return 'يوجد مريض مسجّل بنفس رقم الهاتف.';
  }
  return check.leadExists ? 'يوجد عميل محتمل مسجّل بنفس رقم الهاتف.' : null;
}

export function assignedMessage(kind: 'lead' | 'patient', salesName: string): string {
  return kind === 'lead' ? `تم تسجيل العميل وإسناده إلى ${salesName}` : `تم تسجيل المريض وإسناده إلى ${salesName}`;
}
