import { useEffect, useId, useRef, useState, type KeyboardEvent } from 'react';
import {
  arabicMonths, daysInMonth, formatDisplayDate, monthGrid, parseDisplayDate, parseIsoDate, shiftDays, shiftMonth, toIsoDate, weekdayHeaders,
  weekdayLetters, withinBounds,
} from '../../lib/calendar';
import { clinicToday } from '../../lib/time';
import { useAuth } from '../../auth/AuthContext';
import { Icon } from './Icon';

/**
 * The application's date field (Owner decision 2026-11-13): the value is the stored «YYYY-MM-DD» text, shown as «13/11/2026». The field
 * or its calendar button opens a month grid (Saturday first, Arabic month and weekday names, right-to-left); the date can also be typed.
 * Keyboard: arrows move by day / week, PageUp / PageDown by month, Enter chooses, Escape closes. No date library and no Date ↔ timezone
 * conversion, so the chosen day never shifts.
 */
export function DatePicker({ value, onChange, min, max, required, disabled, ariaLabel, placeholder = 'يوم/شهر/سنة', clearable = true, id }: {
  value: string;
  onChange: (value: string) => void;
  min?: string | null;
  max?: string | null;
  required?: boolean;
  disabled?: boolean;
  ariaLabel?: string;
  placeholder?: string;
  /** Offer «مسح» in the calendar (off for a field that must always hold a date). */
  clearable?: boolean;
  id?: string;
}) {
  const { me } = useAuth();
  const today = clinicToday(me?.clinicTimezone);
  const [open, setOpen] = useState(false);
  const [text, setText] = useState(formatDisplayDate(value));
  const [invalid, setInvalid] = useState(false);
  const selected = parseIsoDate(value);
  const start = selected ?? parseIsoDate(today)!;
  const [view, setView] = useState({ year: start.year, month: start.month });
  const [focusDay, setFocusDay] = useState(value || today);
  const root = useRef<HTMLDivElement>(null);
  const grid = useRef<HTMLDivElement>(null);
  /** Focus moves into the grid only when the keyboard asked for it, so typing in the field is never interrupted. */
  const focusGrid = useRef(false);
  const popupId = useId();

  useEffect(() => {
    setText(formatDisplayDate(value));
    setInvalid(false);
  }, [value]);

  // Close on a click outside or on Escape anywhere in the field.
  useEffect(() => {
    if (!open) {
      return;
    }
    const onDown = (event: MouseEvent) => {
      if (root.current && !root.current.contains(event.target as Node)) {
        setOpen(false);
      }
    };
    document.addEventListener('mousedown', onDown);
    return () => document.removeEventListener('mousedown', onDown);
  }, [open]);

  useEffect(() => {
    if (open && focusGrid.current) {
      focusGrid.current = false;
      grid.current?.querySelector<HTMLButtonElement>('button[tabindex="0"]')?.focus();
    }
  }, [open, focusDay, view]);

  function show(intoGrid = false) {
    const base = parseIsoDate(value) ?? parseIsoDate(today)!;
    setView({ year: base.year, month: base.month });
    setFocusDay(value || today);
    focusGrid.current = intoGrid;
    setOpen(true);
  }

  function choose(next: string) {
    if (!withinBounds(next, min, max)) {
      return;
    }
    onChange(next);
    setOpen(false);
  }

  /** What was typed is taken when it is a real date inside the bounds; otherwise the field says so and keeps the stored value. */
  function commitText() {
    if (!text.trim()) {
      setInvalid(false);
      if (value) {
        onChange('');
      }
      return;
    }
    const parsed = parseDisplayDate(text);
    if (parsed && withinBounds(parsed, min, max)) {
      setInvalid(false);
      if (parsed !== value) {
        onChange(parsed);
      } else {
        setText(formatDisplayDate(value));
      }
    } else {
      setInvalid(true);
    }
  }

  function moveFocus(days: number) {
    const next = shiftDays(focusDay, days);
    const parts = parseIsoDate(next)!;
    focusGrid.current = true;
    setFocusDay(next);
    setView({ year: parts.year, month: parts.month });
  }

  function moveMonth(delta: number, keyboard = false) {
    const target = shiftMonth(view.year, view.month, delta);
    const day = Math.min(parseIsoDate(focusDay)?.day ?? 1, daysInMonth(target.year, target.month));
    focusGrid.current = keyboard;
    setView(target);
    setFocusDay(toIsoDate(target.year, target.month, day));
  }

  function onGridKey(event: KeyboardEvent) {
    // The grid is laid out right-to-left: the next day is to the left.
    const steps: Record<string, () => void> = {
      ArrowLeft: () => moveFocus(1),
      ArrowRight: () => moveFocus(-1),
      ArrowDown: () => moveFocus(7),
      ArrowUp: () => moveFocus(-7),
      PageDown: () => moveMonth(1, true),
      PageUp: () => moveMonth(-1, true),
      Escape: () => setOpen(false),
    };
    const step = steps[event.key];
    if (step) {
      event.preventDefault();
      step();
    }
  }

  const years = Array.from({ length: 21 }, (_, i) => view.year - 10 + i);

  return (
    <div className={`date-picker${open ? ' open' : ''}${invalid ? ' invalid' : ''}`} ref={root}
      onKeyDown={(e) => {
        if (e.key === 'Escape' && open) {
          e.stopPropagation();
          setOpen(false);
        }
      }}>
      <div className="date-picker-field">
        <input id={id} type="text" inputMode="numeric" autoComplete="off" value={text} placeholder={placeholder} required={required} disabled={disabled}
          aria-label={ariaLabel} aria-invalid={invalid || undefined} aria-haspopup="dialog" aria-expanded={open} aria-controls={open ? popupId : undefined}
          onChange={(e) => setText(e.target.value)} onBlur={commitText} onClick={() => !open && !disabled && show()}
          onKeyDown={(e) => {
            if (e.key === 'Enter') {
              e.preventDefault();
              commitText();
            } else if (e.key === 'ArrowDown') {
              e.preventDefault();
              show(true);
            }
          }} />
        <button type="button" className="date-picker-toggle" aria-label={open ? 'إغلاق التقويم' : 'فتح التقويم'} disabled={disabled}
          onClick={(e) => (open ? setOpen(false) : show(e.detail === 0))}>
          <Icon name="calendar" size={18} />
        </button>
      </div>
      {invalid && <span className="date-picker-error">تاريخ غير صحيح — اكتب يوم/شهر/سنة أو اختر من التقويم.</span>}

      {open && (
        <div className="date-picker-popup" id={popupId} role="dialog" aria-label="اختيار التاريخ">
          <div className="date-picker-head">
            <button type="button" className="icon-button" aria-label="الشهر السابق" onClick={() => moveMonth(-1)}>
              <Icon name="chevronRight" size={18} />
            </button>
            <div className="date-picker-title">
              <select aria-label="الشهر" value={view.month}
                onChange={(e) => setView({ ...view, month: Number(e.target.value) })}>
                {arabicMonths.map((name, i) => (
                  <option key={name} value={i + 1}>
                    {name}
                  </option>
                ))}
              </select>
              <select aria-label="السنة" value={view.year} onChange={(e) => setView({ ...view, year: Number(e.target.value) })}>
                {years.map((y) => (
                  <option key={y} value={y}>
                    {y}
                  </option>
                ))}
              </select>
            </div>
            <button type="button" className="icon-button" aria-label="الشهر التالي" onClick={() => moveMonth(1)}>
              <Icon name="chevronLeft" size={18} />
            </button>
          </div>

          <div className="date-picker-grid" role="grid" aria-label={`${arabicMonths[view.month - 1]} ${view.year}`} ref={grid} onKeyDown={onGridKey}>
            <div className="date-picker-week head" role="row">
              {weekdayHeaders.map((d, i) => (
                <span key={d} role="columnheader" title={d} aria-label={d}>
                  {weekdayLetters[i]}
                </span>
              ))}
            </div>
            {monthGrid(view.year, view.month).map((week, w) => (
              <div className="date-picker-week" role="row" key={w}>
                {week.map((day, i) => {
                  if (day === null) {
                    return <span key={i} role="gridcell" className="blank" />;
                  }
                  const iso = toIsoDate(view.year, view.month, day);
                  const allowed = withinBounds(iso, min, max);
                  const inFocusMonth = parseIsoDate(focusDay)?.year === view.year && parseIsoDate(focusDay)?.month === view.month;
                  const tabbable = inFocusMonth ? iso === focusDay : day === 1;
                  return (
                    <button key={i} type="button" role="gridcell" tabIndex={tabbable ? 0 : -1} disabled={!allowed}
                      className={`day${iso === value ? ' selected' : ''}${iso === today ? ' today' : ''}`}
                      aria-selected={iso === value} aria-current={iso === today ? 'date' : undefined} aria-label={formatDisplayDate(iso)}
                      onClick={() => choose(iso)} onFocus={() => setFocusDay(iso)}>
                      {day}
                    </button>
                  );
                })}
              </div>
            ))}
          </div>

          <div className="date-picker-foot">
            <button type="button" className="link" disabled={!withinBounds(today, min, max)} onClick={() => choose(today)}>
              اليوم
            </button>
            {clearable && !required && value && (
              <button type="button" className="link" onClick={() => {
                onChange('');
                setOpen(false);
              }}>
                مسح
              </button>
            )}
          </div>
        </div>
      )}
    </div>
  );
}
