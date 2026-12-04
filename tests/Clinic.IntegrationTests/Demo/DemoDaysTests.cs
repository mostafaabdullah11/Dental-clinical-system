using System.Globalization;
using System.Text.Json;
using Clinic.DemoSeed;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.Demo;

/// <summary>
/// Owner decision 2026-11-14: the demo tool's <c>days</c> (fixed clinic days 12–14 November 2026) on top of a real demo run — played
/// through the API, idempotent, and giving Friday 13 one shared dataset that the per-Doctor tables, the Doctor's own views and the
/// Daily Sheet all read.
/// </summary>
public sealed class DemoDaysFixture : IAsyncLifetime
{
    public TestDatabase Database { get; private set; } = null!;
    public ClinicApiFactory Factory { get; private set; } = null!;
    public int SeedExit { get; private set; } = -1;
    public int DaysExit { get; private set; } = -1;
    public int SecondDaysExit { get; private set; } = -1;
    public string AfterFirst { get; private set; } = "";
    public string AfterSecond { get; private set; } = "";
    public int TodayExit { get; private set; } = -1;
    public int SecondTodayExit { get; private set; } = -1;
    public string AfterToday { get; private set; } = "";
    public string AfterSecondToday { get; private set; } = "";
    public int SheetsLeadsExit { get; private set; } = -1;
    public int SecondSheetsLeadsExit { get; private set; } = -1;
    public string AfterSheetsLeads { get; private set; } = "";
    public string AfterSecondSheetsLeads { get; private set; } = "";

    /// <summary>The clinic date the «today» pack was built for (anchored in the past so the suite never depends on the hour it runs).</summary>
    public DateOnly PackDay { get; private set; }

    public async ValueTask InitializeAsync()
    {
        Database = await TestDatabase.CreateAsync();
        var connection = Database.ConnectionFor("clinic_app");
        SeedExit = await DemoSeeder.RunAsync(connection);
        DaysExit = await DemoSeeder.RunDaysAsync(connection);
        AfterFirst = await CountsAsync();
        SecondDaysExit = await DemoSeeder.RunDaysAsync(connection);
        AfterSecond = await CountsAsync();

        // Owner decision 2026-11-21: the run-date pack and manager.demo — anchored to yesterday 18:00 Cairo, twice (the second adds nothing).
        var cairo = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");
        var yesterday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, cairo).DateTime).AddDays(-1);
        if (yesterday.DayOfWeek == DayOfWeek.Friday)
        {
            yesterday = yesterday.AddDays(-1);
        }

        PackDay = yesterday;
        var local = yesterday.ToDateTime(new TimeOnly(18, 0));
        var anchor = new DateTimeOffset(local, cairo.GetUtcOffset(local));
        TodayExit = await DemoSeeder.RunTodayAsync(connection, anchor: anchor);
        AfterToday = await CountsAsync();
        SecondTodayExit = await DemoSeeder.RunTodayAsync(connection, anchor: anchor);
        AfterSecondToday = await CountsAsync();

        // Owner decisions 2026-11-27: the leads & sheets pack, twice (the second adds nothing).
        SheetsLeadsExit = await DemoSeeder.RunSheetsAndLeadsAsync(connection);
        AfterSheetsLeads = await CountsAsync();
        SecondSheetsLeadsExit = await DemoSeeder.RunSheetsAndLeadsAsync(connection);
        AfterSecondSheetsLeads = await CountsAsync();
        Factory = new ClinicApiFactory(Database);
    }

    private async Task<string> CountsAsync() => string.Join("|", await Database.ColumnAsync("""
        SELECT (SELECT count(*) FROM patients.patients) || ',' || (SELECT count(*) FROM scheduling.appointments) || ',' ||
               (SELECT count(*) FROM scheduling.appointment_arrivals) || ',' || (SELECT count(*) FROM clinical.visits) || ',' ||
               (SELECT count(*) FROM finance.payments) || ',' || (SELECT count(*) FROM finance.patient_charges) || ',' ||
               (SELECT count(*) FROM crm.leads) || ',' || (SELECT count(*) FROM expenses.clinic_expenses)
        """));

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

public sealed class DemoDaysTests(DemoDaysFixture demo) : IClassFixture<DemoDaysFixture>
{
    // Friday 13 November 2026 in Africa/Cairo (UTC+2 in November).
    private const string FridayFrom = "2026-11-12T22%3A00%3A00Z";
    private const string FridayTo = "2026-11-13T22%3A00%3A00Z";

    private static decimal Money(JsonElement e, string property) => decimal.Parse(e.GetProperty(property).GetString()!, CultureInfo.InvariantCulture);

