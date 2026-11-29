// The Lead workflow (Owner decision 2026-11-13): the five contact outcomes, the follow-up date that belongs to the Lead, the list
// filters and the display rules. Pure functions (no React, no network) so the behaviour is unit-tested; the server stays the source of
// truth for every rule (booking proof, ownership, dates).
import type { Tone } from '../components/ui';

/** The five outcomes of one contact, in the order the Sales employee picks them. */
export const contactOutcomes = ['Interested', 'InterestedBooked', 'NoAnswer', 'WhatsAppSent', 'NotInterested'] as const;
export type ContactOutcome = (typeof contactOutcomes)[number];

export const contactOutcomeLabels: Record<ContactOutcome, string> = {
  Interested: 'مهتم',
  InterestedBooked: 'مهتم وحجز',
  NoAnswer: 'لم يرد',
  WhatsAppSent: 'تم إرسال واتساب',
  NotInterested: 'غير مهتم',
};

/** Restrained colours; the label is always shown next to the colour. */
export const contactOutcomeTones: Record<ContactOutcome, Tone> = {
  Interested: 'success',
  InterestedBooked: 'info',
  NoAnswer: 'warning',
  WhatsAppSent: 'info',
  NotInterested: 'neutral',
};

export const isContactOutcome = (value: string | null | undefined): value is ContactOutcome =>
  value !== null && value !== undefined && (contactOutcomes as readonly string[]).includes(value);

/**
 * The name the list shows: the stored name, or — for a Lead known by its phone only — a display-only fallback. The fallback is never
 * sent or stored anywhere.
 */
export function leadDisplayName(lead: { name: string | null }): string {
  return lead.name?.trim() ? lead.name : 'بدون اسم بعد';
}

export const hasLeadName = (lead: { name: string | null }) => Boolean(lead.name?.trim());

export type FollowUpBucket = 'overdue' | 'today' | 'upcoming' | 'none';

/** Where the Lead's follow-up date stands against the clinic's today («YYYY-MM-DD» text comparison). */
export function followUpBucket(date: string | null, today: string): FollowUpBucket {
  if (!date) {
    return 'none';
  }
  return date < today ? 'overdue' : date === today ? 'today' : 'upcoming';
}

export const followUpBucketLabels: Record<FollowUpBucket, string> = {
  overdue: 'متأخرة',
  today: 'اليوم',
  upcoming: 'قادمة',
  none: 'بدون موعد',
};

/** The list filters of «عملائي المحتملون»; `due` is «متابعات اليوم» (today and every earlier date still waiting). */
export type LeadFilter = 'all' | 'due' | 'new' | ContactOutcome;

export const leadFilterLabels: Record<LeadFilter, string> = {
  all: 'الكل',
  due: 'متابعات اليوم',
  new: 'لم يتم التواصل',
  ...contactOutcomeLabels,
};

/** The query string of GET /api/sales/leads/my for a filter, a search text and a page. */
export function leadsQuery(filter: LeadFilter, search: string, page = 1, pageSize = 25): string {
  const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
  if (search.trim()) {
    params.set('q', search.trim());
  }
  if (filter === 'due') {
    params.set('followUp', 'due');
  } else if (filter === 'new') {
    params.set('outcome', 'none');
    params.set('open', 'true');
  } else if (filter !== 'all') {
    params.set('outcome', filter);
  }
  return params.toString();
}

/**
 * The request one contact sends. «هكلمه تاني يوم» = a follow-up date; a contact without one clears the previous date (that follow-up
 * has just been done). A Lead that is not interested is never given a follow-up date.
 */
export function contactBody(outcome: ContactOutcome, note: string, followUp: string | null) {
  return { outcome, notes: note.trim() || null, nextFollowUpDate: outcome === 'NotInterested' ? null : followUp || null };
}

