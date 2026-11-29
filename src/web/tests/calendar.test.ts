// The date picker's calendar rules (Owner decision 2026-11-13): plain «YYYY-MM-DD» dates, shown as «DD/MM/YYYY», never shifted by a
// timezone. `npm run test`.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import {
  arabicMonths, daysInMonth, formatDisplayDate, monthGrid, parseDisplayDate, parseIsoDate, shiftDays, shiftMonth, toIsoDate, weekdayHeaders,
  weekdayLetters, weekdayName, weekdayOf, withinBounds,
} from '../src/lib/calendar.ts';

test('a stored date is shown as day/month/year and typed dates are read back to the stored form', () => {
  assert.equal(formatDisplayDate('2026-11-13'), '13/11/2026');
  assert.equal(formatDisplayDate('2026-01-05'), '05/01/2026');
  assert.equal(formatDisplayDate(''), '');
  assert.equal(formatDisplayDate(null), '');
  assert.equal(formatDisplayDate('2026-02-30'), ''); // not a real date
  assert.equal(parseDisplayDate('13/11/2026'), '2026-11-13');
  assert.equal(parseDisplayDate('3/1/2026'), '2026-01-03');
  assert.equal(parseDisplayDate('13-11-2026'), '2026-11-13');
  assert.equal(parseDisplayDate('13.11.2026'), '2026-11-13');
  assert.equal(parseDisplayDate(' 2026-11-13 '), '2026-11-13');
  // Day first, never month first: 11/13 is not a date; a wrong day is refused rather than rolled over.
  assert.equal(parseDisplayDate('11/13/2026'), null);
  assert.equal(parseDisplayDate('31/04/2026'), null);
  assert.equal(parseDisplayDate('29/02/2027'), null);
  assert.equal(parseDisplayDate('29/02/2028'), '2028-02-29');
  assert.equal(parseDisplayDate('abc'), null);
  assert.deepEqual(parseIsoDate('2026-11-13'), { year: 2026, month: 11, day: 13 });
  assert.equal(parseIsoDate('13/11/2026'), null);
});

test('the chosen day never shifts: every day of a year round-trips through display and back', () => {
  for (let month = 1; month <= 12; month++) {
    for (let day = 1; day <= daysInMonth(2026, month); day++) {
      const iso = toIsoDate(2026, month, day);
      assert.equal(parseDisplayDate(formatDisplayDate(iso)), iso);
      assert.equal(shiftDays(shiftDays(iso, 1), -1), iso);
    }
  }
  // Month and year edges, including the days around a daylight-saving change, move by exactly one calendar day.
  assert.equal(shiftDays('2026-12-31', 1), '2027-01-01');
  assert.equal(shiftDays('2026-03-01', -1), '2026-02-28');
  assert.equal(shiftDays('2026-04-24', 1), '2026-04-25');
  assert.equal(shiftDays('2026-10-30', 1), '2026-10-31');
  assert.equal(shiftDays('2026-11-13', 7), '2026-11-20');
});

test('the month grid starts on Saturday and holds exactly the days of the month', () => {
  assert.deepEqual(weekdayHeaders, ['السبت', 'الأحد', 'الاثنين', 'الثلاثاء', 'الأربعاء', 'الخميس', 'الجمعة']);
  assert.equal(weekdayLetters.length, 7);
  assert.equal(arabicMonths.length, 12);
  // 13 November 2026 is a Friday: the last column of its week.
  assert.equal(weekdayOf('2026-11-13'), 5);
  assert.equal(weekdayName('2026-11-13'), 'الجمعة');
  const november = monthGrid(2026, 11);
  assert.ok(november.every((week) => week.length === 7));
  assert.deepEqual(november.flat().filter((d) => d !== null), Array.from({ length: 30 }, (_, i) => i + 1));
  assert.equal(november[0]!.indexOf(1), 1); // 1 November 2026 is a Sunday → second column
  assert.equal(november.find((week) => week.includes(13))!.indexOf(13), 6);
  // A month that starts on a Saturday fills the first column; February of a leap year has 29 days.
  assert.equal(monthGrid(2026, 8)[0]![0], 1); // 1 August 2026 is a Saturday
  assert.equal(monthGrid(2028, 2).flat().filter((d) => d !== null).length, 29);
  assert.equal(daysInMonth(2026, 2), 28);
});

test('months step across years and bounds are inclusive', () => {
  assert.deepEqual(shiftMonth(2026, 12, 1), { year: 2027, month: 1 });
  assert.deepEqual(shiftMonth(2026, 1, -1), { year: 2025, month: 12 });
  assert.deepEqual(shiftMonth(2026, 11, -14), { year: 2025, month: 9 });
  assert.equal(withinBounds('2026-11-13', '2026-11-13', '2026-11-13'), true);
  assert.equal(withinBounds('2026-11-12', '2026-11-13', null), false);
  assert.equal(withinBounds('2026-11-14', null, '2026-11-13'), false);
  assert.equal(withinBounds('2026-11-14', null, null), true);
});