    [Fact]
    public async Task Both_runs_succeed_and_the_second_adds_nothing()
    {
        Assert.Equal(0, demo.SeedExit);
        Assert.Equal(0, demo.DaysExit);
        Assert.Equal(0, demo.SecondDaysExit);
        Assert.Equal(demo.AfterFirst, demo.AfterSecond);
        Assert.EndsWith("(مكتملة)", (await demo.Database.ColumnAsync("SELECT crm_notes FROM patients.patient_contacts WHERE phone = '01099130001'")).Single());
        // Synthetic people only, each registered once.
        Assert.Equal(0, await demo.Database.ScalarAsync<long>(
            "SELECT count(*) FROM (SELECT phone FROM patients.patient_contacts WHERE phone LIKE '0109913%' GROUP BY phone HAVING count(*) > 1) d"));
    }

    [Fact]
    public async Task Friday_13_has_five_doctors_every_status_and_the_same_records_for_sales_and_doctor()
    {
        using var sales = await demo.LoginAsync("sales.demo");
        var list = (await Http.JsonAsync(await sales.GetAsync($"/api/sales/appointments?from={FridayFrom}&to={FridayTo}&pageSize=200"))).EnumerateArray().ToList();
        var byDoctor = list.GroupBy(a => a.GetProperty("doctor").GetProperty("name").GetString()).ToDictionary(g => g.Key!, g => g.ToList());
        Assert.Equal(25, list.Count);
        Assert.Equal(5, byDoctor.Count);
        Assert.All(byDoctor.Values, rows => Assert.InRange(rows.Count, 4, 7));
        Assert.Equal(["Cancelled", "Completed", "Confirmed", "InTreatment", "NoShow", "Rescheduled", "Scheduled"],
            list.Select(a => a.GetProperty("status").GetString()).Distinct().Order(StringComparer.Ordinal));
        Assert.True(list.Count(a => a.GetProperty("arrivedAt").ValueKind == JsonValueKind.String) >= 15);
        Assert.All(list, a => Assert.False(string.IsNullOrEmpty(a.GetProperty("salesName").GetString())));
        Assert.True(list.Select(a => a.GetProperty("durationMinutes").GetInt32()).Distinct().Count() >= 4);

        // The demo Doctor sees exactly his own seven, without any Sales attribution.
        using var doctor = await demo.LoginAsync("doctor.demo");
        var own = await Http.JsonAsync(await doctor.GetAsync($"/api/doctor/appointments?from={FridayFrom}&to={FridayTo}"));
        Assert.Equal(byDoctor["د. كريم فؤاد"].Select(a => a.GetProperty("id").GetGuid()).Order(), own.EnumerateArray().Select(a => a.GetProperty("id").GetGuid()).Order());
        Assert.DoesNotContain("salesName", own.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_daily_sheet_of_friday_13_is_filled_from_the_ledger_and_reconciles()
    {
        using var sales = await demo.LoginAsync("sales.demo");
        var sheet = await Http.JsonAsync(await sales.GetAsync("/api/sales/daily-sheet?date=2026-11-13"));
        var rows = sheet.GetProperty("rows").EnumerateArray().ToList();
        Assert.InRange(rows.Count, 20, 30);
        Assert.Contains(rows, r => r.GetProperty("kind").GetString() == "Visit"); // the direct walk-in
        Assert.Contains(rows, r => r.GetProperty("kind").GetString() == "Collection"); // the earlier balance paid on Friday
        Assert.Contains(rows, r => r.GetProperty("procedures").GetArrayLength() > 1); // one Visit, two procedures
        Assert.Contains(rows, r => Money(r, "cash") > 0 && Money(r, "instaPay") > 0);
        Assert.Contains(rows, r => Money(r, "cash") > 0 && Money(r, "card") > 0);

        var s = sheet.GetProperty("summary");
        Assert.True(Money(s, "grossCash") > 0 && Money(s, "electronic") > 0 && Money(s, "expenses") > 0);
        Assert.Equal(Money(s, "grossCash") + Money(s, "electronic"), Money(s, "totalIncome"));
        Assert.Equal(Money(s, "grossCash") - Money(s, "expenses"), Money(s, "netCash"));
        Assert.NotEqual(0m, Money(s, "refundsAndReversals")); // the partial refund and the reversed InstaPay payment
        Assert.Equal(rows.Sum(r => Money(r, "cash")), Money(s, "grossCash"));
        Assert.Equal(rows.Sum(r => Money(r, "instaPay") + Money(r, "card")), Money(s, "electronic"));
    }

    // ——— Owner decision 2026-11-15: Sunday 15 November 2026 ("today" for hands-on testing) ———
    // The main demo history in a test database is anchored to the day the tests run, so it may hold its own appointments on the 15th;
    // the assertions below look at the scripted Sunday patients (phones 01099…) and at the sheet's own arithmetic.
    private const string SundayFrom = "2026-11-14T22%3A00%3A00Z";
    private const string SundayTo = "2026-11-15T22%3A00%3A00Z";

    private static bool Scripted(JsonElement appointment) =>
        appointment.GetProperty("patient").GetProperty("phone").GetString() is { } phone && phone.StartsWith("01099", StringComparison.Ordinal);

    [Fact]
    public async Task Sunday_15_has_all_seven_doctors_every_status_and_patients_left_for_hands_on_testing()
    {
        using var sales = await demo.LoginAsync("sales.demo");
        var list = (await Http.JsonAsync(await sales.GetAsync($"/api/sales/appointments?from={SundayFrom}&to={SundayTo}&pageSize=500"))).EnumerateArray()
            .Where(Scripted).ToList();
        Assert.Equal(28, list.Count); // + three returning patients of the main history (31 in all)
        var byDoctor = list.GroupBy(a => a.GetProperty("doctor").GetProperty("name").GetString()!).ToDictionary(g => g.Key, g => g.ToList());
        Assert.Equal(7, byDoctor.Count);
        Assert.Equal(8, byDoctor["د. كريم فؤاد"].Count);
        Assert.Equal(["Cancelled", "Completed", "Confirmed", "InTreatment", "NoShow", "Rescheduled", "Scheduled"],
            list.Select(a => a.GetProperty("status").GetString()).Distinct().Order(StringComparer.Ordinal));
        Assert.All(list, a => Assert.False(string.IsNullOrEmpty(a.GetProperty("salesName").GetString())));

        static bool Arrived(JsonElement a) => a.GetProperty("arrivedAt").ValueKind == JsonValueKind.String;
        string Status(JsonElement a) => a.GetProperty("status").GetString()!;
        Assert.True(list.Count(a => Status(a) == "Confirmed" && !Arrived(a)) >= 4); // waiting for Reception's arrival
        Assert.Equal(2, list.Count(a => Status(a) == "Confirmed" && Arrived(a))); // arrived, waiting for the Doctor
        Assert.Equal(2, list.Count(a => Status(a) == "InTreatment")); // a Visit open with the Doctor
        Assert.Contains(list, a => a.GetProperty("patient").GetProperty("phone").GetString() == "01099130009" && Arrived(a) && Status(a) == "Confirmed");

        // The Doctor sees his own Sunday appointments (the same ids), never the Sales attribution.
        using var doctor = await demo.LoginAsync("doctor.demo");
        var own = await Http.JsonAsync(await doctor.GetAsync($"/api/doctor/appointments?from={SundayFrom}&to={SundayTo}"));
        var ownIds = own.EnumerateArray().Select(a => a.GetProperty("id").GetGuid()).ToHashSet();
        // Every scripted Sunday appointment of Karim is in his own list (which may also hold main-history appointments of that day).
        Assert.Empty(byDoctor["د. كريم فؤاد"].Where(a => !ownIds.Contains(a.GetProperty("id").GetGuid()))
            .Select(a => $"{a.GetProperty("patient").GetProperty("fullName").GetString()} {a.GetProperty("status").GetString()} {a.GetProperty("startAt").GetString()}"));
        Assert.DoesNotContain("salesName", own.GetRawText(), StringComparison.OrdinalIgnoreCase);

        // The patient waiting since 16:25 still owes Friday's extraction (consultation + extraction, nothing paid).
        Assert.Equal(850m, await demo.Database.ScalarAsync<decimal>("""
            SELECT sum(c.final_price) - COALESCE((SELECT sum(x.amount) FROM finance.payment_allocations x JOIN finance.patient_charges y ON y.id = x.charge_id
                                                  WHERE y.patient_id = p.id), 0)
              FROM patients.patients p JOIN patients.patient_contacts pc ON pc.patient_id = p.id JOIN finance.patient_charges c ON c.patient_id = p.id
             WHERE pc.phone = '01099130009' GROUP BY p.id
            """));
    }

    [Fact]
    public async Task Sunday_15_daily_sheet_rows_carry_the_same_ids_and_the_money_reconciles()
    {
        using var sales = await demo.LoginAsync("sales.demo");
        var sheet = await Http.JsonAsync(await sales.GetAsync("/api/sales/daily-sheet?date=2026-11-15"));
        var rows = sheet.GetProperty("rows").EnumerateArray().ToList();
        var appointments = (await Http.JsonAsync(await sales.GetAsync($"/api/sales/appointments?from={SundayFrom}&to={SundayTo}&pageSize=500")))
            .EnumerateArray().ToDictionary(a => a.GetProperty("id").GetGuid());

        // Every appointment row is that very appointment: same patient, same Doctor; its Visit belongs to it.
        foreach (var row in rows.Where(r => r.GetProperty("kind").GetString() == "Appointment"))
        {
            var appointment = appointments[row.GetProperty("appointmentId").GetGuid()];
            Assert.Equal(appointment.GetProperty("patient").GetProperty("id").GetGuid(), row.GetProperty("patient").GetProperty("id").GetGuid());
            Assert.Equal(appointment.GetProperty("doctor").GetProperty("name").GetString(), row.GetProperty("doctorName").GetString());
            if (row.GetProperty("visitId").ValueKind == JsonValueKind.String)
            {
                Assert.Equal(row.GetProperty("appointmentId").GetGuid().ToString(), await demo.Database.ScalarAsync<string>(
                    $"SELECT appointment_id::text FROM clinical.visits WHERE id = '{row.GetProperty("visitId").GetGuid()}' AND patient_id = '{row.GetProperty("patient").GetProperty("id").GetGuid()}'"));
            }
        }

        // The scripted rows (synthetic patients have one row each, so each row holds that patient's money of the day).
        var byPhone = rows.Where(r => r.GetProperty("phone").GetString()?.StartsWith("01099", StringComparison.Ordinal) == true)
            .GroupBy(r => r.GetProperty("phone").GetString()!).ToDictionary(g => g.Key, g => g.Single());
        void Row(string phone, decimal cash, decimal instaPay, decimal card)
        {
            var r = byPhone[phone];
            Assert.Equal((cash, instaPay, card), (Money(r, "cash"), Money(r, "instaPay"), Money(r, "card")));
        }

        Row("01099150001", 950m, 0m, 0m);       // Reception walk-in: consultation + filling, cash
        Row("01099150002", 1000m, 0m, 1150m);   // Lead-sourced root canal: cash + Visa
        Row("01099150008", 3000m, 2000m, 0m);   // implant: cash + InstaPay, balance left
        Row("01099150009", 0m, 0m, 1050m);      // Visa only
        Row("01099150013", 0m, 200m, 0m);       // InstaPay only (consultation)
        Row("01099150017", 0m, 4000m, 0m);      // the new orthodontic case's deposit
        Row("01099150018", 1900m, 0m, 0m);      // 2,200 cash less the Manager's 300 refund
        Row("01099150019", 800m, 0m, 0m);       // the InstaPay payment reversed, then cash
        Row("01099150022", 1000m, 0m, 300m);    // two procedures, part paid
        Row("01099150026", 0m, 0m, 0m);         // treated, nothing paid yet
        Row("01099130013", 875m, 0m, 0m);       // a prosthetic installment on Friday's denture
        Row("01099130001", 650m, 0m, 0m);       // Friday's balance, collected Sunday
        Assert.Equal(2, byPhone["01099150022"].GetProperty("procedures").GetArrayLength());
        Assert.Equal(200m, Money(byPhone["01099150022"], "remaining"));
        Assert.Equal(900m, Money(byPhone["01099150026"], "remaining"));
        Assert.Equal("Visit", byPhone["01099150025"].GetProperty("kind").GetString()); // a direct walk-in without appointment
        Assert.Equal("Collection", byPhone["01099130001"].GetProperty("kind").GetString());
        Assert.Equal("Collection", byPhone["01099130006"].GetProperty("kind").GetString());
        Assert.False(byPhone.ContainsKey("01099150007")); // booked, never confirmed: not on the sheet yet
        Assert.False(byPhone.ContainsKey("01099150011")); // rescheduled to Tuesday: not on Sunday's sheet

        var s = sheet.GetProperty("summary");
        Assert.True(Money(s, "grossCash") > 0 && Money(s, "electronic") > 0 && Money(s, "expenses") >= 1380m);
        Assert.Equal(Money(s, "grossCash") + Money(s, "electronic"), Money(s, "totalIncome"));
        Assert.Equal(Money(s, "grossCash") - Money(s, "expenses"), Money(s, "netCash"));
        Assert.Equal(Money(s, "instaPay") + Money(s, "card"), Money(s, "electronic"));
        Assert.True(Money(s, "refundsAndReversals") < 0); // the 300 refund and the reversed 800 InstaPay payment
        Assert.Equal(rows.Sum(r => Money(r, "cash")), Money(s, "grossCash"));
        Assert.Equal(rows.Sum(r => Money(r, "instaPay")), Money(s, "instaPay"));
        Assert.Equal(rows.Sum(r => Money(r, "card")), Money(s, "card"));
    }

    /// <summary>
    /// Owner decision 2026-11-15 (Daily Sheet payments): the orthodontic follow-up's money goes to the patient's EXISTING case — the overdue
    /// first installment settled in cash at the visit, part of the next one by InstaPay — one case, the same four installments, one charge.
    /// </summary>
    [Fact]
    public async Task Sunday_15_orthodontic_payments_go_to_the_existing_case_installments()
    {
        using var sales = await demo.LoginAsync("sales.demo");
        var sheet = await Http.JsonAsync(await sales.GetAsync("/api/sales/daily-sheet?date=2026-11-15"));
        var row = sheet.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("phone").GetString() == "01000001027");
        Assert.Equal((1250m, 750m, 0m), (Money(row, "cash"), Money(row, "instaPay"), Money(row, "card")));

        var patientId = row.GetProperty("patient").GetProperty("id").GetGuid();
        var cases = (await Http.JsonAsync(await sales.GetAsync($"/api/sales/orthodontic-cases?patientId={patientId}"))).EnumerateArray().ToList();
        var installments = Assert.Single(cases).GetProperty("installments").EnumerateArray().ToList();
        Assert.Equal(4, installments.Count);
        Assert.Equal(("Paid", 0m), (installments[0].GetProperty("status").GetString(), Money(installments[0], "remaining")));
        Assert.Equal(1500m, Money(installments[1], "remaining"));
        Assert.Equal(750m, Money(installments[1], "amountAlreadyPaid"));
        Assert.EndsWith("(مكتملة مع دفعات الأقساط)", (await demo.Database.ColumnAsync("SELECT crm_notes FROM patients.patient_contacts WHERE phone = '01099150001'")).Single());
    }

    [Fact]
    public async Task Sunday_15_commission_eligibility_follows_arrival_and_walk_ins_earn_none()
    {
        using var manager = await demo.LoginAsync(SeedEntry.ManagerUserName);
        var audit = await Http.JsonAsync(await manager.GetAsync("/api/manager/reports/commission-eligibility"));
        var byPhone = audit.GetProperty("rows").EnumerateArray().Where(r => r.GetProperty("phone").GetString()?.StartsWith("0109915", StringComparison.Ordinal) == true)
            .ToDictionary(r => r.GetProperty("phone").GetString()!);
        string State(string phone) => byPhone[phone].GetProperty("state").GetString()!;

        foreach (var lead in new[] { "01099150041", "01099150042", "01099150043", "01099150044", "01099150045", "01099150046", "01099150047" })
        {
            Assert.Equal(("Lead", "LeadNeverArrived"), (byPhone[lead].GetProperty("kind").GetString(), State(lead))); // assignment alone earns nothing
        }

        Assert.Equal(JsonValueKind.Null, byPhone["01099150041"].GetProperty("name").ValueKind); // phone only, left for Sales to name
        foreach (var confirmed in new[] { "01099150003", "01099150006", "01099150012" })
        {
            Assert.Equal("ConfirmedNeverArrived", State(confirmed)); // a confirmation (or a no-show) alone earns nothing
        }

        foreach (var arrived in new[] { "01099150004", "01099150020", "01099150026" })
        {
            Assert.Equal("ArrivedNoCollection", State(arrived));
        }

        // Owner decision O46: «collected» is the commission base — the EXAMINATION FEES collected (net of refunds), never treatment money.
        // 0109915002 paid 2,150 in all, of which the 150 examination fee is the base.
        Assert.Equal(("ArrivedEligible", 150m), (State("01099150002"), Money(byPhone["01099150002"], "collected")));
        foreach (var phone in new[] { "01099150002", "01099150017", "01099150018" })
        {
            var (exam, all) = (await demo.Database.ScalarAsync<decimal>($"""
                SELECT COALESCE(sum(a.amount), 0) FROM finance.payment_allocations a JOIN finance.patient_charges c ON c.id = a.charge_id
                  JOIN patients.patient_contacts pc ON pc.patient_id = a.patient_id WHERE pc.phone = '{phone}' AND c.charge_kind = 'Consultation'
                """), await demo.Database.ScalarAsync<decimal>($"""
                SELECT COALESCE(sum(a.amount), 0) FROM finance.payment_allocations a JOIN patients.patient_contacts pc ON pc.patient_id = a.patient_id
                 WHERE pc.phone = '{phone}'
                """));
            Assert.Equal((exam > 0 ? "ArrivedEligible" : "ArrivedNoCollection", exam), (State(phone), Money(byPhone[phone], "collected")));
            Assert.True(all > exam, phone); // treatment money was collected too, and is not the base
        }

        // Direct / Walk-In patients are never commission rows.
        Assert.False(byPhone.ContainsKey("01099150001"));
        Assert.False(byPhone.ContainsKey("01099150025"));
    }
}

/// <summary>
/// Owner decision 2026-11-21 — the <c>today</c> pack (previous / today / next working day, anchored to a run date) and the manager.demo account,
/// played through the real API on top of the full demo: idempotent, connected, reconciled, and readable by every role as its own data.
/// </summary>
public sealed class DemoTodayPackTests(DemoDaysFixture demo) : IClassFixture<DemoDaysFixture>
{
    private static decimal Money(JsonElement e, string property) => decimal.Parse(e.GetProperty(property).GetString()!, CultureInfo.InvariantCulture);

