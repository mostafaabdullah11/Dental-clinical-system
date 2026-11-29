// Moderator intake (Owner decision 2026-11-03): its own tiny menu, the two forms' checks and messages, and Sales without any creation
// entry. `npm run test`.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { navGroups } from '../src/lib/nav.ts';
import {
  assignedMessage, duplicateWarning, emptyLead, emptyPatient, leadBody, leadProblems, patientBody, patientProblems, shouldCheckPhone,
} from '../src/lib/intake.ts';

const moderatorKeys = new Set(['Intake.SalesEmployees.Read', 'Intake.Leads.Create', 'Intake.Patients.Create', 'Intake.DuplicateCheck']);
const destinations = (groups: ReturnType<typeof navGroups>) => groups.flatMap((g) => g.items.map((i) => i.to));
const labels = (groups: ReturnType<typeof navGroups>) => groups.flatMap((g) => g.items.map((i) => i.label));

test('the Moderator menu is exactly Home, Add lead and Add patient — never a Sales, Doctor or Manager item', () => {
  const groups = navGroups((k) => moderatorKeys.has(k), 'MODERATOR');
  assert.deepEqual(labels(groups), ['الرئيسية', 'إضافة عميل محتمل', 'إضافة مريض']);
  assert.deepEqual(destinations(groups), ['/', '/intake/lead', '/intake/patient']);
  // Even if any other key were ever granted, the Moderator menu would not grow (real role-aware navigation, not hidden links).
  const everything = navGroups(() => true, 'MODERATOR');
  assert.deepEqual(destinations(everything), ['/', '/intake/lead', '/intake/patient']);
  for (const forbidden of ['/patients', '/appointments', '/outstanding', '/expenses/new', '/feedback', '/notifications', '/leads', '/payroll', '/referrals',
    '/finance', '/reports', '/availability', '/users']) {
    assert.ok(!destinations(everything).includes(forbidden), forbidden);
  }
  assert.ok(!navGroups(() => true, 'SALES_RECEPTION').flatMap((g) => g.items).some((i) => i.to.startsWith('/intake')));
});

test('the lead form needs the phone and the responsible Sales employee; the name is optional (Owner decision 2026-11-13)', () => {
  assert.deepEqual(leadProblems(emptyLead), { phone: 'اكتب رقم الهاتف.', salesEmployeeId: 'اختر موظف المبيعات المسؤول.' });
  assert.deepEqual(leadProblems({ name: '', phone: '01012345678', salesEmployeeId: 's1' }), {});
  assert.deepEqual(leadProblems({ name: ' محمد أحمد ', phone: '01012345678', salesEmployeeId: 's1' }), {});
  assert.equal(leadProblems({ name: 'x'.repeat(201), phone: '01012345678', salesEmployeeId: 's1' }).name, 'الاسم أطول من 200 حرف.');
  assert.equal(leadProblems({ name: 'x', phone: '0'.repeat(33), salesEmployeeId: 's1' }).phone, 'رقم الهاتف أطول من المسموح.');
  assert.deepEqual(leadBody({ name: ' محمد أحمد ', phone: ' 01012345678 ', salesEmployeeId: 's1' }),
    { name: 'محمد أحمد', phone: '01012345678', salesEmployeeId: 's1' });
  // An unknown name is sent as null — never a made-up «Unknown» / «عميل مجهول».
  assert.deepEqual(leadBody({ name: '   ', phone: '01012345678', salesEmployeeId: 's1' }), { name: null, phone: '01012345678', salesEmployeeId: 's1' });
});

test('the patient form keeps the registration rules (name, date of birth OR age 0–120) and adds the phone and the Sales employee', () => {
  assert.deepEqual(patientProblems(emptyPatient, 'dob', '2026-11-03'), {
    fullName: 'اكتب اسم المريض.', dateOfBirth: 'اختر تاريخ الميلاد، أو سجّل العمر فقط.', phone: 'اكتب رقم الهاتف.',
    salesEmployeeId: 'اختر موظف المبيعات المسؤول.',
  });
  const filled = { fullName: 'سارة علي', dateOfBirth: '1990-05-01', age: '', phone: '01112223334', salesEmployeeId: 's2' };
  assert.deepEqual(patientProblems(filled, 'dob', '2026-11-03'), {});
  assert.equal(patientProblems({ ...filled, dateOfBirth: '2026-12-01' }, 'dob', '2026-11-03').dateOfBirth, 'تاريخ الميلاد لا يكون في المستقبل.');
  assert.equal(patientProblems({ ...filled, age: '121' }, 'age', '2026-11-03').age, 'العمر رقم صحيح من 0 إلى 120.');
  assert.deepEqual(patientBody({ ...filled, age: '34' }, 'age'),
    { fullName: 'سارة علي', dateOfBirth: null, ageYearsRecorded: 34, phone: '01112223334', salesEmployeeId: 's2' });
  assert.deepEqual(patientBody(filled, 'dob'),
    { fullName: 'سارة علي', dateOfBirth: '1990-05-01', ageYearsRecorded: null, phone: '01112223334', salesEmployeeId: 's2' });
});

test('the duplicate warning and the confirmation say exactly what the server found', () => {
  assert.equal(duplicateWarning(null), null);
  assert.equal(duplicateWarning({ patientExists: false, leadExists: false }), null);
  assert.equal(duplicateWarning({ patientExists: true, leadExists: false }), 'يوجد مريض مسجّل بنفس رقم الهاتف.');
  assert.equal(duplicateWarning({ patientExists: false, leadExists: true }), 'يوجد عميل محتمل مسجّل بنفس رقم الهاتف.');
  assert.equal(duplicateWarning({ patientExists: true, leadExists: true }), 'رقم الهاتف مسجّل بالفعل لمريض ولعميل محتمل.');
  assert.equal(shouldCheckPhone('010 12'), false);
  assert.equal(shouldCheckPhone('010123'), true);
  assert.equal(assignedMessage('lead', 'ريم علاء'), 'تم تسجيل العميل وإسناده إلى ريم علاء');
  assert.equal(assignedMessage('patient', 'ريم علاء'), 'تم تسجيل المريض وإسناده إلى ريم علاء');
});

test('Sales / Reception and the Manager create Leads from the shared page (Owner decision 2026-11-27); Sales registers patients', () => {
  const read = (path: string) => readFileSync(new URL(path, import.meta.url), 'utf8');
  const leads = read('../src/pages/LeadsPage.tsx');
  // One «إضافة عميل محتمل» button beside the title for whoever holds Crm.Leads.Create (Sales / Reception and the Manager; the server
  // enforces the key), one dialog; the Moderator keeps its own intake form.
  assert.ok(leads.includes("actions={can('Crm.Leads.Create') ? ("));
  assert.ok(leads.includes('<CreateLeadDialog manager={manager}'));
  assert.ok(!leads.includes('CreateLeadForm'));
  assert.ok(!read('../src/pages/home/SalesHome.tsx').includes('/leads/new'));
  const app = read('../src/App.tsx');
  assert.ok(app.includes("<Route path=\"patients/new\" element={can('Patients.Register') ? <RegisterPatientPage /> : <Navigate to=\"/\" replace />} />"));
  assert.ok(read('../src/pages/SalesPatientsPage.tsx').includes("can('Patients.Register') ?")); // the page Sales and the Manager share
  // The Moderator menu never offers booking: registration there ends at saving.
  assert.ok(!read('../src/pages/ModeratorPages.tsx').includes('/appointments'));
});
