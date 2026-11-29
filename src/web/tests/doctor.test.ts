// Doctor module (Owner decision 2026-10-31): the pure rules behind the Doctor's navigation, start page, live handoff and dynamic
// treatment form. `npm run test` (Node's built-in runner, no extra dependencies).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { detailLabel, label, orthoAreasOf, type DoctorAppointment, type DoctorQueueItem, type DoctorToday, type ProcedureType } from '../src/api/task3.ts';
import type { MedicalAnswers } from '../src/api/types.ts';
import { monthlyAmount, subtractMoney, sumMoney } from '../src/lib/decimal.ts';
import { doctorKpis, isBusy, newArrivals, parseServerSentEvents, upcomingAppointments } from '../src/lib/doctorDay.ts';
import { navGroups } from '../src/lib/nav.ts';
import { emptyAnswers, medicalAlerts } from '../src/lib/patients.ts';
import {
  cleanDetails, costLabel, detailPlan, fieldLabel, fitSelection, groupOf, missingInput, nextVisitSuggestions, orthoAreaOptions, orthoProblem, procedureForm,
  procedureGroups, subtypeLabel, toggleOrthoArea, toggleTooth, visibleFields,
} from '../src/lib/procedures.ts';
import { orthoAreasText } from '../src/api/task4.ts';
import { chartLayout } from '../src/lib/teeth.ts';

// ---------- navigation ----------

const doctorKeys = new Set([
  'Patients.Clinical.Read', 'Patients.Search.Clinical', 'Patients.MedicalHistory.Read', 'Clinical.Visits.Read', 'Clinical.Visits.Write',
  'Scheduling.Queue.ReadOwn', 'Scheduling.Availability.ViewOwn', 'Scheduling.Appointments.View.Own', 'Finance.FixedLab.SetInitial', 'Finance.InstallmentPlan.Set',
]);

const destinations = (groups: ReturnType<typeof navGroups>) => groups.flatMap((g) => g.items.map((i) => i.to));
const labels = (groups: ReturnType<typeof navGroups>) => groups.flatMap((g) => g.items.map((i) => i.label));

test('the Doctor sidebar is exactly Home, Patients, Waiting list and My schedule (no finance or salary)', () => {
  const groups = navGroups((k) => doctorKeys.has(k), 'DOCTOR');
  assert.deepEqual(labels(groups), ['الرئيسية', 'المرضى', 'قائمة الانتظار', 'جدولي']);
  assert.deepEqual(destinations(groups), ['/', '/patients', '/queue', '/my-schedule']);
  // Even if a finance key were ever granted again, the Doctor menu would not show it.
  const everything = navGroups(() => true, 'DOCTOR');
  assert.deepEqual(destinations(everything), ['/', '/patients', '/queue', '/my-schedule']);
  for (const forbidden of ['/my-work', '/my-payroll', '/finance', '/payroll', '/reports', '/notifications']) {
    assert.ok(!destinations(everything).includes(forbidden), forbidden);
  }
  // No duplicated destination.
  assert.equal(new Set(destinations(everything)).size, destinations(everything).length);
});

test('Sales / Reception has no «راتبي» page (Owner decision 2026-11-01); the Manager never sees the Doctor-only items', () => {
  // Even a session that still carried the revoked key gets no salary item.
  const sales = new Set(['Payroll.Sales.ReadOwn', 'Patients.Search.Contact', 'Scheduling.Appointments.View.All']);
  const salesNav = navGroups((k) => sales.has(k), 'SALES_RECEPTION');
  assert.ok(!destinations(salesNav).includes('/my-payroll'));
  assert.ok(!salesNav.some((g) => g.items.some((i) => i.label === 'راتبي')));
  assert.ok(destinations(salesNav).includes('/patients'));
  const manager = destinations(navGroups((k) => k !== 'Payroll.Sales.ReadOwn', 'MANAGER'));
  assert.ok(!manager.includes('/my-payroll'));
  assert.ok(!manager.includes('/queue'));
  assert.ok(!manager.includes('/my-schedule'));
});

// ---------- start page ----------

const patient = (n: number) => ({ id: `p${n}`, patientCode: `P-${n}`, fullName: `مريض ${n}`, ageDisplay: { kind: 'Computed' as const, years: 30, recordedOn: null } });

