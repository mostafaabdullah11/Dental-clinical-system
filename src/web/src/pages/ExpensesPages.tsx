import { useState, type FormEvent } from 'react';
import { api } from '../api/client';
import { paymentMethodLabels, roleLabelsAr, type Expense, type ExpenseCategory } from '../api/task4';
import { useAuth } from '../auth/AuthContext';
import { Dialog } from '../components/Dialog';
import { ExpenseCoreFields, ExpenseFields, useExpenseEntry, type CreatedExpense } from '../components/expenses/ExpenseEntry';
import { ErrorBanner, Field, StatusBadge } from '../components/Form';
import { EmptyState, LoadError, Loading, PageHeader } from '../components/ui';
import { DatePicker } from '../components/ui/DatePicker';
import { Icon } from '../components/ui/Icon';
import { formatDisplayDate } from '../lib/calendar';
import { formatMoney, isDecimalText, sumMoney, toTwoDecimals } from '../lib/decimal';
import { categoryOptions } from '../lib/expenses';
import { clinicToday } from '../lib/time';
import { useLoad } from '../lib/useLoad';
import { useLiveReload } from '../live/LiveReload';

interface ExpenseForm {
  expenseDate: string;
  categoryId: string;
  description: string;
  amount: string;
  paymentMethodCode: string;
  paidToVendor: string;
  notes: string;
}

const toBody = (f: ExpenseForm) => ({
  expenseDate: f.expenseDate,
  categoryId: f.categoryId || null,
  description: f.description.trim(),
  amount: isDecimalText(f.amount) ? toTwoDecimals(f.amount) : f.amount,
  paymentMethodCode: f.paymentMethodCode || null,
  paidToVendor: f.paidToVendor.trim() || null,
  notes: f.notes.trim() || null,
});

/**
 * FR-EXP-001 / -004 / -005 (Manager): list, create, direct audited edit; categories. No finalization, no attachment, no delete. Owner
 * decision 2026-11-21 (Manager review): the period, category and search in one bar; the period's total and count; «إضافة مصروف» and
 * «تعديل» open the same dialog (the edit keeps the creator and is audited by the server). Operating expenses only — the internal Lab /
 * Implant costs of cases are on «مصاريف المعمل» / «مصاريف الزراعة» and never posted here.
 */
