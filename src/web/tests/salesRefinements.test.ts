// Owner decisions of 2026-11-15 (Sales / Reception): no call / WhatsApp icons in the Leads table, «إضافة تقييم» straight from the Sales
// home, and no «الحالة» column on «تحويلات الأطباء» for Sales (the Manager keeps it). UI-only changes, checked on the sources.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';

const read = (path: string) => readFileSync(new URL(`../src/${path}`, import.meta.url), 'utf8');
const between = (text: string, from: string, to: string) => text.slice(text.indexOf(from), text.indexOf(to));

test('«عملائي المحتملون»: no call / WhatsApp icons and no empty actions column; the phone, the panel and contact logging stay', () => {
  const page = read('pages/LeadsPage.tsx');
  // Owner decision 2026-11-21: one workspace for Sales and the Manager (the Manager adds only its «المسؤول» column).
  const sales = between(page, 'function LeadsWorkspace(', 'function ReassignLead(');
  assert.ok(!sales.includes('ContactLinks'), 'the row icons are gone');
  assert.ok(!sales.includes('tel:') && !sales.includes('wa.me'));
  assert.ok(!sales.includes('aria-label="إجراءات"') && !sales.includes('className="actions"'), 'no empty actions column');
  const headers = [...sales.matchAll(/<th>([^<{]+)<\/th>/g)].map((m) => m[1]);
  assert.deepEqual(headers, ['العميل', 'الهاتف', 'آخر تواصل', 'المتابعة القادمة', 'الحجز', 'المسؤول']);
  assert.ok(sales.includes('{manager && <th>المسؤول</th>}'), 'the extra column is the Manager\'s only');
  assert.ok(sales.includes(`<td data-label="الهاتف" className="ltr phone-number">{lead.phone ?? '—'}</td>`));
  assert.ok(sales.includes('<LeadPanel lead={selected} onChanged={changed} />'));
  // The Lead panel keeps its own call / WhatsApp links and the contact form; «إدارة اليوم» is unrelated and unchanged.
  const panel = read('components/leads/LeadPanel.tsx');
  assert.ok(panel.includes('<ContactLinks phone={lead.phone} />'));
  assert.ok(panel.includes('api.post<Lead>(`/api/sales/leads/${lead.id}/contacts`'));
  assert.ok(read('pages/TodayPage.tsx').includes('<ContactLinks phone={lead.phone} compact />'));
});

test('Sales home «مرضى بدون تقييم مسجل»: every row has «إضافة تقييم» with its patient and latest Doctor preselected', () => {
  const home = read('pages/home/SalesHome.tsx');
  const section = between(home, '<div id="feedback">', '{adding &&');
  assert.ok(section.includes('<ShowMoreList'), 'the existing list and its «عرض الكل» stay');
  assert.ok(section.includes('<Link to="/feedback">التقييمات</Link>'));
  assert.ok(section.includes('{f.doctorName} — آخر زيارة'), 'the Doctor and the last Visit stay on the row');
  assert.ok(section.includes('إضافة تقييم') && section.includes('canRecordFeedback &&'), 'one compact action per row, only with the recording permission');
  assert.ok(section.includes('patient: { id: f.patient.id, patientCode: f.patient.patientCode, fullName: f.patient.fullName }, doctorId: f.doctorId'));
  assert.ok(home.includes("const canRecordFeedback = can('Feedback.Entries.Record');"));
  assert.ok(home.includes('<AddFeedbackDialog initial={adding} onClose={() => setAdding(null)} onSaved={feedbackSaved} />'));
  // After saving: close, Arabic confirmation, then the list and its count reload from the dashboard (no browser refresh).
  const saved = between(home, 'async function feedbackSaved()', 'return (');
  assert.ok(saved.includes('setAdding(null);') && saved.includes('await reload();'));
  assert.ok(home.includes('تم حفظ تقييم {savedFor}، ويظهر الآن في «التقييمات المسجلة».'));
  assert.ok(home.includes('value={d.patientsWithoutFeedback.length}'), 'the figure is the reloaded list');
  assert.ok(read('api/task4.ts').includes('patientsWithoutFeedback: { patient: PatientRef; doctorId: string; doctorName: string; lastVisitAt: string }[];'));
});

test('«إضافة تقييم» dialog: the fixed patient, a required Doctor and words, inline Arabic messages, one save per click', () => {
  const dialog = read('components/feedback/FeedbackDialogs.tsx');
  const add = between(dialog, 'export function AddFeedbackDialog', 'export function FeedbackReadDialog');
  assert.ok(add.includes('{initial.patient ? ('), 'opened from a row: the patient is shown, not searchable');
  assert.ok(add.includes('<DoctorSelect value={doctorId}'));
  for (const message of ['اختر المريض.', 'اختر الطبيب.', 'اكتب التقييم كما قاله المريض.']) {
    assert.ok(add.includes(message), message);
  }
  assert.ok(add.includes('<small className="field-error">{problems.comment}</small>'), 'messages sit under their field');
  assert.ok(add.includes('if (sending.current) {') && add.includes('sending.current = true;'), 'a double click sends one request');
  assert.ok(add.includes("api.post('/api/sales/feedback-entries', { patientId: patient.id, doctorId, comment: comment.trim() })"));
  assert.ok(add.includes('حفظ التقييم') && add.includes('إلغاء'));
  for (const gone of ['rating', '★', '/link', 'whatsapp', 'status']) {
    assert.ok(!add.toLowerCase().includes(gone.toLowerCase()), gone);
  }
  assert.ok(dialog.includes("import { Dialog } from '../Dialog';"));
  assert.ok(read('components/Dialog.tsx').includes('onSubmit={onSubmit} noValidate'), 'Arabic messages instead of the browser bubble');
  // «التقييمات» uses the same dialog (one implementation).
  assert.ok(read('pages/FeedbackPages.tsx').includes("import { AddFeedbackDialog, FeedbackReadDialog, feedbackText } from '../components/feedback/FeedbackDialogs';"));
});

test('«تحويلات الأطباء»: no «الحالة» column or dropdown for anyone (Owner decision 2026-11-21); the other columns stay', () => {
  const page = read('pages/ReferralsPage.tsx');
  assert.ok(!page.includes('showStatus') && !page.includes('<th>الحالة</th>') && !page.includes('<select'));
  for (const header of ['التاريخ', 'المريض', 'الجهة', 'السبب', 'تعليمات المتابعة', 'الطبيب']) {
    assert.ok(page.includes(`<th>${header}</th>`), header);
    assert.ok(page.includes(`data-label="${header}"`), `${header} is labelled on phones`);
  }
  const css = read('styles.css');
  assert.ok(css.includes('.referrals-table.no-status .ref-text'), 'the freed width goes to the text columns');
  assert.ok(css.includes('.referrals-table td[data-label]::before'), 'rows become labelled cards on phones');
});
