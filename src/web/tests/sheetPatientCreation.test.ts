// Owner decision 2026-11-15: the Daily Sheet search — a sheet row (A), a registered patient not on today's sheet with «إضافة لليوم» /
// «تسجيل حضور» (B), or nobody: «لم يتم العثور على المريض» + «تسجيل مريض جديد» (C) through the one shared registration.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { registrationPrefill } from '../src/lib/salesPatients.ts';

const read = (path: string) => readFileSync(new URL(`../src/${path}`, import.meta.url), 'utf8');

test('what was typed starts the new patient’s form: a phone as the phone, a name as the name, a code as nothing', () => {
  assert.deepEqual(registrationPrefill('mostafa'), { fullName: 'mostafa' });
  assert.deepEqual(registrationPrefill('  منة الله محمد  '), { fullName: 'منة الله محمد' });
  assert.deepEqual(registrationPrefill('0109 915 0099'), { phone: '01099150099' });
  assert.deepEqual(registrationPrefill('+20 109-915-0099'), { phone: '201099150099' });
  assert.deepEqual(registrationPrefill('P-000123'), {});
  assert.deepEqual(registrationPrefill('p123'), {});
  assert.deepEqual(registrationPrefill('a'), {});
});

test('nobody found → «لم يتم العثور على المريض» + «تسجيل مريض جديد» (only with the registration key), never a permanent toolbar button', () => {
  const checkIn = read('components/operations/PatientCheckIn.tsx');
  assert.ok(checkIn.includes('<strong>لم يتم العثور على المريض</strong>'));
  assert.ok(checkIn.includes("const canRegister = can('Patients.Register');") && checkIn.includes('{canRegister && ('));
  assert.ok(checkIn.includes('<Icon name="plus" size={16} /> تسجيل مريض جديد'));
  const none = checkIn.indexOf('found && found.length === 0 && (');
  assert.ok(none > 0 && checkIn.indexOf('<Icon name="plus" size={16} /> تسجيل مريض جديد') > none, 'shown only after the search found nobody');
  const sheet = read('components/operations/DailySheetView.tsx');
  assert.ok(!sheet.includes('إضافة مريض') && !sheet.includes('/patients/new'), 'no toolbar «إضافة مريض»');
  assert.ok(sheet.includes('<PatientCheckIn query={query} onChanged={() => changed.current?.()} onQuery={setQuery} />'));
  // After saving: the dialog closes and the new patient is searched at once by its code; the day stays as it was.
  assert.ok(checkIn.includes('onQuery?.(patient.patientCode);') && checkIn.includes('setRegistering(false);'));
  assert.ok(!checkIn.includes('onDay'), 'the selected date is untouched');
});

test('the dialog is the shared registration: same fields and checks, one save, prefilled, «حفظ المريض» / «إلغاء», duplicates offered instead', () => {
  const actions = read('components/operations/SheetPatientActions.tsx');
  assert.ok(actions.includes('const reg = usePatientRegistration(registrationPrefill(term));'));
  assert.ok(actions.includes('<RegistrationFields reg={reg} onUseExisting={onUseExisting} />'));
  assert.ok(actions.includes("{reg.busy ? 'جارٍ الحفظ…' : 'حفظ المريض'}") && actions.includes('إلغاء'));
  const shared = read('components/patients/PatientRegistration.tsx');
  assert.ok(shared.includes('busy || saved.current') && shared.includes('saved.current = true;'), 'a second click never registers twice');
  assert.ok(shared.includes('setDuplicate(samePhone(found.items, form.phone));'), 'the existing phone duplicate check');
  assert.ok(shared.includes('استخدام هذا المريض'), 'continue with the patient already registered on that phone');
  assert.ok(read('pages/RegisterPatientPage.tsx').includes('<RegistrationFields reg={reg} />'), 'the page uses the same fields');
  // Registering creates the patient only: no appointment, arrival, Visit or payment request in the registration.
  const register = shared.slice(shared.indexOf('async function register()'), shared.indexOf('const fieldErrors'));
  for (const gone of ['/appointments', '/arrival', '/visits', '/payments']) {
    assert.ok(!register.includes(gone), gone);
  }
});

test('«إضافة لليوم»: an explicit regular appointment now with the chosen Doctor, then the arrival — existing APIs, once per click', () => {
  const actions = read('components/operations/SheetPatientActions.tsx');
  const add = actions.slice(actions.indexOf('export function AddToToday'));
  assert.ok(add.includes("api.post<{ id: string }>('/api/sales/appointments', {") && add.includes("kind: 'Standard'"));
  assert.ok(add.includes('await api.post(`/api/sales/appointments/${appointment.id}/arrival`);'));
  assert.ok(add.includes('if (sending.current) {') && add.includes('let appointment = booked;'), 'a retry after the booking only records the arrival');
  assert.ok(add.includes('اختر الطبيب.') && add.includes('حجز الآن وتسجيل الحضور'));
  const checkIn = read('components/operations/PatientCheckIn.tsx');
  assert.ok(checkIn.includes("const canWalkIn = can('Scheduling.Appointments.Book') && can('Scheduling.Arrival.Record');"));
  assert.ok(checkIn.includes('<Icon name="userCheck" size={16} /> إضافة لليوم') && checkIn.includes('<Icon name="calendar" size={15} /> حجز موعد'));
});
