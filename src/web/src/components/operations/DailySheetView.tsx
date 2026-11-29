import { Fragment, useEffect, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import type { DailySheet, DailySheetRow } from '../../api/operations';
import { paymentMethodLabels } from '../../api/task4';
import { useAuth } from '../../auth/AuthContext';
import { formatDisplayDate, weekdayName } from '../../lib/calendar';
import { columnTotals, electronicParts, isZero, matchesSearch, paymentState, proceduresText, rowState } from '../../lib/dailySheet';
import { formatMoney } from '../../lib/decimal';
import { formatClinicTime } from '../../lib/time';
import { useDoctorPresence } from '../../live/DoctorPresence';
import { DayExpensesDialog, ExpenseDialog, type CreatedExpense } from '../expenses/ExpenseEntry';
import { SheetPaymentDialog, type PaidSummary } from '../finance/SheetPaymentDialog';
import { Badge, EmptyState, Loading } from '../ui';
import { Icon } from '../ui/Icon';
import { DayNav } from './DayNav';
import { PatientCheckIn } from './PatientCheckIn';

const money = (value: string | null) => (value === null || isZero(value) ? '—' : formatMoney(value));

/**
 * The Daily Sheet card (Owner decisions 2026-11-13 / 2026-11-14): a quiet toolbar — the patient search and the day — then the day's
 * money and date, then the clinic's table. The search filters the day's rows and finds registered patients for «تسجيل حضور»; no other
 * actions live here (patients are registered from their own page). `onChanged` re-reads the sheet: after an arrival here, and when a
 * Doctor opens or leaves a file (that is when treatments and prices are saved and a Visit is finalized). Owner decision 2026-11-15:
 * «تسجيل دفعة» on a row whose patient still owes money records a real payment (existing finance API) and the sheet re-reads at once.
 * Owner decision 2026-11-21: the toolbar's one extra button «+ تسجيل مصروف» (existing expenses API, the clinic's actual today) and a
 * clickable «مجموع المصروفات» listing the expenses counted in the selected day's total.
 */
export function DailySheetPanel({ sheet, day, onDay, onChanged }: {
  sheet: DailySheet | null;
  day: string;
  onDay: (day: string) => void;
  onChanged?: () => void;
}) {
  const { can } = useAuth();
  const [query, setQuery] = useState('');
  const [paying, setPaying] = useState<DailySheetRow | null>(null);
  const [paid, setPaid] = useState<PaidSummary | null>(null);
  const [recording, setRecording] = useState(false);
  const [recorded, setRecorded] = useState<CreatedExpense | null>(null);
  const [showExpenses, setShowExpenses] = useState(false);
  const open = useDoctorPresence();
  const changed = useRef(onChanged);
  changed.current = onChanged;
  const seen = useRef<ReadonlySet<string> | null>(null);
  useEffect(() => {
    if (seen.current !== null && seen.current !== open) {
      changed.current?.();
    }
    seen.current = open;
  }, [open]);
  return (
    <div className="daily-sheet">
      <div className="sheet-toolbar">
        <label className="sheet-search">
          <Icon name="search" size={18} />
          <input type="search" value={query} onChange={(e) => setQuery(e.target.value)} placeholder="ابحث عن مريض بالاسم أو الكود أو رقم الهاتف…"
            aria-label="بحث عن مريض في شيت اليوم" />
        </label>
        <DayNav day={day} onDay={onDay} />
        {can('Expenses.CreateOperational') && can('Expenses.Categories.ReadAllowed') && (
          <button type="button" className="sheet-expense-button" onClick={() => { setRecorded(null); setRecording(true); }}>
            <Icon name="receipt" size={16} /> تسجيل مصروف
          </button>
        )}
      </div>
      {recorded && (
        <div className="ok sheet-paid" role="status">
          <span>
            تم تسجيل المصروف <strong>{formatMoney(recorded.amount)} ج.م</strong> — {recorded.category} — بتاريخ {formatDisplayDate(recorded.expenseDate)}
          </span>
          <button type="button" className="link" onClick={() => setRecorded(null)}>إخفاء</button>
        </div>
      )}
      <PatientCheckIn query={query} onChanged={() => changed.current?.()} onQuery={setQuery} />
      {!sheet ? (
        <Loading />
      ) : (
        <>
          <div className="sheet-head">
            <DailySummary sheet={sheet} onExpenses={() => setShowExpenses(true)} />
            <dl className="sheet-daybox">
              <div>
                <dt>اليوم</dt>
                <dd>{weekdayName(sheet.date)}</dd>
              </div>
              <div>
                <dt>التاريخ</dt>
                <dd className="ltr">{formatDisplayDate(sheet.date)}</dd>
              </div>
            </dl>
          </div>
          {paid && (
            <div className="ok sheet-paid" role="status">
              <span>
                تم تسجيل دفعة <strong>{formatMoney(paid.amount)} ج.م</strong> ({paymentMethodLabels[paid.method] ?? paid.method}) — {paid.patientName} — المتبقي على
                المريض {formatMoney(paid.outstanding)} ج.م
              </span>
              <button type="button" className="link" onClick={() => setPaid(null)}>إخفاء</button>
            </div>
          )}
          <DailySheetTable sheet={sheet} query={query} openFiles={open}
            onPay={can('Finance.Payments.Record') && can('Finance.PatientBalance.Read') ? (row) => { setPaid(null); setPaying(row); } : undefined} />
        </>
      )}
      {recording && (
        <ExpenseDialog viewedDay={day} onClose={() => setRecording(false)}
          onSaved={(expense) => {
            setRecording(false);
            setRecorded(expense);
            changed.current?.();
          }} />
      )}
      {showExpenses && sheet && (
        <DayExpensesDialog day={sheet.date} expenses={sheet.expenses ?? []} total={sheet.summary.expenses} onClose={() => setShowExpenses(false)} />
      )}
      {paying && (
        <SheetPaymentDialog row={paying} onClose={() => setPaying(null)}
          onPaid={(done) => {
            setPaying(null);
            setPaid(done);
            changed.current?.();
          }} />
      )}
    </div>
  );
}

/**
 * The day's money in the clinic's own words (Owner decision 2026-11-13; formulas confirmed by the Owner): grosscash, instapay / V.C,
 * مجموع المصروفات, total income = grosscash + instapay / V.C, netcash = grosscash − مجموع المصروفات. Every figure is the server's.
 */
export function DailySummary({ sheet, onExpenses }: { sheet: DailySheet; onExpenses?: () => void }) {
  const s = sheet.summary;
  return (
    <div className="day-summary">
      <table className="day-summary-table" aria-label="ملخص اليوم">
        <tbody>
          <SummaryRow label="grosscash" value={s.grossCash} />
          <SummaryRow label="instapay / V.C" value={s.electronic} note={`إنستاباي ${formatMoney(s.instaPay)} · فيزا ${formatMoney(s.card)}`} />
          <SummaryRow label="مجموع المصروفات" value={s.expenses} onOpen={onExpenses}
            note={sheet.expenses && sheet.expenses.length > 0 ? `${sheet.expenses.length} مصروف — اضغط للتفاصيل` : undefined} />
          <SummaryRow label="total income" value={s.totalIncome} />
          <SummaryRow label="netcash" value={s.netCash} strong />
        </tbody>
      </table>
      {!isZero(s.refundsAndReversals) && (
        <p className="day-summary-note">
          <Icon name="info" size={14} /> تشمل الأرقام مردودات / إلغاءات اليوم: {formatMoney(s.refundsAndReversals)} ج.م
        </p>
      )}
    </div>
  );
}

function SummaryRow({ label, value, note, strong = false, onOpen }: { label: string; value: string; note?: string; strong?: boolean; onOpen?: () => void }) {
  return (
    <tr className={`${strong ? 'strong' : ''}${onOpen ? ' clickable' : ''}`.trim() || undefined}>
      <th scope="row" className="ltr-label">
        {onOpen ? (
          <button type="button" className="link summary-open" onClick={onOpen} aria-label={`${label} — عرض التفاصيل`}>
            {label} <Icon name="chevronLeft" size={14} />
          </button>
        ) : (
          label
        )}
      </th>
      <td className="num">
        {formatMoney(value)}
        {note && <span className="row-note">{note}</span>}
      </td>
    </tr>
  );
}

/**
 * The Daily Sheet table (Owner decisions 2026-11-13 / -14): the clinic's columns — الاسم, الرقم, التكلفة (the patient price), الإجراء, CASH, INSTA / V.C, الكشف,
 * DR, الباقي, السيلز — filled from the real records. A row with several treatments opens to list them; nothing is typed here. A row
 * whose file a Doctor has open right now turns soft red with «الملف مفتوح عند الطبيب» (presence only, Owner decision 2026-11-14).
 * Owner decision 2026-11-15: under الباقي, the row's payment state derived from the ledger (غير مدفوع / مدفوع جزئياً / مدفوع بالكامل —
 * never typed in) and «تسجيل دفعة» while the patient still owes money.
 */
export function DailySheetTable({ sheet, query = '', openFiles, onPay }: {
  sheet: DailySheet;
  query?: string;
  openFiles: ReadonlySet<string>;
  onPay?: (row: DailySheetRow) => void;
}) {
  const { me } = useAuth();
  const zone = me?.clinicTimezone;
  const [open, setOpen] = useState<Set<string>>(new Set());
  const rows = sheet.rows.filter((r) => matchesSearch(r, query));
  const totals = columnTotals(rows);
  const key = (r: DailySheetRow) => r.appointmentId ?? r.visitId ?? `c-${r.patient.id}`;

  function toggle(id: string) {
    setOpen((current) => {
      const next = new Set(current);
      if (next.has(id)) {
        next.delete(id);
      } else {
        next.add(id);
      }
      return next;
    });
  }

  if (sheet.rows.length === 0) {
    return <EmptyState title="لا توجد صفوف لهذا اليوم" hint="تظهر المواعيد هنا بمجرد تأكيدها، والمدفوعات فور تسجيلها." icon="sheet" />;
  }
  if (rows.length === 0) {
    return <EmptyState title="لا يوجد مريض مطابق للبحث في هذا اليوم" hint="ابحث بالاسم أو كود المريض أو رقم الهاتف." icon="search" />;
  }

  return (
    <div className="table-scroll sheet-scroll">
      <table className="sheet-table">
        <thead>
          <tr>
            <th>الاسم</th>
            <th>الرقم</th>
            <th className="num">التكلفة</th>
            <th>الإجراء</th>
            <th className="ltr-label num">CASH</th>
            <th className="ltr-label num">INSTA / V.C</th>
            <th className="num">الكشف</th>
            <th className="ltr-label">DR</th>
            <th className="num">الباقي</th>
            <th>السيلز</th>
            <th>الحالة</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => {
            const id = key(r);
            const state = rowState(r);
            const atDoctor = openFiles.has(r.patient.id);
            const electronic = electronicParts(r);
            const several = r.procedures.length > 1;
            const pay = paymentState(r);
            const owes = !isZero(r.patientOutstanding) && !r.patientOutstanding.startsWith('-');
            return (
              <Fragment key={id}>
                <tr className={`sheet-row state-${state.tone}${atDoctor ? ' doctor-open' : ''}`}>
                  <td data-label="الاسم">
                    <Link to={`/patients/${r.patient.id}`} className="sheet-name">{r.patient.fullName}</Link>
                    <span className="row-note">
                      {r.startAt ? formatClinicTime(r.startAt, zone) : 'بدون موعد'}
                      {r.arrivedAt ? ` · وصل ${formatClinicTime(r.arrivedAt, zone)}` : ''}
                    </span>
                  </td>
                  <td data-label="الرقم" className="ltr phone-number">{r.phone ?? '—'}</td>
                  <td data-label="التكلفة" className="num">{money(r.cost)}</td>
                  <td data-label="الإجراء">
                    {several ? (
                      <button type="button" className="link procedures-toggle" aria-expanded={open.has(id)} onClick={() => toggle(id)}>
                        {r.procedures.length} علاجات <Icon name="chevronDown" size={14} />
                      </button>
                    ) : (
                      proceduresText(r)
                    )}
                  </td>
                  <td data-label="CASH" className="num">{money(r.cash)}</td>
                  <td data-label="INSTA / V.C" className="num">
                    {money(electronic.total)}
                    {electronic.parts.length > 0 && (
                      <span className="row-note sheet-parts">
                        {electronic.parts.map((part) => <span key={part}>{part}</span>)}
                      </span>
                    )}
                  </td>
                  <td data-label="الكشف" className="num">{money(r.consultation)}</td>
                  <td data-label="DR">{r.doctorName ?? '—'}</td>
                  <td data-label="الباقي" className={`num${isZero(r.remaining) ? '' : ' owed'}`}>
                    {money(r.remaining)}
                    {pay && <span className={`pay-state tone-${pay.tone}`}>{pay.label}</span>}
                    {!isZero(r.patientOutstanding) && r.patientOutstanding !== r.remaining && (
                      <span className="row-note">إجمالي على المريض {formatMoney(r.patientOutstanding)}</span>
                    )}
                    {onPay && owes && (
                      <button type="button" className="link sheet-pay-button" onClick={() => onPay(r)} aria-label={`تسجيل دفعة — ${r.patient.fullName}`}>
                        <Icon name="wallet" size={14} /> تسجيل دفعة
                      </button>
                    )}
                  </td>
                  <td data-label="السيلز">{r.salesName ?? <span className="muted">مباشر</span>}</td>
                  <td data-label="الحالة">
                    {atDoctor ? (
                      <span className="doctor-open-badge" role="status">
                        <Icon name="stethoscope" size={14} /> الملف مفتوح عند الطبيب
                      </span>
                    ) : (
                      <Badge tone={state.tone}>{state.label}</Badge>
                    )}
                  </td>
                </tr>
                {several && open.has(id) && (
                  <tr className="sheet-detail">
                    <td colSpan={11}>
                      <ul>
                        {r.procedures.map((p, i) => (
                          <li key={i}>
                            {p.name}
                            {p.price && <span className="muted"> — {formatMoney(p.price)} ج.م</span>}
                          </li>
                        ))}
                      </ul>
                    </td>
                  </tr>
                )}
              </Fragment>
            );
          })}
        </tbody>
        <tfoot>
          <tr>
            <th colSpan={2}>الإجمالي ({rows.length})</th>
            <th className="num">{formatMoney(totals.cost)}</th>
            <th />
            <th className="num">{formatMoney(totals.cash)}</th>
            <th className="num">{formatMoney(electronicParts(totals).total)}</th>
            <th className="num">{formatMoney(totals.consultation)}</th>
            <th />
            <th className="num">{formatMoney(totals.remaining)}</th>
            <th colSpan={2} />
          </tr>
        </tfoot>
      </table>
    </div>
  );
}
