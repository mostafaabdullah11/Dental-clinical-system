// The Doctor's visual tooth chart (Owner decisions 2026-11-01 and 2026-11-13): quadrant labels 1–8 / A–E over the FDI codes the API
// stores. `npm run test`.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { toggleTooth } from '../src/lib/procedures.ts';
import type { ProcedureType } from '../src/api/task3.ts';
import {
  caseWhere, chartLayout, dentitionFor, dentitionOf, quadrantLabels, quadrantOf, sortTeeth, teethForFlow, teethText, toothId, toothKind, toothLabel,
  toothName, toothPaths, toothStep, type Quadrant,
} from '../src/lib/teeth.ts';

const quadrants: Quadrant[] = ['upperRight', 'upperLeft', 'lowerRight', 'lowerLeft'];

test('the permanent chart draws 32 separate teeth, numbered 1–8 in each of the four quadrants', () => {
  const layout = chartLayout('permanent');
  assert.equal(layout.teeth.length, 32);
  assert.equal(new Set(layout.teeth.map((t) => t.id)).size, 32); // 32 stable identities, although only eight labels exist
  for (const quadrant of quadrants) {
    const own = layout.teeth.filter((t) => t.quadrant === quadrant);
    assert.deepEqual(own.map((t) => t.label).sort(), ['1', '2', '3', '4', '5', '6', '7', '8'], quadrant);
  }
  const upper = layout.teeth.filter((t) => t.jaw === 'upper');
  const lower = layout.teeth.filter((t) => t.jaw === 'lower');
  // Left to right as the dentist faces the patient, both jaws read 8 … 1 | 1 … 8.
  const reading = ['8', '7', '6', '5', '4', '3', '2', '1', '1', '2', '3', '4', '5', '6', '7', '8'];
  assert.deepEqual(upper.map((t) => t.label), reading);
  assert.deepEqual(lower.map((t) => t.label), reading);
  // Every tooth is its own click target: inside the drawing, with a drawn outline, never overlapping its neighbour.
  for (const row of [upper, lower]) {
    for (let i = 1; i < row.length; i++) {
      assert.ok(row[i]!.x >= row[i - 1]!.x + row[i - 1]!.width, `${row[i]!.id} overlaps ${row[i - 1]!.id}`);
    }
  }
  for (const t of layout.teeth) {
    assert.ok(t.x >= 0 && t.x + t.width <= layout.width && t.y >= 0 && t.y + t.height <= layout.height, t.id);
    assert.ok(toothPaths[t.kind].startsWith('M'), t.kind);
  }
  // Upper crowns sit above lower crowns (two jaws), molars are the widest teeth.
  assert.ok(Math.max(...upper.map((t) => t.y + t.height)) < Math.min(...lower.map((t) => t.y)));
  assert.equal(toothKind('16'), 'molar');
  assert.equal(toothKind('14'), 'premolar');
  assert.equal(toothKind('13'), 'canine');
  assert.equal(toothKind('12'), 'lateral');
  assert.equal(toothKind('11'), 'central');
});

test('the patient\'s right is on the viewer\'s left and tooth 1 is next to the midline in every quadrant', () => {
  for (const dentition of ['permanent', 'primary'] as const) {
    const layout = chartLayout(dentition);
    const far = dentition === 'permanent' ? '8' : 'E';
    for (const t of layout.teeth) {
      const right = t.quadrant === 'upperRight' || t.quadrant === 'lowerRight';
      // Patient-right quadrants are drawn left of the midline, patient-left quadrants right of it — never mirrored by the RTL page.
      assert.equal(t.x + t.width / 2 < layout.midline, right, `${t.id} side`);
      assert.equal(t.jaw, t.quadrant.startsWith('upper') ? 'upper' : 'lower', `${t.id} jaw`);
    }
    for (const quadrant of quadrants) {
      const own = layout.teeth.filter((t) => t.quadrant === quadrant);
      const distance = (label: string) => Math.abs(own.find((t) => t.label === label)!.x + own.find((t) => t.label === label)!.width / 2 - layout.midline);
      const first = dentition === 'permanent' ? '1' : 'A';
      assert.ok(distance(first) < distance(far), `${quadrant}: ${first} is nearest the midline, ${far} the farthest`);
      // The label grows as the tooth gets farther from the midline.
      const byDistance = [...own].sort((a, b) => Math.abs(a.x + a.width / 2 - layout.midline) - Math.abs(b.x + b.width / 2 - layout.midline));
      assert.deepEqual(byDistance.map((t) => t.label), [...byDistance.map((t) => t.label)].sort(), quadrant);
    }
    // One caption per quadrant, over the upper jaw and under the lower one, on its own side.
    assert.deepEqual(layout.quadrants.map((q) => q.label).sort(), Object.values(quadrantLabels).sort());
    for (const q of layout.quadrants) {
      assert.equal(q.x < layout.midline, q.key.endsWith('Right'), q.key);
    }
  }
});

