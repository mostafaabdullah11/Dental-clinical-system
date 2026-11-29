using Clinic.Modules.Patients.Contracts;
using Clinic.Modules.Patients.Domain.Contact;
using Clinic.Modules.Staff.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Modules.Patients.Infrastructure.Contact;

/// <summary>
/// Recipient routing of operational notifications (Owner decision 2026-11-13). Reads only the two Sales-employee ids of the patient's
/// contact profile and the active-employee view; it returns user ids and nothing else.
/// </summary>
internal sealed class SalesAudience(DbContext db, IActiveSalesEmployeeDirectory activeSales) : ISalesAudience
{
    public async Task<IReadOnlyList<Guid>> ForPatientAsync(Guid patientId, Guid? exceptUserId, bool orEveryone, CancellationToken cancellationToken)
    {
        var owners = await db.Set<PatientContact>().AsNoTracking().Where(c => c.PatientId == patientId)
            .Select(c => new { c.ResponsibleSalesEmployeeId, c.OriginalSalesEmployeeId }).SingleOrDefaultAsync(cancellationToken);
        var owner = owners?.ResponsibleSalesEmployeeId ?? owners?.OriginalSalesEmployeeId;
        if (owner is { } employeeId && (await activeSales.ActiveUserIdsAsync([employeeId], cancellationToken)).TryGetValue(employeeId, out var userId))
        {
            // The patient has an active Sales employee of their own: only that user is told (and never about their own action).
            return userId == exceptUserId ? [] : [userId];
        }

        return orEveryone ? await EveryoneAsync(exceptUserId, cancellationToken) : [];
    }

    public async Task<IReadOnlyList<Guid>> EveryoneAsync(Guid? exceptUserId, CancellationToken cancellationToken) =>
        (await activeSales.GetActiveAsync(cancellationToken)).Select(s => s.UserId).Where(id => id != exceptUserId).ToList();
}
