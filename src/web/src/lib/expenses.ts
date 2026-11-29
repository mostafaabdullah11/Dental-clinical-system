// Operational expenses (Owner decision 2026-11-01): broad categories from the server (never a list in the interface), the purchased
// item / service in «اسم / بيان المصروف», a positive EGP amount and optional notes. Pure checks so each message sits on its field;
// the server repeats every rule.

export interface SalesExpenseForm {
  categoryId: string;
  specification: string;
  amount: string;
  notes: string;
}

const money = /^\d{1,10}(\.\d{1,2})?$/;

/** Category, description and an amount > 0 with at most two decimals are required; notes are optional. */
export function expenseProblems(form: SalesExpenseForm): Partial<Record<keyof SalesExpenseForm, string>> {
  const problems: Partial<Record<keyof SalesExpenseForm, string>> = {};
  if (!form.categoryId) {
    problems.categoryId = 'اختر فئة المصروف.';
  }
  if (!form.specification.trim()) {
    problems.specification = 'اكتب اسم أو بيان المصروف.';
  } else if (form.specification.trim().length > 1000) {
    problems.specification = 'البيان أطول من 1000 حرف.';
  }
  const amount = form.amount.trim();
  if (!amount) {
    problems.amount = 'اكتب المبلغ.';
  } else if (!money.test(amount) || Number(amount) <= 0) {
    problems.amount = 'المبلغ رقم أكبر من صفر، بحد أقصى رقمين عشريين.';
  }
  if (form.notes.trim().length > 2000) {
    problems.notes = 'الملاحظات أطول من 2000 حرف.';
  }
  return problems;
}

/** POST /api/sales/expenses. */
export function expenseBody(form: SalesExpenseForm) {
  const [whole = '0', fraction = ''] = form.amount.trim().split('.');
  return {
    categoryId: form.categoryId || null,
    amount: `${whole}.${(fraction + '00').slice(0, 2)}`,
    specification: form.specification.trim(),
    notes: form.notes.trim() || null,
  };
}

/** The Manager's category options: active ones, plus the category an existing expense already has (an older, retired class). */
export function categoryOptions<T extends { id: string; isActive: boolean }>(categories: readonly T[], currentId?: string): T[] {
  return categories.filter((c) => c.isActive || c.id === currentId);
}
