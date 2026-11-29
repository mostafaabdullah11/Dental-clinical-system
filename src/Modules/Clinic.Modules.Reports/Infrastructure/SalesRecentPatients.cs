using Clinic.Modules.Patients.Contracts;
using Clinic.SharedKernel.Errors;
using Clinic.SharedKernel.Paging;
using Clinic.SharedKernel.Security;
using Clinic.SharedKernel.Time;

namespace Clinic.Modules.Reports.Infrastructure;

/// <summary>The patient's next active appointment (Scheduled / Confirmed / In Treatment, not yet over) — date, status and Doctor only.</summary>
public sealed record SalesNextAppointmentDto(Guid Id, DateTimeOffset StartAt, int DurationMinutes, string Status, string DoctorName);

/// <summary>
/// One row of the Sales / Reception «آخر المرضى» list (Owner decision 2026-11-01): identity, age, phone (contact data Sales may read),
/// registration time, the last completed visit's date, the next active appointment and the outstanding balance (the same figure as the
/// patient balance). It has no clinical, prescription, lab or CRM-ownership member — nothing of the Doctor's record.
/// </summary>
[ContactData]
public sealed record SalesRecentPatientDto(
    Guid Id, string PatientCode, string FullName, AgeDisplay AgeDisplay, string? Phone, DateTimeOffset RegisteredAt, DateTimeOffset? LastVisitAt,
    SalesNextAppointmentDto? NextAppointment, decimal Outstanding);

/// <summary>
/// «آخر المرضى» for Sales / Reception: the most recently registered patients first (created_at DESC, id DESC — stable), 10 per page by
/// default, one set-based query per page plus one batched age lookup (no per-row query).
/// </summary>
internal sealed class SalesRecentPatients(ReportDb db, IPatientDirectory patients, IClock clock)
{
    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 50;

    public async Task<PagedResult<SalesRecentPatientDto>> PageAsync(int? page, int? pageSize, CancellationToken ct)
    {
        var p = page ?? 1;
        var size = pageSize ?? DefaultPageSize;
        if (p < 1)
        {
            throw AppException.Validation("page", FieldErrorCodes.OutOfRange);
        }

        if (size is < 1 or > MaxPageSize)
        {
            throw AppException.Validation("pageSize", FieldErrorCodes.OutOfRange);
        }

        var total = await db.SingleAsync("SELECT count(*)::int FROM patients.patients", r => r.GetInt32(0), ct);
        var rows = await db.QueryAsync($"""
            WITH page AS (
              SELECT p.id, p.patient_code, p.full_name, p.created_at
                FROM patients.patients p
               ORDER BY p.created_at DESC, p.id DESC
               LIMIT @p0 OFFSET @p1),
            b AS ({Dashboards.ChargeOutstandingSql} WHERE c.patient_id IN (SELECT id FROM page))
            SELECT page.id, page.patient_code, page.full_name, page.created_at, ct.phone,
                   (SELECT max(a.start_at) FROM scheduling.appointments a WHERE a.patient_id = page.id AND a.status = 'Completed'),
                   n.id, n.start_at, n.duration_minutes, n.status, d.full_name,
                   COALESCE((SELECT sum(b.outstanding) FROM b WHERE b.patient_id = page.id), 0)
              FROM page
              LEFT JOIN patients.patient_contacts ct ON ct.patient_id = page.id
              LEFT JOIN LATERAL (
                SELECT a.id, a.start_at, a.duration_minutes, a.status, a.doctor_id FROM scheduling.appointments a
                 WHERE a.patient_id = page.id AND a.status IN ('Scheduled', 'Confirmed', 'InTreatment')
                   AND a.start_at + make_interval(mins => a.duration_minutes) >= @p2
                 ORDER BY a.start_at LIMIT 1) n ON true
              LEFT JOIN staff.doctors d ON d.id = n.doctor_id
             ORDER BY page.created_at DESC, page.id DESC
            """, r => new
            {
                Id = r.GetGuid(0), Code = r.GetString(1), Name = r.GetString(2), RegisteredAt = r.GetFieldValue<DateTimeOffset>(3),
                Phone = r.IsDBNull(4) ? null : r.GetString(4), LastVisitAt = r.IsDBNull(5) ? (DateTimeOffset?)null : r.GetFieldValue<DateTimeOffset>(5),
                Next = r.IsDBNull(6) ? null : new SalesNextAppointmentDto(r.GetGuid(6), r.GetFieldValue<DateTimeOffset>(7), r.GetInt32(8), r.GetString(9),
                    r.IsDBNull(10) ? string.Empty : r.GetString(10)),
                Outstanding = r.Money(11),
            }, ct, size, (p - 1) * size, clock.UtcNow);

        var ages = await patients.FindClinicalManyAsync(rows.Select(x => x.Id), ct);
        var items = rows.Where(x => ages.ContainsKey(x.Id)).Select(x => new SalesRecentPatientDto(x.Id, x.Code, x.Name, ages[x.Id].AgeDisplay, x.Phone,
            x.RegisteredAt, x.LastVisitAt, x.Next, x.Outstanding)).ToList();
        return new PagedResult<SalesRecentPatientDto>(items, p, size, total);
    }
}
