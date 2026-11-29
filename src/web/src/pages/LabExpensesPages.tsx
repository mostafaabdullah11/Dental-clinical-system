import { useEffect, useState, type ReactNode } from 'react';
import { Link } from 'react-router-dom';
import type { ImplantExpenseRow, ImplantExpenseSheet, LabExpenseSheet, SheetDoctorOption } from '../api/operations';
import { useAuth } from '../auth/AuthContext';
import { FixedLabRevisionDialog } from '../components/finance/FixedLabRevisionDialog';
import { Badge, EmptyState, LoadError, Loading, PageHeader } from '../components/ui';
import { DatePicker } from '../components/ui/DatePicker';
import { Icon } from '../components/ui/Icon';
import { formatDisplayDate } from '../lib/calendar';
import { formatMoney } from '../lib/decimal';
import { defaultSheetFilters, pageCount, prosthesisDetails, sheetFiltered, sheetQuery, type SheetFilters } from '../lib/labExpenses';
import { clinicToday } from '../lib/time';
import { implantPartsText } from '../lib/treatmentDraft';
import { useLoad } from '../lib/useLoad';
import { useLiveReload } from '../live/LiveReload';

const money = (value: string | null) => (value === null ? null : formatMoney(value));

/**
 * One sheet's state: the filters (date range, Doctor, patient name / code, page) are sent to the server, which filters, counts, totals and
 * pages them; the search box waits for a short pause before asking. Sales / Reception read `/api/sales/…`, the Manager `/api/manager/…` —
 * the same rows, the server enforces who may read them. The sheet refreshes live when anyone records or revises a cost.
 */
function useSheet<T extends { doctors: SheetDoctorOption[] }>(kind: 'lab-expenses' | 'implant-expenses') {
  const { me } = useAuth();
  const today = clinicToday(me?.clinicTimezone);
  const [filters, setFilters] = useState<SheetFilters>(() => defaultSheetFilters(today));
  const [search, setSearch] = useState('');
  const [doctors, setDoctors] = useState<SheetDoctorOption[]>([]);
  const base = me?.role === 'MANAGER' ? '/api/manager' : '/api/sales';
  const sheet = useLoad<T>(`${base}/${kind}?${sheetQuery(filters)}`);
  useLiveReload(() => void sheet.reload());

  useEffect(() => {
    const timer = window.setTimeout(() => setFilters((f) => (f.q === search ? f : { ...f, q: search, page: 1 })), 300);
    return () => window.clearTimeout(timer);
  }, [search]);

  useEffect(() => {
    if (sheet.data) {
      setDoctors(sheet.data.doctors ?? []); // an API older than the Doctor filter sends no list: keep «كل الأطباء» only
    }
  }, [sheet.data]);

  const change = (patch: Partial<Omit<SheetFilters, 'page'>>) => setFilters((f) => ({ ...f, ...patch, page: 1 }));
  const clear = () => {
    setSearch('');
    setFilters(defaultSheetFilters(today));
  };
  return {
    sheet, filters, search, setSearch, doctors, change, clear, filtered: sheetFiltered({ ...filters, q: search }, today),
    setPage: (page: number) => setFilters((f) => ({ ...f, page })),
  };
}

type Sheet = ReturnType<typeof useSheet<LabExpenseSheet>> | ReturnType<typeof useSheet<ImplantExpenseSheet>>;

/** The filters every sheet shares: من / إلى, «الطبيب» (every Doctor from the database, by id), patient search, «مسح الفلاتر». */
function SheetFilterBar({ s }: { s: Sheet }) {
  return (
    <div className="filter-bar sheet-filter-bar">
      <label className="field">
        <span>من</span>
        <DatePicker value={s.filters.from} onChange={(d) => d && s.change({ from: d })} max={s.filters.to} clearable={false} ariaLabel="من تاريخ" />
      </label>
      <label className="field">
        <span>إلى</span>
        <DatePicker value={s.filters.to} onChange={(d) => d && s.change({ to: d })} min={s.filters.from} clearable={false} ariaLabel="إلى تاريخ" />
      </label>
      <label className="field">
        <span>الطبيب</span>
        <select value={s.filters.doctorId} onChange={(e) => s.change({ doctorId: e.target.value })} aria-label="الطبيب">
          <option value="">كل الأطباء</option>
          {s.doctors.map((d) => (
            <option key={d.id} value={d.id}>
              {d.fullName}
              {!d.isActive && ' (غير نشط)'}
            </option>
          ))}
        </select>
      </label>
      <label className="field filter-search">
        <span>بحث</span>
        <span className="sheet-search">
          <Icon name="search" size={18} />
          <input type="search" value={s.search} onChange={(e) => s.setSearch(e.target.value)} placeholder="اسم المريض أو الكود" aria-label="بحث باسم المريض أو الكود" />
        </span>
      </label>
      {s.filtered && (
        <button type="button" className="secondary filter-clear" onClick={s.clear}>
          مسح الفلاتر
        </button>
      )}
    </div>
  );
}

