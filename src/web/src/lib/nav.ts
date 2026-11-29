// The sidebar model (one place, unit-tested). Menu items are usability only: the backend enforces every permission.
import type { Role } from '../api/types';
import type { IconName } from '../components/ui/Icon';

export interface NavItem {
  to: string;
  label: string;
  icon: IconName;
  end?: boolean;
  /** Sales / Manager inbox with the unread count. */
  notifications?: boolean;
  /** The Doctor's live waiting count. */
  queueCount?: boolean;
}

export interface NavGroup {
  heading: string;
  items: NavItem[];
}

/**
 * The visible groups for a role. The Doctor has exactly الرئيسية / المرضى / قائمة الانتظار / جدولي (Owner decision 2026-10-31): no
 * finance, salary, dashboard or inbox item, and nothing duplicated on the start page.
 */
export function navGroups(can: (key: string) => boolean, role: Role | undefined): NavGroup[] {
  // Owner decision 2026-11-03: the Moderator's own tiny menu (intake only). Password change and sign-out are in every shell.
  if (role === 'MODERATOR') {
    return [
      {
        heading: '',
        items: [
          { to: '/', label: 'الرئيسية', icon: 'home', end: true },
          ...(can('Intake.Leads.Create') ? [{ to: '/intake/lead', label: 'إضافة عميل محتمل', icon: 'userPlus' as const }] : []),
          ...(can('Intake.Patients.Create') ? [{ to: '/intake/patient', label: 'إضافة مريض', icon: 'user' as const }] : []),
        ],
      },
    ];
  }

  if (role === 'DOCTOR') {
    return [
      {
        heading: '',
        items: [
          { to: '/', label: 'الرئيسية', icon: 'home', end: true },
          ...(can('Patients.Search.Clinical') ? [{ to: '/patients', label: 'المرضى', icon: 'users' as const }] : []),
          ...(can('Scheduling.Queue.ReadOwn') ? [{ to: '/queue', label: 'قائمة الانتظار', icon: 'queue' as const, queueCount: true }] : []),
          ...(can('Scheduling.Availability.ViewOwn') ? [{ to: '/my-schedule', label: 'جدولي', icon: 'calendar' as const }] : []),
        ],
      },
    ];
  }

  const groups: { heading: string; items: (NavItem & { show: boolean })[] }[] = [
    {
      heading: '',
      items: [
        { to: '/', label: 'الرئيسية', icon: 'home', show: true, end: true },
        // Owner decision 2026-11-13: the day's operations on one page (Sales / Reception) and the Daily Sheet (both, the Manager's own page).
        { to: '/today', label: 'إدارة اليوم', icon: 'clipboard', show: can('Reports.DailySheet.Read') && role !== 'MANAGER' },
        { to: '/daily-sheet', label: 'شيت اليوم', icon: 'sheet', show: can('Reports.DailySheet.Read') && role === 'MANAGER' },
      ],
    },
    {
      heading: 'العيادة',
      items: [
        { to: '/patients', label: 'المرضى', icon: 'users', show: can('Patients.Search.Clinical') || can('Patients.Search.Contact') },
        { to: '/appointments', label: 'المواعيد', icon: 'calendar', show: can('Scheduling.Appointments.View.All') },
        { to: '/availability', label: 'جداول الأطباء', icon: 'schedule', show: can('Scheduling.Availability.Publish') },
        { to: '/referrals', label: 'تحويلات الأطباء', icon: 'refer', show: can('Crm.Referrals.Read.Sales') },
      ],
    },
    {
      heading: 'العملاء والتقييمات',
      items: [
        {
          to: '/leads',
          label: can('Crm.Leads.ViewAll') ? 'كل العملاء المحتملين' : 'عملائي المحتملون',
          icon: 'userPlus',
          show: can('Crm.Leads.ViewOwn') || can('Crm.Leads.ViewAll'),
        },
        { to: '/follow-ups', label: 'المتابعات', icon: 'clipboard', show: can('Crm.FollowUps.Manage') && role === 'MANAGER' },
        { to: '/feedback', label: 'التقييمات', icon: 'star', show: can('Feedback.Queue.Manage') },
        { to: '/feedback-results', label: 'نتائج التقييمات', icon: 'feedback', show: can('Feedback.Results.Read') },
        { to: '/notifications', label: 'الإشعارات', icon: 'bell', show: can('Notifications.Read.Own'), notifications: true },
      ],
    },
    {
      heading: 'المالية',
      items: [
        { to: '/outstanding', label: 'الأرصدة المتبقية', icon: 'wallet', show: can('Finance.PatientBalance.Read') },
        { to: '/expenses/new', label: 'تسجيل مصروف', icon: 'receipt', show: can('Expenses.CreateOperational') && role !== 'MANAGER' },
        // Owner decision 2026-11-21: the read-only internal-cost sheets (Sales / Reception and the Manager).
        { to: '/lab-expenses', label: 'مصاريف المعمل', icon: 'flask', show: can('Reports.LabExpenses.Read') },
        { to: '/implant-expenses', label: 'مصاريف الزراعة', icon: 'implant', show: can('Reports.LabExpenses.Read') },
        { to: '/finance', label: 'المالية', icon: 'coins', show: can('Finance.Management.Read') },
        { to: '/payroll', label: 'الرواتب', icon: 'money', show: can('Payroll.Doctor.ManageAll') },
        { to: '/expenses', label: 'المصروفات', icon: 'receipt', show: can('Expenses.ReadAll') },
        { to: '/reports', label: 'التقارير', icon: 'chart', show: can('Reports.Financial') },
      ],
    },
    {
      heading: 'الإدارة',
      items: [
        { to: '/users', label: 'المستخدمون', icon: 'shield', show: can('Identity.Users.Manage') },
        { to: '/doctors', label: 'الأطباء', icon: 'tooth', show: can('Staff.Manage') },
        { to: '/sales', label: 'المبيعات / الاستقبال', icon: 'headset', show: can('Staff.Manage') },
        { to: '/assistants', label: 'المساعدون', icon: 'user', show: can('Staff.Manage') },
        { to: '/attendance', label: 'الحضور والوقت الإضافي', icon: 'calendarCheck', show: can('Staff.Attendance.Manage') },
        { to: '/settings', label: 'الإعدادات', icon: 'settings', show: can('Configuration.Manage') },
      ],
    },
  ];
  return groups
    .map((g) => ({ heading: g.heading, items: g.items.filter((i) => i.show).map(({ show: _show, ...item }) => item) }))
    .filter((g) => g.items.length > 0);
}
