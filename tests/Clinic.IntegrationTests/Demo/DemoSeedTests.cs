using System.Net;
using System.Text.Json;
using Clinic.DemoSeed;
using Clinic.IntegrationTests.Infrastructure;
using Clinic.Persistence.Operations;
using Npgsql;
using Xunit;

namespace Clinic.IntegrationTests.Demo;

/// <summary>
/// One real run of the development demo tool against a throwaway database, then checks of what it produced: the dataset covers every
/// frozen status, the ledger invariants hold, the privacy boundaries hold on the demo data, a second run changes nothing and the
/// tool's guard refuses anything that is not a local Development database.
/// </summary>
public sealed class DemoSeedFixture : IAsyncLifetime
{
    public TestDatabase Database { get; private set; } = null!;
    public ClinicApiFactory Factory { get; private set; } = null!;
    public int FirstRunExitCode { get; private set; } = -1;

    public async ValueTask InitializeAsync()
    {
        Database = await TestDatabase.CreateAsync();
        FirstRunExitCode = await DemoSeeder.RunAsync(Database.ConnectionFor("clinic_app"));
        Factory = new ClinicApiFactory(Database);
    }

    public async ValueTask DisposeAsync()
    {
        if (Factory is not null)
        {
            await Factory.DisposeAsync();
        }

        if (Database is not null)
        {
            await Database.DisposeAsync();
        }
    }

    public async Task<ApiClient> LoginAsync(string userName)
    {
        var client = Factory.CreateApiClient();
        await client.LoginOrThrowAsync(userName, DemoSeeder.DefaultPassword);
        return client;
    }
}

public sealed class DemoSeedTests(DemoSeedFixture demo) : IClassFixture<DemoSeedFixture>
{
    private TestDatabase Db => demo.Database;

    [Fact]
    public void The_first_run_finished_successfully() => Assert.Equal(0, demo.FirstRunExitCode);

    [Fact] // idempotent: the second run recognizes the demo marker and adds nothing
    public async Task A_second_run_changes_nothing()
    {
        var before = await CountsAsync();
        Assert.Equal(0, await DemoSeeder.RunAsync(Db.ConnectionFor("clinic_app")));
        Assert.Equal(before, await CountsAsync());
        Assert.EndsWith("(بيانات تجريبية)", (await Db.ColumnAsync("SELECT value FROM configuration.settings WHERE key = 'clinic_name'")).Single());
    }

    private async Task<string> CountsAsync() => string.Join("|", await Db.ColumnAsync("""
        SELECT (SELECT count(*) FROM patients.patients) || ',' || (SELECT count(*) FROM scheduling.appointments) || ',' ||
               (SELECT count(*) FROM clinical.visits) || ',' || (SELECT count(*) FROM finance.payments) || ',' ||
               (SELECT count(*) FROM identity.users) || ',' || (SELECT count(*) FROM crm.leads) || ',' ||
               (SELECT count(*) FROM expenses.clinic_expenses)
        """));

    [Fact] // the demo clinic has 8 Doctors (1 surgeon, 1 orthodontist, 6 general), 3 Sales, 4 Assistants and one Moderator account
    public async Task The_staff_structure_matches_the_clinic()
    {
        Assert.Equal(new[] { "جراحة الفم والأسنان:1", "تقويم الأسنان:1", "طب أسنان عام:6" }.Order(),
            (await Db.ColumnAsync("SELECT specialty || ':' || count(*) FROM staff.doctors GROUP BY specialty")).Order());
        Assert.Equal(3, await Db.ScalarAsync<long>("SELECT count(*) FROM staff.sales_employees"));
        Assert.Equal(4, await Db.ScalarAsync<long>("SELECT count(*) FROM staff.assistants"));
        Assert.Equal(1, await Db.ScalarAsync<long>("SELECT count(*) FROM staff.doctors WHERE NOT is_active"));
        Assert.Equal(1, await Db.ScalarAsync<long>("SELECT count(*) FROM staff.sales_employees WHERE NOT is_active"));
        // Assistants have no account: users = 1 Manager + 8 Doctors + 3 Sales + 1 Moderator (Owner decision 2026-11-03).
        Assert.Equal(13, await Db.ScalarAsync<long>("SELECT count(*) FROM identity.users"));
    }

