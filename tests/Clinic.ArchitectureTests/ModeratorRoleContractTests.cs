using Clinic.SharedKernel.Security;
using Xunit;

namespace Clinic.ArchitectureTests;

/// <summary>
/// Source contract of the owner decision of 2026-11-03: a real MODERATOR role whose only job is intake (new Leads / direct patients
/// assigned to a Sales employee), with request types that cannot carry attribution, clinical or money data, and Sales / Reception
/// without any creation entry.
/// </summary>
public sealed class ModeratorRoleContractTests
{
    private static readonly string Root = FindRoot();

    [Fact]
    public void Moderator_is_the_fourth_server_side_role()
    {
        Assert.Equal(["MANAGER", "DOCTOR", "SALES_RECEPTION", "MODERATOR"], Roles.All);
        var migration = File.ReadAllText(Path.Combine(Root, "src", "Clinic.Persistence", "Migrations", "Sql", "Identity_ModeratorRole.up.sql"));
        Assert.Contains("INSERT INTO identity.roles (id, name) VALUES (gen_random_uuid(), 'MODERATOR');", migration, StringComparison.Ordinal);
        Assert.Contains("(VALUES ('Intake.SalesEmployees.Read'), ('Intake.Leads.Create'), ('Intake.Patients.Create'), ('Intake.DuplicateCheck')) AS k(key)\nWHERE r.name = 'MODERATOR';",
            migration.Replace("\r\n", "\n"), StringComparison.Ordinal);
        // Sales keeps every key it had (nothing is granted to or revoked from SALES_RECEPTION); creation moved to Manager-only keys.
        var statements = string.Join('\n', migration.Replace("\r\n", "\n").Split('\n').Where(l => !l.TrimStart().StartsWith("--", StringComparison.Ordinal)));
        Assert.DoesNotContain("SALES_RECEPTION", statements, StringComparison.Ordinal);
        Assert.DoesNotContain("DELETE", statements, StringComparison.Ordinal);
    }

    [Fact]
    public void Intake_requests_carry_only_the_allowed_fields()
    {
        static string[] Members(Type type) => type.GetProperties().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();
        var crm = typeof(Clinic.Modules.Crm.CrmModule).Assembly;
        var patients = typeof(Clinic.Modules.Patients.PatientsModule).Assembly;
        Assert.Equal(["Name", "Phone", "SalesEmployeeId"], Members(crm.GetType("Clinic.Modules.Crm.Features.Moderator.IntakeLeadRequest", true)!));
        Assert.Equal(["AgeYearsRecorded", "DateOfBirth", "FullName", "Phone", "SalesEmployeeId"],
            Members(patients.GetType("Clinic.Modules.Patients.Features.Moderator.IntakePatientRequest", true)!));
        Assert.Equal(["Id", "Name"],
            Members(typeof(Clinic.Modules.Staff.StaffModule).Assembly.GetType("Clinic.Modules.Staff.Features.Moderator.IntakeSalesEmployeeDto", true)!));
    }

    [Fact]
    public void Sales_creates_its_own_leads_registers_patients_and_the_moderator_has_its_own_workspace()
    {
        // Owner correction 2026-11-05: Sales / Reception registers patients; Owner decision 2026-11-27: and creates its own Leads.
        var salesPatients = File.ReadAllText(Web("src", "pages", "SalesPatientsPage.tsx"));
        Assert.Contains("can('Patients.Register') ?", salesPatients, StringComparison.Ordinal);
        Assert.Contains("تسجيل مريض جديد", salesPatients, StringComparison.Ordinal);
        var restore = File.ReadAllText(Path.Combine(Root, "src", "Clinic.Persistence", "Migrations", "Sql", "Identity_SalesPatientRegistration.up.sql"));
        Assert.Contains("SELECT r.id, 'Patients.Register' FROM identity.roles r WHERE r.name = 'SALES_RECEPTION';", restore, StringComparison.Ordinal);
        Assert.DoesNotContain("Crm.Leads.Create", restore, StringComparison.Ordinal);
        // Owner decision 2026-11-27: the Lead-creation key is granted to SALES_RECEPTION by its own migration (data only, nothing else).
        var grant = File.ReadAllText(Path.Combine(Root, "src", "Clinic.Persistence", "Migrations", "Sql", "Identity_SalesLeadCreation.up.sql"));
        Assert.Contains("SELECT r.id, 'Crm.Leads.Create' FROM identity.roles r WHERE r.name = 'SALES_RECEPTION';", grant, StringComparison.Ordinal);
        Assert.DoesNotContain("MODERATOR'", grant, StringComparison.Ordinal);
        Assert.DoesNotContain("DOCTOR'", grant, StringComparison.Ordinal);
        // One Leads page (Owner decision 2026-11-21) with ONE «إضافة عميل محتمل» button for whoever holds Crm.Leads.Create — Sales / Reception
        // and the Manager — opening one shared dialog (the Manager also picks the owner); the server enforces the key.
        var leadsPage = File.ReadAllText(Web("src", "pages", "LeadsPage.tsx"));
        Assert.Contains("actions={can('Crm.Leads.Create') ? (", leadsPage, StringComparison.Ordinal);
        Assert.Contains("<CreateLeadDialog manager={manager}", leadsPage, StringComparison.Ordinal);
        Assert.DoesNotContain("CreateLeadForm", leadsPage, StringComparison.Ordinal);

        var app = File.ReadAllText(Web("src", "App.tsx"));
        Assert.Contains("if (me.role === 'MODERATOR') {", app, StringComparison.Ordinal);
        Assert.Contains("<Route path=\"patients/new\" element={can('Patients.Register') ? <RegisterPatientPage /> : <Navigate to=\"/\" replace />} />", app,
            StringComparison.Ordinal);
        var nav = File.ReadAllText(Web("src", "lib", "nav.ts"));
        Assert.Contains("if (role === 'MODERATOR') {", nav, StringComparison.Ordinal);

        var moderator = File.ReadAllText(Web("src", "pages", "ModeratorPages.tsx"));
        foreach (var text in new[] { "إضافة عميل محتمل", "إضافة مريض", "موظف المبيعات المسؤول", "حفظ وإسناد", "/api/moderator/leads", "/api/moderator/patients" })
        {
            Assert.Contains(text, moderator, StringComparison.Ordinal);
        }

        Assert.Contains("تم تسجيل العميل وإسناده إلى", File.ReadAllText(Web("src", "lib", "intake.ts")), StringComparison.Ordinal);

        // Server side: Lead / patient creation needs the Manager-only creation keys.
        var crm = File.ReadAllText(Path.Combine(Root, "src", "Modules", "Clinic.Modules.Crm", "Features", "Sales", "SalesCrmEndpoints.cs"));
        Assert.Contains("sales.MapPost(\"/leads\", CreateLeadAsync).RequirePermission(PermissionKeys.CrmLeadsCreate)", crm, StringComparison.Ordinal);
        var salesPatientsApi = File.ReadAllText(Path.Combine(Root, "src", "Modules", "Clinic.Modules.Patients", "Features", "Sales", "SalesPatientEndpoints.cs"));
        Assert.Contains(".RequirePermission(PermissionKeys.PatientsRegister, PermissionKeys.PatientsIdentityWrite, PermissionKeys.PatientsContactWrite)",
            salesPatientsApi, StringComparison.Ordinal);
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