function appointment(n: number, status: DoctorAppointment['status'], startAt: string, arrivedAt: string | null = null): DoctorAppointment {
  return { id: `a${n}`, patient: patient(n), startAt, durationMinutes: 30, effectiveEndAt: startAt, status, reason: 'متابعة', kind: 'Standard', arrivedAt, canReschedule: false, version: '"1"' };
}

function queued(n: number): DoctorQueueItem {
  return { appointmentId: `a${n}`, patient: patient(n), reason: 'ألم', startAt: '2026-10-31T10:00:00Z', durationMinutes: 30, arrivedAt: '2026-10-31T09:50:00Z' };
}

test('the start page has exactly the three Owner figures', () => {
  const today: DoctorToday = {
    date: '2026-10-31',
    queue: [queued(1), queued(2)],
    appointments: [
      appointment(1, 'Scheduled', '2026-10-31T10:00:00Z', '2026-10-31T09:50:00Z'), appointment(3, 'Confirmed', '2026-10-31T11:00:00Z'),
      appointment(4, 'Confirmed', '2026-10-31T12:00:00Z'), appointment(5, 'Completed', '2026-10-31T08:00:00Z'), appointment(6, 'InTreatment', '2026-10-31T09:00:00Z'),
    ],
  };
  const kpis = doctorKpis(today);
  assert.deepEqual(kpis.map((k) => k.label), ['في الانتظار الآن', 'المؤكد اليوم', 'مكتملة اليوم']);
  assert.deepEqual(kpis.map((k) => k.value), [2, 2, 1]);
});

test('upcoming appointments are open, not arrived, from now on, soonest first and few', () => {
  const list = [
    appointment(1, 'Confirmed', '2026-10-31T15:00:00Z'), appointment(2, 'Scheduled', '2026-10-31T11:00:00Z'),
    appointment(3, 'Scheduled', '2026-10-31T08:00:00Z'), appointment(4, 'Cancelled', '2026-10-31T16:00:00Z'),
    appointment(5, 'Confirmed', '2026-10-31T12:00:00Z', '2026-10-31T11:55:00Z'),
  ];
  assert.deepEqual(upcomingAppointments(list, '2026-10-31T10:00:00Z').map((a) => a.id), ['a2', 'a1']);
  assert.equal(upcomingAppointments(list, '2026-10-31T10:00:00Z', 1).length, 1);
});

// ---------- live handoff ----------

test('only arrivals after the first snapshot are announced', () => {
  assert.deepEqual(newArrivals(null, [queued(1)]), []);
  assert.deepEqual(newArrivals(new Set(['a1']), [queued(1), queued(2)]).map((q) => q.appointmentId), ['a2']);
});

test('the Doctor is busy only inside an active Visit (that screen is never interrupted)', () => {
  assert.equal(isBusy(null), false);
  assert.equal(isBusy('visit-1'), true);
});

test('server-sent events are parsed across chunks and keep-alives are skipped', () => {
  const first = parseServerSentEvents('retry: 2000\n\nevent: today\ndata: {"a":');
  assert.deepEqual(first.events, []);
  const second = parseServerSentEvents(`${first.rest}1}\n\n: keep-alive\n\nevent: today\r\ndata: {"a":2}\r\n\r\n`);
  assert.deepEqual(second.events, [{ event: 'today', data: '{"a":1}' }, { event: 'today', data: '{"a":2}' }]);
  assert.equal(second.rest, '');
});

// ---------- treatment form: every procedure path (the seeded catalog) ----------

