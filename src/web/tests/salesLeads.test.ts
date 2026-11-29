// Owner decisions 2026-11-27 — «عملائي المحتملون»: Sales / Reception creates Leads (one dialog shared with the Manager), and the month / day
// organisation really filters the list (on the server, together with the search), never showing a previous day's rows.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { outsideRange, rangeLabel, registrationRange, withRange } from '../src/lib/leadCalendar.ts';
import { duplicateNote, emptyNewLead, newLeadBody, newLeadProblems } from '../src/lib/leads.ts';
import { navGroups } from '../src/lib/nav.ts';

const read = (path: string) => readFileSync(new URL(`../src/${path}`, import.meta.url), 'utf8');

test('the Lead form: phone required, name optional (a phone-only Lead is valid), the Manager also names the owner', () => {
  assert.deepEqual(newLeadProblems(emptyNewLead(), false), { phone: 'رقم الهاتف مطلوب.' });
  assert.deepEqual(newLeadProblems({ ...emptyNewLead(), phone: '01012345678' }, false), {});
  assert.deepEqual(newLeadProblems({ ...emptyNewLead(), phone: '01012345678' }, true), { owner: 'اختر موظف المبيعات المسؤول.' });
  assert.deepEqual(newLeadProblems({ ...emptyNewLead(), phone: '01012345678', owner: 's1' }, true), {});
  assert.ok(newLeadProblems({ ...emptyNewLead(), phone: '0'.repeat(33) }, false).phone);
  assert.ok(newLeadProblems({ ...emptyNewLead(), phone: '010', name: 'x'.repeat(201) }, false).name);
});

test('the request: Sales never sends an owner (the server makes the Lead theirs); a blank name is null, never invented', () => {
  const form = { ...emptyNewLead(), phone: ' 01012345678 ', name: '  ', notes: 'يسأل عن الزراعة', owner: 's1' };
  assert.deepEqual(newLeadBody(form, false), {
    phone: '01012345678', name: null, source: null, interestedService: null, notes: 'يسأل عن الزراعة', nextFollowUpDate: null,
  });
  assert.equal('salesEmployeeId' in newLeadBody(form, false), false);
  assert.equal(newLeadBody(form, true).salesEmployeeId, 's1');
});

test('the duplicate hint is informational and never says whose record it is', () => {
  assert.equal(duplicateNote(null), null);
  assert.equal(duplicateNote({ patientExists: false, leadExists: false }), null);
  assert.match(duplicateNote({ patientExists: false, leadExists: true }) ?? '', /لعميل محتمل آخر.*الحفظ مسموح/);
  assert.match(duplicateNote({ patientExists: true, leadExists: true }) ?? '', /لمريض مسجّل ولعميل محتمل/);
});

test('the date range goes to the server with the search; only «متابعات اليوم» looks across every month', () => {
  assert.deepEqual(registrationRange('2026-11', '2026-11-08', false), { from: '2026-11-08', to: '2026-11-08' });
  assert.deepEqual(registrationRange('2026-11', null, false), { from: '2026-11-01', to: '2026-11-30' });
  assert.equal(registrationRange('2026-11', '2026-11-08', true), null);
  assert.equal(withRange('page=1&q=x', { from: '2026-11-21', to: '2026-11-21' }), 'page=1&q=x&from=2026-11-21&to=2026-11-21');
  const page = read('pages/LeadsPage.tsx');
  assert.ok(page.includes("const ignoreDates = filter === 'due';")); // the search no longer drops the chosen date
  assert.match(rangeLabel('2026-11', '2026-11-21', false) ?? '', /^يوم .*٢١ نوفمبر ٢٠٢٦/);
  assert.equal(rangeLabel('2026-11', null, false), 'شهر نوفمبر ٢٠٢٦');
  assert.equal(rangeLabel('2026-11', null, true), null);
});

test('rows the server did not limit to the chosen day are detected instead of being shown as that day', () => {
  const cairoDate = (iso: string) => new Date(Date.parse(iso) + 2 * 3600_000).toISOString().slice(0, 10); // +02:00 in November
  const day = { from: '2026-11-08', to: '2026-11-08' };
  assert.equal(outsideRange(['2026-11-08T21:30:00Z', '2026-11-08T08:00:00Z'], day, cairoDate), false); // 23:30 Cairo is still the 8th
  assert.equal(outsideRange(['2026-11-08T22:15:00Z'], day, cairoDate), true); // 00:15 Cairo on the 9th
  assert.equal(outsideRange(['2026-10-01T10:00:00Z'], null, cairoDate), false); // no date limit (follow-ups)
});

