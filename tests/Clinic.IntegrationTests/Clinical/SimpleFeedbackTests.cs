using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.Clinical;

/// <summary>
/// Owner decision 2026-11-03 — «التقييمات»: the employee talks to the patient and records what the patient said about a Doctor (patient,
/// Doctor, the patient's words; no rating, no link). A patient with a finalized Visit and no recorded feedback is listed until any feedback
/// of theirs is recorded; the recorded feedback is listed newest first. Historical patient-web entries (with their rating) stay readable.
/// </summary>
public sealed class SimpleFeedbackTests(ApiFixture fixture)
{
    private const string PendingUrl = "/api/sales/feedback/patients-without-feedback";
    private const string RecordedUrl = "/api/sales/feedback/entries";

    private static List<JsonElement> Items(JsonElement list) => list.EnumerateArray().ToList();

    [Fact]
    public async Task Sales_records_the_patients_words_about_a_doctor_and_the_patient_leaves_the_pending_list()
    {
        using var w = await Task3.WorldAsync(fixture);
        var (visitId, _, _) = await Task3.PricedVisitAsync(fixture, w);
        await Task3.FinalizeAsync(w.DoctorClient, visitId);

        // The patient waits with the latest finalized Visit's Doctor; operational identity only (no contact, no clinical data).
        var pending = Items(await Http.JsonAsync(await w.SalesClient.GetAsync(PendingUrl)));
        var row = pending.Single(p => p.GetProperty("patient").Id() == w.Patient.Id);
        Assert.Equal(["doctor", "lastVisitAt", "patient"], row.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["fullName", "id", "patientCode"], row.GetProperty("patient").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(w.Doctor.StaffId, row.GetProperty("doctor").Id());
        var lastVisits = pending.Select(p => p.GetProperty("lastVisitAt").GetDateTimeOffset()).ToList();
        Assert.Equal(lastVisits.OrderByDescending(d => d), lastVisits); // most recent Visit first

        // The patient's words are required; the Doctor must exist; a rating, if ever sent, stays within 1..5.
        Assert.Contains("required", (await Http.ProblemAsync(await w.SalesClient.PostAsync("/api/sales/feedback-entries",
            new { patientId = w.Patient.Id, doctorId = w.Doctor.StaffId }), HttpStatusCode.BadRequest)).FieldCodes("comment"));
        await Http.ProblemAsync(await w.SalesClient.PostAsync("/api/sales/feedback-entries",
            new { patientId = w.Patient.Id, doctorId = w.Doctor.StaffId, comment = "   " }), HttpStatusCode.BadRequest);
        await Http.ProblemAsync(await w.SalesClient.PostAsync("/api/sales/feedback-entries",
            new { patientId = w.Patient.Id, doctorId = Guid.NewGuid(), comment = "ممتاز" }), HttpStatusCode.UnprocessableEntity);
        await Http.ProblemAsync(await w.SalesClient.PostAsync("/api/sales/feedback-entries",
            new { patientId = w.Patient.Id, doctorId = w.Doctor.StaffId, rating = 9, comment = "ممتاز" }), HttpStatusCode.BadRequest);

        // Patient + Doctor + words: saved server-side, no rating.
        var created = await Http.JsonAsync(await w.SalesClient.PostAsync("/api/sales/feedback-entries",
            new { patientId = w.Patient.Id, doctorId = w.Doctor.StaffId, comment = "الدكتور ممتاز والتعامل كان كويس جداً" }), HttpStatusCode.Created);
        Assert.Equal("SalesEntered|null|الدكتور ممتاز والتعامل كان كويس جداً", await fixture.Database.ScalarAsync<string>(
            $"SELECT source || '|' || coalesce(rating::text, 'null') || '|' || comment FROM feedback.feedback_entries WHERE id = '{created.Id()}'"));

        // The patient leaves «مرضى بدون تقييم مسجل» and the feedback heads «التقييمات المسجلة».
        Assert.DoesNotContain(Items(await Http.JsonAsync(await w.SalesClient.GetAsync(PendingUrl))), p => p.GetProperty("patient").Id() == w.Patient.Id);
        var recorded = Items(await Http.JsonAsync(await w.SalesClient.GetAsync(RecordedUrl)));
        var mine = recorded.Single(f => f.Id() == created.Id());
        Assert.Equal(["comment", "doctor", "id", "patient", "rating", "recordedAt"], mine.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(w.Patient.Id, mine.GetProperty("patient").Id());
        Assert.Equal(w.Doctor.StaffId, mine.GetProperty("doctor").Id());
        Assert.Equal(JsonValueKind.Null, mine.GetProperty("rating").ValueKind);
        var times = recorded.Select(f => f.GetProperty("recordedAt").GetDateTimeOffset()).ToList();
        Assert.Equal(times.OrderByDescending(t => t), times); // newest first

        // A later feedback (another patient) comes first.
        var other = await PatientFixtures.RegisterAsync(w.SalesClient);
        var later = await Http.JsonAsync(await w.SalesClient.PostAsync("/api/sales/feedback-entries",
            new { patientId = other.Id, doctorId = w.Doctor.StaffId, comment = "تجربة جيدة" }), HttpStatusCode.Created);
        var ids = Items(await Http.JsonAsync(await w.SalesClient.GetAsync(RecordedUrl))).Select(f => f.Id()).ToList();
        Assert.True(ids.IndexOf(later.Id()) < ids.IndexOf(created.Id()));

        // The Manager keeps oversight (the same lists and the results, rating shown as absent); the Doctor gets nothing.
        await Http.JsonAsync(await w.Manager.GetAsync(PendingUrl));
        Assert.Contains(Items(await Http.JsonAsync(await w.Manager.GetAsync(RecordedUrl))), f => f.Id() == created.Id());
        var result = Items(await Http.JsonAsync(await w.Manager.GetAsync("/api/manager/feedback"))).Single(f => f.Id() == created.Id());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("rating").ValueKind);
        Assert.Equal("SalesEntered", result.GetProperty("source").GetString());
        await Http.ProblemAsync(await w.DoctorClient.GetAsync(PendingUrl), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.DoctorClient.GetAsync(RecordedUrl), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.DoctorClient.PostAsync("/api/sales/feedback-entries",
            new { patientId = w.Patient.Id, doctorId = w.Doctor.StaffId, comment = "x" }), HttpStatusCode.Forbidden);

        // The database keeps every entry meaningful: no entry without words or rating; a patient-web entry always has its rating.
        Assert.Equal("23514", await fixture.Database.TryExecuteAsync($"""
            INSERT INTO feedback.feedback_entries (id, source, patient_id, doctor_id, rating, comment, recorded_by_user_id, recorded_at)
            VALUES (gen_random_uuid(), 'SalesEntered', '{w.Patient.Id}', '{w.Doctor.StaffId}', NULL, NULL, '{w.Sales.UserId}', now())
            """));
    }

    /// <summary>
    /// Owner decision 2026-11-15: «إضافة تقييم» on the Sales home's «مرضى بدون تقييم مسجل». The dashboard row carries the latest finalized
    /// Visit's Doctor (id and name) to preselect, nothing more; saving goes through the one feedback API and the patient leaves the home
    /// list (and its count) and joins «التقييمات المسجلة». No new permission: the Doctor still cannot read the dashboard or record.
    /// </summary>
    [Fact]
    public async Task The_sales_home_records_feedback_from_its_pending_list_with_the_latest_visit_doctor_preselected()
    {
        using var w = await Task3.WorldAsync(fixture);
        var (visitId, _, _) = await Task3.PricedVisitAsync(fixture, w);
        await Task3.FinalizeAsync(w.DoctorClient, visitId);

        var before = await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/dashboard"));
        var pending = Items(before.GetProperty("patientsWithoutFeedback"));
        var row = pending.Single(p => p.GetProperty("patient").Id() == w.Patient.Id);
        Assert.Equal(["doctorId", "doctorName", "lastVisitAt", "patient"], row.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["fullName", "id", "patientCode"], row.GetProperty("patient").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(w.Doctor.StaffId, row.GetProperty("doctorId").GetGuid());
        Assert.False(string.IsNullOrWhiteSpace(row.GetProperty("doctorName").GetString()));

        // Exactly what the home dialog sends: the row's patient, the chosen Doctor and the patient's words.
        var created = await Http.JsonAsync(await w.SalesClient.PostAsync("/api/sales/feedback-entries",
            new { patientId = w.Patient.Id, doctorId = row.GetProperty("doctorId").GetGuid(), comment = "الدكتور ممتاز والتعامل كان محترم جداً" }), HttpStatusCode.Created);

        var after = Items((await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/dashboard"))).GetProperty("patientsWithoutFeedback"));
        Assert.DoesNotContain(after, p => p.GetProperty("patient").Id() == w.Patient.Id);
        Assert.Contains(Items(await Http.JsonAsync(await w.SalesClient.GetAsync(RecordedUrl))), f => f.Id() == created.Id());
        Assert.DoesNotContain(Items(await Http.JsonAsync(await w.Manager.GetAsync(PendingUrl))), p => p.GetProperty("patient").Id() == w.Patient.Id);
        await Http.ProblemAsync(await w.DoctorClient.GetAsync("/api/sales/dashboard"), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.DoctorClient.PostAsync("/api/sales/feedback-entries",
            new { patientId = w.Patient.Id, doctorId = w.Doctor.StaffId, comment = "x" }), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Historical_patient_web_feedback_with_its_rating_stays_readable()
    {
        using var w = await Task3.WorldAsync(fixture);
        var (visitId, _, _) = await Task3.PricedVisitAsync(fixture, w);
        await Task3.FinalizeAsync(w.DoctorClient, visitId);
        var requestId = Guid.Parse((await fixture.Database.ScalarAsync<string>($"SELECT id::text FROM feedback.feedback_requests WHERE visit_id = '{visitId}'"))!);

        // A link sent before the change still works for the patient (the public form keeps its 1–5 rating).
        var url = (await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/feedback-requests/{requestId}/link"))).GetProperty("url").GetString()!;
        using var anonymous = fixture.Factory.CreateApiClient();
        await Http.JsonAsync(await anonymous.SendAsync(HttpMethod.Post, "/api/public/feedback/" + url[(url.LastIndexOf('/') + 1)..],
            new { rating = 4, comment = (string?)null }, withCsrf: false));

        // It counts as recorded feedback: the patient is not pending, and the entry reads with its rating and no words.
        Assert.DoesNotContain(Items(await Http.JsonAsync(await w.SalesClient.GetAsync(PendingUrl))), p => p.GetProperty("patient").Id() == w.Patient.Id);
        var entry = Items(await Http.JsonAsync(await w.SalesClient.GetAsync(RecordedUrl))).First(f => f.GetProperty("patient").Id() == w.Patient.Id);
        Assert.Equal(4, entry.GetProperty("rating").GetInt32());
        Assert.Equal(JsonValueKind.Null, entry.GetProperty("comment").ValueKind);
    }
}
