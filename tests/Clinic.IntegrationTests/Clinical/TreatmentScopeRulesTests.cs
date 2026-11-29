using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Finance;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.Clinical;

/// <summary>
/// Owner decisions 2026-11-13 on the Doctor's treatment form, enforced by the server: Fixed and Removable Prosthetics on teeth only,
/// cleaning and cosmetic procedures on the whole mouth, Orthodontics with any combination of upper arch / lower arch / appliance in
/// one case, and an explicitly entered internal cost wherever the procedure has one.
/// </summary>
public sealed class TreatmentScopeRulesTests(ApiFixture fixture)
{
    private static Task<HttpResponseMessage> AddAsync(Task3World w, Guid visitId, string code, string[]? teeth, string? area, object? details) =>
        w.DoctorClient.PostAsync($"/api/doctor/visits/{visitId}/treatments", new { procedureCode = code, teeth, area, details });

    private static JsonElement Case(JsonElement visit, Guid recordId) =>
        visit.GetProperty("treatments").EnumerateArray().Single(t => t.GetProperty("recordId").GetGuid() == recordId).GetProperty("case");

    private static string[] Teeth(JsonElement caseElement) => caseElement.GetProperty("teeth").EnumerateArray().Select(t => t.GetString()!).ToArray();

    // ---------- Fixed / Removable Prosthetics: teeth only ----------

    [Theory] // 8–11: no area selector exists server-side either; at least one tooth; several teeth accepted
    [InlineData("FixedProsthetics")]
    [InlineData("RemovableProsthetics")]
    public async Task Prosthetics_are_recorded_on_teeth_only(string code)
    {
        using var w = await Task3.WorldAsync(fixture);
        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id);
        object details = code == "FixedProsthetics" ? new { material = "Zirconia" } : new { type = "Partial", material = "FlexibleAcrylic" };

        // No tooth: refused, with or without an area (an area is never a substitute for a tooth any more).
        Assert.Equal("catalog.option_invalid", (await Http.ProblemAsync(await AddAsync(w, visit.Id(), code, null, null, details), HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Equal("catalog.option_invalid", (await Http.ProblemAsync(await AddAsync(w, visit.Id(), code, [], null, details), HttpStatusCode.UnprocessableEntity)).Code());
        foreach (var area in new[] { "الفم كامل", "الفك العلوي", "الفك السفلي", "الربع العلوي الأيمن" })
        {
            Assert.Equal("catalog.option_invalid",
                (await Http.ProblemAsync(await AddAsync(w, visit.Id(), code, null, area, details), HttpStatusCode.UnprocessableEntity)).Code());
            // Teeth together with an area are refused too: the area member is gone for these procedures.
            Assert.Equal("catalog.option_invalid",
                (await Http.ProblemAsync(await AddAsync(w, visit.Id(), code, ["16"], area, details), HttpStatusCode.UnprocessableEntity)).Code());
        }

        // One tooth, and several teeth across quadrants (the same label «6» in two quadrants is two different stored teeth).
        var one = (await Http.JsonAsync(await AddAsync(w, visit.Id(), code, ["11"], null, details), HttpStatusCode.Created)).LastTreatment();
        var many = (await Http.JsonAsync(await AddAsync(w, visit.Id(), code, ["16", "26", "36", "46"], null, details), HttpStatusCode.Created)).LastTreatment();
        var read = await Task3.GetVisitAsync(w.DoctorClient, visit.Id());
        Assert.Equal(["11"], Teeth(Case(read, one.GetProperty("recordId").GetGuid())));
        Assert.Equal(["16", "26", "36", "46"], Teeth(Case(read, many.GetProperty("recordId").GetGuid())));
        Assert.Equal(JsonValueKind.Null, Case(read, many.GetProperty("recordId").GetGuid()).GetProperty("area").ValueKind);
        // Nothing was created by the refused attempts.
        Assert.Equal(2, read.GetProperty("treatments").GetArrayLength());
    }

    [Fact] // 13, 14: exactly the two existing removable materials; their stored codes are unchanged
    public async Task Removable_materials_keep_their_stored_codes()
    {
        using var w = await Task3.WorldAsync(fixture);
        var catalog = await Http.JsonAsync(await w.DoctorClient.GetAsync("/api/doctor/procedure-types"));
        var removable = catalog.EnumerateArray().Single(t => t.GetProperty("code").GetString() == "RemovableProsthetics").GetProperty("optionDefinition");
        Assert.Equal("required", removable.GetProperty("teeth").GetString());
        Assert.Equal("none", removable.GetProperty("area").GetString());
        var material = removable.GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("name").GetString() == "material");
        Assert.Equal(["FlexibleAcrylic", "StandardAcrylic"], material.GetProperty("values").EnumerateArray().Select(v => v.GetString()!).ToArray());

        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id);
        foreach (var code in new[] { "FlexibleAcrylic", "StandardAcrylic" })
        {
            var added = (await Http.JsonAsync(await AddAsync(w, visit.Id(), "RemovableProsthetics", ["45"], null, new { type = "Partial", material = code }),
                HttpStatusCode.Created)).LastTreatment();
            Assert.Equal(code, added.GetProperty("case").GetProperty("details").GetProperty("material").GetString());
        }

        // No new material type exists.
        await Http.ProblemAsync(await AddAsync(w, visit.Id(), "RemovableProsthetics", ["45"], null, new { type = "Partial", material = "Flexible" }),
            HttpStatusCode.UnprocessableEntity);
    }

