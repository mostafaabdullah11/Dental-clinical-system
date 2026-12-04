using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Clinical;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Finance;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.CrossRole;

/// <summary>
/// Owner decisions 2026-11-13 end to end: the Moderator's phone-only Lead reaching its Sales employee, the Lead workflow (name, five
/// outcomes, follow-up date, booking proof), targeted operational notifications, the Daily Sheet and its day totals, and the Arrival
/// gate of Sales commission — each through the real API, with the database checked where the rule lives there.
/// </summary>
public sealed class OperationsWorkspaceTests(ApiFixture fixture)
{
    private static readonly TimeZoneInfo Cairo = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");

    private DateOnly ClinicToday() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(fixture.Factory.Clock.UtcNow, Cairo).DateTime);

    private static string Phone() => "010" + Random.Shared.Next(10_000_000, 99_999_999);

    private Task<long> CountAsync(string where) => fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM notifications.notifications WHERE {where}");

    private async Task<(ApiClient Client, Guid UserId)> ModeratorAsync(ApiClient manager)
    {
        var (userId, userName) = await fixture.CreateModeratorAsync(manager);
        return (await fixture.LoginAsync(userName), userId);
    }

    private static async Task<JsonElement> IntakeLeadAsync(ApiClient moderator, string phone, Guid salesEmployeeId, string? name = null) =>
        await Http.JsonAsync(await moderator.PostAsync("/api/moderator/leads", new { name, phone, salesEmployeeId }), HttpStatusCode.Created);

    private static async Task<JsonElement> LeadAsync(ApiClient sales, Guid id) => await Http.JsonAsync(await sales.GetAsync($"/api/sales/leads/{id}"));

    private static async Task<JsonElement> ContactAsync(ApiClient sales, Guid leadId, string outcome, string? notes = null, string? nextFollowUpDate = null) =>
        await Http.JsonAsync(await sales.PostAsync($"/api/sales/leads/{leadId}/contacts", new { outcome, notes, nextFollowUpDate }), HttpStatusCode.Created);

    private static async Task<JsonElement> PayAsync(ApiClient sales, Guid patientId, string amount, string method, Guid? chargeId = null, string? allocate = null) =>
        await Http.JsonAsync(await sales.PostKeyedAsync("/api/sales/payments", new
        {
            patientId, amount, method,
            allocations = chargeId is { } c ? new[] { new { chargeId = c, amount = allocate ?? amount } } : Array.Empty<object>(),
        }), HttpStatusCode.Created);

    private static async Task<JsonElement> SheetAsync(ApiClient client, DateOnly day) =>
        await Http.JsonAsync(await client.GetAsync($"/api/sales/daily-sheet?date={day:yyyy-MM-dd}"));

    private static JsonElement? SheetRow(JsonElement sheet, Guid appointmentId) =>
        sheet.GetProperty("rows").EnumerateArray().Where(r => r.GetProperty("appointmentId").ValueKind == JsonValueKind.String
            && r.GetProperty("appointmentId").GetGuid() == appointmentId).Cast<JsonElement?>().SingleOrDefault();

    // ---------- Moderator intake → Sales ----------

    [Fact] // 39–42, 57, 64, 104: a phone-only Lead is saved without a made-up name and reaches only its Sales employee, at once
    public async Task A_phone_only_lead_from_the_moderator_reaches_its_sales_employee_at_once()
    {
        using var w = await Task3.WorldAsync(fixture);
        var (moderator, _) = await ModeratorAsync(w.Manager);
        using var _m = moderator;
        var other = await fixture.CreateSalesAsync(w.Manager);
        using var otherClient = await fixture.LoginAsync(other.UserName);
        var phone = Phone();

        // Phone and Sales employee are required; the name is not; only an active Sales / Reception employee can be assigned.
        Assert.Contains("required", (await Http.ProblemAsync(await moderator.PostAsync("/api/moderator/leads", new { name = "x", phone = "", salesEmployeeId = w.Sales.StaffId }),
            HttpStatusCode.BadRequest)).FieldCodes("phone"));
        Assert.NotEmpty((await Http.ProblemAsync(await moderator.PostAsync("/api/moderator/leads", new { name = (string?)null, phone, salesEmployeeId = (Guid?)null }),
            HttpStatusCode.BadRequest)).FieldCodes("salesEmployeeId"));
        Assert.Contains("invalid", (await Http.ProblemAsync(await moderator.PostAsync("/api/moderator/leads", new { name = (string?)null, phone, salesEmployeeId = w.Doctor.StaffId }),
            HttpStatusCode.BadRequest)).FieldCodes("salesEmployeeId"));

        var created = await IntakeLeadAsync(moderator, phone, w.Sales.StaffId);
        var leadId = created.Id();
        Assert.Null(await fixture.Database.ScalarAsync<string>($"SELECT name FROM crm.leads WHERE id = '{leadId}'")); // never «Unknown» / «عميل مجهول»

        // The assigned employee has it at once — in the list, the summary and the inbox; nobody else does.
        var mine = await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/leads/my?pageSize=100"));
        var listed = mine.GetProperty("items").EnumerateArray().Single(l => l.Id() == leadId);
        Assert.Equal(JsonValueKind.Null, listed.GetProperty("name").ValueKind);
        Assert.Equal(phone, listed.GetProperty("phone").GetString());
        Assert.Equal(JsonValueKind.Null, listed.GetProperty("lastContactOutcome").ValueKind);
        Assert.Equal(1, await CountAsync($"related_entity_id = '{leadId}' AND notification_type = 'LeadAssigned' AND status = 'Sent' AND recipient_user_id = '{w.Sales.UserId}'"));
        Assert.Equal(1, await CountAsync($"related_entity_id = '{leadId}'")); // only the owner; no broadcast
        var inbox = await Http.JsonAsync(await w.SalesClient.GetAsync("/api/me/notifications?pageSize=50"));
        Assert.Contains(inbox.GetProperty("items").EnumerateArray(), n => n.GetProperty("relatedEntityId").GetGuid() == leadId
            && n.GetProperty("notificationType").GetString() == "LeadAssigned" && n.GetProperty("readAt").ValueKind == JsonValueKind.Null);
        var live = await Http.JsonAsync(await w.SalesClient.GetAsync("/api/me/notifications/live"));
        Assert.True(live.GetProperty("unread").GetInt32() >= 1);
        // The notification row holds ids only — not the phone.
        Assert.Equal(0, await CountAsync($"related_entity_id = '{leadId}' AND row_to_json(notifications)::text LIKE '%{phone}%'"));

        // Another Sales employee cannot see, rename or contact it (existence not revealed).
        await Http.ProblemAsync(await otherClient.GetAsync($"/api/sales/leads/{leadId}"), HttpStatusCode.NotFound);
        await Http.ProblemAsync(await otherClient.PutAsync($"/api/sales/leads/{leadId}/name", new { name = "x" }, listed.Version()), HttpStatusCode.NotFound);
        await Http.ProblemAsync(await otherClient.PostAsync($"/api/sales/leads/{leadId}/contacts", new { outcome = "NoAnswer" }), HttpStatusCode.NotFound);
        Assert.DoesNotContain((await Http.JsonAsync(await otherClient.GetAsync("/api/sales/leads/my?pageSize=100"))).GetProperty("items").EnumerateArray(), l => l.Id() == leadId);

        // The Moderator gets no CRM, inbox, Daily Sheet, clinical or finance access afterwards.
        foreach (var url in new[]
                 {
                     $"/api/sales/leads/{leadId}", "/api/sales/leads/my", "/api/me/notifications", "/api/me/notifications/live", "/api/sales/daily-sheet",
                     "/api/sales/appointments", $"/api/sales/patients/{w.Patient.Id}/balance", "/api/manager/reports/commission-eligibility",
                 })
        {
            await Http.ProblemAsync(await moderator.GetAsync(url), HttpStatusCode.Forbidden);
        }
    }

    [Fact] // 58, 62: a Moderator's patient notifies its Sales employee in the same transaction; a refused registration notifies nobody
    public async Task A_moderator_patient_notifies_its_sales_employee_and_a_refused_one_notifies_nobody()
    {
        using var w = await Task3.WorldAsync(fixture);
        var (moderator, _) = await ModeratorAsync(w.Manager);
        using var _m = moderator;
        var before = await CountAsync($"recipient_user_id = '{w.Sales.UserId}' AND notification_type = 'PatientAssigned'");

        await Http.ProblemAsync(await moderator.PostAsync("/api/moderator/patients",
            new { fullName = "سارة علي", dateOfBirth = ClinicToday().AddDays(3).ToString("yyyy-MM-dd"), ageYearsRecorded = (int?)null, phone = Phone(), salesEmployeeId = w.Sales.StaffId }),
            HttpStatusCode.BadRequest);
        Assert.Equal(before, await CountAsync($"recipient_user_id = '{w.Sales.UserId}' AND notification_type = 'PatientAssigned'"));

        var created = await Http.JsonAsync(await moderator.PostAsync("/api/moderator/patients",
            new { fullName = "سارة علي", dateOfBirth = "1990-01-01", ageYearsRecorded = (int?)null, phone = Phone(), salesEmployeeId = w.Sales.StaffId }), HttpStatusCode.Created);
        Assert.Equal(1, await CountAsync($"related_entity_id = '{created.Id()}' AND notification_type = 'PatientAssigned' AND recipient_user_id = '{w.Sales.UserId}' AND status = 'Sent'"));

        // Offline-safe: the row is stored Sent, so the employee finds it at the next sign-in; reading it is remembered.
        using var later = await fixture.LoginAsync(w.Sales.UserName);
        var item = (await Http.JsonAsync(await later.GetAsync("/api/me/notifications?pageSize=50"))).GetProperty("items").EnumerateArray()
            .Single(n => n.GetProperty("relatedEntityId").GetGuid() == created.Id());
        Assert.Equal(created.Id(), item.GetProperty("patient").GetProperty("id").GetGuid());
        await Http.ExpectAsync(await later.SendAsync(HttpMethod.Patch, $"/api/me/notifications/{item.Id()}/read", null), HttpStatusCode.NoContent);
        Assert.NotEqual(JsonValueKind.Null, (await Http.JsonAsync(await w.SalesClient.GetAsync("/api/me/notifications?pageSize=50"))).GetProperty("items").EnumerateArray()
            .Single(n => n.Id() == item.Id()).GetProperty("readAt").ValueKind);
    }

    // ---------- the Lead workflow ----------

    [Fact] // 43–49: the owner adds the name; outcomes, follow-up dates and the contact history persist; nothing else of the Lead moves
    public async Task The_owner_names_the_lead_and_records_contacts_with_follow_up_dates()
    {
        using var w = await Task3.WorldAsync(fixture);
        var (moderator, _) = await ModeratorAsync(w.Manager);
        using var _m = moderator;
        var phone = Phone();
        var leadId = (await IntakeLeadAsync(moderator, phone, w.Sales.StaffId)).Id();
        var lead = await LeadAsync(w.SalesClient, leadId);

        // The name: If-Match required; only the name changes.
        await Http.ProblemAsync(await w.SalesClient.PutAsync($"/api/sales/leads/{leadId}/name", new { name = "ريم علاء" }), (HttpStatusCode)428);
        var named = await Http.JsonAsync(await w.SalesClient.PutAsync($"/api/sales/leads/{leadId}/name", new { name = "  ريم علاء " }, lead.Version()));
        Assert.Equal("ريم علاء", named.GetProperty("name").GetString());
        foreach (var unchanged in new[] { "phone", "status", "convertedPatientId", "nextFollowUpDate" })
        {
            Assert.Equal(lead.GetProperty(unchanged).GetRawText(), named.GetProperty(unchanged).GetRawText());
        }

        Assert.Equal(lead.GetProperty("originalSalesEmployee").GetRawText(), named.GetProperty("originalSalesEmployee").GetRawText());
        Assert.Equal(lead.GetProperty("responsibleSalesEmployee").GetRawText(), named.GetProperty("responsibleSalesEmployee").GetRawText());
        Assert.Equal("ريم علاء", (await LeadAsync(w.SalesClient, leadId)).GetProperty("name").GetString());
        await Http.ProblemAsync(await w.SalesClient.PutAsync($"/api/sales/leads/{leadId}/name", new { name = " " }, named.Version()), HttpStatusCode.BadRequest);

        // «لم يرد» + «هكلمه تاني يوم» (tomorrow).
        var tomorrow = ClinicToday().AddDays(1);
        var afterNoAnswer = await ContactAsync(w.SalesClient, leadId, "NoAnswer", "اتصل بعد الخامسة", tomorrow.ToString("yyyy-MM-dd"));
        Assert.Equal("NoAnswer", afterNoAnswer.GetProperty("lastContactOutcome").GetString());
        Assert.Equal("NoAnswer", afterNoAnswer.GetProperty("status").GetString());
        Assert.Equal(tomorrow.ToString("yyyy-MM-dd"), afterNoAnswer.GetProperty("nextFollowUpDate").GetString());
        Assert.DoesNotContain((await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/leads/my?followUp=due"))).GetProperty("items").EnumerateArray(), l => l.Id() == leadId);
        Assert.Contains((await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/leads/my?followUp=upcoming"))).GetProperty("items").EnumerateArray(), l => l.Id() == leadId);

        // The next day it is in «متابعات اليوم»; a day later it is still there, overdue.
        try
        {
            fixture.Factory.Clock.Advance(TimeSpan.FromDays(1));
            using var nextDay = await fixture.LoginAsync(w.Sales.UserName);
            Assert.Contains((await Http.JsonAsync(await nextDay.GetAsync("/api/sales/leads/my?followUp=due"))).GetProperty("items").EnumerateArray(), l => l.Id() == leadId);
            Assert.Contains((await Http.JsonAsync(await nextDay.GetAsync("/api/sales/leads/my?followUp=today"))).GetProperty("items").EnumerateArray(), l => l.Id() == leadId);
            Assert.True((await Http.JsonAsync(await nextDay.GetAsync("/api/sales/leads/my/summary"))).GetProperty("dueToday").GetInt32() >= 1);
            fixture.Factory.Clock.Advance(TimeSpan.FromDays(1));
            using var dayAfter = await fixture.LoginAsync(w.Sales.UserName);
            Assert.Contains((await Http.JsonAsync(await dayAfter.GetAsync("/api/sales/leads/my?followUp=overdue"))).GetProperty("items").EnumerateArray(), l => l.Id() == leadId);
        }
        finally
        {
            fixture.Factory.Clock.Reset();
        }

        // «تم إرسال واتساب» without a date: the follow-up is done (the date clears); the lifecycle status moves along the existing values.
        var afterWhatsApp = await ContactAsync(w.SalesClient, leadId, "WhatsAppSent");
        Assert.Equal(JsonValueKind.Null, afterWhatsApp.GetProperty("nextFollowUpDate").ValueKind);
        Assert.Equal("Contacted", afterWhatsApp.GetProperty("status").GetString());
        var afterInterested = await ContactAsync(w.SalesClient, leadId, "Interested", null, tomorrow.ToString("yyyy-MM-dd"));
        Assert.Equal("Interested", afterInterested.GetProperty("status").GetString());

        // Refused: a past date, a date with «غير مهتم», an unknown outcome, «مهتم وحجز» without a real appointment.
        Assert.Contains("out_of_range", (await Http.ProblemAsync(await w.SalesClient.PostAsync($"/api/sales/leads/{leadId}/contacts",
            new { outcome = "NoAnswer", nextFollowUpDate = ClinicToday().AddDays(-1).ToString("yyyy-MM-dd") }), HttpStatusCode.BadRequest)).FieldCodes("nextFollowUpDate"));
        await Http.ProblemAsync(await w.SalesClient.PostAsync($"/api/sales/leads/{leadId}/contacts",
            new { outcome = "NotInterested", nextFollowUpDate = tomorrow.ToString("yyyy-MM-dd") }), HttpStatusCode.BadRequest);
        await Http.ProblemAsync(await w.SalesClient.PostAsync($"/api/sales/leads/{leadId}/contacts", new { outcome = "Booked" }), HttpStatusCode.BadRequest);
        Assert.Equal("lead.booking_required", (await Http.ProblemAsync(await w.SalesClient.PostAsync($"/api/sales/leads/{leadId}/contacts",
            new { outcome = "InterestedBooked" }), HttpStatusCode.UnprocessableEntity)).Code());

        // The history: every contact, newest first, append-only; the audit says what happened, never the note.
        var history = (await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/leads/{leadId}/contacts"))).EnumerateArray().ToList();
        Assert.Equal(["Interested", "WhatsAppSent", "NoAnswer"], history.Select(h => h.GetProperty("outcome").GetString()));
        Assert.Equal("اتصل بعد الخامسة", history[2].GetProperty("notes").GetString());
        Assert.Equal(3, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM audit.audit_log WHERE entity_id = '{leadId}' AND action = 'crm.lead.contact_recorded'"));
        Assert.Equal(0, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM audit.audit_log WHERE entity_id = '{leadId}' AND audit_log::text LIKE '%الخامسة%'"));
        Assert.Equal("42501", await fixture.Database.TryExecuteAsync($"UPDATE crm.lead_contact_attempts SET outcome = 'Interested' WHERE lead_id = '{leadId}'", "clinic_app"));
        Assert.Equal("42501", await fixture.Database.TryExecuteAsync($"DELETE FROM crm.lead_contact_attempts WHERE lead_id = '{leadId}'", "clinic_app"));

        // «غير مهتم» closes the Lead.
        var closed = await ContactAsync(w.SalesClient, leadId, "NotInterested");
        Assert.False(closed.GetProperty("isOpen").GetBoolean());
        Assert.Equal("NotInterested", closed.GetProperty("status").GetString());
    }

    [Fact] // 50, 51: «مهتم وحجز» only against the patient's real appointment; conversion happens once and never duplicates the patient
    public async Task Interested_and_booked_needs_the_real_appointment_and_conversion_never_duplicates()
    {
        using var w = await Task3.WorldAsync(fixture);
        var (moderator, _) = await ModeratorAsync(w.Manager);
        using var _m = moderator;
        var phone = Phone();
        var leadId = (await IntakeLeadAsync(moderator, phone, w.Sales.StaffId)).Id();
        var lead = await LeadAsync(w.SalesClient, leadId);
        var converted = await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/leads/{leadId}/convert", CrmFixtures.Conversion(phone, "منى سمير"), lead.Version()),
            HttpStatusCode.Created);
        var patientId = converted.GetProperty("patientId").GetGuid();
        var afterConversion = await LeadAsync(w.SalesClient, leadId);
        Assert.Equal("منى سمير", afterConversion.GetProperty("name").GetString()); // the Lead takes the real name it was converted under
        Assert.Equal(JsonValueKind.Null, afterConversion.GetProperty("booking").ValueKind);
        Assert.Equal("lead.booking_required", (await Http.ProblemAsync(await w.SalesClient.PostAsync($"/api/sales/leads/{leadId}/contacts",
            new { outcome = "InterestedBooked" }), HttpStatusCode.UnprocessableEntity)).Code());

        var appointment = await Task3.BookAsync(w.SalesClient, patientId, w.Doctor.StaffId, await Task3.ClinicTomorrowNoonAsync(fixture));
        var booked = await LeadAsync(w.SalesClient, leadId);
        Assert.Equal(appointment.Id(), booked.GetProperty("booking").GetProperty("appointmentId").GetGuid());
        var recorded = await ContactAsync(w.SalesClient, leadId, "InterestedBooked");
        Assert.Equal("InterestedBooked", recorded.GetProperty("lastContactOutcome").GetString());
        Assert.Equal("Converted", recorded.GetProperty("status").GetString()); // the lifecycle status stays Converted
        Assert.Equal(appointment.Id(), (await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/leads/{leadId}/contacts"))).EnumerateArray().First()
            .GetProperty("appointmentId").GetGuid());

        // A second conversion is refused; the patient exists once.
        await Http.ProblemAsync(await w.SalesClient.PostAsync($"/api/sales/leads/{leadId}/convert", CrmFixtures.Conversion(phone), recorded.Version()), HttpStatusCode.Conflict);
        Assert.Equal(1, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM patients.patient_contacts WHERE phone = '{phone}'"));

        // Once the appointment is cancelled the Lead no longer reads as booked.
        await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{appointment.Id()}/status", new { status = "Cancelled", reason = "اعتذر" }, appointment.Version()));
        Assert.Equal(JsonValueKind.Null, (await LeadAsync(w.SalesClient, leadId)).GetProperty("booking").ValueKind);
    }

    [Fact] // 59, 64: reassignment tells the previous and the new owner once; changes by someone else tell the owner at most once a day
    public async Task Reassignment_and_changes_by_others_notify_the_right_owner_once()
    {
        using var w = await Task3.WorldAsync(fixture);
        var other = await fixture.CreateSalesAsync(w.Manager);
        using var otherClient = await fixture.LoginAsync(other.UserName);
        var lead = await CrmFixtures.CreateLeadAsync(w.SalesClient);
        var leadId = lead.Id();
        Assert.Equal(1, await CountAsync($"related_entity_id = '{leadId}' AND notification_type = 'LeadAssigned' AND recipient_user_id = '{w.Sales.UserId}'"));

        // The Manager edits it twice the same day: the owner is told once.
        var current = await LeadAsync(w.Manager, leadId);
        var edited = await Http.JsonAsync(await w.Manager.PutAsync($"/api/sales/leads/{leadId}", CrmFixtures.LeadUpdate(current, "Interested", "ملاحظة"), current.Version()));
        await Http.JsonAsync(await w.Manager.PutAsync($"/api/sales/leads/{leadId}", CrmFixtures.LeadUpdate(edited, "Interested", "ملاحظة ثانية"), edited.Version()));
        Assert.Equal(1, await CountAsync($"related_entity_id = '{leadId}' AND notification_type = 'LeadUpdated' AND recipient_user_id = '{w.Sales.UserId}'"));
        // The owner's own contact never notifies the owner.
        await ContactAsync(w.SalesClient, leadId, "NoAnswer");
        Assert.Equal(1, await CountAsync($"related_entity_id = '{leadId}' AND notification_type = 'LeadUpdated'"));

        var before = await LeadAsync(w.Manager, leadId);
        await Http.JsonAsync(await w.Manager.PostAsync($"/api/manager/leads/{leadId}/reassign", new { salesEmployeeId = other.StaffId }, before.Version()));
        Assert.Equal(1, await CountAsync($"related_entity_id = '{leadId}' AND notification_type = 'LeadReassignedAway' AND recipient_user_id = '{w.Sales.UserId}'"));
        Assert.Equal(1, await CountAsync($"related_entity_id = '{leadId}' AND notification_type = 'LeadAssigned' AND recipient_user_id = '{other.UserId}'"));
        Assert.Equal(0, await CountAsync($"related_entity_id = '{leadId}' AND notification_type = 'LeadReassignedAway' AND recipient_user_id = '{other.UserId}'"));
        // Ownership moved with it.
        await Http.ProblemAsync(await w.SalesClient.GetAsync($"/api/sales/leads/{leadId}"), HttpStatusCode.NotFound);
        Assert.Equal(leadId, (await LeadAsync(otherClient, leadId)).Id());
        // The Original Sales attribution never moves.
        Assert.Equal(w.Sales.StaffId.ToString(), await fixture.Database.ScalarAsync<string>($"SELECT original_sales_employee_id::text FROM crm.leads WHERE id = '{leadId}'"));
    }

    // ---------- scheduling notifications ----------

    [Fact] // 60, 61, 65, 66: appointment changes by someone else reach the patient's own Sales employee; routine Reception work broadcasts nothing
    public async Task Appointment_changes_by_others_reach_the_patients_own_sales_employee_only()
    {
        using var w = await Task3.WorldAsync(fixture);
        var other = await fixture.CreateSalesAsync(w.Manager);
        var tomorrowNoon = await Task3.ClinicTomorrowNoonAsync(fixture);
        // w.Patient was registered by w.Sales, who is therefore responsible for it.
        var byManager = await Task3.BookAsync(w.Manager, w.Patient.Id, w.Doctor.StaffId, tomorrowNoon, reason: "سبب خاص بالحجز", audience: "manager");
        Assert.Equal(1, await CountAsync($"related_entity_id = '{byManager.Id()}' AND notification_type = 'AppointmentBooked' AND recipient_user_id = '{w.Sales.UserId}'"));
        Assert.Equal(0, await CountAsync($"related_entity_id = '{byManager.Id()}' AND recipient_user_id = '{other.UserId}'"));
        Assert.Equal(0, await CountAsync($"related_entity_id = '{byManager.Id()}' AND row_to_json(notifications)::text LIKE '%سبب خاص%'"));

        // The owner's own booking notifies nobody.
        var bySales = await Task3.BookAsync(w.SalesClient, w.Patient.Id, w.Doctor.StaffId, tomorrowNoon.AddHours(1));
        Assert.Equal(0, await CountAsync($"related_entity_id = '{bySales.Id()}'"));

        // Reschedule and cancel by the Manager: told on the new appointment, then on the cancellation.
        var moved = await Http.JsonAsync(await w.Manager.PostAsync($"/api/manager/appointments/{byManager.Id()}/reschedule",
            new { startAt = tomorrowNoon.AddDays(1), durationMinutes = 30, rescheduleReason = "طلب المريض" }, byManager.Version()), HttpStatusCode.Created);
        Assert.Equal(1, await CountAsync($"related_entity_id = '{moved.Id()}' AND notification_type = 'AppointmentRescheduled' AND recipient_user_id = '{w.Sales.UserId}'"));
        await Http.JsonAsync(await w.Manager.PostAsync($"/api/manager/appointments/{moved.Id()}/status", new { status = "Cancelled", reason = "اعتذر" }, moved.Version()));
        Assert.Equal(1, await CountAsync($"related_entity_id = '{moved.Id()}' AND notification_type = 'AppointmentCancelled' AND recipient_user_id = '{w.Sales.UserId}'"));

        // A patient without a Sales employee of their own: a Manager booking tells every active Sales user; a Reception booking tells nobody.
        var unowned = await PatientFixtures.RegisterAsync(w.Manager, new
        {
            fullName = "مريض بدون مسؤول", dateOfBirth = "1985-03-03", phone = Phone(), whatsapp = (string?)null, email = (string?)null, address = (string?)null, crmNotes = (string?)null,
        }, "manager");
        var unownedByManager = await Task3.BookAsync(w.Manager, unowned.Id, w.Doctor.StaffId, tomorrowNoon.AddHours(2), audience: "manager");
        Assert.Equal(1, await CountAsync($"related_entity_id = '{unownedByManager.Id()}' AND recipient_user_id = '{w.Sales.UserId}'"));
        Assert.Equal(1, await CountAsync($"related_entity_id = '{unownedByManager.Id()}' AND recipient_user_id = '{other.UserId}'"));
        var unownedBySales = await Task3.BookAsync(w.SalesClient, unowned.Id, w.Doctor.StaffId, tomorrowNoon.AddHours(3));
        Assert.Equal(0, await CountAsync($"related_entity_id = '{unownedBySales.Id()}'"));

        // A refused booking notifies nobody.
        var refusedBefore = await CountAsync($"recipient_user_id = '{w.Sales.UserId}'");
        await Http.ProblemAsync(await w.Manager.PostAsync("/api/manager/appointments",
            new { patientId = w.Patient.Id, doctorId = Guid.NewGuid(), startAt = tomorrowNoon, durationMinutes = 30, reason = "x" }), HttpStatusCode.BadRequest);
        Assert.Equal(refusedBefore, await CountAsync($"recipient_user_id = '{w.Sales.UserId}'"));

        // The Doctor's next appointment and a working-hours change reach Reception; the Doctor has no inbox.
        var (visitId, _, _) = await Task3.PricedVisitAsync(fixture, w);
        var next = await Http.JsonAsync(await w.DoctorClient.PostAsync("/api/doctor/appointments/follow-up",
            new { visitId, startAt = tomorrowNoon.AddDays(7), durationMinutes = 30, reason = "استكمال علاج العصب", kind = "Standard" }), HttpStatusCode.Created);
        Assert.Equal(1, await CountAsync($"related_entity_id = '{next.Id()}' AND notification_type = 'DoctorNextAppointment' AND recipient_user_id = '{w.Sales.UserId}'"));
        await Http.JsonAsync(await w.Manager.PutAsync($"/api/manager/doctors/{w.Doctor.StaffId}/working-hours",
            new { ranges = new[] { new { weekday = 0, start = "09:00", end = "17:00" } } }));
        Assert.Equal(1, await CountAsync($"related_entity_id = '{w.Doctor.StaffId}' AND notification_type = 'DoctorScheduleChanged' AND recipient_user_id = '{other.UserId}'"));
        await Http.ProblemAsync(await w.DoctorClient.GetAsync("/api/me/notifications"), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await w.DoctorClient.GetAsync("/api/me/notifications/stream"), HttpStatusCode.Forbidden);
        Assert.Equal(0, await CountAsync($"recipient_user_id = '{w.Doctor.UserId}'"));
    }

    [Fact] // 10 / 66: a finalized Visit that leaves a balance tells the patient's Sales employee — ids only, never the amount or the treatment
    public async Task A_balance_left_by_a_finalized_visit_reaches_the_patients_sales_employee()
    {
        using var w = await Task3.WorldAsync(fixture);
        var (visitId, _, _) = await Task3.PricedVisitAsync(fixture, w);
        await Task3.FinalizeAsync(w.DoctorClient, visitId);
        Assert.Equal(1, await CountAsync($"related_entity_id = '{visitId}' AND notification_type = 'PatientBalanceDue' AND recipient_user_id = '{w.Sales.UserId}'"));
        Assert.Equal(0, await CountAsync($"related_entity_id = '{visitId}' AND (row_to_json(notifications)::text LIKE '%1500%' OR row_to_json(notifications)::text LIKE '%RootCanal%')"));
    }

    [Fact] // the live inbox stream: Sales receives the figure; Doctor and Moderator are refused
    public async Task The_inbox_stream_pushes_the_figure_to_sales_and_refuses_other_roles()
    {
        using var w = await Task3.WorldAsync(fixture);
        var (moderator, _) = await ModeratorAsync(w.Manager);
        using var _m = moderator;
        await IntakeLeadAsync(moderator, Phone(), w.Sales.StaffId);
        var stream = await w.SalesClient.GetAsync("/api/me/notifications/stream"); // the stream ends after a few seconds in tests
        Assert.Equal(HttpStatusCode.OK, stream.StatusCode);
        Assert.Equal("text/event-stream", stream.Content.Headers.ContentType?.MediaType);
        var body = await stream.Content.ReadAsStringAsync();
        Assert.Contains("event: inbox", body, StringComparison.Ordinal);
        Assert.Contains("\"latestType\":\"LeadAssigned\"", body, StringComparison.Ordinal);
        await Http.ProblemAsync(await moderator.GetAsync("/api/me/notifications/stream"), HttpStatusCode.Forbidden);
    }

    // ---------- Daily Sheet ----------

    [Fact] // 67–70, 76–91: the sheet fills itself from confirmation, arrival, treatment, finalization and payments; totals follow the ledger
    public async Task The_daily_sheet_follows_the_day_from_confirmation_to_payment()
    {
        using var w = await Task3.WorldAsync(fixture);
        await Task4.SetLabPercentageAsync(w.Manager, "20.00");
        var today = ClinicToday();
        var appointment = await Task3.BookAsync(w.SalesClient, w.Patient.Id, w.Doctor.StaffId, Task3.Now(fixture));

        // Booked only: not on the sheet. Confirmed: on it, with no treatment and no money.
        Assert.Null(SheetRow(await SheetAsync(w.SalesClient, today), appointment.Id()));
        await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{appointment.Id()}/status", new { status = "Confirmed", reason = (string?)null }, appointment.Version()));
        var confirmed = SheetRow(await SheetAsync(w.SalesClient, today), appointment.Id())!.Value;
        Assert.Equal(w.PatientName, confirmed.GetProperty("patient").GetProperty("fullName").GetString());
        Assert.Equal(w.PatientPhone, confirmed.GetProperty("phone").GetString());
        Assert.Equal(0, confirmed.GetProperty("procedures").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, confirmed.GetProperty("cost").ValueKind);
        Assert.Equal(JsonValueKind.Null, confirmed.GetProperty("arrivedAt").ValueKind); // confirmed is not arrived
        Assert.Equal(0m, confirmed.Money("cash"));
        Assert.DoesNotContain((await Http.JsonAsync(await w.DoctorClient.GetAsync("/api/doctor/queue"))).EnumerateArray(),
            q => q.GetProperty("appointmentId").GetGuid() == appointment.Id());

        // Arrival: the same single row, now arrived; the Doctor's queue has the patient.
        await Http.ExpectAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{appointment.Id()}/arrival"), HttpStatusCode.Created);
        var sheet = await SheetAsync(w.SalesClient, today);
        Assert.Single(sheet.GetProperty("rows").EnumerateArray(), r => r.GetProperty("patient").GetProperty("id").GetGuid() == w.Patient.Id);
        Assert.NotEqual(JsonValueKind.Null, SheetRow(sheet, appointment.Id())!.Value.GetProperty("arrivedAt").ValueKind);
        Assert.Contains((await Http.JsonAsync(await w.DoctorClient.GetAsync("/api/doctor/queue"))).EnumerateArray(), q => q.GetProperty("appointmentId").GetGuid() == appointment.Id());

        // Two treatments and a consultation fee in one Visit: one row; the price appears only after finalization.
        var visit = await Task3.StartVisitAsync(w.DoctorClient, w.Patient.Id, appointment.Id());
        var rootCanal = (await Task3.AddTreatmentAsync(w.DoctorClient, visit.Id(), "RootCanal", ["16"])).LastTreatment();
        await Task3.PriceAsync(w.DoctorClient, rootCanal.GetProperty("recordId").GetGuid(), "1500.00");
        var filling = (await Task3.AddTreatmentAsync(w.DoctorClient, visit.Id(), "Filling", ["26"], new { filling_type = "GIC" })).LastTreatment();
        await Task3.PriceAsync(w.DoctorClient, filling.GetProperty("recordId").GetGuid(), "400.00");
        var current = await Task3.GetVisitAsync(w.DoctorClient, visit.Id());
        await Http.JsonAsync(await w.DoctorClient.PutAsync($"/api/doctor/visits/{visit.Id()}", new { clinicalNotes = "ملاحظة سريرية خاصة", consultationFee = "150.00" }, current.Version()));
        var inTreatment = SheetRow(await SheetAsync(w.SalesClient, today), appointment.Id())!.Value;
        Assert.Equal(2, inTreatment.GetProperty("procedures").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, inTreatment.GetProperty("cost").ValueKind);
        Assert.Equal("InTreatment", inTreatment.GetProperty("appointmentStatus").GetString());

        await Task3.FinalizeAsync(w.DoctorClient, visit.Id());
        var finalized = SheetRow(await SheetAsync(w.SalesClient, today), appointment.Id())!.Value;
        Assert.Equal(1900m, finalized.Money("cost"));         // the patient price of the treatments
        Assert.Equal(150m, finalized.Money("consultation"));  // counted once, apart
        Assert.Equal(2050m, finalized.Money("remaining"));
        Assert.Equal(["علاج عصب", "حشو"], finalized.GetProperty("procedures").EnumerateArray().Select(p => p.GetProperty("name").GetString()));
        Assert.Equal(w.Sales.StaffId.ToString(), await fixture.Database.ScalarAsync<string>($"SELECT responsible_sales_employee_id::text FROM patients.patient_contacts WHERE patient_id = '{w.Patient.Id}'"));
        Assert.False(string.IsNullOrEmpty(finalized.GetProperty("salesName").GetString()));
        Assert.False(finalized.GetProperty("salesIsOriginal").GetBoolean()); // a direct patient: responsibility, not commission attribution

        // Payments by method: one row, the money split Cash / InstaPay / Visa; each payment counted once.
        var charges = (await Task4.BalanceAsync(w.SalesClient, w.Patient.Id)).GetProperty("charges").EnumerateArray().ToList();
        var rootCharge = charges.Single(c => c.Money("billed") == 1500m).Id();
        var fee = charges.Single(c => c.Money("billed") == 150m).Id();
        var cash = await PayAsync(w.SalesClient, w.Patient.Id, "1000.00", "Cash", rootCharge);
        await PayAsync(w.SalesClient, w.Patient.Id, "500.00", "InstaPay", rootCharge);
        await PayAsync(w.SalesClient, w.Patient.Id, "150.00", "Visa", fee);
        var paid = await SheetAsync(w.SalesClient, today);
        var row = SheetRow(paid, appointment.Id())!.Value;
        Assert.Equal(1000m, row.Money("cash"));
        Assert.Equal(500m, row.Money("instaPay"));
        Assert.Equal(150m, row.Money("card"));
        Assert.Equal(400m, row.Money("remaining"));
        Assert.Equal(400m, row.Money("patientOutstanding"));

        // A refund of the day is negative money of the day; the row and the totals stay consistent with the ledger.
        var allocation = cash.GetProperty("allocations").EnumerateArray().Single().GetProperty("allocationId").GetGuid();
        await Http.JsonAsync(await w.Manager.PostKeyedAsync($"/api/manager/payments/{cash.GetProperty("paymentId").GetGuid()}/refund",
            new { allocations = new[] { new { allocationId = allocation, amount = "200.00" } }, creditAmount = "0.00", reason = "استرداد جزئي" }));
        var refunded = await SheetAsync(w.SalesClient, today);
        row = SheetRow(refunded, appointment.Id())!.Value;
        Assert.Equal(800m, row.Money("cash"));
        Assert.Equal(600m, row.Money("remaining"));

        // The day's money from the ledger and the expenses: total income = grosscash + instapay / V.C; netcash = grosscash − expenses.
        var category = (await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/expenses/allowed-categories"))).EnumerateArray().First().GetProperty("id").GetString();
        await Http.JsonAsync(await w.SalesClient.PostAsync("/api/sales/expenses", new { categoryId = category, amount = "120.00", specification = "قطن", notes = (string?)null }),
            HttpStatusCode.Created);
        var summary = (await SheetAsync(w.SalesClient, today)).GetProperty("summary");
        var day = await fixture.Database.ColumnAsync($"""
            SELECT payment_method_code || '=' || sum(amount) FROM finance.payments WHERE (paid_at AT TIME ZONE 'Africa/Cairo')::date = '{today:yyyy-MM-dd}'
            GROUP BY payment_method_code ORDER BY payment_method_code
            """);
        decimal Day(string method) => day.Where(d => d.StartsWith(method + "=", StringComparison.Ordinal)).Select(d => decimal.Parse(d[(method.Length + 1)..], System.Globalization.CultureInfo.InvariantCulture)).Sum();
        var expenses = await fixture.Database.ScalarAsync<decimal>($"SELECT COALESCE(sum(amount), 0) FROM expenses.clinic_expenses WHERE expense_date = '{today:yyyy-MM-dd}'");
        Assert.Equal(Day("Cash"), summary.Money("grossCash"));
        Assert.Equal(Day("InstaPay") + Day("Visa"), summary.Money("electronic"));
        Assert.Equal(expenses, summary.Money("expenses"));
        Assert.Equal(summary.Money("grossCash") + summary.Money("electronic"), summary.Money("totalIncome"));
        Assert.Equal(summary.Money("grossCash") - summary.Money("expenses"), summary.Money("netCash"));

        // Privacy: Reception's sheet has no clinical note, no lab / material cost, no Doctor share; the Doctor and the Moderator are refused.
        var text = (await SheetAsync(w.SalesClient, today)).GetRawText();
        foreach (var hidden in new[] { "ملاحظة سريرية خاصة", "labAmount", "doctorShare", "percentage", "fixedLab", "\"teeth\"" })
        {
            Assert.DoesNotContain(hidden, text, StringComparison.Ordinal);
        }

        await Http.ProblemAsync(await w.DoctorClient.GetAsync("/api/sales/daily-sheet"), HttpStatusCode.Forbidden);
        Assert.Equal(today.ToString("yyyy-MM-dd"), (await Http.JsonAsync(await w.Manager.GetAsync("/api/manager/daily-sheet"))).GetProperty("date").GetString());
    }

    [Fact] // 71–73, 88: a no-show shows no treatment; a rescheduled appointment moves to its new date; a payment for old work is its own row
    public async Task The_daily_sheet_shows_no_shows_reschedules_and_payments_for_earlier_work_honestly()
    {
        using var w = await Task3.WorldAsync(fixture);
        await Task4.SetLabPercentageAsync(w.Manager, "20.00"); // own setup: the treatment collection below needs a lab rate (order-independent)
        var today = ClinicToday();
        var noShow = await Task3.BookAsync(w.SalesClient, w.Patient.Id, w.Doctor.StaffId, Task3.Now(fixture));
        var confirmedNoShow = await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{noShow.Id()}/status", new { status = "Confirmed", reason = (string?)null }, noShow.Version()));
        await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{noShow.Id()}/status", new { status = "NoShow", reason = (string?)null }, confirmedNoShow.Version()));
        var row = SheetRow(await SheetAsync(w.SalesClient, today), noShow.Id())!.Value;
        Assert.Equal("NoShow", row.GetProperty("appointmentStatus").GetString());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("arrivedAt").ValueKind);
        Assert.Equal(0, row.GetProperty("procedures").GetArrayLength());
        await Http.ProblemAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{noShow.Id()}/arrival"), HttpStatusCode.UnprocessableEntity); // no arrival after No Show

        var second = await Task3.BookAsync(w.SalesClient, w.Patient.Id, w.Doctor.StaffId, Task3.Now(fixture).AddMinutes(45));
        var confirmed = await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{second.Id()}/status", new { status = "Confirmed", reason = (string?)null }, second.Version()));
        Assert.NotNull(SheetRow(await SheetAsync(w.SalesClient, today), second.Id()));
        var tomorrowNoon = await Task3.ClinicTomorrowNoonAsync(fixture);
        var moved = await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{second.Id()}/reschedule",
            new { startAt = tomorrowNoon, durationMinutes = 30, rescheduleReason = "طلب المريض" }, confirmed.Version()), HttpStatusCode.Created);
        Assert.Null(SheetRow(await SheetAsync(w.SalesClient, today), second.Id()));
        var movedConfirmed = await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{moved.Id()}/status", new { status = "Confirmed", reason = (string?)null }, moved.Version()));
        Assert.NotNull(SheetRow(await SheetAsync(w.SalesClient, today.AddDays(1)), movedConfirmed.Id()));
        Assert.Equal(1, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM scheduling.appointments WHERE previous_appointment_id = '{second.Id()}'"));

        // A patient who only pays today, for work done on another day, has a «Collection» row: the money belongs to today.
        var payer = await PatientFixtures.RegisterAsync(w.SalesClient);
        var line = await Task4.FinalizedLineAsync(fixture, w.DoctorClient, w.SalesClient, payer.Id, w.Doctor.StaffId, price: "700.00");
        await Http.ExpectAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{(await fixture.Database.ScalarAsync<Guid>(
            $"SELECT appointment_id FROM clinical.visits WHERE id = '{line.VisitId}'"))}/arrival/void"), HttpStatusCode.NoContent);
        await fixture.Database.ExecuteAsync($"""
            UPDATE scheduling.appointments SET start_at = start_at - interval '20 days' WHERE id = (SELECT appointment_id FROM clinical.visits WHERE id = '{line.VisitId}');
            UPDATE clinical.visits SET started_at = started_at - interval '20 days' WHERE id = '{line.VisitId}';
            """);
        await PayAsync(w.SalesClient, payer.Id, "300.00", "Cash", line.ChargeId);
        var collection = (await SheetAsync(w.SalesClient, today)).GetProperty("rows").EnumerateArray()
            .Single(r => r.GetProperty("patient").GetProperty("id").GetGuid() == payer.Id);
        Assert.Equal("Collection", collection.GetProperty("kind").GetString());
        Assert.Equal(300m, collection.Money("cash"));
        Assert.Equal(400m, collection.Money("patientOutstanding"));
        Assert.Equal(0, collection.GetProperty("procedures").GetArrayLength()); // no treatment is shown as done today
    }

    // ---------- the commission Arrival gate ----------

    [Fact] // 92–101, 103: booking, confirming or missing never earns commission; real presence does, once; Walk-In never
    public async Task Sales_commission_needs_the_patient_to_have_really_come_to_the_clinic()
    {
        using var w = await Task3.WorldAsync(fixture);
        await Task4.SetLabPercentageAsync(w.Manager, "20.00");
        var month = TimeZoneInfo.ConvertTime(fixture.Factory.Clock.UtcNow, Cairo).ToString("yyyy-MM");

        // A: assigned only. B: booked, confirmed, then No Show. Both never came.
        var leadA = await CrmFixtures.CreateLeadAsync(w.SalesClient);
        var patientB = await Task4.LeadPatientAsync(w.SalesClient);
        var b = await Task3.BookAsync(w.SalesClient, patientB, w.Doctor.StaffId, Task3.Now(fixture));
        var bConfirmed = await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{b.Id()}/status", new { status = "Confirmed", reason = (string?)null }, b.Version()));
        await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{b.Id()}/status", new { status = "NoShow", reason = (string?)null }, bConfirmed.Version()));
        // B pays an advance before ever coming: Patient Credit, not treatment money (no allocation, no commission).
        await PayAsync(w.SalesClient, patientB, "300.00", "Cash");

        // C: arrived (twice: an arrival voided and recorded again) and treated, then paid — eligible once per collection.
        var patientC = await Task4.LeadPatientAsync(w.SalesClient);
        var lineC = await Task4.FinalizedLineAsync(fixture, w.DoctorClient, w.SalesClient, patientC, w.Doctor.StaffId, price: "2000.00", consultationFee: "300.00");
        var appointmentC = await fixture.Database.ScalarAsync<Guid>($"SELECT appointment_id FROM clinical.visits WHERE id = '{lineC.VisitId}'");
        await Http.ExpectAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{appointmentC}/arrival/void"), HttpStatusCode.NoContent);
        // Owner decision O46: only the examination fee (كشف) earns commission — 300 of the 1,300 collected.
        await Task4.PayAsync(w.SalesClient, patientC, "1300.00", (lineC.ChargeId, "1000.00"), (lineC.ConsultationChargeId!.Value, "300.00"));

        // D: no arrival was recorded, but the Doctor finalized a Visit — presence by a finalized Visit; paid → eligible.
        var patientD = await Task4.LeadPatientAsync(w.SalesClient);
        var visitD = await Task3.StartVisitAsync(w.DoctorClient, patientD);
        var recordD = (await Task3.AddTreatmentAsync(w.DoctorClient, visitD.Id(), "RootCanal", ["36"])).LastTreatment().GetProperty("recordId").GetGuid();
        await Task3.PriceAsync(w.DoctorClient, recordD, "400.00");
        var currentD = await Task3.GetVisitAsync(w.DoctorClient, visitD.Id());
        await Http.JsonAsync(await w.DoctorClient.PutAsync($"/api/doctor/visits/{visitD.Id()}", new { clinicalNotes = (string?)null, consultationFee = "100.00" }, currentD.Version()));
        await Task3.FinalizeAsync(w.DoctorClient, visitD.Id());
        var chargesD = (await Task4.BalanceAsync(w.SalesClient, patientD)).GetProperty("charges").EnumerateArray().ToList();
        var chargeD = chargesD.Single(c => c.GetProperty("kind").GetString() == "Treatment").Id();
        var examD = chargesD.Single(c => c.GetProperty("kind").GetString() == "Consultation").Id();
        await Task4.PayAsync(w.SalesClient, patientD, "500.00", (chargeD, "400.00"), (examD, "100.00"));

        // F: arrived, treated WITHOUT an examination fee and paid for the treatment — no examination fee, no commission (O46).
        var patientF = await Task4.LeadPatientAsync(w.SalesClient);
        var lineF = await Task4.FinalizedLineAsync(fixture, w.DoctorClient, w.SalesClient, patientF, w.Doctor.StaffId, price: "700.00");
        Assert.Null(lineF.ConsultationChargeId);
        await Task4.PayAsync(w.SalesClient, patientF, "700.00", (lineF.ChargeId, "700.00"));

        // E: arrived (arrival recorded), nothing collected yet.
        var patientE = await Task4.LeadPatientAsync(w.SalesClient);
        var e = await Task3.BookAsync(w.SalesClient, patientE, w.Doctor.StaffId, Task3.Now(fixture));
        await Http.ExpectAsync(await w.SalesClient.PostAsync($"/api/sales/appointments/{e.Id()}/arrival"), HttpStatusCode.Created);

        // Walk-In: treated and paid, never commission.
        var walkIn = await Task4.FinalizedLineAsync(fixture, w.DoctorClient, w.SalesClient, w.Patient.Id, w.Doctor.StaffId, price: "500.00");
        await Task4.PayAsync(w.SalesClient, w.Patient.Id, "500.00", (walkIn.ChargeId, "500.00"));

        // The payroll items: exactly C's and D's EXAMINATION-FEE collections at the employee's 5% — treatment money (C, D, F) earns nothing.
        var draft = await Http.JsonAsync(await w.Manager.PostAsync("/api/manager/payroll/sales/drafts", new { salesEmployeeId = w.Sales.StaffId, month }), HttpStatusCode.Created);
        var payroll = await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/payroll/sales/{draft.Id()}"));
        var items = payroll.GetProperty("commissionItems").EnumerateArray()
            .Select(i => $"{Task4.M(i.Money("baseAmount"))}@{Task4.M(i.Money("percentage"))}={Task4.M(i.Money("commission"))}").Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["100.00@5.00=5.00", "300.00@5.00=15.00"], items);
        Assert.Equal(20m, payroll.Money("commissionTotal"));

        // The Manager's audit says where each one stands.
        var audit = await Http.JsonAsync(await w.Manager.GetAsync("/api/manager/reports/commission-eligibility"));
        string StateOf(Guid id) => audit.GetProperty("rows").EnumerateArray().Single(r => r.Id() == id).GetProperty("state").GetString()!;
        Assert.Equal("LeadNeverArrived", StateOf(leadA.Id()));
        Assert.Equal("ConfirmedNeverArrived", StateOf(patientB));
        Assert.Equal("ArrivedEligible", StateOf(patientC));
        Assert.Equal("ArrivedEligible", StateOf(patientD));
        Assert.Equal("ArrivedNoCollection", StateOf(patientE));
        Assert.Equal("ArrivedNoCollection", StateOf(patientF)); // treatment money only: nothing commissionable collected
        Assert.DoesNotContain(audit.GetProperty("rows").EnumerateArray(), r => r.Id() == w.Patient.Id); // Walk-In: a total only
        Assert.True(audit.GetProperty("walkInPatients").GetInt32() >= 1);
        await Http.ProblemAsync(await w.SalesClient.GetAsync("/api/manager/reports/commission-eligibility"), HttpStatusCode.Forbidden);

        // The Manager's Sales report agrees with the payroll (same rule, same money).
        var today = ClinicToday();
        var report = await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/reports/sales-performance?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}"));
        var mine = report.GetProperty("employees").EnumerateArray().Single(r => r.GetProperty("salesEmployeeId").GetGuid() == w.Sales.StaffId);
        Assert.Equal(20m, mine.Money("commissionAccrued"));
        Assert.Equal(400m, mine.Money("leadSourcedCollected")); // the commission base: examination fees collected (300 + 100)
    }
}
