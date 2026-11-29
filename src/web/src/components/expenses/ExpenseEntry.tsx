import { useRef, useState, type FormEvent } from 'react';
import { api, newIdempotencyKey } from '../../api/client';
import { useAuth } from '../../auth/AuthContext';
import { formatLongDate } from '../../lib/booking';
import { formatMoney } from '../../lib/decimal';
import { expenseBody, expenseProblems, type SalesExpenseForm } from '../../lib/expenses';
import { clinicToday } from '../../lib/time';
import { useLoad } from '../../lib/useLoad';
import { Dialog } from '../Dialog';
import { ErrorBanner, Field } from '../Form';

/** POST /api/sales/expenses → the record just created (API A3: the Sales response echoes only that record). */
export interface CreatedExpense {
  id: string;
  category: string;
  amount: string;
  expenseDate: string;
}

const blank: SalesExpenseForm = { categoryId: '', specification: '', amount: '', notes: '' };

/**
 * One operating-expense entry (Owner decisions 2026-11-01 and 2026-11-21): the server's existing categories, «اسم / بيان المصروف», an
 * amount > 0 and optional notes, every message next to its field. The save is the existing `POST /api/sales/expenses` with ONE
 * Idempotency-Key per entry, so a double click or a retry records the expense once. The date is always the clinic's own today (the
 * server sets it; nothing here can back-date an expense).
 */
export function useExpenseEntry() {
  const categories = useLoad<{ id: string; name: string }[]>('/api/sales/expenses/allowed-categories');
  const [form, setForm] = useState<SalesExpenseForm>(blank);
  const [touched, setTouched] = useState<Partial<Record<keyof SalesExpenseForm, boolean>>>({});
  const [submitted, setSubmitted] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const key = useRef(newIdempotencyKey());
  const sending = useRef(false);
  const problems = expenseProblems(form);
  const set = (k: keyof SalesExpenseForm) => (value: string) => setForm((f) => ({ ...f, [k]: value }));
  const blur = (k: keyof SalesExpenseForm) => () => setTouched((t) => ({ ...t, [k]: true }));
  const message = (k: keyof SalesExpenseForm) => ((touched[k] || submitted) && problems[k]) || null;

  /** Saves once; null when a check or the server refused it (the same key is reused for a retry of the same entry). */
  async function save(): Promise<CreatedExpense | null> {
    setSubmitted(true);
    setError(null);
    if (Object.keys(problems).length > 0 || sending.current) {
      return null;
    }
    sending.current = true;
    setBusy(true);
    try {
      return await api.postKeyed<CreatedExpense>('/api/sales/expenses', expenseBody(form), key.current);
    } catch (e) {
      setError(e);
      return null;
    } finally {
      sending.current = false;
      setBusy(false);
    }
  }

  /** Ready for the next expense (keeps the category; a new key, so it is a new record). */
  function reset() {
    setForm((f) => ({ ...blank, categoryId: f.categoryId }));
    setTouched({});
    setSubmitted(false);
    key.current = newIdempotencyKey();
  }

  return { categories, form, set, blur, message, error, busy, save, reset };
}

export type ExpenseEntry = ReturnType<typeof useExpenseEntry>;

/**
 * The four shared fields of an operating expense — «الفئة»، «المبلغ»، «اسم / بيان المصروف»، «ملاحظات» — in one layout for Sales /
 * Reception («تسجيل مصروف», the Daily Sheet's «+ تسجيل مصروف») and the Manager's add / edit dialog (Owner decision 2026-11-21, Sales /
 * Manager unification). Presentational only: each caller owns its form, checks and save (the server decides what each role may record);
 * <c>specificationField</c> is the server field the «اسم / بيان المصروف» errors come back on.
 */
export function ExpenseCoreFields({ categories, loading, values, onChange, onBlur, message, error, specificationField = 'specification' }: {
  categories: { id: string; name: string }[] | null;
  loading?: boolean;
  values: { categoryId: string; amount: string; specification: string; notes: string };
  onChange: (key: 'categoryId' | 'amount' | 'specification' | 'notes', value: string) => void;
  onBlur?: (key: 'categoryId' | 'amount' | 'specification' | 'notes') => void;
  message?: (key: 'categoryId' | 'amount' | 'specification' | 'notes') => string | null;
  error: unknown;
  specificationField?: string;
}) {
  const msg = (k: 'categoryId' | 'amount' | 'specification' | 'notes') => message?.(k) ?? null;
  const blur = (k: 'categoryId' | 'amount' | 'specification' | 'notes') => () => onBlur?.(k);
  return (
    <div className="form-grid">
      <label className={`field${msg('categoryId') ? ' invalid' : ''}`}>
        <span>
          الفئة <b className="required" aria-label="مطلوب">*</b>
        </span>
        <select value={values.categoryId} onChange={(e) => onChange('categoryId', e.target.value)} onBlur={blur('categoryId')}
          aria-invalid={Boolean(msg('categoryId'))} data-autofocus>
          <option value="">{loading ? 'جارٍ تحميل الفئات…' : 'اختر الفئة'}</option>
          {categories?.map((c) => (
            <option key={c.id} value={c.id}>
              {c.name}
            </option>
          ))}
        </select>
        {msg('categoryId') && <small className="field-error">{msg('categoryId')}</small>}
      </label>
      <Field label="المبلغ (ج.م) *" field="amount" error={error}>
        <input className={msg('amount') ? 'invalid-input' : ''} inputMode="decimal" value={values.amount} placeholder="مثال: 450"
          onChange={(e) => onChange('amount', e.target.value)} onBlur={blur('amount')} aria-invalid={Boolean(msg('amount'))} />
        {msg('amount') && <small className="field-error">{msg('amount')}</small>}
      </Field>
      <Field label="اسم / بيان المصروف *" field={specificationField} error={error} className="wide">
        <input className={msg('specification') ? 'invalid-input' : ''} value={values.specification} maxLength={1000}
          placeholder="مثال: فاتورة المياه، تعبئة غاز، أكياس تعقيم 200 قطعة" onChange={(e) => onChange('specification', e.target.value)}
          onBlur={blur('specification')} aria-invalid={Boolean(msg('specification'))} />
        {msg('specification') && <small className="field-error">{msg('specification')}</small>}
      </Field>
      <Field label="ملاحظات (اختياري)" field="notes" error={error} className="wide">
        <textarea rows={2} value={values.notes} maxLength={2000} onChange={(e) => onChange('notes', e.target.value)} onBlur={blur('notes')} />
        {msg('notes') && <small className="field-error">{msg('notes')}</small>}
      </Field>
    </div>
  );
}

