import { useEffect, useState } from 'react';
import { api } from '../api/client';
import { commissionStateLabels, type CommissionEligibility, type CommissionState } from '../api/operations';
import type { FinancialReport, ReportLine } from '../api/task4';
import { useAuth } from '../auth/AuthContext';
import { ErrorBanner } from '../components/Form';
import { Badge, Section, type Tone, PageHeader } from '../components/ui';
import { DatePicker } from '../components/ui/DatePicker';
import { formatMoney } from '../lib/decimal';
import { formatClinicDateTime } from '../lib/time';
import { useLoad } from '../lib/useLoad';
import { addDays, clinicToday } from '../lib/time';

type ReportName = 'financial' | 'doctor-performance' | 'sales-performance' | 'orthodontic-receivables' | 'expenses' | 'attendance';

const reportLabels: Record<ReportName, string> = {
  financial: 'التقرير المالي',
  'doctor-performance': 'أداء الأطباء',
  'sales-performance': 'أداء المبيعات',
  'orthodontic-receivables': 'مستحقات التقويم',
  expenses: 'المصروفات',
  attendance: 'الحضور والوقت الإضافي',
};

/** Arabic column labels for the generic table renderer (unknown keys are hidden; ids are never shown). */
const columnLabels: Record<string, string> = {
  doctorName: 'الطبيب', isActive: 'نشط', charges: 'عدد البنود', billed: 'المستحق', collected: 'المحصل', entitlement: 'الاستحقاق',
  recognizedShare: 'الحصة المعترف بها', pendingEntitlement: 'معلق', labAmount: 'المعمل', clinicShare: 'حصة العيادة', name: 'الموظف',
  leadSourcedCollected: 'رسوم الكشف المحصلة من العملاء المحتملين', commissionAccrued: 'العمولة المستحقة', notAccruedInactive: 'غير مستحقة — غير نشط',
  awaitingArrival: 'بانتظار حضور المريض',
  patientCode: 'كود المريض', patientName: 'المريض', effectiveTotal: 'الإجمالي الفعلي', outstanding: 'المتبقي', overdueAmount: 'المتأخر',
  overdueCount: 'أقساط متأخرة', nextDueDate: 'القسط القادم', nextDueAmount: 'قيمة القسط القادم', expenseDate: 'التاريخ', category: 'الفئة',
  description: 'الوصف', amount: 'المبلغ', paymentMethodCode: 'الوسيلة', createdByRole: 'أنشأه', personKind: 'النوع', month: 'الشهر', present: 'حاضر',
  late: 'متأخر', absent: 'غائب', approvedOvertimeHours: 'ساعات إضافية معتمدة', approvedOvertimeAmount: 'قيمة الإضافي',
};

/**
 * FR-REPORT-002..008 (Manager only). Daily / weekly / monthly / custom ranges; a payroll month is included only when the range
 * fully contains it (no proration). CSV export streams from the API; PDF uses the browser's print of this page.
 */
