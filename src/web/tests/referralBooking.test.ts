// Owner decision 2026-11-15: «تحويلات الأطباء» for Sales / Reception is «view and book» — no status filter, column or dropdown; one
// «حجز موعد» per referral opening the normal booking form for that patient with the referral shown beside it.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import type { SalesReferral } from '../src/api/task3.ts';
import { referralBookingTarget, referralReason, referralStart } from '../src/lib/referrals.ts';

const read = (path: string) => readFileSync(new URL(`../src/${path}`, import.meta.url), 'utf8');

const referral: SalesReferral = {
  id: 'r-1', patient: { id: 'p-1', patientCode: 'P-000027', fullName: 'ياسر كمال حمدي', phone: '01000001026' }, referralType: 'Implant',
  reason: 'فقد ضرس ويحتاج تقييم زراعة', followUpInstructions: 'الحجز خلال أسبوعين', status: 'New', referringDoctorId: 'd-1',
  referringDoctorName: 'د. هشام عبد الرحمن', createdAt: '2026-10-21T13:08:00Z', version: '"1"', nextBooking: null,
};

test('«حجز موعد» opens the booking form for the referred patient and carries the referral to show — nothing to store', () => {
  const target = referralBookingTarget(referral, 'زراعة');
  assert.equal(target.to, '/appointments?patientId=p-1');
  assert.deepEqual(target.state.referralBooking, {
    referralId: 'r-1', patient: { id: 'p-1', patientCode: 'P-000027', fullName: 'ياسر كمال حمدي' }, destination: 'زراعة',
    reason: 'فقد ضرس ويحتاج تقييم زراعة', instructions: 'الحجز خلال أسبوعين', doctorName: 'د. هشام عبد الرحمن',
  });
  assert.ok(!JSON.stringify(target).includes('01000001026'), 'the phone does not travel');
  // The booking page takes it only for the same patient.
  assert.deepEqual(referralStart('p-1', target.state)?.patient, { id: 'p-1', patientCode: 'P-000027', fullName: 'ياسر كمال حمدي' });
  assert.equal(referralStart('p-2', target.state), null);
  assert.equal(referralStart('p-1', null), null);
  assert.equal(referralStart('p-1', { bookingFor: { id: 'p-1' } }), null);
  // The visit reason starts from the referral (editable) within the API's 500 characters.
  assert.equal(referralReason(target.state.referralBooking), 'تحويل زراعة: فقد ضرس ويحتاج تقييم زراعة');
  assert.equal(referralReason({ ...target.state.referralBooking, reason: 'س'.repeat(600) }).length, 500);
});

test('Sales and the Manager see the same simple table: no status filter, column or dropdown; one «حجز موعد» per referral; live', () => {
  const page = read('pages/ReferralsPage.tsx');
  // Owner decision 2026-11-21 (Sales / Manager unification) supersedes the Manager's status column of 2026-11-15.
  assert.ok(!page.includes('showStatus') && !page.includes('<select') && !page.includes('<th>الحالة</th>'));
  assert.ok(page.includes("useLoad<SalesReferral[]>('/api/sales/referrals')"), 'both read every referral');
  assert.ok(page.includes('{canBook && <th>حجز موعد</th>}') && page.includes("const canBook = can('Scheduling.Appointments.Book');"));
  assert.ok(page.includes('<Icon name="calendar" size={15} /> حجز موعد'));
  assert.ok(page.includes('const target = referralBookingTarget(r, referralTypeLabels[r.referralType]);'));
  assert.ok(page.includes('useLiveReload(() => void reload());'), 'a new referral shows without a refresh');
  assert.ok(page.includes('{r.nextBooking && ('), 'an existing booking is shown before booking again');
  // Opening / booking never touches the referral: the page writes nothing at all.
  assert.equal(page.match(/api\.(post|put|patch|delete)/g), null);
  for (const header of ['التاريخ', 'المريض', 'الجهة', 'السبب', 'تعليمات المتابعة', 'الطبيب']) {
    assert.ok(page.includes(`<th>${header}</th>`), header);
  }
});

test('the booking form shows the referral, starts with its reason and books once per click (existing booking API, no new engine)', () => {
  const page = read('pages/AppointmentsPage.tsx');
  assert.ok(page.includes('const referral = referralStart(params.get(\'patientId\'), location.state);'));
  assert.ok(page.includes('حجز من تحويل <strong>{referral.doctorName}</strong>'));
  assert.ok(page.includes('اختر الطبيب المناسب للخدمة المطلوبة.'), 'no Doctor is forced');
  assert.ok(page.includes('useState(() => (referral ? referralReason(referral) : \'\'))'));
  assert.ok(page.includes('if (!start || durationProblem(duration) || sending.current) {') && page.includes('sending.current = true;'));
  assert.ok(page.includes('disabled={!patient || busy}'));
  assert.equal(page.match(/api\.post\('\/api\/sales\/appointments',/g)?.length, 1);
  assert.ok(read('lib/notifications.ts').includes("case 'Referral':\n      return '/referrals';"), 'the notification opens «تحويلات الأطباء»');
});
