// Leads by registration month and day (Owner decision 2026-11-21). Pure functions (no React, no network) so the behaviour is unit-tested.
// The server groups by the Lead's ORIGINAL registration time in the clinic timezone; these helpers only build the month / day choices and
// the query, and never re-group anything on the client.

/** GET …/leads/my/calendar (or the Manager's …/leads/calendar): the days of a month that have newly registered Leads. */
export interface LeadCalendar {
  month: string;
  total: number;
  days: { date: string; count: number }[];
}

/** "2026-11-21" → "2026-11". */
export const monthOf = (date: string): string => date.slice(0, 7);

/** "2026-11" ± n months → "2026-12" / "2026-10" (year boundaries included). */
export function shiftMonth(month: string, delta: number): string {
  const [y = 1970, m = 1] = month.split('-').map(Number);
  const index = y * 12 + (m - 1) + delta;
  return `${Math.floor(index / 12)}-${String((index % 12) + 1).padStart(2, '0')}`;
}

/** Every date of the month, in order: "2026-11-01" … "2026-11-30". */
export function daysOfMonth(month: string): string[] {
  const [y = 1970, m = 1] = month.split('-').map(Number);
  const length = new Date(Date.UTC(y, m, 0)).getUTCDate();
  return Array.from({ length }, (_, i) => `${month}-${String(i + 1).padStart(2, '0')}`);
}

/** "2026-11" → "نوفمبر ٢٠٢٦". */
export function monthLabel(month: string): string {
  const [y = 1970, m = 1] = month.split('-').map(Number);
  return new Date(Date.UTC(y, m - 1, 1)).toLocaleDateString('ar-EG', { timeZone: 'UTC', month: 'long', year: 'numeric' });
}

/** The count of Leads registered on each date (0 for a date the server did not list). */
export function countsByDate(calendar: LeadCalendar | null | undefined): Map<string, number> {
  return new Map((calendar?.days ?? []).map((d) => [d.date, d.count]));
}

/**
 * The registration range the list asks for: the chosen day, or the whole chosen month. `null` (no date limit) for the follow-up filter —
 * a due or overdue follow-up must stay visible whatever month the Lead was registered in, so the date organisation never hides work to
 * be done — and while searching by name / phone (a search finds the Lead in any month).
 */
export function registrationRange(month: string, day: string | null, ignoreDates: boolean): { from: string; to: string } | null {
  if (ignoreDates) {
    return null;
  }
  if (day) {
    return { from: day, to: day };
  }
  const days = daysOfMonth(month);
  return { from: days[0]!, to: days[days.length - 1]! };
}

/** Appends `from` / `to` to an existing query string. */
export function withRange(query: string, range: { from: string; to: string } | null): string {
  return range ? `${query}&from=${range.from}&to=${range.to}` : query;
}

/** «يوم 21 نوفمبر 2026» / «شهر نوفمبر 2026» — what the list is limited to right now (null: no date limit). */
export function rangeLabel(month: string, day: string | null, ignoreDates: boolean): string | null {
  if (ignoreDates) {
    return null;
  }
  if (day) {
    const [y = 1970, m = 1, d = 1] = day.split('-').map(Number);
    return `يوم ${new Date(Date.UTC(y, m - 1, d)).toLocaleDateString('ar-EG', { timeZone: 'UTC', weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' })}`;
  }
  return `شهر ${monthLabel(month)}`;
}

/**
 * True when a listed Lead was registered (clinic date of `createdAt`) outside the requested range — which only happens when the server
 * did not apply the date filter (an API process older than the web app). The page then says so instead of presenting unfiltered rows as
 * the chosen day. `clinicDate` turns an ISO instant into its clinic-local yyyy-MM-dd.
 */
export function outsideRange(createdAt: string[], range: { from: string; to: string } | null, clinicDate: (iso: string) => string): boolean {
  return range !== null && createdAt.some((at) => {
    const date = clinicDate(at);
    return date < range.from || date > range.to;
  });
}
