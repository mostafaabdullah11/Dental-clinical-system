// Owner decision 2026-11-21 — the Manager's «المالية» by Doctor or by Sales employee. Pure helpers (no React, no network) so which tab
// honours which filter, the query each tab sends and the summary sums are unit-tested. Every figure comes from the server's ledger rows
// (decimal strings, summed exactly — never floating point); nothing here decides who earns what.
import { sumMoney } from './decimal.ts';

export type FinanceView = 'all' | 'doctor' | 'sales';
export type FinanceTab = 'charges' | 'payments' | 'credit' | 'pending' | 'plans' | 'settings';

export const financeViewLabels: Record<FinanceView, string> = { all: 'كل الحسابات', doctor: 'حسب الدكتور', sales: 'حسب السيلز' };

/** «عرض الحسابات حسب»: the view and the chosen person (by id). */
export interface FinanceScope {
  view: FinanceView;
  doctorId: string;
  salesEmployeeId: string;
}

/**
 * Which filters each tab honours. A Patient Credit balance belongs to the patient, never to a Doctor; a pending Doctor entitlement
 * belongs to the Doctor, never to a Sales employee; credit, pending and plans are current balances (no date range); settings are global.
 */
export const tabFilters: Record<FinanceTab, { doctor: boolean; sales: boolean; range: boolean }> = {
  charges: { doctor: true, sales: true, range: true },
  payments: { doctor: true, sales: true, range: true },
  credit: { doctor: false, sales: true, range: false },
  pending: { doctor: true, sales: false, range: false },
  plans: { doctor: true, sales: true, range: false },
  settings: { doctor: false, sales: false, range: false },
};

/** Reads the view from the address bar (?view=doctor&doctorId=…) so a filtered page can be reopened or shared; unknown values fall back. */
export function readScope(params: URLSearchParams): FinanceScope {
  const view = params.get('view');
  return {
    view: view === 'doctor' || view === 'sales' ? view : 'all',
    doctorId: params.get('doctorId') ?? '',
    salesEmployeeId: params.get('salesEmployeeId') ?? '',
  };
}

/** The address-bar form of a scope: only the chosen person of the chosen view is kept. */
export function scopeParams(scope: FinanceScope): Record<string, string> {
  if (scope.view === 'doctor') {
    return scope.doctorId ? { view: 'doctor', doctorId: scope.doctorId } : { view: 'doctor' };
  }
  if (scope.view === 'sales') {
    return scope.salesEmployeeId ? { view: 'sales', salesEmployeeId: scope.salesEmployeeId } : { view: 'sales' };
  }
  return {};
}

/** False while «حسب الدكتور» / «حسب السيلز» is chosen without a person: nothing is loaded until then (never "everyone" by accident). */
export function scopeReady(scope: FinanceScope): boolean {
  return scope.view === 'all' || (scope.view === 'doctor' ? scope.doctorId !== '' : scope.salesEmployeeId !== '');
}

/** The filter a tab sends ('' when the view is «كل الحسابات» or the tab does not honour it). */
export function scopeQuery(scope: FinanceScope, tab: FinanceTab): string {
  if (scope.view === 'doctor' && scope.doctorId && tabFilters[tab].doctor) {
    return `doctorId=${encodeURIComponent(scope.doctorId)}`;
  }
  if (scope.view === 'sales' && scope.salesEmployeeId && tabFilters[tab].sales) {
    return `salesEmployeeId=${encodeURIComponent(scope.salesEmployeeId)}`;
  }
  return '';
}

/** Why a tab shows every row although a person is chosen (null when the filter applies). */
export function notApplicable(scope: FinanceScope, tab: FinanceTab): string | null {
  if (scope.view === 'doctor' && !tabFilters[tab].doctor) {
    return tab === 'credit'
      ? 'الرصيد الدائن ملك للمريض وليس مرتبطاً بطبيب، لذلك لا يُفلتر حسب الطبيب — المعروض هو كل الأرصدة.'
      : 'الإعدادات عامة للعيادة ولا تُفلتر حسب الطبيب.';
  }
  if (scope.view === 'sales' && !tabFilters[tab].sales) {
    return tab === 'pending'
      ? 'المستحقات المعلقة تخص الأطباء ولا ترتبط بموظف المبيعات، لذلك لا تُفلتر حسب السيلز — المعروض هو كل المعلق.'
      : 'الإعدادات عامة للعيادة ولا تُفلتر حسب موظف المبيعات.';
  }
  return null;
}

/** The Doctor's figures over the filtered charges (the same rows as the «المستحقات» table — so the cards and the table always agree). */
export function doctorTotals(charges: {
  billed: string;
  collected: string;
  outstanding: string;
  doctorEntitled: string;
  doctorRecognized: string;
  pendingEntitlement: string;
}[]) {
  return {
    count: charges.length,
    billed: sumMoney(charges.map((c) => c.billed)),
    collected: sumMoney(charges.map((c) => c.collected)),
    outstanding: sumMoney(charges.map((c) => c.outstanding)),
    entitled: sumMoney(charges.map((c) => c.doctorEntitled)),
    recognized: sumMoney(charges.map((c) => c.doctorRecognized)),
    pending: sumMoney(charges.map((c) => c.pendingEntitlement)),
  };
}

/** Payrolls whose month overlaps the chosen dates, split into paid and not yet paid (draft or finalized) — amounts as recorded. */
export function payrollSplit<T extends { periodStart: string; status: 'Draft' | 'Finalized' | 'Paid' }>(
  payrolls: T[],
  amount: (p: T) => string,
  from: string,
  to: string,
) {
  const inRange = payrolls.filter((p) => p.periodStart.slice(0, 7) >= from.slice(0, 7) && p.periodStart.slice(0, 7) <= to.slice(0, 7));
  const paid = inRange.filter((p) => p.status === 'Paid');
  const unpaid = inRange.filter((p) => p.status !== 'Paid');
  return {
    paidCount: paid.length,
    paid: sumMoney(paid.map(amount)),
    unpaidCount: unpaid.length,
    unpaid: sumMoney(unpaid.map(amount)),
  };
}
