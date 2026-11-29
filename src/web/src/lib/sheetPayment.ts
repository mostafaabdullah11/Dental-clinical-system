// «تسجيل دفعة» from the Daily Sheet (Owner decision 2026-11-15): which of the patient's open balances a payment can go to, and the
// requests that record it through the existing finance API (explicit allocations, one Idempotency-Key) and — for Orthodontics — the
// existing installment application (the user chooses the installment; never an automatic oldest-first, FR-ORT-006 / Q-ORT-2).
// Pure functions over the API's own figures; money stays decimal text (never floating point).
import type { InstallmentStatus, OrthoCaseView, PatientBalance } from '../api/task4';
import { isDecimalText, subtractMoney, sumMoney, toTwoDecimals } from './decimal.ts';

export type PaymentLineKind = 'charge' | 'deposit' | 'installment';

export interface PaymentLine {
  key: string;
  kind: PaymentLineKind;
  chargeId: string;
  /** The Orthodontic case (its treatment case id) of a deposit / installment line. */
  caseId: string | null;
  installmentId: string | null;
  title: string;
  detail: string;
  /** The most this line accepts: the charge's outstanding, the deposit still unpaid, or the installment's remaining. */
  max: string;
  /** A prosthetic plan's next month (a one-click amount), when the charge has a plan. */
  suggested: string | null;
  /** The charge belongs to the sheet row's own Visit. */
  fromThisVisit: boolean;
  /** For an installment: its status (Upcoming, Due, PartiallyPaid, Overdue). */
  installmentStatus: InstallmentStatus | null;
}

export const isPositiveMoney = (value: string) => {
  const d = toTwoDecimals(value);
  return !d.startsWith('-') && d !== '0.00';
};

const minMoney = (a: string, b: string) => (subtractMoney(a, b).startsWith('-') ? toTwoDecimals(a) : toTwoDecimals(b));

/** An amount within 0 < amount ≤ max. */
const fits = (amount: string, max: string) => isPositiveMoney(amount) && !subtractMoney(max, amount).startsWith('-');

/**
 * The patient's open balances as payment lines: the sheet row's own Visit first, then the older ones (oldest first). An Orthodontic
 * charge becomes its unpaid deposit and its open installments (each chosen explicitly); a prosthetic charge offers its plan's next month.
 */
export function paymentLines(balance: PatientBalance, orthoCases: readonly OrthoCaseView[], visitId: string | null,
  formatDate: (iso: string) => string = (iso) => iso.slice(0, 10)): PaymentLine[] {
  const open = balance.charges
    .filter((c) => isPositiveMoney(c.outstanding))
    .sort((a, b) => Number(b.visitId === visitId) - Number(a.visitId === visitId) || a.chargedAt.localeCompare(b.chargedAt) || a.id.localeCompare(b.id));
  const lines: PaymentLine[] = [];
  for (const c of open) {
    const fromThisVisit = visitId !== null && c.visitId === visitId;
    const doctor = c.treatingDoctor?.name ? `${c.treatingDoctor.name} · ` : '';
    const ortho = c.isOrtho ? orthoCases.find((o) => o.chargeId === c.id) : undefined;
    if (ortho) {
      const depositLeft = subtractMoney(ortho.terms.depositAmount, ortho.unappliedCollections);
      const caseLines: PaymentLine[] = [];
      if (isPositiveMoney(depositLeft)) {
        caseLines.push({
          key: `${c.id}:deposit`, kind: 'deposit', chargeId: c.id, caseId: ortho.treatmentCaseId, installmentId: null, title: 'تقويم — المقدم',
          detail: `${doctor}مقدم الحالة`, max: minMoney(depositLeft, c.outstanding), suggested: null, fromThisVisit, installmentStatus: null,
        });
      }
      for (const i of ortho.installments.filter((x) => x.isActive && isPositiveMoney(x.remaining)).sort((a, b) => a.number - b.number)) {
        caseLines.push({
          key: `${c.id}:${i.id}`, kind: 'installment', chargeId: c.id, caseId: ortho.treatmentCaseId, installmentId: i.id,
          title: `تقويم — القسط ${i.number}`, detail: `يستحق ${formatDate(i.dueDate)}`, max: toTwoDecimals(i.remaining), suggested: null, fromThisVisit,
          installmentStatus: i.status,
        });
      }
      if (caseLines.length > 0) {
        lines.push(...caseLines);
        continue;
      }
    }
    const plan = c.treatmentCaseId ? balance.installmentPlans.find((p) => p.treatmentCaseId === c.treatmentCaseId) : undefined;
    const next = plan?.installments.find((i) => isPositiveMoney(i.remaining));
    lines.push({
      key: c.id, kind: 'charge', chargeId: c.id, caseId: null, installmentId: null,
      title: c.kind === 'Consultation' ? 'كشف' : c.procedureName,
      detail: `${doctor}${formatDate(c.chargedAt)}`, max: toTwoDecimals(c.outstanding),
      suggested: next ? minMoney(next.remaining, c.outstanding) : null, fromThisVisit, installmentStatus: null,
    });
  }
  return lines;
}