    [Fact] // doctor.demo and sales.demo are linked to real staff records; the three demo accounts sign in
    public async Task The_demo_accounts_sign_in_and_are_linked_to_real_staff()
    {
        Assert.Equal(1, await Db.ScalarAsync<long>("SELECT count(*) FROM staff.doctors d JOIN identity.users u ON u.id = d.user_id WHERE u.user_name = 'doctor.demo' AND d.is_active"));
        Assert.Equal(1, await Db.ScalarAsync<long>("SELECT count(*) FROM staff.sales_employees s JOIN identity.users u ON u.id = s.user_id WHERE u.user_name = 'sales.demo' AND s.is_active"));

        foreach (var (user, role) in new[] { ("manager", "MANAGER"), ("doctor.demo", "DOCTOR"), ("sales.demo", "SALES_RECEPTION"), ("moderator.demo", "MODERATOR") })
        {
            using var client = await demo.LoginAsync(user);
            var me = await Http.JsonAsync(await client.GetAsync("/api/me"));
            Assert.Equal(role, me.GetProperty("role").GetString());
        }

        // The Moderator has no staff record and owns no clinical or financial work: it only registered the Leads and the direct
        // patients, each assigned to a Sales employee (Lead-converted patients keep their Lead's Original Sales and no responsible one).
        Assert.Equal(0, await Db.ScalarAsync<long>("""
            SELECT (SELECT count(*) FROM staff.sales_employees s JOIN identity.users u ON u.id = s.user_id WHERE u.user_name = 'moderator.demo')
                 + (SELECT count(*) FROM staff.doctors d JOIN identity.users u ON u.id = d.user_id WHERE u.user_name = 'moderator.demo')
            """));
        Assert.Equal(0, await Db.ScalarAsync<long>("""
            SELECT count(*) FROM crm.leads l JOIN identity.users u ON u.id = l.created_by_user_id WHERE u.user_name <> 'moderator.demo'
            """));
        Assert.Equal(0, await Db.ScalarAsync<long>("""
            SELECT count(*) FROM patients.patient_contacts c
            WHERE (c.patient_source = 'WalkIn') <> (c.responsible_sales_employee_id IS NOT NULL)
            """));
        Assert.Equal(0, await Db.ScalarAsync<long>("""
            SELECT (SELECT count(*) FROM scheduling.appointments a JOIN identity.users u ON u.id = a.created_by_user_id WHERE u.user_name = 'moderator.demo')
                 + (SELECT count(*) FROM finance.payments p JOIN identity.users u ON u.id = p.received_by_user_id WHERE u.user_name = 'moderator.demo')
            """));
    }

    [Fact] // every frozen status has a demo example
    public async Task Every_frozen_status_is_represented()
    {
        Assert.Equal(["Cancelled", "Completed", "Confirmed", "InTreatment", "NoShow", "Rescheduled", "Scheduled"],
            (await Db.ColumnAsync("SELECT DISTINCT status FROM scheduling.appointments ORDER BY 1")));
        Assert.Equal(0, await Db.ScalarAsync<long>("SELECT count(*) FROM crm.follow_ups")); // no manual follow-ups (owner decision 2026-11-03)
        Assert.Equal(["Booked", "CallLater", "Contacted", "Converted", "Interested", "New", "NoAnswer", "NotInterested"],
            await Db.ColumnAsync("SELECT DISTINCT status FROM crm.leads ORDER BY 1"));
        Assert.Equal(["Finalized", "InProgress"], await Db.ColumnAsync("SELECT DISTINCT status FROM clinical.visits ORDER BY 1"));
        // Operating costs across the clinic's categories (Owner decision 2026-11-01), the item itself in the description.
        Assert.Superset(new HashSet<string> { "مستلزمات طبية", "مواد تعقيم ومكافحة العدوى", "أدوية", "مسكنات", "مواد حشو", "غاز", "صيانة وإصلاح", "كهرباء" },
            (await Db.ColumnAsync("SELECT DISTINCT c.name FROM expenses.clinic_expenses e JOIN expenses.expense_categories c ON c.id = e.category_id")).ToHashSet());

        using var sales = await demo.LoginAsync("sales.demo");
        foreach (var state in new[] { "Pending", "Sent", "Submitted" })
        {
            var queue = await Http.JsonAsync(await sales.GetAsync($"/api/sales/feedback-requests?status={state}"));
            Assert.True(queue.GetArrayLength() > 0, $"no {state} feedback request");
        }

        // Arrival is an event, never a status: arrivals exist and no appointment has an Arrived / Waiting status.
        Assert.True(await Db.ScalarAsync<long>("SELECT count(*) FROM scheduling.appointment_arrivals WHERE voided_at IS NULL") > 0);
        Assert.Equal(0, await Db.ScalarAsync<long>("SELECT count(*) FROM scheduling.appointments WHERE status IN ('Arrived', 'Waiting')"));
    }

