using Clinic.Modules.Clinical.Contracts;
using Clinic.Modules.Clinical.Domain;
using Clinic.Modules.Clinical.Infrastructure;
using Clinic.Modules.Patients.Contracts;
using Clinic.SharedKernel.Errors;
using Clinic.SharedKernel.Paging;
using Clinic.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Modules.Clinical.Features.Doctor;

// Doctor audience: an architecture test fails if this namespace depends on patient contact contracts or [ContactData] types.

/// <summary>
/// One of the Doctor's recent patients: identity, age and the Doctor's last Visit (date, status, the procedures recorded in it).
/// No contact data, CRM data, Original Sales or finance exists on this type.
/// </summary>
public sealed record DoctorRecentPatientDto(
    Guid Id, string PatientCode, string FullName, AgeDisplay AgeDisplay, Guid LastVisitId, DateTimeOffset LastVisitAt, string LastVisitStatus,
    IReadOnlyList<string> LastTreatments, int VisitCount);

/// <summary>
/// The Doctor's Patients page (Owner decision 2026-11-01): the patients this Doctor saw most recently, newest first, paged
/// (10 by default, «عرض المزيد» asks for the next page). Identity comes from the principal; no Doctor id is accepted.
/// </summary>
internal static class DoctorRecentPatients
{
    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 50;

    public static void Map(RouteGroupBuilder doctor) =>
        doctor.MapGet("/patients/recent", ListAsync).RequirePermission(PermissionKeys.ClinicalVisitsRead, PermissionKeys.PatientsSearchClinical)
            .Produces<PagedResult<DoctorRecentPatientDto>>();

    private static async Task<IResult> ListAsync(int? page, int? pageSize, ClinicalActor actor, DbContext db, IPatientDirectory patients, CancellationToken ct)
    {
        var size = pageSize ?? DefaultPageSize;
        var number = page ?? 1;
        if (number < 1 || size is < 1 or > MaxPageSize)
        {
            throw AppException.Validation(number < 1 ? "page" : "pageSize", FieldErrorCodes.OutOfRange);
        }

        var own = await actor.RequireDoctorAsync(ct);
        var perPatient = db.Set<Visit>().AsNoTracking().Where(v => v.DoctorId == own)
            .GroupBy(v => v.PatientId)
            .Select(g => new { PatientId = g.Key, LastAt = g.Max(v => v.StartedAt), Count = g.Count() });
        var total = await perPatient.CountAsync(ct);
        var rows = await perPatient.OrderByDescending(r => r.LastAt).ThenBy(r => r.PatientId).Skip((number - 1) * size).Take(size).ToListAsync(ct);

        var ids = rows.Select(r => r.PatientId).ToList();
        var lastVisits = await db.Set<Visit>().AsNoTracking().Where(v => v.DoctorId == own && ids.Contains(v.PatientId)).ToListAsync(ct);
        var last = rows.ToDictionary(r => r.PatientId, r => lastVisits.Where(v => v.PatientId == r.PatientId).OrderByDescending(v => v.StartedAt).First());
        var visitIds = last.Values.Select(v => v.Id).ToList();
        var treatments = await (from r in db.Set<TreatmentRecord>().AsNoTracking()
                                join c in db.Set<TreatmentCase>().AsNoTracking() on r.TreatmentCaseId equals c.Id
                                join t in db.Set<ProcedureType>().AsNoTracking() on c.ProcedureTypeId equals t.Id
                                where visitIds.Contains(r.VisitId)
                                orderby r.CreatedAt
                                select new { r.VisitId, t.Code, t.Name }).ToListAsync(ct);
        var refs = await patients.FindClinicalManyAsync(ids, ct);

        var items = rows.Where(r => refs.ContainsKey(r.PatientId)).Select(r =>
        {
            var p = refs[r.PatientId];
            var visit = last[r.PatientId];
            return new DoctorRecentPatientDto(p.Id, p.PatientCode, p.FullName, p.AgeDisplay, visit.Id, visit.StartedAt, visit.Status,
                treatments.Where(t => t.VisitId == visit.Id).Select(t => ProcedureDisplayNames.For(t.Code, t.Name)).Distinct().ToList(), r.Count);
        }).ToList();
        return Results.Ok(new PagedResult<DoctorRecentPatientDto>(items, number, size, total));
    }
}
