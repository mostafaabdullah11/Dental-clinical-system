import { useEffect, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { api } from '../api/client';
import { leadStatuses, leadStatusLabels, type Lead, type LeadsSummary, type LeadStatus } from '../api/crm';
import type { ManagerSalesEmployee, PagedResult } from '../api/types';
import { useAuth } from '../auth/AuthContext';
import { ErrorBanner, Field } from '../components/Form';
import { CreateLeadDialog } from '../components/leads/CreateLeadDialog';
import { FollowUpChip, LeadPanel, OutcomeBadge } from '../components/leads/LeadPanel';
import { MonthDayNav } from '../components/leads/MonthDayNav';
import { SalesEmployeePicker } from '../components/SalesEmployeePicker';
import { Badge, EmptyState, LoadError, Loading, PageHeader } from '../components/ui';
import { Icon } from '../components/ui/Icon';
import { monthOf, outsideRange, rangeLabel, registrationRange, withRange, type LeadCalendar } from '../lib/leadCalendar';
import { hasLeadName, leadDisplayName, leadFilterLabels, leadsQuery, type LeadFilter } from '../lib/leads';
import { clinicToday, formatClinicDateTime, isoToClinicLocal } from '../lib/time';
import { useLoad } from '../lib/useLoad';
import { useInboxChanges } from '../live/InboxLive';

const salesFilters: LeadFilter[] = ['all', 'due', 'new', 'Interested', 'InterestedBooked', 'NoAnswer', 'WhatsAppSent', 'NotInterested'];

/**
 * Sales: «عملائي المحتملون» (FR-CRM-002, Owner decision 2026-11-13) — the server scopes the list to the signed-in employee. Search,
 * «متابعات اليوم» and the outcome filters; a row opens the Lead's panel beside the list (name, call / WhatsApp, outcome, follow-up
 * date, history) so a Lead is worked in a few clicks without leaving the page. New Leads assigned by the Moderator appear live.
 * Owner decision 2026-11-15: the table rows carry no call / WhatsApp icons (and no actions column); the phone number stays in its
 * column and the Lead's panel keeps its own call / WhatsApp links.
 * Owner decision 2026-11-21: the list is organised by the month and day each Lead was REGISTERED (clinic time) — a month bar and the
 * month's days with their counts; the follow-up filter and a search look across every month so no due follow-up is hidden.
 * Manager: All Leads with the Unassigned filter and reassignment (FR-CRM-003 / FR-CRM-009), by the same month / day.
 * Owner decision 2026-11-21 (Sales / Manager unification): ONE page for both — the same figures, month / day bar, search, outcome chips,
 * table (no call / WhatsApp icons) and Lead panel. The Manager reads the Manager routes (every employee's Leads, the same filters on the
 * server) and keeps the Manager-only tools: «الموظف المسؤول» (one employee or the unassigned), the responsible / original employee on
 * each row, «إضافة عميل محتمل» and the (re)assignment in the panel. Sales never receives the Manager's routes or tools.
 */
export function LeadsPage() {
  const { me } = useAuth();
  return <LeadsWorkspace manager={me?.role === 'MANAGER'} />;
}

/** Appends one more query parameter (or none). */
const plus = (url: string, extra: string) => (extra ? `${url}${url.includes('?') ? '&' : '?'}${extra}` : url);

function LeadsWorkspace({ manager }: { manager: boolean }) {
  const { me, can } = useAuth();
  const today = clinicToday(me?.clinicTimezone);
  const [params, setParams] = useSearchParams();
  const filter = (params.get('filter') as LeadFilter | null) ?? 'all';
  const selectedId = params.get('lead');
  const month = params.get('month') ?? monthOf(today);
  const day = params.get('day');
  // Manager only: '' = every employee, 'unassigned', or one responsible employee's id.
  const owner = manager ? params.get('owner') ?? '' : '';
  const ownerQuery = !owner ? '' : owner === 'unassigned' ? 'unassigned=true' : `salesEmployeeId=${encodeURIComponent(owner)}`;
  const base = manager ? '/api/manager/leads' : '/api/sales/leads/my';
  const [search, setSearch] = useState('');
  const [query, setQuery] = useState('');
  const [page, setPage] = useState(1);
  // Owner decision 2026-11-27: the chosen month / day limits the list together with the search and the outcome chips (all on the
  // server); only «متابعات اليوم» looks across every month, so a due follow-up is never hidden by the date organisation.
  const ignoreDates = filter === 'due';
  const range = registrationRange(month, day, ignoreDates);
  const list = useLoad<PagedResult<Lead>>(withRange(plus(`${base}?${leadsQuery(filter, query, page)}`, ownerQuery), range));
  const summary = useLoad<LeadsSummary>(plus(`${base}/summary`, ownerQuery));
  const calendar = useLoad<LeadCalendar>(plus(`${base}/calendar?month=${month}`, ownerQuery));
  const employees = useLoad<ManagerSalesEmployee[]>(manager ? '/api/manager/staff/sales-employees' : null);
  const [selected, setSelected] = useState<Lead | null>(null);
  const [creating, setCreating] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  // Never show the previous day's rows while the chosen day loads (useLoad drops late answers for an older URL).
  const current = list.stale ? null : list.data;
  // Only an API process older than the web app ignores the dates; say so rather than presenting its rows as the chosen day.
  const ignoredByServer = !!current && outsideRange(current.items.map((l) => l.createdAt), range, (at) => isoToClinicLocal(at, me?.clinicTimezone).slice(0, 10));
  const rows = ignoredByServer ? null : current;
  const scope = rangeLabel(month, day, ignoreDates);

  useEffect(() => {
    if (!notice) {
      return;
    }
    const timer = window.setTimeout(() => setNotice(null), 8000);
    return () => window.clearTimeout(timer);
  }, [notice]);

  // A Lead assigned / changed by someone else shows up without a refresh.
  useInboxChanges(() => {
    void list.reload();
    void summary.reload();
    void calendar.reload();
  });

  useEffect(() => {
    const timer = window.setTimeout(() => {
      setQuery(search);
      setPage(1);
    }, 300);
    return () => window.clearTimeout(timer);
  }, [search]);

  // Open the Lead named in the URL (a notification link), once its data is known.
  useEffect(() => {
    if (!selectedId) {
      setSelected(null);
      return;
    }
    const inList = list.data?.items.find((l) => l.id === selectedId);
    if (inList) {
      setSelected(inList);
    } else if (selected?.id !== selectedId) {
      api.get<Lead>(`/api/sales/leads/${selectedId}`).then(setSelected, () => setSelected(null));
    }
  }, [selectedId, list.data]);

  /** A new Lead is registered now: show today (its registration day), clear what would hide it, open it for the first contact. */
  function created(lead: Lead) {
    setCreating(false);
    setSearch('');
    setQuery('');
    setNotice(`تم حفظ العميل المحتمل «${hasLeadName(lead) ? leadDisplayName(lead) : lead.phone ?? ''}» — يظهر الآن تحت تاريخ اليوم.`);
    choose({ filter: 'all', month: monthOf(today), day: today, lead: lead.id });
    setSelected(lead);
    void list.reload();
    void summary.reload();
    void calendar.reload();
  }

  function choose(next: Partial<{ filter: LeadFilter; lead: string | null; month: string; day: string | null; owner: string }>) {
    const p = new URLSearchParams(params);
    if (next.owner !== undefined) {
      if (next.owner) {
        p.set('owner', next.owner);
      } else {
        p.delete('owner');
      }
      setPage(1);
    }
    if (next.filter !== undefined) {
      p.set('filter', next.filter);
      setPage(1);
    }
    if (next.month !== undefined) {
      p.set('month', next.month);
      p.delete('day');
      setPage(1);
    }
    if (next.day !== undefined) {
      if (next.day) {
        p.set('day', next.day);
      } else {
        p.delete('day');
      }
      setPage(1);
    }
    if (next.lead !== undefined) {
      if (next.lead) {
        p.set('lead', next.lead);
      } else {
        p.delete('lead');
      }
    }
    setParams(p, { replace: true });
  }

  function changed(lead: Lead) {
    setSelected(lead);
    void list.reload();
    void summary.reload();
    void calendar.reload();
  }

  const s = summary.data;
  // Only «متابعات اليوم» carries a number on its chip: it is the one filter that is not limited to the chosen month / day.
  const counts: Partial<Record<LeadFilter, number>> = s ? { due: s.dueToday + s.overdue } : {};

  return (
    <>
      <PageHeader title={manager ? 'كل العملاء المحتملين' : 'عملائي المحتملون'}
        lead={manager ? 'كل العملاء المحتملين لكل موظفي المبيعات — نفس صفحة المبيعات، مع الإسناد وإعادة الإسناد. اضغط على العميل لفتح بياناته.'
          : 'العملاء الذين تضيفهم أو يسجّلهم الموديريتر ويُسندهم إليك يظهرون هنا فوراً. اضغط على العميل لتسجيل التواصل.'}
        actions={can('Crm.Leads.Create') ? (
          <button type="button" className="lead-add-button" onClick={() => setCreating(true)}>
            <Icon name="plus" size={18} /> إضافة عميل محتمل
          </button>
        ) : undefined} />
      {notice && (
        <div className="ok lead-created-note" role="status">
          {notice}
        </div>
      )}
      {creating && <CreateLeadDialog manager={manager} onClose={() => setCreating(false)} onCreated={created} />}
      {s && (
        <div className="lead-stats" role="list">
          <button type="button" role="listitem" className={`lead-stat${filter === 'due' ? ' active' : ''}`} onClick={() => choose({ filter: 'due' })}>
            <strong>{s.dueToday}</strong>
            <span>متابعات اليوم</span>
          </button>
          <button type="button" role="listitem" className={`lead-stat warn${s.overdue ? '' : ' quiet'}`} onClick={() => choose({ filter: 'due' })}>
            <strong>{s.overdue}</strong>
            <span>متابعات متأخرة</span>
          </button>
          <button type="button" role="listitem" className={`lead-stat${filter === 'new' ? ' active' : ''}`} onClick={() => choose({ filter: 'new' })}>
            <strong>{s.notContacted}</strong>
            <span>لم يتم التواصل</span>
          </button>
          <button type="button" role="listitem" className={`lead-stat${filter === 'all' ? ' active' : ''}`} onClick={() => choose({ filter: 'all' })}>
            <strong>{s.open}</strong>
            <span>مفتوحون من {s.total}</span>
          </button>
        </div>
      )}
      {s && (
        <p className="hint lead-stats-note">{manager ? 'أرقام كل العملاء المحتملين' : 'أرقام كل عملائك المحتملين'} — لا تتغير باليوم أو الشهر المختار.</p>
      )}

      <div className={`leads-workspace${selected ? ' with-panel' : ''}`}>
        <div className="leads-list card">
          <MonthDayNav month={month} day={day} today={today} calendar={calendar.data} calendarError={calendar.error}
            onRetry={() => void calendar.reload()} disabled={ignoreDates}
            note="«متابعات اليوم» تعرض كل المتابعات المستحقة والمتأخرة أياً كان تاريخ تسجيل العميل."
            onMonth={(m) => choose({ month: m })} onDay={(d) => choose({ day: d })} />
          <div className="leads-toolbar">
            {manager && (
              <label className="field lead-owner-filter">
                <span>الموظف المسؤول</span>
                <select value={owner} onChange={(e) => choose({ owner: e.target.value })} aria-label="الموظف المسؤول">
                  <option value="">كل الموظفين</option>
                  <option value="unassigned">غير المسندين</option>
                  {employees.data?.map((e) => (
                    <option key={e.id} value={e.id}>
                      {e.fullName}
                      {!e.isActive && ' (غير نشط)'}
                    </option>
                  ))}
                </select>
              </label>
            )}
            <label className="search-box">
              <Icon name="search" size={18} />
              <input type="search" value={search} onChange={(e) => setSearch(e.target.value)} placeholder="ابحث بالاسم أو رقم الهاتف" aria-label="بحث" />
            </label>
            <div className="chips filter-chips" role="tablist" aria-label="تصفية العملاء">
              {salesFilters.map((f) => (
                <button key={f} type="button" role="tab" aria-selected={filter === f} className={`chip${filter === f ? ' selected' : ''}`}
                  onClick={() => choose({ filter: f })}>
                  {leadFilterLabels[f]}
                  {counts[f] !== undefined && <span className="chip-count">{counts[f]}</span>}
                </button>
              ))}
            </div>
          </div>

          {list.error ? <LoadError error={list.error} /> : null}
          {ignoredByServer && (
            <div className="error" role="alert">
              الخادم لم يطبّق فلتر التاريخ (إصدار أقدم من الواجهة) — لن تُعرض نتائج غير مفلترة. أعد تشغيل الخادم بالإصدار الحالي.
            </div>
          )}
          {!rows && !list.error && !ignoredByServer && <Loading />}
          {rows && (
            <p className="leads-result" role="status" aria-live="polite">
              <strong>{rows.totalCount}</strong> {rows.totalCount === 1 ? 'عميل محتمل' : 'عملاء محتملون'}
              {scope ? ` — سُجّلوا في ${scope}` : ' — كل الشهور'}
              {query.trim() ? ` · بحث: «${query.trim()}»` : ''}
            </p>
          )}
          {rows && rows.items.length === 0 && (
            <div className="leads-empty">
              <EmptyState title={filter === 'due' ? 'لا توجد متابعات اليوم' : day ? 'لا يوجد عملاء محتملون في هذا اليوم' : 'لا يوجد عملاء محتملون في هذا الشهر'}
                hint={query.trim() ? `لا توجد نتائج لـ «${query.trim()}»${scope ? ` في ${scope}` : ''}.` : ignoreDates ? undefined : 'اختر يوماً أو شهراً آخر.'}
                icon="userPlus" />
              {day && !ignoreDates && (
                <button type="button" className="secondary" onClick={() => choose({ day: null })}>
                  عرض كل الشهر
                </button>
              )}
            </div>
          )}
          {rows && rows.items.length > 0 && (
            <div className="table-scroll">
              <table className="leads-table">
                <thead>
                  <tr>
                    <th>العميل</th>
                    <th>الهاتف</th>
                    <th>آخر تواصل</th>
                    <th>المتابعة القادمة</th>
                    <th>الحجز</th>
                    {manager && <th>المسؤول</th>}
                  </tr>
                </thead>
                <tbody>
                  {rows.items.map((lead) => (
                    <tr key={lead.id} className={`${selected?.id === lead.id ? 'selected' : ''}${lead.isOpen ? '' : ' closed'}`}
                      onClick={() => choose({ lead: lead.id })} tabIndex={0}
                      onKeyDown={(e) => { if (e.key === 'Enter') { choose({ lead: lead.id }); } }}>
                      <td data-label="العميل">
                        <strong className={hasLeadName(lead) ? '' : 'unnamed'}>{leadDisplayName(lead)}</strong>
                        {lead.notes && <span className="row-note">{lead.notes}</span>}
                      </td>
                      <td data-label="الهاتف" className="ltr phone-number">{lead.phone ?? '—'}</td>
                      <td data-label="آخر تواصل">
                        <OutcomeBadge outcome={lead.lastContactOutcome} />
                        {lead.lastContactAt && <span className="row-note">{formatClinicDateTime(lead.lastContactAt, undefined)}</span>}
                      </td>
                      <td data-label="المتابعة القادمة"><FollowUpChip date={lead.nextFollowUpDate} /></td>
                      <td data-label="الحجز">
                        {lead.booking ? <Badge tone="info">محجوز</Badge> : lead.convertedPatientId ? <Badge tone="success">مريض</Badge> : <span className="muted">—</span>}
                      </td>
                      {manager && (
                        <td data-label="المسؤول">
                          {lead.responsibleSalesEmployee?.name ?? <Badge tone="warning">غير مسند</Badge>}
                          {lead.originalSalesEmployee.id !== lead.responsibleSalesEmployee?.id && (
                            <span className="row-note">الأصلي: {lead.originalSalesEmployee.name}</span>
                          )}
                        </td>
                      )}
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
          {rows && rows.totalCount > rows.pageSize && (
            <div className="pager">
              <button type="button" className="secondary" disabled={page <= 1} onClick={() => setPage(page - 1)}>السابق</button>
              <span>صفحة {page} من {Math.ceil(rows.totalCount / rows.pageSize)}</span>
              <button type="button" className="secondary" disabled={page * rows.pageSize >= rows.totalCount} onClick={() => setPage(page + 1)}>
                التالي
              </button>
            </div>
          )}
        </div>

        {selected && (
          <aside className="lead-drawer card" aria-label="بيانات العميل">
            <button type="button" className="icon-button drawer-close" aria-label="إغلاق" onClick={() => choose({ lead: null })}>
              <Icon name="close" size={18} />
            </button>
            <LeadPanel lead={selected} onChanged={changed} />
            {manager && (
              <div className="lead-manager-tools">
                <h3>الإسناد (المدير)</h3>
                <p className="hint">
                  المسؤول الحالي: {selected.responsibleSalesEmployee?.name ?? 'غير مسند'} · الأصلي: {selected.originalSalesEmployee.name} ·{' '}
                  {leadStatusLabels[selected.status]}{selected.isOpen ? '' : ' (مغلق)'}
                </p>
                <ReassignLead lead={selected} onDone={(lead) => changed(lead)} />
                <Link to={`/leads/${selected.id}`} className="button ghost">فتح صفحة العميل الكاملة</Link>
              </div>
            )}
          </aside>
        )}
      </div>
    </>
  );
}

function ReassignLead({ lead, onDone }: { lead: Lead; onDone: (lead: Lead) => void }) {
  const [target, setTarget] = useState('');
  const [error, setError] = useState<unknown>(null);

  async function reassign() {
    setError(null);
    try {
      const updated = await api.post<Lead>(`/api/manager/leads/${lead.id}/reassign`, { salesEmployeeId: target }, lead.version);
      setTarget('');
      onDone(updated);
    } catch (e) {
      setError(e);
    }
  }

  return (
    <>
      <SalesEmployeePicker value={target} onChange={setTarget} excludeId={lead.responsibleSalesEmployee?.id} />
      <button type="button" disabled={!target} onClick={() => void reassign()}>
        {lead.responsibleSalesEmployee ? 'إعادة الإسناد' : 'إسناد'}
      </button>
      <ErrorBanner error={error} />
    </>
  );
}

/** The full Lead edit form's fields (the Lead page). New Leads are created with CreateLeadDialog (Owner decision 2026-11-27). */
const emptyLead = { name: '', phone: '', source: '', interestedService: '', notes: '', nextFollowUpDate: '', status: 'New' as LeadStatus };

export function LeadFields({ form, set, error }: {
  form: typeof emptyLead;
  set: (key: keyof typeof emptyLead) => (value: string) => void;
  error: unknown;
}) {
  return (
    <>
      <Field label="الاسم (اختياري إذا وُجد رقم الهاتف)" field="name" error={error}>
        <input value={form.name} onChange={(e) => set('name')(e.target.value)} />
      </Field>
      <Field label="الهاتف" field="phone" error={error}>
        <input value={form.phone} onChange={(e) => set('phone')(e.target.value)} inputMode="tel" autoComplete="off" />
      </Field>
      <Field label="المصدر" field="source" error={error}>
        <input value={form.source} onChange={(e) => set('source')(e.target.value)} />
      </Field>
      <Field label="الخدمة المطلوبة" field="interestedService" error={error}>
        <input value={form.interestedService} onChange={(e) => set('interestedService')(e.target.value)} />
      </Field>
      <Field label="ملاحظات" field="notes" error={error}>
        <textarea value={form.notes} onChange={(e) => set('notes')(e.target.value)} />
      </Field>
      <Field label="موعد المتابعة التالي" field="nextFollowUpDate" error={error}>
        <input type="date" value={form.nextFollowUpDate} onChange={(e) => set('nextFollowUpDate')(e.target.value)} />
      </Field>
      <Field label="الحالة" field="status" error={error}>
        <select value={form.status} onChange={(e) => set('status')(e.target.value)}>
          {leadStatuses.map((s) => (
            <option key={s} value={s}>
              {leadStatusLabels[s]}
            </option>
          ))}
        </select>
      </Field>
    </>
  );
}
