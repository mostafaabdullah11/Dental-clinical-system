using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Clinical;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Finance;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.CrossRole;

/// <summary>
/// Doctor ↔ Sales / Reception ↔ Manager reconciliation after the Doctor-module redesign (Owner decisions 2026-10-31 / 2026-11-01): what the
/// Doctor records reaches Sales only as its operational consequence (appointment status, charges, balance, installment plan) and the
/// Manager as oversight; clinical detail, canal measurements, prescriptions and Lab Cost never reach Sales; one procedure name for all.
/// </summary>
public sealed class CrossRoleScenarioTests(ApiFixture fixture)
{
    /// <summary>Clinical markers that must never appear in any Sales / Reception response.</summary>
    private static readonly string[] ClinicalMembers =
        ["\"teeth\"", "\"details\"", "\"steps\"", "\"measurements\"", "\"canalNumber\"", "\"lengthMm\"", "\"clinicalNotes\"", "\"medicationName\"",
         "\"lab\"", "\"labCost\"", "\"fixedLab\"", "\"clinicShare\"", "\"doctorPercentage", "\"implant\""];

    /// <summary>Every Sales / Reception read of the patient (contact, timeline, appointments, clinical summary, open lines, balance, payments).</summary>
    private static async Task<string> SalesViewsAsync(Task3World w)
    {
        var urls = new[]
        {
            $"/api/sales/patients/{w.Patient.Id}", $"/api/sales/patients/{w.Patient.Id}/timeline", $"/api/sales/appointments?patientId={w.Patient.Id}",
            $"/api/sales/patients/{w.Patient.Id}/clinical-summary", $"/api/sales/pricing-lines?patientId={w.Patient.Id}",
            $"/api/sales/patients/{w.Patient.Id}/balance", $"/api/sales/patients/{w.Patient.Id}/payments",
        };
        var all = new List<string>();
        foreach (var url in urls)
        {
            all.Add((await Http.JsonAsync(await w.SalesClient.GetAsync(url))).GetRawText());
        }

        return string.Join("\n", all);
    }

    private static void AssertNoClinicalData(string salesViews, params string[] markers)
    {
        foreach (var member in ClinicalMembers)
        {
            Assert.DoesNotContain(member, salesViews, StringComparison.OrdinalIgnoreCase);
        }

        foreach (var marker in markers)
        {
            Assert.DoesNotContain(marker, salesViews, StringComparison.Ordinal);
        }
    }

