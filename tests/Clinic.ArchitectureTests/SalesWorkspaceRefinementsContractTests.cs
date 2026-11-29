using System.Text.RegularExpressions;
using Xunit;

namespace Clinic.ArchitectureTests;

/// <summary>
/// Source contract of the Owner decisions of 2026-11-15 for Sales / Reception: no call / WhatsApp icons in the Leads table, feedback
/// recorded straight from the Sales home through the one feedback dialog and API, and no «الحالة» column on «تحويلات الأطباء» for Sales
/// (the Manager keeps it). All three are UI-only: the backend routes, permissions and referral statuses stay as they were.
/// </summary>
public sealed partial class SalesWorkspaceRefinementsContractTests
{
    private static readonly string Root = FindRoot();

    [Fact]
    public void The_sales_leads_table_has_no_call_or_whatsapp_icons_but_keeps_the_phone_and_the_panel()
    {
        // Owner decision 2026-11-21 (Sales / Manager unification): ONE workspace for both roles; the Manager adds only its «المسؤول» column.
        var page = File.ReadAllText(Web("src", "pages", "LeadsPage.tsx"));
        var sales = page[page.IndexOf("function LeadsWorkspace(", StringComparison.Ordinal)..page.IndexOf("function ReassignLead(", StringComparison.Ordinal)];
        Assert.DoesNotContain("ContactLinks", sales, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-label=\"إجراءات\"", sales, StringComparison.Ordinal);
        Assert.DoesNotContain("className=\"actions\"", sales, StringComparison.Ordinal);
        Assert.Equal(["العميل", "الهاتف", "آخر تواصل", "المتابعة القادمة", "الحجز", "المسؤول"], Headers(sales));
        Assert.Contains("{manager && <th>المسؤول</th>}", sales, StringComparison.Ordinal);
        Assert.DoesNotContain("function ManagerLeads", page, StringComparison.Ordinal);
        Assert.Contains("<td data-label=\"الهاتف\" className=\"ltr phone-number\">{lead.phone ?? '—'}</td>", sales, StringComparison.Ordinal);
        Assert.Contains("<LeadPanel lead={selected} onChanged={changed} />", sales, StringComparison.Ordinal);

        // Unrelated places keep their call / WhatsApp links: the Lead's own panel and «إدارة اليوم».
        Assert.Contains("<ContactLinks phone={lead.phone} />", File.ReadAllText(Web("src", "components", "leads", "LeadPanel.tsx")), StringComparison.Ordinal);
        Assert.Contains("<ContactLinks phone={lead.phone} compact />", File.ReadAllText(Web("src", "pages", "TodayPage.tsx")), StringComparison.Ordinal);
    }

    [Fact]
    public void The_sales_home_records_feedback_through_the_shared_dialog_and_the_existing_api()
    {
        var home = File.ReadAllText(Web("src", "pages", "home", "SalesHome.tsx"));
        foreach (var text in new[] { "إضافة تقييم", "<AddFeedbackDialog initial={adding}", "doctorId: f.doctorId", "await reload();", "can('Feedback.Entries.Record')",
                     "«التقييمات المسجلة»", "<Link to=\"/feedback\">التقييمات</Link>" })
        {
            Assert.Contains(text, home, StringComparison.Ordinal);
        }

        // No homepage-only storage or route: the home reads only its dashboard, the dialog posts to the one feedback API.
        Assert.DoesNotContain("api.post", home, StringComparison.Ordinal);
        var dialog = File.ReadAllText(Web("src", "components", "feedback", "FeedbackDialogs.tsx"));
        Assert.Single(Regex.Matches(dialog, @"api\.post\("));
        Assert.Contains("api.post('/api/sales/feedback-entries', { patientId: patient.id, doctorId, comment: comment.trim() })", dialog, StringComparison.Ordinal);
        Assert.Contains("if (sending.current) {", dialog, StringComparison.Ordinal); // a second click while saving sends nothing
        var add = dialog[dialog.IndexOf("export function AddFeedbackDialog", StringComparison.Ordinal)..dialog.IndexOf("export function FeedbackReadDialog", StringComparison.Ordinal)];
        foreach (var gone in new[] { "rating", "★", "/link", "whatsapp", "wa.me", "status" })
        {
            Assert.DoesNotContain(gone, add, StringComparison.OrdinalIgnoreCase); // no stars, no link, no sending, no status control
        }

        // The dashboard row carries the latest Visit's Doctor id to preselect.
        var dashboards = File.ReadAllText(Path.Combine(Root, "src", "Modules", "Clinic.Modules.Reports", "Infrastructure", "Dashboards.cs"));
        Assert.Contains("DashboardPatientWithoutFeedback(DashboardPatientRef Patient, string DoctorName, DateTimeOffset LastVisitAt, Guid DoctorId)", dashboards,
            StringComparison.Ordinal);
    }