export function ReportsPage() {
  const { me } = useAuth();
  const today = clinicToday(me?.clinicTimezone);
  const [name, setName] = useState<ReportName>('financial');
  const [from, setFrom] = useState(today.slice(0, 8) + '01');
  const [to, setTo] = useState(today);
  const [data, setData] = useState<unknown>(null);
  const [error, setError] = useState<unknown>(null);
  const query = `from=${from}&to=${to}`;

  useEffect(() => {
    // A slower answer for a report or range that is no longer selected is ignored (it must never fill the current report).
    let current = true;
    setData(null);
    setError(null);
    api.get(`/api/manager/reports/${name}?${query}`).then((d) => current && setData(d), (e) => current && setError(e));
    return () => {
      current = false;
    };
  }, [name, query]);

  function preset(kind: 'day' | 'week' | 'month') {
    if (kind === 'day') {
      setFrom(today);
      setTo(today);
    } else if (kind === 'week') {
      setFrom(addDays(today, -6));
      setTo(today);
    } else {
      setFrom(today.slice(0, 8) + '01');
      setTo(today);
    }
  }

  return (
    <section>
      <PageHeader title="التقارير" lead="التقارير المالية والتشغيلية لفترة تختارها، مع التصدير والطباعة." />
      <div className="inline">
        <select value={name} onChange={(e) => setName(e.target.value as ReportName)}>
          {Object.entries(reportLabels).map(([k, label]) => (
            <option key={k} value={k}>
              {label}
            </option>
          ))}
        </select>
        <button type="button" onClick={() => preset('day')}>يومي</button>
        <button type="button" onClick={() => preset('week')}>أسبوعي</button>
        <button type="button" onClick={() => preset('month')}>شهري</button>
        <DatePicker value={from} onChange={(d) => d && setFrom(d)} max={to} clearable={false} ariaLabel="من تاريخ" />
        <DatePicker value={to} onChange={(d) => d && setTo(d)} min={from} clearable={false} ariaLabel="إلى تاريخ" />
        <button type="button" onClick={() => void api.download(`/api/manager/reports/${name}/export?${query}`, `${name}_${from}_${to}.csv`).catch(setError)}>
          تصدير CSV
        </button>
        <button type="button" onClick={() => window.print()}>
          طباعة / PDF
        </button>
      </div>
      <ErrorBanner error={error} />
      {data !== null && (name === 'financial' ? <Financial report={data as FinancialReport} /> : <Generic data={data} />)}
      {name === 'sales-performance' && <CommissionEligibilityAudit />}
    </section>
  );
}

const stateTones: Record<CommissionState, Tone> = {
  LeadNeverArrived: 'neutral', ConfirmedNeverArrived: 'warning', ArrivedNoCollection: 'info', ArrivedEligible: 'success',
};

/**
 * Owner decision 2026-11-13: Sales commission needs the patient to have really come to the clinic (a recorded arrival or a finalized
 * Visit). This audit shows, for every Lead and Lead-sourced patient, where they stand — so the Manager sees why money does or does not
 * earn commission. Direct / Walk-In patients never do.
 */
