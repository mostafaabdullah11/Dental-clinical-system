using System.Text;
using System.Text.Json;
using Clinic.Modules.Patients.Contracts;
using Clinic.Modules.Scheduling.Contracts;
using Clinic.Modules.Scheduling.Domain;
using Clinic.Modules.Scheduling.Infrastructure;
using Clinic.Modules.Staff.Contracts;
using Clinic.SharedKernel.Errors;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Clinic.Modules.Scheduling.Features.Doctor;

// Doctor audience: an architecture test fails if this namespace depends on patient contact contracts or [ContactData] types.

/// <summary>
/// The Doctor's day (Owner decision 2026-10-31: Reception → Doctor real-time handoff): today's derived arrival queue (FR-SCH-011)
/// and today's own appointments, both projected with the Doctor DTOs only (no contact, no Sales notes, no Original Sales).
/// </summary>
internal sealed class DoctorDayViews(DbContext db, ClinicCalendar calendar, IPatientDirectory patients, DoctorAppointmentViews appointments)
{
    public async Task<IReadOnlyList<DoctorQueueItemDto>> QueueAsync(Guid doctorId, CancellationToken ct)
    {
        var (dayStart, dayEnd, _) = await TodayAsync(ct);
        var rows = await (from a in db.Set<Appointment>().AsNoTracking()
                          join r in db.Set<AppointmentArrival>().AsNoTracking() on a.Id equals r.AppointmentId
                          where a.DoctorId == doctorId && r.VoidedAt == null && a.StartAt >= dayStart && a.StartAt < dayEnd
                                && (a.Status == AppointmentStatuses.Scheduled || a.Status == AppointmentStatuses.Confirmed)
                          orderby r.ArrivedAt
                          select new { a.Id, a.PatientId, a.Reason, a.StartAt, a.DurationMinutes, r.ArrivedAt }).ToListAsync(ct);
        var refs = await patients.FindClinicalManyAsync(rows.Select(r => r.PatientId), ct);
        return rows.Select(r => new DoctorQueueItemDto(r.Id, DoctorAppointmentViews.Ref(r.PatientId, refs), r.Reason, r.StartAt,
            r.DurationMinutes, r.ArrivedAt)).ToList();
    }

    public async Task<DoctorTodayDto> SnapshotAsync(Guid doctorId, Guid? viewerUserId, CancellationToken ct)
    {
        var (dayStart, dayEnd, today) = await TodayAsync(ct);
        var rows = await db.Set<Appointment>().AsNoTracking().Where(a => a.DoctorId == doctorId).Between(dayStart, dayEnd)
            .OrderBy(a => a.StartAt).ThenBy(a => a.Id).ToListAsync(ct);
        return new DoctorTodayDto(today, await QueueAsync(doctorId, ct), await appointments.ProjectAsync(rows, viewerUserId, ct));
    }

    /// <summary>A cheap fingerprint of the day: any booking, status change or arrival (recorded or voided) changes it.</summary>
    public async Task<string> FingerprintAsync(Guid doctorId, CancellationToken ct)
    {
        var (dayStart, dayEnd, today) = await TodayAsync(ct);
        var rows = await db.Set<Appointment>().AsNoTracking().Where(a => a.DoctorId == doctorId).Between(dayStart, dayEnd)
            .OrderBy(a => a.Id).Select(a => new { a.Id, a.RowVersion }).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var arrivals = await db.Set<AppointmentArrival>().AsNoTracking().Where(a => ids.Contains(a.AppointmentId))
            .OrderBy(a => a.Id).Select(a => new { a.Id, Voided = a.VoidedAt != null }).ToListAsync(ct);
        var builder = new StringBuilder(today.ToString("O"));
        rows.ForEach(r => builder.Append('|').Append(r.Id).Append(':').Append(r.RowVersion));
        arrivals.ForEach(a => builder.Append('|').Append(a.Id).Append(a.Voided ? 'v' : 'l'));
        return builder.ToString();
    }

    private async Task<(DateTimeOffset Start, DateTimeOffset End, DateOnly Today)> TodayAsync(CancellationToken ct)
    {
        var today = await calendar.TodayAsync(ct);
        return (await calendar.StartOfDayAsync(today, ct), await calendar.StartOfDayAsync(today.AddDays(1), ct), today);
    }
}

/// <summary>
/// <c>GET /api/doctor/today/stream</c> (text/event-stream): the <see cref="DoctorTodayDto"/> on connect and on every change of the
/// Doctor's day. The stream never renews the sliding session and ends at the session's expiry (or after a few minutes), so the
/// browser reconnects and every reconnect is authenticated and authorized again (idle timeout, deactivation, password change).
/// </summary>
internal static class DoctorDayStream
{
    private static readonly TimeSpan Recheck = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(15);

    public static async Task RunAsync(HttpContext http, ICurrentStaff staff, DoctorDayViews views, DoctorDaySignals signals, IOptions<JsonOptions> json,
        IConfiguration configuration)
    {
        // One connection lives at most this long (default 5 minutes); the browser then reconnects through authentication again.
        var maxLifetime = TimeSpan.FromSeconds(configuration.GetValue("Scheduling:LiveStreamSeconds", 300));
        // Wall-clock time for the connection itself; the Doctor's "today" comes from the clinic calendar (IClock).
        var time = TimeProvider.System;
        var ct = http.RequestAborted;
        var own = await staff.DoctorIdAsync(ct) ?? throw AppException.NotFound();
        var deadline = time.GetUtcNow() + maxLifetime;
        if (http.Features.Get<IAuthenticateResultFeature>()?.AuthenticateResult?.Properties?.ExpiresUtc is { } expires && expires < deadline)
        {
            deadline = expires;
        }

        var response = http.Response;
        response.ContentType = "text/event-stream";
        response.Headers["X-Accel-Buffering"] = "no";
        http.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        await response.WriteAsync("retry: 2000\n\n", ct);
        await response.Body.FlushAsync(ct);

        string? last = null;
        var lastWrite = time.GetUtcNow();
        try
        {
            while (!ct.IsCancellationRequested && time.GetUtcNow() < deadline)
            {
                var fingerprint = await views.FingerprintAsync(own, ct);
                if (fingerprint != last)
                {
                    var snapshot = await views.SnapshotAsync(own, staff.UserId, ct);
                    await response.WriteAsync($"event: today\ndata: {JsonSerializer.Serialize(snapshot, json.Value.SerializerOptions)}\n\n", ct);
                    await response.Body.FlushAsync(ct);
                    last = fingerprint;
                    lastWrite = time.GetUtcNow();
                }
                else if (time.GetUtcNow() - lastWrite >= Heartbeat)
                {
                    await response.WriteAsync(": keep-alive\n\n", ct);
                    await response.Body.FlushAsync(ct);
                    lastWrite = time.GetUtcNow();
                }

                await Task.WhenAny(Task.Delay(Recheck, time, ct), signals.NextAsync(own));
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The browser closed the page or navigated away.
        }
    }
}
