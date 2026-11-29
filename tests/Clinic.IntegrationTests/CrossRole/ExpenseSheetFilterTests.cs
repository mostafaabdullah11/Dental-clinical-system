using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Clinical;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Finance;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.CrossRole;

/// <summary>
/// Owner decision 2026-11-21 («مصاريف المعمل» / «مصاريف الزراعة» complete): both sheets filter on the server by Doctor (by id), date
/// range and patient name / code — together — and page the result without hiding rows; every total and count covers exactly the filtered
/// cases. Real cases are opened by real Doctors through the API; the database is touched only to age a case or to plant a pre-breakdown
/// Implant (history that the API can no longer create).
/// </summary>
public sealed class ExpenseSheetFilterTests(ApiFixture fixture)
{
    private static readonly TimeZoneInfo Cairo = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");

    private DateOnly ClinicToday() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(fixture.Factory.Clock.UtcNow, Cairo).DateTime);

    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    private async Task<Guid> VisitAsync(Task3World w)
    {
        var appointment = await Task3.BookAsync(w.SalesClient, w.Patient.Id, w.Doctor.StaffId, Task3.Now(fixture));
        await Http.ExpectAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{appointment.Id()}/arrival"), HttpStatusCode.Created);
        return (await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id, appointment.Id())).Id();
    }

    /// <summary>
    /// Opens and prices one case in the Visit (the Doctor enters an internal cost on priced work only) and, unless <paramref name="cost"/>
    /// is null, records its internal cost as the Doctor.
    /// </summary>
    private static async Task<Guid> CaseAsync(Task3World w, Guid visitId, string code, string tooth, object? details, object? cost)
    {
        var treated = await Task3.AddTreatmentAsync(w.DoctorClient, visitId, code, [tooth], details);
        var caseId = treated.LastTreatment().GetProperty("case").Id();
        await Task3.PriceAsync(w.DoctorClient, treated.LastTreatment().GetProperty("recordId").GetGuid(), "5000.00");
        if (cost is not null)
        {
            await Http.ExpectAsync(await w.DoctorClient.PostAsync($"/api/doctor/fixed-lab/{caseId}", cost), HttpStatusCode.Created);
        }

        return caseId;
    }

    /// <summary>Owner decision 2026-11-27: an Implant's cost is entered as Crown, Abutment and Screw.</summary>
    private static object Implant(string crown, string abutment, string screw) =>
        new { crownAmount = crown, abutmentAmount = abutment, screwAmount = screw };

    private static async Task<JsonElement> SheetAsync(ApiClient client, string url) => await Http.JsonAsync(await client.GetAsync(url));

    private static List<JsonElement> Rows(JsonElement sheet) => sheet.GetProperty("rows").EnumerateArray().ToList();

    private static Guid CaseOf(JsonElement row) => row.GetProperty("treatmentCaseId").GetGuid();

    [Fact] // «مصاريف المعمل»: Fixed + Removable of each Doctor, «نوع التركيبة» / «تفاصيل التركيبة», the Doctor filter and its totals
    public async Task Lab_sheet_lists_fixed_and_removable_cases_and_filters_by_doctor_with_matching_totals()
    {
        using var a = await Task3.WorldAsync(fixture);
        using var b = await Task3.WorldAsync(fixture);
        var today = ClinicToday();
        var visitA = await VisitAsync(a);
        var fixedA = await CaseAsync(a, visitA, "FixedProsthetics", "11", new { material = "Zirconia" }, new { amount = "1000.00" });
        var removableA = await CaseAsync(a, visitA, "RemovableProsthetics", "41", new { type = "Complete", material = "StandardAcrylic" }, new { amount = "400.50" });
        var implantA = await CaseAsync(a, visitA, "Implant", "36", null, Implant("2000.00", "300.00", "700.00"));
        var visitB = await VisitAsync(b);
        var fixedB = await CaseAsync(b, visitB, "FixedProsthetics", "21", new { material = "PorcelainPFM" }, new { amount = "1200.00" });
        var pendingB = await CaseAsync(b, visitB, "FixedProsthetics", "22", new { material = "Zirconia" }, null);

        var range = $"from={D(today)}&to={D(today)}";
        var onlyA = await SheetAsync(a.SalesClient, $"/api/sales/lab-expenses?{range}&doctorId={a.Doctor.StaffId}");
        Assert.Equal(new[] { fixedA, removableA }.Order(), Rows(onlyA).Select(CaseOf).Order());
        Assert.All(Rows(onlyA), r => Assert.Equal(a.Doctor.StaffId, r.GetProperty("doctorId").GetGuid()));
        Assert.Equal(1400.50m, onlyA.Money("total"));
        Assert.Equal(2, onlyA.GetProperty("totalCount").GetInt32());
        Assert.Equal(0, onlyA.GetProperty("withoutExpense").GetInt32());
        Assert.Equal(a.Doctor.StaffId, onlyA.GetProperty("doctorId").GetGuid());
        var removable = Rows(onlyA).Single(r => CaseOf(r) == removableA);
        Assert.Equal("RemovableProsthetics", removable.GetProperty("procedureCode").GetString());
        Assert.Equal("Complete", removable.GetProperty("prosthesisType").GetString());
        Assert.Equal("StandardAcrylic", removable.GetProperty("material").GetString());
        Assert.Equal(a.Patient.Code, removable.GetProperty("patient").GetProperty("patientCode").GetString());
        Assert.DoesNotContain(Rows(onlyA), r => CaseOf(r) == implantA); // the Implant is on its own sheet

        var onlyB = await SheetAsync(b.SalesClient, $"/api/sales/lab-expenses?{range}&doctorId={b.Doctor.StaffId}");
        Assert.Equal(new[] { fixedB, pendingB }.Order(), Rows(onlyB).Select(CaseOf).Order());
        Assert.Equal(1200m, onlyB.Money("total")); // a cost not yet entered is counted, never summed as zero-in-disguise
        Assert.Equal(1, onlyB.GetProperty("withoutExpense").GetInt32());
        Assert.Equal(JsonValueKind.Null, Rows(onlyB).Single(r => CaseOf(r) == pendingB).GetProperty("labExpense").ValueKind);

        // «كل الأطباء»: both Doctors' cases; the totals are exactly the sum of the listed rows (one page holds them all here).
        var all = await SheetAsync(a.SalesClient, $"/api/sales/lab-expenses?{range}&pageSize=200");
        Assert.True(all.GetProperty("totalCount").GetInt32() <= 200);
        Assert.Equal(all.GetProperty("totalCount").GetInt32(), Rows(all).Count);
        Assert.Equal(Rows(all).Sum(r => r.GetProperty("labExpense").ValueKind == JsonValueKind.Null ? 0m : r.Money("labExpense")), all.Money("total"));
        Assert.Equal(Rows(all).Count(r => r.GetProperty("labExpense").ValueKind == JsonValueKind.Null), all.GetProperty("withoutExpense").GetInt32());
        foreach (var id in new[] { fixedA, removableA, fixedB, pendingB })
        {
            Assert.Contains(Rows(all), r => CaseOf(r) == id);
        }

        // The Doctor dropdown comes from the database, by id (never a hard-coded name), and carries no percentage or share.
        var doctors = all.GetProperty("doctors").EnumerateArray().ToList();
        Assert.Contains(doctors, d => d.Id() == a.Doctor.StaffId && d.GetProperty("isActive").GetBoolean());
        Assert.Contains(doctors, d => d.Id() == b.Doctor.StaffId);
        Assert.All(doctors, d => Assert.Equal(new[] { "fullName", "id", "isActive" }, d.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)));

        // The Manager reads the very same filtered rows and totals.
        var managerA = await SheetAsync(a.Manager, $"/api/manager/lab-expenses?{range}&doctorId={a.Doctor.StaffId}");
        Assert.Equal(Rows(onlyA).Select(CaseOf), Rows(managerA).Select(CaseOf));
        Assert.Equal(onlyA.Money("total"), managerA.Money("total"));
    }

    [Fact] // «مصاريف الزراعة»: the three parts per Doctor, the part totals, and the older total-only cases kept apart, never re-split
    public async Task Implant_sheet_filters_by_doctor_with_three_part_totals_and_total_only_history()
    {
        using var a = await Task3.WorldAsync(fixture);
        using var b = await Task3.WorldAsync(fixture);
        var today = ClinicToday();
        var implantA = await CaseAsync(a, await VisitAsync(a), "Implant", "36", null, Implant("2000.00", "300.00", "700.00"));
        var visitB = await VisitAsync(b);
        var implantB = await CaseAsync(b, visitB, "Implant", "46", null, Implant("1500.25", "0", "500.00"));
        var legacyB = await CaseAsync(b, visitB, "Implant", "47", null, null);
        var earlierB = await CaseAsync(b, visitB, "Implant", "45", null, null);
        var fixedB = await CaseAsync(b, visitB, "FixedProsthetics", "21", new { material = "Zirconia" }, new { amount = "900.00" });
        // Two historical rows as they exist in the database: a total-only implant (before any breakdown) and one entered with the earlier
        // 2026-11-21 breakdown («سعر الزرعة» / «الأكسسوريز» / «سعر الطربوش» = implant_fixture / accessories / abutment columns).
        var legacyExpense = Guid.NewGuid();
        var earlierExpense = Guid.NewGuid();
        await fixture.Database.ExecuteAsync($"""
            INSERT INTO finance.fixed_lab_expenses (id, treatment_case_id, patient_id, entered_by_doctor_id, created_at)
            VALUES ('{legacyExpense}', '{legacyB}', '{b.Patient.Id}', '{b.Doctor.StaffId}', now()),
                   ('{earlierExpense}', '{earlierB}', '{b.Patient.Id}', '{b.Doctor.StaffId}', now());
            INSERT INTO finance.fixed_lab_revisions (id, fixed_lab_expense_id, treatment_case_id, revision_number, amount, entered_by_user_id, entered_by_role, entered_at)
            VALUES (gen_random_uuid(), '{legacyExpense}', '{legacyB}', 1, 2500.00, '{b.Doctor.UserId}', 'DOCTOR', now());
            INSERT INTO finance.fixed_lab_revisions (id, fixed_lab_expense_id, treatment_case_id, revision_number, amount, entered_by_user_id, entered_by_role, entered_at,
                                                     implant_fixture_amount, accessories_amount, abutment_amount)
            VALUES (gen_random_uuid(), '{earlierExpense}', '{earlierB}', 1, 1500.00, '{b.Doctor.UserId}', 'DOCTOR', now(), 1000.00, 200.00, 300.00);
            """);

        var range = $"from={D(today)}&to={D(today)}";
        var onlyA = await SheetAsync(a.SalesClient, $"/api/sales/implant-expenses?{range}&doctorId={a.Doctor.StaffId}");
        var rowA = Assert.Single(Rows(onlyA));
        Assert.Equal(implantA, CaseOf(rowA));
        Assert.Equal((2000m, 300m, 700m, 3000m), (rowA.Money("crown"), rowA.Money("abutment"), rowA.Money("screw"), rowA.Money("total")));
        Assert.Equal("Parts", rowA.GetProperty("costKind").GetString());
        Assert.Equal((2000m, 300m, 700m, 0m, 3000m),
            (onlyA.Money("crownTotal"), onlyA.Money("abutmentTotal"), onlyA.Money("screwTotal"), onlyA.Money("withoutBreakdownTotal"), onlyA.Money("total")));

        var onlyB = await SheetAsync(b.Manager, $"/api/manager/implant-expenses?{range}&doctorId={b.Doctor.StaffId}");
        Assert.Equal(new[] { implantB, legacyB, earlierB }.Order(), Rows(onlyB).Select(CaseOf).Order()); // the prosthesis is not on this sheet
        Assert.DoesNotContain(Rows(onlyB), r => CaseOf(r) == fixedB);
        var legacy = Rows(onlyB).Single(r => CaseOf(r) == legacyB);
        Assert.Equal("TotalOnly", legacy.GetProperty("costKind").GetString());
        Assert.Equal(2500m, legacy.Money("total"));
        Assert.Equal(JsonValueKind.Null, legacy.GetProperty("crown").ValueKind);
        Assert.Equal(JsonValueKind.Null, legacy.GetProperty("earlierImplantFixture").ValueKind);
        // The earlier breakdown is readable under its own names and never shown as Crown / Abutment / Screw.
        var earlier = Rows(onlyB).Single(r => CaseOf(r) == earlierB);
        Assert.Equal("EarlierParts", earlier.GetProperty("costKind").GetString());
        Assert.Equal((1000m, 200m, 300m, 1500m),
            (earlier.Money("earlierImplantFixture"), earlier.Money("earlierAccessories"), earlier.Money("earlierTarboosh"), earlier.Money("total")));
        Assert.All(new[] { "crown", "abutment", "screw" }, k => Assert.Equal(JsonValueKind.Null, earlier.GetProperty(k).ValueKind));
        Assert.Equal(1500.25m, onlyB.Money("crownTotal"));
        Assert.Equal(0m, onlyB.Money("abutmentTotal"));
        Assert.Equal(500m, onlyB.Money("screwTotal"));
        Assert.Equal(4000m, onlyB.Money("withoutBreakdownTotal")); // 2,500 total-only + 1,500 earlier breakdown — never re-split
        Assert.Equal(2, onlyB.GetProperty("withoutBreakdownCount").GetInt32());
        Assert.Equal(6000.25m, onlyB.Money("total")); // Crown + Abutment + Screw + without breakdown, exactly
        Assert.Equal(onlyB.Money("crownTotal") + onlyB.Money("abutmentTotal") + onlyB.Money("screwTotal") + onlyB.Money("withoutBreakdownTotal"),
            onlyB.Money("total"));

        // Sales / Reception reads the same figures.
        var salesB = await SheetAsync(b.SalesClient, $"/api/sales/implant-expenses?{range}&doctorId={b.Doctor.StaffId}");
        Assert.Equal(onlyB.Money("total"), salesB.Money("total"));
        Assert.Equal(Rows(onlyB).Select(CaseOf), Rows(salesB).Select(CaseOf));
    }

    [Fact] // the filters together: date range × Doctor × patient name / code, pages that never hide a case, totals over every page
    public async Task Sheet_filters_combine_and_pages_keep_totals_over_the_whole_filtered_set()
    {
        using var a = await Task3.WorldAsync(fixture);
        using var b = await Task3.WorldAsync(fixture);
        var today = ClinicToday();
        var visit = await VisitAsync(a);
        var c1 = await CaseAsync(a, visit, "FixedProsthetics", "11", new { material = "Zirconia" }, new { amount = "100.00" });
        var c2 = await CaseAsync(a, visit, "FixedProsthetics", "12", new { material = "Zirconia" }, new { amount = "200.00" });
        var c3 = await CaseAsync(a, visit, "RemovableProsthetics", "44", new { type = "Partial", material = "StandardAcrylic" }, new { amount = "300.00" });
        await CaseAsync(b, await VisitAsync(b), "FixedProsthetics", "21", new { material = "Zirconia" }, new { amount = "999.00" });
        await fixture.Database.ExecuteAsync($"UPDATE clinical.treatment_cases SET started_at = started_at - interval '40 days' WHERE id = '{c3}'");

        var doctor = $"doctorId={a.Doctor.StaffId}";
        var todayOnly = await SheetAsync(a.SalesClient, $"/api/sales/lab-expenses?from={D(today)}&to={D(today)}&{doctor}");
        Assert.Equal(new[] { c1, c2 }.Order(), Rows(todayOnly).Select(CaseOf).Order());
        Assert.Equal(300m, todayOnly.Money("total"));
        var wide = $"from={D(today.AddDays(-45))}&to={D(today)}&{doctor}";
        var both = await SheetAsync(a.SalesClient, $"/api/sales/lab-expenses?{wide}");
        Assert.Equal(3, both.GetProperty("totalCount").GetInt32());
        Assert.Equal(600m, both.Money("total"));
        var aged = Rows(both).Single(r => CaseOf(r) == c3);
        Assert.Equal(D(today.AddDays(-40)), aged.GetProperty("date").GetString());
        Assert.Equal(c3, CaseOf(Rows(both)[^1])); // newest first

        // Pages: 2 + 1 rows, the same count and total on every page, nothing silently dropped; past the end is empty, not an error.
        var page1 = await SheetAsync(a.SalesClient, $"/api/sales/lab-expenses?{wide}&pageSize=2&page=1");
        var page2 = await SheetAsync(a.SalesClient, $"/api/sales/lab-expenses?{wide}&pageSize=2&page=2");
        var page3 = await SheetAsync(a.SalesClient, $"/api/sales/lab-expenses?{wide}&pageSize=2&page=3");
        Assert.Equal((2, 1, 0), (Rows(page1).Count, Rows(page2).Count, Rows(page3).Count));
        Assert.Equal(new[] { c1, c2, c3 }.Order(), Rows(page1).Concat(Rows(page2)).Select(CaseOf).Order());
        foreach (var page in new[] { page1, page2, page3 })
        {
            Assert.Equal(3, page.GetProperty("totalCount").GetInt32());
            Assert.Equal(600m, page.Money("total"));
            Assert.Equal(2, page.GetProperty("pageSize").GetInt32());
        }

        // Patient search by name or code (case-insensitive), combined with the Doctor and the dates.
        var byName = await SheetAsync(a.SalesClient, $"/api/sales/lab-expenses?{wide}&q={Uri.EscapeDataString(a.PatientName)}");
        Assert.Equal(3, Rows(byName).Count);
        Assert.Equal(a.PatientName, byName.GetProperty("query").GetString());
        var byCode = await SheetAsync(a.SalesClient, $"/api/sales/lab-expenses?from={D(today.AddDays(-45))}&to={D(today)}&q={a.Patient.Code.ToLowerInvariant()}");
        Assert.Equal(new[] { c1, c2, c3 }.Order(), Rows(byCode).Select(CaseOf).Order());
        Assert.Equal(600m, byCode.Money("total"));
        var otherPatient = await SheetAsync(a.SalesClient, $"/api/sales/lab-expenses?{wide}&q={Uri.EscapeDataString(b.PatientName)}");
        Assert.Empty(Rows(otherPatient)); // Doctor A has no case of B's patient
        Assert.Equal(0m, otherPatient.Money("total"));
        Assert.Equal(0, otherPatient.GetProperty("totalCount").GetInt32());
        foreach (var wildcard in new[] { "%", "_", "\\" })
        {
            Assert.Empty(Rows(await SheetAsync(a.SalesClient, $"/api/sales/lab-expenses?{wide}&q={Uri.EscapeDataString(wildcard)}"))); // literal, never a pattern
        }

        // Bad input is refused, never guessed.
        foreach (var bad in new[]
        {
            $"from={D(today)}&to={D(today.AddDays(-1))}", $"from={D(today.AddDays(-401))}&to={D(today)}", "pageSize=0", "pageSize=201", "page=0",
            $"q={new string('ا', 101)}", "doctorId=not-a-guid",
        })
        {
            await Http.ProblemAsync(await a.SalesClient.GetAsync($"/api/sales/lab-expenses?{bad}"), HttpStatusCode.BadRequest);
            await Http.ProblemAsync(await a.Manager.GetAsync($"/api/manager/implant-expenses?{bad}"), HttpStatusCode.BadRequest);
        }
    }

    [Fact] // who reads what; the Manager's revision reaches Sales' filtered totals at once; a deactivated Doctor stays filterable; never money
    public async Task Sheets_stay_role_scoped_follow_manager_revisions_and_never_create_money()
    {
        using var a = await Task3.WorldAsync(fixture);
        var today = ClinicToday();
        var expensesBefore = await fixture.Database.ScalarAsync<long>("SELECT count(*) FROM expenses.clinic_expenses");
        var visit = await VisitAsync(a);
        var lab = await CaseAsync(a, visit, "FixedProsthetics", "11", new { material = "Zirconia" }, new { amount = "1000.00" });
        var implant = await CaseAsync(a, visit, "Implant", "36", null, Implant("2000.00", "300.00", "700.00"));
        var filter = $"from={D(today)}&to={D(today)}&doctorId={a.Doctor.StaffId}";

        // Roles: Sales and the Manager read (by permission key — the same rows on either route, ENDPOINT_ROLE_MATRIX.md); the Doctor and the
        // Moderator never; Sales never revises.
        var moderator = await fixture.CreateModeratorAsync(a.Manager);
        using var moderatorClient = await fixture.LoginAsync(moderator.UserName);
        foreach (var kind in new[] { "lab-expenses", "implant-expenses" })
        {
            await Http.ProblemAsync(await a.DoctorClient.GetAsync($"/api/sales/{kind}?{filter}"), HttpStatusCode.Forbidden);
            await Http.ProblemAsync(await a.DoctorClient.GetAsync($"/api/manager/{kind}?{filter}"), HttpStatusCode.Forbidden);
            await Http.ProblemAsync(await moderatorClient.GetAsync($"/api/sales/{kind}?{filter}"), HttpStatusCode.Forbidden);
            await Http.ProblemAsync(await moderatorClient.GetAsync($"/api/manager/{kind}?{filter}"), HttpStatusCode.Forbidden);
        }

        await Http.ProblemAsync(await a.SalesClient.PutAsync($"/api/manager/fixed-lab/{lab}", new { amount = "1.00", reason = "x" }), HttpStatusCode.Forbidden);

        // The Manager revises both costs; Sales' filtered sheets show the new figures and totals on the next read (no cache, no copy).
        await Http.JsonAsync(await a.Manager.PutAsync($"/api/manager/fixed-lab/{lab}", new { amount = "1150.00", reason = "فاتورة المعمل النهائية" }));
        await Http.JsonAsync(await a.Manager.PutAsync($"/api/manager/fixed-lab/{implant}",
            new { crownAmount = "2100.00", abutmentAmount = "300.00", screwAmount = "650.00", reason = "فاتورة المورد" }));
        var labSheet = await SheetAsync(a.SalesClient, $"/api/sales/lab-expenses?{filter}");
        Assert.Equal(1150m, labSheet.Money("total"));
        Assert.True(Assert.Single(Rows(labSheet)).GetProperty("revised").GetBoolean());
        var implantSheet = await SheetAsync(a.SalesClient, $"/api/sales/implant-expenses?{filter}");
        Assert.Equal((2100m, 300m, 650m, 3050m),
            (implantSheet.Money("crownTotal"), implantSheet.Money("abutmentTotal"), implantSheet.Money("screwTotal"), implantSheet.Money("total")));

        // A deactivated Doctor keeps their old cases: still in the dropdown (marked inactive) and still filterable.
        await Http.ExpectAsync(await a.Manager.PostAsync($"/api/manager/staff/{a.Doctor.StaffId}/deactivate"), HttpStatusCode.OK);
        var afterDeactivation = await SheetAsync(a.Manager, $"/api/manager/lab-expenses?{filter}");
        Assert.Equal(lab, CaseOf(Assert.Single(Rows(afterDeactivation))));
        var listed = afterDeactivation.GetProperty("doctors").EnumerateArray().Single(d => d.Id() == a.Doctor.StaffId);
        Assert.False(listed.GetProperty("isActive").GetBoolean());

        // Internal costs only: no payment, no operating expense, nothing on the Daily Sheet's expenses came from any of it.
        Assert.Equal(0L, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM finance.payments WHERE patient_id = '{a.Patient.Id}'"));
        Assert.Equal(expensesBefore, await fixture.Database.ScalarAsync<long>("SELECT count(*) FROM expenses.clinic_expenses"));
    }
}
