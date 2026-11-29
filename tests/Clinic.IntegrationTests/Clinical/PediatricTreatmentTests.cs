using System.Net;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.Clinical;

/// <summary>
/// «أطفال» treatments (Owner decision 2026-11-01): the Doctor sees English procedure names and no generic «الاسم» / «التفاصيل»; the stored
/// procedure codes are unchanged and a pediatric treatment saves with exactly what the form now sends.
/// </summary>
public sealed class PediatricTreatmentTests(ApiFixture fixture)
{
    [Fact]
    public async Task Pediatric_treatments_save_without_generic_details_and_keep_their_codes()
    {
        using var w = await Task3.WorldAsync(fixture);
        var visitId = (await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id)).Id();

        // The catalog codes the English labels map onto are still the stored ones.
        var catalog = await Http.JsonAsync(await w.DoctorClient.GetAsync("/api/doctor/procedure-types"));
        var pediatric = catalog.EnumerateArray().Where(t => t.GetProperty("code").GetString()!.StartsWith("Pediatric", StringComparison.Ordinal))
            .Select(t => t.GetProperty("code").GetString()).ToArray();
        Assert.Equal(["PediatricPulpotomy", "PediatricPulpectomy", "PediatricSpaceMaintainer", "PediatricStainlessSteelCrown", "PediatricExtraction",
            "PediatricZirconCrown", "PediatricOther"], pediatric);

        // Pulpotomy on baby tooth C (FDI 53): no details at all, then a price.
        var created = await Http.JsonAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visitId}/treatments",
            new { procedureCode = "PediatricPulpotomy", teeth = new[] { "53" }, area = (string?)null, details = (object?)null }), HttpStatusCode.Created);
        var pulpotomy = created.LastTreatment();
        Assert.Equal("PediatricPulpotomy", pulpotomy.GetProperty("case").GetProperty("procedureCode").GetString());
        Assert.Equal(["53"], pulpotomy.GetProperty("case").GetProperty("teeth").EnumerateArray().Select(t => t.GetString()).ToArray());
        var priced = await Http.JsonAsync(await w.DoctorClient.PutAsync($"/api/doctor/treatment-records/{pulpotomy.GetProperty("recordId").GetGuid()}/pricing",
            new { price = "600.00" }));
        Assert.Equal("600.00", priced.LastTreatment().GetProperty("ownPricing").GetProperty("price").GetString());

        // «Other» with only its required name (the generic optional «التفاصيل» is no longer sent).
        var other = await Http.JsonAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visitId}/treatments",
            new { procedureCode = "PediatricOther", teeth = new[] { "84" }, area = (string?)null, details = new { name = "Fluoride varnish" } }), HttpStatusCode.Created);
        Assert.Equal("Fluoride varnish", other.LastTreatment().GetProperty("case").GetProperty("details").GetProperty("name").GetString());

        var read = await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/visits/{visitId}"));
        Assert.Equal(2, read.GetProperty("treatments").GetArrayLength());
    }
}
