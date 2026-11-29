import { monthLabel, shiftMonth } from '../lib/leadCalendar';
import { Icon } from './ui/Icon';

/** A month chooser: previous / next month, a month-and-year picker and «الشهر الحالي» (shared by the expense sheets). */
export function MonthBar({ month, currentMonth, onMonth }: { month: string; currentMonth: string; onMonth: (month: string) => void }) {
  return (
    <div className="month-controls" role="group" aria-label="الشهر">
      <button type="button" className="secondary icon-button" aria-label="الشهر السابق" onClick={() => onMonth(shiftMonth(month, -1))}>
        <Icon name="chevronRight" size={18} />
      </button>
      <label className="month-picker">
        <span className="month-name">{monthLabel(month)}</span>
        <input type="month" value={month} aria-label="اختر الشهر والسنة" onChange={(e) => e.target.value && onMonth(e.target.value)} />
      </label>
      <button type="button" className="secondary icon-button" aria-label="الشهر التالي" onClick={() => onMonth(shiftMonth(month, 1))}>
        <Icon name="chevronLeft" size={18} />
      </button>
      {month !== currentMonth && (
        <button type="button" className="ghost" onClick={() => onMonth(currentMonth)}>
          الشهر الحالي
        </button>
      )}
    </div>
  );
}
