using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Clinical;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.CrossRole;

/// <summary>
/// Owner decision 2026-11-14: the Daily Sheet's live «الملف مفتوح عند الطبيب» row. The Doctor's open file refreshes its presence,
/// closing (or going silent for 90 s) clears it, every Sales / Manager reader sees the same rows, and nothing else in the clinic
/// changes because of it.
/// </summary>
public sealed class DoctorPresenceTests(ApiFixture fixture)
{
    private static async Task<JsonElement?> PresenceAsync(ApiClient reader, Guid patientId) =>
        (await Http.JsonAsync(await reader.GetAsync("/api/sales/doctor-presence"))).EnumerateArray()
            .Where(p => p.GetProperty("patientId").GetGuid() == patientId).Cast<JsonElement?>().SingleOrDefault();

    private static Task<HttpResponseMessage> OpenAsync(ApiClient doctor, Guid patientId, Guid? visitId = null) =>
        doctor.PutAsync($"/api/doctor/workspace-presence/{patientId}", new { visitId });

    private Task<string> SideEffectsAsync(Guid patientId) => fixture.Database.ScalarAsync<string>($"""
        SELECT concat_ws('|',
            (SELECT string_agg(id || ':' || status, ',' ORDER BY id) FROM scheduling.appointments WHERE patient_id = '{patientId}'),
            (SELECT count(*) FROM scheduling.appointment_arrivals a JOIN scheduling.appointments s ON s.id = a.appointment_id WHERE s.patient_id = '{patientId}'),
            (SELECT string_agg(id || ':' || status, ',' ORDER BY id) FROM clinical.visits WHERE patient_id = '{patientId}'),
            (SELECT count(*) FROM finance.payments WHERE patient_id = '{patientId}'),
            (SELECT count(*) FROM finance.patient_charges WHERE patient_id = '{patientId}'))
        """)!;

    [Fact]
    public async Task An_open_patient_file_shows_on_every_daily_sheet_until_the_doctor_leaves_and_changes_nothing_else()
    {
        using var w = await Task3.WorldAsync(fixture);
        var appointment = await Task3.BookAsync(w.SalesClient, w.Patient.Id, w.Doctor.StaffId, Task3.Now(fixture));
        await Http.ExpectAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{appointment.Id()}/arrival"), HttpStatusCode.Created);
        var before = await SideEffectsAsync(w.Patient.Id);
        Assert.Null(await PresenceAsync(w.SalesClient, w.Patient.Id));

        // The Doctor opens the patient's file: Sales and the Manager (another device, another session) both see it at once.
        await Http.ExpectAsync(await OpenAsync(w.DoctorClient, w.Patient.Id), HttpStatusCode.NoContent);
        var seen = (await PresenceAsync(w.SalesClient, w.Patient.Id))!.Value;
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("visitId").ValueKind);
        Assert.NotNull(await PresenceAsync(w.Manager, w.Patient.Id));
        // Ids and a time only: no Doctor, no clinical value.
        Assert.Equal(["openSince", "patientId", "visitId"], seen.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

        // Presence alone moved nothing: appointment status, Arrival, Visits and money are exactly as before.
        Assert.Equal(before, await SideEffectsAsync(w.Patient.Id));

        // The Visit is started (its own, normal effects) and the page now names it; refreshing keeps the original "open since".
        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id, appointment.Id());
        var afterStart = await SideEffectsAsync(w.Patient.Id);
        await Http.ExpectAsync(await OpenAsync(w.DoctorClient, w.Patient.Id, visit.Id()), HttpStatusCode.NoContent);
        var withVisit = (await PresenceAsync(w.SalesClient, w.Patient.Id))!.Value;
        Assert.Equal(visit.Id(), withVisit.GetProperty("visitId").GetGuid());
        Assert.Equal(seen.GetProperty("openSince").GetDateTimeOffset(), withVisit.GetProperty("openSince").GetDateTimeOffset());
        Assert.Equal(afterStart, await SideEffectsAsync(w.Patient.Id));