function Figure({ label, value, warn }: { label: ReactNode; value: ReactNode; warn?: boolean }) {
  return (
    <span role="listitem" className={warn ? 'figure warn' : 'figure'}>
      <small>{label}</small>
      <strong>{value}</strong>
    </span>
  );
}

/** «صفحة 2 من 4» with السابق / التالي — shown only when the filtered cases do not fit one page; nothing is silently cut. */
function SheetPager({ page, pageSize, totalCount, onPage }: { page: number; pageSize: number; totalCount: number; onPage: (page: number) => void }) {
  const pages = pageCount(totalCount, pageSize);
  if (pages <= 1) {
    return null;
  }
  const first = (page - 1) * pageSize + 1;
  const last = Math.min(page * pageSize, totalCount);
  return (
    <div className="pager" aria-label="الصفحات">
      <button type="button" className="secondary" disabled={page <= 1} onClick={() => onPage(page - 1)}>السابق</button>
      <span>
        صفحة {page} من {pages} <small className="muted">({first}–{last} من {totalCount})</small>
      </span>
      <button type="button" className="secondary" disabled={page >= pages} onClick={() => onPage(page + 1)}>التالي</button>
    </div>
  );
}

const emptyHint = (s: Sheet, what: string) =>
  s.filtered ? { title: 'لا توجد حالات مطابقة للفلاتر', hint: 'غيّر الفترة أو الطبيب أو البحث، أو اضغط «مسح الفلاتر».' }
    : { title: `لا توجد حالات ${what} في هذا الشهر`, hint: 'اختر فترة أخرى من «من» و«إلى».' };

function PatientCell({ patient }: { patient: { id: string; patientCode: string; fullName: string } }) {
  return (
    <td data-label="المريض">
      <Link to={`/patients/${patient.id}`} className="sheet-name">{patient.fullName}</Link>
      <small className="row-note ltr">{patient.patientCode}</small>
    </td>
  );
}

const footNote = (canRevise: boolean) => (
  <p className="hint">
    مصاريف داخلية للحالة — ليست سعر العلاج للمريض ولا تعني أنها دُفعت؛ لا تدخل في «مجموع المصروفات» بالديلي شيت.
    {!canRevise && ' للعرض فقط.'}
  </p>
);

/**
 * «مصاريف المعمل» (Owner decision 2026-11-21): every Fixed / Removable Prosthetics case with its internal lab expense, filled automatically
 * from the Doctor's entry (and the Manager's later revision). Sales / Reception read it only — a narrow, Owner-approved exception; the
 * Manager reads the same rows and revises a cost through the existing audited revision. A lab expense is not a payment and never part of
 * the Daily Sheet's «مجموع المصروفات».
 */