    private string Day => demo.PackDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    [Fact]
    public async Task The_pack_runs_once_per_date_and_the_manager_demo_account_signs_in_as_manager()
    {
        Assert.Equal(0, demo.TodayExit);
        Assert.Equal(0, demo.SecondTodayExit);
        Assert.Equal(demo.AfterToday, demo.AfterSecondToday);
        Assert.NotEqual(demo.AfterSecond, demo.AfterToday);
        Assert.Equal(0, demo.SheetsLeadsExit);
        Assert.Equal(0, demo.SecondSheetsLeadsExit);
        Assert.Equal(demo.AfterSheetsLeads, demo.AfterSecondSheetsLeads); // sheets-leads: the second run adds nothing
        Assert.NotEqual(demo.AfterSecondToday, demo.AfterSheetsLeads);
        var sentinel = $"0109{demo.PackDay.DayOfYear:000}0001";
        Assert.EndsWith("(مكتملة مع شيتات المعمل والزراعة)", (await demo.Database.ColumnAsync($"SELECT crm_notes FROM patients.patient_contacts WHERE phone = '{sentinel}'")).Single());
        Assert.Equal("1", (await demo.Database.ColumnAsync("SELECT count(*) FROM identity.users WHERE user_name = 'manager.demo'")).Single());

        using var manager = await demo.LoginAsync(DemoSeeder.ManagerDemoUserName);
        var me = await Http.JsonAsync(await manager.GetAsync("/api/me"));
        Assert.Equal("MANAGER", me.GetProperty("role").GetString());
        foreach (var url in new[] { "/api/manager/dashboard", "/api/manager/finance/charges", "/api/manager/expenses", "/api/manager/lab-expenses",
                     "/api/manager/implant-expenses", "/api/manager/staff/doctors", "/api/manager/users", $"/api/manager/daily-sheet?date={Day}" })
        {
            await Http.ExpectAsync(await manager.GetAsync(url), System.Net.HttpStatusCode.OK);
        }

        // Synthetic people only, each registered once.
        var phones = await demo.Database.ColumnAsync($"SELECT phone FROM patients.patient_contacts WHERE phone LIKE '0109{demo.PackDay.DayOfYear:000}%'");
        Assert.Equal(phones.Count, phones.Distinct().Count());
        Assert.True(phones.Count >= 28);
    }

