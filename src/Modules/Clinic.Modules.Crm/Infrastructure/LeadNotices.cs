using Clinic.Modules.Configuration.Contracts;
using Clinic.Modules.Crm.Domain;
using Clinic.Modules.Notifications.Contracts;
using Clinic.Modules.Staff.Contracts;
using Clinic.SharedKernel.Security;
using Clinic.SharedKernel.Time;

namespace Clinic.Modules.Crm.Infrastructure;

/// <summary>
/// Operational notifications of the Lead workflow (Owner decision 2026-11-13), written in the transaction of the change they report
/// and addressed only to the Sales employee the Lead belongs to — never to everyone, never to the user who made the change, and
/// never to an inactive employee. A row holds the Lead's id only: no name, phone, note or outcome.
/// </summary>
internal sealed class LeadNotices(
    INotificationPublisher publisher, IActiveSalesEmployeeDirectory activeSales, ICurrentActor actor, IClinicSettings settings, IClock clock)
{
    /// <summary>A Lead was given to an employee (Moderator intake, Manager creation or assignment, redistribution).</summary>
    public Task AssignedAsync(Guid leadId, Guid? toSalesEmployeeId, CancellationToken ct) =>
        ToOwnerAsync(NotificationTypes.LeadAssigned, leadId, toSalesEmployeeId, Minute(), ct);

    /// <summary>The Lead moved to someone else: its previous owner is told once and can no longer open it.</summary>
    public Task ReassignedAwayAsync(Guid leadId, Guid? fromSalesEmployeeId, CancellationToken ct) =>
        ToOwnerAsync(NotificationTypes.LeadReassignedAway, leadId, fromSalesEmployeeId, Minute(), ct);

    /// <summary>Someone other than the owner changed the Lead (at most one notification per Lead and day, however many saves).</summary>
    public async Task UpdatedByOtherAsync(Lead lead, CancellationToken ct)
    {
        var today = await settings.GetClinicTodayAsync(clock.UtcNow, ct);
        await ToOwnerAsync(NotificationTypes.LeadUpdated, lead.Id, lead.ResponsibleSalesEmployeeId, today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), ct);
    }

    /// <summary>Someone other than the owner converted the Lead into a patient (a Lead converts once).</summary>
    public Task ConvertedByOtherAsync(Lead lead, CancellationToken ct) =>
        ToOwnerAsync(NotificationTypes.LeadConverted, lead.Id, lead.ResponsibleSalesEmployeeId, "converted", ct);

    private async Task ToOwnerAsync(string type, Guid leadId, Guid? salesEmployeeId, string occurrence, CancellationToken ct)
    {
        if (salesEmployeeId is not { } owner
            || !(await activeSales.ActiveUserIdsAsync([owner], ct)).TryGetValue(owner, out var userId)
            || userId == actor.UserId)
        {
            return;
        }

        await publisher.PublishAsync(new OperationalEvent(type, null, NotificationEntityTypes.Lead, leadId, occurrence), [userId], ct);
    }

    /// <summary>An assignment is a moment, not a state: the same Lead may come back to an employee later and must notify again.</summary>
    private string Minute() => clock.UtcNow.ToString("yyyyMMddHHmm", System.Globalization.CultureInfo.InvariantCulture);
}
