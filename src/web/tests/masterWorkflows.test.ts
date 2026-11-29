// Owner decisions 2026-11-21 (master workflows): the pure helpers behind the Leads month / day view, the reschedule dialog, «مصاريف زراعة»,
// Medical History in the registration form, the internal-cost sheets and the menu. `npm run test`.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { countsByDate, daysOfMonth, monthOf, registrationRange, shiftMonth, withRange } from '../src/lib/leadCalendar.ts';
import { rescheduleBody, rescheduleDefaults, rescheduleProblem, withoutAppointment } from '../src/lib/booking.ts';
import {
  emptyExtras, extrasProblem, followUpCalls, implantCostBody, implantCostLabels, implantCostProblem, implantCostTotal, implantPartsText,
} from '../src/lib/treatmentDraft.ts';
import { costLabel, detailPlan } from '../src/lib/procedures.ts';
import { answeredCount, emptyAnswers, intakeToSend } from '../src/lib/patients.ts';
import { defaultSheetFilters, monthRange, pageCount, prosthesisDetails, prosthesisLabel, sheetFiltered, sheetQuery } from '../src/lib/labExpenses.ts';
import { navGroups } from '../src/lib/nav.ts';
import type { ProcedureType } from '../src/api/task3.ts';

test('months move across year boundaries and list every day; the current month comes from the clinic date', () => {
  assert.equal(monthOf('2026-11-21'), '2026-11');
  assert.equal(shiftMonth('2026-12', 1), '2027-01');
  assert.equal(shiftMonth('2026-01', -1), '2025-12');
  assert.equal(shiftMonth('2026-11', -13), '2025-10');
  assert.equal(daysOfMonth('2026-11').length, 30);
  assert.equal(daysOfMonth('2028-02').length, 29);
  assert.equal(daysOfMonth('2026-11')[0], '2026-11-01');
  assert.equal(daysOfMonth('2026-11').at(-1), '2026-11-30');
});

test('the Leads list asks for the chosen day or the whole month — but never limits follow-ups or a search', () => {
  assert.deepEqual(registrationRange('2026-11', null, false), { from: '2026-11-01', to: '2026-11-30' });
  assert.deepEqual(registrationRange('2026-11', '2026-11-21', false), { from: '2026-11-21', to: '2026-11-21' });
  assert.equal(registrationRange('2026-11', '2026-11-21', true), null);
  assert.equal(withRange('page=1', { from: '2026-11-01', to: '2026-11-30' }), 'page=1&from=2026-11-01&to=2026-11-30');
  assert.equal(withRange('page=1', null), 'page=1');
  const counts = countsByDate({ month: '2026-11', total: 3, days: [{ date: '2026-11-03', count: 2 }, { date: '2026-11-21', count: 1 }] });
  assert.equal(counts.get('2026-11-03'), 2);
  assert.equal(counts.get('2026-11-04') ?? 0, 0);
});

const appointment = {
  id: 'a1', doctor: { id: 'd1' }, startAt: '2026-11-22T08:30:00Z', durationMinutes: 45, reason: 'كشف وحشو', salesNotes: 'يفضل المساء',
};

test('the reschedule dialog starts from the appointment as it is (clinic time), without its type', () => {
  const start = rescheduleDefaults(appointment, 'Africa/Cairo');
  assert.deepEqual(start, {
    doctorId: 'd1', date: '2026-11-22', time: '10:30', duration: '45', reason: 'كشف وحشو', salesNotes: 'يفضل المساء', rescheduleReason: '',
  });
  assert.equal(rescheduleDefaults({ ...appointment, salesNotes: null }, 'Africa/Cairo').salesNotes, '');
});

test('a reschedule needs a reason and a real change; the body is the existing route\'s', () => {
  const original = rescheduleDefaults(appointment, 'Africa/Cairo');
  assert.match(rescheduleProblem({ ...original, rescheduleReason: '' }, original) ?? '', /سبب إعادة الجدولة/);
  assert.match(rescheduleProblem({ ...original, rescheduleReason: 'طلب المريض' }, original) ?? '', /مختلفاً عن الموعد الحالي/);
  assert.equal(rescheduleProblem({ ...original, time: '12:00', rescheduleReason: 'طلب المريض' }, original), null);
  assert.equal(rescheduleProblem({ ...original, doctorId: 'd2', rescheduleReason: 'طلب المريض' }, original), null);
  assert.match(rescheduleProblem({ ...original, time: '', rescheduleReason: 'x' }, original) ?? '', /وقت/);
  assert.match(rescheduleProblem({ ...original, duration: '0', time: '12:00', rescheduleReason: 'x' }, original) ?? '', /المدة/);
  assert.match(rescheduleProblem({ ...original, reason: ' ', time: '12:00', rescheduleReason: 'x' }, original) ?? '', /سبب الزيارة/);
  const body = rescheduleBody({ ...original, time: '12:00', salesNotes: '  اتصل قبلها ', rescheduleReason: ' طلب المريض ' }, '2026-11-22T10:00:00.000Z');
  assert.deepEqual(body, {
    startAt: '2026-11-22T10:00:00.000Z', durationMinutes: 45, doctorId: 'd1', reason: 'كشف وحشو', rescheduleReason: 'طلب المريض', salesNotes: 'اتصل قبلها',
  });
  assert.equal('kind' in body, false);
});