    [Fact]
    public async Task The_day_reconciles_and_every_scenario_is_present()
    {
        using var sales = await demo.LoginAsync("sales.demo");
        var sheet = await Http.JsonAsync(await sales.GetAsync($"/api/sales/daily-sheet?date={Day}"));
        var s = sheet.GetProperty("summary");
        Assert.Equal(Money(s, "grossCash") - Money(s, "expenses"), Money(s, "netCash"));
        Assert.Equal(Money(s, "grossCash") + Money(s, "electronic"), Money(s, "totalIncome"));
        Assert.Equal(Money(s, "expenses"), sheet.GetProperty("expenses").EnumerateArray().Sum(e => Money(e, "amount")));
        var categories = sheet.GetProperty("expenses").EnumerateArray().Select(e => e.GetProperty("category").GetString()).ToHashSet();
        Assert.Subset(categories, new HashSet<string?> { "مستلزمات طبية", "مواد تعقيم ومكافحة العدوى", "نظافة", "صيانة وإصلاح" });
        var cash = Convert.ToDecimal((await demo.Database.ColumnAsync($"""
            SELECT COALESCE(sum(amount), 0) FROM finance.payments WHERE payment_method_code = 'Cash' AND (paid_at AT TIME ZONE 'Africa/Cairo')::date = '{Day}'
            """)).Single(), CultureInfo.InvariantCulture);
        Assert.Equal(cash, Money(s, "grossCash"));

        // Every appointment state of the day (arrival is an event, not a status) and the kinds of Daily Sheet rows.
        var statuses = (await demo.Database.ColumnAsync($"""
            SELECT DISTINCT status FROM scheduling.appointments a JOIN patients.patient_contacts c ON c.patient_id = a.patient_id
             WHERE c.phone LIKE '0109{demo.PackDay.DayOfYear:000}%' AND (a.start_at AT TIME ZONE 'Africa/Cairo')::date = '{Day}'
            """)).ToHashSet();
        Assert.Superset(new HashSet<string> { "Scheduled", "Confirmed", "InTreatment", "Completed", "Cancelled", "NoShow", "Rescheduled" }, statuses);
        Assert.Equal(7, statuses.Count);
        var kinds = sheet.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("kind").GetString()).ToHashSet();
        Assert.Contains("Visit", kinds);
        Assert.Contains("Collection", kinds);
        var methods = (await demo.Database.ColumnAsync($"SELECT DISTINCT payment_method_code FROM finance.payments WHERE (paid_at AT TIME ZONE 'Africa/Cairo')::date = '{Day}'")).ToHashSet();
        Assert.Superset(new HashSet<string> { "Cash", "InstaPay", "Visa" }, methods);

