// The operations workspace (Owner decision 2026-11-13): Lead outcomes and follow-ups, the inbox, the Daily Sheet's display rules and
// the Doctor-grouped schedule. `npm run test`.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import type { DailySheetRow } from '../src/api/operations.ts';
import type { SalesAppointment } from '../src/api/task3.ts';
import { checkInOptions, columnTotals, electronicParts, matchesSearch, openFiles, proceduresText, rowState } from '../src/lib/dailySheet.ts';
import {
  contactBody, contactOutcomeLabels, contactOutcomes, contactOutcomeTones, contactProblem, followUpBucket, leadDisplayName, leadsQuery, telLink,
  whatsAppLink,
} from '../src/lib/leads.ts';
import { navGroups } from '../src/lib/nav.ts';
import { inboxChanged, notificationSubject, notificationTarget } from '../src/lib/notifications.ts';
import { dayCounts, doctorBoards, doctorTables } from '../src/lib/schedule.ts';

// ---------- Leads ----------

test('the five contact outcomes, in order, each with its own label and a colour that is never alone', () => {
  assert.deepEqual([...contactOutcomes], ['Interested', 'InterestedBooked', 'NoAnswer', 'WhatsAppSent', 'NotInterested']);
  assert.deepEqual(contactOutcomes.map((o) => contactOutcomeLabels[o]), ['مهتم', 'مهتم وحجز', 'لم يرد', 'تم إرسال واتساب', 'غير مهتم']);
  assert.equal(contactOutcomeTones.Interested, 'success');
  assert.equal(contactOutcomeTones.NoAnswer, 'warning');
  assert.equal(contactOutcomeTones.NotInterested, 'neutral');
});

test('a Lead without a name shows a display-only fallback and is never sent a made-up name', () => {
  assert.equal(leadDisplayName({ name: null }), 'بدون اسم بعد');
  assert.equal(leadDisplayName({ name: '  ' }), 'بدون اسم بعد');
  assert.equal(leadDisplayName({ name: 'ريم' }), 'ريم');
  const panel = readFileSync(new URL('../src/components/leads/LeadPanel.tsx', import.meta.url), 'utf8');
  // The name request carries the typed name only.
  assert.ok(panel.includes("api.put<Lead>(`/api/sales/leads/${lead.id}/name`, { name: name.trim() }, lead.version)"));
  for (const fake of ['Unknown', 'N/A', 'عميل مجهول']) {
    assert.ok(!panel.includes(`'${fake}'`), fake);
  }
});

test('«هكلمه تاني يوم» sets the follow-up date; a contact without it clears the date; not interested never gets one', () => {
  assert.deepEqual(contactBody('NoAnswer', '  اتصل بعد الخامسة ', '2026-11-14'),
    { outcome: 'NoAnswer', notes: 'اتصل بعد الخامسة', nextFollowUpDate: '2026-11-14' });
  assert.deepEqual(contactBody('Interested', '', null), { outcome: 'Interested', notes: null, nextFollowUpDate: null });
  assert.deepEqual(contactBody('NotInterested', '', '2026-11-14'), { outcome: 'NotInterested', notes: null, nextFollowUpDate: null });
});

test('«مهتم وحجز» needs a real booking and a follow-up date is today or later', () => {
  const today = '2026-11-13';
  assert.equal(contactProblem(null, null, today, false), 'اختر نتيجة التواصل.');
  assert.match(contactProblem('InterestedBooked', null, today, false)!, /حجز موعد فعلي/);
  assert.equal(contactProblem('InterestedBooked', null, today, true), null);
  assert.equal(contactProblem('NoAnswer', '2026-11-12', today, false), 'موعد المتابعة يكون اليوم أو بعده.');
  assert.equal(contactProblem('NoAnswer', '2026-11-13', today, false), null);
});

