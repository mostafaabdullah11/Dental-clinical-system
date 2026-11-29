import { useState } from 'react';
import { Link } from 'react-router-dom';
import type { Lead, LeadsSummary } from '../api/crm';
import type { DailySheet } from '../api/operations';
import type { SalesAppointment, SalesDoctorLookupItem } from '../api/task3';
import type { PagedResult } from '../api/types';
import { useAuth } from '../auth/AuthContext';
import { ContactLinks, FollowUpChip, OutcomeBadge } from '../components/leads/LeadPanel';
import { DailySheetPanel } from '../components/operations/DailySheetView';
import { HomeDailySheet } from '../components/operations/HomeDailySheet';
import { DayNav } from '../components/operations/DayNav';
import { DoctorBoards } from '../components/operations/DoctorBoards';
import { EmptyState, LoadError, Loading, PageHeader, Section, StatCard } from '../components/ui';
import { Icon } from '../components/ui/Icon';
import { formatDisplayDate, shiftDays, weekdayName } from '../lib/calendar';
import { formatMoney } from '../lib/decimal';
import { hasLeadName, leadDisplayName } from '../lib/leads';
import { dayCounts } from '../lib/schedule';
import { clinicDayStartIso, clinicToday } from '../lib/time';
import { useLoad } from '../lib/useLoad';
import { useLiveReload } from '../live/LiveReload';

/**
 * «إدارة اليوم» (Owner decision 2026-11-13): the Sales / Reception day on one page — the figures that matter, today's Lead
 * follow-ups, every Doctor's appointments with confirm / arrival, the Daily Sheet and the day's money. Every section reads the existing
 * APIs (no second copy of any data); the page refreshes itself, so it can stay open all day.
 */
