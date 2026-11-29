// Sales / Reception «المرضى» and the Walk-In registration form (Owner decision 2026-11-01). `npm run test`.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import {
  BOOKING_NOT_CREATED, RECENT_PAGE_SIZE, afterRegistration, appendPage, bookingStart, hasMore, leaveBooking, listMode, registrationBody, registrationProblems,
  samePhone, type RegistrationForm,
} from '../src/lib/salesPatients.ts';

const page = (n: number, ids: string[], total: number) => ({ items: ids.map((id) => ({ id })), page: n, pageSize: RECENT_PAGE_SIZE, totalCount: total });

test('«آخر المرضى» is shown by default and whenever the search box is empty or cleared', () => {
  assert.equal(listMode('', false), 'recent');
  assert.equal(listMode('أحمد', false), 'recent'); // typed, not searched yet
  assert.equal(listMode('أحمد', true), 'search');
  assert.equal(listMode('   ', true), 'recent'); // cleared → back to the recent list without reloading
});

test('the first page shows 10 and «عرض المزيد» appends the next 10, newest first, never twice', () => {
  assert.equal(RECENT_PAGE_SIZE, 10);
  const first = appendPage([], page(1, Array.from({ length: 10 }, (_, i) => `p${i}`), 25));
  assert.equal(first.length, 10);
  assert.ok(hasMore(first.length, 25));
  const second = appendPage(first, page(2, Array.from({ length: 10 }, (_, i) => `p${i + 10}`), 25));
  assert.deepEqual(second.map((p) => p.id).slice(8, 12), ['p8', 'p9', 'p10', 'p11']);
  const third = appendPage(second, page(3, ['p20', 'p21', 'p22', 'p23', 'p24', 'p19'], 25)); // an overlapping row is not repeated
  assert.equal(third.length, 25);
  assert.equal(hasMore(third.length, 25), false);
  assert.equal(hasMore(0, null), false);
  // Reloading page 1 (e.g. after a new registration) starts the list again with the newest patient on top.
  assert.deepEqual(appendPage(third, page(1, ['new', 'p0'], 26)).map((p) => p.id), ['new', 'p0']);
});

test('a patient with exactly the typed phone is found before saving (informational, from the existing search)', () => {
  const found = [{ id: 'a', phone: '01012345678' }, { id: 'b', phone: '0101234567' }, { id: 'c', phone: null }];
  assert.equal(samePhone(found, '010 1234 5678')?.id, 'a');
  assert.equal(samePhone(found, '01012345679'), null);
  assert.equal(samePhone(found, '010'), null); // too short to compare
});

const empty: RegistrationForm = { fullName: '', dateOfBirth: '', age: '', phone: '', whatsapp: '', email: '', address: '', crmNotes: '' };

test('registration checks sit on their own fields: name, date of birth OR age, contact lengths', () => {
  assert.deepEqual(registrationProblems(empty, 'dob', '2026-11-01'), { fullName: 'اكتب اسم المريض.', dateOfBirth: 'اختر تاريخ الميلاد، أو سجّل العمر فقط.' });
  assert.deepEqual(registrationProblems({ ...empty, fullName: 'محمد' }, 'age', '2026-11-01'), { age: 'العمر رقم صحيح من 0 إلى 120.' });
  assert.deepEqual(registrationProblems({ ...empty, fullName: 'محمد', age: '121' }, 'age', '2026-11-01'), { age: 'العمر رقم صحيح من 0 إلى 120.' });
  assert.deepEqual(registrationProblems({ ...empty, fullName: 'محمد', age: '0' }, 'age', '2026-11-01'), {});
  assert.deepEqual(registrationProblems({ ...empty, fullName: 'محمد', dateOfBirth: '2026-12-01' }, 'dob', '2026-11-01'),
    { dateOfBirth: 'تاريخ الميلاد لا يكون في المستقبل.' });
  assert.deepEqual(registrationProblems({ ...empty, fullName: 'محمد', dateOfBirth: '1990-05-01', phone: '0'.repeat(33) }, 'dob', '2026-11-01'),
    { phone: 'رقم الهاتف أطول من المسموح.' });
});

