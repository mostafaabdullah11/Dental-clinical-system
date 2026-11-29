// Owner decision 2026-11-15: «تسجيل دفعة» from the Daily Sheet — the payable lines, the derived payment state, the requests (existing
// finance + Orthodontic installment APIs) and the wiring of the sheet and the dialog.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import type { OrthoCaseView, PatientBalance, SalesCharge } from '../src/api/task4.ts';
import { paymentState } from '../src/lib/dailySheet.ts';
import { checkAmounts, initialAmounts, paymentLines, paymentRequests } from '../src/lib/sheetPayment.ts';

const read = (path: string) => readFileSync(new URL(`../src/${path}`, import.meta.url), 'utf8');

function charge(id: string, over: Partial<SalesCharge>): SalesCharge {
  return {
    id, kind: 'Treatment', procedureName: 'حشو', treatingDoctor: { id: 'd1', name: 'د. كريم فؤاد' }, visitId: `v-${id}`, chargedAt: '2026-11-15T08:00:00Z',
    originalPrice: '0.00', discount: '0.00', adjustments: '0.00', billed: '0.00', collected: '0.00', outstanding: '0.00', isOrtho: false, treatmentCaseId: null, ...over,
  };
}

const balance: PatientBalance = {
  patient: { id: 'p1', patientCode: 'P-1', fullName: 'مريض', phone: null },
  billed: '0.00', collected: '0.00', outstanding: '0.00', creditBalance: '0.00', creditEntries: [],
  charges: [
    charge('crown', { procedureName: 'تركيبات ثابتة', visitId: 'v-old', chargedAt: '2026-10-02T09:00:00Z', outstanding: '3500.00', treatmentCaseId: 'tc-crown' }),
    charge('paid', { visitId: 'v-old2', chargedAt: '2026-09-01T09:00:00Z', outstanding: '0.00' }),
    charge('ortho', { procedureName: 'تقويم', visitId: 'v-ortho', chargedAt: '2026-09-15T09:00:00Z', outstanding: '17000.00', isOrtho: true, treatmentCaseId: 'tc-ortho' }),
    charge('consult', { kind: 'Consultation', procedureName: 'Consultation', visitId: 'v-today', outstanding: '150.00' }),
    charge('filling', { visitId: 'v-today', outstanding: '800.00' }),
  ],
  installmentPlans: [{
    treatmentCaseId: 'tc-crown', procedureName: 'تركيبات ثابتة', treatingDoctor: null, months: 4, total: '5500.00', collected: '2000.00', outstanding: '3500.00',
    monthlyAmount: '1375.00', installments: [
      { number: 1, dueDate: '2026-11-02', amount: '1375.00', paid: '1375.00', remaining: '0.00', status: 'Paid' },
      { number: 2, dueDate: '2026-12-02', amount: '1375.00', paid: '625.00', remaining: '750.00', status: 'PartiallyPaid' },
    ],
  }],
};

const ortho = {
  treatmentCaseId: 'tc-ortho', chargeId: 'ortho', chargeEstablished: true, unappliedCollections: '3000.00',
  terms: { revisionNumber: 1, grossTotalPrice: '20000.00', depositAmount: '4000.00', numberOfMonths: 8, enteredAt: '' },
  installments: [
    { id: 'i1', number: 1, origin: 'Generated', dueDate: '2026-10-15', amount: '2000.00', amountAlreadyPaid: '2000.00', remaining: '0.00', status: 'Paid', isActive: true },
    { id: 'i3', number: 3, origin: 'Generated', dueDate: '2026-12-15', amount: '2000.00', amountAlreadyPaid: '0.00', remaining: '2000.00', status: 'Upcoming', isActive: true },
    { id: 'i2', number: 2, origin: 'Generated', dueDate: '2026-11-15', amount: '2000.00', amountAlreadyPaid: '500.00', remaining: '1500.00', status: 'Due', isActive: true },
    { id: 'old', number: 9, origin: 'Generated', dueDate: '2027-06-15', amount: '2000.00', amountAlreadyPaid: '0.00', remaining: '2000.00', status: 'Upcoming', isActive: false },
  ],
} as unknown as OrthoCaseView;

test('payment state is derived from the ledger figures: none / unpaid / partly / fully paid', () => {
  assert.equal(paymentState({ cost: null, consultation: null, remaining: null }), null, 'no finalized Visit');
  assert.equal(paymentState({ cost: null, consultation: null, remaining: '0.00' }), null, 'nothing billed on the row (payment-only, follow-up)');
  assert.deepEqual(paymentState({ cost: '800.00', consultation: '150.00', remaining: '950.00' }), { label: 'غير مدفوع', tone: 'danger' });
  assert.deepEqual(paymentState({ cost: '800.00', consultation: '150.00', remaining: '150.00' }), { label: 'مدفوع جزئياً', tone: 'warning' });
  assert.deepEqual(paymentState({ cost: '2200.00', consultation: null, remaining: '300.00' }), { label: 'مدفوع جزئياً', tone: 'warning' }, 'a refund reopens part');
  assert.deepEqual(paymentState({ cost: '800.00', consultation: null, remaining: '0.00' }), { label: 'مدفوع بالكامل', tone: 'success' });
});

