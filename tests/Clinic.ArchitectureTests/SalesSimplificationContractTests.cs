using Xunit;

namespace Clinic.ArchitectureTests;

/// <summary>
/// Source contract of the owner decisions of 2026-11-03 for Sales / Reception: the remaining balances in two sections, no manual
/// follow-ups («متابعاتي»), the simple feedback recording («التقييمات») and the registration page without the Walk-In wording.
/// </summary>
public sealed class SalesSimplificationContractTests
{
    private static readonly string Root = FindRoot();

    [Fact]
    public void Remaining_balances_show_the_orthodontic_and_other_sections_from_the_server_split()
    {
        var page = File.ReadAllText(Web("src", "pages", "OwnFinancePages.tsx"));
        foreach (var text in new[] { "أرصدة التقويم المتبقية", "الأرصدة المتبقية لباقي العلاجات", "data.orthodontics", "data.otherTreatments",
                     "لا توجد أرصدة تقويم متبقية حالياً", "لا توجد أرصدة متبقية لباقي العلاجات حالياً", "/api/sales/outstanding-balances" })
        {
            Assert.Contains(text, page, StringComparison.Ordinal);
        }

        // The split is the server's (stable Orthodontic case charge ids), never a name comparison in the browser.
        Assert.DoesNotContain("تقويم'", page, StringComparison.Ordinal);
        Assert.DoesNotContain(".includes(", page, StringComparison.Ordinal);
        var finance = File.ReadAllText(Path.Combine(Root, "src", "Modules", "Clinic.Modules.Finance", "Features", "FinanceEndpoints.cs"));
        Assert.Contains("ortho.OrthoChargeIdsAsync", finance, StringComparison.Ordinal);
    }

    [Fact]
    public void Sales_has_no_manual_follow_ups()
    {
        foreach (var file in Directory.EnumerateFiles(Web("src"), "*.ts*", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            var name = Path.GetFileName(file);
            Assert.False(text.Contains("متابعاتي", StringComparison.Ordinal), $"{name} still shows «متابعاتي»");
            Assert.False(text.Contains("CreateFollowUpForm", StringComparison.Ordinal), $"{name} still creates follow-ups");
            Assert.False(text.Contains("'/api/sales/follow-ups'", StringComparison.Ordinal), $"{name} still calls the removed create route");
            Assert.False(text.Contains("/api/sales/follow-ups?", StringComparison.Ordinal), $"{name} still lists Sales follow-ups");
        }

        // The menu item and the routes exist only for the Manager (historical follow-ups).
        var nav = File.ReadAllText(Web("src", "lib", "nav.ts"));
        Assert.Contains("{ to: '/follow-ups', label: 'المتابعات', icon: 'clipboard', show: can('Crm.FollowUps.Manage') && role === 'MANAGER' }", nav,
            StringComparison.Ordinal);
        var app = File.ReadAllText(Web("src", "App.tsx"));
        Assert.Contains("{can('Crm.FollowUps.Manage') && <Route path=\"follow-ups\"", app, StringComparison.Ordinal);
        Assert.Contains("{can('Crm.FollowUps.Manage') && <Route path=\"follow-ups/:id\"", app, StringComparison.Ordinal);

        // Server side: no list / create route for Sales; the key leaves SALES_RECEPTION; Sales timelines carry no follow-up.
        var crm = File.ReadAllText(Path.Combine(Root, "src", "Modules", "Clinic.Modules.Crm", "Features", "Sales", "SalesCrmEndpoints.cs"));
        Assert.DoesNotContain("sales.MapGet(\"/follow-ups\",", crm, StringComparison.Ordinal);
        Assert.DoesNotContain("sales.MapPost(\"/follow-ups\",", crm, StringComparison.Ordinal);
        var revoke = File.ReadAllText(Path.Combine(Root, "src", "Clinic.Persistence", "Migrations", "Sql", "Identity_SalesFollowUpsRemoved.up.sql"));
        Assert.Contains("'SALES_RECEPTION' AND rp.permission_key = 'Crm.FollowUps.Manage'", revoke, StringComparison.Ordinal);
    }

    [Fact]
    public void Feedback_is_recorded_simply_without_links()
    {
        // Owner decision 2026-11-15: the dialogs live in one shared module (also used by the Sales home); the page and it are checked together.
        var page = File.ReadAllText(Web("src", "pages", "FeedbackPages.tsx")) + File.ReadAllText(Web("src", "components", "feedback", "FeedbackDialogs.tsx"));
        foreach (var gone in new[] { "feedback-requests", "/link", "mark-sent", "إنشاء الرابط", "طلبات التقييم", "إرسال", "بانتظار الإرسال", "'★'.repeat(rating" })
        {
            Assert.DoesNotContain(gone, page, StringComparison.Ordinal);
        }

        foreach (var kept in new[] { "title=\"التقييمات\"", "مرضى بدون تقييم مسجل", "التقييمات المسجلة", "إضافة تقييم", "حفظ التقييم", "label=\"المريض\"",
                     "label=\"الطبيب\"", "label=\"التقييم\"", "'/api/sales/feedback/patients-without-feedback'", "'/api/sales/feedback/entries'",
                     "api.post('/api/sales/feedback-entries', { patientId: patient.id, doctorId, comment: comment.trim() })" })
        {
            Assert.Contains(kept, page, StringComparison.Ordinal);
        }

        Assert.Contains("{ to: '/feedback', label: 'التقييمات'", File.ReadAllText(Web("src", "lib", "nav.ts")), StringComparison.Ordinal);
    }

    [Fact]
    public void The_registration_page_has_no_walk_in_wording()
    {
        var page = File.ReadAllText(Web("src", "pages", "RegisterPatientPage.tsx"));
        Assert.Contains("title=\"تسجيل مريض جديد\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("مريض مباشر (Walk-In)", page, StringComparison.Ordinal);
        Assert.DoesNotContain("بدون مندوب مبيعات", page, StringComparison.Ordinal);
    }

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