/** What blocks recording a contact before it is sent (the server checks the same), or null. */
export function contactProblem(outcome: ContactOutcome | null, followUp: string | null, today: string, booked: boolean): string | null {
  if (!outcome) {
    return 'اختر نتيجة التواصل.';
  }
  if (outcome === 'InterestedBooked' && !booked) {
    return '«مهتم وحجز» يُسجَّل بعد حجز موعد فعلي للعميل: حوّله إلى مريض واحجز له موعداً أولاً.';
  }
  if (followUp && followUp < today) {
    return 'موعد المتابعة يكون اليوم أو بعده.';
  }
  return null;
}

/** The phone as a dialable «tel:» link and a WhatsApp link (Egyptian numbers start with 0 locally and 20 internationally). */
export function telLink(phone: string): string {
  return `tel:${phone.replace(/[^\d+]/g, '')}`;
}

export function whatsAppLink(phone: string): string {
  const digits = phone.replace(/\D/g, '');
  const international = digits.startsWith('00') ? digits.slice(2) : digits.startsWith('0') ? `20${digits.slice(1)}` : digits;
  return `https://wa.me/${international}`;
}

// ---- Creating a Lead (Owner decision 2026-11-27: Sales / Reception too, from «عملائي المحتملون») ----

/** The «إضافة عميل محتمل» form: phone (required), name (optional) and the optional extras; the Manager also names the owner. */
export interface NewLeadForm {
  phone: string;
  name: string;
  source: string;
  interestedService: string;
  notes: string;
  nextFollowUpDate: string;
  /** Manager only: the active Sales employee who owns the Lead. */
  owner: string;
}

export const emptyNewLead = (): NewLeadForm => ({ phone: '', name: '', source: '', interestedService: '', notes: '', nextFollowUpDate: '', owner: '' });

/** The digits of a phone (what the duplicate check compares); the server checks from 6 digits on. */
export const phoneDigits = (phone: string): string => phone.replace(/\D/g, '');

/** Arabic messages under the fields before anything is sent (the server checks the same rules). Empty object = valid. */
export function newLeadProblems(form: NewLeadForm, manager: boolean): Partial<Record<'phone' | 'name' | 'owner', string>> {
  const problems: Partial<Record<'phone' | 'name' | 'owner', string>> = {};
  const phone = form.phone.trim();
  if (!phone) {
    problems.phone = 'رقم الهاتف مطلوب.';
  } else if (phone.length > 32) {
    problems.phone = 'رقم الهاتف طويل جداً (بحد أقصى 32 حرفاً).';
  }
  if (form.name.trim().length > 200) {
    problems.name = 'الاسم طويل جداً (بحد أقصى 200 حرف).';
  }
  if (manager && !form.owner) {
    problems.owner = 'اختر موظف المبيعات المسؤول.';
  }
  return problems;
}

/**
 * POST /api/sales/leads. A Sales / Reception employee never sends an owner — the server makes the Lead theirs; the Manager names the owner
 * (Owner decision 2026-10-23). A blank name is sent as null: a phone-only Lead is never given an invented name.
 */
export function newLeadBody(form: NewLeadForm, manager: boolean) {
  const text = (v: string) => (v.trim() ? v.trim() : null);
  return {
    phone: form.phone.trim(),
    name: text(form.name),
    source: text(form.source),
    interestedService: text(form.interestedService),
    notes: text(form.notes),
    nextFollowUpDate: form.nextFollowUpDate || null,
    ...(manager ? { salesEmployeeId: form.owner } : {}),
  };
}

/** The informational duplicate hint (yes / no only, never whose record); null when there is nothing to say. Saving is never blocked. */
export function duplicateNote(check: { patientExists: boolean; leadExists: boolean } | null): string | null {
  if (!check || (!check.patientExists && !check.leadExists)) {
    return null;
  }
  const where = check.patientExists && check.leadExists ? 'لمريض مسجّل ولعميل محتمل' : check.patientExists ? 'لمريض مسجّل' : 'لعميل محتمل آخر';
  return `هذا الرقم مسجّل بالفعل ${where}. تأكد قبل الحفظ — الحفظ مسموح.`;
}
