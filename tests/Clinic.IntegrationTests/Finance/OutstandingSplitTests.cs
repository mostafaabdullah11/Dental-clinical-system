using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Clinical;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.Finance;

/// <summary>
/// Owner decision 2026-11-03: Sales / Reception «الأرصدة المتبقية» in two sections — «أرصدة التقويم المتبقية» (the Orthodontic case
/// charges) and «الأرصدة المتبقية لباقي العلاجات» (every other charge). The split is by charge, so a patient with both kinds appears in
/// both sections with each section's own amount, count and oldest debt, and no amount is ever counted twice.
/// </summary>
public sealed class OutstandingSplitTests(ApiFixture fixture)
{
    private static List<JsonElement> Rows(JsonElement section) => section.GetProperty("patients").EnumerateArray().ToList();

    private static JsonElement Row(JsonElement section, Guid patientId) => Rows(section).Single(r => r.GetProperty("patient").Id() == patientId);

    private static bool Has(JsonElement section, Guid patientId) => Rows(section).Any(r => r.GetProperty("patient").Id() == patientId);

    private async Task<(JsonElement Ortho, JsonElement Other)> SplitAsync(ApiClient client)
    {
        var split = await Http.JsonAsync(await client.GetAsync("/api/sales/outstanding-balances"));
        return (split.GetProperty("orthodontics"), split.GetProperty("otherTreatments"));
    }

