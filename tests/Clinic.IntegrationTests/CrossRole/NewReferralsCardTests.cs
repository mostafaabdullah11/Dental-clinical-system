using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Clinical;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.CrossRole;

/// <summary>
/// Owner decision 2026-11-23 (no screen changes a referral's status any more): the Sales home «تحويلات جديدة» lists the referrals still
/// marked New whose patient has had no appointment booked since the referral was written. Derived on every read — no status is written,
/// booking still changes no referral status.
/// </summary>
public sealed class NewReferralsCardTests(ApiFixture fixture)
{
    private async Task<List<Guid>> CardAsync(ApiClient sales) =>
        (await Http.JsonAsync(await sales.GetAsync("/api/sales/dashboard"))).GetProperty("newReferrals").EnumerateArray().Select(r => r.Id()).ToList();

    private async Task<string?> StatusAsync(Guid referralId) =>
        await fixture.Database.ScalarAsync<string>($"SELECT follow_up_status FROM crm.referrals WHERE id = '{referralId}'");

    [Fact]
    public async Task A_referral_leaves_the_card_once_its_patient_is_booked_and_returns_if_that_booking_is_cancelled()
    {
        using var w = await Task3.WorldAsync(fixture);

        // The Visit in which the Doctor writes the referral was booked before it: that earlier booking never counts.
        var current = await Task3.BookAsync(w.SalesClient, w.Patient.Id, w.Doctor.StaffId, Task3.Now(fixture));
        await Http.ExpectAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{current.Id()}/arrival"), HttpStatusCode.Created);
        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id, current.Id());
        var referral = (await Http.JsonAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visit.Id()}/referrals", new
        {
            referralType = "Implant", reason = "فقد ضرس ويحتاج تقييم زراعة", notes = (string?)null, followUpInstructions = "الحجز خلال أسبوعين",
        }), HttpStatusCode.Created)).Id();
        Assert.Contains(referral, await CardAsync(w.SalesClient));

        // Booked after the referral (with any Doctor): no longer «جديدة» — and its status is untouched.
        var otherDoctor = await fixture.CreateDoctorAsync(w.Manager);
        var booked = await Task3.BookAsync(w.SalesClient, w.Patient.Id, otherDoctor.StaffId, await Task3.ClinicTomorrowNoonAsync(fixture), reason: "تقييم زراعة");
        Assert.DoesNotContain(referral, await CardAsync(w.SalesClient));
        Assert.Equal("New", await StatusAsync(referral));
        Assert.Equal(0L, await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM audit.audit_log WHERE action = 'crm.referral.status_changed' AND entity_id = '{referral}'"));

        // That booking cancelled: a cancelled appointment is not a booking, so the referral is back.
        await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{booked.Id()}/status",
            new { status = "Cancelled", reason = "اعتذار المريض" }, booked.Version()));
        Assert.Contains(referral, await CardAsync(w.SalesClient));
        Assert.Equal("New", await StatusAsync(referral));

        // A referral already moved off New (status work through the unchanged API) stays off the card even without a booking.
        var other = (await Http.JsonAsync(await w.DoctorClient.PostAsync($"/api/doctor/visits/{visit.Id()}/referrals", new
        {
            referralType = "Surgery", reason = "ضرس عقل مدفون", notes = (string?)null, followUpInstructions = (string?)null,
        }), HttpStatusCode.Created)).Id();
        Assert.Contains(other, await CardAsync(w.SalesClient));
        var one = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/referrals/{other}"));
        await Http.JsonAsync(await w.SalesClient.SendAsync(HttpMethod.Patch, $"/api/sales/referrals/{other}/status", new { status = "Lost" }, one.Version()));
        Assert.DoesNotContain(other, await CardAsync(w.SalesClient));
        Assert.Contains(referral, await CardAsync(w.SalesClient));

        // The card stays a Sales / Reception item: the Doctor never reads the Sales dashboard.
        await Http.ProblemAsync(await w.DoctorClient.GetAsync("/api/sales/dashboard"), HttpStatusCode.Forbidden);
    }
}