test('the appointment being moved never overlaps with itself', () => {
  const booked = [{ appointmentId: 'a1', startAt: 'x', effectiveEndAt: 'y' }, { appointmentId: 'a2', startAt: 'x', effectiveEndAt: 'y' }];
  assert.deepEqual(withoutAppointment(booked, 'a1').map((b) => b.appointmentId), ['a2']);
});

test('«مصاريف زراعة» (Owner decision 2026-11-27): Crown / Abutment / Screw required, explicit zero allowed, exact total, no floating point', () => {
  assert.deepEqual(Object.values(implantCostLabels), ['Crown', 'Abutment', 'Screw']);
  assert.match(implantCostProblem({ crown: '', abutment: '0', screw: '0' }) ?? '', /«Crown» — مطلوب/);
  assert.match(implantCostProblem({ crown: '100', abutment: ' ', screw: '0' }) ?? '', /«Abutment» — مطلوب/);
  assert.match(implantCostProblem({ crown: '100', abutment: '0', screw: '' }) ?? '', /«Screw» — مطلوب/);
  assert.match(implantCostProblem({ crown: '-5', abutment: '0', screw: '0' }) ?? '', /غير صحيح/);
  assert.match(implantCostProblem({ crown: '1.005', abutment: '0', screw: '0' }) ?? '', /غير صحيح/);
  assert.equal(implantCostProblem({ crown: '0', abutment: '0', screw: '0' }), null);
  assert.equal(implantCostTotal({ crown: '0.1', abutment: '0.2', screw: '0' }), '0.30');
  assert.equal(implantCostTotal({ crown: '1500', abutment: '1000', screw: '500' }), '3000.00');
  assert.equal(implantCostTotal({ crown: '', abutment: '0', screw: '0' }), null);
  assert.deepEqual(implantCostBody({ crown: '2250.5', abutment: '0', screw: '749' }), { crownAmount: '2250.50', abutmentAmount: '0.00', screwAmount: '749.00' });
});

test('saved implant parts: Crown / Abutment / Screw, and the earlier breakdown under its OWN labels (never relabelled)', () => {
  assert.equal(implantPartsText({ crown: '1500', abutment: '1000', screw: '500' }), 'Crown 1,500 · Abutment 1,000 · Screw 500');
  const earlier = implantPartsText(null, { implantFixture: '3500', accessories: '600', tarboosh: '1000' }) ?? '';
  assert.equal(earlier, 'تفصيل سابق: سعر الزرعة 3,500 · الأكسسوريز 600 · سعر الطربوش 1,000');
  assert.ok(!/Crown|Abutment|Screw/.test(earlier));
  assert.equal(implantPartsText(null, null), null);
});

const type = (code: string): ProcedureType => ({
  id: code, code, name: code, category: code, labModel: 'Fixed',
  optionDefinition: { teeth: 'required', fields: [] },
} as unknown as ProcedureType);

test('the Doctor\'s form: «مصاريف معمل» for prosthetics, the three implant parts for an Implant', () => {
  assert.equal(costLabel('FixedProsthetics'), 'مصاريف معمل');
  assert.equal(costLabel('RemovableProsthetics'), 'مصاريف معمل');
  assert.equal(costLabel('Implant'), 'مصاريف زراعة');
  const implant = detailPlan(type('Implant'), {});
  assert.equal(implant.implantCosts, true);
  assert.equal(implant.labCost, false);
  const crown = detailPlan(type('FixedProsthetics'), {});
  assert.equal(crown.labCost, true);
  assert.equal(crown.implantCosts, false);

  const extras = emptyExtras();
  assert.match(extrasProblem(implant, extras) ?? '', /Crown/);
  const ready = { ...extras, implantCosts: { crown: '2000', abutment: '300', screw: '700' } };
  assert.equal(extrasProblem(implant, ready), null);
  const calls = followUpCalls(implant, ready, 'v1', 'c1');
  assert.deepEqual(calls.find((c) => c.url === '/api/doctor/fixed-lab/c1')?.body,
    { crownAmount: '2000.00', abutmentAmount: '300.00', screwAmount: '700.00' });
  assert.match(extrasProblem(crown, extras) ?? '', /مصاريف معمل/);
  assert.deepEqual(followUpCalls(crown, { ...extras, labCost: '1600' }, 'v1', 'c1').find((c) => c.url === '/api/doctor/fixed-lab/c1')?.body,
    { amount: '1600.00' });
});