        // Leaving the file clears the row for everyone; closing twice is harmless.
        await Http.ExpectAsync(await w.DoctorClient.PostAsync($"/api/doctor/workspace-presence/{w.Patient.Id}/close"), HttpStatusCode.NoContent);
        await Http.ExpectAsync(await w.DoctorClient.PostAsync($"/api/doctor/workspace-presence/{w.Patient.Id}/close"), HttpStatusCode.NoContent);
        Assert.Null(await PresenceAsync(w.SalesClient, w.Patient.Id));
        Assert.Null(await PresenceAsync(w.Manager, w.Patient.Id));
        Assert.Equal(afterStart, await SideEffectsAsync(w.Patient.Id));
    }

    [Fact]
    public async Task A_page_that_stops_refreshing_drops_out_without_any_row_being_deleted()
    {
        using var w = await Task3.WorldAsync(fixture);
        await Http.ExpectAsync(await OpenAsync(w.DoctorClient, w.Patient.Id), HttpStatusCode.NoContent);
        var first = (await PresenceAsync(w.SalesClient, w.Patient.Id))!.Value.GetProperty("openSince").GetDateTimeOffset();

        try
        {
            // Within the 90 s window the row is still live; after it (browser closed, network lost) it no longer counts.
            fixture.Factory.Clock.Advance(TimeSpan.FromSeconds(80));
            Assert.NotNull(await PresenceAsync(w.SalesClient, w.Patient.Id));
            fixture.Factory.Clock.Advance(TimeSpan.FromSeconds(20));
            Assert.Null(await PresenceAsync(w.SalesClient, w.Patient.Id));
            Assert.Equal(1, await fixture.Database.ScalarAsync<long>(
                $"SELECT count(*) FROM clinical.doctor_workspace_presence WHERE patient_id = '{w.Patient.Id}'"));

            // Opening the file again starts a new "open since".
            await Http.ExpectAsync(await OpenAsync(w.DoctorClient, w.Patient.Id), HttpStatusCode.NoContent);
            var again = (await PresenceAsync(w.SalesClient, w.Patient.Id))!.Value;
            Assert.True(again.GetProperty("openSince").GetDateTimeOffset() >= first + TimeSpan.FromSeconds(100));
        }
        finally
        {
            fixture.Factory.Clock.Reset();
        }

        // The application can never delete a presence row (no DELETE grant anywhere).
        Assert.Equal("42501", await fixture.Database.TryExecuteAsync("DELETE FROM clinical.doctor_workspace_presence", "clinic_app"));
    }

    [Fact]
    public async Task Only_a_doctor_marks_a_file_open_and_only_daily_sheet_readers_see_it()
    {
        using var w = await Task3.WorldAsync(fixture);
        var path = $"/api/doctor/workspace-presence/{w.Patient.Id}";

        // Sales cannot mark a file open; the Manager reading a file is not «عند الطبيب»; the Doctor does not read the sheet's presence.
        Assert.Equal(HttpStatusCode.Forbidden, (await w.SalesClient.PutAsync(path, new { visitId = (Guid?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await w.Manager.PutAsync(path, new { visitId = (Guid?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await w.DoctorClient.GetAsync("/api/sales/doctor-presence")).StatusCode);
        Assert.Null(await PresenceAsync(w.SalesClient, w.Patient.Id));

        // Real ids only: an unknown patient is 404; a Visit of another patient is refused.
        Assert.Equal(HttpStatusCode.NotFound, (await OpenAsync(w.DoctorClient, Guid.NewGuid())).StatusCode);
        using var other = await Task3.WorldAsync(fixture);
        var otherVisit = await Task3.StartVisitAsync(other.DoctorClient, other.Patient.Id);
        Assert.Contains("invalid", (await Http.ProblemAsync(await OpenAsync(w.DoctorClient, w.Patient.Id, otherVisit.Id()), HttpStatusCode.BadRequest))
            .FieldCodes("visitId"));
        Assert.Null(await PresenceAsync(w.SalesClient, w.Patient.Id));
    }
}
