// «مصاريف المعمل» / «مصاريف الزراعة» (Owner decision 2026-11-21). Pure helpers (no React, no network) so the behaviour is unit-tested;
// every figure comes from the server (the current Fixed Lab revision of each case) and nothing is computed into a payment or an expense.
import { label } from '../api/task3.ts';
import { daysOfMonth } from './leadCalendar.ts';

/** «تفاصيل التركيبة»: the stored type / material of the case in Arabic ("كامل · أكريليك"), or null when none was recorded. */
export function prosthesisDetails(row: { material: string | null; prosthesisType: string | null }): string | null {
  const details = [row.prosthesisType, row.material].filter((v): v is string => Boolean(v)).map(label);
  return details.length > 0 ? details.join(' · ') : null;
}

/** "تركيبات ثابتة — زيركونيا" / "تركيبات متحركة — كامل · أكريليك": the procedure and its stored material / type, in Arabic. */
export function prosthesisLabel(row: { procedureName: string; material: string | null; prosthesisType: string | null }): string {
  const details = prosthesisDetails(row);
  return details ? `${row.procedureName} — ${details}` : row.procedureName;
}

/** `from` / `to` of one month for the sheet routes. */
export function monthRange(month: string): { from: string; to: string } {
  const days = daysOfMonth(month);
  return { from: days[0]!, to: days[days.length - 1]! };
}

/** The sheets' filters: they work together and are applied on the server (date range, Doctor, patient name / code, page). */
export interface SheetFilters {
  from: string;
  to: string;
  /** '' = «كل الأطباء». */
  doctorId: string;
  q: string;
  page: number;
}

export const SHEET_PAGE_SIZE = 50;

/** The default filters: the whole current clinic month, every Doctor, no search, the first page. */
export function defaultSheetFilters(today: string): SheetFilters {
  return { ...monthRange(today.slice(0, 7)), doctorId: '', q: '', page: 1 };
}

/** True when anything differs from the defaults (shows «مسح الفلاتر»). */
export function sheetFiltered(filters: SheetFilters, today: string): boolean {
  const d = defaultSheetFilters(today);
  return filters.from !== d.from || filters.to !== d.to || filters.doctorId !== '' || filters.q.trim() !== '';
}

/** The query string of `GET /api/{sales|manager}/{lab|implant}-expenses` — a Doctor by id, never by name. */
export function sheetQuery(filters: SheetFilters, pageSize = SHEET_PAGE_SIZE): string {
  const params = new URLSearchParams({ from: filters.from, to: filters.to });
  if (filters.doctorId) {
    params.set('doctorId', filters.doctorId);
  }
  if (filters.q.trim()) {
    params.set('q', filters.q.trim());
  }
  params.set('page', String(filters.page));
  params.set('pageSize', String(pageSize));
  return params.toString();
}

/** The number of pages for a filtered count (at least one). */
export function pageCount(totalCount: number, pageSize: number): number {
  return Math.max(1, Math.ceil(totalCount / pageSize));
}