function CommissionEligibilityAudit() {
  const { me } = useAuth();
  const { data, error } = useLoad<CommissionEligibility>('/api/manager/reports/commission-eligibility');
  const [state, setState] = useState<CommissionState | 'all'>('all');
  const rows = data?.rows.filter((r) => state === 'all' || r.state === state) ?? [];
  return (
    <Section title="أهلية العمولة (الحضور الفعلي)" sub="العمولة على رسوم الكشف المحصلة فقط، ولا تُستحق على عميل محتمل إلا بعد حضوره إلى العيادة؛ الحجز أو التأكيد وحده لا يكفي.">
      <ErrorBanner error={error} />
      {data && (
        <>
          <div className="chips filter-chips">
            <button type="button" className={`chip${state === 'all' ? ' selected' : ''}`} onClick={() => setState('all')}>الكل</button>
            {(Object.keys(commissionStateLabels) as CommissionState[]).map((s) => (
              <button key={s} type="button" className={`chip${state === s ? ' selected' : ''}`} onClick={() => setState(s)}>
                {commissionStateLabels[s]}
                <span className="chip-count">{data.byState.find((b) => b.key === s)?.count ?? 0}</span>
              </button>
            ))}
          </div>
          <p className="hint">
            المرضى المباشرون (Walk-In): {data.walkInPatients} — المحصل منهم {formatMoney(data.walkInCollected)} ج.م — لا عمولة عليهم.
          </p>
          <div className="table-scroll">
            <table>
              <thead>
                <tr>
                  <th>العميل / المريض</th>
                  <th>الهاتف</th>
                  <th>موظف المبيعات الأصلي</th>
                  <th>الحالة</th>
                  <th>أول حضور</th>
                  <th className="num">المحصل</th>
                </tr>
              </thead>
              <tbody>
                {rows.map((r) => (
                  <tr key={`${r.kind}-${r.id}`}>
                    <td>{r.patientCode ? `${r.patientCode} — ` : ''}{r.name ?? 'بدون اسم بعد'}</td>
                    <td className="ltr phone-number">{r.phone ?? '—'}</td>
                    <td>{r.salesName ?? '—'}</td>
                    <td><Badge tone={stateTones[r.state]}>{commissionStateLabels[r.state]}</Badge></td>
                    <td>{r.firstPresenceAt ? formatClinicDateTime(r.firstPresenceAt, me?.clinicTimezone) : '—'}</td>
                    <td className="num">{formatMoney(r.collected)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </>
      )}
    </Section>
  );
}

/**
 * One block of report lines, amounts grouped by thousands (the server's values, never recomputed). Owner decision 2026-11-21 (Manager
 * review): a long list folds its zero lines away («إظهار البنود الصفرية») so the figures that matter are read first; totals always show.
 */
function Lines({ title, lines }: { title: string; lines: ReportLine[] }) {
  const [showZero, setShowZero] = useState(false);
  const zero = (l: ReportLine) => /^-?0+(\.0+)?$/.test(String(l.amount).trim()) && !l.key.toLowerCase().includes('total');
  const foldable = lines.length > 8 && lines.some(zero);
  const shown = foldable && !showZero ? lines.filter((l) => !zero(l)) : lines;
  return (
    <section className="report-block">
      <h3>{title}</h3>
      <table className="report-lines">
        <tbody>
          {shown.map((l) => (
            <tr key={l.key} className={l.key.toLowerCase().includes('total') ? 'total' : undefined}>
              <td>{l.label}</td>
              <td className="num">{formatMoney(String(l.amount))}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {foldable && (
        <button type="button" className="link" onClick={() => setShowZero(!showZero)}>
          {showZero ? 'إخفاء البنود الصفرية' : `إظهار البنود الصفرية (${lines.length - shown.length})`}
        </button>
      )}
    </section>
  );
}

function Financial({ report: r }: { report: FinancialReport }) {
  return (
    <div className="card">
      <Lines title="الإيرادات" lines={r.revenue} />
      <Lines title="التعويضات" lines={r.compensation} />
      <Lines title="المصروفات" lines={r.expenses} />
      <h3 className="report-result">النتيجة التشغيلية التقديرية للعيادة: {formatMoney(String(r.estimatedOperatingResult))} ج.م</h3>
      <p className="hint">مؤشر تشغيلي وليس ربحاً محاسبياً؛ رواتب الأطباء لا تُخصم مرة أخرى.</p>
      <Lines title="مذكرة" lines={r.memo} />
      <Lines title="المقبوضات حسب الوسيلة" lines={r.cashByMethod} />
      <p>شهور الرواتب المشمولة: {r.includedPayrollMonths.length ? r.includedPayrollMonths.map((m) => m.slice(0, 7)).join('، ') : 'لا يوجد شهر كامل في الفترة'}</p>
      {r.payrollsNotYetFinalized.length > 0 && (
        <p>
          كشوف لم تُعتمد بعد: {r.payrollsNotYetFinalized.map((n) => `${n.personName} (${n.periodStart.slice(0, 7)})`).join('، ')}
        </p>
      )}
    </div>
  );
}

function Generic({ data }: { data: unknown }) {
  const rows = (Array.isArray(data) ? data : ((data as { employees?: unknown[]; rows?: unknown[] }).employees ?? (data as { rows?: unknown[] }).rows ?? [])) as Record<
    string,
    unknown
  >[];
  const extra = !Array.isArray(data) ? (data as Record<string, unknown>) : null;
  const columns = rows.length > 0 ? Object.keys(rows[0]!).filter((k) => columnLabels[k]) : [];
  return (
    <div className="card">
      {extra && 'walkInCollected' in extra && (
        <p>
          المرضى المباشرون (Walk-In): رسوم الكشف المحصلة {String(extra.walkInCollected)} — العمولة {String(extra.walkInCommission)}
        </p>
      )}
      {extra && 'byCategory' in extra && <Lines title="حسب الفئة" lines={extra.byCategory as ReportLine[]} />}
      <table>
        <thead>
          <tr>
            {columns.map((c) => (
              <th key={c}>{columnLabels[c]}</th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rows.map((row, i) => (
            <tr key={i}>
              {columns.map((c) => (
                <td key={c}>{typeof row[c] === 'boolean' ? (row[c] ? 'نعم' : 'لا') : String(row[c] ?? '—')}</td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