const catalog: ProcedureType[] = [
  { code: 'RootCanal', name: 'علاج عصب', category: 'Endodontics', labModel: 'General', optionDefinition: { teeth: 'single', fields: [] } },
  {
    code: 'Filling', name: 'حشو', category: 'Restorative', labModel: 'General', optionDefinition: {
      teeth: 'required', fields: [
        { name: 'filling_type', kind: 'enum', values: ['GIC', 'Composite'], required: true },
        { name: 'composite_zone', kind: 'enum', values: ['Anterior', 'Posterior'], requiredWhen: { field: 'filling_type', equals: 'Composite' }, allowedWhen: { field: 'filling_type', equals: 'Composite' } },
      ],
    },
  },
  { code: 'Extraction', name: 'خلع', category: 'Surgery', labModel: 'General', optionDefinition: { teeth: 'required', fields: [{ name: 'extraction_type', kind: 'enum', values: ['Simple', 'Surgical', 'AdvancedSurgical'], required: true }] } },
  ...['PediatricPulpotomy', 'PediatricPulpectomy', 'PediatricSpaceMaintainer', 'PediatricStainlessSteelCrown', 'PediatricExtraction', 'PediatricZirconCrown'].map((code) => (
    { code, name: code, category: 'Pediatric', labModel: 'General' as const, optionDefinition: { teeth: 'optional' as const, fields: [] } })),
  { code: 'PediatricOther', name: 'أخرى (أطفال)', category: 'Pediatric', labModel: 'General', optionDefinition: { teeth: 'optional', fields: [{ name: 'name', kind: 'text', required: true }, { name: 'details', kind: 'text' }] } },
  { code: 'Implant', name: 'زراعة', category: 'Implant', labModel: 'Fixed', optionDefinition: { teeth: 'required', fields: [] } },
  { code: 'FixedProsthetics', name: 'تركيبات ثابتة', category: 'Prosthetics', labModel: 'Fixed', optionDefinition: { teeth: 'required', area: 'none', fields: [{ name: 'material', kind: 'enum', values: ['PorcelainPFM', 'Zirconia', 'Emax'], required: true }] } },
  {
    code: 'RemovableProsthetics', name: 'تركيبات متحركة', category: 'Prosthetics', labModel: 'Fixed', optionDefinition: {
      teeth: 'required', area: 'none', fields: [{ name: 'type', kind: 'enum', values: ['Complete', 'Partial'], required: true }, { name: 'material', kind: 'enum', values: ['FlexibleAcrylic', 'StandardAcrylic'], required: true }],
    },
  },
  ...['ScalingCleaning', 'DeepCleaning', 'Polishing'].map((code) => (
    { code, name: code, category: 'Periodontics', labModel: 'General' as const, optionDefinition: { teeth: 'none' as const, area: 'fullMouth' as const, fields: [] } })),
  { code: 'LaserBleaching', name: 'تبييض بالليزر', category: 'Cosmetic', labModel: 'General', optionDefinition: { teeth: 'none', area: 'fullMouth', fields: [{ name: 'quality', kind: 'enum', values: ['Basic', 'HighQuality'], required: true }] } },
  {
    code: 'Orthodontics', name: 'تقويم', category: 'Orthodontics', labModel: 'General', optionDefinition: {
      teeth: 'none', fields: [{ name: 'areas', kind: 'multi', values: ['UpperArch', 'LowerArch', 'Appliance'], required: true }, { name: 'appliance_type', kind: 'text', requiredWhen: { field: 'areas', contains: 'Appliance' }, allowedWhen: { field: 'areas', contains: 'Appliance' } }],
    },
  },
  { code: 'Other', name: 'أخرى', category: 'Other', labModel: 'General', optionDefinition: { teeth: 'optional', fields: [{ name: 'name', kind: 'text', required: true }, { name: 'details', kind: 'text' }] } },
];

const type = (code: string) => catalog.find((t) => t.code === code)!;

test('every catalog code belongs to exactly one Owner treatment group', () => {
  assert.deepEqual(procedureGroups.map((g) => g.label),
    ['علاج العصب', 'الحشو', 'الخلع', 'أطفال', 'زراعة', 'تركيبات ثابتة', 'تركيبات متحركة', 'تنظيف وتجميل', 'تقويم', 'أخرى']);
  for (const t of catalog) {
    assert.equal(procedureGroups.filter((g) => g.codes.includes(t.code)).length, 1, t.code);
  }
  assert.equal(groupOf('SomethingNew').key, 'other');
});