export function LabExpensesPage() {
  const { can } = useAuth();
  const s = useSheet<LabExpenseSheet>('lab-expenses');
  const [revising, setRevising] = useState<string | null>(null);
  const canRevise = can('Finance.FixedLab.Revise');
  const data = s.sheet.data;
  const empty = emptyHint(s, 'تركيبات');

  return (
    <>
      <PageHeader title="مصاريف المعمل" lead="حالات التركيبات الثابتة والمتحركة ومصاريف المعمل المسجلة لكل حالة — تُملأ تلقائياً مما يُدخله الطبيب." />
      <section className="section sheet-section">
        <SheetFilterBar s={s} />
        {data && (
          <div className="sheet-figures" role="list" aria-label="الإجماليات">
            <Figure label="إجمالي مصاريف المعمل" value={`${formatMoney(data.total)} ج.م`} />
            <Figure label="عدد الحالات" value={data.totalCount} />
            {data.withoutExpense > 0 && <Figure label="بدون مصاريف مسجلة" value={data.withoutExpense} warn />}
          </div>
        )}
        {s.sheet.error ? (
          <LoadError error={s.sheet.error} />
        ) : !data ? (
          <Loading />
        ) : data.rows.length === 0 ? (
          <EmptyState title={empty.title} hint={empty.hint} icon="receipt" />
        ) : (
          <div className="table-scroll">
            <table className="sheet-table expense-sheet">
              <thead>
                <tr>
                  <th>التاريخ</th>
                  <th>المريض</th>
                  <th>الطبيب</th>
                  <th>نوع التركيبة</th>
                  <th>التفاصيل</th>
                  <th className="num">مصاريف المعمل</th>
                  {canRevise && <th className="actions-head">إجراءات</th>}
                </tr>
              </thead>
              <tbody>
                {data.rows.map((r) => (
                  <tr key={r.treatmentCaseId}>
                    <td data-label="التاريخ" className="nowrap ltr">{formatDisplayDate(r.date)}</td>
                    <PatientCell patient={r.patient} />
                    <td data-label="الطبيب">{r.doctorName}</td>
                    <td data-label="نوع التركيبة">{r.procedureName}</td>
                    <td data-label="التفاصيل">{prosthesisDetails(r) ?? <span className="muted">—</span>}</td>
                    <td data-label="مصاريف المعمل" className="num">
                      {money(r.labExpense) ?? <Badge tone="warning">لم تُسجَّل بعد</Badge>}
                      {r.revised && <small className="row-note">عُدّلت بواسطة المدير</small>}
                    </td>
                    {canRevise && (
                      <td className="actions">
                        {r.labExpense !== null && (
                          <button type="button" className="link" onClick={() => setRevising(r.treatmentCaseId)}>
                            مراجعة
                          </button>
                        )}
                      </td>
                    )}
                  </tr>
                ))}
              </tbody>
              <tfoot>
                <tr>
                  <th colSpan={5}>إجمالي مصاريف المعمل ({data.totalCount} حالة)</th>
                  <th className="num">{formatMoney(data.total)}</th>
                  {canRevise && <th />}
                </tr>
              </tfoot>
            </table>
            <SheetPager page={data.page} pageSize={data.pageSize} totalCount={data.totalCount} onPage={s.setPage} />
          </div>
        )}
        {footNote(canRevise)}
      </section>
      {revising && <FixedLabRevisionDialog caseId={revising} onClose={() => setRevising(null)} onRevised={() => void s.sheet.reload()} />}
    </>
  );
}

/** An English part name inside the Arabic RTL page (Owner decision 2026-11-27: «Crown», «Abutment», «Screw» exactly). */
const Part = ({ name }: { name: string }) => (
  <bdi>
    {name}
  </bdi>
);

/** The cells of the three parts: Crown / Abutment / Screw, or — never relabelled — what an earlier case really has. */
function PartCells({ r }: { r: ImplantExpenseRow }) {
  if (r.costKind === 'EarlierParts' || r.costKind === 'TotalOnly') {
    return (
      <td data-label="المكونات" colSpan={3} className="total-only-note">
        <Badge tone="neutral">{r.costKind === 'TotalOnly' ? 'مصاريف سابقة — إجمالي فقط' : 'تفصيل سابق بمسميات أخرى'}</Badge>
        {r.costKind === 'EarlierParts' && (
          <small className="row-note">
            {implantPartsText(null, { implantFixture: r.earlierImplantFixture ?? '0', accessories: r.earlierAccessories ?? '0', tarboosh: r.earlierTarboosh ?? '0' })}
          </small>
        )}
      </td>
    );
  }
  return (
    <>
      <td data-label="Crown" className="num">{money(r.crown) ?? <span className="muted">—</span>}</td>
      <td data-label="Abutment" className="num">{money(r.abutment) ?? <span className="muted">—</span>}</td>
      <td data-label="Screw" className="num">{money(r.screw) ?? <span className="muted">—</span>}</td>
    </>
  );
}

/**
 * «مصاريف الزراعة» (Owner decision 2026-11-27): every Implant case with «Crown», «Abutment», «Screw» and their total, as the Doctor entered
 * them (or the Manager's later revision). Earlier cases are shown as they really are — the 2026-11-21 breakdown under ITS OWN labels, or a
 * total only — never relabelled or re-split; the figures say how much of the total has no Crown / Abutment / Screw breakdown. Sales /
 * Reception: read-only; the Manager revises through the audited revision (three parts). Kept apart from the prosthetics lab sheet.
 */
