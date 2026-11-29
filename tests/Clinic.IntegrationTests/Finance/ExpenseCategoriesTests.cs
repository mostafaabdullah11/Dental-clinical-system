using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Clinical;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.Finance;

/// <summary>
/// Owner decision 2026-11-01 — expenses cover the clinic's real operating costs: 25 broad categories, all recordable by Sales / Reception
/// (same permission keys), «أخرى» for the unforeseen, the item itself in the description; the earlier categories are retired, never
/// renamed or deleted, so old expenses still read — and can still be corrected — under their original category.
/// </summary>
public sealed class ExpenseCategoriesTests(ApiFixture fixture)
{
    private const string OldMaterials = "0192f000-0000-7000-8000-000000000008";
    private const string OldPetty = "0192f000-0000-7000-8000-00000000000b";

    private DateOnly ClinicToday() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(fixture.Factory.Clock.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo")).DateTime);

    [Fact]
    public async Task Every_operating_category_is_recordable_validated_and_visible_to_the_manager()
    {
        using var w = await Task3.WorldAsync(fixture);
        var allowed = (await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/expenses/allowed-categories"))).EnumerateArray()
            .ToDictionary(c => c.GetProperty("name").GetString()!, c => c.GetProperty("id").GetString()!);
        Assert.Equal(ExpensesReportsTests.OperatingCategories, allowed.Keys);

        // Separate classes where the owner separated them; «غاز» — never «غازات وأكسجين», and no «أكسجين» anywhere in the list.
        Assert.NotEqual(allowed["أدوية"], allowed["مسكنات"]);
        Assert.Contains("مواد حشو", allowed.Keys);
        Assert.Contains("غاز", allowed.Keys);
        var everyName = (await Http.JsonAsync(await w.Manager.GetAsync("/api/manager/expense-categories"))).EnumerateArray()
            .Select(c => c.GetProperty("name").GetString()!).ToList();
        Assert.DoesNotContain(everyName, n => n.Contains("أكسجين", StringComparison.Ordinal));
        foreach (var merged in new[] { "أدوية ومسكنات", "مواد حشو وعلاج عصب", "غازات وأكسجين" })
        {
            Assert.DoesNotContain(merged, everyName);
        }

        // Sales / Reception records an expense in every category (the item itself in the description, «أخرى» included).
        var ids = new List<Guid>();
        foreach (var (name, id) in allowed)
        {
            var created = await Http.JsonAsync(await w.SalesClient.PostAsync("/api/sales/expenses",
                new { categoryId = id, amount = "125.50", specification = $"بند تجريبي — {name}", notes = (string?)null }), HttpStatusCode.Created);
            Assert.Equal(name, created.GetProperty("category").GetString());
            ids.Add(created.Id());
        }

        // Required: category, description, amount > 0.
        foreach (var invalid in new object[]
        {
            new { categoryId = allowed["غاز"], amount = "300.00", specification = "   " },
            new { categoryId = allowed["غاز"], amount = "0", specification = "تعبئة غاز" },
            new { categoryId = allowed["غاز"], amount = "-50.00", specification = "تعبئة غاز" },
            new { categoryId = (string?)null, amount = "300.00", specification = "تعبئة غاز" },
        })
        {
            await Http.ProblemAsync(await w.SalesClient.PostAsync("/api/sales/expenses", invalid), HttpStatusCode.BadRequest);
        }

        // Permissions unchanged: the Doctor neither reads the categories nor records; Sales has no Manager list.
        await Http.ProblemAsync(await w.DoctorClient.GetAsync("/api/sales/expenses/allowed-categories"), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.DoctorClient.PostAsync("/api/sales/expenses",
            new { categoryId = allowed["غاز"], amount = "300.00", specification = "تعبئة غاز" }), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.SalesClient.GetAsync("/api/manager/expenses"), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.SalesClient.GetAsync("/api/manager/expense-categories"), HttpStatusCode.Forbidden);

        // The Manager sees every one under its canonical name, can filter by category, and the expenses report carries them.
        var today = ClinicToday().ToString("yyyy-MM-dd");
        var list = (await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/expenses?from={today}&to={today}"))).EnumerateArray()
            .Where(e => ids.Contains(e.Id())).ToList();
        Assert.Equal(ExpensesReportsTests.OperatingCategories.Order(StringComparer.Ordinal), list.Select(e => e.GetProperty("category").GetString()!).Order(StringComparer.Ordinal));
        var gas = (await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/expenses?from={today}&to={today}&categoryId={allowed["غاز"]}"))).EnumerateArray().ToList();
        Assert.NotEmpty(gas);
        Assert.All(gas, e => Assert.Equal("غاز", e.GetProperty("category").GetString()));
        var report = (await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/reports/expenses?from={today}&to={today}"))).GetRawText();
        foreach (var name in new[] { "غاز", "مسكنات", "أدوية", "مواد حشو", "أخرى" })
        {
            Assert.Contains(name, report, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Historical_expenses_keep_their_retired_category_and_stay_correctable()
    {
        using var w = await Task3.WorldAsync(fixture);
        var today = ClinicToday();

        // An expense recorded before the decision, under the retired «خامات / مستلزمات طبية» (inserted as setup; the Sales guard rightly
        // refuses any new Sales row in a retired category, so the historical row is written with the Manager role).
        var id = Guid.NewGuid();
        await fixture.Database.ExecuteAsync($"""
            INSERT INTO expenses.clinic_expenses (id, expense_date, category_id, description, amount, created_by_user_id, created_by_role, created_at)
            VALUES ('{id}', '{today:yyyy-MM-dd}', '{OldMaterials}', 'قفازات وكمامات (قديم)', 300, '{w.Sales.UserId}', 'MANAGER', now())
            """);
        var row = (await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/expenses?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}"))).EnumerateArray()
            .Single(e => e.Id() == id);
        Assert.Equal("خامات / مستلزمات طبية", row.GetProperty("category").GetString()); // read under its original name
        var retired = (await Http.JsonAsync(await w.Manager.GetAsync("/api/manager/expense-categories"))).EnumerateArray()
            .Single(c => c.GetProperty("id").GetString() == OldMaterials);
        Assert.False(retired.GetProperty("isActive").GetBoolean());
        Assert.False(retired.GetProperty("salesCanRecord").GetBoolean());
        Assert.Contains((await Http.JsonAsync(await w.Manager.GetAsync(
            $"/api/manager/expenses?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}&categoryId={OldMaterials}"))).EnumerateArray(), e => e.Id() == id);

        // The Manager corrects its amount without moving it; moving it into another retired category is refused.
        var corrected = await Http.JsonAsync(await w.Manager.PutAsync($"/api/manager/expenses/{id}", new
        {
            expenseDate = today.ToString("yyyy-MM-dd"), categoryId = OldMaterials, description = "قفازات وكمامات (قديم)", amount = "320.00",
            paymentMethodCode = "Cash", paidToVendor = (string?)null, notes = (string?)null,
        }, row.Version()));
        Assert.Equal(320m, corrected.Money("amount"));
        Assert.Equal("خامات / مستلزمات طبية", corrected.GetProperty("category").GetString());
        await Http.ProblemAsync(await w.Manager.PutAsync($"/api/manager/expenses/{id}", new
        {
            expenseDate = today.ToString("yyyy-MM-dd"), categoryId = OldPetty, description = "قفازات وكمامات (قديم)", amount = "320.00",
            paymentMethodCode = "Cash", paidToVendor = (string?)null, notes = (string?)null,
        }, corrected.Version()), HttpStatusCode.UnprocessableEntity);
        Assert.Equal("23514", await fixture.Database.TryExecuteAsync($"""
            INSERT INTO expenses.clinic_expenses (id, expense_date, category_id, description, amount, created_by_user_id, created_by_role, created_at)
            VALUES (gen_random_uuid(), current_date, '{OldPetty}', 'x', 1, '{w.Sales.UserId}', 'SALES_RECEPTION', now())
            """, "clinic_app"));
    }
}