test('follow-ups: today, overdue and upcoming against the clinic date; «متابعات اليوم» asks the server for today and earlier', () => {
  assert.equal(followUpBucket(null, '2026-11-13'), 'none');
  assert.equal(followUpBucket('2026-11-12', '2026-11-13'), 'overdue');
  assert.equal(followUpBucket('2026-11-13', '2026-11-13'), 'today');
  assert.equal(followUpBucket('2026-11-20', '2026-11-13'), 'upcoming');
  assert.equal(leadsQuery('due', ''), 'page=1&pageSize=25&followUp=due');
  assert.equal(leadsQuery('new', ' 010 '), 'page=1&pageSize=25&q=010&outcome=none&open=true');
  assert.equal(leadsQuery('NoAnswer', '', 2), 'page=2&pageSize=25&outcome=NoAnswer');
  assert.equal(leadsQuery('all', 'ريم'), `page=1&pageSize=25&q=${encodeURIComponent('ريم')}`);
});

test('call and WhatsApp links dial the stored number', () => {
  assert.equal(telLink('010 1234-5678'), 'tel:01012345678');
  assert.equal(whatsAppLink('01012345678'), 'https://wa.me/201012345678');
  assert.equal(whatsAppLink('+20 101 234 5678'), 'https://wa.me/201012345678');
  assert.equal(whatsAppLink('00201012345678'), 'https://wa.me/201012345678');
});

test('there is no standalone «متابعاتي» or «راتبي» for Sales; «إدارة اليوم» is Sales, the Daily Sheet page is the Manager\'s', () => {
  const sales = new Set(['Crm.Leads.ViewOwn', 'Reports.DailySheet.Read', 'Notifications.Read.Own', 'Patients.Search.Contact']);
  const items = navGroups((k) => sales.has(k), 'SALES_RECEPTION').flatMap((g) => g.items);
  assert.ok(items.some((i) => i.to === '/today' && i.label === 'إدارة اليوم'));
  assert.ok(!items.some((i) => i.to === '/daily-sheet'));
  assert.ok(!items.some((i) => i.to === '/follow-ups' || i.label === 'متابعاتي' || i.label === 'راتبي'));
  const manager = navGroups(() => true, 'MANAGER').flatMap((g) => g.items);
  assert.ok(manager.some((i) => i.to === '/daily-sheet'));
  assert.ok(!manager.some((i) => i.to === '/today'));
  // The Doctor and the Moderator never get either.
  assert.ok(!navGroups(() => true, 'DOCTOR').flatMap((g) => g.items).some((i) => i.to === '/today' || i.to === '/daily-sheet'));
  assert.ok(!navGroups(() => true, 'MODERATOR').flatMap((g) => g.items).some((i) => i.to === '/today' || i.to === '/daily-sheet'));
});

// ---------- inbox ----------

test('a new notification is detected by its id, never on the first figure of a page', () => {
  const first = { unread: 2, latestId: 'n1', latestType: 'LeadAssigned', latestAt: '2026-11-13T10:00:00Z' };
  assert.equal(inboxChanged(null, first), false);
  assert.equal(inboxChanged(first, { ...first, unread: 1 }), false); // read elsewhere: nothing new
  assert.equal(inboxChanged(first, { ...first, latestId: 'n2', unread: 3 }), true);
});

test('opening a notification goes to the Lead, the patient or the list it is about', () => {
  assert.equal(notificationTarget({ relatedEntityType: 'Lead', relatedEntityId: 'l1', patient: null }), '/leads?lead=l1');
  assert.equal(notificationTarget({ relatedEntityType: 'Patient', relatedEntityId: 'p1', patient: { id: 'p1' } }), '/patients/p1');
  assert.equal(notificationTarget({ relatedEntityType: 'Appointment', relatedEntityId: 'a1', patient: { id: 'p1' } }), '/patients/p1');
  assert.equal(notificationTarget({ relatedEntityType: 'Visit', relatedEntityId: 'v1', patient: { id: 'p2' } }), '/patients/p2');
  assert.equal(notificationTarget({ relatedEntityType: 'Doctor', relatedEntityId: 'd1', patient: null }), '/today#doctors');
  assert.equal(notificationTarget({ relatedEntityType: 'Referral', relatedEntityId: 'r1', patient: { id: 'p1' } }), '/referrals');
  assert.equal(notificationTarget({ relatedEntityType: 'Something', relatedEntityId: 'x', patient: null }), null);
});

