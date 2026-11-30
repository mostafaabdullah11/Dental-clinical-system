using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Clinical;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.Patients;

/// <summary>
/// Owner correction 2026-11-05: Sales / Reception registers patients again (the Moderator keeps its intake). A patient never needs an
/// appointment: «حفظ المريض فقط» registers only; «حفظ وحجز موعد» registers first and then books through the one booking route with its
/// unchanged rules, so a refused or abandoned booking keeps the patient and a retry books without registering it again.
/// </summary>
public sealed class SalesRegistrationBookingTests(ApiFixture fixture)
{
    private static string Phone() => "0151" + Random.Shared.Next(1_000_000, 9_999_999);

    [Fact]
    public async Task Save_only_registers_a_walk_in_patient_without_an_appointment_first_in_recent_patients()
    {
        using var manager = await fixture.ManagerAsync();
        var sales = await fixture.CreateSalesAsync(manager);
        using var client = await fixture.LoginAsync(sales.UserName);
        var phone = Phone();
        var name = "مريض حفظ فقط " + Guid.NewGuid().ToString("N")[..6];

        var created = await Http.JsonAsync(await client.PostAsync("/api/sales/patients", new { fullName = name, ageYearsRecorded = 30, phone }),
            HttpStatusCode.Created);
        var id = created.Id();

        // Registration only, and the same origin rule as ever: Walk-In, no Original Sales, no Lead — so no commission attribution.
        Assert.Equal(0, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM scheduling.appointments WHERE patient_id = '{id}'"));
        Assert.Equal($"WalkIn||{sales.StaffId}", await fixture.Database.ScalarAsync<string>($"""
            SELECT patient_source || '|' || coalesce(original_sales_employee_id::text, '') || '|' || responsible_sales_employee_id
            FROM patients.patient_contacts WHERE patient_id = '{id}'
            """));
        Assert.Equal(0, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM crm.leads WHERE converted_patient_id = '{id}' OR phone = '{phone}'"));

        // Immediately first in «آخر المرضى», found by phone, and its file opens.
        // «آخر المرضى» is clinic-wide and newest first; test classes running in parallel on the shared database may register patients
        // in the same instant (CI on Linux did), so the new patient must be among the newest — not necessarily the very first row.
        var recent = await Http.JsonAsync(await client.GetAsync("/api/sales/patients/recent?page=1&pageSize=50"));
        Assert.Contains(recent.Items(), p => p.Id() == id);
        var found = await Http.JsonAsync(await client.PostAsync("/api/sales/patients/search", new { query = phone, page = 1, pageSize = 10 }));
        Assert.Contains(found.Items(), p => p.Id() == id);
        Assert.Equal(name, (await Http.JsonAsync(await client.GetAsync($"/api/sales/patients/{id}"))).GetProperty("fullName").GetString());
    }

    [Fact]
    public async Task Save_and_book_registers_first_then_books_with_the_existing_rules_and_a_failed_booking_keeps_the_patient()
    {
        using var w = await Task3.WorldAsync(fixture);
        var name = "مريض حفظ وحجز " + Guid.NewGuid().ToString("N")[..6];
        var patient = await Http.JsonAsync(await w.SalesClient.PostAsync("/api/sales/patients",
            new { fullName = name, dateOfBirth = "1992-04-10", phone = Phone() }), HttpStatusCode.Created);
        var id = patient.Id();
        var tomorrow = await Task3.ClinicTomorrowNoonAsync(fixture);

        // A refused booking (the unchanged booking validation) books nothing and leaves the registered patient untouched.
        var refused = await Http.ProblemAsync(await w.SalesClient.PostAsync("/api/sales/appointments",
            new { patientId = id, doctorId = w.Doctor.StaffId, startAt = tomorrow, durationMinutes = 0, reason = "" }), HttpStatusCode.BadRequest);
        Assert.NotEmpty(refused.FieldCodes("durationMinutes"));
        Assert.Equal("1|0", await fixture.Database.ScalarAsync<string>($"""
            SELECT (SELECT count(*) FROM patients.patients WHERE full_name = '{name}') || '|' ||
                   (SELECT count(*) FROM scheduling.appointments WHERE patient_id = '{id}')
            """));

        // An abandoned booking is simply no booking call: the patient exists without an appointment. The retry books the same patient.
        var appointment = await Task3.BookAsync(w.SalesClient, id, w.Doctor.StaffId, tomorrow, 30, "كشف أول");
        Assert.Equal("Scheduled", appointment.GetProperty("status").GetString()); // the current default of a new booking
        Assert.Equal("1|1", await fixture.Database.ScalarAsync<string>($"""
            SELECT (SELECT count(*) FROM patients.patients WHERE full_name = '{name}') || '|' ||
                   (SELECT count(*) FROM scheduling.appointments WHERE patient_id = '{id}')
            """));
        var forPatient = await Http.JsonAsync(await w.SalesClient.GetAsync($"/api/sales/appointments?patientId={id}"));
        Assert.Contains(forPatient.EnumerateArray(), a => a.Id() == appointment.Id());

        // The Doctor's working hours for that day come from the same availability route the booking form shows (Manager standing week /
        // published exception week); nothing about them changed.
        await Http.JsonAsync(await w.SalesClient.GetAsync(
            $"/api/sales/availability/slots?doctorId={w.Doctor.StaffId}&from={tomorrow:yyyy-MM-dd}&to={tomorrow:yyyy-MM-dd}"));
    }

    [Fact]
    public async Task Patient_creation_and_booking_follow_the_corrected_role_matrix()
    {
        string Roles(string key) => string.Join(',', fixture.Database.ColumnAsync(
            $"SELECT r.name FROM identity.role_permissions rp JOIN identity.roles r ON r.id = rp.role_id WHERE rp.permission_key = '{key}' ORDER BY 1").Result);
        Assert.Equal("MANAGER,SALES_RECEPTION", Roles("Patients.Register"));
        Assert.Equal("MODERATOR", Roles("Intake.Patients.Create"));
        Assert.Equal("MANAGER,SALES_RECEPTION", Roles("Scheduling.Appointments.Book"));
        Assert.Equal("MANAGER,SALES_RECEPTION", Roles("Crm.Leads.Create")); // Owner decision 2026-11-27: Sales creates its own Leads
        Assert.Equal("MODERATOR", Roles("Intake.Leads.Create"));

        using var manager = await fixture.ManagerAsync();
        var sales = await fixture.CreateSalesAsync(manager);
        var doctor = await fixture.CreateDoctorAsync(manager);
        using var salesClient = await fixture.LoginAsync(sales.UserName);
        using var doctorClient = await fixture.LoginAsync(doctor.UserName);
        using var moderator = await fixture.LoginAsync((await fixture.CreateModeratorAsync(manager)).UserName);
        var body = new { fullName = "مصفوفة الأدوار", dateOfBirth = "1990-01-01", phone = Phone() };

        // Create patient: Sales YES (no assignment field), Moderator YES (with its assignment), Manager YES, Doctor NO.
        await Http.JsonAsync(await salesClient.PostAsync("/api/sales/patients", body), HttpStatusCode.Created);
        var byModerator = await Http.JsonAsync(await moderator.PostAsync("/api/moderator/patients", new { body.fullName, body.dateOfBirth, body.phone,
            salesEmployeeId = sales.StaffId }), HttpStatusCode.Created);
        await Http.JsonAsync(await manager.PostAsync("/api/manager/patients", body), HttpStatusCode.Created);
        foreach (var url in new[] { "/api/sales/patients", "/api/manager/patients" })
        {
            await Http.ProblemAsync(await doctorClient.PostAsync(url, body), HttpStatusCode.Forbidden);
        }

        await Http.ProblemAsync(await doctorClient.PostAsync("/api/moderator/patients", new { body.fullName, body.dateOfBirth, body.phone,
            salesEmployeeId = sales.StaffId }), HttpStatusCode.Forbidden);

        // The Moderator keeps its intake only: it registers through its own route, never the Sales one, and books nothing.
        await Http.ProblemAsync(await moderator.PostAsync("/api/sales/patients", body), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await moderator.PostAsync("/api/sales/appointments", new { patientId = byModerator.Id(), doctorId = doctor.StaffId,
            startAt = await Task3.ClinicTomorrowNoonAsync(fixture), durationMinutes = 30, reason = "كشف" }), HttpStatusCode.Forbidden);

        // Create Lead (Owner decision 2026-11-27): Sales creates its own — never naming an owner, never through the Moderator intake.
        await Http.ProblemAsync(await salesClient.PostAsync("/api/sales/leads", new { name = "x", phone = Phone(), salesEmployeeId = sales.StaffId }),
            HttpStatusCode.BadRequest);
        await Http.ProblemAsync(await salesClient.PostAsync("/api/moderator/leads", new { name = "x", phone = Phone(), salesEmployeeId = sales.StaffId }),
            HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await doctorClient.PostAsync("/api/sales/leads", new { name = "x", salesEmployeeId = sales.StaffId }), HttpStatusCode.Forbidden);
    }
}
