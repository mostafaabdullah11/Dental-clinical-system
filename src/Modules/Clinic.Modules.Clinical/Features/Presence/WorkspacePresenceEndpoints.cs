using Clinic.Modules.Clinical.Domain;
using Clinic.Modules.Clinical.Infrastructure;
using Clinic.Modules.Patients.Contracts;
using Clinic.SharedKernel.Errors;
using Clinic.SharedKernel.Security;
using Clinic.SharedKernel.Time;
using Clinic.SharedKernel.Validation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Modules.Clinical.Features.Presence;

public sealed record WorkspacePresenceRequest(Guid? VisitId);

/// <summary>A patient whose file a Doctor has open right now: ids only — no Doctor, no clinical value.</summary>
public sealed record DoctorPresenceDto(Guid PatientId, Guid? VisitId, DateTimeOffset OpenSince);

/// <summary>
/// The live «الملف مفتوح عند الطبيب» indicator (Owner decision 2026-11-14). The Doctor's open patient file / Visit refreshes its row
/// every 20 s and closes it when the page goes; the Daily Sheet reads the live rows every few seconds. Nothing here touches an
/// appointment status, an Arrival, a Visit or any money, and none of these calls extends the user's session (an open page alone never
/// keeps anyone signed in). Rows live in the database, so every API instance and every device sees the same presence.
/// </summary>
internal static class WorkspacePresenceEndpoints
{
    public static void MapDoctor(RouteGroupBuilder doctor)
    {
        doctor.MapPut("/workspace-presence/{patientId:guid}", HeartbeatAsync).RequirePermission(PermissionKeys.ClinicalVisitsRead).DoesNotExtendSession();
        doctor.MapPost("/workspace-presence/{patientId:guid}/close", CloseAsync).RequirePermission(PermissionKeys.ClinicalVisitsRead).DoesNotExtendSession();
    }

    public static void MapSales(RouteGroupBuilder sales) =>
        sales.MapGet("/doctor-presence", LiveAsync).RequirePermission(PermissionKeys.ReportsDailySheetRead).DoesNotExtendSession()
            .Produces<List<DoctorPresenceDto>>();

    /// <summary>Doctor only (a Manager reading a file is not «عند الطبيب»: 404). The Visit, when given, must be this patient's.</summary>
    private static async Task<IResult> HeartbeatAsync(Guid patientId, WorkspacePresenceRequest? body, ClinicalActor actor, IPatientDirectory patients,
        DbContext db, IClock clock, CancellationToken ct)
    {
        var doctorId = await actor.RequireDoctorAsync(ct);
        if (!await patients.ExistsAsync(patientId, ct))
        {
            throw AppException.NotFound();
        }

        var visitId = body?.VisitId;
        if (visitId is { } vid && !await db.Set<Visit>().AnyAsync(v => v.Id == vid && v.PatientId == patientId, ct))
        {
            throw AppException.Validation("visitId", FieldErrorCodes.Invalid);
        }

        var now = clock.UtcNow;
        var staleBefore = now - WorkspacePresenceRules.StaleAfter;
        // One row per Doctor and patient: a page that was closed or went stale starts a new "open since".
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO clinical.doctor_workspace_presence AS p (doctor_id, patient_id, visit_id, opened_at, last_seen_at, closed_at)
            VALUES ({doctorId}, {patientId}, {visitId}, {now}, {now}, NULL)
            ON CONFLICT (doctor_id, patient_id) DO UPDATE SET
                visit_id = EXCLUDED.visit_id,
                opened_at = CASE WHEN p.closed_at IS NOT NULL OR p.last_seen_at < {staleBefore} THEN EXCLUDED.opened_at ELSE p.opened_at END,
                last_seen_at = EXCLUDED.last_seen_at,
                closed_at = NULL
            """, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> CloseAsync(Guid patientId, ClinicalActor actor, DbContext db, IClock clock, CancellationToken ct)
    {
        var doctorId = await actor.RequireDoctorAsync(ct);
        var now = clock.UtcNow;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE clinical.doctor_workspace_presence SET closed_at = {now}
            WHERE doctor_id = {doctorId} AND patient_id = {patientId} AND closed_at IS NULL
            """, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> LiveAsync(DbContext db, IClock clock, CancellationToken ct)
    {
        var since = clock.UtcNow - WorkspacePresenceRules.StaleAfter;
        var rows = await db.Set<DoctorWorkspacePresence>().AsNoTracking()
            .Where(p => p.ClosedAt == null && p.LastSeenAt >= since)
            .Select(p => new { p.PatientId, p.VisitId, p.OpenedAt, p.LastSeenAt })
            .ToListAsync(ct);
        // Two Doctors may have the same file open: the patient is listed once, with the most recently refreshed Visit.
        return Results.Ok(rows.GroupBy(r => r.PatientId)
            .Select(g => new DoctorPresenceDto(g.Key, g.MaxBy(r => r.LastSeenAt)!.VisitId, g.Min(r => r.OpenedAt)))
            .OrderBy(p => p.OpenSince).ToList());
    }
}