test('the request has the date of birth OR the recorded age, and empty contact fields as null', () => {
  const form = { ...empty, fullName: '  محمد أحمد ', dateOfBirth: '1990-05-01', age: '35', phone: ' 01012345678 ' };
  assert.deepEqual(registrationBody(form, 'dob'), {
    fullName: 'محمد أحمد', dateOfBirth: '1990-05-01', ageYearsRecorded: null, phone: '01012345678', whatsapp: null, email: null, address: null, crmNotes: null,
  });
  assert.equal(registrationBody(form, 'age').dateOfBirth, null);
  assert.equal(registrationBody(form, 'age').ageYearsRecorded, 35);
});

// ---------- Owner correction 2026-11-05: Sales registers patients; booking after saving is optional ----------

const read = (path: string) => readFileSync(new URL(path, import.meta.url), 'utf8');
const saved = { id: 'p-1', patientCode: 'P-000123', fullName: 'سارة علي' };

test('the Sales «المرضى» page offers «تسجيل مريض جديد» next to search, «آخر المرضى» and «عرض المزيد»', () => {
  const page = read('../src/pages/SalesPatientsPage.tsx');
  assert.ok(page.includes("can('Patients.Register') ?") && page.includes('to="/patients/new"') && page.includes('تسجيل مريض جديد'));
  for (const kept of ['آخر المرضى', 'عرض المزيد', 'فتح الملف', 'role="search"']) {
    assert.ok(page.includes(kept), kept);
  }
});

test('the form ends with «حفظ المريض فقط» (no appointment) and «حفظ وحجز موعد» (books after saving)', () => {
  // The page's actions + the shared registration (fields, checks, the single save; also used by the Daily Sheet, Owner decision 2026-11-15).
  const form = read('../src/pages/RegisterPatientPage.tsx') + read('../src/components/patients/PatientRegistration.tsx');
  assert.ok(form.includes("'/api/sales/patients'") && form.includes("'/api/manager/patients'"));
  assert.ok(form.includes('حفظ المريض فقط') && form.includes('حفظ وحجز موعد') && form.includes('إلغاء'));
  // Enter saves only (the submit button); booking is a separate, explicit choice and needs the booking key.
  assert.ok(form.includes("<button type=\"submit\" className={canBook ? 'secondary' : undefined}"));
  assert.ok(form.includes("{canBook && (") && form.includes("onClick={() => void save('saveAndBook')}"));
  // Saved once: a second click or a retry never registers the patient again.
  assert.ok(form.includes('busy || saved.current') && form.includes('saved.current = true;'));
});

test('«حفظ المريض فقط» opens the new file; «حفظ وحجز موعد» opens the existing booking form with the patient chosen', () => {
  assert.deepEqual(afterRegistration('save', saved), { to: '/patients/p-1', state: { registered: 'سارة علي' } });
  assert.deepEqual(afterRegistration('saveAndBook', saved), { to: '/appointments?patientId=p-1', state: { bookingFor: saved } });
  // The booking form starts with that patient (code and name), exactly as a «حجز موعد جديد» link starts with ?patientId=.
  assert.deepEqual(bookingStart('p-1', { bookingFor: saved }), { patient: saved, handOff: true });
  assert.deepEqual(bookingStart('p-2', null), { patient: { id: 'p-2', patientCode: '', fullName: 'المريض المختار' }, handOff: false });
  assert.deepEqual(bookingStart('p-2', { bookingFor: saved }), { patient: { id: 'p-2', patientCode: '', fullName: 'المريض المختار' }, handOff: false });
  assert.deepEqual(bookingStart(null, null), { patient: null, handOff: false });
});

test('leaving the booking keeps the saved patient and says no appointment was made; booking reuses the one booking form and API', () => {
  assert.equal(BOOKING_NOT_CREATED, 'تم حفظ المريض، ولم يتم إنشاء الموعد');
  assert.deepEqual(leaveBooking(saved), { to: '/patients/p-1', state: { registered: 'سارة علي', bookingSkipped: true } });
  const appointments = read('../src/pages/AppointmentsPage.tsx');
  assert.equal(appointments.match(/api\.post\('\/api\/sales\/appointments',/g)?.length, 1); // one booking engine
  assert.ok(appointments.includes('<SlotsHint slots={slots} />') && appointments.includes('useDoctorDay(doctorId, date)')); // the same working-hours guidance
  assert.ok(appointments.includes('إلغاء الحجز') && appointments.includes('لن يُسجَّل المريض مرة أخرى'));
  assert.ok(!appointments.includes("'/api/sales/patients'")); // the booking form never registers a patient
  assert.ok(read('../src/pages/PatientPage.tsx').includes('arrival?.bookingSkipped'));
});
