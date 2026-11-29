using System.Text.RegularExpressions;
using Xunit;

namespace Clinic.ArchitectureTests;

/// <summary>
/// Source contract of the Doctor module (Owner decision 2026-10-31): the Doctor's navigation and start page, the removed Doctor finance
/// pages, the read-only schedule wording, the Manager-only schedule writes and the Doctor-safe live stream.
/// </summary>
public sealed partial class DoctorModuleContractTests
{
    private static readonly string Root = FindRoot();

    [Fact] // 7, 8: exactly three KPIs; Waiting list / My schedule live in the sidebar only (no duplicated home buttons)
    public void The_doctor_home_has_exactly_three_figures_and_no_duplicated_navigation()
    {
        var home = File.ReadAllText(Web("src", "pages", "home", "DoctorHome.tsx"));
        var kpis = File.ReadAllText(Web("src", "lib", "doctorDay.ts"));
        Assert.Equal(["في الانتظار الآن", "المؤكد اليوم", "مكتملة اليوم"], KpiLabels().Matches(kpis).Select(m => m.Groups[1].Value).ToArray());
        Assert.Single(Regex.Matches(home, "<StatCard ")); // one StatCard rendered per doctorKpis() item
        Assert.Contains("doctorKpis(day)", home, StringComparison.Ordinal);
        foreach (var removed in new[] { "قيد العلاج", "مواعيدي اليوم", "المتبقي اليوم", "navigate('/queue')", "navigate('/my-schedule')", "to=\"/queue\"", "to=\"/my-schedule\"", "my-work" })
        {
            Assert.DoesNotContain(removed, home, StringComparison.Ordinal);
        }
    }

    [Fact] // 9: the Doctor menu has no Finance or Salary item, and the Doctor-only finance page and route are gone
    public void The_doctor_has_no_finance_or_salary_navigation_or_route()
    {
        var nav = File.ReadAllText(Web("src", "lib", "nav.ts"));
        var doctorBranch = nav[nav.IndexOf("role === 'DOCTOR'", StringComparison.Ordinal)..nav.IndexOf("const groups", StringComparison.Ordinal)];
        Assert.Equal(["/", "/patients", "/queue", "/my-schedule"], Destinations().Matches(doctorBranch).Select(m => m.Groups[1].Value).ToArray());
        Assert.DoesNotContain("/my-work", nav, StringComparison.Ordinal);
        Assert.DoesNotContain("Payroll.Doctor.ReadOwn", nav, StringComparison.Ordinal);

        var app = File.ReadAllText(Web("src", "App.tsx"));
        Assert.DoesNotContain("my-work", app, StringComparison.Ordinal);
        Assert.DoesNotContain("MyWorkPage", app, StringComparison.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Web("src"), "*.ts*", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("/api/doctor/me/work-items", text, StringComparison.Ordinal);
            Assert.DoesNotContain("/api/doctor/me/payroll", text, StringComparison.Ordinal);
        }
    }

    [Fact] // 26, 28: «جدولي» is read-only; no wording implies the Doctor publishes availability; only the Manager route writes it
    public void The_doctor_schedule_is_read_only()
    {
        var page = File.ReadAllText(Web("src", "pages", "DoctorSchedulePage.tsx"));
        Assert.DoesNotContain("الإتاحة منشورة", page, StringComparison.Ordinal);
        Assert.DoesNotContain("working-hours", page, StringComparison.Ordinal);
        Assert.DoesNotContain("/availability", page, StringComparison.Ordinal);
        Assert.Contains("للعرض فقط", page, StringComparison.Ordinal);

        var doctorEndpoints = File.ReadAllText(Path.Combine(Root, "src", "Modules", "Clinic.Modules.Scheduling", "Features", "Doctor", "DoctorScheduleEndpoints.cs"));
        Assert.DoesNotContain("MapPut", doctorEndpoints, StringComparison.Ordinal);
        Assert.DoesNotContain("working-hours", doctorEndpoints, StringComparison.Ordinal);
        var managerEndpoints = File.ReadAllText(Path.Combine(Root, "src", "Modules", "Clinic.Modules.Scheduling", "Features", "Manager", "AvailabilityEndpoints.cs"));
        Assert.Matches(@"MapPut\(""/doctors/\{id:guid\}/working-hours""[^;]+SchedulingAvailabilityPublish", managerEndpoints.ReplaceLineEndings(" "));
    }