        // The internal-cost sheets: prosthetics with «مصاريف معمل», implants whose Crown / Abutment / Screw add up to their total.
        var lab = await Http.JsonAsync(await sales.GetAsync($"/api/sales/lab-expenses?from={Day}&to={Day}"));
        Assert.True(lab.GetProperty("rows").GetArrayLength() >= 2); // the pack's crown and partial denture (the main history may add more)
        var implants = (await Http.JsonAsync(await sales.GetAsync($"/api/sales/implant-expenses?from={Day}&to={Day}"))).GetProperty("rows").EnumerateArray()
            .Where(r => r.GetProperty("costKind").GetString() == "Parts").ToList();
        Assert.True(implants.Count >= 4);
        Assert.All(implants, r => Assert.Equal(Money(r, "total"), Money(r, "crown") + Money(r, "abutment") + Money(r, "screw")));

        // Owner decision 2026-11-21 (the complete sheets): broken-down implants of three Doctors, and the Doctor filter narrows to each one.
        var byDoctor = implants.GroupBy(r => r.GetProperty("doctorId").GetGuid()).ToList();
        Assert.True(byDoctor.Count >= 3);
        foreach (var group in byDoctor)
        {
            var filtered = await Http.JsonAsync(await sales.GetAsync($"/api/sales/implant-expenses?from={Day}&to={Day}&doctorId={group.Key}"));
            Assert.All(filtered.GetProperty("rows").EnumerateArray(), r => Assert.Equal(group.Key, r.GetProperty("doctorId").GetGuid()));
            Assert.Equal(filtered.GetProperty("rows").EnumerateArray().Sum(r => r.GetProperty("total").ValueKind == JsonValueKind.String ? Money(r, "total") : 0m),
                Money(filtered, "total"));
        }

