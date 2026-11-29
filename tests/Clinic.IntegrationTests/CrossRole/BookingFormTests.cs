using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Clinical;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.CrossRole;

/// <summary>
/// Owner decision 2026-11-15: the Sales booking form has no «نوع الموعد» field. It sends the API's own default (<c>Standard</c>);
/// the API contract, its validation and the stored types are unchanged. A booking made that way reaches every view exactly like
/// before — the Sales / Manager / Doctor lists, the Daily Sheet once confirmed, the Doctor's queue after the arrival — and can be
/// rescheduled (keeping its type) and cancelled. Appointments of the other type (the Doctor's implant follow-ups, older bookings) stay
/// readable as such.
/// </summary>
public sealed class BookingFormTests(ApiFixture fixture)
{
    private static readonly TimeZoneInfo Cairo = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");

    private static JsonElement Find(JsonElement list, Guid id) => list.EnumerateArray().Single(a => a.Id() == id);

    [Fact]
    public async Task A_booking_from_the_form_is_a_regular_appointment_that_reaches_every_view()
    {
        using var w = await Task3.WorldAsync(fixture);
        var now = Task3.Now(fixture);
        var range = $"from={Task3.Q(now.AddDays(-1))}&to={Task3.Q(now.AddDays(1))}";

        // What the form sends now (kind "Standard"), and the same default when a caller omits the member.
        var booked = await Task3.BookAsync(w.SalesClient, w.Patient.Id, w.Doctor.StaffId, now, 30, reason: "كشف", kind: "Standard");
        var omitted = await Task3.BookAsync(w.SalesClient, w.Patient.Id, w.Doctor.StaffId, now.AddMinutes(30), 30, reason: "متابعة");
        Assert.Equal(["Standard", "Standard"], new[] { booked, omitted }.Select(a => a.GetProperty("kind").GetString()));
        Assert.Equal("Standard", await fixture.Database.ScalarAsync<string>($"SELECT kind FROM scheduling.appointments WHERE id = '{omitted.Id()}'"));

        // The Sales, Manager and Doctor lists show it; the Doctor's view never carries the Sales attribution.
        Assert.Equal("Standard", Find(await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/appointments?{range}&pageSize=500")), booked.Id())
            .GetProperty("kind").GetString());
        Find(await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/appointments?{range}&pageSize=500")), booked.Id());
        var doctorList = await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/appointments?{range}"));
        Assert.Equal("كشف", Find(doctorList, booked.Id()).GetProperty("reason").GetString());
        Assert.DoesNotContain("salesName", doctorList.GetRawText(), StringComparison.OrdinalIgnoreCase);

        // Confirmed → on the Daily Sheet of its day; arrival → the Doctor's waiting queue.
        var confirmed = await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{booked.Id()}/status",
            new { status = "Confirmed", reason = (string?)null }, booked.Version()));
        Assert.Equal("Confirmed", confirmed.GetProperty("status").GetString());
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(fixture.Factory.Clock.UtcNow, Cairo).DateTime);
        var sheet = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/daily-sheet?date={today:yyyy-MM-dd}"));
        Assert.Single(sheet.GetProperty("rows").EnumerateArray(),
            r => r.GetProperty("appointmentId").ValueKind == JsonValueKind.String && r.GetProperty("appointmentId").GetGuid() == booked.Id());
        await Http.ExpectAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{booked.Id()}/arrival"), HttpStatusCode.Created);
        Assert.Contains(booked.Id().ToString(), (await Http.JsonAsync(await w.DoctorClient.GetAsync("/api/doctor/queue"))).GetRawText());

        // Rescheduling keeps the type; cancelling still works.
        var moved = await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{omitted.Id()}/reschedule",
            new { startAt = now.AddDays(2), durationMinutes = 45, rescheduleReason = "طلب المريض" }, omitted.Version()), HttpStatusCode.Created);
        Assert.Equal(("Standard", omitted.Id()), (moved.GetProperty("kind").GetString(), moved.GetProperty("previousAppointmentId").GetGuid()));
        var cancelled = await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{moved.Id()}/status",
            new { status = "Cancelled", reason = "اعتذر المريض" }, moved.Version()));
        Assert.Equal("Cancelled", cancelled.GetProperty("status").GetString());

        // An appointment of the other type (here booked through the unchanged API) still reads as such.
        var implant = await Task3.BookAsync(w.SalesClient, w.Patient.Id, w.Doctor.StaffId, now.AddDays(3), 30, reason: "متابعة زراعة", kind: "ImplantFollowUp");
        Assert.Equal("ImplantFollowUp", Find(await Http.JsonAsync(await w.SalesClient.GetAsync(
            $"/api/sales/appointments?from={Task3.Q(now.AddDays(2))}&to={Task3.Q(now.AddDays(4))}&pageSize=500")), implant.Id()).GetProperty("kind").GetString());
        await Http.ProblemAsync(await w.SalesClient.PostAsync("/api/sales/appointments", new
        {
            patientId = w.Patient.Id, doctorId = w.Doctor.StaffId, startAt = now.AddDays(3), durationMinutes = 30, reason = "x", kind = "Other",
        }), HttpStatusCode.BadRequest);
    }
}
