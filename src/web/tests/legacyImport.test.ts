// Owner decision 2026-11-29: patients imported from the clinic's old daily sheet may have no age; every screen shows «العمر غير مسجل»
// (never a guessed number) through the one shared age formatter.
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { formatAge } from '../src/lib/patients.ts';

test('the age formatter: computed, recorded at registration, and not recorded (legacy import)', () => {
  assert.equal(formatAge({ kind: 'Computed', years: 34, recordedOn: null }), '34 سنة');
  assert.equal(formatAge({ kind: 'Recorded', years: 40, recordedOn: '2026-11-01' }), 'العمر المسجل عند التسجيل: 40 سنة (سُجّل في 2026-11-01)');
  assert.equal(formatAge({ kind: 'NotRecorded', years: 0, recordedOn: null }), 'العمر غير مسجل');
  assert.doesNotMatch(formatAge({ kind: 'NotRecorded', years: 0, recordedOn: null }), /\d/);
});
