using Clinic.Modules.Scheduling.Contracts;
using Clinic.Modules.Scheduling.Domain;
using Clinic.Modules.Scheduling.Features;
using Clinic.Modules.Staff.Contracts;
using Clinic.SharedKernel.Errors;
using Clinic.SharedKernel.Persistence;
using Clinic.SharedKernel.Security;
using Clinic.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Modules.Scheduling.Infrastructure;

/// <summary>
/// FR-SCH-001 / FR-SCH-002: weekly Doctor availability. Ranges are withdrawn, never deleted; live ranges of one Doctor
/// may not overlap (exclusion constraint). Availability is guidance for booking: appointments may still overlap.
/// </summary>
internal sealed class AvailabilityService(DbContext db, IAuditWriter audit, ICurrentActor actor, IClock clock, IDoctorDirectory doctors,
    AppointmentNotices notices)
{
    private const string OverlapConstraint = "ex_availability_ranges_no_overlap";
    private const string WorkingHoursOverlapConstraint = "ex_doctor_working_hours_no_overlap";

    public async Task<AvailabilityWeekDto> GetWeekAsync(Guid doctorId, DateOnly weekStart, CancellationToken ct)
    {
        var week = await db.Set<AvailabilityWeek>().AsNoTracking().SingleOrDefaultAsync(w => w.DoctorId == doctorId && w.WeekStartDate == weekStart, ct);
        if (week is null)
        {
            return new AvailabilityWeekDto(doctorId, weekStart, "None", null, [], null);
        }

        return new AvailabilityWeekDto(doctorId, weekStart, week.Status, week.PublishedAt, await LiveRangesAsync(week.Id, ct), ETags.Format(week.RowVersion));
    }

    public async Task<AvailabilityWeekDto> SaveWeekAsync(Guid doctorId, DateOnly weekStart, IReadOnlyList<AvailabilityRangeInput> ranges, string? ifMatch,
        CancellationToken ct)
    {
        if (await doctors.FindAsync(doctorId, ct) is null)
        {
            throw AppException.NotFound();
        }

        if (ranges.Any(r => r.Date < weekStart || r.Date > weekStart.AddDays(6)))
        {
            throw AppException.Validation("ranges", FieldErrorCodes.OutOfRange);
        }

        var ordered = ranges.OrderBy(r => r.Date).ThenBy(r => r.Start).ToList();
        for (var i = 1; i < ordered.Count; i++)
        {
            if (ordered[i].Date == ordered[i - 1].Date && ordered[i].Start < ordered[i - 1].End)
            {
                throw AppException.Coded(409, SchedulingErrors.AvailabilityOverlap);
            }
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var week = await db.Set<AvailabilityWeek>()
            .FromSqlInterpolated($"SELECT w.*, w.xmin FROM scheduling.availability_weeks w WHERE w.doctor_id = {doctorId} AND w.week_start_date = {weekStart} FOR UPDATE")
            .SingleOrDefaultAsync(ct);
        if (week is null)
        {
            week = new AvailabilityWeek
            {
                Id = Guid.CreateVersion7(), DoctorId = doctorId, WeekStartDate = weekStart, Status = AvailabilityWeekStatuses.Draft, CreatedAt = clock.UtcNow,
            };
            db.Set<AvailabilityWeek>().Add(week);
        }
        else
        {
            AppointmentCommands.RequireIfMatch(ifMatch, week.RowVersion);
            var now = clock.UtcNow;
            foreach (var live in await db.Set<AvailabilityRange>().Where(r => r.WeekId == week.Id && r.WithdrawnAt == null).ToListAsync(ct))
            {
                live.WithdrawnAt = now;
            }
        }

        await db.SaveChangesAsync(ct);
        foreach (var range in ordered)
        {
            db.Set<AvailabilityRange>().Add(new AvailabilityRange
            {
                Id = Guid.CreateVersion7(), WeekId = week.Id, DoctorId = doctorId, DayDate = range.Date, StartTime = range.Start, EndTime = range.End,
            });
        }

        audit.Add(new AuditEvent("scheduling.availability.saved", "scheduling.availability_weeks", week.Id.ToString(),
            NewValue: new { doctorId, weekStart, ranges = ordered.Count }));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (DbErrors.IsExclusionViolation(e, OverlapConstraint))
        {
            throw AppException.Coded(409, SchedulingErrors.AvailabilityOverlap);
        }

        await transaction.CommitAsync(ct);
        db.ChangeTracker.Clear();
        return await GetWeekAsync(doctorId, weekStart, ct);
    }

    public async Task<AvailabilityWeekDto> PublishAsync(Guid doctorId, DateOnly weekStart, string? ifMatch, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var week = await db.Set<AvailabilityWeek>()
            .FromSqlInterpolated($"SELECT w.*, w.xmin FROM scheduling.availability_weeks w WHERE w.doctor_id = {doctorId} AND w.week_start_date = {weekStart} FOR UPDATE")
            .SingleOrDefaultAsync(ct) ?? throw AppException.NotFound();
        if (week.Status != AvailabilityWeekStatuses.Published)
        {
            AppointmentCommands.RequireIfMatch(ifMatch, week.RowVersion);
            week.Status = AvailabilityWeekStatuses.Published;
            week.PublishedAt = clock.UtcNow;
            week.PublishedByUserId = actor.UserId;
            audit.Add(new AuditEvent("scheduling.availability.published", "scheduling.availability_weeks", week.Id.ToString(),
                NewValue: new { doctorId, weekStart }));
            await db.SaveChangesAsync(ct);
            await notices.ScheduleChangedAsync(doctorId, ct);
        }

        await transaction.CommitAsync(ct);
        db.ChangeTracker.Clear();
        return await GetWeekAsync(doctorId, weekStart, ct);
    }

    /// <summary>
    /// The Doctor's working hours per day between two dates (Sales booking guidance, Doctor schedule): a day inside a
    /// published week shows that week's live ranges (none = a day off that week); any other day shows the Manager-defined
    /// standing week for its weekday. Draft weeks change nothing until published.
    /// </summary>
    public async Task<IReadOnlyList<AvailabilityRangeDto>> EffectiveRangesAsync(Guid doctorId, DateOnly firstDay, DateOnly lastDay, CancellationToken ct)
    {
        var weeks = await db.Set<AvailabilityWeek>().AsNoTracking()
            .Where(w => w.DoctorId == doctorId && w.Status == AvailabilityWeekStatuses.Published
                        && w.WeekStartDate >= firstDay.AddDays(-6) && w.WeekStartDate <= lastDay)
            .Select(w => new { w.Id, w.WeekStartDate }).ToListAsync(ct);
        var covered = weeks.SelectMany(w => Enumerable.Range(0, 7).Select(w.WeekStartDate.AddDays)).ToHashSet();
        var weekIds = weeks.Select(w => w.Id).ToList();
        var result = await db.Set<AvailabilityRange>().AsNoTracking()
            .Where(r => weekIds.Contains(r.WeekId) && r.WithdrawnAt == null && r.DayDate >= firstDay && r.DayDate <= lastDay)
            .Select(r => new AvailabilityRangeDto(r.Id, r.DayDate, r.StartTime, r.EndTime)).ToListAsync(ct);

        var standing = await LiveWorkingHoursAsync(doctorId, ct);
        for (var day = firstDay; day <= lastDay; day = day.AddDays(1))
        {
            if (!covered.Contains(day))
            {
                var weekday = (short)day.DayOfWeek;
                result.AddRange(standing.Where(h => h.Weekday == weekday).Select(h => new AvailabilityRangeDto(h.Id, day, h.StartTime, h.EndTime)));
            }
        }

        return result.OrderBy(r => r.Date).ThenBy(r => r.Start).ToList();
    }

    public async Task<WorkingScheduleDto> GetWorkingScheduleAsync(Guid doctorId, CancellationToken ct)
    {
        var schedule = await db.Set<DoctorWorkingSchedule>().AsNoTracking().SingleOrDefaultAsync(s => s.DoctorId == doctorId, ct);
        var ranges = (await LiveWorkingHoursAsync(doctorId, ct)).Select(h => new WorkingHoursRangeDto(h.Weekday, h.StartTime, h.EndTime)).ToList();
        return new WorkingScheduleDto(doctorId, schedule is not null, ranges, schedule?.UpdatedAt, schedule is null ? null : ETags.Format(schedule.RowVersion));
    }

    /// <summary>
    /// Owner decision 2026-10-31: the Manager defines (at Doctor creation) and later changes the standing week. The previous
    /// ranges are withdrawn, never deleted; the first save needs no If-Match, every later one does.
    /// </summary>
    public async Task<WorkingScheduleDto> SaveWorkingScheduleAsync(Guid doctorId, IReadOnlyList<WorkingHoursRangeDto> ranges, string? ifMatch, CancellationToken ct)
    {
        if (await doctors.FindAsync(doctorId, ct) is null)
        {
            throw AppException.NotFound();
        }

        var ordered = ranges.OrderBy(r => r.Weekday).ThenBy(r => r.Start).ToList();
        for (var i = 1; i < ordered.Count; i++)
        {
            if (ordered[i].Weekday == ordered[i - 1].Weekday && ordered[i].Start < ordered[i - 1].End)
            {
                throw AppException.Coded(409, SchedulingErrors.AvailabilityOverlap);
            }
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var now = clock.UtcNow;
        var schedule = await db.Set<DoctorWorkingSchedule>()
            .FromSqlInterpolated($"SELECT s.*, s.xmin FROM scheduling.doctor_working_schedules s WHERE s.doctor_id = {doctorId} FOR UPDATE")
            .SingleOrDefaultAsync(ct);
        if (schedule is null)
        {
            schedule = new DoctorWorkingSchedule { DoctorId = doctorId, CreatedAt = now, UpdatedAt = now, UpdatedByUserId = actor.UserId };
            db.Set<DoctorWorkingSchedule>().Add(schedule);
        }
        else
        {
            AppointmentCommands.RequireIfMatch(ifMatch, schedule.RowVersion);
            schedule.UpdatedAt = now;
            schedule.UpdatedByUserId = actor.UserId;
            foreach (var live in await db.Set<DoctorWorkingHours>().Where(h => h.DoctorId == doctorId && h.WithdrawnAt == null).ToListAsync(ct))
            {
                live.WithdrawnAt = now;
            }
        }

        await db.SaveChangesAsync(ct);
        foreach (var range in ordered)
        {
            db.Set<DoctorWorkingHours>().Add(new DoctorWorkingHours
            {
                Id = Guid.CreateVersion7(), DoctorId = doctorId, Weekday = (short)range.Weekday, StartTime = range.Start, EndTime = range.End, CreatedAt = now,
            });
        }

        audit.Add(new AuditEvent("scheduling.working_hours.saved", "scheduling.doctor_working_schedules", doctorId.ToString(),
            NewValue: new { doctorId, ranges = ordered.Select(r => $"{r.Weekday}:{r.Start:HH\\:mm}-{r.End:HH\\:mm}").ToList() }));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (DbErrors.IsExclusionViolation(e, WorkingHoursOverlapConstraint))
        {
            throw AppException.Coded(409, SchedulingErrors.AvailabilityOverlap);
        }

        await notices.ScheduleChangedAsync(doctorId, ct);
        await transaction.CommitAsync(ct);
        db.ChangeTracker.Clear();
        return await GetWorkingScheduleAsync(doctorId, ct);
    }

    private async Task<List<DoctorWorkingHours>> LiveWorkingHoursAsync(Guid doctorId, CancellationToken ct) =>
        await db.Set<DoctorWorkingHours>().AsNoTracking().Where(h => h.DoctorId == doctorId && h.WithdrawnAt == null)
            .OrderBy(h => h.Weekday).ThenBy(h => h.StartTime).ToListAsync(ct);

    public async Task<IReadOnlyList<BookedRangeDto>> BookedAsync(Guid doctorId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct) =>
        await db.Set<EffectiveBookedRange>().AsNoTracking()
            .Where(b => b.DoctorId == doctorId && b.StartAt < to && b.EffectiveEndAt > from)
            .OrderBy(b => b.StartAt)
            .Select(b => new BookedRangeDto(b.AppointmentId, b.StartAt, b.EffectiveEndAt)).ToListAsync(ct);

    private async Task<IReadOnlyList<AvailabilityRangeDto>> LiveRangesAsync(Guid weekId, CancellationToken ct) =>
        await db.Set<AvailabilityRange>().AsNoTracking().Where(r => r.WeekId == weekId && r.WithdrawnAt == null)
            .OrderBy(r => r.DayDate).ThenBy(r => r.StartTime)
            .Select(r => new AvailabilityRangeDto(r.Id, r.DayDate, r.StartTime, r.EndTime)).ToListAsync(ct);
}

internal static class AppointmentQueries
{
    public static IQueryable<Appointment> Between(this IQueryable<Appointment> query, DateTimeOffset? from, DateTimeOffset? to) =>
        query.Where(a => (from == null || a.StartAt >= from) && (to == null || a.StartAt < to));

    public static bool IsOpen(this Appointment appointment) => AppointmentStatuses.IsOpen(appointment.Status);
}