        // Medical History: registered with the patient for several new patients, none for others; the Doctor reads it.
        Assert.Equal("8", (await demo.Database.ColumnAsync($"""
            SELECT count(*) FROM patients.patient_medical_histories m JOIN patients.patient_contacts c ON c.patient_id = m.patient_id
             WHERE c.phone LIKE '0109{demo.PackDay.DayOfYear:000}%'
            """)).Single());
        using var doctor = await demo.LoginAsync("doctor.demo");
        var sentinelId = (await demo.Database.ColumnAsync($"SELECT patient_id FROM patients.patient_contacts WHERE phone = '0109{demo.PackDay.DayOfYear:000}0001'")).Single();
        Assert.Equal(JsonValueKind.Object, (await Http.JsonAsync(await doctor.GetAsync($"/api/doctor/patients/{sentinelId}/medical-history"))).ValueKind);

        // Leads: untouched phone-only ones, one due on the pack day, one overdue since the previous day, one booked.
        var leads = await demo.Database.ColumnAsync($"""
            SELECT coalesce(last_contact_outcome, 'none') || ':' || coalesce(next_follow_up_date::text, '-') FROM crm.leads WHERE phone LIKE '0109{demo.PackDay.DayOfYear:000}%'
            """);
        Assert.True(leads.Count(l => l.StartsWith("none:", StringComparison.Ordinal)) >= 3);
        Assert.Contains(leads, l => l.EndsWith(":" + Day, StringComparison.Ordinal));
        Assert.Contains(leads, l => l.StartsWith("InterestedBooked:", StringComparison.Ordinal));
        Assert.Contains(leads, l => string.CompareOrdinal(l[(l.IndexOf(':') + 1)..], Day) < 0 && l.StartsWith("NoAnswer:", StringComparison.Ordinal));
    }
}