    [Fact] // 6, 29: the live day stream and its views use the Doctor DTOs only (no contact directory, no Sales notes)
    public void The_live_doctor_day_is_doctor_safe()
    {
        var day = File.ReadAllText(Path.Combine(Root, "src", "Modules", "Clinic.Modules.Scheduling", "Features", "Doctor", "DoctorDay.cs"));
        foreach (var forbidden in new[] { "IPatientContactDirectory", "Contracts.Contact", "SalesNotes", "Phone", "OriginalSales" })
        {
            Assert.DoesNotContain(forbidden, day, StringComparison.Ordinal);
        }

        Assert.Contains("DoesNotExtendSession", File.ReadAllText(Path.Combine(Root, "src", "Modules", "Clinic.Modules.Scheduling", "Features", "Doctor", "DoctorScheduleEndpoints.cs")),
            StringComparison.Ordinal);
        var live = File.ReadAllText(Web("src", "live", "DoctorLive.tsx"));
        foreach (var forbidden in new[] { "phone", "whatsapp", "crmNotes", "originalSales", "salesNotes" })
        {
            Assert.DoesNotContain(forbidden, live, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact] // 13, 16: Reception's finance view shows the plan, never the internal Lab Cost
    public void The_reception_plan_view_carries_no_lab_cost()
    {
        var plans = File.ReadAllText(Path.Combine(Root, "src", "Modules", "Clinic.Modules.Finance", "InstallmentPlans.cs"));
        var dto = plans[plans.IndexOf("public sealed record InstallmentPlanDto(", StringComparison.Ordinal)..];
        dto = dto[..dto.IndexOf(';')];
        foreach (var forbidden in new[] { "Lab", "Percentage", "Share", "Entitle" })
        {
            Assert.DoesNotContain(forbidden, dto, StringComparison.Ordinal);
        }

        var finance = File.ReadAllText(Web("src", "components", "PatientFinance.tsx"));
        Assert.DoesNotContain("fixed-lab", finance, StringComparison.Ordinal);
        Assert.DoesNotContain("labCovered", finance, StringComparison.Ordinal);
    }

    [Fact] // Owner decision 2026-11-01: the Doctor's Patients page uses Doctor endpoints only (search + «آخر المرضى» + «عرض المزيد»)
    public void The_doctor_patients_page_uses_only_doctor_endpoints()
    {
        var page = File.ReadAllText(Web("src", "pages", "doctor", "DoctorPatientsPage.tsx"));
        Assert.Equal(["/api/doctor/patients/recent", "/api/doctor/patients/search"],
            ApiRoutes().Matches(page).Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal).ToArray());
        foreach (var label in new[] { "آخر المرضى", "عرض المزيد", "فتح الملف" })
        {
            Assert.Contains(label, page, StringComparison.Ordinal);
        }

        foreach (var forbidden in new[] { "phone", "whatsapp", "email", "address", "crmNotes", "originalSales" })
        {
            Assert.DoesNotContain(forbidden, page, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("DoctorPatientsPage", File.ReadAllText(Web("src", "pages", "PatientsSearchPage.tsx")), StringComparison.Ordinal);
    }

    [Fact] // Owner decision 2026-11-01: the prescription builder is selection-first; «إضافة علاج غير موجود» is secondary and adds a
           // reusable clinic medicine (category, name, form, strength) instead of a one-off free-text line
    public void The_prescription_builder_is_catalog_first_and_adds_unlisted_medicines_to_the_clinic_catalog()
    {
        var builder = File.ReadAllText(Web("src", "components", "visit", "PrescriptionBuilder.tsx"));
        Assert.Contains("/api/doctor/prescription-catalog", builder, StringComparison.Ordinal);
        Assert.Contains("+ إضافة علاج غير موجود", builder, StringComparison.Ordinal);
        Assert.True(builder.IndexOf("<CatalogRow", StringComparison.Ordinal) < builder.IndexOf("<NewMedicineForm", StringComparison.Ordinal),
            "the catalog row comes before the fallback");
        var form = builder[builder.IndexOf("function NewMedicineForm", StringComparison.Ordinal)..builder.IndexOf("export function PrescriptionBuilder", StringComparison.Ordinal)];
        Assert.Contains("api.post<CatalogProduct>('/api/doctor/prescription-catalog/medicines'", form, StringComparison.Ordinal);
        foreach (var label in new[] { "فئة الدواء", "اسم الدواء", "الشكل", "الجرعة / التركيز" })
        {
            Assert.Contains($"<span>{label}</span>", form.Replace("<Pick label=\"", "<span>", StringComparison.Ordinal).Replace("\" value=", "</span> value=", StringComparison.Ordinal),
                StringComparison.Ordinal);
        }

        Assert.Contains("existingMedicine(catalog, medicine)", form, StringComparison.Ordinal); // a listed medicine is chosen, not added twice
        Assert.DoesNotContain("customRowItem", builder, StringComparison.Ordinal); // no one-off free-text line any more

        var panel = File.ReadAllText(Web("src", "components", "visit", "PrescriptionPanel.tsx"));
        Assert.Contains("<PrescriptionBuilder", panel, StringComparison.Ordinal);
        Assert.DoesNotContain("PrescriptionEditor", panel, StringComparison.Ordinal); // the old free-text editor is gone
        foreach (var file in new[] { panel, File.ReadAllText(Web("src", "pages", "doctor", "DoctorPatientWorkspace.tsx")) })
        {
            Assert.Contains("مخصص", file, StringComparison.Ordinal); // a custom item is always labelled where it is shown
        }
    }

    [Fact] // Owner decision 2026-11-01: «روشتة العلاج» is one row — category first, then drug, strength / form, times per day, duration,
           // quantity, instructions, «إضافة» — with no company step anywhere in the Doctor's prescribing flow
    public void The_rosheta_row_is_category_first_without_a_company_step()
    {
        var builder = File.ReadAllText(Web("src", "components", "visit", "PrescriptionBuilder.tsx"));
        var row = builder[builder.IndexOf("function CatalogRow", StringComparison.Ordinal)..builder.IndexOf("const forms", StringComparison.Ordinal)];
        Assert.Equal(["فئة الدواء", "الدواء", "الجرعة / التركيز / الشكل"], PickLabels().Matches(row).Select(m => m.Groups[1].Value).ToArray());
        Assert.True(row.IndexOf("<Regimen", StringComparison.Ordinal) > row.IndexOf("الجرعة / التركيز / الشكل", StringComparison.Ordinal));
        Assert.True(row.IndexOf("+ إضافة", StringComparison.Ordinal) > row.IndexOf("<Regimen", StringComparison.Ordinal));
        var regimen = builder[builder.IndexOf("function Regimen", StringComparison.Ordinal)..builder.IndexOf("const emptyRow", StringComparison.Ordinal)];
        Assert.Equal(["عدد المرات", "المدة", "الكمية", "التعليمات"], PickLabels().Matches(regimen).Select(m => m.Groups[1].Value).ToArray());

        var lib = File.ReadAllText(Web("src", "lib", "prescriptions.ts"));
        foreach (var source in new[] { builder, lib })
        {
            Assert.DoesNotContain(".manufacturer", source, StringComparison.Ordinal);
            Assert.DoesNotContain("الشركة", source, StringComparison.Ordinal);
            Assert.DoesNotContain("rx-product", source, StringComparison.Ordinal); // no grid of medicine cards
        }
    }

    [Fact] // Owner decision 2026-11-01: the visible name is exactly «روشتة العلاج»; no other spelling is left in the interface
    public void The_prescription_is_called_rosheta_everywhere_in_the_interface()
    {
        foreach (var file in Directory.EnumerateFiles(Web("src"), "*.ts*", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            foreach (var old in new[] { "وصفة", "وصفات", "الوصفة", "روشيتة", "روشيته" })
            {
                Assert.False(text.Contains(old, StringComparison.Ordinal), $"{Path.GetFileName(file)} still says «{old}»");
            }
        }

        foreach (var file in new[] { Web("src", "pages", "VisitPage.tsx"), Web("src", "components", "visit", "PrescriptionBuilder.tsx"),
            Web("src", "components", "visit", "VisitSummary.tsx"), Web("src", "pages", "doctor", "DoctorPatientWorkspace.tsx") })
        {
            Assert.Contains("روشتة العلاج", File.ReadAllText(file), StringComparison.Ordinal);
        }
    }

    [Fact] // Owner decisions 2026-11-01: drawn teeth, each its own checkbox with a selected state; Universal labels; the treatment type is
           // chosen first and decides the chart — baby teeth only for «أطفال», permanent teeth only otherwise, no manual toggle
    public void The_treatment_type_comes_first_and_decides_the_drawn_tooth_chart()
    {
        var chart = File.ReadAllText(Web("src", "components", "visit", "ToothChart.tsx"));
        Assert.Contains("chartLayout(dentition)", chart, StringComparison.Ordinal);
        Assert.Contains("role=\"checkbox\" aria-checked={selected}", chart, StringComparison.Ordinal);
        Assert.Contains("tooth-shape${selected ? ' selected' : ''}", chart, StringComparison.Ordinal);
        Assert.Contains("dentition: Dentition;", chart, StringComparison.Ordinal); // decided by the caller (the treatment), not inside the chart
        Assert.DoesNotContain("useState", chart, StringComparison.Ordinal); // no permanent / baby toggle
        Assert.DoesNotContain("تظهر الأسنان اللبنية فقط ضمن علاج الأطفال", chart, StringComparison.Ordinal);
        Assert.DoesNotContain("FDI", chart[chart.IndexOf("export function ToothChart", StringComparison.Ordinal)..], StringComparison.Ordinal); // never a visible FDI label
        Assert.Contains("layout.gums.upper", chart, StringComparison.Ordinal); // crowns set in the gums

        var panel = File.ReadAllText(Web("src", "components", "visit", "AddTreatmentPanel.tsx"));
        Assert.True(panel.IndexOf("id=\"step-procedure\"", StringComparison.Ordinal) < panel.IndexOf("id=\"step-tooth\"", StringComparison.Ordinal),
            "the treatment type is step 1, the tooth / area step 2");
        Assert.Contains("const tooth = toothStep(groupKey, type);", panel, StringComparison.Ordinal);
        Assert.Contains("dentition={tooth.dentition}", panel, StringComparison.Ordinal);
        Assert.Contains("teethForFlow(teeth, key === 'pediatric')", panel, StringComparison.Ordinal);
        var teeth = File.ReadAllText(Web("src", "lib", "teeth.ts"));
        Assert.Contains("const dentition = dentitionFor(groupKey === 'pediatric');", teeth, StringComparison.Ordinal);

        var visit = File.ReadAllText(Web("src", "pages", "VisitPage.tsx"));
        Assert.True(visit.IndexOf("{ id: 'step-procedure', label: 'نوع العلاج'", StringComparison.Ordinal) < visit.IndexOf("{ id: 'step-tooth'", StringComparison.Ordinal));

        // Stored teeth are shown with the same quadrant-qualified labels wherever the Doctor reads them (Owner decision 2026-11-13: a
        // bare «1» is four different teeth): through teethText / caseWhere, never by joining the stored codes.
        foreach (var file in new[] { Web("src", "components", "visit", "TreatmentCard.tsx"), Web("src", "components", "visit", "VisitSummary.tsx"),
            Web("src", "pages", "doctor", "DoctorPatientWorkspace.tsx"), Web("src", "components", "visit", "AddTreatmentPanel.tsx") })
        {
            var text = File.ReadAllText(file);
            Assert.True(text.Contains("teethText(", StringComparison.Ordinal) || text.Contains("caseWhere(", StringComparison.Ordinal), Path.GetFileName(file));
            Assert.DoesNotContain("teeth.join(", text, StringComparison.Ordinal);
        }
    }

    [Fact] // Owner decision 2026-11-01: every treatment type has its own illustration (no shared generic tooth icon on the cards)
    public void Every_treatment_type_has_its_own_illustration()
    {
        var groups = GroupKeys().Matches(File.ReadAllText(Web("src", "lib", "procedures.ts"))).Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(10, groups.Length);
        var icons = File.ReadAllText(Web("src", "components", "visit", "TreatmentIcons.tsx"));
        foreach (var key in groups)
        {
            Assert.Contains($"  {key}: (", icons, StringComparison.Ordinal);
        }

        var panel = File.ReadAllText(Web("src", "components", "visit", "AddTreatmentPanel.tsx"));
        Assert.Contains("<TreatmentIcon group={g.key} />", panel, StringComparison.Ordinal);
        Assert.DoesNotContain("<Icon name=\"tooth\" size={18} />", panel, StringComparison.Ordinal);
    }

    [Fact] // Owner decisions 2026-11-01: the Visit workspace shows only the current Visit's work — no «متابعة حالة قائمة» block — and
           // every treatment detail is filled BEFORE «إضافة العلاج إلى الزيارة», which is the only action that saves
    public void Treatments_are_prepared_in_the_form_and_saved_by_one_add_without_a_previous_case_block()
    {
        var panel = File.ReadAllText(Web("src", "components", "visit", "AddTreatmentPanel.tsx"));
        foreach (var gone in new[] { "متابعة حالة قائمة", "تسجيل عمل في هذه الزيارة", "continue-cases", "continueCase", "treatment-cases", "{ caseId }",
            "لا توجد تفاصيل إضافية", "بعد الإضافة تُستكمل في بطاقة العلاج" })
        {
            Assert.DoesNotContain(gone, panel, StringComparison.Ordinal);
        }

        foreach (var page in new[] { Web("src", "pages", "VisitPage.tsx"), Web("src", "styles.css") })
        {
            Assert.DoesNotContain("continue-cases", File.ReadAllText(page), StringComparison.Ordinal);
            Assert.DoesNotContain("متابعة حالة قائمة", File.ReadAllText(page), StringComparison.Ordinal);
        }

        // The details are part of the form (canals, today's steps, implant), shown as soon as the procedure is chosen.
        Assert.Contains("{plan?.rootCanal && <RootCanalDraft", panel, StringComparison.Ordinal);
        Assert.Contains("{plan.implant && <ImplantDraftFields", panel, StringComparison.Ordinal);
        Assert.Contains("<CanalEditor rows={extras.canals}", panel, StringComparison.Ordinal);

        // Nothing is sent while preparing: every request of the panel lives in submit() («إضافة العلاج إلى الزيارة»).
        var submit = panel[panel.IndexOf("async function submit", StringComparison.Ordinal)..panel.IndexOf("const where =", StringComparison.Ordinal)];
        Assert.Equal(Regex.Matches(panel, @"\bapi\.(get|post|put)\b").Count, Regex.Matches(submit, @"\bapi\.(get|post|put)\b").Count);
        Assert.Contains("followUpCalls(plan, extras, visit.id, added.case.id)", submit, StringComparison.Ordinal);
    }

    [Fact] // Owner decision 2026-11-01: «أطفال» stays Arabic, its procedures are English; a procedure with nothing to fill has no details block
    public void Pediatric_procedures_are_english_and_skip_the_empty_details_block()
    {
        var procedures = File.ReadAllText(Web("src", "lib", "procedures.ts"));
        Assert.Matches(@"key: 'pediatric',\s*label: 'أطفال'", procedures); // the category itself stays Arabic

        // One naming rule on the server for every role (Doctor, Sales / Reception, Manager, Finance): no second mapping in the interface.
        var contracts = File.ReadAllText(Path.Combine(Root, "src", "Modules", "Clinic.Modules.Clinical", "Contracts", "ClinicalContracts.cs"));
        foreach (var english in new[] { "\"Pulpotomy\"", "\"Pulpectomy\"", "\"Space Maintainer\"", "\"Stainless Steel Crown\"", "\"Extraction\"", "\"Zircon Crown\"", "\"Other\"" })
        {
            Assert.Contains(english, contracts, StringComparison.Ordinal);
        }

        foreach (var file in Directory.EnumerateFiles(Web("src"), "*.ts*", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain("'Stainless Steel Crown'", File.ReadAllText(file), StringComparison.Ordinal);
        }

        var panel = File.ReadAllText(Web("src", "components", "visit", "AddTreatmentPanel.tsx"));
        Assert.Contains("const showDetails = !(plan && !plan.hasDetails);", panel, StringComparison.Ordinal); // no empty «تفاصيل العلاج» block
        Assert.Contains("{showDetails && (", panel, StringComparison.Ordinal);
        Assert.DoesNotContain("(أطفال)", panel, StringComparison.Ordinal);
    }

    [Fact] // Owner decision 2026-11-01: Post & Core is removed from the Doctor workflow — no button, action or step anywhere in the visit
    public void Post_and_core_is_not_offered_anywhere_in_the_visit_workflow()
    {
        foreach (var file in new[] { Web("src", "components", "visit", "TreatmentCard.tsx"), Web("src", "components", "visit", "AddTreatmentPanel.tsx"),
            Web("src", "components", "visit", "CanalEditor.tsx"), Web("src", "lib", "treatmentDraft.ts"), Web("src", "lib", "procedures.ts"),
            Web("src", "pages", "VisitPage.tsx") })
        {
            var text = File.ReadAllText(file);
            foreach (var term in new[] { "PostAndCore", "الوتد", "postAndCore", "Post & Core" })
            {
                Assert.False(text.Contains(term, StringComparison.Ordinal), $"{Path.GetFileName(file)} still offers «{term}»");
            }
        }

        // Only a step of the root canal's own list can be completed from the card; an older Post & Core row is shown as history only.
        Assert.Contains("rootCanalSteps.includes(s.stepCode)", File.ReadAllText(Web("src", "components", "visit", "TreatmentCard.tsx")), StringComparison.Ordinal);
        var service = File.ReadAllText(Path.Combine(Root, "src", "Modules", "Clinic.Modules.Clinical", "Infrastructure", "TreatmentService.cs"));
        Assert.DoesNotContain("StepCode = stepCode, Status = StepStatuses.Pending", service, StringComparison.Ordinal); // the server never creates a step
    }

    [Fact] // Owner decision 2026-11-01: expense categories come from the server only — no category list in the interface to drift from it
    public void Expense_categories_are_never_hard_coded_in_the_interface()
    {
        // Owner decision 2026-11-21: the Sales entry (page and Daily Sheet dialog) is one shared component that reads the server's list.
        var expenses = File.ReadAllText(Web("src", "pages", "ExpensesPages.tsx"));
        var entry = File.ReadAllText(Web("src", "components", "expenses", "ExpenseEntry.tsx"));
        Assert.Contains("'/api/sales/expenses/allowed-categories'", entry, StringComparison.Ordinal);
        Assert.Contains("useExpenseEntry", expenses, StringComparison.Ordinal);
        Assert.Contains("'/api/manager/expense-categories'", expenses, StringComparison.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Web("src"), "*.ts*", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            foreach (var name in new[] { "مواد تعقيم ومكافحة العدوى", "مستلزمات تركيبات وطبعات", "إنترنت واتصالات", "غازات وأكسجين", "خامات / مستلزمات طبية" })
            {
                Assert.False(text.Contains(name, StringComparison.Ordinal), $"{Path.GetFileName(file)} hard-codes the category «{name}»");
            }
        }

        var migration = File.ReadAllText(Path.Combine(Root, "src", "Clinic.Persistence", "Migrations", "Sql", "Expenses_OperatingCategories.up.sql"));
        Assert.DoesNotMatch(@"(?i)\bDELETE\s+FROM\b", migration); // history is never removed
        Assert.DoesNotMatch(@"(?i)\bSET\s+name\s*=", migration); // nor renamed
        Assert.DoesNotContain("أكسجين", migration, StringComparison.Ordinal);
    }

    [Fact] // Owner decision 2026-11-01: Sales / Reception has no «راتبي» page — no menu item, no route, no call to a self-payroll API
    public void Sales_has_no_salary_self_view()
    {
        var nav = File.ReadAllText(Web("src", "lib", "nav.ts"));
        Assert.DoesNotContain("راتبي", nav, StringComparison.Ordinal);
        Assert.DoesNotContain("Payroll.Sales.ReadOwn", nav, StringComparison.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Web("src"), "*.ts*", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            Assert.False(text.Contains("my-payroll", StringComparison.Ordinal), $"{Path.GetFileName(file)} still links the removed «راتبي» page");
            Assert.False(text.Contains("/api/sales/me/payroll", StringComparison.Ordinal), $"{Path.GetFileName(file)} still calls the removed self-payroll API");
            Assert.False(text.Contains("MyPayrollPage", StringComparison.Ordinal), $"{Path.GetFileName(file)} still has the removed page");
        }

        // The Manager's payroll page and its routes stay.
        Assert.Contains("PayrollPage", File.ReadAllText(Web("src", "App.tsx")), StringComparison.Ordinal);
        var payroll = File.ReadAllText(Path.Combine(Root, "src", "Modules", "Clinic.Modules.Payroll", "Features", "PayrollEndpoints.cs"));
        Assert.DoesNotContain("\"/me/payroll\"", payroll, StringComparison.Ordinal);
        Assert.Contains("PayrollSalesManageAll", payroll, StringComparison.Ordinal);
    }

    [Fact] // Owner decision 2026-11-01: root canals are numbered قناة 1–5 with the working length only — no anatomical names, no file size
    public void Root_canal_measurements_are_numbered_canals_with_the_working_length_only()
    {
        var card = File.ReadAllText(Web("src", "components", "visit", "TreatmentCard.tsx"));
        var canals = File.ReadAllText(Web("src", "components", "visit", "CanalEditor.tsx")); // one editor: the add form and the treatment card
        Assert.Contains("canalLabel(r.canalNumber)", canals, StringComparison.Ordinal);
        Assert.Contains("addCanal(rows)", canals, StringComparison.Ordinal);
        Assert.Contains("removeCanal(rows, r.canalNumber)", canals, StringComparison.Ordinal);
        Assert.DoesNotContain("<select", canals, StringComparison.Ordinal); // the number is never chosen by hand
        Assert.Contains("<CanalEditor", card, StringComparison.Ordinal);
        foreach (var source in new[] { card, canals, File.ReadAllText(Web("src", "lib", "canals.ts")) })
        {
            foreach (var term in new[] { "شدقي", "حنكي", "أنسي", "لساني", "MB", "DB", "حجم الملف", "fileSize", "file_size" })
            {
                Assert.DoesNotContain(term, source, StringComparison.Ordinal);
            }
        }
    }

    [GeneratedRegex(@"key: '([a-z]+)',\s*label: ")]
    private static partial Regex GroupKeys();

    [GeneratedRegex(@"<Pick label=""([^""]+)""")]
    private static partial Regex PickLabels();

    [GeneratedRegex(@"[`'](/api/[a-z\-/]+)")]
    private static partial Regex ApiRoutes();

    [GeneratedRegex(@"label: '([^']+)'")]
    private static partial Regex KpiLabels();

    [GeneratedRegex(@"to: '([^']+)'")]
    private static partial Regex Destinations();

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
