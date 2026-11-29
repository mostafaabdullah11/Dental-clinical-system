// Calendar dates for the date picker (Owner decision 2026-11-13). A date is the plain text «YYYY-MM-DD» the API stores and is never
// turned into a local Date instant, so a chosen day can never shift across a timezone. Shown to the user as «DD/MM/YYYY».

export const arabicMonths = ['يناير', 'فبراير', 'مارس', 'أبريل', 'مايو', 'يونيو', 'يوليو', 'أغسطس', 'سبتمبر', 'أكتوبر', 'نوفمبر', 'ديسمبر'];

/** Column headers of the month grid, Saturday first (as on Arabic calendars). */
export const weekdayHeaders = ['السبت', 'الأحد', 'الاثنين', 'الثلاثاء', 'الأربعاء', 'الخميس', 'الجمعة'];

/** One-letter forms of the column headers, in the same order. */
export const weekdayLetters = ['س', 'ح', 'ن', 'ث', 'ر', 'خ', 'ج'];

export const weekdayNames = ['الأحد', 'الاثنين', 'الثلاثاء', 'الأربعاء', 'الخميس', 'الجمعة', 'السبت'];

export interface DateParts {
  year: number;
  /** 1–12. */
  month: number;
  day: number;
}

const pad = (n: number, width = 2) => String(n).padStart(width, '0');

export function daysInMonth(year: number, month: number): number {
  return new Date(Date.UTC(year, month, 0)).getUTCDate();
}

function valid(year: number, month: number, day: number): boolean {
  return year >= 1900 && year <= 2200 && month >= 1 && month <= 12 && day >= 1 && day <= daysInMonth(year, month);
}

/** «YYYY-MM-DD» → its parts, or null when it is not a real calendar date. */
export function parseIsoDate(value: string | null | undefined): DateParts | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value ?? '');
  if (!match) {
    return null;
  }
  const [year, month, day] = [Number(match[1]), Number(match[2]), Number(match[3])];
  return valid(year, month, day) ? { year, month, day } : null;
}

export function toIsoDate(year: number, month: number, day: number): string {
  return `${pad(year, 4)}-${pad(month)}-${pad(day)}`;
}

/** «2026-11-13» → «13/11/2026» (empty for no / an invalid date). */
export function formatDisplayDate(value: string | null | undefined): string {
  const parts = parseIsoDate(value);
  return parts ? `${pad(parts.day)}/${pad(parts.month)}/${parts.year}` : '';
}

/** What the user typed («13/11/2026», «13-11-2026», «13.11.2026» or the stored form) → «YYYY-MM-DD», or null. */
export function parseDisplayDate(text: string): string | null {
  const trimmed = text.trim();
  if (parseIsoDate(trimmed)) {
    return trimmed;
  }
  const match = /^(\d{1,2})[/.\-\s](\d{1,2})[/.\-\s](\d{4})$/.exec(trimmed);
  if (!match) {
    return null;
  }
  const [day, month, year] = [Number(match[1]), Number(match[2]), Number(match[3])];
  return valid(year, month, day) ? toIsoDate(year, month, day) : null;
}

/** 0 = Sunday … 6 = Saturday. */
export function weekdayOf(value: string): number {
  const parts = parseIsoDate(value);
  return parts ? new Date(Date.UTC(parts.year, parts.month - 1, parts.day)).getUTCDay() : 0;
}

export function weekdayName(value: string): string {
  return parseIsoDate(value) ? weekdayNames[weekdayOf(value)]! : '';
}

export function shiftMonth(year: number, month: number, delta: number): { year: number; month: number } {
  const index = year * 12 + (month - 1) + delta;
  return { year: Math.floor(index / 12), month: (index % 12 + 12) % 12 + 1 };
}

export function shiftDays(value: string, days: number): string {
  const parts = parseIsoDate(value);
  if (!parts) {
    return value;
  }
  return new Date(Date.UTC(parts.year, parts.month - 1, parts.day + days)).toISOString().slice(0, 10);
}

/** The weeks of a month, Saturday first; a cell outside the month is null. */
export function monthGrid(year: number, month: number): (number | null)[][] {
  const first = new Date(Date.UTC(year, month - 1, 1)).getUTCDay();
  const lead = (first + 1) % 7; // Saturday (6) → 0, Sunday (0) → 1 …
  const cells: (number | null)[] = [...Array.from({ length: lead }, () => null), ...Array.from({ length: daysInMonth(year, month) }, (_, i) => i + 1)];
  while (cells.length % 7 !== 0) {
    cells.push(null);
  }
  return Array.from({ length: cells.length / 7 }, (_, week) => cells.slice(week * 7, week * 7 + 7));
}

/** Whether a date is inside the optional [min, max] bounds (plain text comparison works for «YYYY-MM-DD»). */
export function withinBounds(value: string, min?: string | null, max?: string | null): boolean {
  return (!min || value >= min) && (!max || value <= max);
}
