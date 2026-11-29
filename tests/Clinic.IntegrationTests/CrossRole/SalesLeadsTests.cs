using System.Globalization;
using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Clinical;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.CrossRole;

/// <summary>
/// Owner decisions 2026-11-27 on «عملائي المحتملون»: Sales / Reception creates Leads directly (its own — the Moderator intake and the
/// Manager's creation are unchanged), and the month / day organisation filters the list on the server by the ORIGINAL registration time in
/// the clinic time zone, together with the search, with counts and pages that agree.
/// </summary>
public sealed class SalesLeadsTests(ApiFixture fixture)
{
    private static readonly TimeZoneInfo Cairo = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");

    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private DateOnly ClinicToday() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(fixture.Factory.Clock.UtcNow, Cairo).DateTime);

    private static string NewPhone() => "0105" + Random.Shared.Next(1_000_000, 9_999_999);

    private static List<Guid> Ids(JsonElement page) => page.GetProperty("items").EnumerateArray().Select(l => l.Id()).ToList();

    [Fact] // tests 20–26: Sales creates its own Lead (phone only or named), the Moderator / Manager keep theirs, duplicates are only a hint
    public async Task Sales_creates_its_own_leads_and_the_moderator_and_manager_keep_their_creation()
    {
        using var w = await Task3.WorldAsync(fixture);
        var today = ClinicToday();
        var auditBefore = await fixture.Database.ScalarAsync<long>("SELECT count(*) FROM audit.audit_log WHERE entity_type = 'crm.leads'");

        // A phone-only Lead: valid, stored without a name (never an invented one), owned by the creating employee as Original and Responsible.
        var phone = NewPhone();
        var phoneOnly = await Http.JsonAsync(await w.SalesClient.PostAsync("/api/sales/leads", new { phone }), HttpStatusCode.Created);
        Assert.Equal(JsonValueKind.Null, phoneOnly.GetProperty("name").ValueKind);
        Assert.Equal(phone, phoneOnly.GetProperty("phone").GetString());
        Assert.Equal("New", phoneOnly.GetProperty("status").GetString());
        Assert.Equal(w.Sales.StaffId, phoneOnly.GetProperty("originalSalesEmployee").GetProperty("id").GetGuid());
        Assert.Equal(w.Sales.StaffId, phoneOnly.GetProperty("responsibleSalesEmployee").GetProperty("id").GetGuid());

        // A named Lead with the optional extras (follow-up date different from the registration date).
        var named = await Http.JsonAsync(await w.SalesClient.PostAsync("/api/sales/leads", new
        {
            phone = NewPhone(), name = "سارة حسن", notes = "تسأل عن التقويم", nextFollowUpDate = D(today.AddDays(3)),
        }), HttpStatusCode.Created);
        Assert.Equal("سارة حسن", named.GetProperty("name").GetString());
        Assert.Equal(D(today.AddDays(3)), named.GetProperty("nextFollowUpDate").GetString());

        // Immediately in «عملائي المحتملون» under today's registration day, counted in the calendar, workable (contact tracking).
        var todays = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/leads/my?pageSize=100&from={D(today)}&to={D(today)}"));
        Assert.Contains(phoneOnly.Id(), Ids(todays));
        Assert.Contains(named.Id(), Ids(todays));
        var calendar = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/leads/my/calendar?month={today:yyyy-MM}"));
        Assert.Equal(todays.GetProperty("totalCount").GetInt32(), calendar.GetProperty("days").EnumerateArray()
            .Single(d => d.GetProperty("date").GetString() == D(today)).GetProperty("count").GetInt32());
        await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/leads/{phoneOnly.Id()}/contacts", new { outcome = "NoAnswer" }), HttpStatusCode.Created);

        // Only a Lead: no patient, no appointment, no commission, no notification to the creator; the creation is audited.
        Assert.Equal(0L, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM patients.patient_contacts WHERE phone = '{phone}'"));
        Assert.Equal(JsonValueKind.Null, phoneOnly.GetProperty("convertedPatientId").ValueKind);
        Assert.Equal(0L, await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM notifications.notifications WHERE related_entity_id IN ('{phoneOnly.Id()}', '{named.Id()}')"));
        Assert.True(await fixture.Database.ScalarAsync<long>("SELECT count(*) FROM audit.audit_log WHERE entity_type = 'crm.leads'") >= auditBefore + 2);

        // The duplicate check stays informational (yes / no, never whose); the same phone is still accepted.
        var check = await Http.JsonAsync(await w.SalesClient.PostAsync("/api/sales/leads/phone-check", new { phone }));
        Assert.True(check.GetProperty("leadExists").GetBoolean());
        Assert.False(check.GetProperty("patientExists").GetBoolean());
        Assert.Equal(new[] { "leadExists", "patientExists" }, check.EnumerateObject().Select(p => p.Name).Order());
        Assert.False((await Http.JsonAsync(await w.SalesClient.PostAsync("/api/sales/leads/phone-check", new { phone = NewPhone() }))).GetProperty("leadExists").GetBoolean());
        await Http.JsonAsync(await w.SalesClient.PostAsync("/api/sales/leads", new { phone }), HttpStatusCode.Created);

        // Validation: the phone is required for Sales; Sales never names an owner (the Manager does).
        Assert.Contains("required", (await Http.ProblemAsync(await w.SalesClient.PostAsync("/api/sales/leads", new { name = "بدون هاتف" }),
            HttpStatusCode.BadRequest)).FieldCodes("phone"));
        var other = await fixture.CreateSalesAsync(w.Manager);
        Assert.Contains("not_allowed", (await Http.ProblemAsync(await w.SalesClient.PostAsync("/api/sales/leads",
            new { phone = NewPhone(), salesEmployeeId = other.StaffId }), HttpStatusCode.BadRequest)).FieldCodes("salesEmployeeId"));

        // Ownership: another employee never sees it; the Manager can reassign it as before.
        using var otherClient = await fixture.LoginAsync(other.UserName);
        await Http.ProblemAsync(await otherClient.GetAsync($"/api/sales/leads/{named.Id()}"), HttpStatusCode.NotFound);
        Assert.DoesNotContain(named.Id(), Ids(await Http.JsonAsync(await otherClient.GetAsync("/api/sales/leads/my?pageSize=100"))));
        var reassigned = await Http.JsonAsync(await w.Manager.PostAsync($"/api/manager/leads/{named.Id()}/reassign", new { salesEmployeeId = other.StaffId },
            (await Http.JsonAsync(await w.Manager.GetAsync($"/api/sales/leads/{named.Id()}"))).Version()));
        Assert.Equal(other.StaffId, reassigned.GetProperty("responsibleSalesEmployee").GetProperty("id").GetGuid());
        Assert.Equal(w.Sales.StaffId, reassigned.GetProperty("originalSalesEmployee").GetProperty("id").GetGuid()); // attribution stays

        // The Moderator intake and the Manager's creation are unchanged.
        var moderator = await fixture.CreateModeratorAsync(w.Manager);
        using var moderatorClient = await fixture.LoginAsync(moderator.UserName);
        await Http.JsonAsync(await moderatorClient.PostAsync("/api/moderator/leads", new { name = (string?)null, phone = NewPhone(), salesEmployeeId = w.Sales.StaffId }),
            HttpStatusCode.Created);
        var byManager = await Http.JsonAsync(await w.Manager.PostAsync("/api/sales/leads", new { phone = NewPhone(), salesEmployeeId = w.Sales.StaffId }),
            HttpStatusCode.Created);
        Assert.Equal(w.Sales.StaffId, byManager.GetProperty("responsibleSalesEmployee").GetProperty("id").GetGuid());
        Assert.Contains("required", (await Http.ProblemAsync(await w.Manager.PostAsync("/api/sales/leads", new { phone = NewPhone() }), HttpStatusCode.BadRequest))
            .FieldCodes("salesEmployeeId"));

        // Unauthorized roles stay blocked on the server.
        await Http.ProblemAsync(await w.DoctorClient.PostAsync("/api/sales/leads", new { phone = NewPhone() }), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.DoctorClient.PostAsync("/api/sales/leads/phone-check", new { phone }), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await moderatorClient.PostAsync("/api/sales/leads", new { phone = NewPhone() }), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await moderatorClient.PostAsync("/api/sales/leads/phone-check", new { phone }), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.SalesClient.PostAsync("/api/moderator/leads", new { phone = NewPhone(), salesEmployeeId = w.Sales.StaffId }),
            HttpStatusCode.Forbidden);
    }

    [Fact] // tests 27–34: day / month by the ORIGINAL registration time (Cairo), search with the date, counts and pages agree
    public async Task Leads_are_filtered_by_their_clinic_registration_day_and_month_together_with_the_search()
    {
        using var w = await Task3.WorldAsync(fixture);
        var other = await fixture.CreateSalesAsync(w.Manager);
        using var otherClient = await fixture.LoginAsync(other.UserName);
        var month = new DateOnly(ClinicToday().Year, ClinicToday().Month, 1).AddMonths(-1); // a whole month in the past
        var day8 = month.AddDays(7);
        var day9 = month.AddDays(8);
        var earlier = month.AddMonths(-1).AddDays(14);
        var tag = Guid.NewGuid().ToString("N")[..5];
        var ids = new Dictionary<string, Guid>();

        async Task<Guid> At(DateOnly day, int hour, int minute, ApiClient client, string? name)
        {
            var local = day.ToDateTime(new TimeOnly(hour, minute), DateTimeKind.Unspecified);
            var instant = new DateTimeOffset(local, Cairo.GetUtcOffset(local));
            fixture.Factory.Clock.Advance(instant - fixture.Factory.Clock.UtcNow);
            return (await Http.JsonAsync(await client.PostAsync("/api/sales/leads", new { phone = NewPhone(), name }), HttpStatusCode.Created)).Id();
        }

        try
        {
            ids["late8"] = await At(day8, 23, 30, w.SalesClient, $"أحمد الأول {tag}");   // 21:30 UTC — still the 8th in Cairo
            ids["noon8"] = await At(day8, 12, 0, w.SalesClient, null);                    // phone only
            ids["early9"] = await At(day9, 0, 15, w.SalesClient, $"أحمد الثاني {tag}");   // 22:15 UTC on the 8th — the 9th in Cairo
            ids["earlier"] = await At(earlier, 12, 0, w.SalesClient, $"أحمد السابق {tag}"); // the month before
            ids["other8"] = await At(day8, 13, 0, otherClient, $"أحمد موظف آخر {tag}");   // another employee, same day
            fixture.Factory.Clock.Advance(day9.ToDateTime(new TimeOnly(15, 0)) - fixture.Factory.Clock.UtcNow.UtcDateTime);
            await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/leads/{ids["late8"]}/contacts",
                new { outcome = "Interested", notes = "تواصل في يوم لاحق", nextFollowUpDate = D(day9.AddDays(5)) }), HttpStatusCode.Created);
        }
        finally
        {
            fixture.Factory.Clock.Reset();
        }

        async Task<JsonElement> Mine(string query) => await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/leads/my?pageSize=100&{query}"));

        // A day shows only the Leads registered that clinic day (a later contact never moves a Lead); another day shows its own.
        Assert.Equal(new[] { ids["late8"], ids["noon8"] }.Order(), Ids(await Mine($"from={D(day8)}&to={D(day8)}")).Order());
        Assert.Equal([ids["early9"]], Ids(await Mine($"from={D(day9)}&to={D(day9)}")));
        Assert.Empty(Ids(await Mine($"from={D(day8.AddDays(2))}&to={D(day8.AddDays(2))}")));

        // «كل الشهر»: the whole month and nothing outside it.
        var whole = await Mine($"from={D(month)}&to={D(month.AddMonths(1).AddDays(-1))}");
        Assert.Equal(new[] { ids["late8"], ids["noon8"], ids["early9"] }.Order(), Ids(whole).Order());
        Assert.Equal(3, whole.GetProperty("totalCount").GetInt32());

        // The day counts (clinic time zone) agree with the lists, for this employee only.
        var calendar = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/leads/my/calendar?month={month:yyyy-MM}"));
        var counts = calendar.GetProperty("days").EnumerateArray().ToDictionary(d => d.GetProperty("date").GetString()!, d => d.GetProperty("count").GetInt32());
        Assert.Equal(2, counts[D(day8)]);
        Assert.Equal(1, counts[D(day9)]);
        Assert.Equal(3, calendar.GetProperty("total").GetInt32());

        // Search together with the date: «أحمد» on the 9th is only the 9th's; on the 8th only the 8th's; the month has both; no date = all months.
        var q = Uri.EscapeDataString("أحمد");
        Assert.Equal([ids["early9"]], Ids(await Mine($"q={q}&from={D(day9)}&to={D(day9)}")));
        Assert.Equal([ids["late8"]], Ids(await Mine($"q={q}&from={D(day8)}&to={D(day8)}")));
        Assert.Equal(new[] { ids["late8"], ids["early9"] }.Order(), Ids(await Mine($"q={q}&from={D(month)}&to={D(month.AddMonths(1).AddDays(-1))}")).Order());
        Assert.Empty(Ids(await Mine($"q={Uri.EscapeDataString("السابق " + tag)}&from={D(day9)}&to={D(day9)}")));
        Assert.Equal([ids["earlier"]], Ids(await Mine($"q={Uri.EscapeDataString("السابق " + tag)}")));

        // Pages: the total stays the month's, each page holds different Leads, nothing is lost.
        var page1 = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/leads/my?pageSize=2&page=1&from={D(month)}&to={D(month.AddMonths(1).AddDays(-1))}"));
        var page2 = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/leads/my?pageSize=2&page=2&from={D(month)}&to={D(month.AddMonths(1).AddDays(-1))}"));
        Assert.Equal((3, 3), (page1.GetProperty("totalCount").GetInt32(), page2.GetProperty("totalCount").GetInt32()));
        Assert.Equal(Ids(whole).Order(), Ids(page1).Concat(Ids(page2)).Order());

        // The other employee's Lead is never in this employee's day; the Manager sees both employees' Leads of the day.
        Assert.Equal([ids["other8"]], Ids(await Http.JsonAsync(await otherClient.GetAsync($"/api/sales/leads/my?from={D(day8)}&to={D(day8)}"))));
        var managerDay = Ids(await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/leads?pageSize=100&from={D(day8)}&to={D(day8)}")));
        Assert.Contains(ids["other8"], managerDay);
        Assert.Contains(ids["late8"], managerDay);
        Assert.DoesNotContain(ids["early9"], managerDay);

        // The follow-up list still ignores the registration dates (a due follow-up is never hidden by the organisation).
        Assert.Contains(ids["late8"], Ids(await Mine("followUp=upcoming")).Concat(Ids(await Mine("followUp=due"))));
    }
}
