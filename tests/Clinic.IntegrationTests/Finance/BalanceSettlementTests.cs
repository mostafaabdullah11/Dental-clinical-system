using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Clinical;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.Finance;

/// <summary>
/// Owner decision O47 (2026-12-04): the Manager settles balances already settled outside the system — preview (imported old-sheet balances
/// apart from debts created in the system), then an explicit confirmation of the listed charges and total. Each gets one negative
/// Settlement adjustment: never a payment, so no collection, revenue, Doctor share or commission; the Daily Sheet's Cost keeps the patient
/// price; outstanding, the dashboard and the reports follow; later unpaid work is outstanding as usual.
/// </summary>
public sealed class BalanceSettlementTests(ApiFixture fixture)
{
    private const string Sha = "982eea66722014ad6e5b5fa56be9647dd29a82ac7102469d816d51b8347aa7a6";

    private static string M(decimal v) => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    private string Day() =>
        TimeZoneInfo.ConvertTime(fixture.Factory.Clock.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo")).ToString("yyyy-MM-dd");

    private static async Task<Guid> ImportedBalanceAsync(ApiClient manager, decimal amount)
    {
        var body = new
        {
            fullName = "مريض رصيد سابق " + Guid.NewGuid().ToString("N")[..6], dateOfBirth = (string?)null, ageYearsRecorded = (int?)null,
            phone = "012" + Random.Shared.Next(10_000_000, 99_999_999), whatsapp = (string?)null, email = (string?)null, address = (string?)null, crmNotes = (string?)null,
        };
        var patient = (await Http.JsonAsync(await manager.PostKeyedAsync("/api/manager/patients/legacy-import", body), HttpStatusCode.Created)).GetProperty("patient").Id();
        await Http.JsonAsync(await manager.PostKeyedAsync("/api/manager/finance/legacy-history", new
        {
            sourceSha256 = Sha, entries = Array.Empty<object>(),
            openingBalances = new[] { new { patientId = patient, amount = M(amount), asOf = "2026-11-01", basis = "WrittenRemaining", sourceRefs = "test" } },
        }));
        return patient;
    }

    private static async Task<JsonElement> PreviewAsync(ApiClient manager) => await Http.JsonAsync(await manager.GetAsync("/api/manager/finance/settlement-preview"));

    private static JsonElement Item(JsonElement preview, Guid chargeId) =>
        preview.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("chargeId").GetGuid() == chargeId);

    private async Task<(decimal Billed, decimal Collected)> TodayAsync(ApiClient manager)
    {
        var d = await Http.JsonAsync(await manager.GetAsync("/api/manager/dashboard"));
        return (d.Money("billedToday"), d.Money("collectedToday"));
    }