    [Fact] // Owner decision 2026-11-21 (Sales / Manager unification) supersedes 2026-11-15: no status column, filter or dropdown for anyone
    public void Referrals_show_the_same_seven_columns_to_sales_and_the_manager_and_the_backend_is_unchanged()
    {
        var page = File.ReadAllText(Web("src", "pages", "ReferralsPage.tsx"));
        Assert.DoesNotContain("showStatus", page, StringComparison.Ordinal);
        Assert.DoesNotContain("<th>الحالة</th>", page, StringComparison.Ordinal);
        Assert.DoesNotContain("referralStatusLabels", page, StringComparison.Ordinal);
        Assert.DoesNotContain("/status", page, StringComparison.Ordinal);
        Assert.Equal(["التاريخ", "المريض", "الجهة", "السبب", "تعليمات المتابعة", "الطبيب", "حجز موعد"], Headers(page));

        // Backend: the status route, its permission for both roles and the statuses are untouched (no migration hides anything).
        var endpoints = File.ReadAllText(Path.Combine(Root, "src", "Modules", "Clinic.Modules.Crm", "Features", "Sales", "SalesReferralEndpoints.cs"));
        Assert.Contains("sales.MapPatch(\"/referrals/{id:guid}/status\", StatusAsync).RequirePermission(PermissionKeys.CrmReferralsUpdateStatus)", endpoints,
            StringComparison.Ordinal);
        Assert.Equal(["Identity_Task3Permissions.up.sql"], Directory.EnumerateFiles(Path.Combine(Root, "src", "Clinic.Persistence", "Migrations", "Sql"), "*.up.sql")
            .Where(f => File.ReadAllText(f).Contains("Crm.Referrals.UpdateStatus", StringComparison.Ordinal)).Select(Path.GetFileName));
    }

    [Fact] // Owner decision 2026-11-15: «تسجيل دفعة» from the Daily Sheet records through the existing finance APIs; the sheet stays read-only
    public void Daily_sheet_payments_use_only_the_existing_finance_apis_and_the_sheet_stays_derived()
    {
        var dialog = File.ReadAllText(Web("src", "components", "finance", "SheetPaymentDialog.tsx"));
        Assert.Equal(["/api/sales/orthodontic-cases", "/api/sales/patients", "/api/sales/payments"],
            SalesUrl().Matches(dialog).Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal));
        Assert.Contains("api.postKeyed<PaymentConfirmation>('/api/sales/payments', requests.payment, key)", dialog, StringComparison.Ordinal);
        foreach (var gone in new[] { "api.put", "api.patch", "api.delete", "/reversal", "/refund", "/reallocate", "/replace" })
        {
            Assert.DoesNotContain(gone, dialog, StringComparison.Ordinal); // corrections stay with the Manager's audited workflow
        }

        // The sheet's payment state is derived on the page from the server's ledger figures; the server's sheet is GET-only and writes nothing.
        var reports = File.ReadAllText(Path.Combine(Root, "src", "Modules", "Clinic.Modules.Reports", "ReportsModule.cs"));
        Assert.DoesNotMatch(new Regex(@"Map(Post|Put|Patch|Delete)\(""[^""]*daily-sheet"), reports);
        var sheet = File.ReadAllText(Path.Combine(Root, "src", "Modules", "Clinic.Modules.Reports", "Infrastructure", "DailySheet.cs"));
        foreach (var write in new[] { "INSERT ", "UPDATE ", "DELETE " })
        {
            Assert.DoesNotContain(write, sheet, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("export function paymentState(", File.ReadAllText(Web("src", "lib", "dailySheet.ts")), StringComparison.Ordinal);
    }

    [GeneratedRegex(@"[`'](/api/sales/[a-z-]+)")]
    private static partial Regex SalesUrl();

    private static List<string> Headers(string tsx) => [.. HeaderCell().Matches(tsx).Select(m => m.Groups[1].Value)];

    [GeneratedRegex("<th>([^<{]+)</th>")]
    private static partial Regex HeaderCell();

    private static string Web(params string[] parts) => Path.Combine(Root, "src", "web", Path.Combine(parts));

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Clinic.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