    private static async Task<(JsonElement Appointment, Guid VisitId)> ArrivedVisitAsync(ApiFixture fixture, Task3World w)
    {
        var appointment = await Task3.BookAsync(w.SalesClient, w.Patient.Id, w.Doctor.StaffId, Task3.Now(fixture));
        await Http.ExpectAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{appointment.Id()}/arrival"), HttpStatusCode.Created);
        Assert.Contains((await Http.JsonAsync(await w.DoctorClient.GetAsync("/api/doctor/queue"))).EnumerateArray(),
            q => q.GetProperty("appointmentId").GetGuid() == appointment.Id());
        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id, appointment.Id());
        Assert.Equal("InTreatment", (await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/appointments/{appointment.Id()}"))).GetProperty("status").GetString());
        return (appointment, visit.Id());
    }

    /// <summary>The requests «إضافة العلاج إلى الزيارة» sends: the work item, its price, its discount (then the prepared details).</summary>
    private static async Task<JsonElement> AddPreparedAsync(Task3World w, Guid visitId, string code, string[]? teeth, object? details, string price, string? discount)
    {
        var created = await Http.JsonAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visitId}/treatments",
            new { procedureCode = code, teeth, area = (string?)null, details }), HttpStatusCode.Created);
        var added = created.LastTreatment();
        var priced = await Task3.PriceAsync(w.DoctorClient, added.GetProperty("recordId").GetGuid(), price);
        if (discount is not null)
        {
            var line = priced.GetProperty("treatments").EnumerateArray().Single(t => t.GetProperty("recordId").GetGuid() == added.GetProperty("recordId").GetGuid())
                .GetProperty("ownPricing");
            await Http.JsonAsync(await w.DoctorClient.PutAsync($"/api/doctor/pricing-lines/{line.GetProperty("lineId").GetString()}/discount",
                new { discount, expectedEntrySeq = line.GetProperty("entrySeq").GetInt32() }));
        }

        return added;
    }

    [Fact] // Scenario A — standard treatment: arrival → queue → prepared treatment → finalize → Sales balance / status → Manager oversight
    public async Task A_standard_treatment_flows_from_arrival_to_sales_balance_and_manager_oversight()
    {
        using var w = await Task3.WorldAsync(fixture);
        var (appointment, visitId) = await ArrivedVisitAsync(fixture, w);
        const string note = "ملاحظة-سريرية-عرض-خاص-A";
        await Http.JsonAsync(await w.DoctorClient.PutAsync($"/api/doctor/visits/{visitId}", new { clinicalNotes = note, consultationFee = (string?)null },
            (await Task3.GetVisitAsync(w.DoctorClient, visitId)).Version()));
        var filling = await AddPreparedAsync(w, visitId, "Filling", ["16"], new { filling_type = "Composite", composite_zone = "Posterior" }, "800.00", "50.00");

        // Added but not finalized: Sales sees the open priced line (FR-FIN-022), but no charge — the price alone never bills the patient.
        Assert.Empty((await Task4.BalanceAsync(w.SalesClient, w.Patient.Id)).GetProperty("charges").EnumerateArray());
        Assert.Single((await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/pricing-lines?patientId={w.Patient.Id}"))).EnumerateArray());

        await Task3.FinalizeAsync(w.DoctorClient, visitId);

        // Sales: the appointment is Completed, one charge of 750 is outstanding; nothing clinical in any Sales read.
        Assert.Equal("Completed", (await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/appointments/{appointment.Id()}"))).GetProperty("status").GetString());
        var balance = await Task4.BalanceAsync(w.SalesClient, w.Patient.Id);
        var charge = Assert.Single(balance.GetProperty("charges").EnumerateArray());
        Assert.Equal("حشو", charge.GetProperty("procedureName").GetString());
        Assert.Equal(750m, charge.Money("billed"));
        Assert.Equal(50m, charge.Money("discount"));
        Assert.Equal(750m, balance.Money("outstanding"));
        AssertNoClinicalData(await SalesViewsAsync(w), note, "Composite", "Posterior");

        // Manager: the same appointment and charge (same procedure name), the Visit's clinical record through the clinical read.
        Assert.Equal("Completed", (await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/appointments/{appointment.Id()}"))).GetProperty("status").GetString());
        var managerCharge = (await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/finance/charges?patientId={w.Patient.Id}"))).EnumerateArray().Single();
        Assert.Equal("حشو", managerCharge.GetProperty("procedureName").GetString());
        Assert.Equal(750m, managerCharge.Money("billed"));
        var managerVisit = await Http.JsonAsync(await w.Manager.GetAsync($"/api/doctor/visits/{visitId}"));
        Assert.Equal(note, managerVisit.GetProperty("clinicalNotes").GetString());
        Assert.Equal(["16"], managerVisit.LastTreatment().GetProperty("case").GetProperty("teeth").EnumerateArray().Select(t => t.GetString()).ToArray());
        Assert.Equal(filling.GetProperty("case").Id(), managerVisit.LastTreatment().GetProperty("case").Id());
    }

    [Fact] // Scenario B — Pediatric: one English procedure name for every role; the baby tooth and no details stay clinical
    public async Task B_pediatric_treatment_has_one_name_for_every_role_and_no_clinical_leak()
    {
        using var w = await Task3.WorldAsync(fixture);
        var (_, visitId) = await ArrivedVisitAsync(fixture, w);
        var types = await Http.JsonAsync(await w.DoctorClient.GetAsync("/api/doctor/procedure-types"));
        Assert.Equal(["Pulpotomy", "Pulpectomy", "Space Maintainer", "Stainless Steel Crown", "Extraction", "Zircon Crown", "Other"],
            types.EnumerateArray().Where(t => t.GetProperty("category").GetString() == "Pediatric").Select(t => t.GetProperty("name").GetString()).ToArray());

        // «أطفال» → Pulpotomy → tooth C (stored FDI 53), no generic name / details.
        var pulpotomy = await AddPreparedAsync(w, visitId, "PediatricPulpotomy", ["53"], null, "600.00", null);
        Assert.Equal("Pulpotomy", pulpotomy.GetProperty("case").GetProperty("procedureName").GetString());
        Assert.Equal(["53"], pulpotomy.GetProperty("case").GetProperty("teeth").EnumerateArray().Select(t => t.GetString()).ToArray());
        Assert.Empty(pulpotomy.GetProperty("case").GetProperty("details").EnumerateObject());
        await Task3.FinalizeAsync(w.DoctorClient, visitId);

        // Sales: «Pulpotomy» in the summary and the balance (never «بتر اللب (أطفال)»), and no tooth / details.
        var summary = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/patients/{w.Patient.Id}/clinical-summary"));
        Assert.Equal("Pulpotomy", summary.GetProperty("cases").EnumerateArray().Single().GetProperty("procedureName").GetString());
        Assert.Equal("Pulpotomy", (await Task4.BalanceAsync(w.SalesClient, w.Patient.Id)).GetProperty("charges").EnumerateArray().Single()
            .GetProperty("procedureName").GetString());
        var sales = await SalesViewsAsync(w);
        AssertNoClinicalData(sales, "\"53\"");
        Assert.DoesNotContain("(أطفال)", sales, StringComparison.Ordinal);

        // Manager and the Doctor's patient lists use the same name.
        Assert.Equal("Pulpotomy", (await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/finance/charges?patientId={w.Patient.Id}"))).EnumerateArray()
            .Single().GetProperty("procedureName").GetString());
        Assert.Equal("Pulpotomy", (await Http.JsonAsync(await w.Manager.GetAsync($"/api/doctor/patients/{w.Patient.Id}/treatment-cases"))).EnumerateArray()
            .Single().GetProperty("procedureName").GetString());
        var recent = (await Http.JsonAsync(await w.DoctorClient.GetAsync("/api/doctor/patients/recent"))).GetProperty("items").EnumerateArray()
            .Single(p => p.Id() == w.Patient.Id);
        Assert.Equal(["Pulpotomy"], recent.GetProperty("lastTreatments").EnumerateArray().Select(t => t.GetString()).ToArray());
    }

    [Fact] // Scenario C — Root canal: numbered canals with the working length reach the Doctor and the Manager, never Sales; no Post & Core
    public async Task C_root_canal_measurements_never_reach_sales()
    {
        using var w = await Task3.WorldAsync(fixture);
        var (_, visitId) = await ArrivedVisitAsync(fixture, w);
        var rootCanal = await AddPreparedAsync(w, visitId, "RootCanal", ["46"], null, "1500.00", null);
        var caseId = rootCanal.GetProperty("case").Id();
        await Http.JsonAsync(await w.DoctorClient.PutAsync($"/api/doctor/visits/{visitId}/cases/{caseId}/canal-measurements",
            new { canals = new[] { new { canalNumber = 1, lengthMm = "21.75" }, new { canalNumber = 2, lengthMm = "20.25" } } }));
        await Http.JsonAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visitId}/cases/{caseId}/steps/AccessCavity/complete"));
        await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visitId}/cases/{caseId}/steps/PostAndCore/complete"), HttpStatusCode.NotFound);
        await Task3.FinalizeAsync(w.DoctorClient, visitId);

        AssertNoClinicalData(await SalesViewsAsync(w), "21.75", "20.25", "AccessCavity", "PostAndCore");
        await Http.ProblemAsync(await w.SalesClient.GetAsync($"/api/doctor/visits/{visitId}"), HttpStatusCode.Forbidden);

        // The Manager's clinical read has the canals (numbers and working lengths only) and the three root canal steps.
        var managerVisit = await Http.JsonAsync(await w.Manager.GetAsync($"/api/doctor/visits/{visitId}"));
        var treatment = managerVisit.LastTreatment();
        Assert.Equal(["1|21.75", "2|20.25"], treatment.GetProperty("measurements").EnumerateArray()
            .Select(m => $"{m.GetProperty("canalNumber").GetInt32()}|{m.GetProperty("lengthMm").GetString()}").ToArray());
        Assert.Equal(["AccessCavity", "MechanicalPreparation", "Obturation"],
            treatment.GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("stepCode").GetString()).ToArray());
    }

    [Fact] // Scenario D — clinic-added medicine: reused by another prescriber, visible and audited for the Manager, never writable by Sales
    public async Task D_local_medicine_is_shared_by_prescribers_audited_for_the_manager_and_closed_to_sales()
    {
        using var w = await Task3.WorldAsync(fixture);
        var other = await fixture.CreateDoctorAsync(w.Manager);
        using var otherClient = await fixture.LoginAsync(other.UserName);
        var name = $"Mucosamin {Guid.NewGuid():N}"[..20];
        var created = await Http.JsonAsync(await w.DoctorClient.PostAsync("/api/doctor/prescription-catalog/medicines",
            new { category = "topical", name, form = "Gel", strength = "1%" }), HttpStatusCode.Created);
        var code = created.GetProperty("code").GetString()!;

        // Another prescriber and the Manager see it in the catalog.
        foreach (var client in new[] { otherClient, w.Manager })
        {
            Assert.Contains((await Http.JsonAsync(await client.GetAsync("/api/doctor/prescription-catalog"))).GetProperty("products").EnumerateArray(),
                p => p.GetProperty("code").GetString() == code && p.GetProperty("local").GetBoolean());
        }

        // The Manager's audit trail records who added it.
        var id = code["local:".Length..];
        var audit = await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/audit?entityType=prescriptions.local_medications&pageSize=100"));
        var entry = audit.GetProperty("items").EnumerateArray().Single(e => Guid.Parse(e.GetProperty("entityId").GetString()!).ToString("N") == id);
        Assert.Equal("entity.created", entry.GetProperty("action").GetString());
        Assert.Equal(w.Doctor.UserId, entry.GetProperty("userId").GetGuid());

        // Sales / Reception: neither read nor write, server-side.
        await Http.ProblemAsync(await w.SalesClient.GetAsync("/api/doctor/prescription-catalog"), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.SalesClient.PostAsync("/api/doctor/prescription-catalog/medicines",
            new { category = "topical", name = name + " S", form = "Gel", strength = "1%" }), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.SalesClient.GetAsync("/api/manager/audit"), HttpStatusCode.Forbidden);
    }

    [Fact] // Scenarios E + G — removable prosthesis with installment months and a Doctor-chosen next appointment, seen by Sales and the Manager
    public async Task E_G_installment_plan_and_next_appointment_reach_sales_and_manager()
    {
        using var w = await Task3.WorldAsync(fixture);
        var (_, visitId) = await ArrivedVisitAsync(fixture, w);
        var denture = await AddPreparedAsync(w, visitId, "RemovableProsthetics", ["45", "46"], new { type = "Partial", material = "FlexibleAcrylic" }, "6000.00", null);
        var caseId = denture.GetProperty("case").Id();
        await Http.ExpectAsync(await w.DoctorClient.PostAsync($"/api/doctor/fixed-lab/{caseId}", new { amount = "1750.00" }), HttpStatusCode.Created);
        await Http.JsonAsync(await w.DoctorClient.PutAsync($"/api/doctor/installment-plans/{caseId}", new { months = 4 }));
        var nextAt = (await Task3.ClinicTomorrowNoonAsync(fixture)).AddDays(6);
        var next = await Http.JsonAsync(await w.DoctorClient.PostAsync("/api/doctor/appointments/follow-up",
            new { visitId, startAt = nextAt, durationMinutes = 40, reason = "تجربة", kind = "Standard" }), HttpStatusCode.Created);
        await Task3.FinalizeAsync(w.DoctorClient, visitId);

        // Sales: the plan (6,000 over 4 months) to collect, the next appointment to manage — never the Lab Cost.
        var balance = await Task4.BalanceAsync(w.SalesClient, w.Patient.Id);
        var plan = balance.GetProperty("installmentPlans").EnumerateArray().Single();
        Assert.Equal(4, plan.GetProperty("months").GetInt32());
        Assert.Equal(1500m, plan.Money("monthlyAmount"));
        var booked = (await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/appointments?patientId={w.Patient.Id}"))).EnumerateArray().Single(a => a.Id() == next.Id());
        Assert.Equal(nextAt, booked.GetProperty("startAt").GetDateTimeOffset());
        Assert.Equal(40, booked.GetProperty("durationMinutes").GetInt32());
        AssertNoClinicalData(await SalesViewsAsync(w), "1750", "FlexibleAcrylic");

        // Manager: the same plan, the Lab Cost (and its revision), the next appointment.
        Assert.Contains((await Http.JsonAsync(await w.Manager.GetAsync("/api/manager/installment-plans"))).EnumerateArray(),
            p => p.GetProperty("plan").GetProperty("treatmentCaseId").GetGuid() == caseId && p.GetProperty("plan").GetProperty("months").GetInt32() == 4);
        Assert.Equal(1750m, (await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/fixed-lab/{caseId}"))).Money("currentAmount"));
        var revised = await Http.JsonAsync(await w.Manager.PutAsync($"/api/manager/fixed-lab/{caseId}", new { amount = "1900.00", reason = "فاتورة المعمل النهائية" }));
        Assert.Equal(1900m, revised.Money("currentAmount"));
        Assert.Equal("Scheduled", (await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/appointments/{next.Id()}"))).GetProperty("status").GetString());
        AssertNoClinicalData(await SalesViewsAsync(w), "1900", "1750");
    }
}