    [Fact]
    public async Task Balances_are_split_by_charge_kind_with_each_sections_own_amounts_and_never_double_counted()
    {
        using var w = await Task3.WorldAsync(fixture);
        await Task4.SetLabPercentageAsync(w.Manager, "20.00");

        // An Orthodontic case: Gross 20,000 − Discount 2,000 → 18,000 outstanding after finalization.
        var orthoVisit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id);
        var ortho = await Http.JsonAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{orthoVisit.Id()}/orthodontic-cases",
            new { area = "UpperArch", applianceType = (string?)null, grossTotalPrice = "20000.00", depositAmount = "5000.00", numberOfMonths = 5 }),
            HttpStatusCode.Created);
        var orthoLine = (await Task3.GetVisitAsync(w.DoctorClient, orthoVisit.Id())).LastTreatment().GetProperty("ownPricing");
        await Http.JsonAsync(await w.SalesClient.PutAsync($"/api/sales/pricing-lines/{orthoLine.GetProperty("lineId").GetString()}/discount",
            new { discount = "2000.00", expectedEntrySeq = 0 }));
        await Task3.FinalizeAsync(w.DoctorClient, orthoVisit.Id());
        var orthoChargeId = (await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/orthodontic-cases/{ortho.GetProperty("treatmentCaseId").GetGuid()}")))
            .GetProperty("chargeId").GetGuid();

        // The same patient's root canal: 800 outstanding. Another patient with a non-orthodontic debt only: 650.
        var rootCanal = await Task4.FinalizedLineAsync(fixture, w.DoctorClient, w.SalesClient, w.Patient.Id, w.Doctor.StaffId, price: "800.00");
        var otherPatient = await PatientFixtures.RegisterAsync(w.SalesClient);
        await Task4.FinalizedLineAsync(fixture, w.DoctorClient, w.SalesClient, otherPatient.Id, w.Doctor.StaffId, price: "650.00");

        var (orthoSection, otherSection) = await SplitAsync(w.SalesClient);

        // Each section carries only its own charges: amount, number of open charges and the oldest one.
        var balance = await Task4.BalanceAsync(w.SalesClient, w.Patient.Id);
        var inOrtho = Row(orthoSection, w.Patient.Id);
        var inOther = Row(otherSection, w.Patient.Id);
        Assert.Equal(18000m, inOrtho.Money("outstanding"));
        Assert.Equal(1, inOrtho.GetProperty("openCharges").GetInt32());
        Assert.Equal(balance.Charge(orthoChargeId).GetProperty("chargedAt").GetDateTimeOffset(), inOrtho.GetProperty("oldestChargeAt").GetDateTimeOffset());
        Assert.Equal(800m, inOther.Money("outstanding"));
        Assert.Equal(1, inOther.GetProperty("openCharges").GetInt32());
        Assert.Equal(balance.Charge(rootCanal.ChargeId).GetProperty("chargedAt").GetDateTimeOffset(), inOther.GetProperty("oldestChargeAt").GetDateTimeOffset());

        // Never counted twice: the two sections add up to the patient's own outstanding (the ledger is the source of truth).
        Assert.Equal(18800m, balance.Money("outstanding"));
        Assert.Equal(balance.Money("outstanding"), inOrtho.Money("outstanding") + inOther.Money("outstanding"));

        // A non-orthodontic debt never reaches the orthodontic section.
        Assert.False(Has(orthoSection, otherPatient.Id));
        Assert.Equal(650m, Row(otherSection, otherPatient.Id).Money("outstanding"));

        // Each section's own summary: one row per patient, the count and the total of its rows, the largest amount first.
        foreach (var section in new[] { orthoSection, otherSection })
        {
            var rows = Rows(section);
            Assert.Equal(rows.Count, section.GetProperty("patientCount").GetInt32());
            Assert.Equal(rows.Sum(r => r.Money("outstanding")), section.Money("total"));
            Assert.Equal(rows.Count, rows.Select(r => r.GetProperty("patient").Id()).Distinct().Count());
            var amounts = rows.Select(r => r.Money("outstanding")).ToList();
            Assert.Equal(amounts.OrderByDescending(a => a), amounts);
            Assert.All(rows, r => Assert.True(r.Money("outstanding") > 0));
        }

        // Ordinary payments (unchanged rules): paying the root canal clears the patient from the other section only ...
        await Task4.PayAsync(w.SalesClient, w.Patient.Id, "800.00", (rootCanal.ChargeId, "800.00"));
        (orthoSection, otherSection) = await SplitAsync(w.SalesClient);
        Assert.False(Has(otherSection, w.Patient.Id));
        Assert.Equal(18000m, Row(orthoSection, w.Patient.Id).Money("outstanding"));

        // ... a part payment of the orthodontic charge lowers its amount there, and the full payment clears it.
        await Task4.PayAsync(w.SalesClient, w.Patient.Id, "5000.00", (orthoChargeId, "5000.00"));
        (orthoSection, _) = await SplitAsync(w.SalesClient);
        Assert.Equal(13000m, Row(orthoSection, w.Patient.Id).Money("outstanding"));
        await Task4.PayAsync(w.SalesClient, w.Patient.Id, "13000.00", (orthoChargeId, "13000.00"));
        (orthoSection, otherSection) = await SplitAsync(w.SalesClient);
        Assert.False(Has(orthoSection, w.Patient.Id));
        Assert.False(Has(otherSection, w.Patient.Id));
        Assert.Equal(0m, (await Task4.BalanceAsync(w.SalesClient, w.Patient.Id)).Money("outstanding"));
    }

    [Fact]
    public async Task The_sections_carry_operational_fields_only_and_the_manager_finance_is_unchanged()
    {
        using var w = await Task3.WorldAsync(fixture);
        await Task4.SetLabPercentageAsync(w.Manager, "20.00");
        var line = await Task4.FinalizedLineAsync(fixture, w.DoctorClient, w.SalesClient, w.Patient.Id, w.Doctor.StaffId, price: "1200.00");
        var (orthoSection, otherSection) = await SplitAsync(w.SalesClient);
        var row = Row(otherSection, w.Patient.Id);

        // Only the patient reference, the amount, the count and the oldest date: no clinical, lab, doctor-share or treatment member.
        Assert.Equal(["oldestChargeAt", "openCharges", "outstanding", "patient"], row.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["fullName", "id", "patientCode", "phone"], row.GetProperty("patient").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["patientCount", "patients", "total"], otherSection.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        var raw = (await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/outstanding-balances"))).GetRawText();
        foreach (var hidden in new[] { "lab", "percentage", "share", "entitle", "notes", "teeth", "tooth", "procedure", "clinical" })
        {
            Assert.DoesNotContain($"\"{hidden}", raw, StringComparison.OrdinalIgnoreCase);
        }

        Assert.False(Has(orthoSection, w.Patient.Id));
        Assert.Equal(1200m, row.Money("outstanding"));

        // The Doctor reads no balances; the Manager's finance list is unchanged (the same charge, flag and amount).
        await Http.ProblemAsync(await w.DoctorClient.GetAsync("/api/sales/outstanding-balances"), HttpStatusCode.Forbidden);
        var managerCharge = (await Http.JsonAsync(await w.Manager.GetAsync("/api/manager/finance/charges"))).EnumerateArray().Single(c => c.Id() == line.ChargeId);
        Assert.False(managerCharge.GetProperty("isOrtho").GetBoolean());
        Assert.Equal(1200m, managerCharge.Money("outstanding"));
    }
}
