import { Navigate, Route, Routes } from 'react-router-dom';
import { useAuth } from './auth/AuthContext';
import { AppShell } from './layout/AppShell';
import { AppointmentsPage } from './pages/AppointmentsPage';
import { AvailabilityPage } from './pages/AvailabilityPage';
import { DoctorQueuePage, DoctorSchedulePage } from './pages/DoctorSchedulePage';
import { FeedbackPage, FeedbackResultsPage } from './pages/FeedbackPages';
import { NotificationsPage } from './pages/NotificationsPage';
import { PrescriptionPrintPage } from './pages/PrescriptionPrintPage';
import { PublicFeedbackPage } from './pages/PublicFeedbackPage';
import { ReferralsPage } from './pages/ReferralsPage';
import { VisitPage } from './pages/VisitPage';
import { AssistantsPage } from './pages/AssistantsPage';
import { ChangePasswordPage } from './pages/ChangePasswordPage';
import { DoctorsPage } from './pages/DoctorsPage';
import { FollowUpPage } from './pages/FollowUpPage';
import { FollowUpsPage } from './pages/FollowUpsPage';
import { HomePage } from './pages/HomePage';
import { IntakeLeadPage, IntakePatientPage, ModeratorHome } from './pages/ModeratorPages';
import { LeadPage } from './pages/LeadPage';
import { LeadsPage } from './pages/LeadsPage';
import { LoginPage } from './pages/LoginPage';
import { PatientPage } from './pages/PatientPage';
import { PatientsSearchPage } from './pages/PatientsSearchPage';
import { RegisterPatientPage } from './pages/RegisterPatientPage';
import { SalesPage } from './pages/SalesPage';
import { SettingsPage } from './pages/SettingsPage';
import { UsersPage } from './pages/UsersPage';
import { AttendancePage } from './pages/AttendancePage';
import { ExpensesPage, SalesExpensePage } from './pages/ExpensesPages';
import { ImplantExpensesPage, LabExpensesPage } from './pages/LabExpensesPages';
import { FinanceManagerPage } from './pages/FinanceManagerPage';
import { OutstandingPage } from './pages/OwnFinancePages';
import { OrthoCasePage } from './pages/OrthoCasePage';
import { PayrollPage } from './pages/PayrollPage';
import { ReportsPage } from './pages/ReportsPage';
import { DailySheetPage, TodayPage } from './pages/TodayPage';

export function App() {
  const { me, loading, can } = useAuth();

  if (loading) {
    return <p className="centered">جارٍ التحميل…</p>;
  }

  if (!me) {
    return (
      <Routes>
        <Route path="feedback/:token" element={<PublicFeedbackPage />} />
        <Route path="*" element={<LoginPage />} />
      </Routes>
    );
  }

  // Owner decision 2026-11-03: the Moderator's workspace is intake only — no other screen is routed for it (old URLs go home).
  if (me.role === 'MODERATOR') {
    return (
      <Routes>
        <Route element={<AppShell />}>
          <Route index element={<ModeratorHome />} />
          {can('Intake.Leads.Create') && <Route path="intake/lead" element={<IntakeLeadPage />} />}
          {can('Intake.Patients.Create') && <Route path="intake/patient" element={<IntakePatientPage />} />}
          <Route path="change-password" element={<ChangePasswordPage />} />
          <Route path="*" element={<Navigate to="/" replace />} />
        </Route>
      </Routes>
    );
  }

  // Route guards are usability only; the backend enforces every permission.
  return (
    <Routes>
      <Route path="feedback/:token" element={<PublicFeedbackPage />} />
      <Route path="prescriptions/:id/print" element={<PrescriptionPrintPage />} />
      <Route element={<AppShell />}>
        <Route index element={<HomePage />} />
        <Route path="patients" element={<PatientsSearchPage />} />
        {/* Owner decision 2026-11-03: only the Manager registers here; Sales / Reception no longer creates patients (the old URL goes home,
            never to the patient-file route). */}
        <Route path="patients/new" element={can('Patients.Register') ? <RegisterPatientPage /> : <Navigate to="/" replace />} />
        <Route path="patients/:id" element={<PatientPage />} />
        <Route path="leads" element={<LeadsPage />} />
        <Route path="leads/:id" element={<LeadPage />} />
        {/* Owner decision 2026-11-03: no manual follow-ups for Sales / Reception — the old URLs fall through to the home page. */}
        {can('Crm.FollowUps.Manage') && <Route path="follow-ups" element={<FollowUpsPage />} />}
        {can('Crm.FollowUps.Manage') && <Route path="follow-ups/:id" element={<FollowUpPage />} />}
        <Route path="users" element={<UsersPage />} />
        <Route path="doctors" element={<DoctorsPage />} />
        <Route path="sales" element={<SalesPage />} />
        <Route path="assistants" element={<AssistantsPage />} />
        <Route path="settings" element={<SettingsPage />} />
        <Route path="availability" element={<AvailabilityPage />} />
        <Route path="appointments" element={<AppointmentsPage />} />
        <Route path="queue" element={<DoctorQueuePage />} />
        <Route path="my-schedule" element={<DoctorSchedulePage />} />
        <Route path="visits/:id" element={<VisitPage />} />
        <Route path="referrals" element={<ReferralsPage />} />
        <Route path="feedback" element={<FeedbackPage />} />
        <Route path="feedback-results" element={<FeedbackResultsPage />} />
        <Route path="notifications" element={<NotificationsPage />} />
        {can('Reports.DailySheet.Read') && <Route path="today" element={<TodayPage />} />}
        {can('Reports.DailySheet.Read') && <Route path="daily-sheet" element={<DailySheetPage />} />}
        <Route path="finance" element={<FinanceManagerPage />} />
        <Route path="payroll" element={<PayrollPage />} />
        <Route path="expenses" element={<ExpensesPage />} />
        <Route path="expenses/new" element={<SalesExpensePage />} />
        <Route path="reports" element={<ReportsPage />} />
        <Route path="attendance" element={<AttendancePage />} />
        <Route path="outstanding" element={<OutstandingPage />} />
        {can('Reports.LabExpenses.Read') && <Route path="lab-expenses" element={<LabExpensesPage />} />}
        {can('Reports.LabExpenses.Read') && <Route path="implant-expenses" element={<ImplantExpensesPage />} />}
        <Route path="ortho/:id" element={<OrthoCasePage />} />
        <Route path="change-password" element={<ChangePasswordPage />} />
        <Route path="*" element={<Navigate to="/" replace />} />
      </Route>
    </Routes>
  );
}