/** The four fields of an operating expense, as on «تسجيل مصروف» (Sales / Reception's own entry). */
export function ExpenseFields({ entry }: { entry: ExpenseEntry }) {
  const { categories, form, set, blur, message, error } = entry;
  return (
    <ExpenseCoreFields categories={categories.data} loading={!categories.data} values={form} onChange={(k, v) => set(k)(v)}
      onBlur={(k) => blur(k)()} message={message} error={error} />
  );
}

/**
 * «+ تسجيل مصروف» from the Daily Sheet (Owner decision 2026-11-21). The expense is recorded for the clinic's actual today even when the sheet
 * shows another day (said in the dialog); the sheet then re-reads, so «مجموع المصروفات» and netcash follow at once. grosscash and the
 * electronic collections never change because of an expense.
 */
export function ExpenseDialog({ viewedDay, onClose, onSaved }: {
  viewedDay: string;
  onClose: () => void;
  onSaved: (expense: CreatedExpense) => void;
}) {
  const { me } = useAuth();
  const today = clinicToday(me?.clinicTimezone);
  const entry = useExpenseEntry();

  async function submit(event: FormEvent) {
    event.preventDefault();
    const created = await entry.save();
    if (created) {
      onSaved(created);
    }
  }

  return (
    <Dialog labelledBy="expense-dialog-title" onClose={onClose} className="expense-dialog register-form"
      onSubmit={(e) => void submit(e)}>
      <h2 id="expense-dialog-title">تسجيل مصروف</h2>
      <p className="hint">
        يُسجَّل المصروف بتاريخ اليوم — {formatLongDate(today)}.
        {viewedDay !== today && ' أنت تعرض يوماً آخر في الشيت؛ سيظهر المصروف في شيت اليوم.'}
      </p>
      <ErrorBanner error={entry.categories.error} />
      {entry.error !== null && <ErrorBanner error={entry.error} />}
      <ExpenseFields entry={entry} />
      <div className="actions">
        <button type="submit" disabled={entry.busy || !entry.categories.data}>
          {entry.busy ? 'جارٍ التسجيل…' : 'تسجيل المصروف'}
        </button>
        <button type="button" className="secondary" onClick={onClose} disabled={entry.busy}>
          إلغاء
        </button>
      </div>
    </Dialog>
  );
}

/** «مجموع المصروفات» opened: the expenses actually counted in the selected day's total (read-only). */
export function DayExpensesDialog({ day, expenses, total, onClose }: {
  day: string;
  expenses: { id: string; category: string; description: string; amount: string; recordedAt: string }[];
  total: string;
  onClose: () => void;
}) {
  const { me } = useAuth();
  const time = (iso: string) =>
    new Date(iso).toLocaleTimeString('ar-EG', { timeZone: me?.clinicTimezone ?? undefined, hour: '2-digit', minute: '2-digit' });
  return (
    <Dialog labelledBy="day-expenses-title" onClose={onClose} className="day-expenses-dialog">
      <h2 id="day-expenses-title">مصروفات {formatLongDate(day)}</h2>
      {expenses.length === 0 ? (
        <p className="hint">لا توجد مصروفات مسجلة في هذا اليوم.</p>
      ) : (
        <div className="table-scroll">
          <table className="compact-table">
            <thead>
              <tr>
                <th>الفئة</th>
                <th>البيان</th>
                <th className="num">المبلغ</th>
                <th>وقت التسجيل</th>
              </tr>
            </thead>
            <tbody>
              {expenses.map((e) => (
                <tr key={e.id}>
                  <td data-label="الفئة">{e.category}</td>
                  <td data-label="البيان">{e.description}</td>
                  <td data-label="المبلغ" className="num">{formatMoney(e.amount)}</td>
                  <td data-label="وقت التسجيل" className="nowrap">{time(e.recordedAt)}</td>
                </tr>
              ))}
            </tbody>
            <tfoot>
              <tr>
                <th colSpan={2}>مجموع المصروفات ({expenses.length})</th>
                <th className="num">{formatMoney(total)}</th>
                <th />
              </tr>
            </tfoot>
          </table>
        </div>
      )}
      <p className="hint">مصروفات تشغيلية فقط — مصاريف المعمل والزراعة الداخلية للحالات لا تُخصم من الدرج ولا تظهر هنا.</p>
      <div className="actions">
        <button type="button" className="secondary" onClick={onClose}>
          إغلاق
        </button>
      </div>
    </Dialog>
  );
}
