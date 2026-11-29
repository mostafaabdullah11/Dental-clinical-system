import type { WorkingHoursRange } from '../api/task3';
import { weekdayLabels, weekdayOrder } from '../lib/procedures';

/** Client-side check before saving (the server still refuses overlaps with 409): every range ends after it starts, no overlap in a day. */
export function workingHoursProblem(ranges: WorkingHoursRange[]): string | null {
  for (const r of ranges) {
    if (!r.start || !r.end || r.end <= r.start) {
      return 'كل فترة يجب أن تنتهي بعد بدايتها.';
    }
  }
  for (const day of weekdayOrder) {
    const sorted = ranges.filter((r) => r.weekday === day).sort((a, b) => a.start.localeCompare(b.start));
    for (let i = 1; i < sorted.length; i++) {
      if (sorted[i]!.start < sorted[i - 1]!.end) {
        return `فترات يوم ${weekdayLabels[day]} متداخلة.`;
      }
    }
  }
  return null;
}

/**
 * The Doctor's standing working week (Owner decision 2026-10-31): the Manager sets it when creating the Doctor and changes it later.
 * Each day is off or has one or more time ranges. The Doctor only reads it («جدولي»).
 */
export function WorkingHoursEditor({ value, onChange }: { value: WorkingHoursRange[]; onChange: (ranges: WorkingHoursRange[]) => void }) {
  const update = (index: number, patch: Partial<WorkingHoursRange>) => onChange(value.map((r, i) => (i === index ? { ...r, ...patch } : r)));

  return (
    <div className="hours-editor">
      {weekdayOrder.map((day) => {
        const indexed = value.map((r, i) => ({ r, i })).filter(({ r }) => r.weekday === day);
        return (
          <div key={day} className={`hours-day${indexed.length ? ' on' : ''}`}>
            <label className="checkbox">
              <input
                type="checkbox"
                checked={indexed.length > 0}
                onChange={(e) => onChange(e.target.checked ? [...value, { weekday: day, start: '09:00', end: '17:00' }] : value.filter((r) => r.weekday !== day))}
              />
              {weekdayLabels[day]}
            </label>
            <div className="hours-ranges">
              {indexed.length === 0 && <span className="muted">إجازة</span>}
              {indexed.map(({ r, i }) => (
                <span key={i} className="hours-range">
                  <input type="time" value={r.start.slice(0, 5)} onChange={(e) => update(i, { start: e.target.value })} aria-label={`بداية ${weekdayLabels[day]}`} />
                  <span>إلى</span>
                  <input type="time" value={r.end.slice(0, 5)} onChange={(e) => update(i, { end: e.target.value })} aria-label={`نهاية ${weekdayLabels[day]}`} />
                  <button type="button" className="link danger" onClick={() => onChange(value.filter((_, j) => j !== i))}>
                    حذف
                  </button>
                </span>
              ))}
              {indexed.length > 0 && (
                <button type="button" className="link" onClick={() => onChange([...value, { weekday: day, start: '17:00', end: '21:00' }])}>
                  + فترة أخرى
                </button>
              )}
            </div>
          </div>
        );
      })}
    </div>
  );
}