/// <summary>Owner decisions 2026-11-27: the `sheets-leads` pack — real records for both sheets and for the Leads month / day organisation.</summary>
/// <summary>
/// The <c>sheets-leads</c> pack places its records N working days before the run date. Found by the 2026-11-29 (Sunday) suite run:
/// shifting a Friday onto Thursday made 2 and 3 days back the same Thursday, so a visit "booked the evening before" came after its
/// own arrival and the pack failed on Saturdays and Sundays. Every weekday is checked here, without a database.
/// </summary>
public sealed class DemoPackWorkingDaysTests
{
    [Theory]
    [InlineData("2026-11-28")] [InlineData("2026-11-29")] [InlineData("2026-11-30")] [InlineData("2026-12-01")]
    [InlineData("2026-12-02")] [InlineData("2026-12-03")] [InlineData("2026-12-04")] // Saturday … Friday
    public void Working_days_back_are_distinct_never_friday_and_each_booking_evening_precedes_its_visit(string today)
    {
        var run = DateOnly.Parse(today, CultureInfo.InvariantCulture);
        var previous = run;
        for (var days = 1; days <= 45; days++)
        {
            var day = DayStories.WorkingDaysBefore(run, days);
            Assert.NotEqual(DayOfWeek.Friday, day.DayOfWeek);
            Assert.True(day < previous, $"{days} working days before {today} is {day}, not before {previous}");
            previous = day;
        }

        Assert.Equal(run, DayStories.WorkingDaysBefore(run, 0));
    }
}