test('a notification names its patient, or the Doctor whose schedule changed when that Doctor is known', () => {
  const doctors = new Map([['d1', 'د. كريم فؤاد']]);
  const patient = { id: 'p1', patientCode: 'P-000001', fullName: 'هدى' };
  assert.equal(notificationSubject({ relatedEntityType: 'Appointment', relatedEntityId: 'a1', patient }, doctors), 'P-000001 — هدى');
  assert.equal(notificationSubject({ relatedEntityType: 'Doctor', relatedEntityId: 'd1', patient: null }, doctors), 'د. كريم فؤاد');
  assert.equal(notificationSubject({ relatedEntityType: 'Doctor', relatedEntityId: 'gone', patient: null }, doctors), null);
  assert.equal(notificationSubject({ relatedEntityType: 'Lead', relatedEntityId: 'd1', patient: null }, doctors), null);
});

// ---------- Daily Sheet ----------

const row = (over: Partial<DailySheetRow>): DailySheetRow => ({
  kind: 'Appointment', appointmentId: 'a1', visitId: null, patient: { id: 'p1', patientCode: 'P-1', fullName: 'مريض' }, phone: '010',
  startAt: '2026-11-13T08:00:00Z', appointmentStatus: 'Confirmed', arrivedAt: null, visitStatus: null, doctorName: 'د. أحمد', procedures: [],
  cost: null, consultation: null, cash: '0.00', instaPay: '0.00', card: '0.00', remaining: null, patientOutstanding: '0.00', salesName: null,
  salesIsOriginal: false, ...over,
});

test('a confirmed appointment shows no treatment and no money until something really happened', () => {
  const confirmed = row({});
  assert.deepEqual(rowState(confirmed), { label: 'مؤكد', tone: 'info' });
  assert.equal(proceduresText(confirmed), '—');
  assert.equal(rowState(row({ arrivedAt: '2026-11-13T07:55:00Z' })).label, 'وصل — في الانتظار');
  assert.equal(rowState(row({ arrivedAt: 'x', appointmentStatus: 'InTreatment', visitStatus: 'InProgress' })).label, 'عند الطبيب');
  assert.equal(rowState(row({ appointmentStatus: 'Completed', visitStatus: 'Finalized' })).label, 'تم الكشف');
  // Confirmation is not arrival; a No Show never looks treated.
  assert.equal(rowState(row({ appointmentStatus: 'NoShow' })).label, 'لم يحضر');
  assert.equal(rowState(row({ appointmentStatus: 'Cancelled' })).label, 'ملغي');
  assert.equal(rowState(row({ kind: 'Collection', appointmentId: null })).label, 'تحصيل فقط');
});

test('several treatments of one Visit stay one row; INSTA / V.C names its InstaPay and Visa parts', () => {
  const visit = row({ procedures: [{ name: 'علاج عصب', price: '1500.00' }, { name: 'حشو', price: '400.00' }] });
  assert.equal(proceduresText(visit), 'علاج عصب + حشو');
  assert.deepEqual(electronicParts({ instaPay: '500.00', card: '0.00' }), { total: '500.00', parts: ['إنستاباي 500.00'] });
  assert.deepEqual(electronicParts({ instaPay: '300.00', card: '200.50' }), { total: '500.50', parts: ['إنستاباي 300.00', 'فيزا 200.50'] });
  assert.deepEqual(electronicParts({ instaPay: '0.00', card: '0.00' }), { total: '0.00', parts: [] });
});

test('column totals are exact decimal sums (a refund of the day is negative)', () => {
  const totals = columnTotals([
    row({ cost: '1900.00', cash: '1000.00', instaPay: '500.00', remaining: '400.00', consultation: '150.00' }),
    row({ appointmentId: 'a2', cost: null, cash: '-200.00', card: '0.10' }),
    row({ appointmentId: 'a3', cost: '0.20', card: '0.20' }),
  ]);
  assert.deepEqual(totals, { cost: '1900.20', consultation: '150.00', cash: '800.00', instaPay: '500.00', card: '0.30', remaining: '400.00' });
});

