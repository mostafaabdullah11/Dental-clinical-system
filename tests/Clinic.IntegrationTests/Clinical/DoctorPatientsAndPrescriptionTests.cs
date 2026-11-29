using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.Clinical;

/// <summary>
/// The Doctor's Patients page (recent patients, paged) and the structured prescription builder with its custom fallback
/// (Owner decision 2026-11-01): Doctor-safe payloads, server-side authorization, catalog validation and read-back.
/// </summary>
public sealed class DoctorPatientsAndPrescriptionTests(ApiFixture fixture)
{
    private static readonly string[] ForbiddenMembers =
        ["\"phone", "\"whatsapp", "\"email", "\"address", "\"crmNotes", "\"originalSales", "\"patientSource", "\"salesNotes", "\"price", "\"collected", "\"commission"];

    [Fact] // recent patients: newest first, 10 by default, «عرض المزيد» pages, only the Doctor's own patients, Doctor-safe
    public async Task Recent_patients_are_paged_newest_first_and_doctor_safe()
    {
        using var w = await Task3.WorldAsync(fixture);
        var other = await fixture.CreateDoctorAsync(w.Manager);
        using var otherClient = await fixture.LoginAsync(other.UserName);
        var seen = new List<Guid> { w.Patient.Id };
        try
        {
            var first = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id);
            await Task3.AddTreatmentAsync(w.DoctorClient, first.Id(), "Filling", ["16"], new { filling_type = "GIC" });
            for (var i = 0; i < 11; i++)
            {
                fixture.Factory.Clock.Advance(TimeSpan.FromMinutes(5));
                var patient = await PatientFixtures.RegisterAsync(w.SalesClient, "010" + Random.Shared.Next(10_000_000, 99_999_999), $"مريض حديث {i} {Guid.NewGuid():N}"[..20]);
                seen.Add(patient.Id);
                await Task3.StartVisitAsync(w.DoctorClient, patient.Id);
            }

            var page1 = await Http.JsonAsync(await w.DoctorClient.GetAsync("/api/doctor/patients/recent"));
            Assert.Equal(12, page1.GetProperty("totalCount").GetInt32());
            Assert.Equal(10, page1.GetProperty("pageSize").GetInt32());
            var items = page1.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(10, items.Count);
            var times = items.Select(i => i.GetProperty("lastVisitAt").GetDateTimeOffset()).ToList();
            Assert.Equal(times.OrderByDescending(t => t), times); // newest first
            Assert.Equal(seen[^1], items[0].Id());

            var page2 = await Http.JsonAsync(await w.DoctorClient.GetAsync("/api/doctor/patients/recent?page=2&pageSize=10"));
            var rest = page2.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(2, rest.Count);
            var oldest = rest.Single(i => i.Id() == w.Patient.Id);
            Assert.Equal(["حشو"], oldest.GetProperty("lastTreatments").EnumerateArray().Select(t => t.GetString()).ToArray());
            Assert.Equal(1, oldest.GetProperty("visitCount").GetInt32());
            Assert.Equal(12, items.Concat(rest).Select(i => i.Id()).Distinct().Count());

            foreach (var raw in new[] { page1.GetRawText(), page2.GetRawText() })
            {
                Assert.DoesNotContain(w.PatientPhone, raw);
                Assert.All(ForbiddenMembers, m => Assert.DoesNotContain(m, raw, StringComparison.OrdinalIgnoreCase));
            }

            // Another Doctor's list is their own (empty here); Sales and the Manager have no Doctor list.
            Assert.Equal(0, (await Http.JsonAsync(await otherClient.GetAsync("/api/doctor/patients/recent"))).GetProperty("totalCount").GetInt32());
            await Http.ProblemAsync(await w.SalesClient.GetAsync("/api/doctor/patients/recent"), HttpStatusCode.Forbidden);
            await Http.ProblemAsync(await w.DoctorClient.GetAsync("/api/doctor/patients/recent?pageSize=51"), HttpStatusCode.BadRequest);
            await Http.ProblemAsync(await w.DoctorClient.GetAsync("/api/doctor/patients/recent?page=0"), HttpStatusCode.BadRequest);
        }
        finally
        {
            fixture.Factory.Clock.Reset();
        }
    }

    [Fact] // the catalog is the Doctor's prescribing aid: companies, products, forms, strengths and ready choices; Sales has none
    public async Task Prescription_catalog_is_structured_and_doctor_only()
    {
        using var w = await Task3.WorldAsync(fixture);
        var catalog = await Http.JsonAsync(await w.DoctorClient.GetAsync("/api/doctor/prescription-catalog"));
        var products = catalog.GetProperty("products").EnumerateArray().ToList();
        Assert.True(products.Count >= 15);
        var augmentin = products.Single(p => p.GetProperty("code").GetString() == "augmentin-tab");
        Assert.Equal("GSK", augmentin.GetProperty("manufacturer").GetString());
        Assert.Equal("Tablet", augmentin.GetProperty("form").GetString());
        Assert.Equal(["Augmentin 625 mg", "Augmentin 1 g"], augmentin.GetProperty("variants").EnumerateArray().Select(v => v.GetProperty("displayName").GetString()).ToArray());
        foreach (var category in new[] { "analgesic", "antibiotic", "mouthwash", "topical", "antifungal", "postop" })
        {
            Assert.Contains(products, p => p.GetProperty("category").GetString() == category);
        }

        Assert.Contains(products, p => p.GetProperty("pediatric").GetBoolean());
        var choices = catalog.GetProperty("choices");
        Assert.Superset(new HashSet<string?> { "مرة يومياً", "مرتين يومياً", "3 مرات يومياً", "4 مرات يومياً", "كل 8 ساعات", "عند اللزوم" },
            choices.GetProperty("frequencies").EnumerateArray().Select(f => f.GetString()).ToHashSet());

        // Instructions suit the form: a rinse is never «بعد الأكل» by default, a tablet is never «استعمال موضعي».
        var byForm = choices.GetProperty("instructionsByForm");
        Strings(byForm, "Tablet", out var tablet);
        Strings(byForm, "Mouthwash", out var rinse);
        Strings(byForm, "Gel", out var gel);
        Assert.Superset(new HashSet<string> { "بعد الأكل", "قبل الأكل", "مع الأكل", "عند اللزوم" }, tablet.ToHashSet());
        Assert.DoesNotContain("استعمال موضعي", tablet);
        Assert.Contains("مضمضة", rinse);
        Assert.DoesNotContain("بعد الأكل", rinse);
        Assert.Contains("استعمال موضعي", gel);
        foreach (var form in products.Select(p => p.GetProperty("form").GetString()!).Distinct())
        {
            Assert.True(byForm.TryGetProperty(form, out _), $"instructions for {form}");
            Assert.True(choices.GetProperty("dosesByForm").TryGetProperty(form, out _), $"amounts for {form}");
        }
        Assert.Equal(products.Count, products.Select(p => p.GetProperty("code").GetString()).Distinct().Count());
        await Http.ProblemAsync(await w.SalesClient.GetAsync("/api/doctor/prescription-catalog"), HttpStatusCode.Forbidden);
    }

    private static void Strings(JsonElement map, string key, out List<string> values) =>
        values = map.GetProperty(key).EnumerateArray().Select(v => v.GetString()!).ToList();

    [Fact] // a structured item keeps its catalog code, the custom fallback is flagged, both read back and print Doctor-safe
    public async Task Structured_and_custom_prescription_items_are_saved_and_read_back()
    {
        using var w = await Task3.WorldAsync(fixture);
        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id);
        var created = await Http.JsonAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visit.Id()}/prescriptions", new
        {
            generalNotes = "بعد الخلع",
            items = new object[]
            {
                new { id = (Guid?)null, medicationName = "Augmentin 1 g", dosage = "قرص واحد", frequency = "كل 12 ساعة", duration = "7 أيام",
                    instructions = "بعد الأكل", catalogCode = "augmentin-tab" },
                new { id = (Guid?)null, medicationName = "Hexitol 0.125%", dosage = "15 مل", frequency = "مرتان يومياً", duration = "7 أيام",
                    instructions = "مضمضة لمدة 30 ثانية دون بلع", catalogCode = "hexitol-mw" },
                new { id = (Guid?)null, medicationName = "دواء محلي 250 mg — أقراص", dosage = "قرص واحد", frequency = "مرتان يومياً", duration = "5 أيام",
                    instructions = (string?)null, catalogCode = (string?)null },
            },
        }), HttpStatusCode.Created);

        var items = created.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(["augmentin-tab", "hexitol-mw", null], items.Select(i => i.GetProperty("catalogCode").GetString()).ToArray());
        Assert.Equal([false, false, true], items.Select(i => i.GetProperty("isCustom").GetBoolean()).ToArray());

        var read = (await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/patients/{w.Patient.Id}/prescriptions"))).EnumerateArray().Single();
        Assert.Equal("Augmentin 1 g", read.GetProperty("items")[0].GetProperty("medicationName").GetString());
        Assert.True(read.GetProperty("items")[2].GetProperty("isCustom").GetBoolean());

        // Editing while the Visit is open keeps the codes of the kept items; a custom item can be replaced by a catalog one.
        var updated = await Http.JsonAsync(await w.DoctorClient.PutAsync($"/api/doctor/prescriptions/{created.Id()}", new
        {
            generalNotes = "بعد الخلع",
            items = new object[]
            {
                new { id = items[0].Id(), medicationName = "Augmentin 1 g", dosage = "قرص واحد", frequency = "كل 12 ساعة", duration = "5 أيام", instructions = "بعد الأكل",
                    catalogCode = "augmentin-tab" },
                new { id = (Guid?)null, medicationName = "Brufen 400 mg", dosage = "قرص واحد", frequency = "3 مرات يومياً", duration = "3 أيام", instructions = "بعد الأكل",
                    catalogCode = "brufen-tab" },
            },
        }, created.Version()));
        Assert.Equal(["augmentin-tab", "brufen-tab"], updated.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("catalogCode").GetString()).ToArray());

        // The print model carries the medicines, never contact data.
        var print = await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/prescriptions/{created.Id()}/print"));
        Assert.Contains("Brufen 400 mg", print.GetRawText());
        Assert.DoesNotContain(w.PatientPhone, print.GetRawText());

        // Sales never reads medication details.
        await Http.ProblemAsync(await w.SalesClient.GetAsync($"/api/doctor/patients/{w.Patient.Id}/prescriptions"), HttpStatusCode.Forbidden);
        Assert.DoesNotContain("Augmentin", (await (await w.SalesClient.GetAsync($"/api/sales/patients/{w.Patient.Id}/timeline")).Content.ReadAsStringAsync()));
    }

    [Fact] // «إضافة علاج غير موجود» (Owner decision 2026-11-01): a reusable clinic medicine with its category, saved once, prescribers only
    public async Task A_local_medicine_is_saved_once_reused_by_every_prescriber_and_validated()
    {
        using var w = await Task3.WorldAsync(fixture);
        var other = await fixture.CreateDoctorAsync(w.Manager);
        using var otherClient = await fixture.LoginAsync(other.UserName);
        const string url = "/api/doctor/prescription-catalog/medicines";
        var name = $"Tantum Verde {Guid.NewGuid():N}"[..22];
        var created = await Http.JsonAsync(await w.DoctorClient.PostAsync(url,
            new { category = "mouthwash", name = $"  {name.Replace(" ", "   ", StringComparison.Ordinal)} ", form = "Mouthwash", strength = "0.15%" }),
            HttpStatusCode.Created);
        var code = created.GetProperty("code").GetString()!;
        var display = $"{name} 0.15%";
        Assert.StartsWith("local:", code, StringComparison.Ordinal);
        Assert.True(created.GetProperty("local").GetBoolean());
        Assert.Equal(name, created.GetProperty("brand").GetString()); // trimmed and single-spaced
        Assert.Equal(display, created.GetProperty("variants")[0].GetProperty("displayName").GetString());
        Assert.Equal(string.Empty, created.GetProperty("manufacturer").GetString()); // no company in the Doctor's catalog

        // It is part of the catalog for every prescriber afterwards, filed under its category, beside the built-in medicines.
        var catalog = await Http.JsonAsync(await otherClient.GetAsync("/api/doctor/prescription-catalog"));
        var products = catalog.GetProperty("products").EnumerateArray().ToList();
        var listed = products.Single(p => p.GetProperty("code").GetString() == code);
        Assert.Equal("mouthwash", listed.GetProperty("category").GetString());
        Assert.Equal("Mouthwash", listed.GetProperty("form").GetString());
        Assert.Contains(products, p => p.GetProperty("code").GetString() == "augmentin-tab" && !p.GetProperty("local").GetBoolean());

        // Duplicates are refused: the same medicine with other spacing / case / category, and a built-in medicine.
        foreach (var duplicate in new object[]
        {
            new { category = "postop", name = name.ToUpperInvariant(), form = "Mouthwash", strength = "0.15 %" },
            new { category = "antibiotic", name = "augmentin", form = "Tablet", strength = "1g" },
        })
        {
            Assert.Equal("prescription.medicine_exists", (await Http.ProblemAsync(await otherClient.PostAsync(url, duplicate), HttpStatusCode.Conflict)).Code());
        }

        // The same name in another form is another medicine; «أدوية الأطفال» is a valid category for a clinic medicine.
        var gel = await Http.JsonAsync(await otherClient.PostAsync(url, new { category = "pediatric", name, form = "Gel", strength = "0.15%" }), HttpStatusCode.Created);
        Assert.True(gel.GetProperty("pediatric").GetBoolean());

        foreach (var invalid in new object[]
        {
            new { category = "vitamins", name, form = "Tablet", strength = "1 g" },
            new { category = "analgesic", name, form = "Injection", strength = "1 g" },
            new { category = "analgesic", name = " ", form = "Tablet", strength = "1 g" },
            new { category = "analgesic", name, form = "Tablet", strength = "" },
        })
        {
            await Http.ProblemAsync(await w.DoctorClient.PostAsync(url, invalid), HttpStatusCode.BadRequest);
        }

        // Prescribed like any catalog medicine and read back with its code (not a custom line).
        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id);
        object Item(string medicationName, string? catalogCode) => new
        {
            id = (Guid?)null, medicationName, dosage = "15 مل", frequency = "مرتين يومياً", duration = "7 أيام", instructions = "مضمضة", catalogCode,
        };
        foreach (var (wrongName, wrongCode) in new[] { (display + " x", code), (display, "local:" + Guid.NewGuid().ToString("N")), (display, "local:not-a-guid") })
        {
            var refused = await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visit.Id()}/prescriptions",
                new { generalNotes = (string?)null, items = new[] { Item(wrongName, wrongCode) } }), HttpStatusCode.UnprocessableEntity);
            Assert.Equal("prescription.catalog_item_invalid", refused.Code());
        }

        var rx = await Http.JsonAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visit.Id()}/prescriptions",
            new { generalNotes = (string?)null, items = new[] { Item(display, code) } }), HttpStatusCode.Created);
        var item = rx.GetProperty("items")[0];
        Assert.Equal(code, item.GetProperty("catalogCode").GetString());
        Assert.False(item.GetProperty("isCustom").GetBoolean());

        // Sales / Reception neither read nor extend the medicine catalog; the application role can never change or delete a row.
        await Http.ProblemAsync(await w.SalesClient.GetAsync("/api/doctor/prescription-catalog"), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.SalesClient.PostAsync(url, new { category = "analgesic", name = "Sales Medicine", form = "Tablet", strength = "1 g" }),
            HttpStatusCode.Forbidden);
        Assert.Equal("42501", await fixture.Database.TryExecuteAsync("UPDATE prescriptions.local_medications SET name = 'x'", "clinic_app"));
        Assert.Equal("42501", await fixture.Database.TryExecuteAsync("DELETE FROM prescriptions.local_medications", "clinic_app"));
    }

    [Theory] // a catalog code must exist and the name must be one of its variants (no free text behind a catalog code)
    [InlineData("augmentin-tab", "Augmentin 2 g")]
    [InlineData("augmentin-tab", "Brufen 400 mg")]
    [InlineData("no-such-product", "Augmentin 1 g")]
    public async Task An_invalid_catalog_item_is_refused(string code, string name)
    {
        using var w = await Task3.WorldAsync(fixture);
        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id);
        var problem = await Http.ProblemAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visit.Id()}/prescriptions", new
        {
            generalNotes = (string?)null,
            items = new[] { new { id = (Guid?)null, medicationName = name, dosage = "قرص واحد", frequency = "مرة يومياً", duration = "3 أيام", instructions = (string?)null, catalogCode = code } },
        }), HttpStatusCode.UnprocessableEntity);
        Assert.Equal("prescription.catalog_item_invalid", problem.Code());
        Assert.Empty((await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/patients/{w.Patient.Id}/prescriptions"))).EnumerateArray());
    }
}
