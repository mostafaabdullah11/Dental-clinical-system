using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Clinical;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Infrastructure;
using Xunit;

namespace Clinic.IntegrationTests.CrossRole;

/// <summary>
/// Owner decision 2026-11-14: the Sales home's per-Doctor appointment tables read the existing appointment list, which now names the
/// patient's Sales employee («السيلز») with the Daily Sheet's rule — the Lead's Original Sales Employee, otherwise the responsible one.
/// Sales / Manager audiences only: the Doctor's appointment views never carry it.
/// </summary>
public sealed class DoctorTablesTests(ApiFixture fixture)
{
    private Task<string> SalesNameAsync(Guid staffId) =>
        fixture.Database.ScalarAsync<string>($"SELECT full_name FROM staff.sales_employees WHERE id = '{staffId}'")!;

    private static async Task<JsonElement> ListedAsync(ApiClient client, string audience, Guid appointmentId, DateTimeOffset start)
    {
        var url = $"/api/{audience}/appointments?from={Task3.Q(start.AddHours(-1))}&to={Task3.Q(start.AddHours(1))}";
        return (await Http.JsonAsync(await client.GetAsync(url))).EnumerateArray().Single(a => a.Id() == appointmentId);
    }

    [Fact]
    public async Task The_appointment_list_names_the_patients_sales_employee_like_the_daily_sheet_and_never_for_the_doctor()
    {
        using var w = await Task3.WorldAsync(fixture);
        var start = await Task3.ClinicTomorrowNoonAsync(fixture);

        // A Walk-In registered by Reception: the responsible (registering) employee.
        var walkIn = await Task3.BookAsync(w.SalesClient, w.Patient.Id, w.Doctor.StaffId, start);
        var listed = await ListedAsync(w.SalesClient, "sales", walkIn.Id(), start);
        Assert.Equal(await SalesNameAsync(w.Sales.StaffId), listed.GetProperty("salesName").GetString());
        Assert.Equal(w.Doctor.StaffId, listed.GetProperty("doctor").GetProperty("id").GetGuid());

        // A Lead-sourced patient keeps the Lead's Original Sales Employee, whoever books.
        var owner = await fixture.CreateSalesAsync(w.Manager);
        using var ownerClient = await fixture.LoginAsync(owner.UserName);
        var lead = await CrmFixtures.CreateLeadAsync(ownerClient);
        var current = await Http.JsonAsync(await ownerClient.GetAsync($"/api/sales/leads/{lead.Id()}"));
        var converted = await Http.JsonAsync(await ownerClient.PostAsync($"/api/sales/leads/{lead.Id()}/convert", CrmFixtures.Conversion(), current.Version()), HttpStatusCode.Created);
        var leadPatient = converted.GetProperty("patientId").GetGuid();
        var fromLead = await Task3.BookAsync(w.SalesClient, leadPatient, w.Doctor.StaffId, start.AddMinutes(30));
        Assert.Equal(await SalesNameAsync(owner.StaffId), (await ListedAsync(w.SalesClient, "sales", fromLead.Id(), start)).GetProperty("salesName").GetString());

        // The Manager's list carries the same name; the Doctor's own appointment list never carries any Sales employee.
        Assert.Equal(await SalesNameAsync(owner.StaffId), (await ListedAsync(w.Manager, "manager", fromLead.Id(), start)).GetProperty("salesName").GetString());
        var doctorView = await Task3.BodyAsync(await w.DoctorClient.GetAsync(
            $"/api/doctor/appointments?from={Task3.Q(start.AddHours(-1))}&to={Task3.Q(start.AddHours(1))}"));
        Assert.DoesNotContain("salesName", doctorView, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(await SalesNameAsync(owner.StaffId), doctorView, StringComparison.Ordinal);
    }
}