test('the sheet search finds a patient of the day by name, code or phone — letter variants and Arabic digits included', () => {
  const rows = [
    row({ appointmentId: 'a', patient: { id: 'p1', patientCode: 'P-000123', fullName: 'إيمان سعد البنا' }, phone: '01012345678' }),
    row({ appointmentId: 'b', patient: { id: 'p2', patientCode: 'P-000045', fullName: 'هدى مصطفى الشريف' }, phone: '01198765432' }),
    row({ appointmentId: 'c', kind: 'Collection', patient: { id: 'p3', patientCode: 'P-000900', fullName: 'عمرو طارق' }, phone: null }),
  ];
  const ids = (q: string) => rows.filter((r) => matchesSearch(r, q)).map((r) => r.appointmentId);
  assert.deepEqual(ids(''), ['a', 'b', 'c']);
  assert.deepEqual(ids('   '), ['a', 'b', 'c']);
  assert.deepEqual(ids('ايمان'), ['a']); // إ / ا
  assert.deepEqual(ids('هدي مصطفي'), ['b']); // ى / ي, spaces
  assert.deepEqual(ids('P-000045'), ['b']);
  assert.deepEqual(ids('p-000045'), ['b']); // case
  assert.deepEqual(ids('123'), ['a']); // the code without its zeros
  assert.deepEqual(ids('٠١١٩٨٧'), ['b']); // Arabic-Indic digits of the phone
  assert.deepEqual(ids('98765'), ['b']);
  assert.deepEqual(ids('900'), ['c']); // a row without a phone is still found by its code
  assert.deepEqual(ids('غير موجود'), []);
});

test('a row turns «الملف مفتوح عند الطبيب» by the patient the Doctor has open, from presence ids only', () => {
  const open = openFiles([{ patientId: 'p2', visitId: null, openSince: 'x' }, { patientId: 'p2', visitId: 'v', openSince: 'y' }]);
  assert.deepEqual([...open], ['p2']);
  assert.equal(open.has('p1'), false);
  const view = readFileSync(new URL('../src/components/operations/DailySheetView.tsx', import.meta.url), 'utf8');
  assert.ok(view.includes('الملف مفتوح عند الطبيب'));
  assert.ok(view.includes('openFiles.has(r.patient.id)'));
});

test('the Daily Sheet toolbar is search and day only: no add-patient, Excel, print or filter control', () => {
  const view = readFileSync(new URL('../src/components/operations/DailySheetView.tsx', import.meta.url), 'utf8');
  const nav = readFileSync(new URL('../src/components/operations/DayNav.tsx', import.meta.url), 'utf8');
  for (const absent of ['إضافة مريض', 'Excel', 'xlsx', 'تصدير', 'طباعة', 'print', 'تصفية', 'filter-chips', 'Filter']) {
    assert.ok(!view.includes(absent), absent);
  }
  assert.ok(view.includes('type="search"'));
  for (const control of ['اليوم السابق', 'اليوم التالي', 'اختر اليوم', 'today-button']) {
    assert.ok(nav.includes(control), control);
  }
  // Registration itself stays where it was: the Manager's page and the Moderator's intake.
  const app = readFileSync(new URL('../src/App.tsx', import.meta.url), 'utf8');
  assert.ok(app.includes('path="patients/new"') && app.includes('path="intake/patient"'));
});

test('the Daily Sheet keeps the clinic\'s columns, and the summary its words', () => {
  const view = readFileSync(new URL('../src/components/operations/DailySheetView.tsx', import.meta.url), 'utf8');
  for (const column of ['الاسم', 'الرقم', 'التكلفة', 'الإجراء', 'CASH', 'INSTA / V.C', 'الكشف', 'DR', 'الباقي', 'السيلز', 'الحالة']) {
    assert.ok(view.includes(`>${column}</th>`), column);
  }
  for (const label of ['grosscash', 'instapay / V.C', 'مجموع المصروفات', 'total income', 'netcash']) {
    assert.ok(view.includes(`label="${label}"`), label);
  }
});

// ---------- Doctor boards ----------

const appt = (id: string, doctor: string, status: SalesAppointment['status'], startAt: string, arrivedAt: string | null = null): SalesAppointment => ({
  id, patient: { id: `p-${id}`, patientCode: id, fullName: id, phone: null }, doctor: { id: doctor, name: doctor }, startAt, durationMinutes: 30,
  effectiveEndAt: startAt, status, reason: 'كشف', salesNotes: null, kind: 'Standard', previousAppointmentId: null, rescheduledToAppointmentId: null, arrivedAt,
  arrivalRecordedByUserId: null, statusChangedAt: null, statusChangeReason: null, visitEndedAt: null, createdAt: startAt, version: '"1"',
});

