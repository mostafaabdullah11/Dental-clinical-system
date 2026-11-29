import { useEffect, useRef, useState } from 'react';
import { api } from '../api/client';
import type { AvailabilitySlots } from '../api/task3';
import { useAuth } from '../auth/AuthContext';
import { formatClinicTime } from '../lib/time';
import {
  DURATION_MAX, DURATION_MIN, DURATION_PRESETS, durationLabel, formatLongDate, formatTime12, isPresetDuration, quickDays, type TimeOption,
} from '../lib/booking';
import { Icon } from './ui/Icon';

// The booking form's controls (Owner decision 2026-11-05, UI only): they produce the same date, time and duration values as before.

/** A date shown in natural Arabic; a click opens the browser calendar behind it (no raw mm/dd/yyyy placeholder on screen). */
export function CalendarButton({ value, onChange, placeholder, label, className }: {
  value: string;
  onChange: (date: string) => void;
  placeholder: string;
  label: string;
  className?: string;
}) {
  const input = useRef<HTMLInputElement>(null);
  const [nativeShown, setNativeShown] = useState(false);

  function openCalendar() {
    try {
      input.current?.showPicker();
    } catch {
      setNativeShown(true); // a browser without showPicker gets its own date input
    }
  }

  return (
    <span className={`calendar-button${className ? ` ${className}` : ''}`}>
      <button type="button" className={`date-display${value ? '' : ' empty'}`} onClick={openCalendar}>
        <Icon name="calendar" size={18} />
        <span>{value ? formatLongDate(value) : placeholder}</span>
      </button>
      <input ref={input} type="date" className={nativeShown ? 'date-native shown' : 'date-native'} value={value} tabIndex={nativeShown ? 0 : -1}
        aria-label={label} onChange={(e) => e.target.value && onChange(e.target.value)} />
    </span>
  );
}

/** Quick days (today, tomorrow, the rest of the week) plus the full calendar. */
export function DateField({ value, onChange, today }: { value: string; onChange: (date: string) => void; today: string }) {
  return (
    <div className="date-field">
      <div className="date-chips" role="radiogroup" aria-label="اختيار سريع للتاريخ">
        {quickDays(today).map((d) => (
          <button key={d.date} type="button" role="radio" aria-checked={value === d.date} className={`date-chip${value === d.date ? ' active' : ''}`}
            onClick={() => onChange(d.date)}>
            <span>{d.label}</span>
            <small>{new Date(`${d.date}T00:00:00Z`).toLocaleDateString('ar-EG', { timeZone: 'UTC', day: 'numeric', month: 'short' })}</small>
          </button>
        ))}
      </div>
      <CalendarButton value={value} onChange={onChange} placeholder="اختر التاريخ من التقويم" label="التاريخ" />
    </div>
  );
}

/** Start times of the day: the Doctor's working hours first, the rest after; an overlap is named, never hidden (overlaps are allowed). */
export function TimeField({ value, onChange, options, grouped }: { value: string; onChange: (time: string) => void; options: TimeOption[]; grouped: boolean }) {
  const text = (o: TimeOption) => `${o.label}${o.overlapsBooked ? ' — يتداخل مع موعد محجوز' : ''}`;
  const inHours = options.filter((o) => o.inHours);
  const other = options.filter((o) => !o.inHours);
  return (
    <select className="time-select" value={value} onChange={(e) => onChange(e.target.value)} required aria-label="الوقت">
      <option value="">اختر الوقت</option>
      {grouped && inHours.length > 0 ? (
        <>
          <optgroup label="ضمن ساعات عمل الطبيب">
            {inHours.map((o) => (
              <option key={o.value} value={o.value}>
                {text(o)}
              </option>
            ))}
          </optgroup>
          <optgroup label="خارج ساعات العمل">
            {other.map((o) => (
              <option key={o.value} value={o.value}>
                {text(o)}
              </option>
            ))}
          </optgroup>
        </>
      ) : (
        options.map((o) => (
          <option key={o.value} value={o.value}>
            {text(o)}
          </option>
        ))
      )}
    </select>
  );
}

/** The usual durations as a list, and «مدة أخرى» for any other whole number of minutes in the existing 1–480 range. */
export function DurationField({ value, onChange }: { value: string; onChange: (minutes: string) => void }) {
  const [custom, setCustom] = useState(!isPresetDuration(value));
  return (
    <div className="duration-field">
      <select value={custom ? 'other' : value} aria-label="مدة الموعد" onChange={(e) => {
        if (e.target.value === 'other') {
          setCustom(true);
        } else {
          setCustom(false);
          onChange(e.target.value);
        }
      }}>
        {DURATION_PRESETS.map((d) => (
          <option key={d} value={String(d)}>
            {durationLabel(d)}
          </option>
        ))}
        <option value="other">مدة أخرى…</option>
      </select>
      {custom && (
        <span className="duration-custom">
          <input type="number" inputMode="numeric" min={DURATION_MIN} max={DURATION_MAX} value={value} onChange={(e) => onChange(e.target.value)} required
            aria-label="المدة بالدقائق" />
          <span>دقيقة</span>
        </span>
      )}
    </div>
  );
}

/** The chosen Doctor's working ranges and booked ranges on the chosen day (the existing availability route); null until both are chosen. */
export function useDoctorDay(doctorId: string, day: string): AvailabilitySlots | null {
  const [data, setData] = useState<AvailabilitySlots | null>(null);
  useEffect(() => {
    setData(null);
    if (!doctorId || !day) {
      return;
    }
    let live = true;
    api.get<AvailabilitySlots>(`/api/sales/availability/slots?doctorId=${doctorId}&from=${day}&to=${day}`)
      .then((slots) => {
        if (live) {
          setData(slots);
        }
      })
      .catch(() => undefined); // guidance only: booking never depends on it
    return () => {
      live = false;
    };
  }, [doctorId, day]);
  return data;
}

/**
 * The chosen Doctor's working hours on the chosen day (the Manager's standing week, or a published exception week) and the
 * already-booked ranges. Guidance only: overlapping bookings stay allowed.
 */
export function SlotsHint({ slots }: { slots: AvailabilitySlots | null }) {
  const { me } = useAuth();
  if (!slots) {
    return <div className="hint">جارٍ تحميل ساعات عمل الطبيب…</div>;
  }
  return (
    <div className="slots-lines">
      <div className="hint">
        <strong>ساعات عمل الطبيب:</strong>{' '}
        {slots.ranges.length === 0 ? 'لا توجد ساعات عمل في هذا اليوم' : slots.ranges.map((r) => (
          <span key={`${r.date}-${r.start}`} className="time-chip">
            {formatTime12(r.start.slice(0, 5))} – {formatTime12(r.end.slice(0, 5))}
          </span>
        ))}
      </div>
      <div className="hint">
        <strong>محجوز:</strong>{' '}
        {slots.booked.length === 0 ? 'لا يوجد' : slots.booked.map((b) => (
          <span key={b.appointmentId} className="time-chip booked">
            {formatClinicTime(b.startAt, me?.clinicTimezone)} – {formatClinicTime(b.effectiveEndAt, me?.clinicTimezone)}
          </span>
        ))}
      </div>
    </div>
  );
}
