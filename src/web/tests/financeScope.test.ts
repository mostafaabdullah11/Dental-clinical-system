// Owner decision 2026-11-21 — the Manager's «المالية» by Doctor or by Sales employee: which tab honours which filter, the query each
// tab sends, the address-bar form, and the exact (decimal-string) sums of the summary cards.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { doctorTotals, notApplicable, payrollSplit, readScope, scopeParams, scopeQuery, scopeReady, tabFilters, type FinanceScope } from '../src/lib/financeScope.ts';

const doctor = '0196f1d2-0000-7000-8000-00000000000d';
const sales = '0196f1d2-0000-7000-8000-00000000000s';
const all: FinanceScope = { view: 'all', doctorId: '', salesEmployeeId: '' };

test('«كل الحسابات» is the default and sends no filter to any tab', () => {
  assert.deepEqual(readScope(new URLSearchParams('')), all);
  assert.deepEqual(readScope(new URLSearchParams('view=bogus&doctorId=x')), { view: 'all', doctorId: 'x', salesEmployeeId: '' });
  for (const tab of Object.keys(tabFilters) as (keyof typeof tabFilters)[]) {
    assert.equal(scopeQuery(all, tab), '');
    assert.equal(notApplicable(all, tab), null);
  }
  assert.deepEqual(scopeParams(all), {});
});

test('«حسب الدكتور» filters the Doctor\'s work by id and explains the tabs it cannot filter', () => {
  const scope: FinanceScope = { view: 'doctor', doctorId: doctor, salesEmployeeId: sales };
  assert.equal(scopeReady({ ...scope, doctorId: '' }), false); // nothing is loaded before a Doctor is chosen
  assert.equal(scopeReady(scope), true);
  assert.equal(scopeQuery(scope, 'charges'), `doctorId=${doctor}`);
  assert.equal(scopeQuery(scope, 'payments'), `doctorId=${doctor}`);
  assert.equal(scopeQuery(scope, 'pending'), `doctorId=${doctor}`);
  assert.equal(scopeQuery(scope, 'plans'), `doctorId=${doctor}`);
  assert.equal(scopeQuery(scope, 'credit'), ''); // a Patient Credit balance has no Doctor
  assert.match(notApplicable(scope, 'credit') ?? '', /لا يُفلتر حسب الطبيب/);
  assert.equal(notApplicable(scope, 'charges'), null);
  assert.deepEqual(scopeParams(scope), { view: 'doctor', doctorId: doctor }); // the other view's person is not carried along
});

test('«حسب السيلز» filters the employee\'s Lead patients and never the Doctors\' pending entitlements', () => {
  const scope: FinanceScope = { view: 'sales', doctorId: doctor, salesEmployeeId: sales };
  assert.equal(scopeReady({ ...scope, salesEmployeeId: '' }), false);
  assert.equal(scopeQuery(scope, 'charges'), `salesEmployeeId=${sales}`);
  assert.equal(scopeQuery(scope, 'payments'), `salesEmployeeId=${sales}`);
  assert.equal(scopeQuery(scope, 'credit'), `salesEmployeeId=${sales}`);
  assert.equal(scopeQuery(scope, 'plans'), `salesEmployeeId=${sales}`);
  assert.equal(scopeQuery(scope, 'pending'), '');
  assert.equal(scopeQuery(scope, 'settings'), '');
  assert.match(notApplicable(scope, 'pending') ?? '', /لا تُفلتر حسب السيلز/);
  assert.deepEqual(readScope(new URLSearchParams(`view=sales&salesEmployeeId=${sales}`)), { view: 'sales', doctorId: '', salesEmployeeId: sales });
});

test('the Doctor summary adds up exactly the listed charges, without floating point', () => {
  const row = (billed: string, collected: string, outstanding: string, entitled: string, recognized: string, pending: string) => ({
    billed, collected, outstanding, doctorEntitled: entitled, doctorRecognized: recognized, pendingEntitlement: pending,
  });
  const totals = doctorTotals([row('0.10', '0.10', '0.00', '0.03', '0.03', '0.00'), row('0.20', '0.10', '0.10', '0.06', '0.00', '0.06')]);
  assert.deepEqual(totals, { count: 2, billed: '0.30', collected: '0.20', outstanding: '0.10', entitled: '0.09', recognized: '0.03', pending: '0.06' });
  assert.deepEqual(doctorTotals([]), { count: 0, billed: '0.00', collected: '0.00', outstanding: '0.00', entitled: '0.00', recognized: '0.00', pending: '0.00' });
});

test('payrolls of the chosen months split into paid and not yet paid, as recorded', () => {
  const payrolls = [
    { periodStart: '2026-09-01', status: 'Paid' as const, amount: '999.00' }, // outside the dates
    { periodStart: '2026-10-01', status: 'Paid' as const, amount: '1500.50' },
    { periodStart: '2026-11-01', status: 'Finalized' as const, amount: '700.25' },
    { periodStart: '2026-11-01', status: 'Draft' as const, amount: '100.00' },
  ];
  assert.deepEqual(payrollSplit(payrolls, (p) => p.amount, '2026-10-15', '2026-11-21'),
    { paidCount: 1, paid: '1500.50', unpaidCount: 2, unpaid: '800.25' });
});
