using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.Patients;

/// <summary>
/// Owner decision 2026-11-29 — the Manager imports the patients of the clinic's old daily sheet: Walk-In without any Sales employee
/// (no commission), no appointment, no charge, no payment; the age may be missing (the old sheet never recorded one — shown as not
/// recorded, never guessed); a mandatory Idempotency-Key makes every repeated run register nobody new. Every other registration still
/// requires a date of birth or an age, in the API and in the database.
/// </summary>
public sealed class LegacyImportTests(ApiFixture fixture)
{
    private const string Url = "/api/manager/patients/legacy-import";

    private static object Body(string name, string? phone, int? age = null) => new
    {
        fullName = name, dateOfBirth = (string?)null, ageYearsRecorded = age, phone, whatsapp = (string?)null, email = (string?)null,
        address = (string?)null, crmNotes = (string?)null,
    };

    private static string Phone() => "010" + Random.Shared.Next(10_000_000, 99_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public async Task The_manager_imports_a_patient_without_age_once_as_a_walk_in_without_sales_appointment_or_money()
    {
        using var manager = await fixture.ManagerAsync();
        var key = Guid.NewGuid();
        var phone = Phone();
        var name = "مريض الشيت القديم " + Guid.NewGuid().ToString("N")[..6];

        var first = await manager.PostKeyedAsync(Url, Body(name, phone), key);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var created = (await Http.JsonAsync(first, HttpStatusCode.Created)).GetProperty("patient");
        var id = created.Id();
        Assert.Equal("NotRecorded", created.GetProperty("ageDisplay").GetProperty("kind").GetString());
        Assert.Matches(@"^P-\d{6}$", created.GetProperty("patientCode").GetString());

        // The same key again (a re-run of the import): the same patient, nobody new.
        var again = await manager.PostKeyedAsync(Url, Body(name, phone), key);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(id, (await Http.JsonAsync(again)).GetProperty("patient").Id());
        Assert.Equal(1, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM patients.patients WHERE registration_key = '{key}'"));

        Assert.Equal("true|WalkIn||||", await fixture.Database.ScalarAsync<string>($"""
            SELECT p.legacy_import::text || '|' || c.patient_source || '|' || coalesce(c.original_sales_employee_id::text, '') || '|' ||
                   coalesce(c.responsible_sales_employee_id::text, '') || '|' || coalesce(p.date_of_birth::text, '') || '|' ||
                   coalesce(p.age_years_recorded::text, '')
              FROM patients.patients p JOIN patients.patient_contacts c ON c.patient_id = p.id WHERE p.id = '{id}'
            """));
        foreach (var table in new[] { "scheduling.appointments", "finance.patient_charges", "finance.payments" })
        {
            Assert.Equal(0, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM {table} WHERE patient_id = '{id}'"));
        }

        Assert.Contains("legacyImport", await fixture.Database.ScalarAsync<string>(
            $"SELECT new_value::text FROM audit.audit_log WHERE entity_id = '{id}' AND action = 'patients.registered'"));

        // Sales / Reception finds the imported patient like any other; the age reads as not recorded.
        var sales = await fixture.CreateSalesAsync(manager);
        using var salesClient = await fixture.LoginAsync(sales.UserName);
        var found = await Http.JsonAsync(await salesClient.PostAsync("/api/sales/patients/search", new { query = phone, page = 1, pageSize = 10 }));
        var row = Assert.Single(found.GetProperty("items").EnumerateArray(), p => p.Id() == id);
        Assert.Equal(name, row.GetProperty("fullName").GetString());
        var view = await Http.JsonAsync(await salesClient.GetAsync($"/api/sales/patients/{id}"));
        Assert.Equal("NotRecorded", view.GetProperty("ageDisplay").GetProperty("kind").GetString());

        // A recorded age, when the old record has one, is kept as usual.
        var withAge = (await Http.JsonAsync(await manager.PostKeyedAsync(Url, Body(name + " ب", Phone(), age: 40)), HttpStatusCode.Created)).GetProperty("patient");
        Assert.Equal("Recorded", withAge.GetProperty("ageDisplay").GetProperty("kind").GetString());
    }

    [Fact]
    public async Task The_import_requires_its_key_and_every_other_registration_still_requires_a_date_of_birth_or_age()
    {
        using var manager = await fixture.ManagerAsync();
        var noKey = await Http.ProblemAsync(await manager.PostAsync(Url, Body("بدون مفتاح", Phone())), HttpStatusCode.BadRequest);
        Assert.Contains("required", noKey.FieldCodes("Idempotency-Key"));

        var managerForm = await Http.ProblemAsync(await manager.PostKeyedAsync("/api/manager/patients", Body("نموذج المدير", Phone())), HttpStatusCode.BadRequest);
        Assert.Contains("required", managerForm.FieldCodes("dateOfBirth"));

        var sales = await fixture.CreateSalesAsync(manager);
        using var salesClient = await fixture.LoginAsync(sales.UserName);
        var salesForm = await Http.ProblemAsync(await salesClient.PostKeyedAsync("/api/sales/patients", Body("نموذج الاستقبال", Phone())), HttpStatusCode.BadRequest);
        Assert.Contains("required", salesForm.FieldCodes("dateOfBirth"));

        // The database keeps the rule too: only a legacy-imported patient may lack both.
        var imported = (await Http.JsonAsync(await manager.PostKeyedAsync(Url, Body("فحص القيد", Phone())), HttpStatusCode.Created)).GetProperty("patient");
        var violation = await fixture.Database.TryExecuteAsync($"UPDATE patients.patients SET legacy_import = false WHERE id = '{imported.Id()}'");
        Assert.Equal("23514", violation); // check_violation — ck_patients_dob_or_age is the only CHECK this update can break
    }

    [Fact]
    public async Task Only_the_manager_imports()
    {
        using var manager = await fixture.ManagerAsync();
        using var sales = await fixture.LoginAsync((await fixture.CreateSalesAsync(manager)).UserName);
        using var doctor = await fixture.LoginAsync((await fixture.CreateDoctorAsync(manager)).UserName);
        using var moderator = await fixture.LoginAsync((await fixture.CreateModeratorAsync(manager)).UserName);
        foreach (var client in new[] { sales, doctor, moderator })
        {
            await Http.ProblemAsync(await client.PostKeyedAsync(Url, Body("غير مسموح", Phone())), HttpStatusCode.Forbidden);
        }
    }
}