    [Fact]
    public async Task The_manager_settles_previewed_balances_to_zero_without_any_payment_share_commission_or_revenue()
    {
        using var w = await Task3.WorldAsync(fixture);
        await Task4.SetLabPercentageAsync(w.Manager, "20.00");
        var imported = await ImportedBalanceAsync(w.Manager, 750m);
        var importedCharge = (await Task4.BalanceAsync(w.SalesClient, imported)).GetProperty("charges").EnumerateArray().Single().Id();

        // A debt created in the system: treatment 1,500 + examination fee 200 of a Lead patient, 500 paid on the treatment.
        var lead = await Task4.LeadPatientAsync(w.SalesClient);
        var line = await Task4.FinalizedLineAsync(fixture, w.DoctorClient, w.SalesClient, lead, w.Doctor.StaffId, price: "1500.00", consultationFee: "200.00");
        await Task4.PayAsync(w.SalesClient, lead, "500.00", (line.ChargeId, "500.00"));
        var sheetBefore = await SheetRowAsync(w, line.VisitId);

        var preview = await PreviewAsync(w.Manager);
        Assert.Equal("Imported", Item(preview, importedCharge).GetProperty("group").GetString());
        Assert.Equal(750m, Item(preview, importedCharge).Money("outstanding"));
        Assert.Equal("New", Item(preview, line.ChargeId).GetProperty("group").GetString());
        Assert.Equal(1000m, Item(preview, line.ChargeId).Money("outstanding"));
        Assert.Equal(200m, Item(preview, line.ConsultationChargeId!.Value).Money("outstanding"));
        Assert.Equal(preview.GetProperty("items").EnumerateArray().Sum(i => i.Money("outstanding")),
            preview.GetProperty("groups").EnumerateArray().Sum(g => g.Money("total")));

        var before = await TodayAsync(w.Manager);
        var payments = await fixture.Database.ScalarAsync<long>("SELECT count(*) FROM finance.payments");
        var allocations = await fixture.Database.ScalarAsync<long>("SELECT count(*) FROM finance.payment_allocations");
        var events = await fixture.Database.ScalarAsync<long>("SELECT count(*) FROM finance.distribution_events");
        var mine = new[] { importedCharge, line.ChargeId, line.ConsultationChargeId!.Value };

        // A total that is not what is outstanding now: nothing happens.
        Assert.Equal("settlement.preview_changed", (await Http.ProblemAsync(await w.Manager.PostAsync("/api/manager/finance/settlements",
            new { chargeIds = mine, expectedTotal = "1949.00", reason = "تسوية" }), HttpStatusCode.Conflict)).Code());
        Assert.Equal(0, await fixture.Database.ScalarAsync<long>("SELECT count(*) FROM finance.charge_adjustments WHERE adjustment_kind = 'Settlement' AND charge_id IN ("
            + string.Join(',', mine.Select(id => $"'{id}'")) + ")"));

        var settled = await Http.JsonAsync(await w.Manager.PostAsync("/api/manager/finance/settlements",
            new { chargeIds = mine, expectedTotal = "1950.00", reason = "أرصدة مسددة قبل بدء النظام" }));
        Assert.Equal(3, settled.GetProperty("chargesSettled").GetInt32());
        Assert.Equal(1950m, settled.Money("totalSettled"));

        // Zero outstanding; the original price and what was collected stay as they were.
        Assert.Equal(0m, (await Task4.BalanceAsync(w.SalesClient, imported)).Money("outstanding"));
        var leadBalance = await Task4.BalanceAsync(w.SalesClient, lead);
        Assert.Equal(0m, leadBalance.Money("outstanding"));
        Assert.Equal(500m, leadBalance.Money("collected"));
        var treatment = leadBalance.GetProperty("charges").EnumerateArray().Single(c => c.Id() == line.ChargeId);
        Assert.Equal(1500m, treatment.Money("originalPrice"));

        // Not a payment: no payment / allocation / distribution event / Doctor row / commission item, and not today's revenue.
        Assert.Equal(payments, await fixture.Database.ScalarAsync<long>("SELECT count(*) FROM finance.payments"));
        Assert.Equal(allocations, await fixture.Database.ScalarAsync<long>("SELECT count(*) FROM finance.payment_allocations"));
        Assert.Equal(events, await fixture.Database.ScalarAsync<long>("SELECT count(*) FROM finance.distribution_events"));
        Assert.Equal(before, await TodayAsync(w.Manager)); // no allocation exists, so no commission item can ever come from it

        // The Daily Sheet keeps the patient price; its «الباقي» follows the settlement.
        var sheetAfter = await SheetRowAsync(w, line.VisitId);
        Assert.Equal(sheetBefore.Money("cost"), sheetAfter.Money("cost"));
        Assert.Equal(sheetBefore.Money("consultation"), sheetAfter.Money("consultation"));
        Assert.Equal(0m, sheetAfter.Money("remaining"));

        // The finance report shows the settlement on its own line, never as billed or collected.
        var report = await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/reports/financial?from={Day()}&to={Day()}"));
        var lines = report.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Array).SelectMany(p => p.Value.EnumerateArray())
            .Where(l => l.ValueKind == JsonValueKind.Object && l.TryGetProperty("key", out _))
            .ToDictionary(l => l.GetProperty("key").GetString()!, l => l.Money("amount"));
        Assert.True(lines["settledBalances"] >= 1950m);

