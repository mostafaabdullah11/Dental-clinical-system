using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Clinical;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Finance;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.CrossRole;

/// <summary>
/// Owner decisions of 2026-11-21 ("master workflows"): expenses from the Daily Sheet, Medical History in the registration form, the
/// reschedule dialog's notes, Leads by registration month / day, «مصاريف معمل» and the read-only lab-expense sheets, and the Implant's
/// three expense parts. Every check goes through the real API (and the database where a guarantee lives there).
/// </summary>
public sealed class MasterWorkflowsTests(ApiFixture fixture)
{
    private static readonly TimeZoneInfo Cairo = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");

    private DateOnly ClinicToday() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(fixture.Factory.Clock.UtcNow, Cairo).DateTime);

    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    private static async Task<Dictionary<string, string>> CategoriesAsync(ApiClient sales) =>
        (await Http.JsonAsync(await sales.GetAsync("/api/sales/expenses/allowed-categories"))).EnumerateArray()
        .ToDictionary(c => c.GetProperty("name").GetString()!, c => c.GetProperty("id").GetString()!);

    [Fact] // Part 1: «+ تسجيل مصروف» — today's date, one record per key, the sheet's totals and list, the Manager's list and report
    public async Task A_daily_sheet_expense_is_recorded_once_for_today_and_reconciles_everywhere()
    {
        using var w = await Task3.WorldAsync(fixture);
        var today = ClinicToday();
        var categories = await CategoriesAsync(w.SalesClient);
        var before = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/daily-sheet?date={D(today)}"));
        var beforeSummary = before.GetProperty("summary");

        var key = Guid.NewGuid();
        var body = new { categoryId = categories["مياه"], amount = "345.50", specification = "فاتورة المياه — شهر نوفمبر", notes = "رقم الفاتورة 1234" };
        var created = await Http.JsonAsync(await w.SalesClient.PostKeyedAsync("/api/sales/expenses", body, key), HttpStatusCode.Created);
        Assert.Equal(D(today), created.GetProperty("expenseDate").GetString());
        Assert.Equal("مياه", created.GetProperty("category").GetString());

        // A double click / a retry after a lost response: the same record, 200, nothing new.
        var replay = await Http.JsonAsync(await w.SalesClient.PostKeyedAsync("/api/sales/expenses", body, key));
        Assert.Equal(created.Id(), replay.Id());
        Assert.Equal(1L, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM expenses.clinic_expenses WHERE idempotency_key = '{key}'"));
        // Another user cannot reuse it; a request without any key is still accepted (the earlier contract) and is a new record.
        await Http.ProblemAsync(await w.Manager.PostKeyedAsync("/api/sales/expenses", body, key), HttpStatusCode.Conflict);
        var withoutKey = await w.SalesClient.SendAsync(HttpMethod.Post, "/api/sales/expenses", body, idempotencyKey: null);
        Assert.Equal(HttpStatusCode.Created, withoutKey.StatusCode);

        // Required fields and amount > 0.
        foreach (var invalid in new object[]
        {
            new { categoryId = categories["غاز"], amount = "0", specification = "تعبئة غاز" },
            new { categoryId = categories["غاز"], amount = "120.00", specification = " " },
            new { categoryId = (string?)null, amount = "120.00", specification = "تعبئة غاز" },
        })
        {
            await Http.ProblemAsync(await w.SalesClient.PostKeyedAsync("/api/sales/expenses", invalid, Guid.NewGuid()), HttpStatusCode.BadRequest);
        }

        // The Daily Sheet: «مجموع المصروفات» rises by both records, netcash falls by them, grosscash and electronic collections do not move;
        // the list it shows adds up to the total and carries the new record (category, description, amount, time).
        var after = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/daily-sheet?date={D(today)}"));
        var s = after.GetProperty("summary");
        Assert.Equal(beforeSummary.Money("expenses") + 2 * 345.50m, s.Money("expenses"));
        Assert.Equal(s.Money("grossCash") - s.Money("expenses"), s.Money("netCash"));
        Assert.Equal(beforeSummary.Money("grossCash"), s.Money("grossCash"));
        Assert.Equal(beforeSummary.Money("electronic"), s.Money("electronic"));
        var listed = after.GetProperty("expenses").EnumerateArray().ToList();
        Assert.Equal(s.Money("expenses"), listed.Sum(e => e.Money("amount")));
        var mine = Assert.Single(listed, e => e.Id() == created.Id());
        Assert.Equal("مياه", mine.GetProperty("category").GetString());
        Assert.Equal("فاتورة المياه — شهر نوفمبر", mine.GetProperty("description").GetString());
        Assert.NotEqual(JsonValueKind.Null, mine.GetProperty("recordedAt").ValueKind);

        // The Manager reads the same numbers: the Manager sheet, the expense list and the expenses report.
        var managerSheet = await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/daily-sheet?date={D(today)}"));
        Assert.Equal(s.Money("expenses"), managerSheet.GetProperty("summary").Money("expenses"));
        var managerList = (await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/expenses?from={D(today)}&to={D(today)}"))).EnumerateArray().ToList();
        Assert.Contains(managerList, e => e.Id() == created.Id());
        Assert.Equal(s.Money("expenses"), managerList.Sum(e => e.Money("amount")));

        // An earlier day's sheet never receives today's expense (no back-dating).
        var yesterday = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/daily-sheet?date={D(today.AddDays(-1))}"));
        Assert.DoesNotContain(yesterday.GetProperty("expenses").EnumerateArray(), e => e.Id() == created.Id());

        // Permissions unchanged: the Doctor and the Moderator cannot record; the Moderator cannot read the sheet.
        await Http.ProblemAsync(await w.DoctorClient.PostKeyedAsync("/api/sales/expenses", body, Guid.NewGuid()), HttpStatusCode.Forbidden);
        var moderator = await fixture.CreateModeratorAsync(w.Manager);
        using var moderatorClient = await fixture.LoginAsync(moderator.UserName);
        await Http.ProblemAsync(await moderatorClient.PostKeyedAsync("/api/sales/expenses", body, Guid.NewGuid()), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await moderatorClient.GetAsync($"/api/sales/daily-sheet?date={D(today)}"), HttpStatusCode.Forbidden);
    }

    [Fact] // Part 2: one save for patient + intake (atomic), partial answers, retry-safe, the Doctor reads it, privacy and roles
    public async Task B_registration_with_medical_history_is_atomic_retry_safe_and_reaches_the_doctor()
    {
        using var w = await Task3.WorldAsync(fixture);
        var phone = "011" + Random.Shared.Next(10_000_000, 99_999_999);
        var patient = new { fullName = "مريضة بتاريخ مرضي", dateOfBirth = "1990-05-01", phone, whatsapp = phone, email = (string?)null, address = (string?)null, crmNotes = (string?)null };
        var partial = new
        {
            hasAllergy = true, hasHypertension = false, hasViralHepatitis = (bool?)null, hasDiabetes = true, hasKidneyProblems = (bool?)null,
            hasBleedingOrClottingProblem = (bool?)null, hasHeartProblems = (bool?)null, hasRheumaticDisease = (bool?)null, isSmoker = false,
            hasPreviousSurgicalOperations = (bool?)null, isTakingMedications = true, lastDentalVisit = "منذ سنتين", isPregnant = (bool?)null,
            isBreastfeeding = (bool?)null,
        };

        // A refused intake (too long) leaves nothing behind: no patient, no history.
        var tooLong = new { patient, medicalHistory = new { hasAllergy = true, lastDentalVisit = new string('س', 201) } };
        await Http.ProblemAsync(await w.SalesClient.PostKeyedAsync("/api/sales/patients/with-medical-history", tooLong, Guid.NewGuid()), HttpStatusCode.BadRequest);
        Assert.Equal(0L, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM patients.patient_contacts WHERE phone = '{phone}'"));

        // The real save: 201 with the patient; the intake is stored with exactly the answers given (null stays null, never «لا»).
        var key = Guid.NewGuid();
        var created = await Http.JsonAsync(await w.SalesClient.PostKeyedAsync("/api/sales/patients/with-medical-history",
            new { patient, medicalHistory = partial }, key), HttpStatusCode.Created);
        var id = created.Id();
        Assert.Equal("WalkIn", created.GetProperty("patientSource").GetString());
        var intake = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/patients/{id}/medical-history"));
        Assert.True(intake.GetProperty("hasAllergy").GetBoolean());
        Assert.False(intake.GetProperty("hasHypertension").GetBoolean());
        Assert.Equal(JsonValueKind.Null, intake.GetProperty("hasViralHepatitis").ValueKind);
        Assert.Equal("منذ سنتين", intake.GetProperty("lastDentalVisit").GetString());

        // A retry of the same form (lost response, double click): the same patient, 200 — one patient, one history.
        var retried = await Http.JsonAsync(await w.SalesClient.PostKeyedAsync("/api/sales/patients/with-medical-history",
            new { patient, medicalHistory = partial }, key));
        Assert.Equal(id, retried.Id());
        Assert.Equal(1L, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM patients.patient_contacts WHERE phone = '{phone}'"));
        Assert.Equal(1L, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM patients.patient_medical_histories WHERE patient_id = '{id}'"));
        Assert.Equal(0L, await fixture.Database.ScalarAsync<long>(
            "SELECT count(*) FROM patients.patient_medical_histories m WHERE NOT EXISTS (SELECT 1 FROM patients.patients p WHERE p.id = m.patient_id)"));
        await Http.ProblemAsync(await w.Manager.PostKeyedAsync("/api/manager/patients/with-medical-history", new { patient, medicalHistory = partial }, key),
            HttpStatusCode.Conflict); // another user's key

        // The Doctor reads exactly that intake (read-only); the Doctor cannot write it and never registers.
        var doctorView = await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/patients/{id}/medical-history"));
        Assert.True(doctorView.GetProperty("hasDiabetes").GetBoolean());
        Assert.True(doctorView.GetProperty("isTakingMedications").GetBoolean());
        Assert.False(doctorView.TryGetProperty("phone", out _));
        await Http.ProblemAsync(await w.DoctorClient.PutAsync($"/api/sales/patients/{id}/medical-history", partial), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.DoctorClient.PostKeyedAsync("/api/sales/patients/with-medical-history", new { patient, medicalHistory = partial }, Guid.NewGuid()),
            HttpStatusCode.Forbidden);

        // Later updates go through the existing intake route (If-Match), as before.
        var etag = intake.GetProperty("etag").GetString();
        await Http.JsonAsync(await w.SalesClient.PutAsync($"/api/sales/patients/{id}/medical-history", new { hasAllergy = true, hasHeartProblems = true }, etag));

        // Without any answer the form uses the plain registration: a patient with no intake (404 until it is collected).
        var plain = await Http.JsonAsync(await w.SalesClient.PostKeyedAsync("/api/sales/patients",
            new { fullName = "مريض بدون تاريخ مرضي", ageYearsRecorded = 40, phone = "012" + Random.Shared.Next(10_000_000, 99_999_999) }, Guid.NewGuid()),
            HttpStatusCode.Created);
        await Http.ProblemAsync(await w.SalesClient.GetAsync($"/api/sales/patients/{plain.Id()}/medical-history"), HttpStatusCode.NotFound);

        // The Manager's registration does the same through the Manager route.
        var managerPhone = "015" + Random.Shared.Next(10_000_000, 99_999_999);
        var byManager = await Http.JsonAsync(await w.Manager.PostKeyedAsync("/api/manager/patients/with-medical-history", new
        {
            patient = new { fullName = "مريض سجله المدير", ageYearsRecorded = 55, phone = managerPhone },
            medicalHistory = new { hasHypertension = true },
        }, Guid.NewGuid()), HttpStatusCode.Created);
        var managerPatientId = byManager.GetProperty("patient").Id();
        Assert.True((await Http.JsonAsync(await w.Manager.GetAsync($"/api/sales/patients/{managerPatientId}/medical-history"))).GetProperty("hasHypertension").GetBoolean());

        // The Moderator keeps its own intake only: no registration with history, no history read.
        var moderator = await fixture.CreateModeratorAsync(w.Manager);
        using var moderatorClient = await fixture.LoginAsync(moderator.UserName);
        await Http.ProblemAsync(await moderatorClient.PostKeyedAsync("/api/sales/patients/with-medical-history", new { patient, medicalHistory = partial }, Guid.NewGuid()),
            HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await moderatorClient.GetAsync($"/api/sales/patients/{id}/medical-history"), HttpStatusCode.Forbidden);

        // The plain registration still refuses any medical member (FR-PAT-001 unchanged).
        var problem = await Http.ProblemAsync(await w.Manager.PostAsync("/api/sales/patients",
            "{\"fullName\":\"مريض\",\"dateOfBirth\":\"1990-01-01\",\"medicalHistory\":{\"hasAllergy\":true}}"), HttpStatusCode.BadRequest);
        Assert.Equal("malformed_request", problem.Code());
    }

    [Fact] // Part 3: the reschedule dialog — notes prefilled and editable, type kept, history kept, never twice
    public async Task C_reschedule_keeps_history_and_type_carries_or_replaces_sales_notes_and_never_duplicates()
    {
        using var w = await Task3.WorldAsync(fixture);
        var start = await Task3.ClinicTomorrowNoonAsync(fixture);
        var original = await Task3.BookAsync(w.SalesClient, w.Patient.Id, w.Doctor.StaffId, start, 45, "كشف وحشو", "يفضل المساء");

        // Notes omitted (an older client): they are carried as before.
        var moved = await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{original.Id()}/reschedule",
            new { startAt = start.AddHours(2), durationMinutes = 45, doctorId = w.Doctor.StaffId, reason = "كشف وحشو", rescheduleReason = "طلب المريض" },
            original.Version()), HttpStatusCode.Created);
        Assert.Equal("يفضل المساء", moved.GetProperty("salesNotes").GetString());
        Assert.Equal(original.GetProperty("kind").GetString(), moved.GetProperty("kind").GetString());
        Assert.Equal(original.Id(), moved.GetProperty("previousAppointmentId").GetGuid());

        // The dialog sends the edited notes and reason; the new appointment carries them; the old one stays «Rescheduled».
        var again = await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{moved.Id()}/reschedule",
            new
            {
                startAt = start.AddDays(1), durationMinutes = 30, doctorId = w.Doctor.StaffId, reason = "متابعة حشو", rescheduleReason = "ظرف طارئ",
                salesNotes = "اتصل قبلها بساعة",
            }, moved.Version()), HttpStatusCode.Created);
        Assert.Equal("اتصل قبلها بساعة", again.GetProperty("salesNotes").GetString());
        Assert.Equal("متابعة حشو", again.GetProperty("reason").GetString());
        Assert.Equal(30, again.GetProperty("durationMinutes").GetInt32());
        Assert.Equal("Rescheduled", await fixture.Database.ScalarAsync<string>($"SELECT status FROM scheduling.appointments WHERE id = '{moved.Id()}'"));
        Assert.Equal("Rescheduled", await fixture.Database.ScalarAsync<string>($"SELECT status FROM scheduling.appointments WHERE id = '{original.Id()}'"));

        // A second save of the same dialog (stale version / already rescheduled) books nothing new.
        var stale = await w.SalesClient.PostAsync($"/api/sales/appointments/{moved.Id()}/reschedule",
            new { startAt = start.AddDays(2), durationMinutes = 30, doctorId = w.Doctor.StaffId, rescheduleReason = "تكرار" }, moved.Version());
        Assert.True(stale.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity, stale.StatusCode.ToString());
        Assert.Equal(3L, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM scheduling.appointments WHERE patient_id = '{w.Patient.Id}'"));

        // Clearing the notes in the dialog clears them on the new appointment; the notes never reach the Doctor's view.
        var cleared = await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{again.Id()}/reschedule",
            new { startAt = start.AddDays(3), durationMinutes = 30, doctorId = w.Doctor.StaffId, rescheduleReason = "طلب المريض", salesNotes = "" },
            again.Version()), HttpStatusCode.Created);
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("salesNotes").ValueKind);
        var tooLong = await w.SalesClient.PostAsync($"/api/sales/appointments/{cleared.Id()}/reschedule",
            new { startAt = start.AddDays(4), durationMinutes = 30, rescheduleReason = "x", salesNotes = new string('م', 1001) }, cleared.Version());
        Assert.Contains("too_long", (await Http.ProblemAsync(tooLong, HttpStatusCode.BadRequest)).FieldCodes("salesNotes"));
    }

    [Fact] // Part 4: Leads by ORIGINAL registration day (clinic time), counts per day, own Leads only, edits never move a Lead
    public async Task D_leads_are_organised_by_registration_month_and_day()
    {
        using var w = await Task3.WorldAsync(fixture);
        var moderator = await fixture.CreateModeratorAsync(w.Manager);
        using var moderatorClient = await fixture.LoginAsync(moderator.UserName);
        var other = await fixture.CreateSalesAsync(w.Manager);
        var registered = new List<(Guid Id, DateOnly Day)>();
        try
        {
            // Two Leads three days ago, one yesterday (all for this employee), one for another employee.
            fixture.Factory.Clock.Advance(TimeSpan.FromDays(-3));
            var threeDaysAgo = ClinicToday();
            for (var i = 0; i < 2; i++)
            {
                var lead = await Http.JsonAsync(await moderatorClient.PostAsync("/api/moderator/leads",
                    new { name = (string?)null, phone = "0109" + Random.Shared.Next(1_000_000, 9_999_999), salesEmployeeId = w.Sales.StaffId }), HttpStatusCode.Created);
                registered.Add((lead.Id(), threeDaysAgo));
            }

            fixture.Factory.Clock.Advance(TimeSpan.FromDays(2));
            var yesterday = ClinicToday();
            var late = await Http.JsonAsync(await moderatorClient.PostAsync("/api/moderator/leads",
                new { name = "عميل الأمس", phone = "0109" + Random.Shared.Next(1_000_000, 9_999_999), salesEmployeeId = w.Sales.StaffId }), HttpStatusCode.Created);
            registered.Add((late.Id(), yesterday));
            await Http.JsonAsync(await moderatorClient.PostAsync("/api/moderator/leads",
                new { name = "عميل موظف آخر", phone = "0109" + Random.Shared.Next(1_000_000, 9_999_999), salesEmployeeId = other.StaffId }), HttpStatusCode.Created);
        }
        finally
        {
            fixture.Factory.Clock.Reset();
        }

        // A later name edit and contact (today) never move a Lead to another day.
        var first = registered[0];
        var lead0 = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/leads/{first.Id}"));
        await Http.JsonAsync(await w.SalesClient.PutAsync($"/api/sales/leads/{first.Id}/name", new { name = "اسم أضيف اليوم" }, lead0.Version()));
        await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/leads/{first.Id}/contacts",
            new { outcome = "Interested", notes = "مهتم", nextFollowUpDate = D(ClinicToday()) }), HttpStatusCode.Created);

        string Q(DateOnly from, DateOnly to) => $"/api/sales/leads/my?pageSize=100&from={D(from)}&to={D(to)}";
        var day1 = registered[0].Day;
        var day2 = registered[2].Day;
        var onDay1 = (await Http.JsonAsync(await w.SalesClient.GetAsync(Q(day1, day1)))).GetProperty("items").EnumerateArray().Select(l => l.Id()).ToList();
        Assert.Equal(new[] { registered[0].Id, registered[1].Id }.Order(), onDay1.Order());
        var onDay2 = (await Http.JsonAsync(await w.SalesClient.GetAsync(Q(day2, day2)))).GetProperty("items").EnumerateArray().Select(l => l.Id()).ToList();
        Assert.Equal([registered[2].Id], onDay2);
        var today = ClinicToday();
        Assert.Empty((await Http.JsonAsync(await w.SalesClient.GetAsync(Q(today, today)))).GetProperty("items").EnumerateArray());

        // Search still works (inside a range and without one); the follow-up filter still finds the Lead whatever its registration day.
        Assert.Single((await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/leads/my?q={Uri.EscapeDataString("عميل الأمس")}"))).GetProperty("items")
            .EnumerateArray());
        Assert.Contains((await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/leads/my?followUp=due"))).GetProperty("items").EnumerateArray(),
            l => l.Id() == first.Id);

        // The month calendar: counts per clinic day; this employee's Leads only (the other employee's Lead is not counted).
        async Task<Dictionary<string, int>> CalendarAsync(ApiClient client, string route, DateOnly day)
        {
            var calendar = await Http.JsonAsync(await client.GetAsync($"{route}?month={day:yyyy-MM}"));
            Assert.Equal(day.ToString("yyyy-MM"), calendar.GetProperty("month").GetString());
            return calendar.GetProperty("days").EnumerateArray().ToDictionary(d => d.GetProperty("date").GetString()!, d => d.GetProperty("count").GetInt32());
        }

        var mine = await CalendarAsync(w.SalesClient, "/api/sales/leads/my/calendar", day1);
        Assert.Equal(2, mine[D(day1)]);
        if (day2.Month == day1.Month)
        {
            Assert.Equal(1, mine[D(day2)]);
        }

        using var otherClient = await fixture.LoginAsync(other.UserName);
        var theirs = await CalendarAsync(otherClient, "/api/sales/leads/my/calendar", day2);
        Assert.Equal(1, theirs.GetValueOrDefault(D(day2)));
        Assert.False(theirs.ContainsKey(D(day1)) && day1 != day2);

        // The Manager's calendar counts every employee's Leads; the Manager list filters by the same dates.
        var all = await CalendarAsync(w.Manager, "/api/manager/leads/calendar", day2);
        Assert.True(all[D(day2)] >= 2);
        var managerDay = (await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/leads?pageSize=100&from={D(day1)}&to={D(day1)}"))).GetProperty("items")
            .EnumerateArray().Select(l => l.Id()).ToList();
        Assert.Contains(registered[0].Id, managerDay);
        Assert.DoesNotContain(registered[2].Id, managerDay);

        // Bad input is refused; ownership and roles are unchanged.
        await Http.ProblemAsync(await w.SalesClient.GetAsync("/api/sales/leads/my/calendar?month=2026-13"), HttpStatusCode.BadRequest);
        await Http.ProblemAsync(await w.SalesClient.GetAsync($"/api/sales/leads/my?from={D(today)}&to={D(today.AddDays(-1))}"), HttpStatusCode.BadRequest);
        await Http.ProblemAsync(await w.SalesClient.GetAsync($"/api/manager/leads/calendar?month={today:yyyy-MM}"), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.DoctorClient.GetAsync($"/api/sales/leads/my/calendar?month={today:yyyy-MM}"), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await moderatorClient.GetAsync($"/api/sales/leads/my/calendar?month={today:yyyy-MM}"), HttpStatusCode.Forbidden);
    }

    private static async Task<(Guid VisitId, Guid CaseId)> TreatAsync(ApiFixture fixture, Task3World w, string code, string price, object? details = null)
    {
        var appointment = await Task3.BookAsync(w.SalesClient, w.Patient.Id, w.Doctor.StaffId, Task3.Now(fixture));
        await Http.ExpectAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{appointment.Id()}/arrival"), HttpStatusCode.Created);
        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id, appointment.Id());
        var treated = await Task3.AddTreatmentAsync(w.DoctorClient, visit.Id(), code, ["11"], details);
        await Task3.PriceAsync(w.DoctorClient, treated.LastTreatment().GetProperty("recordId").GetGuid(), price);
        return (visit.Id(), treated.LastTreatment().GetProperty("case").Id());
    }

    [Fact] // Part 5: «مصاريف معمل» — required, stored once, read-only for Sales, revised by the Manager, never a payment or an expense
    public async Task E_prosthetics_lab_expenses_sheet_is_read_only_for_sales_and_never_posts_money()
    {
        using var w = await Task3.WorldAsync(fixture);
        var today = ClinicToday();
        var sheetBefore = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/daily-sheet?date={D(today)}"));
        var (visitId, caseId) = await TreatAsync(fixture, w, "FixedProsthetics", "5500.00", new { material = "Zirconia" });

        // Missing, negative and implant parts on a prosthesis are refused; nothing is stored as zero.
        Assert.Contains("required", (await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/fixed-lab/{caseId}", new { }), HttpStatusCode.BadRequest))
            .FieldCodes("amount"));
        await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/fixed-lab/{caseId}", new { amount = "-1.00" }), HttpStatusCode.BadRequest);
        Assert.Contains("not_allowed", (await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/fixed-lab/{caseId}",
            new { crownAmount = "100.00", abutmentAmount = "0", screwAmount = "0" }), HttpStatusCode.BadRequest)).FieldCodes("crownAmount"));
        Assert.Equal(0L, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM finance.fixed_lab_revisions WHERE treatment_case_id = '{caseId}'"));

        await Http.ExpectAsync(await w.DoctorClient.PostAsync($"/api/doctor/fixed-lab/{caseId}", new { amount = "1600.00" }), HttpStatusCode.Created);
        await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/fixed-lab/{caseId}", new { amount = "1700.00" }), HttpStatusCode.Conflict);

        // Sales / Reception reads the case on «مصاريف المعمل» — date, patient, Doctor, type and the expense only.
        var sheet = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/lab-expenses?from={D(today)}&to={D(today)}"));
        var row = Assert.Single(sheet.GetProperty("rows").EnumerateArray(), r => r.GetProperty("treatmentCaseId").GetGuid() == caseId);
        Assert.Equal(1600m, row.Money("labExpense"));
        Assert.Equal("Zirconia", row.GetProperty("material").GetString());
        Assert.Equal(w.PatientName, row.GetProperty("patient").GetProperty("fullName").GetString());
        Assert.Equal(D(today), row.GetProperty("date").GetString());
        Assert.False(row.GetProperty("revised").GetBoolean());
        var members = row.EnumerateObject().Select(p => p.Name).ToList();
        foreach (var forbidden in new[] { "share", "percentage", "entitle", "covered", "price", "paid", "notes", "phone" })
        {
            Assert.DoesNotContain(members, m => m.Contains(forbidden, StringComparison.OrdinalIgnoreCase));
        }

        // Read-only for Sales; the Doctor and the Moderator do not read the sheet.
        await Http.ProblemAsync(await w.SalesClient.PutAsync($"/api/manager/fixed-lab/{caseId}", new { amount = "1.00", reason = "x" }), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.SalesClient.GetAsync($"/api/manager/fixed-lab/{caseId}"), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.DoctorClient.GetAsync("/api/sales/lab-expenses"), HttpStatusCode.Forbidden);
        var moderator = await fixture.CreateModeratorAsync(w.Manager);
        using var moderatorClient = await fixture.LoginAsync(moderator.UserName);
        await Http.ProblemAsync(await moderatorClient.GetAsync("/api/sales/lab-expenses"), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await moderatorClient.GetAsync("/api/sales/implant-expenses"), HttpStatusCode.Forbidden);

        // The Manager reads the same row and revises it (audited revision 2); both sheets follow.
        await Http.JsonAsync(await w.Manager.PutAsync($"/api/manager/fixed-lab/{caseId}", new { amount = "1750.00", reason = "فاتورة المعمل النهائية" }));
        var managerRow = (await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/lab-expenses?from={D(today)}&to={D(today)}"))).GetProperty("rows")
            .EnumerateArray().Single(r => r.GetProperty("treatmentCaseId").GetGuid() == caseId);
        Assert.Equal(1750m, managerRow.Money("labExpense"));
        Assert.True(managerRow.GetProperty("revised").GetBoolean());
        Assert.Equal(2L, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM finance.fixed_lab_revisions WHERE treatment_case_id = '{caseId}'"));
        Assert.Equal(1L, await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM audit.audit_log WHERE action = 'finance.fixed_lab.revised' AND entity_id = '{caseId}'"));

        // Not money: no payment, no expense and no Daily Sheet figure moved because of the lab expense (before finalization or after).
        await Task3.FinalizeAsync(w.DoctorClient, visitId);
        var sheetAfter = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/daily-sheet?date={D(today)}"));
        Assert.Equal(sheetBefore.GetProperty("summary").Money("expenses"), sheetAfter.GetProperty("summary").Money("expenses"));
        Assert.Equal(sheetBefore.GetProperty("summary").Money("grossCash"), sheetAfter.GetProperty("summary").Money("grossCash"));
        Assert.Equal(0L, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM finance.payments WHERE patient_id = '{w.Patient.Id}'"));
        var cost = sheetAfter.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("visitId").ValueKind == JsonValueKind.String
            && r.GetProperty("visitId").GetGuid() == visitId).Money("cost");
        Assert.Equal(5500m, cost); // the patient price — never the lab expense
    }

    [Fact] // «مصاريف زراعة» (Owner decision 2026-11-27): Crown / Abutment / Screw required, total computed on the server, revisions with parts, history readable
    public async Task F_implant_expense_parts_are_required_summed_on_the_server_and_never_contradict_the_total()
    {
        using var w = await Task3.WorldAsync(fixture);
        var today = ClinicToday();
        var expensesBefore = await fixture.Database.ScalarAsync<long>("SELECT count(*) FROM expenses.clinic_expenses");
        var (_, caseId) = await TreatAsync(fixture, w, "Implant", "15000.00");

        // The single amount alone is no longer enough for an Implant; every part is required (blank is never zero).
        var onlyAmount = await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/fixed-lab/{caseId}", new { amount = "3000.00" }), HttpStatusCode.BadRequest);
        Assert.Contains("required", onlyAmount.FieldCodes("crownAmount"));
        Assert.Contains("required", onlyAmount.FieldCodes("abutmentAmount"));
        Assert.Contains("required", onlyAmount.FieldCodes("screwAmount"));
        var oneMissing = await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/fixed-lab/{caseId}",
            new { crownAmount = "2000.00", abutmentAmount = "300.00" }), HttpStatusCode.BadRequest);
        Assert.Contains("required", oneMissing.FieldCodes("screwAmount"));
        await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/fixed-lab/{caseId}",
            new { crownAmount = "2000.00", abutmentAmount = "-1.00", screwAmount = "700.00" }), HttpStatusCode.BadRequest);
        await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/fixed-lab/{caseId}",
            new { crownAmount = "2000.005", abutmentAmount = "1.00", screwAmount = "700.00" }), HttpStatusCode.BadRequest);
        Assert.Contains("invalid", (await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/fixed-lab/{caseId}",
            new { amount = "9999.00", crownAmount = "2000.00", abutmentAmount = "300.00", screwAmount = "700.00" }), HttpStatusCode.BadRequest)).FieldCodes("amount"));
        // The earlier part names are no longer accepted: a client still sending them is refused, never silently read as Crown / Screw.
        await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/fixed-lab/{caseId}",
            new { implantFixtureAmount = "2000.00", accessoriesAmount = "300.00", abutmentAmount = "700.00" }), HttpStatusCode.BadRequest);
        Assert.Equal(0L, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM finance.fixed_lab_revisions WHERE treatment_case_id = '{caseId}'"));

        // Explicit zero is a real answer; the server stores the sum as the case's cost (Crown + Abutment + Screw).
        var entered = await Http.JsonAsync(await w.DoctorClient.PostAsync($"/api/doctor/fixed-lab/{caseId}",
            new { crownAmount = "2250.50", abutmentAmount = "0", screwAmount = "749.50" }), HttpStatusCode.Created);
        Assert.Equal(3000m, entered.Money("currentAmount"));
        var read = await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/fixed-lab/{caseId}"));
        Assert.Equal(2250.50m, read.GetProperty("implantParts").Money("crown"));
        Assert.Equal(0m, read.GetProperty("implantParts").Money("abutment"));
        Assert.Equal(749.50m, read.GetProperty("implantParts").Money("screw"));
        Assert.Equal(JsonValueKind.Null, read.GetProperty("legacyImplantParts").ValueKind);
        Assert.Equal("2250.50|0.00|749.50|3000.00|", await fixture.Database.ScalarAsync<string>($"""
            SELECT concat_ws('|', crown_part_amount, abutment_part_amount, screw_part_amount, amount, '') || coalesce(implant_fixture_amount::text, '')
              FROM finance.fixed_lab_revisions WHERE treatment_case_id = '{caseId}'
            """)); // the three new parts persisted; the earlier-breakdown columns stay empty
        Assert.Equal(1L, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM finance.fixed_lab_revisions WHERE treatment_case_id = '{caseId}'"));

        // «مصاريف الزراعة» for Sales (read-only) and the Manager: the three parts and their total.
        var row = (await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/implant-expenses?from={D(today)}&to={D(today)}"))).GetProperty("rows")
            .EnumerateArray().Single(r => r.GetProperty("treatmentCaseId").GetGuid() == caseId);
        Assert.Equal(2250.50m, row.Money("crown"));
        Assert.Equal(0m, row.Money("abutment"));
        Assert.Equal(749.50m, row.Money("screw"));
        Assert.Equal(3000m, row.Money("total"));
        Assert.DoesNotContain((await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/lab-expenses?from={D(today)}&to={D(today)}"))).GetProperty("rows")
            .EnumerateArray(), r => r.GetProperty("treatmentCaseId").GetGuid() == caseId); // kept apart from the prosthetics sheet

        // The Manager revises with the three parts (an amount alone is refused, so the total and its parts can never disagree).
        Assert.Contains("required", (await Http.ProblemAsync(await w.Manager.PutAsync($"/api/manager/fixed-lab/{caseId}",
            new { amount = "3200.00", reason = "فاتورة" }), HttpStatusCode.BadRequest)).FieldCodes("crownAmount"));
        var revised = await Http.JsonAsync(await w.Manager.PutAsync($"/api/manager/fixed-lab/{caseId}",
            new { crownAmount = "2400.00", abutmentAmount = "100.00", screwAmount = "700.00", reason = "فاتورة المورد" }));
        Assert.Equal(3200m, revised.Money("currentAmount"));
        Assert.True(revised.GetProperty("isImplant").GetBoolean());
        var history = revised.GetProperty("revisions").EnumerateArray().ToList();
        Assert.Equal(2, history.Count);
        Assert.Equal(2250.50m, history[0].GetProperty("implantParts").Money("crown")); // the first entry is never rewritten
        Assert.Equal(2400m, history[1].GetProperty("implantParts").Money("crown"));
        Assert.Equal(700m, history[1].GetProperty("implantParts").Money("screw"));
        var managerRow = (await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/implant-expenses?from={D(today)}&to={D(today)}"))).GetProperty("rows")
            .EnumerateArray().Single(r => r.GetProperty("treatmentCaseId").GetGuid() == caseId);
        Assert.Equal(3200m, managerRow.Money("total"));
        Assert.True(managerRow.GetProperty("revised").GetBoolean());

        // The database itself refuses parts that do not add up to the amount, a part without the others, a negative part, or both
        // breakdowns on one revision (the earlier parts are never mixed with Crown / Abutment / Screw).
        var expenseId = await fixture.Database.ScalarAsync<string>($"SELECT fixed_lab_expense_id::text FROM finance.fixed_lab_revisions WHERE treatment_case_id = '{caseId}' LIMIT 1");
        foreach (var parts in new[]
                 {
                     "100.00, 100.00, 100.00, NULL, NULL, NULL", "999.00, NULL, NULL, NULL, NULL, NULL", "1000.00, -1.00, 0.00, NULL, NULL, NULL",
                     "333.00, 333.00, 333.00, 333.00, 333.00, 333.00",
                 })
        {
            await Assert.ThrowsAnyAsync<Npgsql.PostgresException>(() => fixture.Database.ExecuteAsync($"""
                INSERT INTO finance.fixed_lab_revisions (id, fixed_lab_expense_id, treatment_case_id, revision_number, amount, entered_by_user_id, entered_by_role,
                    entered_at, reason, crown_part_amount, abutment_part_amount, screw_part_amount, implant_fixture_amount, accessories_amount, abutment_amount)
                VALUES (gen_random_uuid(), '{expenseId}', '{caseId}', 9, 999.00, '{w.Doctor.UserId}', 'MANAGER', now(), 'x', {parts})
                """));
        }

        // A historical Implant with its total only (entered before the breakdown): readable, its parts empty — never invented.
        var (_, legacyCase) = await TreatAsync(fixture, w, "Implant", "9000.00");
        var legacyExpense = Guid.NewGuid();
        await fixture.Database.ExecuteAsync($"""
            INSERT INTO finance.fixed_lab_expenses (id, treatment_case_id, patient_id, entered_by_doctor_id, created_at)
            VALUES ('{legacyExpense}', '{legacyCase}', '{w.Patient.Id}', '{w.Doctor.StaffId}', now());
            INSERT INTO finance.fixed_lab_revisions (id, fixed_lab_expense_id, treatment_case_id, revision_number, amount, entered_by_user_id, entered_by_role, entered_at)
            VALUES (gen_random_uuid(), '{legacyExpense}', '{legacyCase}', 1, 2500.00, '{w.Doctor.UserId}', 'DOCTOR', now());
            """);
        var legacy = (await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/implant-expenses?from={D(today)}&to={D(today)}"))).GetProperty("rows")
            .EnumerateArray().Single(r => r.GetProperty("treatmentCaseId").GetGuid() == legacyCase);
        Assert.Equal(2500m, legacy.Money("total"));
        Assert.Equal("TotalOnly", legacy.GetProperty("costKind").GetString());
        Assert.Equal(JsonValueKind.Null, legacy.GetProperty("crown").ValueKind);
        Assert.Equal(JsonValueKind.Null, legacy.GetProperty("abutment").ValueKind);
        Assert.Equal(JsonValueKind.Null, legacy.GetProperty("screw").ValueKind);
        var legacyRead = await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/fixed-lab/{legacyCase}"));
        Assert.Equal(JsonValueKind.Null, legacyRead.GetProperty("implantParts").ValueKind);
        Assert.Equal(JsonValueKind.Null, legacyRead.GetProperty("legacyImplantParts").ValueKind);

        // An Implant saved with the earlier breakdown (2026-11-21 – 2026-11-27): kept and readable under its own names — not relabelled.
        var (_, earlierCase) = await TreatAsync(fixture, w, "Implant", "8000.00");
        var earlierExpense = Guid.NewGuid();
        await fixture.Database.ExecuteAsync($"""
            INSERT INTO finance.fixed_lab_expenses (id, treatment_case_id, patient_id, entered_by_doctor_id, created_at)
            VALUES ('{earlierExpense}', '{earlierCase}', '{w.Patient.Id}', '{w.Doctor.StaffId}', now());
            INSERT INTO finance.fixed_lab_revisions (id, fixed_lab_expense_id, treatment_case_id, revision_number, amount, entered_by_user_id, entered_by_role, entered_at,
                                                     implant_fixture_amount, accessories_amount, abutment_amount)
            VALUES (gen_random_uuid(), '{earlierExpense}', '{earlierCase}', 1, 4500.00, '{w.Doctor.UserId}', 'DOCTOR', now(), 3500.00, 600.00, 400.00);
            """);
        var earlierRead = await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/fixed-lab/{earlierCase}"));
        Assert.Equal(JsonValueKind.Null, earlierRead.GetProperty("implantParts").ValueKind);
        Assert.Equal((3500m, 600m, 400m), (earlierRead.GetProperty("legacyImplantParts").Money("implantFixture"),
            earlierRead.GetProperty("legacyImplantParts").Money("accessories"), earlierRead.GetProperty("legacyImplantParts").Money("tarboosh")));
        var earlierHistory = (await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/fixed-lab/{earlierCase}"))).GetProperty("revisions").EnumerateArray().Single();
        Assert.Equal(3500m, earlierHistory.GetProperty("legacyImplantParts").Money("implantFixture"));
        Assert.Equal(JsonValueKind.Null, earlierHistory.GetProperty("implantParts").ValueKind);

        // Internal cost only: no payment and no operating expense came from any of it.
        Assert.Equal(0L, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM finance.payments WHERE patient_id = '{w.Patient.Id}'"));
        Assert.Equal(expensesBefore, await fixture.Database.ScalarAsync<long>("SELECT count(*) FROM expenses.clinic_expenses"));
    }
}
