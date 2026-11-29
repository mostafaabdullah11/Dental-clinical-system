// The treatment is prepared before it exists (Owner decision 2026-11-01): details, then one «إضافة العلاج إلى الزيارة». `npm run test`.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import type { ProcedureType } from '../src/api/task3.ts';
import { addCanal, setLength } from '../src/lib/canals.ts';
import { detailPlan } from '../src/lib/procedures.ts';
import { emptyExtras, extrasProblem, followUpCalls, rootCanalSteps } from '../src/lib/treatmentDraft.ts';

const procedure = (code: string, labModel: 'General' | 'Fixed', fields: ProcedureType['optionDefinition']['fields'] = []): ProcedureType =>
  ({ code, name: code, category: 'X', labModel, optionDefinition: { teeth: 'required', fields } });
const rootCanal = detailPlan(procedure('RootCanal', 'General'), {});
const implant = detailPlan(procedure('Implant', 'Fixed'), {});
const fixed = detailPlan(procedure('FixedProsthetics', 'Fixed', [{ name: 'material', kind: 'enum', values: ['Zirconia'], required: true }]), {});
const filling = detailPlan(procedure('Filling', 'General', [{ name: 'filling_type', kind: 'enum', values: ['GIC'], required: true }]), {});

test('a fresh draft is empty: nothing is prepared and nothing would be saved before «إضافة»', () => {
  const draft = emptyExtras();
  assert.deepEqual(draft.canals, []);
  assert.deepEqual(draft.steps, []);
  assert.equal(draft.labCost, ''); // an unknown cost is never prefilled as zero
  assert.equal(extrasProblem(rootCanal, draft), null);
  assert.deepEqual(followUpCalls(rootCanal, draft, 'v1', 'c1'), []);
  assert.deepEqual(followUpCalls(filling, draft, 'v1', 'c1'), []);
});

test('root canal: canal lengths and today\'s steps are prepared, then saved right after the work item is created', () => {
  const draft = { ...emptyExtras(), canals: setLength(setLength(addCanal(addCanal([])), 1, '20'), 2, '19.5'), steps: ['Obturation', 'AccessCavity'] };
  assert.equal(extrasProblem(rootCanal, draft), null);
  assert.deepEqual(followUpCalls(rootCanal, draft, 'v1', 'c1'), [
    { method: 'PUT', url: '/api/doctor/visits/v1/cases/c1/canal-measurements',
      body: { canals: [{ canalNumber: 1, lengthMm: '20.00' }, { canalNumber: 2, lengthMm: '19.50' }] } },
    { method: 'POST', url: '/api/doctor/visits/v1/cases/c1/steps/AccessCavity/complete' }, // in clinical order
    { method: 'POST', url: '/api/doctor/visits/v1/cases/c1/steps/Obturation/complete' },
  ]);
  assert.deepEqual(rootCanalSteps, ['AccessCavity', 'MechanicalPreparation', 'Obturation']);
  assert.ok(!rootCanalSteps.includes('PostAndCore')); // Post & Core is no longer part of the workflow (Owner decision 2026-11-01)
  // A canal without its working length stops «إضافة» before anything is saved.
  assert.equal(extrasProblem(rootCanal, { ...draft, canals: addCanal(draft.canals) }), 'أدخل قياس العمل لـ«قناة 3» بالمليمتر (مثال: 20.5).');
});

