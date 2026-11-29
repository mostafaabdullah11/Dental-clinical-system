import { useAuth } from '../../auth/AuthContext';
import { shiftDays } from '../../lib/calendar';
import { clinicToday } from '../../lib/time';
import { DatePicker } from '../ui/DatePicker';
import { Icon } from '../ui/Icon';

/** The day picker of «إدارة اليوم» and the Daily Sheet: previous / next day, a calendar and «اليوم». */
export function DayNav({ day, onDay }: { day: string; onDay: (day: string) => void }) {
  const { me } = useAuth();
  const today = clinicToday(me?.clinicTimezone);
  return (
    <div className="day-nav" role="group" aria-label="اليوم">
      <button type="button" className="secondary icon-button" aria-label="اليوم السابق" onClick={() => onDay(shiftDays(day, -1))}>
        <Icon name="chevronRight" size={18} />
      </button>
      <DatePicker value={day} onChange={(d) => d && onDay(d)} clearable={false} ariaLabel="اختر اليوم" />
      <button type="button" className="secondary icon-button" aria-label="اليوم التالي" onClick={() => onDay(shiftDays(day, 1))}>
        <Icon name="chevronLeft" size={18} />
      </button>
      <button type="button" className={`secondary today-button${day === today ? ' current' : ''}`} aria-pressed={day === today} onClick={() => onDay(today)}>
        اليوم
      </button>
    </div>
  );
}