test('one board per active Doctor, appointments by time, closed ones last, a rescheduled one only under its new date', () => {
  const doctors = [{ id: 'd1', name: 'د. أحمد', specialty: null }, { id: 'd2', name: 'د. محمد', specialty: null }];
  const boards = doctorBoards(doctors, [
    appt('b', 'd1', 'Confirmed', '2026-11-13T10:00:00Z'),
    appt('a', 'd1', 'Scheduled', '2026-11-13T09:00:00Z', '2026-11-13T08:55:00Z'),
    appt('c', 'd1', 'NoShow', '2026-11-13T08:00:00Z'),
    appt('r', 'd1', 'Rescheduled', '2026-11-13T11:00:00Z'),
    appt('x', 'd9', 'Confirmed', '2026-11-13T12:00:00Z'),
  ]);
  assert.deepEqual(boards.map((b) => b.doctor.id), ['d1', 'd2', 'd9']); // an appointment never disappears with its Doctor
  assert.deepEqual(boards[0]!.active.map((a) => a.id), ['a', 'b']);
  assert.deepEqual(boards[0]!.closed.map((a) => a.id), ['c']);
  assert.equal(boards[0]!.waiting, 1);
  assert.deepEqual(boards[1]!.active, []);
});

test('the day\'s figures: confirmed is not arrived; arrival is counted from the arrival time, not a status', () => {
  const counts = dayCounts([
    appt('1', 'd', 'Confirmed', 't'),
    appt('2', 'd', 'Confirmed', 't', 'arrived'),
    appt('3', 'd', 'InTreatment', 't', 'arrived'),
    appt('4', 'd', 'Completed', 't', 'arrived'),
    appt('5', 'd', 'NoShow', 't'),
    appt('6', 'd', 'Rescheduled', 't'),
  ]);
  assert.deepEqual(counts, { confirmed: 2, arrived: 3, completed: 1, waiting: 1 });
});

// ---------- «الديلي شيت» on the Sales home (Owner decision 2026-11-14) ----------

test('check-in from the search: only a booked or confirmed appointment of today without an arrival offers «تسجيل حضور»', () => {
  const today = [
    appt('late', 'd1', 'Confirmed', '2026-11-14T11:00:00Z'),
    appt('early', 'd1', 'Scheduled', '2026-11-14T08:00:00Z'),
    appt('in', 'd2', 'Confirmed', '2026-11-14T09:00:00Z', '2026-11-14T08:55:00Z'),
    appt('moved', 'd2', 'Rescheduled', '2026-11-14T10:00:00Z'),
    appt('gone', 'd2', 'Cancelled', '2026-11-14T12:00:00Z'),
  ].map((a) => ({ ...a, patient: { ...a.patient, id: 'p' } }));
  const options = checkInOptions([...today, appt('other', 'd1', 'Confirmed', '2026-11-14T08:30:00Z')], 'p');
  assert.deepEqual(options.map((o) => [o.appointment.id, o.action]), [
    ['early', 'arrive'], ['in', 'arrived'], ['late', 'arrive'], ['gone', 'closed'],
  ]);
  assert.deepEqual(checkInOptions(today, 'nobody'), []);
  // Confirmation is not arrival: a confirmed appointment still needs the explicit action.
  assert.equal(checkInOptions([appt('c', 'd1', 'Confirmed', '2026-11-14T08:00:00Z')], 'p-c')[0].action, 'arrive');
});