export function ImplantExpensesPage() {
  const { can } = useAuth();
  const s = useSheet<ImplantExpenseSheet>('implant-expenses');
  const [revising, setRevising] = useState<string | null>(null);
  const canRevise = can('Finance.FixedLab.Revise');
  const data = s.sheet.data;
  const empty = emptyHint(s, 'زراعة');

  return (
    <>
      <PageHeader title="مصاريف الزراعة" lead="حالات الزراعة ومصاريفها: Crown وAbutment وScrew والإجمالي — تُملأ تلقائياً مما يُدخله الطبيب." />
      <section className="section sheet-section">
        <SheetFilterBar s={s} />
        {data && (
          <div className="sheet-figures" role="list" aria-label="الإجماليات">
            <Figure label="إجمالي مصاريف الزراعة" value={`${formatMoney(data.total)} ج.م`} />
            <Figure label="عدد الحالات" value={data.totalCount} />
            <Figure label={<>إجمالي <Part name="Crown" /></>} value={`${formatMoney(data.crownTotal)} ج.م`} />
            <Figure label={<>إجمالي <Part name="Abutment" /></>} value={`${formatMoney(data.abutmentTotal)} ج.م`} />
            <Figure label={<>إجمالي <Part name="Screw" /></>} value={`${formatMoney(data.screwTotal)} ج.م`} />
            {data.withoutBreakdownCount > 0 && (
              <Figure label={`حالات سابقة بدون هذا التفصيل (${data.withoutBreakdownCount})`} value={`${formatMoney(data.withoutBreakdownTotal)} ج.م`} />
            )}
            {data.withoutExpense > 0 && <Figure label="بدون مصاريف مسجلة" value={data.withoutExpense} warn />}
          </div>
        )}
        {s.sheet.error ? (
          <LoadError error={s.sheet.error} />
        ) : !data ? (
          <Loading />
        ) : data.rows.length === 0 ? (
          <EmptyState title={empty.title} hint={empty.hint} icon="receipt" />
        ) : (
          <div className="table-scroll">
            <table className="sheet-table expense-sheet">
              <thead>
                <tr>
                  <th>التاريخ</th>
                  <th>المريض</th>
                  <th>الطبيب</th>
                  <th className="num"><Part name="Crown" /></th>
                  <th className="num"><Part name="Abutment" /></th>
                  <th className="num"><Part name="Screw" /></th>
                  <th className="num">الإجمالي</th>
                  {canRevise && <th className="actions-head">إجراءات</th>}
                </tr>
              </thead>
              <tbody>
                {data.rows.map((r) => (
                  <tr key={r.treatmentCaseId} className={r.costKind === 'EarlierParts' || r.costKind === 'TotalOnly' ? 'total-only' : undefined}>
                    <td data-label="التاريخ" className="nowrap ltr">{formatDisplayDate(r.date)}</td>
                    <PatientCell patient={r.patient} />
                    <td data-label="الطبيب">{r.doctorName}</td>
                    <PartCells r={r} />
                    <td data-label="الإجمالي" className="num">
                      <strong>{money(r.total) ?? <Badge tone="warning">لم تُسجَّل بعد</Badge>}</strong>
                      {r.revised && <small className="row-note">عُدّلت بواسطة المدير</small>}
                    </td>
                    {canRevise && (
                      <td className="actions">
                        {r.total !== null && (
                          <button type="button" className="link" onClick={() => setRevising(r.treatmentCaseId)}>
                            مراجعة
                          </button>
                        )}
                      </td>
                    )}
                  </tr>
                ))}
              </tbody>
              <tfoot>
                <tr>
                  <th colSpan={3}>إجمالي مصاريف الزراعة ({data.totalCount} حالة)</th>
                  <th className="num">{formatMoney(data.crownTotal)}</th>
                  <th className="num">{formatMoney(data.abutmentTotal)}</th>
                  <th className="num">{formatMoney(data.screwTotal)}</th>
                  <th className="num">{formatMoney(data.total)}</th>
                  {canRevise && <th />}
                </tr>
              </tfoot>
            </table>
            <SheetPager page={data.page} pageSize={data.pageSize} totalCount={data.totalCount} onPage={s.setPage} />
          </div>
        )}
        {data && data.withoutBreakdownCount > 0 && (
          <p className="hint">
            حالات سُجّلت قبل تفصيل Crown / Abutment / Screw تظهر كما سُجّلت (بتفصيلها السابق بمسمياته، أو بإجماليها فقط) ولا تُوزَّع على المكونات؛
            الإجمالي = Crown + Abutment + Screw + هذه الحالات.
          </p>
        )}
        {footNote(canRevise)}
      </section>
      {revising && <FixedLabRevisionDialog caseId={revising} onClose={() => setRevising(null)} onRevised={() => void s.sheet.reload()} />}
    </>
  );
}