    [Fact] // 40–60 synthetic patients; Walk-In has no Original Sales and Lead-sourced patients have one
    public async Task Patients_follow_the_origin_rules()
    {
        var patients = await Db.ScalarAsync<long>("SELECT count(*) FROM patients.patients");
        Assert.InRange(patients, 40, 60);
        Assert.Equal(0, await Db.ScalarAsync<long>("SELECT count(*) FROM patients.patient_contacts WHERE patient_source = 'WalkIn' AND original_sales_employee_id IS NOT NULL"));
        Assert.Equal(0, await Db.ScalarAsync<long>("SELECT count(*) FROM patients.patient_contacts WHERE patient_source = 'Lead' AND original_sales_employee_id IS NULL"));
        Assert.True(await Db.ScalarAsync<long>("SELECT count(*) FROM patients.patient_contacts WHERE patient_source = 'WalkIn'") > 0);
        Assert.True(await Db.ScalarAsync<long>("SELECT count(*) FROM patients.patient_contacts WHERE patient_source = 'Lead'") > 0);
        Assert.True(await Db.ScalarAsync<long>("SELECT count(*) FROM patients.patients WHERE chief_complaint IS NOT NULL") > 10);
        Assert.True(await Db.ScalarAsync<long>("SELECT count(*) FROM patients.patient_medical_histories") > 10);
    }

    [Fact] // all the money the demo created satisfies every ledger invariant, for the application and for the backup role
    public async Task The_ledger_invariants_hold()
    {
        foreach (var role in new[] { "clinic_app", "clinic_backup" })
        {
            await using var connection = new NpgsqlConnection(Db.ConnectionFor(role));
            var results = await OperationalChecks.RunIntegrityAsync(connection, CancellationToken.None);
            Assert.True(results.Count >= 10);
            Assert.All(results, r => Assert.True(r.Violations == 0, $"{role}: {r.Check} = {r.Violations}"));
        }

        Assert.True(await Db.ScalarAsync<long>("SELECT count(*) FROM finance.payments") > 50);
        Assert.True(await Db.ScalarAsync<long>("SELECT count(*) FROM finance.patient_credit_entries") > 0);
    }

    [Fact] // Fixed Lab with Lab-first priority and a pending Doctor entitlement; the three Orthodontic cases and a PriceChange installment
    public async Task Lab_and_orthodontic_examples_exist_and_work_through_the_api()
    {
        using var manager = await demo.LoginAsync("manager");
        var pending = await Http.JsonAsync(await manager.GetAsync("/api/manager/finance/pending-entitlements"));
        Assert.True(pending.GetArrayLength() > 0, "no pending Doctor entitlement");
        Assert.True(await Db.ScalarAsync<long>("SELECT count(*) FROM finance.fixed_lab_revisions") >= 4);
        Assert.True(await Db.ScalarAsync<long>("SELECT count(DISTINCT treatment_case_id) FROM finance.fixed_lab_revisions") >= 4);

        using var sales = await demo.LoginAsync("sales.demo");
        var orthoPatients = await Db.ColumnAsync("SELECT c.patient_id FROM finance.patient_charges c JOIN orthodontics.ortho_cases o ON o.charge_id = c.id");
        Assert.Equal(3, orthoPatients.Count);
        var cases = 0;
        foreach (var patientId in orthoPatients)
        {
            cases += (await Http.JsonAsync(await sales.GetAsync($"/api/sales/orthodontic-cases?patientId={patientId}"))).GetArrayLength();
        }

        Assert.Equal(3, cases);
        Assert.Equal(1, await Db.ScalarAsync<long>("SELECT count(*) FROM orthodontics.ortho_installments WHERE origin = 'PriceChange'"));
    }

