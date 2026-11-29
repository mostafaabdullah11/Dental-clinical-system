// Root canal working lengths (Owner decision 2026-11-01): numbered canals 1–5, working length only. `npm run test`.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import type { Measurement } from '../src/api/task3.ts';
import * as canals from '../src/lib/canals.ts';
import { addCanal, canAddCanal, canalLabel, canalProblem, canalRequest, canalRows, MAX_CANALS, removeCanal, setLength } from '../src/lib/canals.ts';

const measured = (canalNumber: number, lengthMm: string, recordedAt: string): Measurement => ({
  id: `m${canalNumber}${recordedAt}`, canalNumber, lengthMm, recordedInVisitId: 'v', recordedBy: { id: 'd', name: 'د. س' }, recordedAt,
});

test('canals are simply «قناة 1» … «قناة 5» — no anatomical names', () => {
  const labels = Array.from({ length: MAX_CANALS }, (_, i) => canalLabel(i + 1));
  assert.deepEqual(labels, ['قناة 1', 'قناة 2', 'قناة 3', 'قناة 4', 'قناة 5']);
  for (const label of labels) {
    assert.doesNotMatch(label, /MB|DB|ML|DL|\bP\b|شدقي|حنكي|أنسي|بعيد|لساني/);
  }
});

test('canals are added one by one, numbered in order, never more than five', () => {
  let rows = canalRows([]);
  for (let i = 0; i < 7; i++) {
    rows = addCanal(rows);
  }
  assert.equal(rows.length, MAX_CANALS);
  assert.deepEqual(rows.map((r) => r.canalNumber), [1, 2, 3, 4, 5]);
  assert.equal(canAddCanal(rows), false);
});

test('a working length is entered for each canal; removing an unsaved canal keeps the numbering clean', () => {
  let rows = addCanal(addCanal(addCanal([])));
  rows = setLength(setLength(setLength(rows, 1, '20.0'), 2, '19.5'), 3, '20.5');
  assert.deepEqual(rows.map((r) => [r.canalNumber, r.lengthMm]), [[1, '20.0'], [2, '19.5'], [3, '20.5']]);
  rows = removeCanal(rows, 2);
  assert.deepEqual(rows.map((r) => [r.canalNumber, r.lengthMm]), [[1, '20.0'], [2, '20.5']]); // the old «قناة 3» becomes «قناة 2»
  assert.deepEqual(canalRequest(rows), { canals: [{ canalNumber: 1, lengthMm: '20.00' }, { canalNumber: 2, lengthMm: '20.50' }] });
});

test('a saved canal is clinical history: it stays (its length can change); new canals fill the free numbers', () => {
  const saved = canalRows([measured(1, '18.50', '2026-11-01T09:00:00Z'), measured(2, '19.00', '2026-11-01T09:00:00Z'),
    measured(1, '18.00', '2026-11-01T10:00:00Z')]);
  assert.deepEqual(saved.map((r) => [r.canalNumber, r.lengthMm, r.saved]), [[1, '18.00', true], [2, '19.00', true]]); // latest per canal
  assert.deepEqual(removeCanal(saved, 1), saved);
  let rows = addCanal(addCanal(saved));
  assert.deepEqual(rows.map((r) => r.canalNumber), [1, 2, 3, 4]);
  rows = removeCanal(rows, 3);
  assert.deepEqual(rows.map((r) => [r.canalNumber, r.saved]), [[1, true], [2, true], [3, false]]);
  assert.equal(setLength(saved, 2, '19.50')[1]!.lengthMm, '19.50');
});

test('only the working length is requested: a missing or invalid length blocks saving, nothing else is asked', () => {
  assert.equal(canalProblem([]), 'أضف قناة واحدة على الأقل.');
  const rows = setLength(addCanal(addCanal([])), 1, '21');
  assert.equal(canalProblem(rows), 'أدخل قياس العمل لـ«قناة 2» بالمليمتر (مثال: 20.5).');
  assert.equal(canalProblem(setLength(rows, 2, '0')), 'أدخل قياس العمل لـ«قناة 2» بالمليمتر (مثال: 20.5).');
  assert.equal(canalProblem(setLength(rows, 2, '19.5')), null);
  // The request carries canal number and working length only — no anatomical name, no final file size.
  const body = canalRequest(setLength(rows, 2, '19.5'));
  assert.deepEqual(Object.keys(body.canals[0]!).sort(), ['canalNumber', 'lengthMm']);
  assert.ok(!Object.keys(canals).some((name) => /file|size|anatom/i.test(name)));
});