    [Fact] // 12: a case recorded on an area before the rule changed is still read back as it was stored
    public async Task Area_based_prosthetic_history_stays_readable()
    {
        using var w = await Task3.WorldAsync(fixture);
        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id);
        var caseId = Guid.CreateVersion7();
        // What an earlier version stored: a removable prosthesis on «الفك العلوي» with no tooth.
        await fixture.Database.ExecuteAsync($"""
            INSERT INTO clinical.treatment_cases (id, patient_id, procedure_type_id, started_by_doctor_id, status, teeth, area, details, lab_model_snapshot, started_at)
            SELECT '{caseId}', '{w.Patient.Id}', t.id, '{w.Doctor.StaffId}', 'Active', '{"{}"}', 'الفك العلوي',
                   '{"{"}"type":"Complete","material":"StandardAcrylic"{"}"}', t.lab_model, now()
              FROM clinical.procedure_types t WHERE t.code = 'RemovableProsthetics';
            INSERT INTO clinical.treatment_records (id, visit_id, treatment_case_id, patient_id, doctor_id, created_at)
            VALUES ('{Guid.CreateVersion7()}', '{visit.Id()}', '{caseId}', '{w.Patient.Id}', '{w.Doctor.StaffId}', now());
            """);

        var read = await Task3.GetVisitAsync(w.DoctorClient, visit.Id());
        var historical = read.GetProperty("treatments").EnumerateArray().Single().GetProperty("case");
        Assert.Equal(caseId, historical.Id());
        Assert.Empty(Teeth(historical));
        Assert.Equal("الفك العلوي", historical.GetProperty("area").GetString());
        Assert.Equal("StandardAcrylic", historical.GetProperty("details").GetProperty("material").GetString());
        // The patient's case list reads it too.
        var cases = await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/patients/{w.Patient.Id}/treatment-cases"));
        Assert.Contains(cases.EnumerateArray(), c => c.Id() == caseId && c.GetProperty("area").GetString() == "الفك العلوي");
    }

    // ---------- Cleaning and cosmetic: the whole mouth ----------

    [Fact] // 24–28: no tooth and no area is chosen; the whole mouth is stored; every existing procedure works and finalizes
    public async Task Cleaning_is_recorded_on_the_whole_mouth_without_a_tooth_or_area()
    {
        using var w = await Task3.WorldAsync(fixture);
        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id);
        (string Code, object? Details)[] procedures =
        [
            ("ScalingCleaning", null), ("DeepCleaning", null), ("Polishing", null),
            ("LaserBleaching", new { quality = "Basic" }), ("LaserBleaching", new { quality = "HighQuality" }),
        ];
        foreach (var (code, details) in procedures)
        {
            var added = (await Http.JsonAsync(await AddAsync(w, visit.Id(), code, null, null, details), HttpStatusCode.Created)).LastTreatment();
            var stored = added.GetProperty("case");
            Assert.Empty(Teeth(stored)); // no fabricated tooth
            Assert.Equal("الفم كامل", stored.GetProperty("area").GetString());
            await Task3.PriceAsync(w.DoctorClient, added.GetProperty("recordId").GetGuid(), "400.00");
        }

        // A tooth or a partial area is refused: the scope is not a choice.
        await Http.ProblemAsync(await AddAsync(w, visit.Id(), "ScalingCleaning", ["16"], null, null), HttpStatusCode.UnprocessableEntity);
        await Http.ProblemAsync(await AddAsync(w, visit.Id(), "Polishing", null, "الفك العلوي", null), HttpStatusCode.UnprocessableEntity);
        await Http.ProblemAsync(await AddAsync(w, visit.Id(), "LaserBleaching", null, null, null), HttpStatusCode.UnprocessableEntity); // quality still required
        // The whole mouth sent explicitly is the same thing.
        await Http.ExpectAsync(await AddAsync(w, visit.Id(), "DeepCleaning", null, "الفم كامل", null), HttpStatusCode.Created);

        var finalized = await Task3.FinalizeAsync(w.DoctorClient, visit.Id());
        Assert.Equal("Finalized", finalized.GetProperty("status").GetString());
        // One charge per priced work item, each exactly its price: nothing duplicated by the scope rule.
        var charges = (await Task4.BalanceAsync(w.SalesClient, w.Patient.Id)).GetProperty("charges").EnumerateArray().ToList();
        Assert.Equal(procedures.Length, charges.Count);
        Assert.All(charges, c => Assert.Equal(400m, c.Money("billed")));
    }

    // ---------- Orthodontics: true multi-select, one case ----------

    public static TheoryData<string[], string?> OrthoSelections => new()
    {
        { ["UpperArch"], null },
        { ["LowerArch"], null },
        { ["Appliance"], "جهاز متحرك" },
        { ["UpperArch", "LowerArch"], null },
        { ["UpperArch", "Appliance"], "Twin Block" },
        { ["LowerArch", "Appliance"], "Twin Block" },
        { ["UpperArch", "LowerArch", "Appliance"], "Twin Block" },
        { ["Appliance", "UpperArch"], "Twin Block" }, // any order is stored in catalog order
    };

    [Theory] // 29–32, 34–35, 37–38: every combination persists and reads back; one case, one charge, one schedule
    [MemberData(nameof(OrthoSelections))]
    public async Task Orthodontics_selection_persists_as_one_case(string[] areas, string? appliance)
    {
        using var w = await Task3.WorldAsync(fixture);
        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id);
        var expected = new[] { "UpperArch", "LowerArch", "Appliance" }.Where(areas.Contains).ToArray();

        var created = await Http.JsonAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visit.Id()}/orthodontic-cases",
            new { areas, applianceType = appliance, grossTotalPrice = "20000.00", depositAmount = "5000.00", numberOfMonths = 5 }), HttpStatusCode.Created);
        var caseId = created.GetProperty("treatmentCaseId").GetGuid();
        Assert.Equal(expected, created.GetProperty("areas").EnumerateArray().Select(a => a.GetString()!).ToArray());
        Assert.Equal(expected[0], created.GetProperty("area").GetString());

        // Read-back by the Doctor: the same selection, on ONE treatment of the Visit with ONE work item.
        var read = await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/orthodontic-cases/{caseId}"));
        Assert.Equal(expected, read.GetProperty("areas").EnumerateArray().Select(a => a.GetString()!).ToArray());
        Assert.Equal(expected.Contains("Appliance") ? appliance : null, read.GetProperty("applianceType").GetString());
        var treatments = (await Task3.GetVisitAsync(w.DoctorClient, visit.Id())).GetProperty("treatments").EnumerateArray().ToList();
        var only = Assert.Single(treatments);
        Assert.Equal(caseId, only.GetProperty("case").Id());
        Assert.Equal(string.Join(',', expected), only.GetProperty("case").GetProperty("details").GetProperty("areas").GetString());
        Assert.Equal(20000m, only.GetProperty("ownPricing").Money("price"));

        // After finalization: one charge of the one total and one installment schedule (Deposit + Σ installments = total).
        await Task3.FinalizeAsync(w.DoctorClient, visit.Id());
        var charges = (await Task4.BalanceAsync(w.SalesClient, w.Patient.Id)).GetProperty("charges").EnumerateArray().ToList();
        Assert.Equal(20000m, Assert.Single(charges).Money("billed"));
        var view = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/orthodontic-cases/{caseId}"));
        Assert.Equal(expected, view.GetProperty("areas").EnumerateArray().Select(a => a.GetString()!).ToArray());
        var installments = view.GetProperty("installments").EnumerateArray().ToList();
        Assert.Equal(5, installments.Count);
        Assert.Equal(15000m, installments.Sum(i => i.Money("amount")));
        Assert.Equal("1|1|1", (await fixture.Database.ColumnAsync($"""
            SELECT (SELECT count(*) FROM clinical.treatment_cases WHERE patient_id = '{w.Patient.Id}') || '|' ||
                   (SELECT count(*) FROM orthodontics.ortho_cases o JOIN clinical.treatment_cases c ON c.id = o.treatment_case_id WHERE c.patient_id = '{w.Patient.Id}') || '|' ||
                   (SELECT count(*) FROM finance.patient_charges WHERE patient_id = '{w.Patient.Id}')
            """)).Single());
    }

    [Fact] // 33, 36: at least one option; unknown or repeated options refused; the earlier single-area request still works
    public async Task Orthodontics_requires_a_valid_selection_and_stays_compatible_with_one_option()
    {
        using var w = await Task3.WorldAsync(fixture);
        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id);
        Task<HttpResponseMessage> Post(object body) => w.DoctorClient.PostAsync($"/api/doctor/visits/{visit.Id()}/orthodontic-cases", body);

        foreach (var invalid in new object[]
                 {
                     new { areas = Array.Empty<string>(), applianceType = (string?)null, grossTotalPrice = "20000.00", depositAmount = "5000.00", numberOfMonths = 5 },
                     new { applianceType = (string?)null, grossTotalPrice = "20000.00", depositAmount = "5000.00", numberOfMonths = 5 },
                     new { areas = new[] { "UpperArch", "UpperArch" }, applianceType = (string?)null, grossTotalPrice = "20000.00", depositAmount = "5000.00", numberOfMonths = 5 },
                     new { areas = new[] { "UpperArch", "Tongue" }, applianceType = (string?)null, grossTotalPrice = "20000.00", depositAmount = "5000.00", numberOfMonths = 5 },
                 })
        {
            var problem = await Http.ProblemAsync(await Post(invalid), HttpStatusCode.BadRequest);
            Assert.Contains("invalid", problem.FieldCodes("areas"));
        }

        // The appliance needs its type, and a type without the appliance is refused (the existing rule, now on the selection).
        await Http.ProblemAsync(await Post(new { areas = new[] { "UpperArch", "Appliance" }, applianceType = (string?)null, grossTotalPrice = "20000.00", depositAmount = "5000.00", numberOfMonths = 5 }),
            HttpStatusCode.UnprocessableEntity);
        await Http.ProblemAsync(await Post(new { areas = new[] { "UpperArch", "LowerArch" }, applianceType = "Twin Block", grossTotalPrice = "20000.00", depositAmount = "5000.00", numberOfMonths = 5 }),
            HttpStatusCode.UnprocessableEntity);
        Assert.Equal(0, (await Task3.GetVisitAsync(w.DoctorClient, visit.Id())).GetProperty("treatments").GetArrayLength());

        // An earlier client that sends the single «area» creates the same one-option case.
        var legacy = await Http.JsonAsync(await Post(new { area = "LowerArch", applianceType = (string?)null, grossTotalPrice = "12000.00", depositAmount = "2000.00", numberOfMonths = 4 }),
            HttpStatusCode.Created);
        Assert.Equal(["LowerArch"], legacy.GetProperty("areas").EnumerateArray().Select(a => a.GetString()!).ToArray());
        Assert.Equal("LowerArch", legacy.GetProperty("area").GetString());
    }

    [Fact] // 36: a case stored before the selection existed (one area, details {"area": …}) is read back as that one option
    public async Task One_option_orthodontic_history_reads_back_unchanged()
    {
        using var w = await Task3.WorldAsync(fixture);
        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id);
        var created = await Http.JsonAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visit.Id()}/orthodontic-cases",
            new { area = "UpperArch", applianceType = (string?)null, grossTotalPrice = "9000.00", depositAmount = "1000.00", numberOfMonths = 4 }), HttpStatusCode.Created);
        var caseId = created.GetProperty("treatmentCaseId").GetGuid();
        // Put the clinical details back into the earlier shape, exactly as the migration left existing rows (it never rewrites details).
        await fixture.Database.ExecuteAsync($"""
            UPDATE clinical.treatment_cases SET details = '{"{"}"area":"UpperArch"{"}"}' WHERE id = '{caseId}'
            """);

        var read = await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/orthodontic-cases/{caseId}"));
        Assert.Equal(["UpperArch"], read.GetProperty("areas").EnumerateArray().Select(a => a.GetString()!).ToArray());
        var stored = (await Task3.GetVisitAsync(w.DoctorClient, visit.Id())).LastTreatment().GetProperty("case").GetProperty("details");
        Assert.Equal("UpperArch", stored.GetProperty("area").GetString());
        await Task3.FinalizeAsync(w.DoctorClient, visit.Id());
        Assert.Equal(4, (await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/orthodontic-cases/{caseId}"))).GetProperty("installments").GetArrayLength());
    }

    // ---------- The internal cost is entered explicitly ----------

    [Theory] // 16, 22, 23: Implant, Fixed and Removable Prosthetics — no cost, no finalization; an explicit 0 is a real answer
    [InlineData("Implant", "0.00")]
    [InlineData("Implant", "3500.00")]
    [InlineData("FixedProsthetics", "0.00")]
    [InlineData("FixedProsthetics", "900.00")]
    [InlineData("RemovableProsthetics", "0.00")]
    [InlineData("RemovableProsthetics", "1750.00")]
    public async Task Cost_bearing_treatment_cannot_be_finalized_until_its_cost_is_entered(string code, string cost)
    {
        using var w = await Task3.WorldAsync(fixture);
        await Task4.SetLabPercentageAsync(w.Manager, "20.00");
        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id);
        object? details = code switch
        {
            "FixedProsthetics" => new { material = "Emax" },
            "RemovableProsthetics" => new { type = "Partial", material = "StandardAcrylic" },
            _ => null,
        };
        var added = (await Task3.AddTreatmentAsync(w.DoctorClient, visit.Id(), code, ["36"], details)).LastTreatment();
        var caseId = added.GetProperty("case").Id();
        await Task3.PriceAsync(w.DoctorClient, added.GetProperty("recordId").GetGuid(), "8000.00");

        // Not entered is not zero: the cost reads as missing and the Visit cannot be finalized.
        var lab = await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/fixed-lab/{caseId}"));
        Assert.False(lab.GetProperty("entered").GetBoolean());
        Assert.Equal(JsonValueKind.Null, lab.GetProperty("currentAmount").ValueKind);
        var current = await Task3.GetVisitAsync(w.DoctorClient, visit.Id());
        Assert.Equal("fixed_lab.initial_required",
            (await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visit.Id()}/finalize", null, current.Version()), HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Equal("InProgress", (await Task3.GetVisitAsync(w.DoctorClient, visit.Id())).GetProperty("status").GetString());
        Assert.Equal(0, (await Task4.BalanceAsync(w.SalesClient, w.Patient.Id)).GetProperty("charges").GetArrayLength());

        // A missing, empty or malformed amount is refused by the cost route itself — never read as zero; nothing is stored. Owner decision
        // An Implant's cost is its three parts (Owner decision 2026-11-27: Crown / Abutment / Screw), so the first missing field is Crown.
        var field = code == "Implant" ? "crownAmount" : "amount";
        Assert.Contains("required", (await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/fixed-lab/{caseId}", new { }), HttpStatusCode.BadRequest)).FieldCodes(field));
        Assert.Contains("required", (await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/fixed-lab/{caseId}", new { amount = (string?)null }), HttpStatusCode.BadRequest))
            .FieldCodes(field));
        await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/fixed-lab/{caseId}", new { amount = "-1.00" }), HttpStatusCode.BadRequest);
        Assert.False((await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/fixed-lab/{caseId}"))).GetProperty("entered").GetBoolean());

        // Entered explicitly (0 included): stored once, finalization passes, exactly one charge of the patient price.
        object body = code == "Implant" ? new { crownAmount = cost, abutmentAmount = "0", screwAmount = "0" } : new { amount = cost };
        await Http.ExpectAsync(await w.DoctorClient.PostAsync($"/api/doctor/fixed-lab/{caseId}", body), HttpStatusCode.Created);
        var entered = await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/fixed-lab/{caseId}"));
        Assert.True(entered.GetProperty("entered").GetBoolean());
        Assert.Equal(decimal.Parse(cost, System.Globalization.CultureInfo.InvariantCulture), entered.Money("currentAmount"));
        Assert.Equal("fixed_lab.already_exists",
            (await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/fixed-lab/{caseId}", new { amount = "1.00" }), HttpStatusCode.Conflict)).Code());
        await Task3.FinalizeAsync(w.DoctorClient, visit.Id());
        var charges = (await Task4.BalanceAsync(w.SalesClient, w.Patient.Id)).GetProperty("charges").EnumerateArray().ToList();
        Assert.Equal(8000m, Assert.Single(charges).Money("billed")); // the cost is never added to what the patient pays

        // Reception never sees the cost; the Manager does.
        var salesBalance = await (await w.SalesClient.GetAsync($"/api/sales/patients/{w.Patient.Id}/balance")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("fixedLab", salesBalance, StringComparison.OrdinalIgnoreCase);
        await Http.ProblemAsync(await w.SalesClient.GetAsync($"/api/doctor/fixed-lab/{caseId}"), HttpStatusCode.Forbidden);
    }

    [Fact] // a treatment without a cost field is never blocked by the cost rule
    public async Task Treatments_without_a_cost_finalize_without_one()
    {
        using var w = await Task3.WorldAsync(fixture);
        var (visitId, _, _) = await Task3.PricedVisitAsync(fixture, w);
        Assert.Equal("Finalized", (await Task3.FinalizeAsync(w.DoctorClient, visitId)).GetProperty("status").GetString());
    }
}