test('each procedure path shows only its own panels and fields', () => {
  const expectations: Record<string, Partial<ReturnType<typeof procedureForm>>> = {
    RootCanal: { teeth: 'single', rootCanal: true, implant: false, fixedLab: false, installmentMonths: false, ortho: false, allowArea: false },
    Filling: { teeth: 'required', rootCanal: false, fixedLab: false, installmentMonths: false },
    Extraction: { teeth: 'required', fixedLab: false },
    PediatricPulpotomy: { teeth: 'optional', allowArea: true, fixedLab: false },
    PediatricOther: { teeth: 'optional', allowArea: true },
    Implant: { teeth: 'required', implant: true, fixedLab: true, installmentMonths: false },
    FixedProsthetics: { teeth: 'required', allowArea: false, fixedLab: true, installmentMonths: true, implant: false },
    RemovableProsthetics: { teeth: 'required', allowArea: false, fixedLab: true, installmentMonths: true },
    ScalingCleaning: { teeth: 'none', allowArea: false, fixedLab: false },
    DeepCleaning: { teeth: 'none', allowArea: false },
    Polishing: { teeth: 'none', allowArea: false },
    LaserBleaching: { teeth: 'none', allowArea: false },
    Orthodontics: { teeth: 'none', ortho: true, allowArea: false, installmentMonths: false },
    Other: { teeth: 'optional', allowArea: true, fixedLab: false },
  };
  for (const [code, expected] of Object.entries(expectations)) {
    const form = procedureForm(type(code));
    for (const [key, value] of Object.entries(expected)) {
      assert.equal(form[key as keyof typeof form], value, `${code}.${key}`);
    }
  }

  // Composite zone appears only for Composite; Appliance type only for an appliance.
  assert.deepEqual(visibleFields(type('Filling'), { filling_type: 'GIC' }).map((f) => f.name), ['filling_type']);
  assert.deepEqual(visibleFields(type('Filling'), { filling_type: 'Composite' }).map((f) => f.name), ['filling_type', 'composite_zone']);
  assert.deepEqual(visibleFields(type('Orthodontics'), { areas: 'UpperArch' }).map((f) => f.name), ['areas']);
  assert.deepEqual(visibleFields(type('Orthodontics'), { areas: 'UpperArch,Appliance' }).map((f) => f.name), ['areas', 'appliance_type']);
  assert.deepEqual(visibleFields(type('Extraction'), {}).map((f) => f.name), ['extraction_type']);
  assert.deepEqual(visibleFields(type('FixedProsthetics'), {}).map((f) => f.values), [['PorcelainPFM', 'Zirconia', 'Emax']]);
  assert.deepEqual(visibleFields(type('RemovableProsthetics'), {}).map((f) => f.name), ['type', 'material']);
  assert.deepEqual(visibleFields(type('LaserBleaching'), {}).map((f) => f.values), [['Basic', 'HighQuality']]);
});

test('the client mirrors the catalog rules before sending (the server still enforces them)', () => {
  assert.equal(missingInput(type('RootCanal'), [], {}), 'اختر سنًا واحدًا.');
  assert.equal(missingInput(type('RootCanal'), ['16', '17'], {}), 'اختر سنًا واحدًا.');
  assert.equal(missingInput(type('RootCanal'), ['16'], {}), null);
  assert.equal(missingInput(type('Filling'), ['17'], { filling_type: 'Composite' }), 'أكمل بيانات الإجراء المطلوبة.');
  assert.equal(missingInput(type('Filling'), ['17'], { filling_type: 'Composite', composite_zone: 'Posterior' }), null);
  assert.equal(missingInput(type('Extraction'), [], { extraction_type: 'Simple' }), 'يرجى اختيار سن واحد على الأقل');
  assert.equal(missingInput(type('ScalingCleaning'), [], {}), null);
  assert.equal(missingInput(type('Other'), [], {}), 'أكمل بيانات الإجراء المطلوبة.');
  // A field hidden by a later choice is dropped, never sent.
  assert.deepEqual(cleanDetails(type('Filling'), { filling_type: 'GIC', composite_zone: 'Anterior' }), { filling_type: 'GIC' });
  assert.equal(cleanDetails(type('ScalingCleaning'), {}), null);
});

test('the tooth chart stores FDI codes and single-tooth procedures keep one tooth', () => {
  const permanent = chartLayout('permanent').teeth.map((t) => t.id);
  const primary = chartLayout('primary').teeth.map((t) => t.id);
  assert.equal(new Set(permanent).size, 32);
  assert.equal(new Set(primary).size, 20);
  assert.ok(permanent.every((t) => /^[1-4][1-8]$/.test(t)));
  assert.ok(primary.every((t) => /^[5-8][1-5]$/.test(t)));
  assert.deepEqual(toggleTooth(['16'], '17', true), ['17']);
  assert.deepEqual(toggleTooth(['16'], '16', true), []);
  assert.deepEqual(toggleTooth(['16'], '17', false), ['16', '17']);
  assert.deepEqual(toggleTooth(['16', '17'], '16', false), ['17']);
});