    [Fact] // the privacy boundaries hold on the demo data: the Doctor never receives contact / CRM / Original Sales, Sales never receives clinical notes
    public async Task Privacy_boundaries_hold_on_the_demo_data()
    {
        using var doctor = await demo.LoginAsync("doctor.demo");
        var patientId = await Db.ScalarAsync<Guid>("SELECT patient_id FROM clinical.visits v JOIN staff.doctors d ON d.id = v.doctor_id JOIN identity.users u ON u.id = d.user_id WHERE u.user_name = 'doctor.demo' LIMIT 1");
        var doctorViews = new List<string>
        {
            await Raw(doctor, $"/api/doctor/patients/{patientId}"),
            await Raw(doctor, "/api/doctor/queue"),
            await Raw(doctor, $"/api/doctor/schedule?weekStart={DateOnly.FromDateTime(DateTime.UtcNow):yyyy-MM-dd}"),
            await Raw(doctor, "/api/doctor/today"),
            await Raw(doctor, $"/api/doctor/patients/{patientId}/timeline"),
            await Raw(doctor, $"/api/doctor/patients/{patientId}/medical-history"),
        };
        foreach (var view in doctorViews)
        {
            Assert.DoesNotContain("0100000", view);          // synthetic phone range
            Assert.DoesNotContain("@example.com", view);      // synthetic emails
            Assert.DoesNotContain("بيانات تجريبية", view);     // the CRM note carries this marker
            Assert.DoesNotContain("originalSales", view, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("crmNotes", view, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("whatsapp", view, StringComparison.OrdinalIgnoreCase);
        }

        using var sales = await demo.LoginAsync("sales.demo");
        var visitId = await Db.ScalarAsync<Guid>("SELECT id FROM clinical.visits WHERE status = 'Finalized' AND clinical_notes IS NOT NULL LIMIT 1");
        var clinicalNote = await Db.ScalarAsync<string>($"SELECT clinical_notes FROM clinical.visits WHERE id = '{visitId}'");
        var salesViews = new List<string>
        {
            await Raw(sales, $"/api/sales/patients/{patientId}"),
            await Raw(sales, $"/api/sales/patients/{patientId}/timeline"),
            await Raw(sales, "/api/sales/referrals"),
            await Raw(sales, "/api/sales/dashboard"),
            await Raw(sales, "/api/sales/appointments"),
        };
        foreach (var view in salesViews)
        {
            Assert.DoesNotContain(clinicalNote!, view);
            Assert.DoesNotContain("تقييم العظم المتاح", view);   // Doctor referral notes
            Assert.DoesNotContain("Brufen", view);               // prescription details
            Assert.DoesNotContain("canalNumber", view);          // root canal measurements
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await sales.GetAsync($"/api/doctor/visits/{visitId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await doctor.GetAsync("/api/doctor/me/work-items")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await doctor.GetAsync("/api/doctor/me/payroll")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await sales.GetAsync("/api/sales/me/payroll")).StatusCode); // no «راتبي» self-view
        Assert.Equal(HttpStatusCode.Forbidden, (await doctor.GetAsync("/api/sales/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await doctor.GetAsync("/api/manager/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.GetAsync("/api/manager/dashboard")).StatusCode);
    }

    [Fact] // the Doctor's Patients page and prescription builder (Owner decision 2026-11-01): more than one page of recent patients,
           // catalog prescription items and one explicit custom item
    public async Task The_doctor_patients_page_and_structured_prescriptions_have_data()
    {
        using var doctor = await demo.LoginAsync("doctor.demo");
        var recent = await Http.JsonAsync(await doctor.GetAsync("/api/doctor/patients/recent"));
        Assert.Equal(10, recent.GetProperty("items").GetArrayLength());
        Assert.True(recent.GetProperty("totalCount").GetInt32() > 10, "«عرض المزيد» has a second page");
        Assert.Contains(recent.GetProperty("items").EnumerateArray(), p => p.GetProperty("lastTreatments").GetArrayLength() > 0);

        Assert.True(await Db.ScalarAsync<long>("SELECT count(DISTINCT catalog_code) FROM prescriptions.prescription_items") >= 5);
        Assert.Equal(0, await Db.ScalarAsync<long>("SELECT count(*) FROM prescriptions.prescription_items WHERE catalog_code IS NULL"));
        Assert.Equal(1, await Db.ScalarAsync<long>("SELECT count(*) FROM prescriptions.local_medications"));

        // The clinic-added medicine is listed in the catalog of every Doctor and prescribed with its local code.
        var catalog = await Http.JsonAsync(await doctor.GetAsync("/api/doctor/prescription-catalog"));
        var local = catalog.GetProperty("products").EnumerateArray().Single(p => p.GetProperty("local").GetBoolean());
        Assert.Equal("Tantum Verde", local.GetProperty("brand").GetString());
        var code = local.GetProperty("code").GetString()!;
        var patientId = await Db.ScalarAsync<Guid>(
            $"SELECT p.patient_id FROM prescriptions.prescriptions p JOIN prescriptions.prescription_items i ON i.prescription_id = p.id WHERE i.catalog_code = '{code}' LIMIT 1");
        using var surgeon = await demo.LoginAsync("dr.hisham");
        var items = (await Http.JsonAsync(await surgeon.GetAsync($"/api/doctor/patients/{patientId}/prescriptions"))).EnumerateArray()
            .SelectMany(p => p.GetProperty("items").EnumerateArray()).ToList();
        Assert.Contains(items, i => i.GetProperty("catalogCode").GetString() == "augmentin-tab" && !i.GetProperty("isCustom").GetBoolean());
        Assert.Contains(items, i => i.GetProperty("catalogCode").GetString() == code && i.GetProperty("medicationName").GetString() == "Tantum Verde 0.15%");
    }

    [Fact] // the Doctor module scenarios (Owner decision 2026-10-31): standing schedules, live day, every procedure path, months, next appointments
    public async Task The_doctor_module_scenarios_are_present()
    {
        Assert.Equal(8, await Db.ScalarAsync<long>("SELECT count(*) FROM scheduling.doctor_working_schedules"));
        Assert.Equal(1, await Db.ScalarAsync<long>("SELECT count(*) FROM scheduling.availability_weeks WHERE status = 'Published'"));

        using var doctor = await demo.LoginAsync("doctor.demo");
        var today = await Http.JsonAsync(await doctor.GetAsync("/api/doctor/today"));
        Assert.True(today.GetProperty("queue").GetArrayLength() >= 2, "patients waiting now");
        var statuses = today.GetProperty("appointments").EnumerateArray().Select(a => a.GetProperty("status").GetString()).ToHashSet();
        Assert.Superset(new HashSet<string?> { "Confirmed", "Completed", "InTreatment" }, statuses);
        var week = await Http.JsonAsync(await doctor.GetAsync($"/api/doctor/schedule?weekStart={DateOnly.FromDateTime(DateTime.UtcNow):yyyy-MM-dd}"));
        Assert.Equal(12, week.GetProperty("workingHours").GetArrayLength()); // two shifts on six days, set by the Manager

        var procedures = await Db.ColumnAsync("SELECT DISTINCT t.code FROM clinical.treatment_cases c JOIN clinical.procedure_types t ON t.id = c.procedure_type_id");
        Assert.Superset(new HashSet<string>
        {
            "RootCanal", "Filling", "Extraction", "PediatricPulpotomy", "PediatricOther", "Implant", "FixedProsthetics", "RemovableProsthetics",
            "ScalingCleaning", "LaserBleaching", "Orthodontics", "Other",
        }, procedures.ToHashSet());

        Assert.Equal(["10", "6"], await Db.ColumnAsync(
            "SELECT months::text FROM finance.installment_plan_revisions WHERE months IS NOT NULL ORDER BY months::text"));
        using var sales = await demo.LoginAsync("sales.demo");
        var crownPatient = await Db.ScalarAsync<Guid>("""
            SELECT r.patient_id FROM finance.installment_plan_revisions r WHERE r.months = 6
            """);
        var plan = (await Http.JsonAsync(await sales.GetAsync($"/api/sales/patients/{crownPatient}/balance"))).GetProperty("installmentPlans").EnumerateArray().Single();
        Assert.Equal("700.00", plan.GetProperty("monthlyAmount").GetString());
        Assert.Equal("Paid", plan.GetProperty("installments")[0].GetProperty("status").GetString());
        Assert.DoesNotContain("1200", plan.GetRawText());

        Assert.Equal(2, await Db.ScalarAsync<long>(
            "SELECT count(*) FROM scheduling.appointments WHERE reason IN ('التركيب النهائي', 'تسجيل العلاقة الفكية') AND kind = 'Standard'"));
    }

    [Fact] // the frozen dashboards: Manager live figures, exactly the eight Sales items, no Doctor dashboard route
    public async Task The_dashboards_serve_each_audience_and_the_doctor_has_none()
    {
        using var manager = await demo.LoginAsync("manager");
        var live = await Http.JsonAsync(await manager.GetAsync("/api/manager/dashboard"));
        Assert.True(live.GetProperty("appointmentsByStatus").GetArrayLength() > 0);

        using var sales = await demo.LoginAsync("sales.demo");
        var items = (await Http.JsonAsync(await sales.GetAsync("/api/sales/dashboard"))).EnumerateObject().Select(p => p.Name).Order().ToArray();
        Assert.Equal(new[]
        {
            "newLeads", "newReferrals", "outstandingBalances", "patientsWithoutFeedback", "today", "todaysAppointments",
            "tomorrowsAppointments", "tomorrowsOrthoInstallments",
        }.Order(), items);

        using var doctor = await demo.LoginAsync("doctor.demo");
        foreach (var route in new[] { "/api/doctor/dashboard", "/api/doctor/home" })
        {
            Assert.True((await doctor.GetAsync(route)).StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden or HttpStatusCode.MethodNotAllowed, route);
        }
    }

    [Fact] // the guard: Production / Staging, remote servers and non-throwaway reset targets are refused
    public async Task The_guard_refuses_everything_that_is_not_a_local_development_database()
    {
        const string local = "Host=localhost;Port=5432;Database=clinic_demo;Username=u";
        Assert.Null(DemoGuard.Check(null, null, local, requireThrowawayName: true));
        Assert.Null(DemoGuard.Check("Development", "Development", local, requireThrowawayName: true));

        Assert.Contains("Production", DemoGuard.Check("Production", null, local, false));
        Assert.Contains("Production", DemoGuard.Check(null, "Production", local, false));
        Assert.Contains("Staging", DemoGuard.Check("Staging", null, local, false));
        Assert.NotNull(DemoGuard.Check("production", null, local, false));

        Assert.NotNull(DemoGuard.Check(null, null, "Host=db.example.com;Database=clinic_demo;Username=u", false));
        Assert.NotNull(DemoGuard.Check(null, null, "Host=localhost,db.example.com;Database=clinic_demo;Username=u", false));
        Assert.NotNull(DemoGuard.Check(null, null, null, false));
        Assert.NotNull(DemoGuard.Check(null, null, "not a connection string", false));
        Assert.NotNull(DemoGuard.Check(null, null, "Host=localhost;Database=clinic;Username=u", requireThrowawayName: true));
        Assert.NotNull(DemoGuard.Check(null, null, "Host=localhost;Database=clinic_production;Username=u", requireThrowawayName: true));
        Assert.Null(DemoGuard.Check(null, null, "Host=localhost;Database=clinic_demo_t1;Username=u", requireThrowawayName: true));

        Assert.Null(DemoGuard.Check(null, null, "Host=localhost;Database=clinic_test_0123456789ab;Username=u", requireThrowawayName: true));
        Assert.NotNull(DemoGuard.Check(null, null, "Host=localhost;Database=clinic_prod;Username=u", requireThrowawayName: true));
        Assert.NotNull(DemoGuard.Check(null, null, "Host=localhost;Database=clinic_test_prod;Username=u", requireThrowawayName: true));

        // The seeder itself evaluates the guard: a remote database is refused before any connection is attempted.
        Assert.Equal(2, await DemoSeeder.RunAsync("Host=db.example.com;Database=clinic;Username=clinic_app;Password=x;Timeout=1"));

        // Every write command refuses a production-named database on THIS machine too (pre-production audit 2026-11-29: the additive
        // packs used to check only Development + localhost, so a clinic_prod next to the app on one VM would have been accepted).
        const string prodOnThisMachine = "Host=localhost;Database=clinic_prod;Username=clinic_app;Password=x;Timeout=1";
        Assert.Equal(2, await DemoSeeder.RunAsync(prodOnThisMachine));
        Assert.Equal(2, await DemoSeeder.RunDaysAsync(prodOnThisMachine));
        Assert.Equal(2, await DemoSeeder.RunTodayAsync(prodOnThisMachine));
        Assert.Equal(2, await DemoSeeder.RunSheetsAndLeadsAsync(prodOnThisMachine));
    }

    private static async Task<string> Raw(ApiClient client, string url)
    {
        var response = await client.GetAsync(url);
        Assert.True(response.IsSuccessStatusCode, $"{url} -> {(int)response.StatusCode}");
        return await response.Content.ReadAsStringAsync();
    }
}
