using Clinic.Modules.Staff.Domain;
using Clinic.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Modules.Staff.Features.Moderator;

/// <summary>An active Sales / Reception employee the Moderator may assign a new Lead or patient to: the id and the name only.</summary>
public sealed record IntakeSalesEmployeeDto(Guid Id, string Name);

/// <summary>
/// The Moderator's assignment list (Owner decision 2026-11-03): active Sales / Reception employees only, never a Doctor, Manager or
/// Moderator, and never salary, commission, account or permission data.
/// </summary>
internal static class ModeratorStaffEndpoints
{
    public static void Map(RouteGroupBuilder moderator) =>
        moderator.MapGet("/sales-employees", async (DbContext db, CancellationToken ct) =>
                Results.Ok(await db.Set<SalesEmployee>().AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.FullName).ThenBy(s => s.Id)
                    .Select(s => new IntakeSalesEmployeeDto(s.Id, s.FullName)).ToListAsync(ct)))
            .RequirePermission(PermissionKeys.IntakeSalesEmployeesRead)
            .Produces<List<IntakeSalesEmployeeDto>>();
}