test('next-visit suggestions name a type only: no interval, no date, existing kinds only', () => {
  const all = catalog.flatMap((t) => nextVisitSuggestions(t.code, { extraction_type: 'Surgical' }));
  assert.ok(all.length > 0);
  for (const s of all) {
    assert.ok(!/[0-9٠-٩]/.test(s.reason), s.reason);
    assert.ok(!/(يوم|أيام|أسبوع|شهر|أشهر)/.test(s.reason), s.reason);
    assert.ok(s.kind === 'Standard' || s.kind === 'ImplantFollowUp');
  }
  assert.ok(nextVisitSuggestions('RootCanal').some((s) => s.reason === 'استكمال علاج العصب'));
  assert.deepEqual(nextVisitSuggestions('Filling'), []);
  assert.deepEqual(nextVisitSuggestions('Other'), []);
  assert.ok(nextVisitSuggestions('Implant').every((s) => s.kind === 'ImplantFollowUp'));
});

// ---------- medical alerts and money ----------

test('medical alerts are the «نعم» answers only; unanswered is never an alert', () => {
  const answers: MedicalAnswers = { ...emptyAnswers, hasAllergy: true, hasDiabetes: false, hasHeartProblems: true, isPregnant: null };
  assert.deepEqual(medicalAlerts(answers), ['حساسية', 'مشاكل القلب']);
  assert.deepEqual(medicalAlerts(emptyAnswers), []);
});

test('patient totals and monthly amounts are exact decimal money', () => {
  assert.equal(subtractMoney('10000.00', '1000.00'), '9000.00');
  assert.equal(sumMoney(['1500.00', '500.00', '0.10', '0.20']), '2000.30');
  assert.equal(monthlyAmount('9000.00', 9), '1000.00');
  assert.equal(monthlyAmount('1000.00', 3), '333.33'); // the last month absorbs the rounding (server rule)
  assert.equal(sumMoney([]), '0.00');
});

test('choosing the treatment reveals only its own details, all before the treatment is added (step 3)', () => {
  const names = (code: string, values: Record<string, string> = {}) => detailPlan(type(code), values).fields.map((f) => f.name);
  // الحشو: GIC / Composite first; Anterior / Posterior only once Composite is chosen. No lab cost, no months.
  assert.deepEqual(names('Filling'), ['filling_type']);
  assert.deepEqual(names('Filling', { filling_type: 'GIC' }), ['filling_type']);
  assert.deepEqual(names('Filling', { filling_type: 'Composite' }), ['filling_type', 'composite_zone']);
  assert.equal(detailPlan(type('Filling'), {}).labCost, false);
  assert.equal(detailPlan(type('Filling'), {}).installmentMonths, false);
  // الخلع: Simple / Surgical / Advanced only.
  assert.deepEqual(detailPlan(type('Extraction'), {}).fields.map((f) => f.values), [['Simple', 'Surgical', 'AdvancedSurgical']]);
  assert.equal(detailPlan(type('Extraction'), {}).labCost, false);
  // تركيبات ثابتة: PFM / Zirconia / E-max + the initial lab cost + installment months.
  const fixed = detailPlan(type('FixedProsthetics'), {});
  assert.deepEqual(fixed.fields.map((f) => f.values), [['PorcelainPFM', 'Zirconia', 'Emax']]);
  assert.equal(fixed.labCost, true);
  assert.equal(fixed.installmentMonths, true);
  assert.equal(fixed.rootCanal, false);
  // Root canal: canal lengths and today's steps are part of the form BEFORE the treatment is added (Owner decision 2026-11-01).
  const rootCanal = detailPlan(type('RootCanal'), {});
  assert.equal(rootCanal.rootCanal, true);
  assert.equal(rootCanal.hasDetails, true); // never the empty «no details» placeholder
  assert.equal(rootCanal.implant, false);
  // Implant details, too, are filled before adding.
  const implant = detailPlan(type('Implant'), {});
  assert.equal(implant.implant, true);
  assert.equal(implant.installmentMonths, false);
  // أطفال: a named child procedure asks for nothing more; «Other» keeps only its required «اسم الإجراء» (no generic «التفاصيل»).
  assert.deepEqual(detailPlan(type('PediatricOther'), {}).fields.map((f) => f.name), ['name']);
  // Every procedure with something to fill says so; only a procedure with nothing to fill is a compact header.
  for (const code of ['Filling', 'Extraction', 'FixedProsthetics', 'RemovableProsthetics', 'RootCanal', 'Implant', 'PediatricOther', 'Orthodontics']) {
    assert.equal(detailPlan(type(code), {}).hasDetails, true, code);
  }
  assert.equal(detailPlan(type('ScalingCleaning'), {}).hasDetails, false);
  const ortho = detailPlan(type('Orthodontics'), {});
  assert.equal(ortho.ortho, true);
  assert.deepEqual(ortho.fields, []);
  assert.equal(ortho.labCost, false);
});

