using System.Net;
using System.Text.Json;
using Clinic.Api.Composition;
using Clinic.IntegrationTests.Clinical;
using Clinic.IntegrationTests.Crm;
using Clinic.IntegrationTests.Finance;
using Clinic.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinic.IntegrationTests.Intake;

/// <summary>
/// Owner decision 2026-11-03: the MODERATOR role registers new Leads and direct patients and assigns each, at creation, to an active
/// Sales / Reception employee — nothing else. Sales / Reception no longer creates Leads (it still registers patients, Owner correction
/// 2026-11-05); Original Sales and commission rules
/// are unchanged (a Lead's named owner is its Original Sales as before; a direct patient stays Walk-In with no Original Sales).
/// </summary>
public sealed class ModeratorIntakeTests(ApiFixture fixture)
{
    private static readonly string[] IntakeKeys = ["Intake.DuplicateCheck", "Intake.Leads.Create", "Intake.Patients.Create", "Intake.SalesEmployees.Read"];

    private static string Phone() => "015" + Random.Shared.Next(10_000_000, 99_999_999);

    private async Task<ApiClient> ModeratorClientAsync(ApiClient manager) =>
        await fixture.LoginAsync((await fixture.CreateModeratorAsync(manager)).UserName);

    private static string[] Properties(JsonElement element) => element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();

    [Fact] // Identity: a real server-side role, created and administered by the Manager with the existing account flow
    public async Task Manager_creates_and_administers_a_moderator_account()
    {
        using var manager = await fixture.ManagerAsync();
        var userName = ApiFixture.Unique("mod");
        var created = await Http.JsonAsync(await manager.PostAsync("/api/manager/users", new { userName, password = ApiFixture.Password, role = "MODERATOR" }),
            HttpStatusCode.Created);
        Assert.Equal("MODERATOR", created.GetProperty("role").GetString());
        Assert.Equal(JsonValueKind.Null, created.GetProperty("staffId").ValueKind); // an account only: no staff record, salary or commission
        var userId = created.Id();

        // A staff link is refused for a Moderator, exactly as for a Manager.
        var linked = await Http.ProblemAsync(await manager.PostAsync("/api/manager/users", new
        {
            userName = ApiFixture.Unique("mod"), password = ApiFixture.Password, role = "MODERATOR",
            salesEmployee = new { fullName = "x", baseMonthlySalary = "1.00", commissionPercentage = "1.00" },
        }), HttpStatusCode.BadRequest);
        Assert.Contains("role_mismatch", linked.FieldCodes("salesEmployee"));

        var listed = (await Http.JsonAsync(await manager.GetAsync("/api/manager/users"))).EnumerateArray().Single(u => u.Id() == userId);
        Assert.Equal("MODERATOR", listed.GetProperty("role").GetString());
        Assert.Equal(JsonValueKind.Null, listed.GetProperty("staffKind").ValueKind);

        // Same login and session as every role; /api/me carries the role and exactly the four intake keys.
        using (var moderator = await fixture.LoginAsync(userName))
        {
            var me = await Http.JsonAsync(await moderator.GetAsync("/api/me"));
            Assert.Equal("MODERATOR", me.GetProperty("role").GetString());
            Assert.Equal(userName, me.GetProperty("displayName").GetString());
            Assert.Equal(IntakeKeys, me.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!).ToArray());

            // Own password change through the shared route (authenticated only).
            await Http.ExpectAsync(await moderator.PostAsync("/api/auth/change-password",
                new { currentPassword = ApiFixture.Password, newPassword = "Moderator-Own-Pass-2026!" }), HttpStatusCode.NoContent);
        }

        // Deactivate: the login is refused. Reactivate keeps the lockout until the Manager sets a NEW password.
        await Http.ExpectAsync(await manager.PostAsync($"/api/manager/users/{userId}/deactivate"), HttpStatusCode.NoContent);
        using (var refused = fixture.Factory.CreateApiClient())
        {
            Assert.NotEqual(HttpStatusCode.OK, (await refused.LoginAsync(userName, "Moderator-Own-Pass-2026!")).StatusCode);
        }