test('a label maps to four different stored teeth, one per quadrant, and back', () => {
  // The same visible «1» is four distinct teeth; the stored FDI code keeps them apart.
  assert.deepEqual(quadrants.map((q) => toothId(q, '1')), ['11', '21', '41', '31']);
  assert.deepEqual(quadrants.map((q) => toothId(q, '8')), ['18', '28', '48', '38']);
  assert.deepEqual(quadrants.map((q) => toothId(q, 'A')), ['51', '61', '81', '71']);
  assert.deepEqual(quadrants.map((q) => toothId(q, 'e')), ['55', '65', '85', '75']);
  for (const dentition of ['permanent', 'primary'] as const) {
    for (const t of chartLayout(dentition).teeth) {
      assert.equal(toothId(t.quadrant, t.label), t.id, t.id);
      assert.equal(quadrantOf(t.id), t.quadrant, t.id);
      assert.equal(toothLabel(t.id), t.label, t.id);
    }
  }
  // Earlier Universal numbering (1–32, A–T) is gone: stored FDI 16 is «علوي يمين — 6», not «3».
  assert.equal(toothLabel('16'), '6');
  assert.equal(toothName('16'), 'علوي يمين — 6');
  assert.equal(toothName('11'), 'علوي يمين — 1');
  assert.equal(toothName('21'), 'علوي يسار — 1');
  assert.equal(toothName('41'), 'سفلي يمين — 1');
  assert.equal(toothName('31'), 'سفلي يسار — 1');
  assert.equal(toothName('55'), 'علوي يمين — E');
  assert.equal(toothName('71'), 'سفلي يسار — A');
  assert.equal(toothId('upperRight', '9'), null);
  assert.equal(toothId('upperRight', 'F'), null);
  assert.equal(toothLabel('99'), '99'); // an unknown stored value is shown as stored, never hidden
  assert.equal(toothName('99'), '99');
  assert.equal(quadrantOf('99'), null);
});

test('baby teeth are a separate chart labelled A–E in each quadrant', () => {
  const layout = chartLayout('primary');
  assert.equal(layout.teeth.length, 20);
  assert.equal(new Set(layout.teeth.map((t) => t.id)).size, 20);
  assert.deepEqual(layout.teeth.filter((t) => t.jaw === 'upper').map((t) => t.label).join(''), 'EDCBAABCDE');
  assert.deepEqual(layout.teeth.filter((t) => t.jaw === 'lower').map((t) => t.label).join(''), 'EDCBAABCDE');
  assert.equal(toothLabel('55'), 'E');
  assert.equal(toothLabel('51'), 'A');
  assert.equal(toothLabel('85'), 'E');
  assert.ok(layout.teeth.every((t) => dentitionOf(t.id) === 'primary' && /^[5-8][1-5]$/.test(t.id)));
});

test('baby teeth are not part of the permanent chart (outside Pediatric) and vice versa', () => {
  const permanent = new Set(chartLayout('permanent').teeth.map((t) => t.id));
  const primary = new Set(chartLayout('primary').teeth.map((t) => t.id));
  assert.ok([...primary].every((id) => !permanent.has(id)));
  assert.ok(![...permanent].some((id) => dentitionOf(id) === 'primary'));
  // Leaving «أطفال» keeps permanent teeth only; entering it starts on the baby teeth.
  assert.deepEqual(teethForFlow(['16', '54', '75'], false), ['16']);
  assert.deepEqual(teethForFlow(['16', '54', '75'], true), ['54', '75']);
});

test('teeth are selected one by one across quadrants and always read back with their quadrant', () => {
  let selected: string[] = [];
  selected = toggleTooth(selected, toothId('upperRight', '6')!, false);
  selected = toggleTooth(selected, toothId('upperLeft', '6')!, false);
  assert.deepEqual(selected, ['16', '26']);
  assert.equal(teethText(selected), 'علوي يمين — 6 · علوي يسار — 6');
  selected = toggleTooth(selected, toothId('upperRight', '6')!, false); // a second tap clears the highlight
  assert.deepEqual(selected, ['26']);
  assert.deepEqual(toggleTooth(['26'], toothId('lowerLeft', '6')!, true), ['36']); // single: the new tooth replaces the old one
  // Reading order: upper right, upper left, lower right, lower left; inside a quadrant from the midline outwards.
  assert.deepEqual(sortTeeth(['48', '18', '55', '21', '11', '31']), ['11', '18', '55', '21', '48', '31']);
  assert.equal(teethText(['46', '11', '13', '21']), 'علوي يمين — 1، 3 · علوي يسار — 1 · سفلي يمين — 6');
  // A saved summary never shows a bare «1»: the same label in four quadrants stays four readable teeth.
  assert.equal(teethText(['11', '21', '31', '41']), 'علوي يمين — 1 · علوي يسار — 1 · سفلي يمين — 1 · سفلي يسار — 1');
  // History: a case recorded on an area instead of teeth (earlier prosthetics / cleaning) is still readable.
  assert.equal(caseWhere([], 'الفك العلوي'), 'الفك العلوي');
  assert.equal(caseWhere(['16'], null), 'علوي يمين — 6');
  assert.equal(caseWhere([], null), '');
});

