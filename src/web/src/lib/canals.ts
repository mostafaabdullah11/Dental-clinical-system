// Root canal working lengths (Owner decision 2026-11-01): canals are simply numbered «قناة 1» … «قناة 5» — no anatomical names, no
// final file size — and each has one value, the working length in mm (the API's canal_number 1–5 + length_mm, unchanged). Pure
// functions so the add / remove / numbering rules are unit-tested.
import type { Measurement } from '../api/task3';

export const MAX_CANALS = 5;

export interface CanalRow {
  canalNumber: number;
  lengthMm: string;
  /** Already recorded for this case: kept as clinical history (its length can be changed, the canal is not removed). */
  saved: boolean;
}

export function canalLabel(canalNumber: number): string {
  return `قناة ${canalNumber}`;
}

/** The current length of every recorded canal (the latest row per canal), in canal order. */
export function canalRows(measurements: readonly Measurement[]): CanalRow[] {
  const latest = new Map<number, string>();
  [...measurements].sort((a, b) => a.recordedAt.localeCompare(b.recordedAt)).forEach((m) => latest.set(m.canalNumber, m.lengthMm));
  return [...latest.entries()].sort(([a], [b]) => a - b).map(([canalNumber, lengthMm]) => ({ canalNumber, lengthMm, saved: true }));
}

/** New canals take the next free numbers in order, so the list always reads قناة 1، قناة 2، … */
function renumber(rows: CanalRow[]): CanalRow[] {
  const used = new Set(rows.filter((r) => r.saved).map((r) => r.canalNumber));
  const free = Array.from({ length: MAX_CANALS }, (_, i) => i + 1).filter((n) => !used.has(n));
  let next = 0;
  return rows
    .map((r) => (r.saved ? r : { ...r, canalNumber: free[next++]! }))
    .sort((a, b) => a.canalNumber - b.canalNumber);
}

export function canAddCanal(rows: readonly CanalRow[]): boolean {
  return rows.length < MAX_CANALS;
}

/** «+ إضافة قناة»: one more canal, numbered next; never more than five. */
export function addCanal(rows: readonly CanalRow[]): CanalRow[] {
  return canAddCanal(rows) ? renumber([...rows, { canalNumber: 0, lengthMm: '', saved: false }]) : [...rows];
}

/** Removes a canal that is not saved yet; the remaining new canals close the gap (no «قناة 4» after «قناة 2»). */
export function removeCanal(rows: readonly CanalRow[], canalNumber: number): CanalRow[] {
  const target = rows.find((r) => r.canalNumber === canalNumber);
  return target && !target.saved ? renumber(rows.filter((r) => r !== target)) : [...rows];
}

export function setLength(rows: readonly CanalRow[], canalNumber: number, lengthMm: string): CanalRow[] {
  return rows.map((r) => (r.canalNumber === canalNumber ? { ...r, lengthMm } : r));
}

const length = /^\d{1,3}(\.\d{1,2})?$/;

/** What blocks saving (every canal needs a working length > 0 mm), or null. */
export function canalProblem(rows: readonly CanalRow[]): string | null {
  if (rows.length === 0) {
    return 'أضف قناة واحدة على الأقل.';
  }
  const missing = rows.find((r) => !length.test(r.lengthMm.trim()) || Number(r.lengthMm) <= 0);
  return missing ? `أدخل قياس العمل لـ«${canalLabel(missing.canalNumber)}» بالمليمتر (مثال: 20.5).` : null;
}

/** The body of PUT …/canal-measurements: canal number and working length only. */
export function canalRequest(rows: readonly CanalRow[]): { canals: { canalNumber: number; lengthMm: string }[] } {
  return { canals: rows.map((r) => ({ canalNumber: r.canalNumber, lengthMm: Number(r.lengthMm.trim()).toFixed(2) })) };
}
