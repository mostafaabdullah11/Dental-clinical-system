import { useEffect, useState } from 'react';
import { NavLink, Outlet, useLocation } from 'react-router-dom';
import { roleLabels } from '../api/types';
import { useAuth } from '../auth/AuthContext';
import { Logo } from '../components/brand/Logo';
import { Icon, type IconName } from '../components/ui/Icon';
import { navGroups } from '../lib/nav';
import { ArrivalNotices, DoctorLiveProvider, LiveIndicator, useDoctorLive } from '../live/DoctorLive';
import { InboxLiveProvider, useInboxLive } from '../live/InboxLive';

/** Page titles for the top bar (the pages themselves keep their own headings). First matching prefix wins. */
const titles: [string, string][] = [
  ['/intake/lead', 'إضافة عميل محتمل'],
  ['/intake/patient', 'إضافة مريض'],
  ['/today', 'إدارة اليوم'],
  ['/daily-sheet', 'شيت اليوم'],
  ['/patients/new', 'تسجيل مريض جديد'],
  ['/patients', 'المرضى'],
  ['/queue', 'قائمة الانتظار'],
  ['/my-schedule', 'جدولي'],
  ['/appointments', 'المواعيد'],
  ['/availability', 'جداول الأطباء'],
  ['/referrals', 'تحويلات الأطباء'],
  ['/feedback-results', 'نتائج التقييمات'],
  ['/feedback', 'التقييمات'],
  ['/notifications', 'الإشعارات'],
  ['/leads', 'العملاء المحتملون'],
  ['/follow-ups', 'المتابعات'],
  ['/users', 'المستخدمون'],
  ['/doctors', 'الأطباء'],
  ['/sales', 'المبيعات / الاستقبال'],
  ['/assistants', 'المساعدون'],
  ['/outstanding', 'الأرصدة المتبقية'],
  ['/expenses/new', 'تسجيل مصروف'],
  ['/expenses', 'المصروفات'],
  ['/finance', 'المالية'],
  ['/payroll', 'الرواتب'],
  ['/attendance', 'الحضور والوقت الإضافي'],
  ['/reports', 'التقارير'],
  ['/settings', 'الإعدادات'],
  ['/change-password', 'تغيير كلمة المرور'],
  ['/visits', 'الزيارة والعلاج'],
  ['/ortho', 'ملف التقويم'],
];

function pageTitle(pathname: string): string {
  if (pathname === '/') {
    return 'الرئيسية';
  }
  return titles.find(([prefix]) => pathname === prefix || pathname.startsWith(prefix + '/'))?.[1] ?? '';
}

export function AppShell() {
  const { me, can, logout } = useAuth();
  const location = useLocation();
  const [open, setOpen] = useState(false);

  useEffect(() => {
    setOpen(false);
  }, [location.pathname]);

  // The phone drawer closes with Escape, like any overlay.
  useEffect(() => {
    if (!open) {
      return;
    }
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        setOpen(false);
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [open]);

  const groups = navGroups(can, me?.role);
  // Owner decision 2026-11-21 (Manager review): a long menu (the Manager's) is drawn denser so more of it fits without scrolling.
  const dense = groups.reduce((n, g) => n + g.items.length, 0) > 14;

  const shell = (
    <div className={`shell${open ? ' nav-open' : ''}`}>
      <nav className="sidebar" aria-label="القائمة الرئيسية">
        <div className="brand">
          <span className="brand-lockup">
            <Logo className="brand-logo" label="Dawood Dental Clinic" />
            <span className="brand-caption">نظام إدارة العيادة</span>
          </span>
          <button type="button" className="sidebar-close" aria-label="إغلاق القائمة" onClick={() => setOpen(false)}>
            <Icon name="close" size={18} />
          </button>
        </div>
        <div className={dense ? "nav dense" : "nav"}>
          {groups.map((group) => (
            <div className="nav-group" key={group.heading || 'main'}>
              {group.heading && <div className="nav-heading">{group.heading}</div>}
              {group.items.map((item) =>
                item.notifications ? (
                  <NotificationsLink key={item.to} label={item.label} icon={item.icon} />
                ) : item.queueCount ? (
                  <QueueLink key={item.to} label={item.label} icon={item.icon} />
                ) : (
                  <NavLink key={item.to} to={item.to} end={item.end}>
                    <Icon name={item.icon} />
                    {item.label}
                  </NavLink>
                ),
              )}
            </div>
          ))}
        </div>
        <div className="sidebar-foot nav-group">
          <div className="nav-heading">الحساب</div>
          <NavLink to="/change-password">
            <Icon name="key" />
            تغيير كلمة المرور
          </NavLink>
        </div>
      </nav>
      <button type="button" className="scrim" aria-label="إغلاق القائمة" tabIndex={-1} onClick={() => setOpen(false)} />
      <header className="topbar">
        <button type="button" className="menu-toggle secondary" aria-label="فتح القائمة" aria-expanded={open} onClick={() => setOpen((v) => !v)}>
          <Icon name="menu" />
        </button>
        <Logo variant="mark" className="topbar-mark" />
        <span className="page-title">{pageTitle(location.pathname)}</span>
        {me?.role === 'DOCTOR' && <LiveIndicator />}
        <div className="who">
          <span className="avatar" aria-hidden="true">
            {me?.displayName.trim().charAt(0)}
          </span>
          <span className="who-text">
            <strong>{me?.displayName}</strong>
            <span>{me ? roleLabels[me.role] : ''}</span>
          </span>
          <button type="button" className="secondary" aria-label="تسجيل الخروج" onClick={() => void logout()}>
            <Icon name="logout" size={18} /> <span className="logout-label">تسجيل الخروج</span>
          </button>
        </div>
      </header>
      <main className="content">
        <div className="content-inner">
          {me?.role === 'DOCTOR' && <ArrivalNotices />}
          <Outlet />
        </div>
      </main>
    </div>
  );

  // The Doctor's shell keeps one live connection for the queue count, the arrival notices and the start page; a Sales / Manager shell
  // keeps one for the inbox (badge, new-notification notice, live lists).
  if (me?.role === 'DOCTOR') {
    return <DoctorLiveProvider>{shell}</DoctorLiveProvider>;
  }
  return can('Notifications.Read.Own') ? <InboxLiveProvider>{shell}</InboxLiveProvider> : shell;
}

/** The Doctor's waiting list with the live count of patients waiting now. */
function QueueLink({ label, icon }: { label: string; icon: IconName }) {
  const count = useDoctorLive()?.today?.queue.length ?? 0;
  return (
    <NavLink to="/queue">
      <Icon name={icon} />
      {label}
      {count > 0 && <span className="nav-count">{count}</span>}
    </NavLink>
  );
}

/** Inbox link with the live unread count (Sales / Manager only; Doctors have no inbox in V1). */
function NotificationsLink({ label, icon }: { label: string; icon: IconName }) {
  const count = useInboxLive()?.live?.unread ?? 0;
  return (
    <NavLink to="/notifications">
      <Icon name={icon} />
      {label}
      {count > 0 && <span className="nav-count">{count}</span>}
    </NavLink>
  );
}