test('payable lines: the row’s Visit first, then older balances; Orthodontics as deposit + open installments; plans offer their month', () => {
  const lines = paymentLines(balance, [ortho], 'v-today');
  assert.deepEqual(lines.map((l) => l.key), ['consult', 'filling', 'ortho:deposit', 'ortho:i2', 'ortho:i3', 'crown']);
  const [consult, filling, deposit, i2, i3, crown] = lines;
  assert.equal(consult!.title, 'كشف');
  assert.ok(filling!.fromThisVisit && !crown!.fromThisVisit);
  assert.equal(deposit!.max, '1000.00', 'deposit 4,000 − 3,000 already collected and not applied');
  assert.deepEqual([i2!.max, i2!.installmentStatus, i2!.installmentId], ['1500.00', 'Due', 'i2']);
  assert.equal(i3!.max, '2000.00');
  assert.equal(crown!.suggested, '750.00', 'the prosthetic plan’s next month');
  assert.ok(!lines.some((l) => l.key === 'paid' || l.key.endsWith(':old') || l.key.endsWith(':i1')), 'settled charges and inactive / paid installments are not offered');

  // Only the row's own Visit starts filled; Orthodontic installments are always chosen by hand (FR-ORT-006).
  assert.deepEqual(initialAmounts(lines), { consult: '150.00', filling: '800.00' });
  assert.deepEqual(initialAmounts(paymentLines(balance, [ortho], 'v-ortho')), {});
});

test('amounts are checked per line (decimal text, above zero, not above what is owed) and summed exactly', () => {
  const lines = paymentLines(balance, [ortho], 'v-today');
  const result = checkAmounts(lines, { consult: '100.5', filling: '800', 'ortho:i2': '1600', crown: 'abc', 'ortho:i3': '' });
  assert.equal(result.problems['ortho:i2'], 'المبلغ أكبر من المتبقي (1500.00).');
  assert.match(result.problems.crown!, /مبلغاً صحيحاً/);
  assert.equal(result.total, '900.50');
  assert.equal(checkAmounts(lines, { filling: '800.01' }).problems.filling, 'المبلغ أكبر من المتبقي (800.00).');
  assert.deepEqual(checkAmounts(lines, { filling: '0' }).problems, { filling: 'أدخل مبلغاً صحيحاً (بحد أقصى رقمين عشريين).' });
});

test('the requests: one payment with one allocation per charge (nothing left as credit), then the chosen installments of the existing case', () => {
  const lines = paymentLines(balance, [ortho], 'v-today');
  const requests = paymentRequests('p1', 'InstaPay', lines, { filling: '800', 'ortho:deposit': '1000', 'ortho:i2': '1500', 'ortho:i3': '500', crown: '' });
  assert.deepEqual(requests.payment, {
    patientId: 'p1', amount: '3800.00', method: 'InstaPay',
    allocations: [{ chargeId: 'filling', amount: '800.00' }, { chargeId: 'ortho', amount: '3000.00' }],
  });
  assert.deepEqual(requests.applications, [{
    caseId: 'tc-ortho', chargeId: 'ortho', items: [{ installmentId: 'i2', amount: '1500.00' }, { installmentId: 'i3', amount: '500.00' }],
  }]);
});

test('the sheet: «تسجيل دفعة» under الباقي for a patient who owes, the payment state beside it, and a reload after a payment', () => {
  const view = read('components/operations/DailySheetView.tsx');
  assert.ok(view.includes('{onPay && owes && ('), 'only while the patient owes money');
  assert.ok(view.includes("can('Finance.Payments.Record') && can('Finance.PatientBalance.Read') ?"), 'only for the roles that record payments');
  assert.ok(view.includes('<Icon name="wallet" size={14} /> تسجيل دفعة'));
  assert.ok(view.includes('{pay && <span className={`pay-state tone-${pay.tone}`}>{pay.label}</span>}'), 'derived, never typed in');
  const paidHandler = view.slice(view.indexOf('onPaid={(done) => {'), view.indexOf('onPaid={(done) => {') + 160);
  assert.ok(paidHandler.includes('changed.current?.();'), 'the sheet and its totals re-read at once');
  for (const header of ['الاسم', 'الرقم', 'التكلفة', 'الإجراء', 'CASH', 'INSTA / V.C', 'الكشف', 'DR', 'الباقي', 'السيلز', 'الحالة']) {
    assert.ok(view.includes(`>${header}</th>`), `column ${header} kept`);
  }
});

test('the dialog: the existing APIs only, one Idempotency-Key per dialog, one request per click, no status or history editing', () => {
  const dialog = read('components/finance/SheetPaymentDialog.tsx');
  assert.ok(dialog.includes("const [key] = useState(newIdempotencyKey);"), 'one key for the dialog: a retry replays, never pays twice');
  assert.ok(dialog.includes("api.postKeyed<PaymentConfirmation>('/api/sales/payments', requests.payment, key)"));
  assert.ok(dialog.includes('`/api/sales/orthodontic-cases/${application.caseId}/installment-payments`'));
  assert.ok(dialog.includes('if (sending.current || !lines) {') && dialog.includes('sending.current = true;'));
  assert.ok(dialog.includes("confirmation ??= await api.postKeyed"), 'after a recorded payment only the installment application is retried');
  assert.ok(dialog.includes('حفظ الدفعة') && dialog.includes('إلغاء'));
  for (const gone of ['api.put', 'api.patch', 'api.delete', '/reversal', '/refund', "'Paid'"]) {
    assert.ok(!dialog.includes(gone), gone);
  }
  const urls = [...dialog.matchAll(/[`'](\/api\/sales\/[a-z-]+)/g)].map((m) => m[1]);
  assert.deepEqual([...new Set(urls)].sort(), ['/api/sales/orthodontic-cases', '/api/sales/patients', '/api/sales/payments']);
});