test('the Sales home shows «الديلي شيت» itself, under the figures, from the existing sheet API and component', () => {
  const home = readFileSync(new URL('../src/pages/home/SalesHome.tsx', import.meta.url), 'utf8');
  const card = readFileSync(new URL('../src/components/operations/HomeDailySheet.tsx', import.meta.url), 'utf8');
  const checkIn = readFileSync(new URL('../src/components/operations/PatientCheckIn.tsx', import.meta.url), 'utf8');
  assert.ok(home.indexOf('<HomeDailySheet />') > home.indexOf('7. مرضى بدون تقييم مسجل'), 'after the seven figures');
  assert.ok(home.indexOf('<HomeDailySheet />') < home.indexOf('<div id="leads">'), 'before the dashboard lists');
  assert.ok(!home.includes('appointments(d.todaysAppointments)'), 'the old «1. مواعيد اليوم» list is replaced by the per-Doctor tables');
  assert.ok(card.includes('/api/sales/daily-sheet?date=') && card.includes('<DailySheetPanel') && card.includes('الديلي شيت'));
  // Arrival only through the existing endpoint, on an explicit click; search never records anything and creates no patient.
  assert.ok(checkIn.includes('/api/sales/appointments/${appointment.id}/arrival'));
  assert.ok(checkIn.includes('onClick={() => void arrive(a, p)}'));
  assert.ok(!checkIn.includes('/patients/new') && !checkIn.includes('إضافة مريض'));
});

// ---------- «مواعيد الأطباء اليوم» (Owner decision 2026-11-14) ----------

test('one table per active Doctor, only that Doctor\'s appointments, all of them by time; busy Doctors first', () => {
  const doctors = [{ id: 'd1', name: 'د. أحمد', specialty: null }, { id: 'd2', name: 'د. محمد', specialty: null }, { id: 'd3', name: 'د. حسن', specialty: null }];
  const tables = doctorTables(doctors, [
    appt('b', 'd2', 'Confirmed', '2026-11-13T09:00:00Z'),
    appt('a', 'd2', 'Scheduled', '2026-11-13T07:00:00Z'),
    appt('c', 'd2', 'Completed', '2026-11-13T08:00:00Z', '2026-11-13T07:55:00Z'),
    appt('x', 'gone', 'Confirmed', '2026-11-13T10:00:00Z'), // a Doctor no longer active keeps the appointment visible
    appt('m', 'd2', 'Rescheduled', '2026-11-13T11:00:00Z'),
    appt('n', 'd2', 'NoShow', '2026-11-13T06:00:00Z'),
    ...Array.from({ length: 12 }, (_, i) => appt(`r${i}`, 'd1', 'Confirmed', `2026-11-13T${String(6 + i).padStart(2, '0')}:30:00Z`)),
  ]);
  assert.deepEqual(tables.map((t) => t.doctor.id), ['d1', 'd2', 'gone', 'd3']); // busy first, in lookup order; the free one last
  assert.equal(tables[0].rows.length, 12); // all twelve, nothing cut off
  assert.deepEqual(tables[1].rows.map((r) => r.id), ['n', 'a', 'c', 'b', 'm']); // chronological, history included
  assert.ok(tables.every((t) => t.rows.every((r) => r.doctor.id === t.doctor.id)));
  assert.deepEqual(tables[1].counts, { total: 4, confirmed: 1, arrived: 1, inTreatment: 0, completed: 1, cancelled: 1 }); // the moved one is not counted
  assert.equal(tables[3].rows.length, 0);
});

test('the Doctor tables reuse the appointments page\'s actions and show arrival beside the status, never as one', () => {
  const tables = readFileSync(new URL('../src/components/operations/DoctorDayTables.tsx', import.meta.url), 'utf8');
  const page = readFileSync(new URL('../src/pages/AppointmentsPage.tsx', import.meta.url), 'utf8');
  for (const source of [tables, page]) {
    assert.ok(source.includes('useAppointmentActions(a, onChanged)') && source.includes('<AppointmentActionButtons'));
  }
  assert.ok(tables.includes('arrivalToday={isToday}'));
  assert.ok(tables.includes('className="arrival-chip"') && tables.includes('appointmentStatusLabels[a.status]'));
  for (const column of ['الوقت', 'المريض', 'رقم الهاتف', 'سبب الزيارة', 'السيلز', 'الحالة']) {
    assert.ok(tables.includes(`<th>${column}</th>`), column);
  }
  const home = readFileSync(new URL('../src/components/operations/HomeDailySheet.tsx', import.meta.url), 'utf8');
  assert.ok(home.includes('<DailySheetPanel sheet={sheet.data} day={day}') && home.includes('<DoctorDayTables day={day}'), 'one shared day');
});
