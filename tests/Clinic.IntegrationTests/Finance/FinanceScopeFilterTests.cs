using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Clinical;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.Finance;

/// <summary>
/// Owner decision 2026-11-21 — the Manager's «المالية» by Doctor or by Sales employee. Every list filters on the server: by the Doctor
/// who performed the work (who owns it financially) or by the patients whose persisted attribution is that employee's Lead (Walk-In /
/// Direct never belong to anyone); filters combine with the dates; nothing about who earns what changes. Real visits, charges and
/// payments are made through the API by two Doctors and two Sales employees.
/// </summary>
public sealed class FinanceScopeFilterTests(ApiFixture fixture)
{
    private sealed record Scene(
        Task3World W, StaffAccount DoctorB, ApiClient DoctorBClient, StaffAccount SalesB, ApiClient SalesBClient,
        Guid LeadPatient1, Guid LeadPatient2, FinalizedLine A1, FinalizedLine B1, FinalizedLine Aw, FinalizedLine B2,
        Guid Pay1, Guid PayWalkIn, Guid Pay2) : IDisposable
    {
        public void Dispose()
        {
            W.Dispose();
            DoctorBClient.Dispose();
            SalesBClient.Dispose();
        }
    }

    /// <summary>
    /// Doctor A and Doctor B; Sales A's Lead patient (treated by A and B, pays 700 to A's work + 300 to B's), a Walk-In patient (treated by
    /// A, pays 1000), Sales B's Lead patient (treated by B, pays 800: 600 to the charge + 200 to Patient Credit).
    /// </summary>
    private async Task<Scene> SceneAsync()
    {
        var w = await Task3.WorldAsync(fixture);
        await Task4.SetLabPercentageAsync(w.Manager, "20.00");
        var doctorB = await fixture.CreateDoctorAsync(w.Manager);
        var doctorBClient = await fixture.LoginAsync(doctorB.UserName);
        var salesB = await fixture.CreateSalesAsync(w.Manager);
        var salesBClient = await fixture.LoginAsync(salesB.UserName);

        var lead1 = await Task4.LeadPatientAsync(w.SalesClient);
        var lead2 = await Task4.LeadPatientAsync(salesBClient);
        var a1 = await Task4.FinalizedLineAsync(fixture, w.DoctorClient, w.SalesClient, lead1, w.Doctor.StaffId, price: "1500.00");
        var b1 = await Task4.FinalizedLineAsync(fixture, doctorBClient, w.SalesClient, lead1, doctorB.StaffId, price: "800.00", teeth: ["26"]);
        var aw = await Task4.FinalizedLineAsync(fixture, w.DoctorClient, w.SalesClient, w.Patient.Id, w.Doctor.StaffId, price: "1000.00");
        var b2 = await Task4.FinalizedLineAsync(fixture, doctorBClient, salesBClient, lead2, doctorB.StaffId, price: "600.00");

        var pay1 = (await Task4.PayAsync(w.SalesClient, lead1, "1000.00", (a1.ChargeId, "700.00"), (b1.ChargeId, "300.00"))).GetProperty("paymentId").GetGuid();
        var payWalkIn = (await Task4.PayAsync(w.SalesClient, w.Patient.Id, "1000.00", (aw.ChargeId, "1000.00"))).GetProperty("paymentId").GetGuid();
        var pay2 = (await Task4.PayAsync(salesBClient, lead2, "800.00", (b2.ChargeId, "600.00"))).GetProperty("paymentId").GetGuid();
        return new Scene(w, doctorB, doctorBClient, salesB, salesBClient, lead1, lead2, a1, b1, aw, b2, pay1, payWalkIn, pay2);
    }