/** The row's own Visit charges start filled with what is still owed on them; deposits and installments are always chosen by hand. */
export function initialAmounts(lines: readonly PaymentLine[]): Record<string, string> {
  return Object.fromEntries(lines.filter((l) => l.fromThisVisit && l.kind === 'charge').map((l) => [l.key, l.max]));
}

/** Per-line problems (Arabic) and the payment total of the valid amounts. */
export function checkAmounts(lines: readonly PaymentLine[], amounts: Record<string, string>): { problems: Record<string, string>; total: string } {
  const problems: Record<string, string> = {};
  const valid: string[] = [];
  for (const line of lines) {
    const text = (amounts[line.key] ?? '').trim();
    if (text === '') {
      continue;
    }
    if (!isDecimalText(text) || !isPositiveMoney(text)) {
      problems[line.key] = 'أدخل مبلغاً صحيحاً (بحد أقصى رقمين عشريين).';
    } else if (!fits(text, line.max)) {
      problems[line.key] = `المبلغ أكبر من المتبقي (${line.max}).`;
    } else {
      valid.push(toTwoDecimals(text));
    }
  }
  return { problems, total: sumMoney(valid) };
}

export interface PaymentRequests {
  payment: { patientId: string; amount: string; method: string; allocations: { chargeId: string; amount: string }[] };
  /** One application per Orthodontic case: each installment and the amount the user chose for it. */
  applications: { caseId: string; chargeId: string; items: { installmentId: string; amount: string }[] }[];
}

/**
 * The existing requests: POST /api/sales/payments with one allocation per charge (an Orthodontic charge receives its deposit and
 * installment amounts together, nothing is left as Patient Credit), then POST …/installment-payments for the chosen installments.
 */
export function paymentRequests(patientId: string, method: string, lines: readonly PaymentLine[], amounts: Record<string, string>): PaymentRequests {
  const chosen = lines.filter((l) => (amounts[l.key] ?? '').trim() !== '').map((l) => ({ line: l, amount: toTwoDecimals(amounts[l.key]!) }));
  const byCharge = new Map<string, string[]>();
  for (const { line, amount } of chosen) {
    byCharge.set(line.chargeId, [...(byCharge.get(line.chargeId) ?? []), amount]);
  }
  const allocations = [...byCharge.entries()].map(([chargeId, parts]) => ({ chargeId, amount: sumMoney(parts) }));
  const byCase = new Map<string, { caseId: string; chargeId: string; items: { installmentId: string; amount: string }[] }>();
  for (const { line, amount } of chosen.filter((c) => c.line.kind === 'installment')) {
    const entry = byCase.get(line.caseId!) ?? { caseId: line.caseId!, chargeId: line.chargeId, items: [] };
    entry.items.push({ installmentId: line.installmentId!, amount });
    byCase.set(line.caseId!, entry);
  }
  return {
    payment: { patientId, amount: sumMoney(allocations.map((a) => a.amount)), method, allocations },
    applications: [...byCase.values()],
  };
}