test('Medical History in the registration form: optional, partial, never sent when empty or not allowed', () => {
  assert.equal(answeredCount(emptyAnswers), 0);
  assert.equal(intakeToSend(emptyAnswers, true), null);
  assert.equal(intakeToSend({ ...emptyAnswers, lastDentalVisit: '   ' }, true), null);
  const partial = { ...emptyAnswers, hasAllergy: true, hasDiabetes: false, lastDentalVisit: ' منذ سنة ' };
  assert.equal(answeredCount(partial), 3);
  assert.deepEqual(intakeToSend(partial, true), { ...partial, lastDentalVisit: 'منذ سنة' });
  assert.equal(intakeToSend(partial, false), null); // a user without the intake key (never the Moderator's form) sends none
  assert.equal(intakeToSend(partial, true)?.hasHypertension, null); // not answered stays null, never «لا»
});

test('the internal-cost sheets: «نوع التركيبة» / «تفاصيل التركيبة» in Arabic, the month range', () => {
  assert.equal(prosthesisLabel({ procedureName: 'تركيبات ثابتة', material: 'Zirconia', prosthesisType: null }), 'تركيبات ثابتة — زيركونيا');
  assert.equal(prosthesisLabel({ procedureName: 'تركيبات متحركة', material: 'StandardAcrylic', prosthesisType: 'Complete' }), 'تركيبات متحركة — كامل · أكريليك');
  assert.equal(prosthesisDetails({ material: 'StandardAcrylic', prosthesisType: 'Complete' }), 'كامل · أكريليك');
  assert.equal(prosthesisDetails({ material: null, prosthesisType: null }), null); // nothing recorded is shown as «—», never invented
  assert.deepEqual(monthRange('2026-02'), { from: '2026-02-01', to: '2026-02-28' });
});

test('the sheet filters go to the server together: dates, the Doctor by id, the patient search, the page', () => {
  const filters = defaultSheetFilters('2026-11-21');
  assert.deepEqual(filters, { from: '2026-11-01', to: '2026-11-30', doctorId: '', q: '', page: 1 });
  assert.equal(sheetQuery(filters), 'from=2026-11-01&to=2026-11-30&page=1&pageSize=50'); // «كل الأطباء» sends no doctorId
  const doctor = '7d7c2f8e-4a51-4b6f-9d1e-2c8a3b7e9f10';
  assert.equal(sheetQuery({ ...filters, doctorId: doctor, q: '  P-0042 ', page: 3 }),
    `from=2026-11-01&to=2026-11-30&doctorId=${doctor}&q=P-0042&page=3&pageSize=50`);
  assert.ok(sheetQuery({ ...filters, q: 'سامية & 100%' }).includes('q=%D8%B3%D8%A7%D9%85%D9%8A%D8%A9+%26+100%25')); // encoded, never raw
  assert.equal(sheetFiltered(filters, '2026-11-21'), false);
  assert.equal(sheetFiltered({ ...filters, doctorId: doctor }, '2026-11-21'), true);
  assert.equal(sheetFiltered({ ...filters, q: ' ' }, '2026-11-21'), false);
  assert.equal(sheetFiltered({ ...filters, from: '2026-10-01' }, '2026-11-21'), true);
  assert.equal(pageCount(0, 50), 1);
  assert.equal(pageCount(50, 50), 1);
  assert.equal(pageCount(51, 50), 2);
});

test('the menu: both internal-cost sheets for Sales / Reception and the Manager only; the Moderator and the Doctor never see them', () => {
  const can = (keys: string[]) => (key: string) => keys.includes(key);
  const paths = (groups: ReturnType<typeof navGroups>) => groups.flatMap((g) => g.items.map((i) => i.to));
  const sales = paths(navGroups(can(['Reports.LabExpenses.Read', 'Expenses.CreateOperational']), 'SALES_RECEPTION'));
  assert.ok(sales.includes('/lab-expenses') && sales.includes('/implant-expenses'));
  const manager = paths(navGroups(can(['Reports.LabExpenses.Read', 'Expenses.ReadAll']), 'MANAGER'));
  assert.ok(manager.includes('/lab-expenses') && manager.includes('/implant-expenses'));
  assert.equal(paths(navGroups(can([]), 'SALES_RECEPTION')).includes('/lab-expenses'), false);
  assert.equal(paths(navGroups(can(['Reports.LabExpenses.Read']), 'MODERATOR')).includes('/lab-expenses'), false);
  assert.equal(paths(navGroups(can(['Reports.LabExpenses.Read']), 'DOCTOR')).includes('/lab-expenses'), false);
});