public sealed class DemoSheetsAndLeadsPackTests(DemoDaysFixture demo) : IClassFixture<DemoDaysFixture>
{
    private static decimal Money(JsonElement e, string property) => decimal.Parse(e.GetProperty(property).GetString()!, CultureInfo.InvariantCulture);

    [Fact]
    public async Task The_pack_fills_both_sheets_for_several_doctors_and_spreads_leads_over_days_and_months()
    {
        Assert.EndsWith("(مكتملة)", (await demo.Database.ColumnAsync("SELECT notes FROM crm.leads WHERE phone = '01077500001'")).Single());
        using var sales = await demo.LoginAsync("sales.demo");
        var cairo = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, cairo).DateTime);
        var range = $"from={today.AddDays(-6):yyyy-MM-dd}&to={today:yyyy-MM-dd}&pageSize=200";

        // «مصاريف المعمل»: Fixed + Removable of one Doctor, Fixed of a second, Removable of a third (by the pack's patients).
        var pack = (await demo.Database.ColumnAsync("SELECT p.patient_code FROM patients.patients p JOIN patients.patient_contacts c ON c.patient_id = p.id WHERE c.phone LIKE '0107750%'")).ToHashSet();
        var lab = (await Http.JsonAsync(await sales.GetAsync($"/api/sales/lab-expenses?{range}"))).GetProperty("rows").EnumerateArray()
            .Where(r => pack.Contains(r.GetProperty("patient").GetProperty("patientCode").GetString()!)).ToList();
        var kinds = lab.Select(r => (r.GetProperty("doctorName").GetString()!, r.GetProperty("procedureCode").GetString()!)).ToHashSet();
        Assert.Contains(kinds, k => k.Item1.Contains("كريم") && k.Item2 == "FixedProsthetics");
        Assert.Contains(kinds, k => k.Item1.Contains("كريم") && k.Item2 == "RemovableProsthetics");
        Assert.Contains(kinds, k => k.Item1.Contains("سارة") && k.Item2 == "FixedProsthetics");
        Assert.Contains(kinds, k => k.Item1.Contains("ياسمين") && k.Item2 == "RemovableProsthetics");
        Assert.All(lab, r => Assert.True(Money(r, "labExpense") > 0));

        // «مصاريف الزراعة»: Crown / Abutment / Screw of three Doctors, each adding up to its total.
        var implants = (await Http.JsonAsync(await sales.GetAsync($"/api/sales/implant-expenses?{range}"))).GetProperty("rows").EnumerateArray()
            .Where(r => pack.Contains(r.GetProperty("patient").GetProperty("patientCode").GetString()!)).ToList();
        Assert.Equal(3, implants.Select(r => r.GetProperty("doctorId").GetGuid()).Distinct().Count());
        Assert.All(implants, r => Assert.Equal("Parts", r.GetProperty("costKind").GetString()));
        Assert.All(implants, r => Assert.Equal(Money(r, "total"), Money(r, "crown") + Money(r, "abutment") + Money(r, "screw")));

        // Leads: two months, several on one day, Moderator intake and Sales-created, phone-only and named, follow-ups on other days.
        var leads = await demo.Database.ColumnAsync("""
            SELECT (l.created_at AT TIME ZONE 'Africa/Cairo')::date || '|' || (l.name IS NULL) || '|' || coalesce(r.name, '') || '|' ||
                   coalesce(l.next_follow_up_date::text, '')
              FROM crm.leads l JOIN identity.user_roles ur ON ur.user_id = l.created_by_user_id JOIN identity.roles r ON r.id = ur.role_id
             WHERE l.phone LIKE '0107750%'
            """);
        Assert.Equal(12, leads.Count);
        var days = leads.Select(l => l.Split('|')[0]).ToList();
        Assert.True(days.Select(d => d[..7]).Distinct().Count() >= 2);
        Assert.Contains(days.GroupBy(d => d), g => g.Count() >= 3);
        Assert.Contains(leads, l => l.Split('|')[2] == "MODERATOR");
        Assert.Contains(leads, l => l.Split('|')[2] == "SALES_RECEPTION");
        Assert.Contains(leads, l => l.Split('|')[1] == "true");
        Assert.Contains(leads, l => l.Split('|')[1] == "false");
        Assert.Contains(leads, l => l.Split('|')[3].Length > 0 && l.Split('|')[3] != l.Split('|')[0]);
    }
}
