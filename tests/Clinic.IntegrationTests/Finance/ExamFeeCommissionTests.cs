using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Clinical;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.Finance;

/// <summary>
/// Owner decision O46 (2026-12-04): Sales / Reception commission = examination fee (كشف) COLLECTED × the employee's rate / 100 — never
/// treatment, procedure or installment money. A partly paid fee earns on what was paid; a discounted fee earns on what was paid after the
/// discount; a refund of the fee takes its commission back; no fee, no commission; one item per collection (no duplicates). The payroll
/// items, the Sales performance report and the eligibility audit all use the same base.
/// </summary>
public sealed class ExamFeeCommissionTests(ApiFixture fixture)
{
    private string Month() =>
        TimeZoneInfo.ConvertTime(fixture.Factory.Clock.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo")).ToString("yyyy-MM");

    private string Day() =>
        TimeZoneInfo.ConvertTime(fixture.Factory.Clock.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo")).ToString("yyyy-MM-dd");

    /// <summary>An arrived, treated Visit of <paramref name="patient"/>: one treatment, an optional examination fee and fee discount.</summary>
    private async Task<(Guid Treatment, Guid? Exam)> VisitAsync(Task3World w, Guid patient, string price, string? examFee, string? examDiscount = null)
    {
        var appointment = await Task3.BookAsync(w.SalesClient, patient, w.Doctor.StaffId, Task3.Now(fixture));
        await Http.ExpectAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{appointment.Id()}/arrival"), HttpStatusCode.Created);
        var visit = await Task3.StartVisitAsync(w.DoctorClient, patient, appointment.Id());
        var record = (await Task3.AddTreatmentAsync(w.DoctorClient, visit.Id(), "RootCanal", ["16"])).LastTreatment().GetProperty("recordId").GetGuid();
        await Task3.PriceAsync(w.DoctorClient, record, price);
        if (examFee is not null)
        {
            var current = await Task3.GetVisitAsync(w.DoctorClient, visit.Id());
            await Http.JsonAsync(await w.DoctorClient.PutAsync($"/api/doctor/visits/{visit.Id()}", new { clinicalNotes = (string?)null, consultationFee = examFee },
                current.Version()));
            if (examDiscount is not null)
            {
                var line = (await Task3.GetVisitAsync(w.DoctorClient, visit.Id())).GetProperty("consultationLine");
                await Http.JsonAsync(await w.DoctorClient.PutAsync($"/api/doctor/pricing-lines/{line.GetProperty("lineId").GetString()}/discount",
                    new { discount = examDiscount, expectedEntrySeq = line.GetProperty("entrySeq").GetInt32() }));
            }
        }

        await Task3.FinalizeAsync(w.DoctorClient, visit.Id());
        var charges = (await Task4.BalanceAsync(w.SalesClient, patient)).GetProperty("charges").EnumerateArray()
            .Where(c => c.GetProperty("visitId").ValueKind == JsonValueKind.String && c.GetProperty("visitId").GetGuid() == visit.Id()).ToList();
        var exam = charges.SingleOrDefault(c => c.GetProperty("kind").GetString() == "Consultation");
        return (charges.Single(c => c.GetProperty("kind").GetString() == "Treatment").Id(), exam.ValueKind == JsonValueKind.Undefined ? null : exam.Id());
    }

    private static List<string> Items(JsonElement payroll) =>
        payroll.GetProperty("commissionItems").EnumerateArray()
            .Select(i => $"{Task4.M(i.Money("baseAmount"))}@{Task4.M(i.Money("percentage"))}={Task4.M(i.Money("commission"))}")
            .Order(StringComparer.Ordinal).ToList();

    [Fact] // The Owner's example: examination fee 300, treatment 5,000, rate 1% → 3 EGP only.
    public async Task Commission_is_one_percent_of_the_examination_fee_and_nothing_on_the_treatment()
    {
        using var w = await Task3.WorldAsync(fixture);
        await Task4.SetLabPercentageAsync(w.Manager, "20.00");
        await Http.JsonAsync(await w.Manager.PutAsync($"/api/manager/sales-employees/{w.Sales.StaffId}/commission",
            new { commissionPercentage = "1.00", reason = "نسبة على الكشف" }));
        var patient = await Task4.LeadPatientAsync(w.SalesClient);
        var (treatment, exam) = await VisitAsync(w, patient, price: "5000.00", examFee: "300.00");
        await Task4.PayAsync(w.SalesClient, patient, "5300.00", (treatment, "5000.00"), (exam!.Value, "300.00"));

        var draft = await Http.JsonAsync(await w.Manager.PostAsync("/api/manager/payroll/sales/drafts", new { salesEmployeeId = w.Sales.StaffId, month = Month() }),
            HttpStatusCode.Created);
        var payroll = await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/payroll/sales/{draft.Id()}"));
        Assert.Equal(["300.00@1.00=3.00"], Items(payroll));
        Assert.Equal(3m, payroll.Money("commissionTotal"));

        // The Manager's Sales report and the eligibility audit read the same base.
        var report = await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/reports/sales-performance?from={Day()}&to={Day()}"));
        var mine = report.GetProperty("employees").EnumerateArray().Single(r => r.GetProperty("salesEmployeeId").GetGuid() == w.Sales.StaffId);
        Assert.Equal(3m, mine.Money("commissionAccrued"));
        Assert.Equal(300m, mine.Money("leadSourcedCollected"));
        var audit = await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/reports/commission-eligibility?salesEmployeeId={w.Sales.StaffId}"));
        var row = audit.GetProperty("rows").EnumerateArray().Single(r => r.Id() == patient);
        Assert.Equal("ArrivedEligible", row.GetProperty("state").GetString());
        Assert.Equal(300m, row.Money("collected"));

        // The examination-fee money is clinic income: no Doctor share on it (unchanged rule).
        Assert.Equal(0, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM finance.doctor_entitlements WHERE charge_id = '{exam}'"));
    }

    [Fact]
    public async Task Partial_discounted_refunded_and_missing_examination_fees_and_no_duplicate_items()
    {
        using var w = await Task3.WorldAsync(fixture);
        await Task4.SetLabPercentageAsync(w.Manager, "20.00"); // w.Sales earns 5%

        // Partial: fee 400, only 150 of it collected (plus treatment money) → 5% of 150.
        var partial = await Task4.LeadPatientAsync(w.SalesClient);
        var p = await VisitAsync(w, partial, price: "1000.00", examFee: "400.00");
        await Task4.PayAsync(w.SalesClient, partial, "1150.00", (p.Treatment, "1000.00"), (p.Exam!.Value, "150.00"));

        // Discount: fee 200 − 50 → 150 owed and paid → 5% of 150.
        var discounted = await Task4.LeadPatientAsync(w.SalesClient);
        var d = await VisitAsync(w, discounted, price: "600.00", examFee: "200.00", examDiscount: "50.00");
        var dBalance = await Task4.BalanceAsync(w.SalesClient, discounted);
        Assert.Equal(150m, dBalance.GetProperty("charges").EnumerateArray().Single(c => c.Id() == d.Exam).Money("outstanding"));
        await Task4.PayAsync(w.SalesClient, discounted, "150.00", (d.Exam!.Value, "150.00"));

        // Refund: fee 300 paid, 100 of it refunded → +15 then −5.
        var refunded = await Task4.LeadPatientAsync(w.SalesClient);
        var r = await VisitAsync(w, refunded, price: "500.00", examFee: "300.00");
        var payment = await Task4.PayAsync(w.SalesClient, refunded, "300.00", (r.Exam!.Value, "300.00"));
        var allocation = payment.GetProperty("allocations").EnumerateArray().Single().GetProperty("allocationId").GetGuid();
        await Http.JsonAsync(await w.Manager.PostKeyedAsync($"/api/manager/payments/{payment.GetProperty("paymentId").GetGuid()}/refund",
            new { allocations = new[] { new { allocationId = allocation, amount = "100.00" } }, creditAmount = "0.00", reason = "استرداد جزء من الكشف" }));

        // No examination fee: treatment money only → nothing.
        var noFee = await Task4.LeadPatientAsync(w.SalesClient);
        var n = await VisitAsync(w, noFee, price: "800.00", examFee: null);
        Assert.Null(n.Exam);
        await Task4.PayAsync(w.SalesClient, noFee, "800.00", (n.Treatment, "800.00"));

        var draft = await Http.JsonAsync(await w.Manager.PostAsync("/api/manager/payroll/sales/drafts", new { salesEmployeeId = w.Sales.StaffId, month = Month() }),
            HttpStatusCode.Created);
        var expected = new List<string> { "-100.00@5.00=-5.00", "150.00@5.00=7.50", "150.00@5.00=7.50", "300.00@5.00=15.00" };
        var payroll = await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/payroll/sales/{draft.Id()}"));
        Assert.Equal(expected, Items(payroll));
        Assert.Equal(25m, payroll.Money("commissionTotal"));

        // No duplicates: reading again and asking for a second draft of the month add nothing; one item per allocation in the database.
        Assert.Equal(expected, Items(await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/payroll/sales/{draft.Id()}"))));
        await Http.ProblemAsync(await w.Manager.PostAsync("/api/manager/payroll/sales/drafts", new { salesEmployeeId = w.Sales.StaffId, month = Month() }),
            HttpStatusCode.Conflict);
        Assert.Equal(0, await fixture.Database.ScalarAsync<long>($"""
            SELECT count(*) FROM (SELECT payment_allocation_id FROM payroll.sales_payroll_commission_items GROUP BY 1 HAVING count(*) > 1) d
            """));

        // The report agrees: base = 150 + 150 + 300 − 100 = 500, commission = 25.
        var report = await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/reports/sales-performance?from={Day()}&to={Day()}"));
        var mine = report.GetProperty("employees").EnumerateArray().Single(e => e.GetProperty("salesEmployeeId").GetGuid() == w.Sales.StaffId);
        Assert.Equal(25m, mine.Money("commissionAccrued"));
        Assert.Equal(500m, mine.Money("leadSourcedCollected"));
        var audit = await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/reports/commission-eligibility?salesEmployeeId={w.Sales.StaffId}"));
        Assert.Equal("ArrivedNoCollection", audit.GetProperty("rows").EnumerateArray().Single(x => x.Id() == noFee).GetProperty("state").GetString());
    }
}