        // Audited (per charge and the batch), the settled charges are no longer in the preview, and a repeat is refused.
        Assert.Equal(3, await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM audit.audit_log WHERE action = 'finance.charge.settled' AND entity_id IN ({string.Join(',', mine.Select(id => $"'{id}'"))})"));
        Assert.DoesNotContain((await PreviewAsync(w.Manager)).GetProperty("items").EnumerateArray(), i => mine.Contains(i.GetProperty("chargeId").GetGuid()));
        await Http.ProblemAsync(await w.Manager.PostAsync("/api/manager/finance/settlements",
            new { chargeIds = mine, expectedTotal = "1950.00", reason = "تسوية" }), HttpStatusCode.Conflict);

        // New unpaid work after the settlement is outstanding as usual.
        var later = await Task4.FinalizedLineAsync(fixture, w.DoctorClient, w.SalesClient, lead, w.Doctor.StaffId, price: "300.00");
        Assert.Equal(300m, (await Task4.BalanceAsync(w.SalesClient, lead)).Money("outstanding"));
        Assert.NotEqual(line.ChargeId, later.ChargeId);

        // Integrity checks stay clean.
        var checks = await fixture.Database.ColumnAsync("SELECT check_name || '=' || violations FROM (" + File.ReadAllText(Path.Combine(
            Platform.MigrationSafetyTests.RepositoryRoot(), "src", "Clinic.Persistence", "Operations", "integrity-checks.sql")).TrimEnd().TrimEnd(';') + ") c");
        Assert.All(checks, c => Assert.EndsWith("=0", c));
    }

    [Fact]
    public async Task Only_the_manager_settles_and_the_database_keeps_a_settlement_negative()
    {
        using var w = await Task3.WorldAsync(fixture);
        var imported = await ImportedBalanceAsync(w.Manager, 100m);
        var charge = (await Task4.BalanceAsync(w.SalesClient, imported)).GetProperty("charges").EnumerateArray().Single().Id();
        using var doctor = await fixture.LoginAsync(w.Doctor.UserName);
        foreach (var client in new[] { w.SalesClient, doctor })
        {
            await Http.ProblemAsync(await client.GetAsync("/api/manager/finance/settlement-preview"), HttpStatusCode.Forbidden);
            await Http.ProblemAsync(await client.PostAsync("/api/manager/finance/settlements",
                new { chargeIds = new[] { charge }, expectedTotal = "100.00", reason = "x" }), HttpStatusCode.Forbidden);
        }

        await Http.ProblemAsync(await w.Manager.PostAsync("/api/manager/finance/settlements",
            new { chargeIds = Array.Empty<Guid>(), expectedTotal = "100.00", reason = "x" }), HttpStatusCode.BadRequest);
        await Http.ProblemAsync(await w.Manager.PostAsync("/api/manager/finance/settlements",
            new { chargeIds = new[] { charge }, expectedTotal = "100.00", reason = "" }), HttpStatusCode.BadRequest);
        // The generic Manager adjustment can never send a Settlement; the database refuses a positive one.
        await Http.ProblemAsync(await w.Manager.PostAsync($"/api/manager/charges/{charge}/adjustments",
            new { kind = "Settlement", amountDelta = "-100.00", reason = "x" }), HttpStatusCode.BadRequest);
        Assert.Equal("23514", await fixture.Database.TryExecuteAsync($"""
            INSERT INTO finance.charge_adjustments (id, charge_id, amount_delta, adjustment_kind, reason, created_by_user_id, created_at)
            VALUES (gen_random_uuid(), '{charge}', 50, 'Settlement', 'x', (SELECT id FROM identity.users LIMIT 1), now())
            """));
        Assert.Equal(100m, (await Task4.BalanceAsync(w.SalesClient, imported)).Money("outstanding"));
    }

    private async Task<JsonElement> SheetRowAsync(Task3World w, Guid visitId)
    {
        var sheet = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/daily-sheet?date={Day()}"));
        return sheet.GetProperty("rows").EnumerateArray()
            .Single(r => r.GetProperty("visitId").ValueKind == JsonValueKind.String && r.GetProperty("visitId").GetGuid() == visitId);
    }
}
