using System.Net;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.Clinical;

/// <summary>
/// Root canal working lengths (Owner decision 2026-11-01): canals 1–5 with the working length in mm only — no anatomical canal name and
/// no final file size anywhere in the contract — saved and read back; earlier measurements stay readable history.
/// </summary>
public sealed class RootCanalMeasurementTests(ApiFixture fixture)
{
    [Fact] // Owner decision 2026-11-01: the treatment is prepared in the form; nothing exists before «إضافة العلاج إلى الزيارة», which then
           // saves the work item, its price and discount, the canal lengths and today's steps (the requests AddTreatmentPanel sends, in order)
    public async Task A_prepared_root_canal_is_saved_complete_by_the_add_action_and_the_visit_still_finalizes()
    {
        using var w = await Task3.WorldAsync(fixture);
        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id);
        var visitId = visit.Id();
        Assert.Equal(0, (await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/visits/{visitId}"))).GetProperty("treatments").GetArrayLength());

        var created = await Http.JsonAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visitId}/treatments",
            new { procedureCode = "RootCanal", teeth = new[] { "48" }, area = (string?)null, details = (object?)null }), HttpStatusCode.Created);
        var added = created.LastTreatment();
        var recordId = added.GetProperty("recordId").GetGuid();
        var caseId = added.GetProperty("case").Id();
        var priced = await Http.JsonAsync(await w.DoctorClient.PutAsync($"/api/doctor/treatment-records/{recordId}/pricing", new { price = "1500.00" }));
        var line = priced.LastTreatment().GetProperty("ownPricing");
        await Http.JsonAsync(await w.DoctorClient.PutAsync($"/api/doctor/pricing-lines/{line.GetProperty("lineId").GetString()}/discount",
            new { discount = "100.00", expectedEntrySeq = line.GetProperty("entrySeq").GetInt32() }));
        await Http.JsonAsync(await w.DoctorClient.PutAsync($"/api/doctor/visits/{visitId}/cases/{caseId}/canal-measurements",
            new { canals = new[] { new { canalNumber = 1, lengthMm = "20.00" }, new { canalNumber = 2, lengthMm = "20.00" } } }));
        await Http.JsonAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visitId}/cases/{caseId}/steps/AccessCavity/complete"));

        var read = await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/visits/{visitId}"));
        var treatment = Assert.Single(read.GetProperty("treatments").EnumerateArray());
        Assert.Equal(["48"], treatment.GetProperty("case").GetProperty("teeth").EnumerateArray().Select(t => t.GetString()).ToArray());
        Assert.Equal("1500.00", treatment.GetProperty("ownPricing").GetProperty("price").GetString());
        Assert.Equal("100.00", treatment.GetProperty("ownPricing").GetProperty("discount").GetString());
        Assert.Equal(2, treatment.GetProperty("measurements").GetArrayLength());
        Assert.Equal("Completed", treatment.GetProperty("steps").EnumerateArray().Single(s => s.GetProperty("stepCode").GetString() == "AccessCavity")
            .GetProperty("status").GetString());

        // The Visit still finalizes as before.
        var finalized = await Http.JsonAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visitId}/finalize", null, read.Version()));
        Assert.Equal("Finalized", finalized.GetProperty("status").GetString());
    }

    [Fact] // Owner decision 2026-11-01: Post & Core is removed from the workflow; earlier Post & Core records stay readable
    public async Task Post_and_core_can_no_longer_be_created_but_history_reads_and_root_canal_and_filling_still_finalize()
    {
        using var w = await Task3.WorldAsync(fixture);
        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id);
        var visitId = visit.Id();
        var rootCanal = (await Task3.AddTreatmentAsync(w.DoctorClient, visitId, "RootCanal", ["16"])).LastTreatment();
        var caseId = rootCanal.GetProperty("case").Id();
        await Task3.AddTreatmentAsync(w.DoctorClient, visitId, "Filling", ["21"], new { filling_type = "GIC" });

        // No new Post & Core: the step is never created (or completed) through the API any more.
        await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visitId}/cases/{caseId}/steps/PostAndCore/complete"), HttpStatusCode.NotFound);
        var steps = (await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/visits/{visitId}"))).GetProperty("treatments").EnumerateArray()
            .Single(t => t.GetProperty("case").Id() == caseId).GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("stepCode").GetString()).ToArray();
        Assert.Equal(["AccessCavity", "MechanicalPreparation", "Obturation"], steps);

        // A Post & Core recorded before the decision is still read back unchanged (no data was removed), and cannot be acted on.
        var doctorId = visit.GetProperty("doctor").Id();
        await fixture.Database.ExecuteAsync($"""
            INSERT INTO clinical.treatment_steps (id, treatment_case_id, step_code, status, completed_at, completed_in_visit_id, completed_by_doctor_id)
            VALUES (gen_random_uuid(), '{caseId}', 'PostAndCore', 'Completed', now(), '{visitId}', '{doctorId}')
            """);
        var history = (await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/visits/{visitId}"))).GetProperty("treatments").EnumerateArray()
            .Single(t => t.GetProperty("case").Id() == caseId).GetProperty("steps").EnumerateArray().Single(s => s.GetProperty("stepCode").GetString() == "PostAndCore");
        Assert.Equal("Completed", history.GetProperty("status").GetString());
        await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visitId}/cases/{caseId}/steps/PostAndCore/complete"), HttpStatusCode.NotFound);

        // Root canal (steps + canals) and filling still save, and the Visit finalizes.
        await Http.JsonAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visitId}/cases/{caseId}/steps/AccessCavity/complete"));
        await Http.JsonAsync(await w.DoctorClient.PutAsync($"/api/doctor/visits/{visitId}/cases/{caseId}/canal-measurements",
            new { canals = new[] { new { canalNumber = 1, lengthMm = "20.00" } } }));
        var read = await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/visits/{visitId}"));
        Assert.Equal(["RootCanal", "Filling"], read.GetProperty("treatments").EnumerateArray()
            .Select(t => t.GetProperty("case").GetProperty("procedureCode").GetString()).ToArray());
        var finalized = await Http.JsonAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visitId}/finalize", null, read.Version()));
        Assert.Equal("Finalized", finalized.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Numbered_canals_save_and_read_back_with_the_working_length_only()
    {
        using var w = await Task3.WorldAsync(fixture);
        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id);
        var visitId = visit.Id();
        var caseId = (await Task3.AddTreatmentAsync(w.DoctorClient, visitId, "RootCanal", ["16"])).LastTreatment().GetProperty("case").Id();
        var url = $"/api/doctor/visits/{visitId}/cases/{caseId}/canal-measurements";

        var saved = await Http.JsonAsync(await w.DoctorClient.PutAsync(url, new
        {
            canals = new[] { new { canalNumber = 1, lengthMm = "20.00" }, new { canalNumber = 2, lengthMm = "19.50" }, new { canalNumber = 3, lengthMm = "20.50" } },
        }));
        var measurements = saved.LastTreatment().GetProperty("measurements").EnumerateArray().ToList();
        Assert.Equal([1, 2, 3], measurements.Select(m => m.GetProperty("canalNumber").GetInt32()).ToArray());
        Assert.Equal(["20.00", "19.50", "20.50"], measurements.Select(m => m.GetProperty("lengthMm").GetString()).ToArray());
        // The contract is canal number + working length (+ who / when): no anatomical name, no final file size.
        Assert.Equal(["canalNumber", "id", "lengthMm", "recordedAt", "recordedBy", "recordedInVisitId"],
            measurements[0].EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray());

        // Changing one canal later keeps the others: saved canals are history, never silently removed.
        var changed = await Http.JsonAsync(await w.DoctorClient.PutAsync(url, new { canals = new[] { new { canalNumber = 1, lengthMm = "21.00" } } }));
        var after = changed.LastTreatment().GetProperty("measurements").EnumerateArray().ToList();
        Assert.Equal([1, 2, 3], after.Select(m => m.GetProperty("canalNumber").GetInt32()).ToArray());
        Assert.Equal("21.00", after.Single(m => m.GetProperty("canalNumber").GetInt32() == 1).GetProperty("lengthMm").GetString());

        // Read back through the Visit.
        var read = await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/visits/{visitId}"));
        Assert.Equal(3, read.LastTreatment().GetProperty("measurements").GetArrayLength());

        // Five canals at most, each once, a positive length.
        foreach (var invalid in new object[]
        {
            new { canals = new[] { new { canalNumber = 6, lengthMm = "20.00" } } },
            new { canals = new[] { new { canalNumber = 4, lengthMm = "20.00" }, new { canalNumber = 4, lengthMm = "19.00" } } },
            new { canals = new[] { new { canalNumber = 4, lengthMm = "0" } } },
        })
        {
            var response = await w.DoctorClient.PutAsync(url, invalid);
            Assert.True(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity, response.StatusCode.ToString());
        }

        var five = await Http.JsonAsync(await w.DoctorClient.PutAsync(url, new
        {
            canals = new[] { new { canalNumber = 4, lengthMm = "18.00" }, new { canalNumber = 5, lengthMm = "18.50" } },
        }));
        Assert.Equal([1, 2, 3, 4, 5], five.LastTreatment().GetProperty("measurements").EnumerateArray().Select(m => m.GetProperty("canalNumber").GetInt32()).ToArray());
    }
}
