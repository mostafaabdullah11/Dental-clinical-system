import { useEffect, useRef } from 'react';
import { countsByDate, daysOfMonth, monthLabel, monthOf, shiftMonth, type LeadCalendar } from '../../lib/leadCalendar';
import { Icon } from '../ui/Icon';

/**
 * Leads by registration month and day (Owner decision 2026-11-21): previous / next month, a month picker and «الشهر الحالي», then the
 * month's days as one compact scrollable strip, each with the number of Leads registered that day; «كل الشهر» shows the whole month.
 * Days without new Leads stay selectable but quiet. The counts come from the server (clinic timezone, original registration time); when
 * they cannot be loaded the strip says so (with «إعادة المحاولة») and shows «—», never a misleading 0.
 */
export function MonthDayNav({ month, day, today, calendar, calendarError, onRetry, disabled = false, note, onMonth, onDay }: {
  month: string;
  day: string | null;
  today: string;
  calendar: LeadCalendar | null | undefined;
  calendarError?: unknown;
  onRetry?: () => void;
  disabled?: boolean;
  /** Why the list is not limited to the chosen month / day right now (follow-ups, search). */
  note?: string;
  onMonth: (month: string) => void;
  onDay: (day: string | null) => void;
}) {
  const failed = !!calendarError;
  const counts = countsByDate(failed ? null : calendar);
  const shown = !failed && calendar && calendar.month === month ? calendar : null;
  const known = shown !== null;
  const strip = useRef<HTMLDivElement>(null);
  const currentMonth = monthOf(today);

  // Keep the chosen day (or today) in view when the month opens.
  useEffect(() => {
    const target = strip.current?.querySelector<HTMLElement>('[aria-pressed="true"], .is-today');
    target?.scrollIntoView({ block: 'nearest', inline: 'center' });
  }, [month, day]);

  return (
    <div className={`month-day-nav${disabled ? ' is-disabled' : ''}`} aria-label="تنظيم العملاء حسب تاريخ التسجيل">
      <div className="month-bar">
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
        {failed ? (
          <span className="month-total month-total-error" role="alert">
            تعذّر تحميل أعداد الأيام
            {onRetry && (
              <button type="button" className="link" onClick={onRetry}>
                إعادة المحاولة
              </button>
            )}
          </span>
        ) : (
          <span className="month-total">{shown ? `${shown.total} عميل سُجّل في ${monthLabel(month)}` : '…'}</span>
        )}
      </div>
      <div className="day-strip" ref={strip} role="group" aria-label="أيام الشهر">
        <button type="button" className={`day-chip all${day === null ? ' active' : ''}`} aria-pressed={day === null} onClick={() => onDay(null)}>
          <span>كل الشهر</span>
          <small>{shown ? shown.total : failed ? '—' : '…'}</small>
        </button>
        {daysOfMonth(month).map((date) => {
          const count = counts.get(date) ?? 0;
          const selected = day === date;
          return (
            <button key={date} type="button" aria-pressed={selected} title={known ? `${count} عميل سُجّل في ${date}` : date} data-date={date}
              className={`day-chip${selected ? ' active' : ''}${known && count === 0 ? ' empty' : ''}${date === today ? ' is-today' : ''}`}
              onClick={() => onDay(selected ? null : date)}>
              <span>{Number(date.slice(8))}</span>
              <small>{known ? count : failed ? '—' : '…'}</small>
            </button>
          );
        })}
      </div>
      {disabled && note && <p className="hint month-day-note">{note}</p>}
    </div>
  );
}
