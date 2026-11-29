using System.Reflection;
using Clinic.Modules.Patients;
using Clinic.Modules.Reports;
using Clinic.SharedKernel.Security;
using Xunit;

namespace Clinic.ArchitectureTests;

/// <summary>
/// Owner decisions of 2026-11-21 ("master workflows"): the narrow, Owner-approved exception that lets Sales / Reception read the internal
/// lab / implant expenses stays narrow; the Daily Sheet's expense list carries operating expenses only; the registration request keeps
/// FR-PAT-001's "no medical field" (the intake travels beside it); the reschedule dialog never sends an appointment type.
/// </summary>
public sealed class MasterWorkflowsContractTests
{
    private static readonly string Root = FindRoot();
    private static readonly Assembly Reports = typeof(ReportsModule).Assembly;

    private static string[] Members(string typeName, Assembly assembly) =>
        assembly.GetTypes().Single(t => t.IsPublic && t.Name == typeName).GetProperties().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();

    [Fact] // the sheets carry exactly the approved columns: never a Doctor share / percentage, entitlement, covered amount, price or payment
    public void Lab_expense_sheet_dtos_carry_only_the_approved_members()
    {
        Assert.Equal(
            new[]
            {
                "Date", "DoctorId", "DoctorName", "LabExpense", "Material", "Patient", "ProcedureCode", "ProcedureName", "ProsthesisType", "Revised",
                "TreatmentCaseId",
            },
            Members("LabExpenseRow", Reports));
        Assert.Equal(
            new[]
            {
                // Owner decision 2026-11-27: Crown / Abutment / Screw; the earlier breakdown keeps its own names (never relabelled).
                "Abutment", "CostKind", "Crown", "Date", "DoctorId", "DoctorName", "EarlierAccessories", "EarlierImplantFixture", "EarlierTarboosh", "Patient",
                "Revised", "Screw", "Total", "TreatmentCaseId",
            },
            Members("ImplantExpenseRow", Reports));
        Assert.Equal(
            new[] { "DoctorId", "Doctors", "From", "Page", "PageSize", "Query", "Rows", "To", "Total", "TotalCount", "WithoutExpense" },
            Members("LabExpenseSheetDto", Reports));
        Assert.Equal(
            new[]
            {
                "AbutmentTotal", "CrownTotal", "DoctorId", "Doctors", "From", "Page", "PageSize", "Query", "Rows", "ScrewTotal", "To", "Total", "TotalCount",
                "WithoutBreakdownCount", "WithoutBreakdownTotal", "WithoutExpense",
            },
            Members("ImplantExpenseSheetDto", Reports));
        Assert.Equal(new[] { "FullName", "Id", "IsActive" }, Members("SheetDoctorOption", Reports)); // never a percentage or share
        Assert.Equal(new[] { "FullName", "Id", "PatientCode" }, Members("DashboardPatientRef", Reports)); // no phone on these sheets
        Assert.Equal(new[] { "Amount", "Category", "Description", "Id", "RecordedAt" }, Members("DailySheetExpense", Reports));
    }

    [Fact] // the read key is mapped to Sales / Reception and the Manager only, and it never writes
    public void The_lab_expense_read_key_is_granted_to_sales_and_manager_only()
    {
        Assert.Equal("Reports.LabExpenses.Read", PermissionKeys.ReportsLabExpensesRead);
        Assert.DoesNotContain(PermissionKeys.ReportsLabExpensesRead, PermissionKeys.ContactBearing);
        var sql = File.ReadAllText(Path.Combine(Root, "src", "Clinic.Persistence", "Migrations", "Sql", "Identity_LabExpenseSheetsPermission.up.sql"));
        Assert.Contains("r.name IN ('SALES_RECEPTION', 'MANAGER')", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("DOCTOR'", sql.Replace("never mapped to DOCTOR", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        var reports = File.ReadAllText(Path.Combine(Root, "src", "Modules", "Clinic.Modules.Reports", "ReportsModule.cs"));
        var map = reports[reports.IndexOf("private static void MapLabExpenseSheets", StringComparison.Ordinal)..];
        map = map[..map.IndexOf("\n    }", StringComparison.Ordinal)];
        Assert.DoesNotContain("MapPost", map, StringComparison.Ordinal);
        Assert.DoesNotContain("MapPut", map, StringComparison.Ordinal);
    }

    [Fact] // FR-PAT-001 unchanged: the registration request itself has no medical member; the intake is the existing structured record
    public void Registration_keeps_its_fields_and_the_intake_travels_beside_it()
    {
        var patients = typeof(PatientsModule).Assembly;
        var register = Members("RegisterPatientRequest", patients);
        Assert.DoesNotContain(register, m => m.StartsWith("Has", StringComparison.Ordinal) || m.Contains("Medical", StringComparison.Ordinal));
        Assert.Equal(new[] { "MedicalHistory", "Patient" }, Members("RegisterPatientWithIntakeRequest", patients));
        Assert.Equal(14, Members("MedicalHistoryIntakeRequest", patients).Length); // exactly the confirmed questions, none invented
    }

    [Fact] // the reschedule dialog: the booking form's controls, no appointment type; the Moderator's form has no intake section
    public void The_reschedule_dialog_sends_no_type_and_the_moderator_form_has_no_intake()
    {
        var dialog = File.ReadAllText(Path.Combine(Root, "src", "web", "src", "components", "appointments", "RescheduleDialog.tsx"));
        Assert.DoesNotContain("kind", dialog, StringComparison.Ordinal);
        Assert.DoesNotContain("نوع الموعد", dialog, StringComparison.Ordinal);
        Assert.Contains("DateField", dialog, StringComparison.Ordinal);
        Assert.Contains("TimeField", dialog, StringComparison.Ordinal);
        var moderator = File.ReadAllText(Path.Combine(Root, "src", "web", "src", "pages", "ModeratorPages.tsx"));
        Assert.DoesNotContain("MedicalAnswersFields", moderator, StringComparison.Ordinal);
        Assert.DoesNotContain("medical-history", moderator, StringComparison.Ordinal);
    }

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