    private string Today()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");
        var local = TimeZoneInfo.ConvertTime(fixture.Factory.Clock.UtcNow, zone);
        var start = new DateTimeOffset(local.Date, zone.GetUtcOffset(local.Date));
        return $"from={Uri.EscapeDataString(start.ToString("O"))}&to={Uri.EscapeDataString(start.AddDays(1).ToString("O"))}";
    }

    private static async Task<List<JsonElement>> ListAsync(ApiClient client, string url) =>
        (await Http.JsonAsync(await client.GetAsync(url))).EnumerateArray().ToList();

    private static List<Guid> Ids(IEnumerable<JsonElement> rows) => rows.Select(r => r.Id()).ToList();

    [Fact] // «حسب الدكتور»: the performing Doctor's charges, payments touching their work (and that part), their pending, their plans
    public async Task Doctor_view_lists_only_the_work_the_doctor_performed()
    {
        using var s = await SceneAsync();
        var manager = s.W.Manager;
        var today = Today();
        var doctorA = s.W.Doctor.StaffId;

        var chargesA = await ListAsync(manager, $"/api/manager/finance/charges?{today}&doctorId={doctorA}");
        Assert.Contains(s.A1.ChargeId, Ids(chargesA));
        Assert.Contains(s.Aw.ChargeId, Ids(chargesA));
        Assert.DoesNotContain(s.B1.ChargeId, Ids(chargesA)); // the same patient, another Doctor's work
        Assert.All(chargesA, c => Assert.Equal(doctorA, c.GetProperty("performingDoctor").Id()));
        var chargesB = await ListAsync(manager, $"/api/manager/finance/charges?{today}&doctorId={s.DoctorB.StaffId}");
        Assert.Equal(new[] { s.B1.ChargeId, s.B2.ChargeId }.Order(), Ids(chargesB).Order());
        Assert.Equal(1400m, chargesB.Sum(c => c.Money("billed")));
        Assert.Equal(900m, chargesB.Sum(c => c.Money("collected")));
        Assert.Equal(500m, chargesB.Sum(c => c.Money("outstanding")));

        // Payments: those allocated (in part) to the Doctor's work, with that part — never the other Doctor's share of the same payment.
        var paymentsA = await ListAsync(manager, $"/api/manager/finance/payments?{today}&doctorId={doctorA}");
        Assert.Equal(new[] { s.Pay1, s.PayWalkIn }.Order(), Ids(paymentsA).Order());
        Assert.Equal(700m, paymentsA.Single(p => p.Id() == s.Pay1).Money("doctorAllocated"));
        Assert.Equal(1000m, paymentsA.Single(p => p.Id() == s.Pay1).Money("amount")); // the payment itself is unchanged
        var paymentsB = await ListAsync(manager, $"/api/manager/finance/payments?{today}&doctorId={s.DoctorB.StaffId}");
        Assert.Equal(new[] { s.Pay1, s.Pay2 }.Order(), Ids(paymentsB).Order());
        Assert.Equal(300m, paymentsB.Single(p => p.Id() == s.Pay1).Money("doctorAllocated"));
        Assert.Equal(600m, paymentsB.Single(p => p.Id() == s.Pay2).Money("doctorAllocated")); // the 200 to Patient Credit is nobody's work
        Assert.Equal(200m, paymentsB.Single(p => p.Id() == s.Pay2).Money("creditAmount"));
        var unfiltered = await ListAsync(manager, $"/api/manager/finance/payments?{today}");
        Assert.All(unfiltered, p => Assert.Equal(JsonValueKind.Null, p.GetProperty("doctorAllocated").ValueKind));

        // Pending entitlements and installment plans keep only that Doctor's rows; a Doctor with no work has none.
        Assert.All(await ListAsync(manager, $"/api/manager/finance/pending-entitlements?doctorId={doctorA}"),
            p => Assert.Equal(doctorA, p.GetProperty("doctor").Id()));
        Assert.All(await ListAsync(manager, $"/api/manager/installment-plans?doctorId={doctorA}"),
            p => Assert.Equal(doctorA, p.GetProperty("plan").GetProperty("treatingDoctor").Id()));
        var nobody = Guid.NewGuid();
        Assert.Empty(await ListAsync(manager, $"/api/manager/finance/charges?{today}&doctorId={nobody}"));
        Assert.Empty(await ListAsync(manager, $"/api/manager/finance/payments?{today}&doctorId={nobody}"));
        Assert.Empty(await ListAsync(manager, $"/api/manager/finance/pending-entitlements?doctorId={nobody}"));

        // An inactive Doctor keeps their old work in the view.
        await Http.ExpectAsync(await manager.PostAsync($"/api/manager/staff/{s.DoctorB.StaffId}/deactivate"), HttpStatusCode.OK);
        Assert.Equal(new[] { s.B1.ChargeId, s.B2.ChargeId }.Order(),
            Ids(await ListAsync(manager, $"/api/manager/finance/charges?{today}&doctorId={s.DoctorB.StaffId}")).Order());
    }

    [Fact] // «حسب السيلز»: the employee's Lead patients by persisted attribution — Walk-In never belongs to anyone
    public async Task Sales_view_lists_only_the_employees_lead_patients_and_keeps_the_commission_rules()
    {
        using var s = await SceneAsync();
        var manager = s.W.Manager;
        var today = Today();
        var salesA = s.W.Sales.StaffId;

        var chargesA = await ListAsync(manager, $"/api/manager/finance/charges?{today}&salesEmployeeId={salesA}");
        Assert.Equal(new[] { s.A1.ChargeId, s.B1.ChargeId }.Order(), Ids(chargesA).Order()); // both Doctors' work on Sales A's Lead patient
        Assert.All(chargesA, c => Assert.Equal(s.LeadPatient1, c.GetProperty("patient").Id()));
        Assert.Equal(new[] { s.B2.ChargeId }, Ids(await ListAsync(manager, $"/api/manager/finance/charges?{today}&salesEmployeeId={s.SalesB.StaffId}")));
        Assert.Equal(new[] { s.Pay1 }, Ids(await ListAsync(manager, $"/api/manager/finance/payments?{today}&salesEmployeeId={salesA}")));
        Assert.Equal(new[] { s.Pay2 }, Ids(await ListAsync(manager, $"/api/manager/finance/payments?{today}&salesEmployeeId={s.SalesB.StaffId}")));

        // Patient Credit by the employee's Lead patients (credit has no Doctor).
        var creditB = await ListAsync(manager, $"/api/manager/finance/credit?salesEmployeeId={s.SalesB.StaffId}");
        Assert.Equal(200m, creditB.Single(c => c.GetProperty("patient").Id() == s.LeadPatient2).Money("creditBalance"));
        Assert.DoesNotContain(await ListAsync(manager, $"/api/manager/finance/credit?salesEmployeeId={salesA}"),
            c => c.GetProperty("patient").Id() == s.LeadPatient2);

        // The commission-eligibility audit of one employee: only their Leads / Lead patients, counts that match the rows, no Walk-In.
        var audit = await Http.JsonAsync(await manager.GetAsync($"/api/manager/reports/commission-eligibility?salesEmployeeId={salesA}"));
        var rows = audit.GetProperty("rows").EnumerateArray().ToList();
        Assert.All(rows, r => Assert.Equal(salesA, r.GetProperty("salesEmployeeId").GetGuid()));
        // Owner decision O46: this Lead patient paid treatment money only (no examination fee) — nothing commissionable was collected.
        Assert.Contains(rows, r => r.Id() == s.LeadPatient1 && r.GetProperty("state").GetString() == "ArrivedNoCollection");
        Assert.DoesNotContain(rows, r => r.Id() == s.W.Patient.Id || r.Id() == s.LeadPatient2);
        Assert.Equal(rows.Count, audit.GetProperty("byState").EnumerateArray().Sum(b => b.GetProperty("count").GetInt32()));
        var everyone = await Http.JsonAsync(await manager.GetAsync("/api/manager/reports/commission-eligibility"));
        Assert.Contains(everyone.GetProperty("rows").EnumerateArray(), r => r.Id() == s.LeadPatient2); // unfiltered still reads everyone

        // The employee's collected money and commission come from the existing report (no new rate, no new rule): only Lead money counts.
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(fixture.Factory.Clock.UtcNow, zone).DateTime).ToString("yyyy-MM-dd");
        var performance = await Http.JsonAsync(await manager.GetAsync($"/api/manager/reports/sales-performance?from={day}&to={day}"));
        var rowA = performance.GetProperty("employees").EnumerateArray().Single(e => e.GetProperty("salesEmployeeId").ValueKind == JsonValueKind.String
            && e.GetProperty("salesEmployeeId").GetGuid() == salesA);
        Assert.Equal(0m, rowA.Money("leadSourcedCollected")); // O46: the base is examination fees only — the 1,000 was treatment money
        Assert.Equal(0m, rowA.Money("commissionAccrued"));    // treatment-only collections earn no commission

        // Combined: Sales A's Lead patient × Doctor A's work.
        Assert.Equal(new[] { s.A1.ChargeId },
            Ids(await ListAsync(manager, $"/api/manager/finance/charges?{today}&salesEmployeeId={salesA}&doctorId={s.W.Doctor.StaffId}")));
    }

    [Fact] // refunds and reversals are ledger rows like any payment: each filtered view still reconciles, nothing is duplicated
    public async Task Refunds_and_reversals_reconcile_inside_each_filtered_view()
    {
        using var s = await SceneAsync();
        var manager = s.W.Manager;
        var b1Allocation = Guid.Parse(Assert.Single(await fixture.Database.ColumnAsync(
            $"SELECT id::text FROM finance.payment_allocations WHERE payment_id = '{s.Pay1}' AND charge_id = '{s.B1.ChargeId}'")));
        await Http.JsonAsync(await manager.PostKeyedAsync($"/api/manager/payments/{s.Pay1}/refund",
            new { allocations = new[] { new { allocationId = b1Allocation, amount = "200.00" } }, creditAmount = "0.00", reason = "استرداد جزء" }));
        await Http.JsonAsync(await manager.PostKeyedAsync($"/api/manager/payments/{s.PayWalkIn}/reversal", new { reason = "خطأ في التسجيل" }));
        var today = Today();

        // Per Doctor: the part of every payment (receipts, the refund, the reversal) allocated to that Doctor's work = what that work collected.
        foreach (var doctor in new[] { s.W.Doctor.StaffId, s.DoctorB.StaffId })
        {
            var payments = await ListAsync(manager, $"/api/manager/finance/payments?{today}&doctorId={doctor}");
            var charges = await ListAsync(manager, $"/api/manager/finance/charges?{today}&doctorId={doctor}");
            Assert.Equal(charges.Sum(c => c.Money("collected")), payments.Sum(p => p.Money("doctorAllocated")));
        }

        var doctorA = await ListAsync(manager, $"/api/manager/finance/charges?{today}&doctorId={s.W.Doctor.StaffId}");
        Assert.Equal(0m, doctorA.Single(c => c.Id() == s.Aw.ChargeId).Money("collected")); // the reversed Walk-In payment
        Assert.Equal(700m, doctorA.Single(c => c.Id() == s.A1.ChargeId).Money("collected"));
        var doctorBPayments = await ListAsync(manager, $"/api/manager/finance/payments?{today}&doctorId={s.DoctorB.StaffId}");
        Assert.Contains(doctorBPayments, p => p.GetProperty("kind").GetString() == "Refund" && p.Money("doctorAllocated") == -200m);

        // Per Sales employee: the employee's Lead patients' payments (net of the refund) = what their charges collected; the Walk-In
        // reversal never appears in a Sales view.
        var salesPayments = await ListAsync(manager, $"/api/manager/finance/payments?{today}&salesEmployeeId={s.W.Sales.StaffId}");
        var salesCharges = await ListAsync(manager, $"/api/manager/finance/charges?{today}&salesEmployeeId={s.W.Sales.StaffId}");
        Assert.Equal(800m, salesPayments.Sum(p => p.Money("amount")));
        Assert.Equal(salesCharges.Sum(c => c.Money("collected")), salesPayments.Sum(p => p.Money("amount")));
        Assert.DoesNotContain(salesPayments, p => p.GetProperty("patient").Id() == s.W.Patient.Id);

        // Nothing duplicated: each ledger row is listed once in the unfiltered view.
        var all = await ListAsync(manager, $"/api/manager/finance/payments?{today}");
        Assert.Equal(all.Count, all.Select(p => p.Id()).Distinct().Count());
        Assert.Equal(1, all.Count(p => p.Id() == s.Pay1));
    }

    [Fact] // the filters combine with the dates; only the Manager reads; bad input is refused
    public async Task Filters_combine_with_dates_and_stay_manager_only()
    {
        using var s = await SceneAsync();
        var manager = s.W.Manager;
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");
        var local = TimeZoneInfo.ConvertTime(fixture.Factory.Clock.UtcNow, zone);
        var yesterday = new DateTimeOffset(local.Date.AddDays(-1), zone.GetUtcOffset(local.Date));
        var before = $"from={Uri.EscapeDataString(yesterday.ToString("O"))}&to={Uri.EscapeDataString(yesterday.AddDays(1).ToString("O"))}";
        Assert.DoesNotContain(s.A1.ChargeId, Ids(await ListAsync(manager, $"/api/manager/finance/charges?{before}&doctorId={s.W.Doctor.StaffId}")));
        Assert.DoesNotContain(s.Pay1, Ids(await ListAsync(manager, $"/api/manager/finance/payments?{before}&salesEmployeeId={s.W.Sales.StaffId}")));
        var openOnly = await ListAsync(manager, $"/api/manager/finance/charges?{Today()}&doctorId={s.DoctorB.StaffId}&openOnly=true");
        Assert.Equal(new[] { s.B1.ChargeId }, Ids(openOnly)); // B2 is fully paid

        foreach (var url in new[]
        {
            $"/api/manager/finance/charges?doctorId={s.W.Doctor.StaffId}", $"/api/manager/finance/payments?salesEmployeeId={s.W.Sales.StaffId}",
            $"/api/manager/finance/credit?salesEmployeeId={s.W.Sales.StaffId}", $"/api/manager/finance/pending-entitlements?doctorId={s.W.Doctor.StaffId}",
            $"/api/manager/installment-plans?doctorId={s.W.Doctor.StaffId}", $"/api/manager/reports/commission-eligibility?salesEmployeeId={s.W.Sales.StaffId}",
        })
        {
            await Http.ProblemAsync(await s.W.SalesClient.GetAsync(url), HttpStatusCode.Forbidden);
            await Http.ProblemAsync(await s.W.DoctorClient.GetAsync(url), HttpStatusCode.Forbidden);
        }

        await Http.ProblemAsync(await manager.GetAsync("/api/manager/finance/charges?doctorId=not-a-guid"), HttpStatusCode.BadRequest);
        await Http.ProblemAsync(await manager.GetAsync("/api/manager/finance/payments?salesEmployeeId=x"), HttpStatusCode.BadRequest);
    }
}