test('«أطفال» procedures ask for nothing generic (Owner decision 2026-11-01; their English names come from the server for every role)', () => {
  assert.equal(groupOf('PediatricPulpotomy').label, 'أطفال'); // the category stays Arabic
  // A named child procedure has no details block at all: the form goes straight to the price.
  for (const code of ['PediatricPulpotomy', 'PediatricPulpectomy', 'PediatricSpaceMaintainer', 'PediatricStainlessSteelCrown', 'PediatricExtraction',
    'PediatricZirconCrown']) {
    const plan = detailPlan(type(code), {});
    assert.deepEqual(plan.fields, [], code);
    assert.equal(plan.hasDetails, false, code);
  }
  // «Other» names nothing, so its required field stays — labelled for what it is, not the generic «الاسم».
  assert.equal(fieldLabel('PediatricOther', 'name'), 'اسم الإجراء');
  assert.equal(fieldLabel('Other', 'name'), null); // the general «أخرى» procedure is unchanged
  assert.deepEqual(detailPlan(type('Other'), {}).fields.map((f) => f.name), ['name', 'details']);
  // The «أطفال» chart is still the baby teeth (A–E in each quadrant).
  assert.equal(missingInput(type('PediatricPulpotomy'), [], {}), null);
});

// ---------- Owner decisions 2026-11-13: prosthetics on teeth only, whole-mouth cleaning, Orthodontics multi-select, required cost ----------

test('fixed and removable prosthetics are recorded on teeth only: at least one tooth, several allowed, never an area', () => {
  for (const code of ['FixedProsthetics', 'RemovableProsthetics']) {
    const details = code === 'FixedProsthetics' ? { material: 'Zirconia' } : { type: 'Partial', material: 'FlexibleAcrylic' };
    assert.equal(procedureForm(type(code)).allowArea, false, code);
    assert.equal(missingInput(type(code), [], details), 'يرجى اختيار سن واحد على الأقل', code);
    assert.equal(missingInput(type(code), ['16'], details), null, code);
    assert.equal(missingInput(type(code), ['16', '15', '26'], details), null, code);
    // An area picked while another treatment was selected is dropped, never sent.
    assert.deepEqual(fitSelection(type(code), ['16', '15'], 'الفك العلوي'), { teeth: ['16', '15'], area: '' }, code);
  }
  // Procedures that are still recorded on optional teeth keep their area (children, «أخرى»).
  assert.deepEqual(fitSelection(type('Other'), [], 'الفك العلوي'), { teeth: [], area: 'الفك العلوي' });
});

test('removable prosthetics offer exactly «مرن» and «أكريليك» over the unchanged stored codes', () => {
  const material = visibleFields(type('RemovableProsthetics'), {}).find((f) => f.name === 'material')!;
  assert.deepEqual(material.values, ['FlexibleAcrylic', 'StandardAcrylic']); // stored codes: history is untouched
  assert.deepEqual(material.values!.map(label), ['مرن', 'أكريليك']);
  assert.ok(!material.values!.map(label).some((text) => text.includes('عادي') || text === 'أكريليك مرن'));
});