test('a slower answer for an earlier day never replaces the newer one, and the previous rows are hidden while loading', () => {
  const useLoad = read('lib/useLoad.ts');
  assert.ok(useLoad.includes('const ticket = ++latest.current;'));
  assert.ok(useLoad.includes('if (ticket === latest.current) {'));
  assert.ok(useLoad.includes('stale: loaded.data !== null && loaded.url !== url'));
  const page = read('pages/LeadsPage.tsx');
  assert.ok(page.includes('const current = list.stale ? null : list.data;'));
  assert.ok(page.includes('لا يوجد عملاء محتملون في هذا اليوم'));
  assert.ok(page.includes('عرض كل الشهر'));
  // The day strip never shows a misleading 0 when its counts could not be loaded.
  const nav = read('components/leads/MonthDayNav.tsx');
  assert.ok(nav.includes('تعذّر تحميل أعداد الأيام'));
  assert.ok(nav.includes("failed ? '—'"));
});

test('«إضافة عميل محتمل» is one button beside the title for Sales / Reception and the Manager; the dialog says إلغاء / حفظ العميل المحتمل', () => {
  const page = read('pages/LeadsPage.tsx');
  assert.ok(page.includes("actions={can('Crm.Leads.Create') ? ("));
  assert.ok(page.includes('<Icon name="plus" size={18} /> إضافة عميل محتمل'));
  const dialog = read('components/leads/CreateLeadDialog.tsx');
  assert.ok(dialog.includes("api.post<Lead>('/api/sales/leads', newLeadBody(form, manager))"));
  assert.ok(dialog.includes("'/api/sales/leads/phone-check'"));
  assert.ok(dialog.includes('حفظ العميل المحتمل'));
  assert.ok(dialog.includes('إلغاء'));
  assert.ok(dialog.includes('{manager && ('));
});

test('both internal-cost sheets stay in the Sales and Manager menus (and only there)', () => {
  const sheets = (role: 'SALES_RECEPTION' | 'MANAGER' | 'DOCTOR' | 'MODERATOR', keys: string[]) =>
    navGroups((k) => keys.includes(k), role).flatMap((g) => g.items.map((i) => i.to)).filter((to) => to.endsWith('-expenses'));
  for (const role of ['SALES_RECEPTION', 'MANAGER'] as const) {
    assert.deepEqual(sheets(role, ['Reports.LabExpenses.Read']), ['/lab-expenses', '/implant-expenses'], role);
    assert.deepEqual(sheets(role, []), [], `${role} without the key`); // the server grants the key; the menu follows it
  }
  assert.deepEqual(sheets('MODERATOR', ['Reports.LabExpenses.Read']), []);
});

/** The declarations of the first rule whose selector list is exactly `selector`. */
const ruleBody = (css: string, selector: string) => {
  const start = css.indexOf(`\n${selector} {`);
  assert.ok(start >= 0, `${selector} has a rule`);
  return css.slice(start, css.indexOf('}', start));
};

test('the Leads list keeps the full width with or without its table (an empty day, loading or an error never collapses it to a 28rem card)', () => {
  const css = read('styles.css');
  // A plain .card is a narrow form card that widens only while it holds a table — the cause of the reported collapse.
  assert.match(ruleBody(css, '.card'), /width: min\(100%, 28rem\)/);
  for (const selector of ['.leads-list', '.finance-card']) {
    const body = ruleBody(css, selector);
    assert.match(body, /\n {2}width: 100%;/, `${selector} is always full width`);
    assert.match(body, /\n {2}min-width: 0;/, `${selector} lets the day strip / chips scroll inside it`);
  }
  assert.match(ruleBody(css, '.day-strip'), /overflow-x: auto/);
  // The list card is rendered in every state, so its width never depends on which branch React shows.
  const page = read('pages/LeadsPage.tsx');
  assert.ok(page.includes('<div className="leads-list card">'));
});
