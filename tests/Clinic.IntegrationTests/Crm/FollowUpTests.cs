using System.Net;
using Clinic.IntegrationTests.Infrastructure;
using Clinic.Modules.Crm.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Clinic.IntegrationTests.Crm;

/// <summary>
/// Owner decision 2026-11-03: Sales / Reception no longer has manual follow-ups («متابعاتي» removed): nothing creates them, and Sales
/// neither lists, reads, updates nor annotates them. The historical ones stay with the Manager — statuses and the open predicate
/// (AC-CRM-006), append-only contact attempts (AC-CRM-007), assignment (AC-CRM-009) — and the J3 reminder still runs for them.
/// </summary>
public sealed class FollowUpTests(ApiFixture fixture)
{
    private static object Update(string dueDate, string status, string? result = null) =>
        new { dueDate, status, notes = (string?)null, result, nextFollowUpDate = (string?)null };

    [Fact]
    public async Task Sales_has_no_follow_ups_and_nothing_creates_them()
    {
        using var manager = await fixture.ManagerAsync();
        var s1 = await fixture.CreateSalesAsync(manager);
        using var sales = await fixture.LoginAsync(s1.UserName);
        var patient = await PatientFixtures.RegisterAsync(sales);
        var lead = await CrmFixtures.CreateLeadAsync(sales);
        var id = await CrmFixtures.SeedFollowUpAsync(fixture.Database, s1.StaffId, s1.UserId, patientId: patient.Id);

        // No list and no create route remain; the others are the Manager's (Crm.FollowUps.Manage is no longer a Sales key).
        foreach (var response in new[]
                 {
                     await sales.GetAsync("/api/sales/follow-ups"),
                     await sales.PostAsync("/api/sales/follow-ups", new { followUpType = "Lead", leadId = lead.Id(), dueDate = "2026-11-05" }),
                 })
        {
            Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed, $"{(int)response.StatusCode}");
        }

        await Http.ProblemAsync(await sales.GetAsync($"/api/sales/follow-ups/{id}"), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await sales.PutAsync($"/api/sales/follow-ups/{id}", Update("2026-11-06", "Contacted"), "\"1\""), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await sales.PostAsync($"/api/sales/follow-ups/{id}/contact-attempts", new { outcome = "x" }), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await sales.GetAsync("/api/manager/follow-ups"), HttpStatusCode.Forbidden);
        Assert.Equal(["MANAGER"], await fixture.Database.ColumnAsync("""
            SELECT r.name FROM identity.role_permissions rp JOIN identity.roles r ON r.id = rp.role_id WHERE rp.permission_key = 'Crm.FollowUps.Manage'
            """));

        // The Lead itself is untouched: Sales still reads and edits its own lead (with its next follow-up date).
        var current = await Http.JsonAsync(await sales.GetAsync($"/api/sales/leads/{lead.Id()}"));
        Assert.Equal("2026-11-01", current.GetProperty("nextFollowUpDate").GetString());