test('cleaning and cosmetic treatments have no tooth or area step and keep their procedures', () => {
  const cleaning = procedureGroups.find((g) => g.key === 'cleaning')!;
  assert.deepEqual(cleaning.codes, ['ScalingCleaning', 'DeepCleaning', 'Polishing', 'LaserBleaching']);
  assert.equal(subtypeLabel('cleaning'), 'نوع التنظيف');
  assert.equal(subtypeLabel('pediatric'), 'الإجراء');
  for (const code of cleaning.codes) {
    assert.equal(procedureForm(type(code)).teeth, 'none', code);
    assert.equal(missingInput(type(code), ['16'], code === 'LaserBleaching' ? { quality: 'Basic' } : {}), 'هذا الإجراء لا يُسجَّل على سن.', code);
    // Teeth or an area chosen for a previous treatment are dropped: the server stores the whole mouth itself.
    assert.deepEqual(fitSelection(type(code), ['16'], 'الفك العلوي'), { teeth: [], area: '' }, code);
  }
  // Laser bleaching still asks for its quality (Basic / High Quality): a real detail, kept.
  assert.equal(missingInput(type('LaserBleaching'), [], {}), 'أكمل بيانات الإجراء المطلوبة.');
  assert.equal(missingInput(type('LaserBleaching'), [], { quality: 'HighQuality' }), null);
  assert.equal(detailPlan(type('LaserBleaching'), {}).hasDetails, true);
  assert.equal(detailPlan(type('Polishing'), {}).hasDetails, false);
});

test('Orthodontics is a true multi-select: any combination, at least one, always in catalog order', () => {
  assert.deepEqual([...orthoAreaOptions], ['UpperArch', 'LowerArch', 'Appliance']);
  let selected: string[] = [];
  assert.equal(orthoProblem(selected, ''), 'اختر خيارًا واحدًا على الأقل: الفك العلوي أو الفك السفلي أو جهاز.');
  selected = toggleOrthoArea(selected, 'LowerArch');
  assert.deepEqual(selected, ['LowerArch']);
  assert.equal(orthoProblem(selected, ''), null);
  selected = toggleOrthoArea(selected, 'UpperArch');
  assert.deepEqual(selected, ['UpperArch', 'LowerArch']); // upper + lower, in catalog order whatever the tapping order
  selected = toggleOrthoArea(selected, 'Appliance');
  assert.deepEqual(selected, ['UpperArch', 'LowerArch', 'Appliance']); // all three
  assert.equal(orthoProblem(selected, '  '), 'اكتب نوع الجهاز.');
  assert.equal(orthoProblem(selected, 'Twin Block'), null);
  selected = toggleOrthoArea(selected, 'LowerArch'); // a second tap removes one
  assert.deepEqual(selected, ['UpperArch', 'Appliance']);
  assert.deepEqual(toggleOrthoArea(['LowerArch'], 'Appliance'), ['LowerArch', 'Appliance']);
  assert.deepEqual(toggleOrthoArea(['Appliance'], 'Appliance'), []);
  // Read-back: every selected option of the one case; an earlier one-option case still reads its single area.
  assert.deepEqual(orthoAreasOf({ area: 'UpperArch', areas: ['UpperArch', 'LowerArch', 'Appliance'] }), ['UpperArch', 'LowerArch', 'Appliance']);
  assert.deepEqual(orthoAreasOf({ area: 'LowerArch', areas: [] }), ['LowerArch']);
  assert.deepEqual(orthoAreasOf({ area: 'LowerArch' }), ['LowerArch']);
  assert.equal(orthoAreasText({ area: 'UpperArch', areas: ['UpperArch', 'Appliance'] }), 'الفك العلوي + جهاز');
  assert.equal(orthoAreasText({ area: 'Appliance', areas: null }), 'جهاز');
  assert.equal(detailLabel('UpperArch,LowerArch'), 'الفك العلوي + الفك السفلي');
  assert.equal(detailLabel('Zirconia'), 'زيركونيا');
});

test('the internal cost is named «مصاريف معمل» / «مصاريف زراعة» and only cost-bearing procedures have it', () => {
  // Owner decision 2026-11-21 (supersedes the labels of 2026-11-13): prosthetics «مصاريف معمل»; an Implant «مصاريف زراعة» in three parts.
  assert.equal(costLabel('FixedProsthetics'), 'مصاريف معمل');
  assert.equal(costLabel('RemovableProsthetics'), 'مصاريف معمل');
  assert.equal(costLabel('Implant'), 'مصاريف زراعة');
  for (const t of catalog) {
    const plan = detailPlan(t, {});
    // Exactly the Fixed-Lab procedures carry a cost: no new cost-bearing category is invented.
    assert.equal(plan.labCost, ['FixedProsthetics', 'RemovableProsthetics'].includes(t.code), t.code);
    assert.equal(plan.implantCosts, t.code === 'Implant', t.code);
    assert.equal(plan.costLabel, costLabel(t.code), t.code);
  }
});
