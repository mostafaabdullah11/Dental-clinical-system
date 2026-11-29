using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Clinical;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.CrossRole;

/// <summary>
/// Owner decision 2026-11-15 — «Doctor creates a referral → it appears for Sales / Reception → Sales books whenever they want». The
/// referral reaches Sales at once (list + notification); reading it changes nothing; booking is the normal booking for that patient
/// (nothing is created automatically, no referral status is set); the referral then shows the patient's next booking so it is not booked
/// twice by mistake. Statuses, the status API and historical referrals are unchanged.
/// </summary>
public sealed class ReferralBookingTests(ApiFixture fixture)
{
    private static JsonElement Row(JsonElement list, Guid id) => list.EnumerateArray().Single(r => r.Id() == id);

    [Fact]
    public async Task A_doctor_referral_reaches_sales_and_is_booked_only_when_sales_books()
    {
        using var w = await Task3.WorldAsync(fixture);
        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id);
        var created = await Http.JsonAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visit.Id()}/referrals", new
        {
            referralType = "Implant", reason = "فقد ضرس ويحتاج تقييم زراعة", notes = "ملاحظة سريرية للطبيب فقط", followUpInstructions = "الحجز خلال أسبوعين",
        }), HttpStatusCode.Created);
        var appointmentsBefore = await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM scheduling.appointments WHERE patient_id = '{w.Patient.Id}'");

        // It is on the Sales list at once (no status filter needed), with every field Reception needs and no clinical notes.
        var list = await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/referrals"));
        var row = Row(list, created.Id());
        Assert.Equal(("Implant", "فقد ضرس ويحتاج تقييم زراعة", "الحجز خلال أسبوعين", w.Patient.Id),
            (row.GetProperty("referralType").GetString(), row.GetProperty("reason").GetString(), row.GetProperty("followUpInstructions").GetString(),
                row.GetProperty("patient").Id()));
        Assert.False(string.IsNullOrEmpty(row.GetProperty("referringDoctorName").GetString()));
        Assert.True(!row.TryGetProperty("nextBooking", out var none) || none.ValueKind == JsonValueKind.Null); // not booked yet
        Assert.DoesNotContain("ملاحظة سريرية", list.GetRawText());

        // The Sales employee is notified (the notification opens «تحويلات الأطباء»).
        Assert.Equal(1, await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM notifications.notifications WHERE notification_type = 'NewDoctorReferral' AND related_entity_id = '{created.Id()}' AND recipient_user_id = '{w.Sales.UserId}'"));

        // Reading it (list and one) books nothing and changes nothing.
        await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/referrals/{created.Id()}"));
        Assert.Equal(appointmentsBefore, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM scheduling.appointments WHERE patient_id = '{w.Patient.Id}'"));
        Assert.Equal("New", Row(await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/referrals")), created.Id()).GetProperty("status").GetString());

        // «حجز موعد» = the normal booking for that patient (the existing validation still applies)…
        var start = (await Task3.ClinicTomorrowNoonAsync(fixture)).AddDays(2);
        await Http.ProblemAsync(await w.SalesClient.PostAsync("/api/sales/appointments", new
        {
            patientId = w.Patient.Id, doctorId = w.Doctor.StaffId, startAt = start, durationMinutes = 0, reason = "تحويل زراعة: فقد ضرس", kind = "Standard",
        }), HttpStatusCode.BadRequest);
        var booked = await Task3.BookAsync(w.SalesClient, w.Patient.Id, w.Doctor.StaffId, start, 45, reason: "تحويل زراعة: فقد ضرس ويحتاج تقييم زراعة", kind: "Standard");

        // …which every schedule shows, and which the referral now shows as the patient's next booking — its status untouched.
        var after = Row(await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/referrals")), created.Id());
        Assert.Equal(booked.Id(), after.GetProperty("nextBooking").GetProperty("appointmentId").GetGuid());
        Assert.Equal(45, after.GetProperty("nextBooking").GetProperty("durationMinutes").GetInt32());
        Assert.False(string.IsNullOrEmpty(after.GetProperty("nextBooking").GetProperty("doctorName").GetString()));
        Assert.Equal("New", after.GetProperty("status").GetString());
        var range = $"from={Task3.Q(start.AddHours(-1))}&to={Task3.Q(start.AddHours(1))}";
        Assert.Contains(booked.Id().ToString(), (await Http.JsonAsync(await w.DoctorClient.GetAsync($"/api/doctor/appointments?{range}"))).GetRawText());
        Assert.Contains(booked.Id().ToString(), (await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/appointments?{range}&pageSize=500"))).GetRawText());
        Assert.Equal(appointmentsBefore + 1, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM scheduling.appointments WHERE patient_id = '{w.Patient.Id}'"));

        // The Manager keeps the status work; a historical referral moved on by the Manager stays readable for Sales.
        var completed = await Http.JsonAsync(await w.Manager.SendAsync(HttpMethod.Patch, $"/api/sales/referrals/{created.Id()}/status",
            new { status = "Completed" }, after.Version()));
        Assert.Equal("Completed", completed.GetProperty("status").GetString());
        var historical = Row(await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/referrals")), created.Id());
        Assert.Equal("فقد ضرس ويحتاج تقييم زراعة", historical.GetProperty("reason").GetString());

        // Roles: the Doctor and the Moderator never read the Sales list.
        await Http.ProblemAsync(await w.DoctorClient.GetAsync("/api/sales/referrals"), HttpStatusCode.Forbidden);
        var (_, moderatorName) = await fixture.CreateModeratorAsync(w.Manager);
        using var moderator = await fixture.LoginAsync(moderatorName);
        await Http.ProblemAsync(await moderator.GetAsync("/api/sales/referrals"), HttpStatusCode.Forbidden);
    }
}
