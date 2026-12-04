import { BalanceSettlementCard } from '../components/finance/BalanceSettlementCard';
import { useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { api } from '../api/client';
import type { CommissionEligibility } from '../api/operations';
import type { ManagerDoctor, ManagerSalesEmployee } from '../api/types';
import {
  labModelLabels,
  paymentKindLabels,
  paymentMethodLabels,
  roleLabelsAr,
  type LabPercentage,
  type ManagerCharge,
  type ManagerInstallmentPlan,
  type ManagerPayment,
  type PatientCreditBalance,
  type PaymentMethod,
  type PendingEntitlement,
  type DoctorPayroll,
  type SalesPayroll,
} from '../api/task4';
import { useAuth } from '../auth/AuthContext';
import { FixedLabRevisionDialog } from '../components/finance/FixedLabRevisionDialog';
import { ErrorBanner, StatusBadge } from '../components/Form';
import { EmptyState, LoadError, Loading, PageHeader } from '../components/ui';
import { DatePicker } from '../components/ui/DatePicker';
import { Icon } from '../components/ui/Icon';
import { formatMoney, isDecimalText, sumMoney, toTwoDecimals } from '../lib/decimal';
import {
  doctorTotals,
  financeViewLabels,
  notApplicable,
  payrollSplit,
  readScope,
  scopeParams,
  scopeQuery,
  scopeReady,
  tabFilters,
  type FinanceScope,
  type FinanceTab,
  type FinanceView,
} from '../lib/financeScope';
import { addDays, clinicDayStartIso, clinicToday, formatClinicDateTime, formatFullDate } from '../lib/time';
import { useLoad } from '../lib/useLoad';
import { useLiveReload } from '../live/LiveReload';

const tabs: [FinanceTab, string][] = [
  ['charges', 'المستحقات'],
  ['payments', 'المدفوعات'],
  ['credit', 'الأرصدة الدائنة'],
  ['pending', 'مستحقات أطباء معلقة'],
  ['plans', 'تقسيط التركيبات'],
  ['settings', 'نسبة المعمل ووسائل الدفع'],
];

type TabProps = { range: ReturnType<typeof useRange>; scope: FinanceScope };

/** The list URL of a tab: its own query plus the scope filter the tab honours (server-side). */
const withScope = (url: string, scope: FinanceScope, tab: FinanceTab) => {
  const filter = scopeQuery(scope, tab);
  return filter ? `${url}${url.includes('?') ? '&' : '?'}${filter}` : url;
};

/**
 * FR-REPORT-006 / FR-LAB (Manager only): finance lists, lab percentage, payment methods and Fixed Lab revisions. Owner decision
 * 2026-11-21 (Manager review): the lists open on the current month with a date range and «المتبقي فقط», show their totals, and scroll
 * inside their card. Owner decision 2026-11-21 (finance by Doctor or Sales): «عرض الحسابات حسب» [كل الحسابات | حسب الدكتور | حسب السيلز]
 * filters every list on the server — the Doctor who performed the work, or the patients whose persisted attribution is that Sales
 * employee's Lead — with a summary of that person's figures; a tab the filter does not apply to says so instead of pretending.
 */
export function FinanceManagerPage() {
  const [params, setParams] = useSearchParams();
  const scope = readScope(params);
  const requested = params.get('tab');
  const tab = (tabs.find(([k]) => k === requested)?.[0] ?? 'charges') as FinanceTab;
  const range = useRange();
  const go = (next: FinanceScope, nextTab: FinanceTab = tab) =>
    setParams({ ...scopeParams(next), ...(nextTab === 'charges' ? {} : { tab: nextTab }) }, { replace: true });
  const notice = notApplicable(scope, tab);

  return (
    <section className="finance-page">
      <PageHeader title="المالية" lead="المستحقات والمدفوعات والأرصدة ومستحقات الأطباء — من السجل المالي مباشرة، مع المراجعات المسجلة." />
      <ScopeBar scope={scope} onScope={(s) => go(s)} range={range} />
      <BalanceSettlementCard />
      {!scopeReady(scope) ? (
        <div className="card finance-empty">
          <EmptyState
            title={scope.view === 'doctor' ? 'اختر الطبيب لعرض حساباته' : 'اختر موظف المبيعات لعرض حساباته'}
            hint="القائمة من بيانات العيادة — بما فيها غير النشطين أصحاب السجلات القديمة."
            icon={scope.view === 'doctor' ? 'stethoscope' : 'headset'}
          />
        </div>
      ) : (
        <>
          {scope.view === 'doctor' && <DoctorSummary doctorId={scope.doctorId} range={range} />}
          {scope.view === 'sales' && <SalesSummary salesEmployeeId={scope.salesEmployeeId} range={range} />}
          <nav className="tabs" aria-label="أقسام المالية">
            {tabs.map(([k, label]) => (
              <button key={k} type="button" className={`tab${tab === k ? ' active' : ''}`} aria-current={tab === k ? 'page' : undefined} onClick={() => go(scope, k)}>
                {label}
              </button>
            ))}
          </nav>
          {notice && (
            <p className="scope-notice" role="note">
              <Icon name="info" size={16} /> {notice}
            </p>
          )}
          {!tabFilters[tab].range && tab !== 'settings' && <p className="hint">رصيد حالي — لا يتأثر بالفترة المختارة أعلاه.</p>}
          {tab === 'charges' && <Charges range={range} scope={scope} />}
          {tab === 'payments' && <Payments range={range} scope={scope} />}
          {tab === 'credit' && <Credit range={range} scope={scope} />}
          {tab === 'pending' && <Pending range={range} scope={scope} />}
          {tab === 'plans' && <InstallmentPlansOverview range={range} scope={scope} />}
          {tab === 'settings' && (
            <>
              <LabPercentageCard />
              <PaymentMethodsCard />
            </>
          )}
        </>
      )}
    </section>
  );
}

/**
 * «عرض الحسابات حسب»: the view, the person (Doctors and Sales employees from the database by id — inactive ones too, their history
 * stays theirs) and the date range every dated list and the summary share.
 */
function ScopeBar({ scope, onScope, range }: { scope: FinanceScope; onScope: (scope: FinanceScope) => void; range: ReturnType<typeof useRange> }) {
  const doctors = useLoad<ManagerDoctor[]>(scope.view === 'doctor' ? '/api/manager/staff/doctors' : null);
  const sales = useLoad<ManagerSalesEmployee[]>(scope.view === 'sales' ? '/api/manager/staff/sales-employees' : null);
  const views: FinanceView[] = ['all', 'doctor', 'sales'];
  return (
    <div className="card finance-scope">
      <div className="filter-bar">
        <div className="field">
          <span id="finance-view">عرض الحسابات حسب</span>
          <div className="segmented" role="radiogroup" aria-labelledby="finance-view">
            {views.map((v) => (
              <button key={v} type="button" role="radio" aria-checked={scope.view === v} className={scope.view === v ? 'active' : ''}
                onClick={() => onScope({ ...scope, view: v })}>
                {financeViewLabels[v]}
              </button>
            ))}
          </div>
        </div>
        {scope.view === 'doctor' && (
          <label className="field">
            <span>اختر الطبيب</span>
            <select value={scope.doctorId} onChange={(e) => onScope({ ...scope, doctorId: e.target.value })} aria-label="اختر الطبيب">
              <option value="">— اختر الطبيب —</option>
              {doctors.data?.map((d) => (
                <option key={d.id} value={d.id}>
                  {d.fullName}
                  {!d.isActive && ' (غير نشط)'}
                </option>
              ))}
            </select>
          </label>
        )}
        {scope.view === 'sales' && (
          <label className="field">
            <span>اختر موظف المبيعات</span>
            <select value={scope.salesEmployeeId} onChange={(e) => onScope({ ...scope, salesEmployeeId: e.target.value })} aria-label="اختر موظف المبيعات">
              <option value="">— اختر موظف المبيعات —</option>
              {sales.data?.map((s) => (
                <option key={s.id} value={s.id}>
                  {s.fullName}
                  {!s.isActive && ' (غير نشط)'}
                </option>
              ))}
            </select>
          </label>
        )}
        <RangeFields range={range} />
      </div>
      <ErrorBanner error={doctors.error ?? sales.error} />
    </div>
  );
}

/**
 * One Doctor's figures for the dates: the charges of the work they performed (what patients owe, what was collected, what remains),
 * their entitlement — recognized from collected money, or pending behind Fixed Lab priority — and their payrolls (paid / not yet paid).
 * The figures add up the same rows as the «المستحقات» tab.
 */
function DoctorSummary({ doctorId, range }: { doctorId: string; range: ReturnType<typeof useRange> }) {
  const charges = useLoad<ManagerCharge[]>(`/api/manager/finance/charges?${range.query}&doctorId=${doctorId}`);
  const doctors = useLoad<ManagerDoctor[]>('/api/manager/staff/doctors');
  const payrolls = useLoad<DoctorPayroll[]>(`/api/manager/payroll/doctors?doctorId=${doctorId}`);
  // A payment recorded by Sales / a Visit finalized by the Doctor shows here without a reload (the app's live re-read).
  useLiveReload(() => {
    void charges.reload();
    void payrolls.reload();
  });
  const doctor = doctors.data?.find((d) => d.id === doctorId);
  if (charges.error ?? payrolls.error) {
    return <LoadError error={charges.error ?? payrolls.error} />;
  }
  if (!charges.data || !payrolls.data) {
    return <Loading />;
  }
  const t = doctorTotals(charges.data);
  const pay = payrollSplit(payrolls.data, (p) => p.finalAmount, range.from, range.to);
  return (
    <div className="card finance-summary" aria-label="ملخص حسابات الطبيب">
      <h2>{doctor?.fullName ?? 'الطبيب'} {doctor && !doctor.isActive && <small className="muted">(غير نشط — يحتفظ بمستحقات أعماله السابقة)</small>}</h2>
      <div className="sheet-figures" role="list">
        <Figure label="عدد البنود" value={String(t.count)} />
        <Figure label="المستحق على المرضى" value={`${formatMoney(t.billed)} ج.م`} />
        <Figure label="المحصل" value={`${formatMoney(t.collected)} ج.م`} />
        <Figure label="المتبقي" value={`${formatMoney(t.outstanding)} ج.م`} warn />
        <Figure label="مستحق الطبيب" value={`${formatMoney(t.entitled)} ج.م`} />
        <Figure label="معترف به من المحصل" value={`${formatMoney(t.recognized)} ج.م`} />
        <Figure label="معلق (أولوية المعمل)" value={`${formatMoney(t.pending)} ج.م`} />
        <Figure label="النسبة الحالية" value={doctor ? `${doctor.currentPercentage}%` : '—'} />
        <Figure label={`رواتب مدفوعة (${pay.paidCount})`} value={`${formatMoney(pay.paid)} ج.م`} />
        <Figure label={`رواتب لم تُدفع بعد (${pay.unpaidCount})`} value={`${formatMoney(pay.unpaid)} ج.م`} warn={pay.unpaidCount > 0} />
      </div>
      <p className="hint">النسبة المسجلة على كل بند هي نسبة وقت إنشائه ولا تتغير؛ «النسبة الحالية» تسري على الأعمال القادمة فقط. الرواتب: أشهر الفترة المختارة.</p>
    </div>
  );
}

interface SalesPerformanceRow {
  salesEmployeeId: string | null;
  name: string;
  isActive: boolean;
  leadSourcedCollected: string;
  commissionAccrued: string;
  notAccruedInactive: string;
  awaitingArrival: string;
}

/**
 * One Sales employee's figures: money collected in the dates from patients whose persisted attribution is their Lead, the commission
 * it earned under the existing rules (arrival or a finalized Visit first — booking or assignment alone earns nothing; Walk-In / Direct
 * earn none; the rate effective at collection), the eligibility of their Leads, and their payrolls (commission paid / not yet paid).
 */
function SalesSummary({ salesEmployeeId, range }: { salesEmployeeId: string; range: ReturnType<typeof useRange> }) {
  const performance = useLoad<{ employees: SalesPerformanceRow[] }>(`/api/manager/reports/sales-performance?from=${range.from}&to=${range.to}`);
  const eligibility = useLoad<CommissionEligibility>(`/api/manager/reports/commission-eligibility?salesEmployeeId=${salesEmployeeId}`);
  const payrolls = useLoad<SalesPayroll[]>(`/api/manager/payroll/sales?salesEmployeeId=${salesEmployeeId}`);
  useLiveReload(() => {
    void performance.reload();
    void eligibility.reload();
    void payrolls.reload();
  });
  const error = performance.error ?? eligibility.error ?? payrolls.error;
  if (error) {
    return <LoadError error={error} />;
  }
  if (!performance.data || !eligibility.data || !payrolls.data) {
    return <Loading />;
  }
  const row = performance.data.employees.find((e) => e.salesEmployeeId === salesEmployeeId);
  const count = (state: string) => eligibility.data!.byState.find((s) => s.key === state)?.count ?? 0;
  const leadPatients = eligibility.data.rows.filter((r) => r.kind === 'Patient').length;
  const pay = payrollSplit(payrolls.data, (p) => p.commissionTotal, range.from, range.to);
  return (
    <div className="card finance-summary" aria-label="ملخص حسابات موظف المبيعات">
      <h2>{row?.name ?? 'موظف المبيعات'} {row && !row.isActive && <small className="muted">(غير نشط — لا عمولة على تحصيلات جديدة)</small>}</h2>
      <div className="sheet-figures" role="list">
        <Figure label="رسوم الكشف المحصلة من مرضى الليدز (أساس العمولة)" value={`${formatMoney(row?.leadSourcedCollected ?? '0')} ج.م`} />
        <Figure label="العمولة المستحقة" value={`${formatMoney(row?.commissionAccrued ?? '0')} ج.م`} />
        <Figure label="محصل بانتظار الحضور" value={`${formatMoney(row?.awaitingArrival ?? '0')} ج.م`} warn={!isZeroMoney(row?.awaitingArrival ?? '0')} />
        <Figure label="مرضى من الليدز" value={String(leadPatients)} />
        <Figure label="حضروا ولهم تحصيل (مستحق عمولة)" value={String(count('ArrivedEligible'))} />
        <Figure label="حضروا بلا تحصيل" value={String(count('ArrivedNoCollection'))} />
        <Figure label="لم يحضروا بعد" value={String(count('LeadNeverArrived') + count('ConfirmedNeverArrived'))} />
        <Figure label={`عمولة مدفوعة (${pay.paidCount})`} value={`${formatMoney(pay.paid)} ج.م`} />
        <Figure label={`عمولة لم تُدفع بعد (${pay.unpaidCount})`} value={`${formatMoney(pay.unpaid)} ج.م`} warn={pay.unpaidCount > 0} />
      </div>
      <p className="hint">
        العمولة على رسوم الكشف المحصلة فقط (لا عمولة على العلاج أو الأقساط) وبعد حضور المريض أو إنهاء زيارة — الإسناد أو الحجز وحده لا يُحتسب، والمرضى المباشرون (Walk-In) بلا عمولة،
        وبالنسبة السارية وقت التحصيل. «أساس العمولة» = رسوم الكشف المحصلة في الفترة من مرضى الليدز ولو على كشف أقدم؛ جدول «المستحقات» أسفله يعرض مستحقات الفترة نفسها وما حُصّل عليها. أعداد الليدز حتى اليوم.
      </p>
    </div>
  );
}

/** A clinic-local date range (default: the first of this month → today), turned into the API's [from, to) instants. */
function useRange() {
  const { me } = useAuth();
  const zone = me?.clinicTimezone;
  const today = clinicToday(zone);
  const [from, setFrom] = useState(today.slice(0, 8) + '01');
  const [to, setTo] = useState(today);
  const query = `from=${encodeURIComponent(clinicDayStartIso(from, zone))}&to=${encodeURIComponent(clinicDayStartIso(addDays(to, 1), zone))}`;
  return { from, setFrom, to, setTo, query };
}

function RangeFields({ range }: { range: ReturnType<typeof useRange> }) {
  return (
    <>
      <label className="field">
        <span>من</span>
        <DatePicker value={range.from} onChange={(d) => d && range.setFrom(d)} max={range.to} clearable={false} ariaLabel="من تاريخ" />
      </label>
      <label className="field">
        <span>إلى</span>
        <DatePicker value={range.to} onChange={(d) => d && range.setTo(d)} min={range.from} clearable={false} ariaLabel="إلى تاريخ" />
      </label>
    </>
  );
}

function SearchField({ value, onChange }: { value: string; onChange: (value: string) => void }) {
  return (
    <label className="field filter-search">
      <span>بحث</span>
      <span className="sheet-search">
        <Icon name="search" size={18} />
        <input type="search" value={value} onChange={(e) => onChange(e.target.value)} placeholder="اسم المريض أو الكود" />
      </span>
    </label>
  );
}

/** True for "0", "0.00", "-0.00" (decimal text, never parsed to a float). */
const isZeroMoney = (value: string) => /^-?0+(\.0+)?$/.test(value);

const matches = (p: { fullName: string; patientCode?: string }, q: string) =>
  !q.trim() || p.fullName.includes(q.trim()) || (p.patientCode ?? '').toLowerCase().includes(q.trim().toLowerCase());

function Charges({ range, scope }: TabProps) {
  const { me } = useAuth();
  const [openOnly, setOpenOnly] = useState(false);
  const [q, setQ] = useState('');
  const { data, error, reload } = useLoad<ManagerCharge[]>(
    withScope(`/api/manager/finance/charges?${range.query}${openOnly ? '&openOnly=true' : ''}`, scope, 'charges'));
  useLiveReload(() => void reload());
  const [fixedLabCase, setFixedLabCase] = useState<string | null>(null);
  const rows = data?.filter((c) => matches(c.patient, q)) ?? [];
  return (
    <div className="card finance-card">
      <div className="filter-bar">
        <SearchField value={q} onChange={setQ} />
        <label className="checkbox filter-check">
          <input type="checkbox" checked={openOnly} onChange={(e) => setOpenOnly(e.target.checked)} /> المتبقي فقط
        </label>
      </div>
      {error ? <LoadError error={error} /> : !data ? <Loading /> : (
        <>
          <div className="sheet-figures" role="list">
            <Figure label="عدد البنود" value={String(rows.length)} />
            <Figure label="المستحق" value={`${formatMoney(sumMoney(rows.map((c) => c.billed)))} ج.م`} />
            <Figure label="المحصل" value={`${formatMoney(sumMoney(rows.map((c) => c.collected)))} ج.م`} />
            <Figure label="المتبقي" value={`${formatMoney(sumMoney(rows.map((c) => c.outstanding)))} ج.م`} warn />
          </div>
          {rows.length === 0 ? (
            <EmptyState title="لا توجد مستحقات في هذه الفترة" hint="غيّر الفترة أو «عرض الحسابات حسب»." icon="coins" />
          ) : (
            <div className="table-scroll">
              <table className="finance-table">
                <thead>
                  <tr>
                    <th>المريض</th>
                    <th>البند</th>
                    <th>الطبيب المنفذ</th>
                    <th className="num">النسبة</th>
                    <th>المعمل</th>
                    <th>التاريخ</th>
                    <th className="num">المستحق</th>
                    <th className="num">المحصل</th>
                    <th className="num">المتبقي</th>
                    <th className="num">الخصم</th>
                    <th className="num">للطبيب: مستحق / معترف / معلق</th>
                    <th className="actions-head">إجراءات</th>
                  </tr>
                </thead>
                <tbody>
                  {rows.map((c) => (
                    <tr key={c.id}>
                      <td data-label="المريض">
                        <Link to={`/patients/${c.patient.id}`}>{c.patient.fullName}</Link>
                      </td>
                      <td data-label="البند">
                        {c.kind === 'Consultation' ? 'كشف' : c.procedureName}
                        {c.isOrtho && ' (تقويم)'}
                      </td>
                      <td data-label="الطبيب المنفذ">{c.performingDoctor?.name ?? '—'}</td>
                      <td data-label="النسبة" className="num">{c.doctorPercentageSnapshot ? `${c.doctorPercentageSnapshot}%` : '—'}</td>
                      <td data-label="المعمل">{c.labModel ? labModelLabels[c.labModel] : '—'}</td>
                      <td data-label="التاريخ" className="nowrap">{formatClinicDateTime(c.chargedAt, me?.clinicTimezone)}</td>
                      <td data-label="المستحق" className="num">{formatMoney(c.billed)}</td>
                      <td data-label="المحصل" className="num">{formatMoney(c.collected)}</td>
                      <td data-label="المتبقي" className="num">{formatMoney(c.outstanding)}</td>
                      <td data-label="الخصم" className="num">
                        {formatMoney(c.discount)}
                        {c.discountSetByRole && <small className="row-note">{roleLabelsAr[c.discountSetByRole] ?? c.discountSetByRole}</small>}
                      </td>
                      <td data-label="للطبيب" className="num nowrap">
                        {formatMoney(c.doctorEntitled)} / {formatMoney(c.doctorRecognized)} / {formatMoney(c.pendingEntitlement)}
                      </td>
                      <td className="actions">
                        {c.labModel === 'Fixed' && c.treatmentCaseId && (
                          <button type="button" className="link" onClick={() => setFixedLabCase(c.treatmentCaseId)}>
                            مصاريف المعمل
                          </button>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </>
      )}
      {fixedLabCase && <FixedLabRevisionDialog caseId={fixedLabCase} onClose={() => setFixedLabCase(null)} onRevised={() => void reload()} />}
    </div>
  );
}

function Figure({ label, value, warn = false }: { label: string; value: string; warn?: boolean }) {
  return (
    <span role="listitem" className={`figure${warn ? ' warn' : ''}`}>
      <small>{label}</small>
      <strong>{value}</strong>
    </span>
  );
}

/**
 * Payments of the dates. «حسب الدكتور»: the payments with a part allocated to that Doctor's work, and that part («منها لأعمال الطبيب») —
 * the rest of such a payment may cover another Doctor's work or go to Patient Credit. «حسب السيلز»: the payments of that employee's Lead
 * patients.
 */
function Payments({ range, scope }: TabProps) {
  const { me } = useAuth();
  const [q, setQ] = useState('');
  const { data, error, reload } = useLoad<ManagerPayment[]>(withScope(`/api/manager/finance/payments?${range.query}`, scope, 'payments'));
  useLiveReload(() => void reload());
  const rows = data?.filter((p) => matches(p.patient, q)) ?? [];
  const byMethod = (method: string) => sumMoney(rows.filter((p) => p.method === method).map((p) => p.amount));
  const forDoctor = scope.view === 'doctor';
  return (
    <div className="card finance-card">
      <div className="filter-bar">
        <SearchField value={q} onChange={setQ} />
      </div>
      <p className="hint">التصحيحات (إلغاء / استرداد / إعادة توزيع / استبدال) تتم من صفحة المريض؛ المبالغ السالبة مردودات أو إلغاءات.</p>
      {error ? <LoadError error={error} /> : !data ? <Loading /> : (
        <>
          <div className="sheet-figures" role="list">
            <Figure label="الإجمالي" value={`${formatMoney(sumMoney(rows.map((p) => p.amount)))} ج.م`} />
            <Figure label="نقدي" value={`${formatMoney(byMethod('Cash'))} ج.م`} />
            <Figure label="إنستاباي" value={`${formatMoney(byMethod('InstaPay'))} ج.م`} />
            <Figure label="فيزا" value={`${formatMoney(byMethod('Visa'))} ج.م`} />
            {forDoctor && <Figure label="منها لأعمال الطبيب" value={`${formatMoney(sumMoney(rows.map((p) => p.doctorAllocated ?? '0')))} ج.م`} />}
          </div>
          {rows.length === 0 ? (
            <EmptyState title="لا توجد مدفوعات في هذه الفترة" icon="wallet" />
          ) : (
            <div className="table-scroll">
              <table className="finance-table">
                <thead>
                  <tr>
                    <th>التاريخ</th>
                    <th>المريض</th>
                    <th>النوع</th>
                    <th>الوسيلة</th>
                    <th className="num">المبلغ</th>
                    {forDoctor && <th className="num">منها لأعمال الطبيب</th>}
                    <th className="num">إلى الرصيد الدائن</th>
                  </tr>
                </thead>
                <tbody>
                  {rows.map((p) => (
                    <tr key={p.id}>
                      <td data-label="التاريخ" className="nowrap">{formatClinicDateTime(p.paidAt, me?.clinicTimezone)}</td>
                      <td data-label="المريض">
                        <Link to={`/patients/${p.patient.id}`}>{p.patient.fullName}</Link>
                      </td>
                      <td data-label="النوع">{paymentKindLabels[p.kind] ?? p.kind}</td>
                      <td data-label="الوسيلة">{paymentMethodLabels[p.method] ?? p.method}</td>
                      <td data-label="المبلغ" className="num">{formatMoney(p.amount)}</td>
                      {forDoctor && <td data-label="منها لأعمال الطبيب" className="num">{formatMoney(p.doctorAllocated ?? '0')}</td>}
                      <td data-label="إلى الرصيد الدائن" className="num">{formatMoney(p.creditAmount)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </>
      )}
    </div>
  );
}

function Credit({ scope }: TabProps) {
  const { data, error, reload } = useLoad<PatientCreditBalance[]>(withScope('/api/manager/finance/credit', scope, 'credit'));
  useLiveReload(() => void reload());
  return (
    <div className="card finance-card">
      <p className="hint">الرصيد الدائن ليس إيراداً حتى يُستخدم على مستحق.</p>
      {error ? <LoadError error={error} /> : !data ? <Loading /> : data.length === 0 ? (
        <EmptyState title="لا توجد أرصدة دائنة" icon="wallet" />
      ) : (
        <div className="table-scroll">
          <table className="finance-table">
            <thead>
              <tr>
                <th>المريض</th>
                <th className="num">الرصيد الدائن</th>
              </tr>
            </thead>
            <tbody>
              {data.map((c) => (
                <tr key={c.patient.id}>
                  <td data-label="المريض">
                    <Link to={`/patients/${c.patient.id}`}>{c.patient.fullName}</Link>
                  </td>
                  <td data-label="الرصيد الدائن" className="num">{formatMoney(c.creditBalance)}</td>
                </tr>
              ))}
            </tbody>
            <tfoot>
              <tr>
                <th>الإجمالي ({data.length})</th>
                <th className="num">{formatMoney(sumMoney(data.map((c) => c.creditBalance)))}</th>
              </tr>
            </tfoot>
          </table>
        </div>
      )}
    </div>
  );
}

function Pending({ scope }: TabProps) {
  const { data, error, reload } = useLoad<PendingEntitlement[]>(withScope('/api/manager/finance/pending-entitlements', scope, 'pending'));
  useLiveReload(() => void reload());
  return (
    <div className="card finance-card">
      <p className="hint">مستحقات معلقة بسبب أولوية تغطية المعمل الثابت؛ ليست خصماً ولا ربحاً.</p>
      {error ? <LoadError error={error} /> : !data ? <Loading /> : data.length === 0 ? (
        <EmptyState title="لا توجد مستحقات معلقة" icon="check" />
      ) : (
        <div className="table-scroll">
          <table className="finance-table">
            <thead>
              <tr>
                <th>الطبيب</th>
                <th>المريض</th>
                <th>الإجراء</th>
                <th className="num">المستحق</th>
                <th className="num">المعترف به</th>
                <th className="num">معلق</th>
              </tr>
            </thead>
            <tbody>
              {data.map((p) => (
                <tr key={p.chargeId}>
                  <td data-label="الطبيب">{p.doctor.name}</td>
                  <td data-label="المريض">{p.patient.fullName}</td>
                  <td data-label="الإجراء">{p.procedureName}</td>
                  <td data-label="المستحق" className="num">{formatMoney(p.entitled)}</td>
                  <td data-label="المعترف به" className="num">{formatMoney(p.recognized)}</td>
                  <td data-label="معلق" className="num">{formatMoney(p.pending)}</td>
                </tr>
              ))}
            </tbody>
            <tfoot>
              <tr>
                <th colSpan={5}>إجمالي المعلق</th>
                <th className="num">{formatMoney(sumMoney(data.map((p) => p.pending)))}</th>
              </tr>
            </tfoot>
          </table>
        </div>
      )}
    </div>
  );
}

/** Owner decision 2026-10-31: every prosthetic installment plan (Doctor's months over the patient total), overdue first. */
function InstallmentPlansOverview({ scope }: TabProps) {
  const { data, error, reload } = useLoad<ManagerInstallmentPlan[]>(withScope('/api/manager/installment-plans', scope, 'plans'));
  useLiveReload(() => void reload());
  return (
    <div className="card finance-card">
      <p className="hint">خطط تقسيط التركيبات الثابتة والمتحركة. الأقساط مشتقة من المستحق والمحصل على الحالة؛ مصاريف المعمل لا تدخل فيها (تظهر في «مصاريف المعمل»).</p>
      {error ? <LoadError error={error} /> : !data ? <Loading /> : data.length === 0 ? (
        <EmptyState title="لا توجد خطط تقسيط" icon="calendar" />
      ) : (
        <div className="table-scroll">
          <table className="finance-table">
            <thead>
              <tr>
                <th>المريض</th>
                <th>الإجراء</th>
                <th>الطبيب</th>
                <th className="num">الشهور</th>
                <th className="num">القسط الشهري</th>
                <th className="num">الإجمالي</th>
                <th className="num">المحصل</th>
                <th className="num">المتبقي</th>
                <th>القسط القادم</th>
                <th>متأخر</th>
              </tr>
            </thead>
            <tbody>
              {data.map((p) => (
                <tr key={p.plan.treatmentCaseId}>
                  <td data-label="المريض">
                    <Link to={`/patients/${p.patient.id}`}>{p.patient.fullName}</Link>
                  </td>
                  <td data-label="الإجراء">{p.plan.procedureName}</td>
                  <td data-label="الطبيب">{p.plan.treatingDoctor?.name ?? '—'}</td>
                  <td data-label="الشهور" className="num">{p.plan.months}</td>
                  <td data-label="القسط الشهري" className="num">{formatMoney(p.plan.monthlyAmount)}</td>
                  <td data-label="الإجمالي" className="num">{formatMoney(p.plan.total)}</td>
                  <td data-label="المحصل" className="num">{formatMoney(p.plan.collected)}</td>
                  <td data-label="المتبقي" className="num">{formatMoney(p.plan.outstanding)}</td>
                  <td data-label="القسط القادم">{p.nextDueDate ? `${formatFullDate(p.nextDueDate)} — ${formatMoney(p.nextDueAmount)}` : 'مسدد'}</td>
                  <td data-label="متأخر">{p.overdueCount > 0 ? <span className="badge tone-danger">{p.overdueCount}</span> : '—'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}

/** FR-LAB-001: effective-dated; a change applies to collections from now on, history is never recalculated. */
function LabPercentageCard() {
  const { data, error, reload } = useLoad<LabPercentage>('/api/manager/settings/lab-percentage');
  const [percentage, setPercentage] = useState('');
  const [reason, setReason] = useState('');
  const [saveError, setSaveError] = useState<unknown>(null);

  async function save() {
    setSaveError(null);
    try {
      await api.put('/api/manager/settings/lab-percentage', { percentage: isDecimalText(percentage) ? toTwoDecimals(percentage) : percentage, reason: reason || null });
      setPercentage('');
      setReason('');
      await reload();
    } catch (e) {
      setSaveError(e);
    }
  }

  return (
    <div className="card">
      <h2>نسبة المعمل العام</h2>
      <ErrorBanner error={error ?? saveError} />
      <p>النسبة الحالية: {data?.current ? `${data.current}%` : 'غير مضبوطة'}</p>
      <input placeholder="النسبة الجديدة %" value={percentage} onChange={(e) => setPercentage(e.target.value)} />
      <input placeholder="السبب" value={reason} onChange={(e) => setReason(e.target.value)} />
      <button type="button" disabled={!percentage} onClick={() => void save()}>
        حفظ (يسري على التحصيلات القادمة فقط)
      </button>
      <ul>
        {data?.history.map((h) => (
          <li key={h.id}>
            {h.percentage}% من {h.effectiveFrom.slice(0, 16).replace('T', ' ')}
            {h.reason ? ` — ${h.reason}` : ''}
          </li>
        ))}
      </ul>
    </div>
  );
}

function PaymentMethodsCard() {
  const { data, error, reload } = useLoad<PaymentMethod[]>('/api/manager/payment-methods');
  const [saveError, setSaveError] = useState<unknown>(null);
  return (
    <div className="card">
      <h2>وسائل الدفع</h2>
      <ErrorBanner error={error ?? saveError} />
      <table>
        <tbody>
          {data?.map((m) => (
            <tr key={m.code}>
              <td>{m.displayName}</td>
              <td>
                <StatusBadge active={m.isActive} />
              </td>
              <td>
                <button
                  type="button"
                  onClick={() =>
                    void api
                      .put(`/api/manager/payment-methods/${m.code}`, { isActive: !m.isActive }, m.version)
                      .then(() => reload(), setSaveError)
                  }
                >
                  {m.isActive ? 'إيقاف' : 'تفعيل'}
                </button>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