test('implant details, the implant expense parts and installment months are prepared before adding and validated first', () => {
  // Owner decision 2026-11-21: an Implant's cost is its three parts (the server stores their sum); the single amount is prosthetics only.
  const draft = {
    ...emptyExtras(), implant: { boneGraft: true, membrane: false, procedureDate: '2026-11-01', healingMonths: '4' },
    implantCosts: { crown: '1000', abutment: '200', screw: '300' },
  };
  assert.deepEqual(followUpCalls(implant, draft, 'v1', 'c1'), [
    { method: 'PUT', url: '/api/doctor/visits/v1/cases/c1/implant', body: { hasBoneGraft: true, hasMembrane: false, procedureDate: '2026-11-01', healingMonths: 4 } },
    { method: 'POST', url: '/api/doctor/fixed-lab/c1', body: { crownAmount: '1000.00', abutmentAmount: '200.00', screwAmount: '300.00' } },
  ]);
  assert.equal(extrasProblem(implant, { ...draft, implant: { ...draft.implant, healingMonths: '9' } }), 'مدة الالتئام من 1 إلى 6 أشهر.');
  assert.equal(extrasProblem(implant, { ...draft, implantCosts: { ...draft.implantCosts, abutment: 'abc' } }),
    '«Abutment» مبلغ غير صحيح (رقم موجب، بحد أقصى رقمين عشريين).');
  assert.equal(extrasProblem(fixed, { ...emptyExtras(), labCost: '12.345' }), 'مصاريف معمل غير صحيحة.');
  const prosthetic = { ...emptyExtras(), labCost: '800', months: '6' };
  assert.deepEqual(followUpCalls(fixed, prosthetic, 'v1', 'c1').map((c) => c.url), ['/api/doctor/fixed-lab/c1', '/api/doctor/installment-plans/c1']);
  assert.equal(extrasProblem(fixed, { ...prosthetic, months: '200' }), 'عدد شهور التقسيط من 1 إلى 120.');
});

test('details of another treatment are never saved: only the chosen procedure\'s sections produce requests', () => {
  // A root-canal draft left behind does nothing for a filling, and implant data does nothing for a root canal.
  const stale = { ...emptyExtras(), canals: setLength(addCanal([]), 1, '20'), steps: ['AccessCavity'], labCost: '500', months: '3',
    implant: { boneGraft: true, membrane: true, procedureDate: '', healingMonths: '3' } };
  assert.deepEqual(followUpCalls(filling, stale, 'v1', 'c1'), []);
  assert.deepEqual(followUpCalls(rootCanal, stale, 'v1', 'c1').map((c) => c.url.split('/').slice(-2).join('/')),
    ['c1/canal-measurements', 'AccessCavity/complete']);
});

test('the internal cost is mandatory wherever the procedure has one: blank blocks «إضافة», an explicit 0 is accepted', () => {
  // Owner decisions 2026-11-13 / 2026-11-21: the cost is entered explicitly, never assumed to be zero — «مصاريف معمل» for fixed and
  // removable prosthetics, the three «مصاريف زراعة» parts for an Implant.
  const removable = detailPlan(procedure('RemovableProsthetics', 'Fixed'), {});
  assert.equal(extrasProblem(implant, emptyExtras()), 'أدخل «Crown» — مطلوب (اكتب 0 إذا لم توجد تكلفة).');
  assert.equal(extrasProblem(implant, { ...emptyExtras(), implantCosts: { crown: '0', abutment: '0', screw: '0' } }), null);
  assert.deepEqual(followUpCalls(implant, { ...emptyExtras(), implantCosts: { crown: '0', abutment: '0', screw: '0' } }, 'v1', 'c1')
    .filter((c) => c.url.includes('fixed-lab')),
  [{ method: 'POST', url: '/api/doctor/fixed-lab/c1', body: { crownAmount: '0.00', abutmentAmount: '0.00', screwAmount: '0.00' } }]);
  for (const [plan, name] of [[fixed, 'مصاريف معمل'], [removable, 'مصاريف معمل']] as const) {
    assert.equal(extrasProblem(plan, emptyExtras()), `أدخل ${name} — مطلوبة (اكتب 0 إذا لم توجد تكلفة).`);
    assert.equal(extrasProblem(plan, { ...emptyExtras(), labCost: '   ' }), `أدخل ${name} — مطلوبة (اكتب 0 إذا لم توجد تكلفة).`);
    // An explicit zero is a real answer and is saved as 0.00 — distinct from "not entered".
    assert.equal(extrasProblem(plan, { ...emptyExtras(), labCost: '0' }), null);
    assert.deepEqual(followUpCalls(plan, { ...emptyExtras(), labCost: '0' }, 'v1', 'c1').filter((c) => c.url.includes('fixed-lab')),
      [{ method: 'POST', url: '/api/doctor/fixed-lab/c1', body: { amount: '0.00' } }]);
    assert.equal(extrasProblem(plan, { ...emptyExtras(), labCost: '2500.50' }), null);
  }
  // A procedure without a cost is never asked for one.
  assert.equal(filling.labCost, false);
  assert.equal(extrasProblem(filling, emptyExtras()), null);
  assert.equal(extrasProblem(rootCanal, emptyExtras()), null);
});