export function ExpensesPage() {
  const { me } = useAuth();
  const today = clinicToday(me?.clinicTimezone);
  const [from, setFrom] = useState(today.slice(0, 8) + '01');
  const [to, setTo] = useState(today);
  const [categoryFilter, setCategoryFilter] = useState('');
  const [q, setQ] = useState('');
  const expenses = useLoad<Expense[]>(`/api/manager/expenses?from=${from}&to=${to}${categoryFilter ? `&categoryId=${categoryFilter}` : ''}`);
  const categories = useLoad<ExpenseCategory[]>('/api/manager/expense-categories');
  useLiveReload(() => void expenses.reload()); // an expense recorded by Reception from the Daily Sheet shows here at once
  const [editing, setEditing] = useState<Expense | 'new' | null>(null);
  const [saved, setSaved] = useState<string | null>(null);
  const empty: ExpenseForm = { expenseDate: today, categoryId: '', description: '', amount: '', paymentMethodCode: 'Cash', paidToVendor: '', notes: '' };
  const term = q.trim();
  const rows = expenses.data?.filter((e) => !term || e.description.includes(term) || (e.paidToVendor ?? '').includes(term) || e.category.includes(term)) ?? [];
  const byReception = rows.filter((e) => e.createdByRole === 'SALES_RECEPTION');

  return (
    <section>
      <PageHeader title="المصروفات" lead="مصروفات التشغيل اليومية — الخامات والمستلزمات الطبية مصروفات وليست مخزوناً."
        actions={(
          <button type="button" onClick={() => { setSaved(null); setEditing('new'); }}>
            <Icon name="plus" size={16} /> إضافة مصروف
          </button>
        )} />
      {saved && (
        <div className="ok" role="status">
          {saved}{' '}
          <button type="button" className="link" onClick={() => setSaved(null)}>إخفاء</button>
        </div>
      )}
      <div className="card finance-card">
        <div className="filter-bar">
          <label className="field">
            <span>من</span>
            <DatePicker value={from} onChange={(d) => d && setFrom(d)} max={to} clearable={false} ariaLabel="من تاريخ" />
          </label>
          <label className="field">
            <span>إلى</span>
            <DatePicker value={to} onChange={(d) => d && setTo(d)} min={from} clearable={false} ariaLabel="إلى تاريخ" />
          </label>
          <label className="field">
            <span>الفئة</span>
            <select value={categoryFilter} onChange={(e) => setCategoryFilter(e.target.value)}>
              <option value="">كل الفئات</option>
              {categories.data?.map((c) => (
                <option key={c.id} value={c.id}>
                  {c.isActive ? c.name : `${c.name} (فئة سابقة)`}
                </option>
              ))}
            </select>
          </label>
          <label className="field filter-search">
            <span>بحث</span>
            <span className="sheet-search">
              <Icon name="search" size={18} />
              <input type="search" value={q} onChange={(e) => setQ(e.target.value)} placeholder="البيان أو المورد" />
            </span>
          </label>
        </div>
        {expenses.error ? <LoadError error={expenses.error} /> : !expenses.data ? <Loading /> : (
          <>
            <div className="sheet-figures" role="list">
              <span role="listitem" className="figure">
                <small>إجمالي المصروفات</small>
                <strong>{formatMoney(sumMoney(rows.map((e) => e.amount)))} ج.م</strong>
              </span>
              <span role="listitem" className="figure">
                <small>عدد المصروفات</small>
                <strong>{rows.length}</strong>
              </span>
              <span role="listitem" className="figure">
                <small>سجلها الاستقبال</small>
                <strong>{byReception.length} — {formatMoney(sumMoney(byReception.map((e) => e.amount)))} ج.م</strong>
              </span>
            </div>
            {rows.length === 0 ? (
              <EmptyState title="لا توجد مصروفات في هذه الفترة" hint="غيّر الفترة أو الفئة، أو أضف مصروفاً." icon="receipt" />
            ) : (
              <div className="table-scroll">
                <table className="finance-table">
                  <thead>
                    <tr>
                      <th>التاريخ</th>
                      <th>الفئة</th>
                      <th>البيان</th>
                      <th className="num">المبلغ</th>
                      <th>الوسيلة</th>
                      <th>المورد / المستفيد</th>
                      <th>سجّله</th>
                      <th className="actions-head">إجراءات</th>
                    </tr>
                  </thead>
                  <tbody>
                    {rows.map((e) => (
                      <tr key={e.id}>
                        <td data-label="التاريخ" className="nowrap ltr">{formatDisplayDate(e.expenseDate)}</td>
                        <td data-label="الفئة">{e.category}</td>
                        <td data-label="البيان">
                          {e.description}
                          {e.notes && <small className="row-note">{e.notes}</small>}
                        </td>
                        <td data-label="المبلغ" className="num">{formatMoney(e.amount)}</td>
                        <td data-label="الوسيلة">{e.paymentMethodCode ? paymentMethodLabels[e.paymentMethodCode] ?? e.paymentMethodCode : '—'}</td>
                        <td data-label="المورد">{e.paidToVendor ?? '—'}</td>
                        <td data-label="سجّله">
                          {roleLabelsAr[e.createdByRole] ?? e.createdByRole}
                          {e.updatedAt && <small className="row-note">عُدّل</small>}
                        </td>
                        <td className="actions">
                          <button type="button" className="link" onClick={() => { setSaved(null); setEditing(e); }}>
                            تعديل
                          </button>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                  <tfoot>
                    <tr>
                      <th colSpan={3}>الإجمالي ({rows.length})</th>
                      <th className="num">{formatMoney(sumMoney(rows.map((e) => e.amount)))}</th>
                      <th colSpan={4} />
                    </tr>
                  </tfoot>
                </table>
              </div>
            )}
          </>
        )}
      </div>
      <details className="card categories-card">
        <summary>
          <h2>فئات المصروفات</h2>
          <span className="muted">{categories.data ? `${categories.data.filter((c) => c.isActive).length} فئة نشطة` : ''}</span>
        </summary>
        <CategoriesCard categories={categories.data ?? []} onChanged={() => void categories.reload()} />
      </details>
      {editing && (
        <ExpenseEditor
          title={editing === 'new' ? 'إضافة مصروف' : 'تعديل مصروف'}
          initial={editing === 'new' ? empty : {
            ...editing, paymentMethodCode: editing.paymentMethodCode ?? '', paidToVendor: editing.paidToVendor ?? '', notes: editing.notes ?? '',
          }}
          categories={categoryOptions(categories.data ?? [], editing === 'new' ? undefined : editing.categoryId)}
          onSave={async (form) => {
            if (editing === 'new') {
              await api.post('/api/manager/expenses', toBody(form));
              setSaved(`تم تسجيل المصروف: ${formatMoney(toBody(form).amount)} ج.م بتاريخ ${formatDisplayDate(form.expenseDate)}.`);
            } else {
              await api.put(`/api/manager/expenses/${editing.id}`, toBody(form), editing.version);
              setSaved('تم حفظ التعديل (مسجل في سجل التدقيق).');
            }
            setEditing(null);
            await expenses.reload();
          }}
          onCancel={() => setEditing(null)}
        />
      )}
    </section>
  );
}

function ExpenseEditor({ title, initial, categories, onSave, onCancel }: {
  title: string;
  initial: ExpenseForm;
  categories: ExpenseCategory[];
  onSave: (form: ExpenseForm) => Promise<void>;
  onCancel: () => void;
}) {
  const [form, setForm] = useState(initial);
  const [error, setError] = useState<unknown>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const set = (k: keyof ExpenseForm) => (e: { target: { value: string } }) => { setProblem(null); setForm({ ...form, [k]: e.target.value }); };

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    const found = !form.expenseDate ? 'اختر التاريخ.' : !form.categoryId ? 'اختر الفئة.' : !form.description.trim() ? 'اكتب اسم / بيان المصروف.'
      : !isDecimalText(form.amount) || Number(form.amount) <= 0 ? 'المبلغ رقم أكبر من صفر، بحد أقصى رقمين عشريين.' : null;
    setProblem(found);
    if (found || busy) {
      return;
    }
    setBusy(true);
    try {
      await onSave(form);
    } catch (e) {
      setError(e);
    } finally {
      setBusy(false);
    }
  }

  // The four shared fields are the Sales / Reception form's (Owner decision 2026-11-21); the date, method and vendor are the Manager's own.
  const core = { categoryId: form.categoryId, amount: form.amount, specification: form.description, notes: form.notes };
  const changeCore = (k: 'categoryId' | 'amount' | 'specification' | 'notes', value: string) => {
    setProblem(null);
    setForm({ ...form, [k === 'specification' ? 'description' : k]: value });
  };

  return (
    <Dialog labelledBy="manager-expense-title" onClose={onCancel} className="expense-dialog register-form" onSubmit={(e) => void submit(e)}>
      <h2 id="manager-expense-title">{title}</h2>
      <ErrorBanner error={error} />
      <ExpenseCoreFields categories={categories} values={core} onChange={changeCore} error={error} specificationField="description" />
      <h3 className="form-subhead">بيانات إضافية (المدير)</h3>
      <div className="form-grid">
        <Field label="التاريخ *" field="expenseDate" error={error}>
          <DatePicker value={form.expenseDate} onChange={(d) => { setProblem(null); setForm({ ...form, expenseDate: d }); }} clearable={false} ariaLabel="التاريخ" />
        </Field>
        <Field label="وسيلة الدفع" field="paymentMethodCode" error={error}>
          <select value={form.paymentMethodCode} onChange={set('paymentMethodCode')}>
            <option value="">—</option>
            {Object.entries(paymentMethodLabels).map(([code, label]) => (
              <option key={code} value={code}>
                {label}
              </option>
            ))}
          </select>
        </Field>
        <Field label="المورد / المستفيد" field="paidToVendor" error={error}>
          <input value={form.paidToVendor} maxLength={200} onChange={set('paidToVendor')} />
        </Field>
      </div>
      {problem && (
        <div className="error" role="alert">
          {problem}
        </div>
      )}
      <div className="actions">
        <button type="submit" disabled={busy}>
          {busy ? 'جارٍ الحفظ…' : 'حفظ'}
        </button>
        <button type="button" className="secondary" onClick={onCancel} disabled={busy}>
          إلغاء
        </button>
      </div>
    </Dialog>
  );
}

function CategoriesCard({ categories, onChanged }: { categories: ExpenseCategory[]; onChanged: () => void }) {
  const [error, setError] = useState<unknown>(null);
  async function update(c: ExpenseCategory, patch: Partial<ExpenseCategory>) {
    setError(null);
    try {
      const next = { ...c, ...patch };
      await api.put(`/api/manager/expense-categories/${c.id}`, { name: next.name, isActive: next.isActive, salesCanRecord: next.salesCanRecord }, c.version);
      onChanged();
    } catch (e) {
      setError(e);
    }
  }
  return (
    <>
      <ErrorBanner error={error} />
      <div className="table-scroll">
        <table className="finance-table">
          <thead>
            <tr>
              <th>الفئة</th>
              <th>الحالة</th>
              <th>يسجلها الاستقبال</th>
              <th className="actions-head">إجراءات</th>
            </tr>
          </thead>
          <tbody>
            {categories.map((c) => (
              <tr key={c.id}>
                <td data-label="الفئة">{c.name}</td>
                <td data-label="الحالة">
                  <StatusBadge active={c.isActive} />
                </td>
                <td data-label="يسجلها الاستقبال">{c.salesCanRecord ? 'نعم' : 'لا'}</td>
                <td className="actions">
                  <button type="button" className="link" onClick={() => void update(c, { isActive: !c.isActive })}>
                    {c.isActive ? 'إيقاف' : 'تفعيل'}
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </>
  );
}

/**
 * «تسجيل مصروف تشغيلي» (Owner decision 2026-11-01; FR-EXP-002 / -003): Sales / Reception records an operating cost — a broad category
 * from the server's list, the exact item / service, a positive amount and optional notes. Create only. The fields and the one-key save are
 * the same component as the Daily Sheet's «+ تسجيل مصروف» (Owner decision 2026-11-21).
 */
export function SalesExpensePage() {
  const entry = useExpenseEntry();
  const [created, setCreated] = useState<CreatedExpense | null>(null);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setCreated(null);
    const saved = await entry.save();
    if (saved) {
      setCreated(saved);
      entry.reset();
    }
  }

  return (
    <>
      <PageHeader title="تسجيل مصروف تشغيلي" lead="اختر الفئة العامة، واكتب الصنف أو الخدمة بالتحديد في «اسم / بيان المصروف». ما لا يناسب أي فئة يُسجَّل تحت «أخرى»." />
      <ErrorBanner error={entry.categories.error} />
      <form className="expense-form register-form" noValidate onSubmit={(e) => void submit(e)}>
        <section className="form-section">
          <ErrorBanner error={entry.error} />
          {created && (
            <div className="ok" role="status">
              تم تسجيل المصروف: {formatMoney(created.amount)} ج.م — {created.category} — {formatDisplayDate(created.expenseDate)}
            </div>
          )}
          <ExpenseFields entry={entry} />
        </section>
        <div className="form-actions">
          <button type="submit" disabled={entry.busy}>
            {entry.busy ? 'جارٍ التسجيل…' : 'تسجيل المصروف'}
          </button>
        </div>
      </form>
    </>
  );
}
