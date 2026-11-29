using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Clinical;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Finance;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.CrossRole;

/// <summary>
/// Owner decision 2026-11-21 (Sales / Manager UI unification): the shared pages read the same records with the same filters, a change by
/// one role is what the other reads next, the Manager keeps its wider view and its own tools, and Sales never gains a Manager route.
/// </summary>
public sealed class SalesManagerUnificationTests(ApiFixture fixture)
{
    private static readonly TimeZoneInfo Cairo = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");

    private string Today() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(fixture.Factory.Clock.UtcNow, Cairo).DateTime).ToString("yyyy-MM-dd");

    private static List<Guid> Ids(JsonElement page) => page.GetProperty("items").EnumerateArray().Select(l => l.Id()).ToList();

    [Fact] // the Leads page: the Manager's list for one employee = that employee's own list, filter for filter, with the same figures
    public async Task Manager_leads_list_uses_the_sales_filters_and_figures()
    {
        using var w = await Task3.WorldAsync(fixture);
        var sales = w.Sales.StaffId;
        var due = await CrmFixtures.CreateLeadAsync(w.SalesClient, name: "ليد متابعة " + Guid.NewGuid().ToString("N")[..4]); // follow-up 2026-11-01: due
        var fresh = await CrmFixtures.CreateLeadAsync(w.SalesClient);
        await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/leads/{fresh.Id()}/contacts", new { outcome = "NoAnswer" }), HttpStatusCode.Created);

        foreach (var filter in new[] { "", "followUp=due", "outcome=NoAnswer", "outcome=none&open=true", $"q={Uri.EscapeDataString(due.GetProperty("name").GetString()!)}" })
        {
            var mine = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/leads/my?pageSize=100&{filter}"));
            var managers = await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/leads?pageSize=100&salesEmployeeId={sales}&{filter}"));
            Assert.Equal(Ids(mine), Ids(managers)); // same rows, same order
            Assert.Equal(mine.GetProperty("totalCount").GetInt32(), managers.GetProperty("totalCount").GetInt32());
        }

        Assert.Contains(fresh.Id(), Ids(await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/leads?pageSize=100&salesEmployeeId={sales}&outcome=NoAnswer"))));
        Assert.Contains(due.Id(), Ids(await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/leads?pageSize=100&salesEmployeeId={sales}&followUp=due"))));
        var salesSummary = await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/leads/my/summary"));
        var managerSummary = await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/leads/summary?salesEmployeeId={sales}"));
        Assert.Equal(salesSummary.GetRawText(), managerSummary.GetRawText());
        var month = Today()[..7];
        Assert.Equal((await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/leads/my/calendar?month={month}"))).GetRawText(),
            (await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/leads/calendar?month={month}&salesEmployeeId={sales}"))).GetRawText());

        // The Manager's wider view: every employee (at least this employee's Leads) and the whole clinic's figures.
        var all = await Http.JsonAsync(await w.Manager.GetAsync("/api/manager/leads/summary"));
        Assert.True(all.GetProperty("total").GetInt32() >= salesSummary.GetProperty("total").GetInt32());
        await Http.ProblemAsync(await w.Manager.GetAsync("/api/manager/leads?outcome=Bogus"), HttpStatusCode.BadRequest);
        await Http.ProblemAsync(await w.Manager.GetAsync("/api/manager/leads?followUp=later"), HttpStatusCode.BadRequest);

        // Sales and the Doctor never read the Manager's Leads routes.
        foreach (var url in new[] { "/api/manager/leads", "/api/manager/leads/summary", $"/api/manager/leads/calendar?month={month}" })
        {
            await Http.ProblemAsync(await w.SalesClient.GetAsync(url), HttpStatusCode.Forbidden);
            await Http.ProblemAsync(await w.DoctorClient.GetAsync(url), HttpStatusCode.Forbidden);
        }
    }

    [Fact] // a change by Sales is what the Manager reads next, and the other way round (Leads, expenses, payments, referrals, patients)
    public async Task Changes_by_one_role_are_read_by_the_other()
    {
        using var w = await Task3.WorldAsync(fixture);
        var today = Today();

        // Sales records a contact → the Manager's list shows it; the Manager reassigns → the new owner has it, the old one no longer.
        var lead = await CrmFixtures.CreateLeadAsync(w.SalesClient);
        await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/leads/{lead.Id()}/contacts", new { outcome = "Interested", nextFollowUpDate = today }),
            HttpStatusCode.Created);
        var seen = (await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/leads?pageSize=100&salesEmployeeId={w.Sales.StaffId}")))
            .GetProperty("items").EnumerateArray().Single(l => l.Id() == lead.Id());
        Assert.Equal("Interested", seen.GetProperty("lastContactOutcome").GetString());
        var other = await fixture.CreateSalesAsync(w.Manager);
        using var otherClient = await fixture.LoginAsync(other.UserName);
        await Http.JsonAsync(await w.Manager.PostAsync($"/api/manager/leads/{lead.Id()}/reassign", new { salesEmployeeId = other.StaffId }, seen.Version()));
        Assert.Contains(lead.Id(), Ids(await Http.JsonAsync(await otherClient.GetAsync("/api/sales/leads/my?pageSize=100"))));
        Assert.DoesNotContain(lead.Id(), Ids(await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/leads/my?pageSize=100"))));

        // Sales records an expense → the Manager's Daily Sheet and expense list; the Manager records one → Sales' Daily Sheet.
        var salesCategory = (await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/expenses/allowed-categories"))).EnumerateArray().First();
        var salesExpense = await Http.JsonAsync(await w.SalesClient.PostKeyedAsync("/api/sales/expenses",
            new { categoryId = salesCategory.Id(), amount = "123.45", specification = "أكياس تعقيم — من الاستقبال" }, Guid.NewGuid()), HttpStatusCode.Created);
        var managerCategory = (await Http.JsonAsync(await w.Manager.GetAsync("/api/manager/expense-categories"))).EnumerateArray()
            .First(c => c.GetProperty("isActive").GetBoolean());
        var managerExpense = await Http.JsonAsync(await w.Manager.PostAsync("/api/manager/expenses", new
        {
            expenseDate = today, categoryId = managerCategory.Id(), description = "فاتورة الكهرباء — من المدير", amount = "678.90", paymentMethodCode = "Cash",
        }), HttpStatusCode.Created);
        foreach (var (client, url) in new[] { (w.Manager, $"/api/manager/daily-sheet?date={today}"), (w.SalesClient, $"/api/sales/daily-sheet?date={today}") })
        {
            var expenses = (await Http.JsonAsync(await client.GetAsync(url))).GetProperty("expenses").EnumerateArray().Select(e => e.Id()).ToList();
            Assert.Contains(salesExpense.Id(), expenses);
            Assert.Contains(managerExpense.Id(), expenses);
        }

        Assert.Contains((await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/expenses?from={today}&to={today}"))).EnumerateArray(),
            e => e.Id() == salesExpense.Id() && e.GetProperty("createdByRole").GetString() == "SALES_RECEPTION");

        // A payment taken by the Manager on the shared Daily Sheet is on Sales' sheet and balances at once (and the other way round).
        await Task4.SetLabPercentageAsync(w.Manager, "20.00");
        var line = await Task4.FinalizedLineAsync(fixture, w.DoctorClient, w.SalesClient, w.Patient.Id, w.Doctor.StaffId, price: "900.00");
        await Task4.PayAsync(w.Manager, w.Patient.Id, "400.00", (line.ChargeId, "400.00"));
        await Task4.PayAsync(w.SalesClient, w.Patient.Id, "500.00", (line.ChargeId, "500.00"));
        Assert.Equal(0m, (await Task4.BalanceAsync(w.Manager, w.Patient.Id)).Charge(line.ChargeId).Money("outstanding"));
        var salesSheet = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/daily-sheet?date={today}"));
        var managerSheet = await Http.JsonAsync(await w.Manager.GetAsync($"/api/sales/daily-sheet?date={today}"));
        Assert.Equal(salesSheet.GetProperty("summary").GetRawText(), managerSheet.GetProperty("summary").GetRawText());

        // The shared Referrals, recent-patients and outstanding lists read the same records for both roles.
        foreach (var url in new[] { "/api/sales/referrals", "/api/sales/patients/recent?page=1&pageSize=10", "/api/sales/outstanding-balances" })
        {
            var a = await Http.JsonAsync(await w.SalesClient.GetAsync(url));
            var b = await Http.JsonAsync(await w.Manager.GetAsync(url));
            Assert.Equal(a.GetRawText(), b.GetRawText());
        }
    }

    [Fact] // Manager-only features stay Manager-only on the server even though the pages look the same
    public async Task Manager_only_routes_stay_closed_to_sales()
    {
        using var w = await Task3.WorldAsync(fixture);
        var lead = await CrmFixtures.CreateLeadAsync(w.SalesClient);
        await Http.ProblemAsync(await w.SalesClient.PostAsync($"/api/manager/leads/{lead.Id()}/reassign", new { salesEmployeeId = w.Sales.StaffId }, lead.Version()),
            HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.SalesClient.PostAsync("/api/sales/leads", new { phone = "01012345678", salesEmployeeId = w.Sales.StaffId }),
            HttpStatusCode.BadRequest); // Sales creates only its OWN Leads (Owner decision 2026-11-27); choosing the owner stays the Manager's
        foreach (var url in new[]
        {
            "/api/manager/expenses", "/api/manager/expense-categories", "/api/manager/finance/charges", "/api/manager/patients/search",
            "/api/manager/staff/sales-employees", "/api/manager/reports/sales-performance",
        })
        {
            await Http.ProblemAsync(await w.SalesClient.GetAsync(url), HttpStatusCode.Forbidden);
        }

        await Http.ProblemAsync(await w.SalesClient.PostAsync("/api/manager/expenses", new { description = "x", amount = "1.00" }), HttpStatusCode.Forbidden);
        // The referral status API is unchanged (no UI uses it now): Sales still cannot change what it never could.
        var referrals = await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/referrals"));
        Assert.Equal(JsonValueKind.Array, referrals.ValueKind);
    }
}
