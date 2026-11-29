using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Clinical;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.CrossRole;

/// <summary>
/// Owner decision 2026-11-15 — the Daily Sheet search: nobody found → «تسجيل مريض جديد» (the existing Sales registration, nothing else is
/// created) → the patient is searchable at once → «إضافة لليوم» when they are at the clinic: a regular appointment now + the arrival (the
/// existing APIs) → the Daily Sheet row and the Doctor's queue; the Doctor's Visit then belongs to that row. Backend permissions unchanged.
/// </summary>
public sealed class SheetPatientCreationTests(ApiFixture fixture)
{
    private static readonly TimeZoneInfo Cairo = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");

    private async Task<long> CountAsync(string table, Guid patientId) =>
        await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM {table} WHERE patient_id = '{patientId}'");

    private static List<JsonElement> Items(JsonElement page) => page.GetProperty("items").EnumerateArray().ToList();

    [Fact]
    public async Task A_patient_registered_from_the_sheet_is_only_registered_until_reception_checks_them_in()
    {
        using var w = await Task3.WorldAsync(fixture);
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var phone = "0109" + Random.Shared.Next(1_000_000, 9_999_999);
        var name = $"Sheet Patient {suffix}";

        // Nobody yet: the search the sheet runs returns nothing (→ «لم يتم العثور على المريض» + «تسجيل مريض جديد»).
        Assert.Empty(Items(await Http.JsonAsync(await w.SalesClient.PostAsync("/api/sales/patients/search", new { query = name, page = 1, pageSize = 8 }))));

        // «حفظ المريض» sends the existing registration body.
        var created = await Http.JsonAsync(await w.SalesClient.PostAsync("/api/sales/patients", new
        {
            fullName = name, dateOfBirth = (string?)null, ageYearsRecorded = 34, phone, whatsapp = phone, email = (string?)null, address = (string?)null,
            crmNotes = (string?)null,
        }), HttpStatusCode.Created);
        var patientId = created.Id();
        var code = created.GetProperty("patientCode").GetString()!;

        // Searchable at once by code, name and phone — the phone search is also what warns a second registration (duplicate check).
        foreach (var query in new[] { code, name, phone })
        {
            Assert.Single(Items(await Http.JsonAsync(await w.SalesClient.PostAsync("/api/sales/patients/search", new { query, page = 1, pageSize = 8 }))),
                p => p.Id() == patientId);
        }

        // Registering created the patient only: no appointment, arrival, Visit, charge or payment; not on today's sheet.
        Assert.Equal(0, await CountAsync("scheduling.appointments", patientId));
        Assert.Equal(0, await CountAsync("clinical.visits", patientId));
        Assert.Equal(0, await CountAsync("finance.patient_charges", patientId));
        Assert.Equal(0, await CountAsync("finance.payments", patientId));
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(fixture.Factory.Clock.UtcNow, Cairo).DateTime);
        async Task<JsonElement?> SheetRowAsync() => (await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/daily-sheet?date={today:yyyy-MM-dd}")))
            .GetProperty("rows").EnumerateArray().Where(r => r.GetProperty("patient").GetProperty("id").GetGuid() == patientId).Cast<JsonElement?>().SingleOrDefault();
        Assert.Null(await SheetRowAsync());

        // «إضافة لليوم» (explicit): a regular appointment now with the chosen Doctor, then the arrival.
        var booked = await Task3.BookAsync(w.SalesClient, patientId, w.Doctor.StaffId, Task3.Now(fixture), 30, reason: "كشف", kind: "Standard");
        await Http.ExpectAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{booked.Id()}/arrival"), HttpStatusCode.Created);
        await Http.ProblemAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{booked.Id()}/arrival"), HttpStatusCode.Conflict); // one live arrival
        Assert.Equal(1, await CountAsync("scheduling.appointments", patientId));
        var row = await SheetRowAsync();
        Assert.NotNull(row);
        Assert.Equal(booked.Id(), row!.Value.GetProperty("appointmentId").GetGuid());
        Assert.Equal(JsonValueKind.String, row.Value.GetProperty("arrivedAt").ValueKind);
        Assert.Contains(booked.Id().ToString(), (await Http.JsonAsync(await w.DoctorClient.GetAsync("/api/doctor/queue"))).GetRawText());

        // The Doctor's Visit from that appointment is the same sheet row.
        var visit = await Task3.StartVisitAsync(w.DoctorClient, patientId, booked.Id());
        row = await SheetRowAsync();
        Assert.Equal(visit.Id(), row!.Value.GetProperty("visitId").GetGuid());

        // Permissions unchanged: neither the Doctor nor the Moderator registers through the Sales route or searches contacts.
        var body = new { fullName = "x", dateOfBirth = (string?)null, ageYearsRecorded = 30, phone = (string?)null, whatsapp = (string?)null,
            email = (string?)null, address = (string?)null, crmNotes = (string?)null };
        await Http.ProblemAsync(await w.DoctorClient.PostAsync("/api/sales/patients", body), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.DoctorClient.PostAsync("/api/sales/patients/search", new { query = code, page = 1, pageSize = 8 }), HttpStatusCode.Forbidden);
        var (_, moderatorName) = await fixture.CreateModeratorAsync(w.Manager);
        using var moderator = await fixture.LoginAsync(moderatorName);
        await Http.ProblemAsync(await moderator.PostAsync("/api/sales/patients", body), HttpStatusCode.Forbidden);
    }
}
