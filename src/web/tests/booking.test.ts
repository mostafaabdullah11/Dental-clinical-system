// The booking form's date / time / duration controls (Owner decision 2026-11-05, UI only). `npm run test`.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import {
  DURATION_PRESETS, combineStart, durationLabel, durationProblem, formatLongDate, formatTime12, isPresetDuration, quickDays, splitStart,
  timeOptions, withCurrent,
} from '../src/lib/booking.ts';
import { clinicLocalToIso } from '../src/lib/time.ts';

test('date and time join into exactly the value the former datetime-local field produced, so the API receives the same instant', () => {
  assert.equal(combineStart('2026-11-06', '18:30'), '2026-11-06T18:30');
  assert.equal(combineStart('2026-11-06', ''), null);
  assert.equal(combineStart('', '18:30'), null);
  assert.deepEqual(splitStart('2026-11-06T18:30'), { date: '2026-11-06', time: '18:30' });
  // Cairo is UTC+2 in November: 18:30 clinic time is 16:30Z — the same conversion as before (clinicLocalToIso is unchanged).
  assert.equal(clinicLocalToIso(combineStart('2026-11-06', '18:30')!, 'Africa/Cairo'), '2026-11-06T16:30:00.000Z');
});

test('times come every 5 minutes over the whole day, marked by the Doctor’s hours and by booked ranges, never removed', () => {
  const ranges = [{ date: '2026-11-06', start: '10:00:00', end: '14:00:00' }, { date: '2026-11-07', start: '08:00:00', end: '09:00:00' }];
  const booked = [{ startAt: '2026-11-06T10:00:00Z', effectiveEndAt: '2026-11-06T10:30:00Z' }]; // 12:00–12:30 in Cairo
  const options = timeOptions('2026-11-06', ranges, booked, 30, 'Africa/Cairo');
  assert.equal(options.length, 288);
  const at = (v: string) => options.find((o) => o.value === v)!;
  assert.equal(at('09:55').inHours, false);
  assert.equal(at('10:00').inHours, true);
  assert.equal(at('13:55').inHours, true);
  assert.equal(at('14:00').inHours, false); // the end is not a start inside the hours
  assert.equal(at('08:30').inHours, false); // another day's range does not count
  assert.equal(at('11:30').overlapsBooked, false); // 11:30–12:00 touches 12:00 but does not overlap
  assert.equal(at('11:35').overlapsBooked, true);
  assert.equal(at('12:25').overlapsBooked, true);
  assert.equal(at('12:30').overlapsBooked, false);
  assert.ok(at('18:30').label.includes('م') && at('09:00').label.includes('ص'));
  // A start off the 5-minute grid (an edited value) is kept as its own choice.
  assert.equal(withCurrent(options, '10:07')[0]!.value, '10:07');
  assert.equal(withCurrent(options, '10:05').length, 288);
});

test('durations: the usual presets in words, and any whole number 1–480 still accepted (the existing rule)', () => {
  assert.deepEqual([...DURATION_PRESETS], [15, 20, 30, 45, 60, 90, 120]);
  assert.equal(durationLabel(30), '30 دقيقة');
  assert.equal(durationLabel(60), 'ساعة');
  assert.equal(durationLabel(90), 'ساعة ونصف');
  assert.equal(durationLabel(120), 'ساعتان');
  assert.ok(isPresetDuration('45') && !isPresetDuration('50'));
  for (const ok of ['1', '50', '480']) {
    assert.equal(durationProblem(ok), null, ok);
  }
  for (const bad of ['0', '481', '', '2.5', '-5']) {
    assert.equal(durationProblem(bad), 'المدة رقم صحيح من 1 إلى 480 دقيقة.', bad);
  }
});

test('dates read naturally in Arabic: quick days and the long date', () => {
  const days = quickDays('2026-11-05');
  assert.equal(days.length, 7);
  assert.deepEqual(days.slice(0, 2).map((d) => d.label), ['اليوم', 'غداً']);
  assert.equal(days[2]!.date, '2026-11-07');
  assert.ok(formatLongDate('2026-11-05').includes('نوفمبر'));
  assert.ok(formatTime12('06:30').includes('ص'));
});

test('the form keeps every field and the one booking request; the schedule keeps its data', () => {
  const page = readFileSync(new URL('../src/pages/AppointmentsPage.tsx', import.meta.url), 'utf8');
  assert.equal(page.match(/api\.post\('\/api\/sales\/appointments',/g)?.length, 1);
  for (const member of ['patientId: patient?.id', 'doctorId,', 'startAt: clinicLocalToIso(start, zone)', 'durationMinutes:', 'reason,',
    'salesNotes: salesNotes.trim() || null', "kind: 'Standard' satisfies AppointmentKind,"]) {
    assert.ok(page.includes(member), member);
  }
  for (const label of ['المريض', 'الطبيب', 'التاريخ', 'الوقت', 'مدة الموعد', 'سبب الزيارة (يظهر للطبيب)', 'ملاحظات المبيعات (لا تظهر للطبيب)', 'حجز الموعد']) {
    assert.ok(page.includes(label), label);
  }
  const bookingForm = page.slice(page.indexOf('function BookingForm('), page.indexOf('function SlotsHint('));
  // Owner decision 2026-11-15: no «نوع الموعد» field — no label, no dropdown, no options, no state; the API's default (Standard) is sent.
  for (const gone of ['نوع الموعد', 'setKind', '<option value="ImplantFollowUp">', 'appointmentKindLabels']) {
    assert.ok(!bookingForm.includes(gone), gone);
  }
  // Time and duration sit together (the time list depends on the duration); Doctor and date span the row: no half-empty row.
  assert.ok(bookingForm.indexOf('<span>الوقت</span>') < bookingForm.indexOf('label="مدة الموعد"'));
  assert.ok(bookingForm.includes('<Field label="الطبيب" field="doctorId" error={error} className="wide">'));
  // The schedule still shows each appointment's type (historical and the Doctor's implant follow-ups stay readable).
  assert.ok(page.includes('<td data-label="النوع">{appointmentKindLabels[a.kind]}</td>'));
  assert.ok(!bookingForm.includes('type="datetime-local"')); // no raw combined field in the booking form
  assert.ok(page.includes('/api/sales/appointments?from=') && page.includes('<AppointmentStatusBadge status={a.status} />'));
});
