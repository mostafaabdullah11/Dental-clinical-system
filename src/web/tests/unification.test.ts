// Owner decision 2026-11-21 — Sales / Manager UI unification: every page the two roles share is the same component (the server still
// decides what each role reads); the Manager keeps its own pages and tools; the Doctor and the Moderator are untouched.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { navGroups } from '../src/lib/nav.ts';

const read = (path: string) => readFileSync(new URL(`../src/${path}`, import.meta.url), 'utf8');
const paths = (groups: ReturnType<typeof navGroups>) => groups.flatMap((g) => g.items.map((i) => i.to));
const can = (keys: string[]) => (key: string) => keys.includes(key);

test('the shared pages are one component each for Sales / Reception and the Manager', () => {
  assert.ok(read('pages/PatientsSearchPage.tsx').includes("me?.role === 'DOCTOR' ? <DoctorPatientsPage /> : <SalesPatientsPage />"));
  assert.ok(read('pages/SalesPatientsPage.tsx').includes("me?.role === 'MANAGER' ? '/api/manager/patients/search' : '/api/sales/patients/search'"));
  const today = read('pages/TodayPage.tsx');
  assert.ok(today.slice(today.indexOf('export function DailySheetPage')).includes('<HomeDailySheet />'), 'the Manager\'s «شيت اليوم» = the Sales home sheet');
  const leads = read('pages/LeadsPage.tsx');
  assert.ok(leads.includes("return <LeadsWorkspace manager={me?.role === 'MANAGER'} />;"));
  assert.ok(leads.includes("const base = manager ? '/api/manager/leads' : '/api/sales/leads/my';"));
  assert.ok(!leads.includes('function ManagerLeads') && !leads.includes('function SalesLeads'));
  const referrals = read('pages/ReferralsPage.tsx');
  assert.ok(!referrals.includes('MANAGER') && !referrals.includes('showStatus'), 'one referrals table, no role branch');
  const expenses = read('pages/ExpensesPages.tsx');
  assert.ok(expenses.includes('<ExpenseCoreFields'), 'the Manager\'s expense dialog uses the shared four fields');
  assert.ok(read('components/expenses/ExpenseEntry.tsx').includes('<ExpenseCoreFields categories={categories.data}'), 'so does Sales\' entry');
  const sheets = read('pages/LabExpensesPages.tsx');
  assert.ok(sheets.includes("const base = me?.role === 'MANAGER' ? '/api/manager' : '/api/sales';"), 'the internal-cost sheets are shared');
});

test('the Manager\'s menu has the shared pages plus its own; Sales never gains a Manager page', () => {
  const managerKeys = ['Reports.DailySheet.Read', 'Patients.Search.Contact', 'Scheduling.Appointments.View.All', 'Crm.Referrals.Read.Sales',
    'Crm.Leads.ViewAll', 'Feedback.Queue.Manage', 'Finance.PatientBalance.Read', 'Reports.LabExpenses.Read', 'Finance.Management.Read',
    'Payroll.Doctor.ManageAll', 'Expenses.ReadAll', 'Reports.Financial', 'Staff.Manage'];
  const manager = paths(navGroups(can(managerKeys), 'MANAGER'));
  for (const shared of ['/daily-sheet', '/patients', '/appointments', '/referrals', '/leads', '/feedback', '/outstanding', '/lab-expenses', '/implant-expenses']) {
    assert.ok(manager.includes(shared), shared);
  }
  for (const own of ['/finance', '/payroll', '/expenses', '/reports', '/doctors']) {
    assert.ok(manager.includes(own), own);
  }
  const salesKeys = ['Reports.DailySheet.Read', 'Patients.Search.Contact', 'Scheduling.Appointments.View.All', 'Crm.Referrals.Read.Sales',
    'Crm.Leads.ViewOwn', 'Feedback.Queue.Manage', 'Finance.PatientBalance.Read', 'Reports.LabExpenses.Read', 'Expenses.CreateOperational'];
  const sales = paths(navGroups(can(salesKeys), 'SALES_RECEPTION'));
  for (const managerOnly of ['/finance', '/payroll', '/expenses', '/reports', '/doctors', '/users', '/daily-sheet']) {
    assert.ok(!sales.includes(managerOnly), managerOnly);
  }
  assert.ok(sales.includes('/today') && sales.includes('/outstanding') && sales.includes('/expenses/new'));
});