        await Http.ExpectAsync(await manager.PostAsync($"/api/manager/users/{userId}/reactivate"), HttpStatusCode.NoContent);
        await Http.ExpectAsync(await manager.PostAsync($"/api/manager/users/{userId}/password", new { newPassword = "Moderator-New-Pass-2026!" }),
            HttpStatusCode.NoContent);
        using (var back = await fixture.LoginAsync(userName, "Moderator-New-Pass-2026!"))
        {
            await Http.ExpectAsync(await back.GetAsync("/api/moderator/sales-employees"), HttpStatusCode.OK);
        }

        Assert.Contains("identity.account.deactivated", await fixture.Database.ColumnAsync($"SELECT action FROM audit.audit_log WHERE entity_id = '{userId}'"));

        // The account routes (de)activate Moderator accounts only: Doctor / Sales keep the staff routes (with their redistribution).
        var sales = await fixture.CreateSalesAsync(manager);
        var wrong = await Http.ProblemAsync(await manager.PostAsync($"/api/manager/users/{sales.UserId}/deactivate"), HttpStatusCode.UnprocessableEntity);
        Assert.Contains("role_mismatch", wrong.FieldCodes("role"));
        var staffed = await Http.ProblemAsync(await manager.PutAsync($"/api/manager/users/{sales.UserId}/role", new { role = "MODERATOR" }),
            HttpStatusCode.UnprocessableEntity);
        Assert.Contains("role_mismatch", staffed.FieldCodes("role"));
    }

    [Fact] // §33: Moderator → Lead assigned to Sales → Sales works and converts it → unchanged Original Sales / commission rules
    public async Task Moderator_lead_is_owned_by_the_assigned_sales_who_works_and_converts_it()
    {
        using var w = await Task3.WorldAsync(fixture);
        await Task4.SetLabPercentageAsync(w.Manager, "20.00");
        var other = await fixture.CreateSalesAsync(w.Manager);
        var inactive = await fixture.CreateSalesAsync(w.Manager);
        await Http.ExpectAsync(await w.Manager.PostAsync($"/api/manager/staff/{inactive.StaffId}/deactivate"), HttpStatusCode.OK);
        using var otherClient = await fixture.LoginAsync(other.UserName);
        using var moderator = await ModeratorClientAsync(w.Manager);
        var moderatorUserId = await fixture.Database.ScalarAsync<string>(
            $"SELECT id::text FROM identity.users WHERE user_name = '{moderator.UserName}'");

        // The assignment list: active Sales / Reception employees only, id and name only.
        var list = (await Http.JsonAsync(await moderator.GetAsync("/api/moderator/sales-employees"))).EnumerateArray().ToList();
        Assert.All(list, s => Assert.Equal(["id", "name"], Properties(s)));
        Assert.Contains(list, s => s.Id() == w.Sales.StaffId && s.GetProperty("name").GetString() == "موظف " + w.Sales.UserName);
        Assert.Contains(list, s => s.Id() == other.StaffId);
        Assert.DoesNotContain(list, s => s.Id() == inactive.StaffId || s.Id() == w.Doctor.StaffId);

        // Required assignment, an active Sales employee only (never a Doctor or an inactive employee), the phone required.
        var phone = Phone();
        var name = "عميل الموديريتر " + Guid.NewGuid().ToString("N")[..6];
        Assert.Contains("required", (await Http.ProblemAsync(await moderator.PostAsync("/api/moderator/leads", new { name, phone }),
            HttpStatusCode.BadRequest)).FieldCodes("salesEmployeeId"));
        foreach (var wrong in new[] { inactive.StaffId, w.Doctor.StaffId, Guid.NewGuid() })
        {
            Assert.Contains("invalid", (await Http.ProblemAsync(await moderator.PostAsync("/api/moderator/leads",
                new { name, phone, salesEmployeeId = wrong }), HttpStatusCode.BadRequest)).FieldCodes("salesEmployeeId"));
        }

        Assert.Contains("required", (await Http.ProblemAsync(await moderator.PostAsync("/api/moderator/leads",
            new { name, phone = "", salesEmployeeId = w.Sales.StaffId }), HttpStatusCode.BadRequest)).FieldCodes("phone"));
        foreach (var member in new[] { "originalSalesEmployeeId", "responsibleSalesEmployeeId", "status", "notes", "source", "commission" })
        {
            var raw = $$"""{"name":"{{name}}","phone":"{{phone}}","salesEmployeeId":"{{w.Sales.StaffId}}","{{member}}":"{{other.StaffId}}"}""";
            Assert.Equal("malformed_request", (await Http.ProblemAsync(await moderator.PostAsync("/api/moderator/leads", raw), HttpStatusCode.BadRequest)).Code());
        }

        Assert.Equal(0, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM crm.leads WHERE phone = '{phone}'"));

        var created = await Http.JsonAsync(await moderator.PostAsync("/api/moderator/leads", new { name, phone, salesEmployeeId = w.Sales.StaffId }),
            HttpStatusCode.Created);
        Assert.Equal(["assignedTo", "id"], Properties(created));
        Assert.Equal(w.Sales.StaffId, created.GetProperty("assignedTo").Id());
        Assert.Equal("موظف " + w.Sales.UserName, created.GetProperty("assignedTo").GetProperty("name").GetString());
        var leadId = created.Id();

        // Created once, New, owned by the assigned employee through the existing ownership rule; registered by the Moderator.
        Assert.Equal($"1|New|{w.Sales.StaffId}|{w.Sales.StaffId}|{moderatorUserId}", await fixture.Database.ScalarAsync<string>($"""
            SELECT count(*) OVER () || '|' || status || '|' || original_sales_employee_id || '|' || responsible_sales_employee_id || '|' || created_by_user_id
            FROM crm.leads WHERE phone = '{phone}'
            """));

        // Audited: who (the entry's user), what (crm.leads + id), to whom, when — without the name or the phone.
        var audit = await fixture.Database.ScalarAsync<string>($"""
            SELECT user_id || '|' || new_value::text || '|' || (occurred_at IS NOT NULL)::text FROM audit.audit_log
            WHERE action = 'crm.lead.registered_by_intake' AND entity_type = 'crm.leads' AND entity_id = '{leadId}'
            """);
        Assert.Equal($"{moderatorUserId}|{{\"responsibleSalesEmployeeId\": \"{w.Sales.StaffId}\"}}|true", audit);

        // The Moderator's job ends there: it cannot open, list, change or convert the Lead.
        await Http.ProblemAsync(await moderator.GetAsync($"/api/sales/leads/{leadId}"), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await moderator.GetAsync("/api/sales/leads/my"), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await moderator.GetAsync("/api/manager/leads"), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await moderator.PutAsync($"/api/sales/leads/{leadId}", new { name, phone, status = "Contacted" }, "\"1\""), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await moderator.PostAsync($"/api/sales/leads/{leadId}/convert", CrmFixtures.Conversion(), "\"1\""), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await moderator.PostAsync($"/api/manager/leads/{leadId}/reassign", new { salesEmployeeId = other.StaffId }, "\"1\""),
            HttpStatusCode.Forbidden);

        // It is in the assigned employee's «عملائي المحتملون» at once, and in nobody else's; the Manager oversees it.
        var mine = await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/leads/my?pageSize=100"));
        var lead = mine.Items().Single(l => l.Id() == leadId);
        Assert.Equal(name, lead.GetProperty("name").GetString());
        Assert.DoesNotContain((await Http.JsonAsync(await otherClient.GetAsync("/api/sales/leads/my?pageSize=100"))).Items(), l => l.Id() == leadId);
        await Http.ProblemAsync(await otherClient.GetAsync($"/api/sales/leads/{leadId}"), HttpStatusCode.NotFound);
        var all = await Http.JsonAsync(await w.Manager.GetAsync("/api/manager/leads?pageSize=100"));
        Assert.Equal(w.Sales.StaffId, all.Items().Single(l => l.Id() == leadId).ResponsibleId());
        var dashboard = await Http.JsonAsync(await w.SalesClient.GetAsync("/api/sales/dashboard"));
        Assert.Contains(dashboard.GetProperty("newLeads").EnumerateArray(), l => l.Id() == leadId);

        // The assigned employee works and converts it: the existing rules make the patient Lead-sourced with Original Sales = that employee.
        var worked = await Http.JsonAsync(await w.SalesClient.PutAsync($"/api/sales/leads/{leadId}", CrmFixtures.LeadUpdate(lead, "Booked", "حجز موعد"),
            lead.Version()));
        var converted = await Http.JsonAsync(await w.SalesClient.PostAsync($"/api/sales/leads/{leadId}/convert", CrmFixtures.Conversion(phone, name),
            worked.Version()), HttpStatusCode.Created);
        var patientId = converted.GetProperty("patientId").GetGuid();
        Assert.Equal($"Lead|{w.Sales.StaffId}|", await fixture.Database.ScalarAsync<string>($"""
            SELECT patient_source || '|' || original_sales_employee_id || '|' || coalesce(responsible_sales_employee_id::text, '')
            FROM patients.patient_contacts WHERE patient_id = '{patientId}'
            """));

        // Nothing at conversion; the collected EXAMINATION FEE of this Lead-sourced patient pays the Original Sales (5%) — the treatment
        // money does not (Owner decision O46).
        Assert.Equal(0, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM payroll.sales_payroll_commission_items WHERE patient_id = '{patientId}'"));
        var line = await Task4.FinalizedLineAsync(fixture, w.DoctorClient, w.SalesClient, patientId, w.Doctor.StaffId, price: "1000.00", consultationFee: "200.00");
        await Task4.PayAsync(w.SalesClient, patientId, "1200.00", (line.ChargeId, "1000.00"), (line.ConsultationChargeId!.Value, "200.00"));
        var draft = await Http.JsonAsync(await w.Manager.PostAsync("/api/manager/payroll/sales/drafts",
            new { salesEmployeeId = w.Sales.StaffId, month = CurrentMonth() }), HttpStatusCode.Created);
        var item = Assert.Single(draft.GetProperty("commissionItems").EnumerateArray());
        Assert.Equal(patientId, item.GetProperty("patientId").GetGuid());
        Assert.Equal(200m, item.Money("baseAmount"));
        Assert.Equal(10m, item.Money("commission"));
    }

    [Fact] // §34: Moderator → direct patient with a responsible Sales; no Lead, no Original Sales, no commission, registration only
    public async Task Moderator_direct_patient_has_a_responsible_sales_but_no_lead_original_sales_or_commission()
    {
        using var w = await Task3.WorldAsync(fixture);
        await Task4.SetLabPercentageAsync(w.Manager, "20.00");
        var other = await fixture.CreateSalesAsync(w.Manager);
        using var otherClient = await fixture.LoginAsync(other.UserName);
        using var moderator = await ModeratorClientAsync(w.Manager);
        var phone = Phone();
        var name = "مريض الموديريتر " + Guid.NewGuid().ToString("N")[..6];

        // The current registration rules hold (name, DOB or age 0–120, no future DOB) plus the phone and the assignment.
        async Task<JsonElement> Refused(object body) => await Http.ProblemAsync(await moderator.PostAsync("/api/moderator/patients", body), HttpStatusCode.BadRequest);
        Assert.Contains("required", (await Refused(new { fullName = name, phone, salesEmployeeId = w.Sales.StaffId })).FieldCodes("dateOfBirth"));
        Assert.Contains("out_of_range", (await Refused(new { fullName = name, ageYearsRecorded = 121, phone, salesEmployeeId = w.Sales.StaffId }))
            .FieldCodes("ageYearsRecorded"));
        await Refused(new { fullName = name, dateOfBirth = "2999-01-01", phone, salesEmployeeId = w.Sales.StaffId });
        Assert.Contains("required", (await Refused(new { fullName = name, dateOfBirth = "1990-01-01", salesEmployeeId = w.Sales.StaffId })).FieldCodes("phone"));
        Assert.Contains("required", (await Refused(new { fullName = name, dateOfBirth = "1990-01-01", phone })).FieldCodes("salesEmployeeId"));
        Assert.Contains("invalid", (await Refused(new { fullName = name, dateOfBirth = "1990-01-01", phone, salesEmployeeId = w.Doctor.StaffId }))
            .FieldCodes("salesEmployeeId"));
        foreach (var member in new[] { "originalSalesEmployeeId", "patientSource", "whatsapp", "crmNotes", "chiefComplaint", "hasDiabetes", "leadId" })
        {
            var raw = $$"""{"fullName":"{{name}}","dateOfBirth":"1990-01-01","phone":"{{phone}}","salesEmployeeId":"{{w.Sales.StaffId}}","{{member}}":"x"}""";
            Assert.Equal("malformed_request", (await Http.ProblemAsync(await moderator.PostAsync("/api/moderator/patients", raw), HttpStatusCode.BadRequest)).Code());
        }

        Assert.Equal(0, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM patients.patients WHERE full_name = '{name}'"));

        var created = await Http.JsonAsync(await moderator.PostAsync("/api/moderator/patients",
            new { fullName = name, ageYearsRecorded = 34, phone, salesEmployeeId = w.Sales.StaffId }), HttpStatusCode.Created);
        Assert.Equal(["assignedTo", "id", "patientCode"], Properties(created));
        Assert.Matches("^P-\\d{6}$", created.GetProperty("patientCode").GetString());
        Assert.Equal(w.Sales.StaffId, created.GetProperty("assignedTo").Id());
        var patientId = created.Id();

        // Persisted: Walk-In, no Original Sales, the responsible employee; registered by the Moderator; no Lead was fabricated.
        var moderatorUserId = await fixture.Database.ScalarAsync<string>($"SELECT id::text FROM identity.users WHERE user_name = '{moderator.UserName}'");
        Assert.Equal($"WalkIn||{w.Sales.StaffId}|{phone}|{moderatorUserId}", await fixture.Database.ScalarAsync<string>($"""
            SELECT c.patient_source || '|' || coalesce(c.original_sales_employee_id::text, '') || '|' || c.responsible_sales_employee_id || '|' || c.phone
                   || '|' || p.created_by_user_id
            FROM patients.patient_contacts c JOIN patients.patients p ON p.id = c.patient_id WHERE c.patient_id = '{patientId}'
            """));
        Assert.Equal(0, await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM crm.leads WHERE phone = '{phone}' OR converted_patient_id = '{patientId}'"));
        Assert.Equal($"{moderatorUserId}|{{\"patientSource\": \"WalkIn\", \"responsibleSalesEmployeeId\": \"{w.Sales.StaffId}\"}}",
            await fixture.Database.ScalarAsync<string>(
                $"SELECT user_id || '|' || new_value::text FROM audit.audit_log WHERE action = 'patients.registered' AND entity_id = '{patientId}'"));

        // Registration only: no appointment, visit, charge or payment.
        Assert.Equal("0|0|0|0", await fixture.Database.ScalarAsync<string>($"""
            SELECT (SELECT count(*) FROM scheduling.appointments WHERE patient_id = '{patientId}') || '|' ||
                   (SELECT count(*) FROM clinical.visits WHERE patient_id = '{patientId}') || '|' ||
                   (SELECT count(*) FROM finance.patient_charges WHERE patient_id = '{patientId}') || '|' ||
                   (SELECT count(*) FROM finance.payments WHERE patient_id = '{patientId}')
            """));

        // Clinic-wide Reception access is unchanged: any Sales employee finds and opens it; the file names the responsible employee.
        foreach (var client in new[] { w.SalesClient, otherClient })
        {
            var found = await Http.JsonAsync(await client.PostAsync("/api/sales/patients/search", new { query = phone, page = 1, pageSize = 10 }));
            Assert.Contains(found.Items(), p => p.Id() == patientId);
            var view = await Http.JsonAsync(await client.GetAsync($"/api/sales/patients/{patientId}"));
            Assert.Equal(w.Sales.StaffId, view.GetProperty("responsibleSalesEmployee").Id());
            Assert.Equal(JsonValueKind.Null, view.GetProperty("originalSalesEmployee").ValueKind);
            Assert.Equal("WalkIn", view.GetProperty("patientSource").GetString());
        }

        var managerView = await Http.JsonAsync(await w.Manager.GetAsync($"/api/manager/patients/{patientId}"));
        Assert.Equal(w.Sales.StaffId, managerView.GetProperty("patient").GetProperty("responsibleSalesEmployee").Id());

        // The Doctor sees no contact or Sales data.
        var doctorView = await (await w.DoctorClient.GetAsync($"/api/doctor/patients/{patientId}")).Content.ReadAsStringAsync();
        foreach (var token in new[] { "responsibleSalesEmployee", "originalSalesEmployee", "\"phone\"", phone, w.Sales.StaffId.ToString() })
        {
            Assert.DoesNotContain(token, doctorView, StringComparison.Ordinal);
        }

        // The Moderator cannot open what it registered.
        await Http.ProblemAsync(await moderator.GetAsync($"/api/sales/patients/{patientId}"), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await moderator.PostAsync("/api/sales/patients/search", new { query = phone, page = 1, pageSize = 10 }), HttpStatusCode.Forbidden);

        // Assignment is responsibility, not commission: collected money of this Walk-In patient earns the assigned employee nothing.
        var line = await Task4.FinalizedLineAsync(fixture, w.DoctorClient, w.SalesClient, patientId, w.Doctor.StaffId, price: "800.00");
        await Task4.PayAsync(w.SalesClient, patientId, "800.00", (line.ChargeId, "800.00"));
        var draft = await Http.JsonAsync(await w.Manager.PostAsync("/api/manager/payroll/sales/drafts",
            new { salesEmployeeId = w.Sales.StaffId, month = CurrentMonth() }), HttpStatusCode.Created);
        Assert.Equal(0, draft.GetProperty("commissionItems").GetArrayLength());
        Assert.Equal(0, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM payroll.sales_payroll_commission_items WHERE patient_id = '{patientId}'"));
    }

    [Fact] // §20: the duplicate check reuses the registration form's phone match and answers yes / no only
    public async Task Duplicate_check_reports_an_existing_patient_or_lead_without_revealing_it()
    {
        using var manager = await fixture.ManagerAsync();
        var sales = await fixture.CreateSalesAsync(manager);
        using var salesClient = await fixture.LoginAsync(sales.UserName);
        using var moderator = await ModeratorClientAsync(manager);
        var patientPhone = Phone();
        var leadPhone = Phone();
        var convertedPhone = Phone();
        await PatientFixtures.RegisterAsync(salesClient, patientPhone);
        await CrmFixtures.CreateLeadAsync(salesClient, phone: leadPhone);
        var toConvert = await CrmFixtures.CreateLeadAsync(salesClient, phone: convertedPhone);
        await Http.JsonAsync(await salesClient.PostAsync($"/api/sales/leads/{toConvert.Id()}/convert", CrmFixtures.Conversion(convertedPhone), toConvert.Version()),
            HttpStatusCode.Created);

        async Task<string> Check(string phone)
        {
            var result = await Http.JsonAsync(await moderator.PostAsync("/api/moderator/phone-check", new { phone }));
            Assert.Equal(["leadExists", "patientExists"], Properties(result));
            return $"{result.GetProperty("patientExists").GetBoolean()}|{result.GetProperty("leadExists").GetBoolean()}";
        }

        Assert.Equal("True|False", await Check(patientPhone));
        Assert.Equal("False|True", await Check(leadPhone));
        Assert.Equal("True|False", await Check(convertedPhone)); // a converted Lead is the patient now
        Assert.Equal("False|False", await Check(Phone()));
        Assert.Equal("False|False", await Check(patientPhone[..5])); // fewer than six digits never match
        await Http.ProblemAsync(await moderator.PostAsync("/api/moderator/phone-check", new { phone = "" }), HttpStatusCode.BadRequest);

        // Informational only (the server has no duplicate rule): the Moderator may still register after seeing it.
        await Http.JsonAsync(await moderator.PostAsync("/api/moderator/leads", new { name = "عميل مكرر", phone = leadPhone, salesEmployeeId = sales.StaffId }),
            HttpStatusCode.Created);
        await Http.ProblemAsync(await salesClient.PostAsync("/api/moderator/phone-check", new { phone = leadPhone }), HttpStatusCode.Forbidden);
    }

    [Fact] // §19 / §35 / §36: least privilege — the four intake keys; every other permission route refuses the Moderator (403)
    public async Task Moderator_has_no_operational_access_and_creation_follows_the_role_matrix()
    {
        Assert.Equal(IntakeKeys, await fixture.Database.ColumnAsync("""
            SELECT rp.permission_key FROM identity.role_permissions rp JOIN identity.roles r ON r.id = rp.role_id WHERE r.name = 'MODERATOR' ORDER BY 1
            """));
        Assert.Equal(["MODERATOR"], await fixture.Database.ColumnAsync("""
            SELECT DISTINCT r.name FROM identity.role_permissions rp JOIN identity.roles r ON r.id = rp.role_id WHERE rp.permission_key LIKE 'Intake.%'
            """));

        // Creation keys: Lead creation is the Manager's and (Owner decision 2026-11-27) Sales / Reception's own, plus the Moderator's intake;
        // patient registration is the Manager's and Sales'; never the Doctor's.
        string Roles(string key) => string.Join(',', fixture.Database.ColumnAsync(
            $"SELECT r.name FROM identity.role_permissions rp JOIN identity.roles r ON r.id = rp.role_id WHERE rp.permission_key = '{key}' ORDER BY 1").Result);
        Assert.Equal("MANAGER,SALES_RECEPTION", Roles("Crm.Leads.Create")); // Owner decision 2026-11-27
        Assert.Equal("MANAGER,SALES_RECEPTION", Roles("Patients.Register")); // Owner correction 2026-11-05
        Assert.Equal("MODERATOR", Roles("Intake.Leads.Create"));
        Assert.Equal("MODERATOR", Roles("Intake.Patients.Create"));
        Assert.Equal("MANAGER,SALES_RECEPTION", Roles("Crm.Leads.Manage"));            // working a Lead: Sales (own) + Manager oversight
        Assert.Equal("MANAGER,SALES_RECEPTION", Roles("Scheduling.Appointments.Book"));
        Assert.Equal("MANAGER,SALES_RECEPTION", Roles("Finance.Payments.Record"));
        Assert.Equal("MANAGER,SALES_RECEPTION", Roles("Expenses.CreateOperational"));
        Assert.Equal("MANAGER", Roles("Payroll.Sales.ManageAll"));
        Assert.DoesNotContain("MODERATOR", Roles("Clinical.Treatments.Write"));

        using var manager = await fixture.ManagerAsync();
        using var moderator = await ModeratorClientAsync(manager);
        var routes = EndpointAuthorizationValidator.Describe(fixture.Factory.Services.GetRequiredService<EndpointDataSource>())
            .Where(r => r.Kind == "permission" && !r.Route.StartsWith("/api/moderator/", StringComparison.Ordinal)).ToList();
        foreach (var area in new[] { "/api/sales/payments", "/api/doctor/visits", "/api/doctor/prescriptions", "/api/sales/expenses", "/api/sales/appointments",
                     "/api/sales/leads", "/api/manager/", "/api/sales/patients", "/api/me/notifications", "/api/sales/outstanding-balances" })
        {
            Assert.Contains(routes, r => r.Route.StartsWith(area, StringComparison.Ordinal));
        }

        var leaks = new List<string>();
        foreach (var route in routes)
        {
            var url = System.Text.RegularExpressions.Regex.Replace(route.Route, "{[^}]+}", m =>
                m.Value.Contains("code", StringComparison.OrdinalIgnoreCase) ? "Cash" : m.Value.Contains("weekStart", StringComparison.Ordinal) ? "2026-01-05"
                    : m.Value.Contains("stepCode", StringComparison.Ordinal) ? "Cleaning" : route.Route.Contains("/audit/", StringComparison.Ordinal) ? "1" : Guid.NewGuid().ToString());
            var method = new HttpMethod(route.Method);
            var response = await moderator.SendAsync(method, url, method == HttpMethod.Get || method == HttpMethod.Delete ? null : "{}", ifMatch: "\"0\"",
                idempotencyKey: Guid.NewGuid());
            if (response.StatusCode != HttpStatusCode.Forbidden)
            {
                leaks.Add($"{route.Method} {route.Route}: {(int)response.StatusCode}");
            }
        }

        Assert.True(leaks.Count == 0, string.Join("\n", leaks));

        // And the other roles cannot use the intake routes (Sales / Doctor / Manager → 403).
        var sales = await fixture.CreateSalesAsync(manager);
        var doctor = await fixture.CreateDoctorAsync(manager);
        using var salesClient = await fixture.LoginAsync(sales.UserName);
        using var doctorClient = await fixture.LoginAsync(doctor.UserName);
        foreach (var client in new[] { salesClient, doctorClient, manager })
        {
            await Http.ProblemAsync(await client.GetAsync("/api/moderator/sales-employees"), HttpStatusCode.Forbidden);
            await Http.ProblemAsync(await client.PostAsync("/api/moderator/leads", new { name = "x", phone = "01000000000", salesEmployeeId = sales.StaffId }),
                HttpStatusCode.Forbidden);
            await Http.ProblemAsync(await client.PostAsync("/api/moderator/patients",
                new { fullName = "x", dateOfBirth = "1990-01-01", phone = "01000000000", salesEmployeeId = sales.StaffId }), HttpStatusCode.Forbidden);
        }

        await Http.ProblemAsync(await doctorClient.PostAsync("/api/sales/leads", new { name = "x", salesEmployeeId = sales.StaffId }), HttpStatusCode.Forbidden);
        await Http.JsonAsync(await salesClient.PostAsync("/api/sales/leads", new { phone = "0109" + Random.Shared.Next(1_000_000, 9_999_999) }),
            HttpStatusCode.Created); // Owner decision 2026-11-27: Sales' own Lead
        await Http.JsonAsync(await salesClient.PostAsync("/api/sales/patients", new { fullName = "x", dateOfBirth = "1990-01-01" }), HttpStatusCode.Created);
    }

    private string CurrentMonth()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");
        return TimeZoneInfo.ConvertTime(fixture.Factory.Clock.UtcNow, zone).ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
    }
}
