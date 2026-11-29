using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Clinical;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.Finance;

/// <summary>
/// Owner decision 2026-11-15 — «تسجيل دفعة» from the Daily Sheet. The dialog sends what the patient page always sent (one payment with
/// explicit allocations and one Idempotency-Key) and, for Orthodontics, applies the chosen amounts to the chosen installments of the
/// EXISTING case. These tests replay exactly those requests and read the result back where every role reads it: the sheet row of the
/// day (CASH / INSTA / V.C, الباقي), the patient balance, the case's installments and the Manager's own views. No new API exists.
/// </summary>
public sealed class SheetPaymentTests(ApiFixture fixture)
{
    private static readonly TimeZoneInfo Cairo = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");

    private DateOnly ClinicToday() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(fixture.Factory.Clock.UtcNow, Cairo).DateTime);

    private static async Task<JsonElement> RowAsync(ApiClient client, string audience, DateOnly day, Guid patientId) =>
        (await Http.JsonAsync(await client.GetAsync($"/api/{audience}/daily-sheet?date={day:yyyy-MM-dd}"))).GetProperty("rows").EnumerateArray()
        .Single(r => r.GetProperty("patient").GetProperty("id").GetGuid() == patientId);

    private static async Task<JsonElement> PayAsync(ApiClient sales, Guid patientId, string method, params (Guid ChargeId, string Amount)[] lines) =>
        await Http.JsonAsync(await sales.PostKeyedAsync("/api/sales/payments", new
        {
            patientId, amount = Task4.M(lines.Sum(l => decimal.Parse(l.Amount, System.Globalization.CultureInfo.InvariantCulture))), method,
            allocations = lines.Select(l => new { chargeId = l.ChargeId, amount = l.Amount }).ToArray(),
        }), HttpStatusCode.Created);

    [Fact]
    public async Task A_treatment_paid_from_the_sheet_updates_the_row_the_balance_and_the_managers_views()
    {
        using var w = await Task3.WorldAsync(fixture);
        await Task4.SetLabPercentageAsync(w.Manager, "20.00");
        var (visitId, _, _) = await Task3.PricedVisitAsync(fixture, w); // root canal 1,500
        await Task3.FinalizeAsync(w.DoctorClient, visitId);
        var day = ClinicToday();
        var row = await RowAsync(w.SalesClient, "sales", day, w.Patient.Id);
        Assert.Equal((1500m, 1500m, 0m), (row.Money("cost"), row.Money("remaining"), row.Money("cash"))); // «غير مدفوع»
        var chargeId = (await Task4.BalanceAsync(w.SalesClient, w.Patient.Id)).GetProperty("charges").EnumerateArray()
            .Single(c => c.GetProperty("visitId").GetGuid() == visitId).GetProperty("id").GetGuid();

        // Partial cash → the row and the balance follow; nothing goes to Patient Credit.
        var first = await PayAsync(w.SalesClient, w.Patient.Id, "Cash", (chargeId, "600.00"));
        Assert.Equal((900m, 0m), (first.Money("resultingOutstanding"), first.Money("creditAdded")));
        row = await RowAsync(w.SalesClient, "sales", day, w.Patient.Id);
        Assert.Equal((600m, 0m, 0m, 900m), (row.Money("cash"), row.Money("instaPay"), row.Money("card"), row.Money("remaining"))); // «مدفوع جزئياً»

        // The rest with two methods (InstaPay then Visa) → settled; the day's totals carry each payment once.
        await PayAsync(w.SalesClient, w.Patient.Id, "InstaPay", (chargeId, "500.00"));
        await PayAsync(w.SalesClient, w.Patient.Id, "Visa", (chargeId, "400.00"));
        row = await RowAsync(w.SalesClient, "sales", day, w.Patient.Id);
        Assert.Equal((600m, 500m, 400m, 0m), (row.Money("cash"), row.Money("instaPay"), row.Money("card"), row.Money("remaining"))); // «مدفوع بالكامل»
        var sheet = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/daily-sheet?date={day:yyyy-MM-dd}"));
        var rows = sheet.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(rows.Sum(r => r.Money("cash")), sheet.GetProperty("summary").Money("grossCash"));
        Assert.Equal(rows.Sum(r => r.Money("instaPay") + r.Money("card")), sheet.GetProperty("summary").Money("electronic"));
        Assert.Single(rows, r => r.GetProperty("patient").GetProperty("id").GetGuid() == w.Patient.Id); // one row, no payment-only duplicate

        // The Manager reads the same rows: his sheet, the patient balance and the payment history.
        var managerRow = await RowAsync(w.Manager, "manager", day, w.Patient.Id);
        Assert.Equal((600m, 500m, 400m, 0m), (managerRow.Money("cash"), managerRow.Money("instaPay"), managerRow.Money("card"), managerRow.Money("remaining")));
        Assert.Equal(0m, (await Task4.BalanceAsync(w.Manager, w.Patient.Id)).Money("outstanding"));
        Assert.Equal(3, (await Http.JsonAsync(await w.Manager.GetAsync($"/api/sales/patients/{w.Patient.Id}/payments"))).GetArrayLength());

        // Nothing more can be taken on a settled charge.
        await Http.ProblemAsync(await w.SalesClient.PostKeyedAsync("/api/sales/payments", new
        {
            patientId = w.Patient.Id, amount = "1.00", method = "Cash", allocations = new[] { new { chargeId, amount = "1.00" } },
        }), HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task An_orthodontic_installment_paid_from_the_sheet_updates_the_existing_case_and_never_creates_another()
    {
        using var w = await Task3.WorldAsync(fixture);
        await Task4.SetLabPercentageAsync(w.Manager, "20.00");
        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id);
        var created = await Http.JsonAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visit.Id()}/orthodontic-cases",
            new { area = "UpperArch", applianceType = (string?)null, grossTotalPrice = "18000.00", depositAmount = "5000.00", numberOfMonths = 5 }),
            HttpStatusCode.Created);
        await Task3.FinalizeAsync(w.DoctorClient, visit.Id());
        var caseId = created.GetProperty("treatmentCaseId").GetGuid();
        async Task<JsonElement> CaseAsync() => await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/orthodontic-cases/{caseId}"));
        var view = await CaseAsync();
        var chargeId = view.GetProperty("chargeId").GetGuid();
        var installments = view.GetProperty("installments").EnumerateArray().ToList();
        Assert.Equal(5, installments.Count);
        var first = installments[0];
        Assert.Equal(2600m, first.Money("amount"));

        // The dialog: the deposit and part of installment 1 in one payment on the case's charge, then installment 1 chosen explicitly.
        var payment = await PayAsync(w.SalesClient, w.Patient.Id, "Cash", (chargeId, "6000.00"));
        var allocationId = payment.GetProperty("allocations").EnumerateArray().Single().GetProperty("allocationId").GetGuid();
        await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/orthodontic-cases/{caseId}/installment-payments",
            new { applications = new[] { new { allocationId, installmentId = first.Id(), amount = "1000.00" } } }));
        view = await CaseAsync();
        var one = view.GetProperty("installments").EnumerateArray().First();
        Assert.Equal(("PartiallyPaid", 1600m), (one.GetProperty("status").GetString(), one.Money("remaining")));
        Assert.Equal((5000m, 12000m), (view.Money("depositPaid"), view.Money("outstanding")));

        // A repeated application of the same payment to the same installment is refused (a retry never applies twice).
        Assert.Equal("ortho.application_exists", (await Http.ProblemAsync(await w.SalesClient.PostAsync($"/api/sales/orthodontic-cases/{caseId}/installment-payments",
            new { applications = new[] { new { allocationId, installmentId = first.Id(), amount = "100.00" } } }), HttpStatusCode.Conflict)).Code());

        // The next visit's payment (InstaPay) completes installment 1 of the same case.
        var second = await PayAsync(w.SalesClient, w.Patient.Id, "InstaPay", (chargeId, "1600.00"));
        await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/orthodontic-cases/{caseId}/installment-payments", new
        {
            applications = new[] { new { allocationId = second.GetProperty("allocations").EnumerateArray().Single().GetProperty("allocationId").GetGuid(), installmentId = first.Id(), amount = "1600.00" } },
        }));
        view = await CaseAsync();
        Assert.Equal(("Paid", 0m), (view.GetProperty("installments").EnumerateArray().First().GetProperty("status").GetString(),
            view.GetProperty("installments").EnumerateArray().First().Money("remaining")));
        Assert.Equal(5, view.GetProperty("installments").GetArrayLength()); // no new plan
        Assert.Equal(10400m, view.Money("outstanding"));
        Assert.Single((await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/orthodontic-cases?patientId={w.Patient.Id}"))).EnumerateArray());
        Assert.Equal(1L, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM finance.patient_charges WHERE patient_id = '{w.Patient.Id}'"));

        // The day's sheet: the Visit row carries both payments once; the Manager's case view shows the same installments.
        var row = await RowAsync(w.SalesClient, "sales", ClinicToday(), w.Patient.Id);
        Assert.Equal(("Visit", 6000m, 1600m, 10400m), (row.GetProperty("kind").GetString(), row.Money("cash"), row.Money("instaPay"), row.Money("remaining")));
        var managerView = await Http.JsonAsync(await w.Manager.GetAsync($"/api/sales/orthodontic-cases/{caseId}"));
        Assert.Equal("Paid", managerView.GetProperty("installments").EnumerateArray().First().GetProperty("status").GetString());

        // The Doctor sees the schedule, never the money flows; Doctor and Moderator can neither read the sheet nor pay.
        Assert.Equal(0, (await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/orthodontic-cases/{caseId}"))).GetProperty("allocations").GetArrayLength());
        var (_, moderatorName) = await fixture.CreateModeratorAsync(w.Manager);
        using var moderator = await fixture.LoginAsync(moderatorName);
        foreach (var client in new[] { w.DoctorClient, moderator })
        {
            await Http.ProblemAsync(await client.GetAsync($"/api/sales/daily-sheet?date={ClinicToday():yyyy-MM-dd}"), HttpStatusCode.Forbidden);
            await Http.ProblemAsync(await client.GetAsync($"/api/sales/patients/{w.Patient.Id}/balance"), HttpStatusCode.Forbidden);
            await Http.ProblemAsync(await client.PostKeyedAsync("/api/sales/payments", new
            {
                patientId = w.Patient.Id, amount = "1.00", method = "Cash", allocations = new[] { new { chargeId, amount = "1.00" } },
            }), HttpStatusCode.Forbidden);
            await Http.ProblemAsync(await client.PostAsync($"/api/sales/orthodontic-cases/{caseId}/installment-payments",
                new { applications = Array.Empty<object>() }), HttpStatusCode.Forbidden);
        }
    }
}