export function TodayPage() {
  const { me, can } = useAuth();
  const zone = me?.clinicTimezone;
  const today = clinicToday(zone);
  const [day, setDay] = useState(today);
  const from = clinicDayStartIso(day, zone);
  const to = clinicDayStartIso(shiftDays(day, 1), zone);
  const appointments = useLoad<SalesAppointment[]>(`/api/sales/appointments?from=${encodeURIComponent(from)}&to=${encodeURIComponent(to)}`);
  const doctors = useLoad<SalesDoctorLookupItem[]>('/api/sales/doctors');
  const sheet = useLoad<DailySheet>(`/api/sales/daily-sheet?date=${day}`);
  const ownLeads = can('Crm.Leads.ViewOwn');
  const leads = useLoad<PagedResult<Lead>>(ownLeads ? '/api/sales/leads/my?followUp=due&pageSize=8' : null);
  const leadSummary = useLoad<LeadsSummary>(ownLeads ? '/api/sales/leads/my/summary' : null);

  const reloadAll = () => {
    void appointments.reload();
    void sheet.reload();
    if (ownLeads) {
      void leads.reload();
      void leadSummary.reload();
    }
  };
  useLiveReload(reloadAll);

  const counts = appointments.data ? dayCounts(appointments.data) : null;
  const isToday = day === today;

  return (
    <div className="today-page">
      <PageHeader title="إدارة اليوم" lead={`${weekdayName(day)} ${formatDisplayDate(day)} — المتابعات والمواعيد والحضور وشيت اليوم في مكان واحد.`}
        actions={<DayNav day={day} onDay={setDay} />} />

      <nav className="section-nav" aria-label="أقسام الصفحة">
        <a href="#overview">نظرة عامة</a>
        {ownLeads && <a href="#follow-ups">متابعات اليوم</a>}
        <a href="#doctors">مواعيد الأطباء</a>
        <a href="#sheet">شيت اليوم</a>
      </nav>

      <div id="overview" className="grid cols-5 today-kpis">
        {ownLeads && (
          <StatCard label="متابعات اليوم" value={leadSummary.data ? leadSummary.data.dueToday + leadSummary.data.overdue : '…'} icon="phone" to="/leads?filter=due"
            hint={leadSummary.data?.overdue ? `منها ${leadSummary.data.overdue} متأخرة` : undefined} tone={leadSummary.data?.overdue ? 'warning' : undefined} />
        )}
        <StatCard label="مواعيد مؤكدة" value={counts?.confirmed ?? '…'} icon="calendarCheck" to="#doctors" />
        <StatCard label="وصلوا" value={counts?.arrived ?? '…'} icon="userCheck" to="#doctors" hint={counts?.waiting ? `${counts.waiting} في الانتظار الآن` : undefined} />
        <StatCard label="تم الكشف" value={counts?.completed ?? '…'} icon="check" to="#sheet" tone="success" />
        <StatCard label="المحصّل" value={sheet.data ? formatMoney(sheet.data.summary.totalIncome) : '…'} unit="ج.م" icon="coins" to="#sheet" />
      </div>

      {ownLeads && (
        <div id="follow-ups">
          <Section title="متابعات اليوم" sub="العملاء المطلوب الاتصال بهم اليوم والمتأخرون"
            actions={<Link to="/leads?filter=due" className="button secondary">كل العملاء</Link>}>
            {leads.error ? <LoadError error={leads.error} /> : null}
            {!leads.data && !leads.error && <Loading />}
            {leads.data && leads.data.items.length === 0 && <EmptyState title="لا متابعات اليوم" hint="أحسنت — لا يوجد عملاء متأخرون." icon="calendarCheck" />}
            {leads.data && leads.data.items.length > 0 && (
              <ul className="due-leads">
                {leads.data.items.map((lead) => (
                  <li key={lead.id}>
                    <Link to={`/leads?filter=due&lead=${lead.id}`} className={`due-lead-name${hasLeadName(lead) ? '' : ' unnamed'}`}>{leadDisplayName(lead)}</Link>
                    <span className="ltr phone-number">{lead.phone ?? '—'}</span>
                    <OutcomeBadge outcome={lead.lastContactOutcome} />
                    <FollowUpChip date={lead.nextFollowUpDate} />
                    <ContactLinks phone={lead.phone} compact />
                  </li>
                ))}
              </ul>
            )}
          </Section>
        </div>
      )}

      <div id="doctors">
        <Section title="مواعيد الأطباء" sub={isToday ? 'سجّل الحضور عند وصول المريض فعلاً؛ يظهر عندها في قائمة انتظار طبيبه.' : 'مواعيد اليوم المختار.'}
          actions={can('Scheduling.Appointments.Book') ? <Link to="/appointments" className="button secondary"><Icon name="plus" size={16} /> حجز موعد</Link> : undefined}>
          {appointments.error || doctors.error ? <LoadError error={appointments.error ?? doctors.error} /> : null}
          {(!appointments.data || !doctors.data) && !appointments.error && !doctors.error && <Loading />}
          {appointments.data && doctors.data && (
            <DoctorBoards appointments={appointments.data} doctors={doctors.data} isToday={isToday} onChanged={reloadAll} />
          )}
        </Section>
      </div>

      <div id="sheet">
        <Section title="شيت اليوم" sub="يُملأ تلقائياً: المواعيد المؤكدة، الحضور، العلاج بعد إنهاء الزيارة، والمدفوعات فور تسجيلها.">
          {sheet.error ? <LoadError error={sheet.error} /> : <DailySheetPanel sheet={sheet.data} day={day} onDay={setDay} onChanged={reloadAll} />}
        </Section>
      </div>
    </div>
  );
}

/**
 * The Manager's «شيت اليوم» (Owner decision 2026-11-21, Sales / Manager unification): the very component of the Sales / Reception home —
 * «الديلي شيت» (doctor red rows, payments, «+ تسجيل مصروف») and «مواعيد الأطباء اليوم», one table per Doctor — on the same records.
 */
export function DailySheetPage() {
  return (
    <>
      <PageHeader title="شيت اليوم" lead="نفس الديلي شيت وجداول مواعيد الأطباء التي يعمل بها الاستقبال — نفس السجلات، تتحدث تلقائياً." />
      <HomeDailySheet />
    </>
  );
}