const procedure = (code: string, teeth: ProcedureType['optionDefinition']['teeth'], area?: 'none' | 'fullMouth'): ProcedureType =>
  ({ code, name: code, category: 'X', labModel: 'General', optionDefinition: { teeth, ...(area ? { area } : {}), fields: [] } });

test('the treatment type comes first: no chart before it, then the chart its group calls for', () => {
  assert.deepEqual(toothStep('', undefined), { state: 'choose-treatment' });
  // Any treatment except «أطفال» → permanent teeth only, with the procedure's own rule.
  assert.deepEqual(toothStep('endo', procedure('RootCanal', 'single')), { state: 'chart', dentition: 'permanent', mode: 'single', allowArea: false });
  // Fixed and removable prosthetics: teeth only, at least one — never an area (Owner decision 2026-11-13).
  assert.deepEqual(toothStep('fixed', procedure('FixedProsthetics', 'required', 'none')), { state: 'chart', dentition: 'permanent', mode: 'required', allowArea: false });
  assert.deepEqual(toothStep('removable', procedure('RemovableProsthetics', 'required', 'none')),
    { state: 'chart', dentition: 'permanent', mode: 'required', allowArea: false });
  // Cleaning and cosmetic: no tooth step at all — not even while the kind of cleaning is still being chosen.
  assert.deepEqual(toothStep('cleaning', undefined), { state: 'no-tooth' });
  for (const code of ['ScalingCleaning', 'DeepCleaning', 'Polishing', 'LaserBleaching']) {
    assert.deepEqual(toothStep('cleaning', procedure(code, 'none', 'fullMouth')), { state: 'no-tooth' }, code);
  }
  assert.deepEqual(toothStep('ortho', procedure('Orthodontics', 'none')), { state: 'no-tooth' });
  // «أطفال» → baby teeth only, already while its procedure is being chosen.
  assert.deepEqual(toothStep('pediatric', undefined), { state: 'chart', dentition: 'primary', mode: 'optional', allowArea: false });
  assert.deepEqual(toothStep('pediatric', procedure('PediatricPulpotomy', 'optional')), { state: 'chart', dentition: 'primary', mode: 'optional', allowArea: true });
  assert.equal(dentitionFor(true), 'primary');
  assert.equal(dentitionFor(false), 'permanent');
});

test('the chart is drawn as crowns in scalloped gums, with a number pill row above and below', () => {
  for (const dentition of ['permanent', 'primary'] as const) {
    const layout = chartLayout(dentition);
    const upper = layout.teeth.filter((t) => t.jaw === 'upper');
    const lower = layout.teeth.filter((t) => t.jaw === 'lower');
    // One gum band per jaw: closed path, an arch over every crown (plus the two rounded corners).
    for (const [jaw, row] of [['upper', upper], ['lower', lower]] as const) {
      const path = layout.gums[jaw];
      assert.match(path, /^M[\d.]+ [\d.]+ /);
      assert.ok(path.endsWith('Z'));
      assert.equal((path.match(/Q/g) ?? []).length, row.length + 2, `${dentition} ${jaw}`);
    }
    // Pills sit in one row above the upper crowns and one below the lower crowns, never on a tooth.
    assert.equal(new Set(upper.map((t) => t.pillY)).size, 1);
    assert.equal(new Set(lower.map((t) => t.pillY)).size, 1);
    assert.ok(upper.every((t) => t.pillY + 18 < t.y));
    assert.ok(lower.every((t) => t.pillY > t.y + t.height));
    // Quadrant captions sit outside the pills: above the upper row, below the lower row, inside the drawing.
    for (const q of layout.quadrants) {
      assert.ok(q.jaw === 'upper' ? q.y + 18 <= upper[0]!.pillY : q.y >= lower[0]!.pillY + 18, q.key);
      assert.ok(q.y >= 0 && q.y + 18 <= layout.height, q.key);
    }
    // A smile curve: the molars sit higher than the centrals in the upper jaw (and lower in the lower jaw).
    const upperCentral = upper.find((t) => t.kind === 'central')!;
    const upperMolar = upper[0]!;
    assert.ok(upperMolar.y < upperCentral.y);
  }
});
