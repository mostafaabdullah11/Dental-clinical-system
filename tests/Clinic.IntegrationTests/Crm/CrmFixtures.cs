using System.Net;
using System.Text.Json;
using Clinic.IntegrationTests.Infrastructure;
using Clinic.Modules.Identity.Operator;
using Microsoft.Extensions.DependencyInjection;

namespace Clinic.IntegrationTests.Crm;

public static class CrmFixtures
{
    public static readonly string[] LeadStatuses = ["New", "Contacted", "Interested", "CallLater", "NoAnswer", "NotInterested", "Booked", "Converted"];
    public static readonly string[] FollowUpStatuses = ["New", "Contacted", "NoResponse", "FollowedUp"];
    public static readonly string[] FollowUpTypes =
        ["Lead", "DoctorReferral", "ImplantAppointment", "OrthoInstallment", "RemainingBalance", "GeneralTreatmentFollowUp"];

    /// <summary>
    /// Creates a Lead owned by <paramref name="salesEmployeeId"/>, or by the Sales employee signed in through <paramref name="client"/>.
    /// The set-up Manager creates it naming that owner, who becomes its Original and Responsible Sales (the same attribution a Sales
    /// employee gets for a Lead of their own since Owner decision 2026-11-27 — see SalesLeadsTests).
    /// </summary>
    public static async Task<JsonElement> CreateLeadAsync(ApiClient client, string? status = null, Guid? salesEmployeeId = null,
        string? phone = null, string? notes = null, string? name = null)
    {
        var host = ApiFixture.HostOf(client);
        var owner = salesEmployeeId ?? await host.SalesEmployeeIdOfAsync(client);
        var response = await host.AsSetupManagerAsync(m => m.PostAsync("/api/sales/leads", new
        {
            name = name ?? "عميل محتمل " + Guid.NewGuid().ToString("N")[..6],
            phone = phone ?? "012" + Random.Shared.Next(10_000_000, 99_999_999),
            source = "Facebook",
            interestedService = "Implant",
            notes,
            nextFollowUpDate = "2026-11-01",
            status,
            salesEmployeeId = owner,
        }));
        return await Http.JsonAsync(response, HttpStatusCode.Created);
    }

    /// <summary>
    /// A follow-up recorded before the owner decision of 2026-11-03 (manual follow-ups are no longer created through the API, and Sales /
    /// Reception no longer has them): inserted as history, owned by <paramref name="owner"/> and created by <paramref name="createdBy"/>.
    /// The Manager keeps reading, updating and assigning such rows; the J3 reminder and the deactivation redistribution still apply.
    /// </summary>
    public static async Task<Guid> SeedFollowUpAsync(TestDatabase database, Guid? owner, Guid createdBy, string type = "GeneralTreatmentFollowUp",
        Guid? patientId = null, Guid? leadId = null, string dueDate = "2026-11-05", string? status = null, string? notes = null)
    {
        static string Ref(Guid? id) => id is null ? "NULL" : $"'{id}'";
        static string Text(string? value) => value is null ? "NULL" : $"'{value.Replace("'", "''")}'";
        var id = Guid.CreateVersion7();
        await database.ExecuteAsync($"""
            INSERT INTO crm.follow_ups (id, follow_up_type, patient_id, lead_id, assigned_sales_employee_id, due_date, status, notes, created_at, created_by_user_id)
            VALUES ('{id}', '{type}', {Ref(patientId)}, {Ref(leadId)}, {Ref(owner)}, '{dueDate}', '{status ?? "New"}', {Text(notes)}, clock_timestamp(), '{createdBy}')
            """);
        return id;
    }

    public static object LeadUpdate(JsonElement lead, string status, string? notes = null) => new
    {
        name = lead.GetProperty("name").GetString(),
        phone = lead.GetProperty("phone").GetString(),
        source = lead.GetProperty("source").GetString(),
        interestedService = lead.GetProperty("interestedService").GetString(),
        notes = notes ?? lead.GetProperty("notes").GetString(),
        nextFollowUpDate = lead.GetProperty("nextFollowUpDate").GetString(),
        status,
    };

    public static object Conversion(string? phone = null, string? name = null) => new
    {
        fullName = name ?? "مريض محول " + Guid.NewGuid().ToString("N")[..6],
        dateOfBirth = "1988-03-02",
        ageYearsRecorded = (int?)null,
        phone = phone ?? "015" + Random.Shared.Next(10_000_000, 99_999_999),
        whatsapp = (string?)null,
        email = (string?)null,
        address = (string?)null,
        crmNotes = (string?)null,
    };

    public static Guid Id(this JsonElement element) => element.GetProperty("id").GetGuid();

    public static string Version(this JsonElement element) => element.GetProperty("version").GetString()!;

    public static Guid? ResponsibleId(this JsonElement lead) =>
        lead.GetProperty("responsibleSalesEmployee") is { ValueKind: JsonValueKind.Object } r ? r.GetProperty("id").GetGuid() : null;

    public static Guid? AssignedId(this JsonElement followUp) =>
        followUp.GetProperty("assignedSalesEmployee") is { ValueKind: JsonValueKind.Object } r ? r.GetProperty("id").GetGuid() : null;

    public static IEnumerable<JsonElement> Items(this JsonElement page) => page.GetProperty("items").EnumerateArray();
}

/// <summary>
/// A private database and API host for tests that depend on the exact set of active Sales employees
/// (redistribution), or that need extra services (a failing handler for the atomicity test).
/// </summary>
public sealed class IsolatedClinic : IAsyncDisposable
{
    private IsolatedClinic(TestDatabase database, ClinicApiFactory factory)
    {
        Database = database;
        Factory = factory;
    }

    public TestDatabase Database { get; }
    public ClinicApiFactory Factory { get; }

    public static async Task<IsolatedClinic> CreateAsync(Action<IServiceCollection>? configureServices = null)
    {
        var database = await TestDatabase.CreateAsync();
        var factory = new ClinicApiFactory(database, configureServices: configureServices);
        var (outcome, error) = await factory.RunOperatorAsync(c =>
            c.CreateInitialManagerAsync(ApiFixture.ManagerUserName, ApiFixture.Password, CancellationToken.None));
        if (outcome != OperatorOutcome.Succeeded)
        {
            throw new InvalidOperationException($"Initial Manager bootstrap failed: {outcome} {error}");
        }

        return new IsolatedClinic(database, factory);
    }

    public async Task<ApiClient> LoginAsync(string userName)
    {
        var client = Factory.CreateApiClient();
        await client.LoginOrThrowAsync(userName, ApiFixture.Password);
        return client;
    }

    public Task<ApiClient> ManagerAsync() => LoginAsync(ApiFixture.ManagerUserName);

    public async ValueTask DisposeAsync()
    {
        await Factory.DisposeAsync();
        await Database.DisposeAsync();
    }
}
