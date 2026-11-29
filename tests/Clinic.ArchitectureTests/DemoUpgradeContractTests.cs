using System.Text.RegularExpressions;
using Xunit;

namespace Clinic.ArchitectureTests;

/// <summary>
/// Source contract of the demo / UI upgrade, on top of the frozen V1.1 baseline: the development demo tool and its password never reach
/// production sources, the Doctor has a start page but no dashboard route, the Sales home is exactly the eight frozen items and
/// the Manager home reads only existing Manager endpoints.
/// </summary>
public sealed partial class DemoUpgradeContractTests
{
    private static readonly string Root = FindRoot();

    [Fact] // the demo tool is development-only: no src project references it, no image build copies it, and the password never appears in src / deploy
    public void The_demo_tool_and_its_password_stay_out_of_production_sources()
    {
        foreach (var project in Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.csproj", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain("DemoSeed", File.ReadAllText(project), StringComparison.Ordinal);
        }

        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root, "deploy"), "*", SearchOption.AllDirectories)
                     .Where(f => new FileInfo(f).Length < 1_000_000 && Path.GetExtension(f) is not (".pfx" or ".key" or ".pem" or ".agekey"))
                     .Concat(Directory.EnumerateFiles(Root, ".dockerignore")))
        {
            Assert.DoesNotContain("DemoSeed", File.ReadAllText(file), StringComparison.Ordinal);
            Assert.DoesNotContain("DemoClinic@", File.ReadAllText(file), StringComparison.Ordinal);
        }

        foreach (var dockerfile in Directory.EnumerateFiles(Path.Combine(Root, "deploy", "docker"), "Dockerfile.*"))
        {
            Assert.DoesNotMatch(@"COPY\s+(\.|tools)", File.ReadAllText(dockerfile)); // only src/ and named files are copied into images
        }

        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.*", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                                 && !f.Contains($"{Path.DirectorySeparatorChar}node_modules{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}dist{Path.DirectorySeparatorChar}"))
                     .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".ts", StringComparison.Ordinal) || f.EndsWith(".tsx", StringComparison.Ordinal)
                                 || f.EndsWith(".json", StringComparison.Ordinal) || f.EndsWith(".html", StringComparison.Ordinal) || f.EndsWith(".css", StringComparison.Ordinal)))
        {
            Assert.DoesNotContain("DemoClinic@", File.ReadAllText(file), StringComparison.Ordinal);
        }
    }

    [Fact] // Owner decisions: a Doctor start page from the Doctor's own day (live) and own appointments only; no Doctor dashboard permission
    public void The_doctor_start_page_calls_only_existing_doctor_endpoints()
    {
        var text = File.ReadAllText(Web("src", "pages", "home", "DoctorHome.tsx"));
        var urls = ApiUrls(text);
        Assert.NotEmpty(urls);
        Assert.All(urls, u => Assert.StartsWith("/api/doctor/", u));
        Assert.Equal(["/api/doctor/appointments"], urls.Order());
        Assert.Equal(["/api/doctor/today", "/api/doctor/today/stream", "/api/doctor/visits"],
            ApiUrls(File.ReadAllText(Web("src", "live", "DoctorLive.tsx"))).Order()); // the live day the page reads

        // No contact / CRM / Original Sales field is read by the page.
        foreach (var forbidden in new[] { "phone", "whatsapp", "email", "address", "crmNotes", "originalSales", "salesEmployee" })
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.OrdinalIgnoreCase);
        }

        var keys = File.ReadAllText(Path.Combine(Root, "src", "Modules", "Clinic.Modules.Identity", "Infrastructure", "PermissionCatalog.cs"));
        Assert.DoesNotContain("Dashboard.Doctor", keys, StringComparison.Ordinal);
    }

    [Fact] // FR-REPORT-009 as revised by the owner decisions of 2026-11-03 (no manual follow-ups; feedback = patients without one): seven items;
           // owner decision 2026-11-14: plus «الديلي شيت» under them — the existing Daily Sheet component, reading only the existing sheet API
    public void The_sales_home_shows_exactly_the_seven_items()
    {
        var text = File.ReadAllText(Web("src", "pages", "home", "SalesHome.tsx"));
        Assert.Equal(["/api/sales/dashboard"], ApiUrls(text));
        Assert.Contains("<HomeDailySheet />", text, StringComparison.Ordinal);
        var sheet = File.ReadAllText(Web("src", "components", "operations", "HomeDailySheet.tsx"));
        // Owner decision 2026-11-14 (later): the per-Doctor tables under it, from the existing appointments list and Doctor lookup.
        Assert.Equal(["/api/sales/appointments", "/api/sales/daily-sheet", "/api/sales/doctors"], ApiUrls(sheet).Order());
        Assert.Contains("<DailySheetPanel", sheet, StringComparison.Ordinal);
        Assert.Contains("<DoctorDayTables", sheet, StringComparison.Ordinal);

        var statCards = NumberedLabels().Matches(text).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(["1", "2", "3", "4", "5", "6", "7"], statCards.Order());
        Assert.Equal(7, Regex.Matches(text, "<StatCard ").Count);
        Assert.DoesNotContain("متابعات معلقة", text, StringComparison.Ordinal);
        Assert.DoesNotContain("بانتظار الإرسال", text, StringComparison.Ordinal);

        // Arrival appears only as arrivedAt inside Today's Appointments - never as a status or its own widget.
        Assert.Contains("arrivedAt", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Waiting", text, StringComparison.Ordinal);
        Assert.DoesNotContain("قائمة الانتظار", text, StringComparison.Ordinal);
        Assert.DoesNotContain("/api/manager", text, StringComparison.Ordinal);
    }

    [Fact] // the Manager home adds no new KPI source: it reads the existing live dashboard and the two existing performance reports
    public void The_manager_home_reads_only_existing_manager_endpoints()
    {
        var urls = ApiUrls(File.ReadAllText(Web("src", "pages", "home", "ManagerHome.tsx")));
        Assert.Equal(["/api/manager/dashboard", "/api/manager/reports/doctor-performance", "/api/manager/reports/sales-performance"], urls.Order());
    }

    [Fact] // Owner decision 2026-11-03: the login page has no development helpers at all (no demo-account buttons, no docs hint)
           // and no feature chips; the sign-in itself is unchanged and the page carries the clinic's name
    public void The_login_page_has_no_demo_helpers_and_keeps_the_same_sign_in()
    {
        var text = File.ReadAllText(Web("src", "pages", "LoginPage.tsx"));
        foreach (var gone in new[] { "import.meta.env.DEV", "VITE_DEMO_PASSWORD", "demoAccounts", "fillDemo", "بيئة التطوير", "حسابات تجريبية",
                     "DEVELOPMENT_DEMO", "doctor.demo", "sales.demo", "DemoClinic", "login-features", "نظام إدارة العيادة" })
        {
            Assert.DoesNotContain(gone, text, StringComparison.Ordinal);
        }

        // The same two labelled fields, «دخول», AuthContext.login and the server's error message.
        foreach (var kept in new[] { "label=\"اسم المستخدم\"", "label=\"كلمة المرور\"", "autoComplete=\"username\"", "autoComplete=\"current-password\"",
                     "type=\"password\"", "await login(userName, password);", "<ErrorBanner error={error} />", "دخول", "<Logo ", "عيادة داوود للأسنان" })
        {
            Assert.Contains(kept, text, StringComparison.Ordinal);
        }

        Assert.Contains("<title>عيادة داوود للأسنان</title>", File.ReadAllText(Web("index.html")), StringComparison.Ordinal);

        // The production bundle (when it has been built) contains neither the helper accounts nor the demo password.
        var dist = Web("dist", "assets");
        if (Directory.Exists(dist))
        {
            foreach (var asset in Directory.EnumerateFiles(dist, "*.js"))
            {
                var bundle = File.ReadAllText(asset);
                Assert.DoesNotContain("DemoClinic", bundle, StringComparison.Ordinal);
                Assert.DoesNotContain("doctor.demo", bundle, StringComparison.Ordinal);
            }
        }
    }

    [Fact] // the redesign keeps the document Arabic and right-to-left and adds no inline styles that the CSP would block
    public void The_shell_stays_rtl_and_styles_come_from_the_stylesheet()
    {
        var css = File.ReadAllText(Web("src", "styles.css"));
        Assert.DoesNotContain("@import", css, StringComparison.Ordinal);            // no external fonts / stylesheets (CSP: style-src 'self')
        Assert.DoesNotContain("http://", css, StringComparison.Ordinal);
        Assert.DoesNotContain("https://", css, StringComparison.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Web("src"), "*.tsx", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain("style=\"", File.ReadAllText(file), StringComparison.Ordinal);
            Assert.DoesNotContain("dangerouslySetInnerHTML", File.ReadAllText(file), StringComparison.Ordinal);
        }
    }

    private static List<string> ApiUrls(string text) => ApiUrlPattern().Matches(text).Select(m => m.Groups[1].Value).Distinct().ToList();

    [GeneratedRegex(@"['`""](/api/[A-Za-z0-9/_\-]+)")]
    private static partial Regex ApiUrlPattern();

    [GeneratedRegex(@"label=""([1-8])\. ")]
    private static partial Regex NumberedLabels();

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