        // The database still enforces the follow-up rules on the historical rows; nothing creates follow-ups automatically.
        Assert.Equal("23514", await fixture.Database.TryExecuteAsync($"UPDATE crm.follow_ups SET follow_up_type = 'Birthday' WHERE id = '{id}'"));
        Assert.Equal("23514", await fixture.Database.TryExecuteAsync(
            $"UPDATE crm.follow_ups SET lead_id = '{lead.Id()}', charge_id = gen_random_uuid() WHERE id = '{id}'"));
        Assert.Equal("23514", await fixture.Database.TryExecuteAsync($"UPDATE crm.follow_ups SET patient_id = NULL WHERE id = '{id}'"));
        Assert.Equal(0, await fixture.Database.ScalarAsync<long>("SELECT count(*) FROM crm.follow_ups WHERE created_by_user_id IS NULL"));
    }

    [Fact] // AC-CRM-006 on the historical rows (Manager): exactly four statuses; open = everything but FollowedUp; changes audited
    public async Task Historical_follow_up_statuses_and_the_open_predicate()
    {
        using var manager = await fixture.ManagerAsync();
        var s1 = await fixture.CreateSalesAsync(manager);
        using var sales = await fixture.LoginAsync(s1.UserName);
        var patient = await PatientFixtures.RegisterAsync(sales);

        var ids = new Dictionary<string, Guid>();
        foreach (var status in CrmFixtures.FollowUpStatuses)
        {
            ids[status] = await CrmFixtures.SeedFollowUpAsync(fixture.Database, s1.StaffId, s1.UserId, patientId: patient.Id, status: status);
            var row = await Http.JsonAsync(await manager.GetAsync($"/api/sales/follow-ups/{ids[status]}"));
            Assert.Equal(status != "FollowedUp", row.GetProperty("isOpen").GetBoolean());
            Assert.Equal(s1.StaffId, row.AssignedId());
        }

        Assert.Equal("23514", await fixture.Database.TryExecuteAsync($"UPDATE crm.follow_ups SET status = 'Completed' WHERE id = '{ids["New"]}'"));
        var current = await Http.JsonAsync(await manager.GetAsync($"/api/sales/follow-ups/{ids["New"]}"));
        await Http.ProblemAsync(await manager.PutAsync($"/api/sales/follow-ups/{ids["New"]}", Update("2026-11-05", "Closed"), current.Version()), HttpStatusCode.BadRequest);
        await Http.ProblemAsync(await manager.PutAsync($"/api/sales/follow-ups/{ids["New"]}", Update("2026-11-05", "FollowedUp")), (HttpStatusCode)428);
        var closed = await Http.JsonAsync(await manager.PutAsync($"/api/sales/follow-ups/{ids["New"]}", Update("2026-11-05", "FollowedUp", "تم"), current.Version()));
        Assert.False(closed.GetProperty("isOpen").GetBoolean());
        await Http.ProblemAsync(await manager.PutAsync($"/api/sales/follow-ups/{ids["New"]}", Update("2026-11-05", "New"), current.Version()), HttpStatusCode.PreconditionFailed);
        Assert.Contains("entity.updated", await fixture.Database.ColumnAsync($"SELECT action FROM audit.audit_log WHERE entity_id = '{ids["New"]}'"));
    }

    [Fact] // AC-CRM-007 on the historical rows (Manager): contact attempts are appended; no update / delete route; insert-only table
    public async Task Contact_attempts_are_append_only()
    {
        using var manager = await fixture.ManagerAsync();
        var s1 = await fixture.CreateSalesAsync(manager);
        using var sales = await fixture.LoginAsync(s1.UserName);
        var patient = await PatientFixtures.RegisterAsync(sales);
        var followUp = await CrmFixtures.SeedFollowUpAsync(fixture.Database, s1.StaffId, s1.UserId, patientId: patient.Id);
        var url = $"/api/sales/follow-ups/{followUp}/contact-attempts";

        var first = await Http.JsonAsync(await manager.PostAsync(url, new { outcome = "لا يرد", notes = "المحاولة الأولى" }), HttpStatusCode.Created);
        fixture.Factory.Clock.Advance(TimeSpan.FromMinutes(5));
        await Http.JsonAsync(await manager.PostAsync(url, new { outcome = "تم التواصل", notes = "المحاولة الثانية" }), HttpStatusCode.Created);
        fixture.Factory.Clock.Reset();
        await Http.ProblemAsync(await manager.PostAsync(url, new { outcome = "" }), HttpStatusCode.BadRequest);

        var detail = await Http.JsonAsync(await manager.GetAsync($"/api/sales/follow-ups/{followUp}"));
        var attempts = detail.GetProperty("attempts").EnumerateArray().ToList();
        Assert.Equal(2, attempts.Count);
        Assert.Equal("المحاولة الأولى", attempts[0].GetProperty("notes").GetString());
        Assert.Single(attempts.Select(a => a.GetProperty("attemptedByUserId").GetGuid()).Distinct());

        Assert.Equal(HttpStatusCode.NotFound, (await manager.PutAsync($"{url}/{first.Id()}", new { outcome = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.SendAsync(HttpMethod.Delete, $"{url}/{first.Id()}", null)).StatusCode);
        Assert.Equal("42501", await fixture.Database.TryExecuteAsync($"UPDATE crm.follow_up_contact_attempts SET notes = 'x' WHERE id = '{first.Id()}'", "clinic_app"));
        Assert.Equal("42501", await fixture.Database.TryExecuteAsync($"DELETE FROM crm.follow_up_contact_attempts WHERE id = '{first.Id()}'", "clinic_app"));
        Assert.Equal(2, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM crm.follow_up_contact_attempts WHERE follow_up_id = '{followUp}'"));
    }

    [Fact] // AC-CRM-009: Manager reassigns a lead and assigns an unassigned follow-up; history in the same transaction
    public async Task Manager_assignment_writes_responsibility_history_and_keeps_original_sales()
    {
        using var manager = await fixture.ManagerAsync();
        var s1 = await fixture.CreateSalesAsync(manager);
        var s2 = await fixture.CreateSalesAsync(manager);
        using var sales1 = await fixture.LoginAsync(s1.UserName);
        using var sales2 = await fixture.LoginAsync(s2.UserName);
        var patient = await PatientFixtures.RegisterAsync(sales1);
        var lead = await CrmFixtures.CreateLeadAsync(sales1);

        // (a) Lead reassignment: If-Match required; responsible = S2; Original stays S1; reason ManagerReassigned.
        await Http.ProblemAsync(await manager.PostAsync($"/api/manager/leads/{lead.Id()}/reassign", new { salesEmployeeId = s2.StaffId }), (HttpStatusCode)428);
        await Http.ProblemAsync(await manager.PostAsync($"/api/manager/leads/{lead.Id()}/reassign", new { salesEmployeeId = Guid.NewGuid() }, lead.Version()), HttpStatusCode.BadRequest);
        var moved = await Http.JsonAsync(await manager.PostAsync($"/api/manager/leads/{lead.Id()}/reassign", new { salesEmployeeId = s2.StaffId }, lead.Version()));
        Assert.Equal(s2.StaffId, moved.ResponsibleId());
        Assert.Equal(s1.StaffId, moved.GetProperty("originalSalesEmployee").GetProperty("id").GetGuid());
        Assert.Equal($"{s1.StaffId}|{s2.StaffId}|ManagerReassigned", await fixture.Database.ScalarAsync<string>(
            $"SELECT from_sales_employee_id || '|' || to_sales_employee_id || '|' || reason FROM crm.responsibility_history WHERE entity_id = '{lead.Id()}'"));
        Assert.Contains((await Http.JsonAsync(await sales2.GetAsync("/api/sales/leads/my?pageSize=100"))).Items(), l => l.Id() == lead.Id());
        await Http.ProblemAsync(await sales1.GetAsync($"/api/sales/leads/{lead.Id()}"), HttpStatusCode.NotFound);

        // (b) A historical unassigned follow-up: in the Manager filter, then assigned to S2 with reason ManagerAssignedUnassigned.
        var followUp = await CrmFixtures.SeedFollowUpAsync(fixture.Database, null, s1.UserId, patientId: patient.Id);
        var unassigned = await Http.JsonAsync(await manager.GetAsync("/api/manager/follow-ups?unassigned=true&pageSize=100"));
        var row = Assert.Single(unassigned.Items(), f => f.Id() == followUp);
        Assert.All(unassigned.Items(), f => Assert.Null(f.AssignedId()));
        var assigned = await Http.JsonAsync(await manager.PostAsync($"/api/manager/follow-ups/{followUp}/assign", new { salesEmployeeId = s2.StaffId }, row.Version()));
        Assert.Equal(s2.StaffId, assigned.AssignedId());
        Assert.Equal($"|{s2.StaffId}|ManagerAssignedUnassigned", await fixture.Database.ScalarAsync<string>(
            $"SELECT coalesce(from_sales_employee_id::text, '') || '|' || to_sales_employee_id || '|' || reason FROM crm.responsibility_history WHERE entity_id = '{followUp}'"));
        Assert.Equal(s2.StaffId, (await Http.JsonAsync(await manager.GetAsync($"/api/sales/follow-ups/{followUp}"))).AssignedId());

        // (c) Sales → 403 on the Manager routes; no /api/unassigned/* route exists; history is insert-only.
        await Http.ProblemAsync(await sales1.PostAsync($"/api/manager/leads/{lead.Id()}/reassign", new { salesEmployeeId = s1.StaffId }, moved.Version()), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await sales1.GetAsync("/api/manager/follow-ups?unassigned=true"), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await sales1.PostAsync($"/api/manager/follow-ups/{followUp}/assign", new { salesEmployeeId = s1.StaffId }, assigned.Version()), HttpStatusCode.Forbidden);
        await Http.ProblemAsync(await manager.GetAsync("/api/unassigned/follow-ups"), HttpStatusCode.NotFound);
        Assert.Equal("42501", await fixture.Database.TryExecuteAsync("UPDATE crm.responsibility_history SET reason = 'ManagerReassigned'", "clinic_app"));
        Assert.Equal("42501", await fixture.Database.TryExecuteAsync("DELETE FROM crm.responsibility_history", "clinic_app"));
        Assert.Contains("crm.responsibility.changed", await fixture.Database.ColumnAsync($"SELECT action FROM audit.audit_log WHERE entity_id = '{lead.Id()}'"));
    }

    [Fact] // J3 / AC-NOTIF-005 (enqueue) on the historical rows: due open follow-ups queue one notification for the active owner; idempotent
    public async Task Due_follow_up_planner_enqueues_for_the_active_owner_only()
    {
        using var manager = await fixture.ManagerAsync();
        var s1 = await fixture.CreateSalesAsync(manager);
        using var sales = await fixture.LoginAsync(s1.UserName);
        var patient = await PatientFixtures.RegisterAsync(sales);

        var balance = await CrmFixtures.SeedFollowUpAsync(fixture.Database, s1.StaffId, s1.UserId, "RemainingBalance", patientId: patient.Id, dueDate: "2026-01-10", notes: "CANARY-J3-NOTES");
        var general = await CrmFixtures.SeedFollowUpAsync(fixture.Database, s1.StaffId, s1.UserId, "ImplantAppointment", patientId: patient.Id, dueDate: "2026-01-10");
        var closed = await CrmFixtures.SeedFollowUpAsync(fixture.Database, s1.StaffId, s1.UserId, patientId: patient.Id, dueDate: "2026-01-10", status: "FollowedUp");
        var future = await CrmFixtures.SeedFollowUpAsync(fixture.Database, s1.StaffId, s1.UserId, patientId: patient.Id, dueDate: "2099-01-10");
        var orphan = await CrmFixtures.SeedFollowUpAsync(fixture.Database, null, s1.UserId, patientId: patient.Id, dueDate: "2026-01-10");

        await RunPlannerAsync();
        var rows = await fixture.Database.ColumnAsync($"""
            SELECT related_entity_id || '|' || notification_type || '|' || recipient_user_id || '|' || recipient_role || '|' || status
            FROM notifications.notifications WHERE related_entity_id IN ('{balance}','{general}','{closed}','{future}','{orphan}')
            """);
        Assert.Equal(
            new[]
            {
                $"{balance}|OutstandingPaymentFollowUp|{s1.UserId}|SALES_RECEPTION|Pending",
                $"{general}|PendingFollowUp|{s1.UserId}|SALES_RECEPTION|Pending",
            }.Order(), rows.Order());

        // Idempotent: a second run adds nothing. No notes or contact value is stored in the queue.
        await RunPlannerAsync();
        Assert.Equal(2, await fixture.Database.ScalarAsync<long>(
            $"SELECT count(*) FROM notifications.notifications WHERE related_entity_id IN ('{balance}','{general}')"));
        Assert.Equal(0, await fixture.Database.ScalarAsync<long>(
            "SELECT count(*) FROM notifications.notifications n WHERE row_to_json(n)::text LIKE '%CANARY-J3%'"));

        // AC-NOTIF-005: a due-date change (by the Manager) produces a new notification (the dedupe key carries the target date).
        var current = await Http.JsonAsync(await manager.GetAsync($"/api/sales/follow-ups/{general}"));
        await Http.JsonAsync(await manager.PutAsync($"/api/sales/follow-ups/{general}", Update("2026-01-12", "Contacted"), current.Version()));
        await RunPlannerAsync();
        Assert.Equal(["2026-01-10", "2026-01-12"], await fixture.Database.ColumnAsync(
            $"SELECT split_part(dedupe_key, ':', 3) FROM notifications.notifications WHERE related_entity_id = '{general}' ORDER BY 1"));

        // An inactive owner receives nothing (flag flipped directly so the item is not redistributed; restored after).
        var s2 = await fixture.CreateSalesAsync(manager);
        var lone = await CrmFixtures.SeedFollowUpAsync(fixture.Database, s2.StaffId, s2.UserId, patientId: patient.Id, dueDate: "2026-01-10");
        await fixture.Database.ExecuteAsync($"UPDATE staff.sales_employees SET is_active = false, deactivated_at = now() WHERE id = '{s2.StaffId}'");
        await RunPlannerAsync();
        Assert.Equal(0, await fixture.Database.ScalarAsync<long>($"SELECT count(*) FROM notifications.notifications WHERE related_entity_id = '{lone}'"));
        await fixture.Database.ExecuteAsync($"UPDATE staff.sales_employees SET is_active = true, deactivated_at = NULL WHERE id = '{s2.StaffId}'");
    }

    private async Task RunPlannerAsync()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IFollowUpDuePlanner>().RunAsync(CancellationToken.None);
    }
}
