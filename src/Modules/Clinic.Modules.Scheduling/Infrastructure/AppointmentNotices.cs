using Clinic.Modules.Notifications.Contracts;
using Clinic.Modules.Patients.Contracts;
using Clinic.Modules.Scheduling.Contracts;
using Clinic.Modules.Scheduling.Domain;
using Clinic.SharedKernel.Security;
using Clinic.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Modules.Scheduling.Infrastructure;

/// <summary>
/// Operational notifications of Scheduling (Owner decision 2026-11-13), written in the transaction of the change they report:
/// an appointment booked, rescheduled or cancelled by someone else, a Doctor's next appointment, a Doctor's working-hours change.
/// Routing: the patient's own Sales employee hears about the patient's appointments; when the patient has none, every Sales /
/// Reception user is told only if the change was made outside Reception (Manager or Doctor) — routine Reception work never
/// broadcasts. Nobody is notified of their own action. A row holds ids only (never a reason, a note or a clinical value).
/// </summary>
internal sealed class AppointmentNotices(INotificationPublisher publisher, ISalesAudience audience, ICurrentActor actor, IClock clock)
{
    public Task BookedAsync(Appointment appointment, CancellationToken ct) => ForPatientAsync(NotificationTypes.AppointmentBooked, appointment, "booked", ct);

    /// <summary>Reported on the new appointment, so opening the notification shows the new date.</summary>
    public Task RescheduledAsync(Appointment next, CancellationToken ct) => ForPatientAsync(NotificationTypes.AppointmentRescheduled, next, "rescheduled", ct);

    public Task CancelledAsync(Appointment appointment, CancellationToken ct) => ForPatientAsync(NotificationTypes.AppointmentCancelled, appointment, "cancelled", ct);

    /// <summary>FR-SCH-008: the next appointment a Doctor books from a Visit — Reception has to know about it to confirm and receive.</summary>
    public Task DoctorNextAsync(Appointment appointment, CancellationToken ct) => ForPatientAsync(NotificationTypes.DoctorNextAppointment, appointment, "next", ct);

    /// <summary>A Doctor's standing week or a published week changed: booking guidance changed for everyone at Reception.</summary>
    public async Task ScheduleChangedAsync(Guid doctorId, CancellationToken ct)
    {
        // One notification per Doctor and minute at most: saving the same schedule twice in a row does not notify twice.
        var occurrence = clock.UtcNow.ToString("yyyyMMddHHmm", System.Globalization.CultureInfo.InvariantCulture);
        await publisher.PublishAsync(new OperationalEvent(NotificationTypes.DoctorScheduleChanged, null, NotificationEntityTypes.Doctor, doctorId, occurrence),
            await audience.EveryoneAsync(actor.UserId, ct), ct);
    }

    private async Task ForPatientAsync(string type, Appointment appointment, string occurrence, CancellationToken ct)
    {
        var recipients = await audience.ForPatientAsync(appointment.PatientId, actor.UserId, orEveryone: actor.Role != Roles.SalesReception, ct);
        await publisher.PublishAsync(new OperationalEvent(type, appointment.PatientId, NotificationEntityTypes.Appointment, appointment.Id, occurrence), recipients, ct);
    }
}

/// <summary>Recorded, non-voided arrivals by patient (commission eligibility reads them through Clinical's presence source).</summary>
internal sealed class ArrivalReader(DbContext db) : IArrivalReader
{
    public async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> FirstArrivalsAsync(IEnumerable<Guid> patientIds, CancellationToken cancellationToken)
    {
        var ids = patientIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, DateTimeOffset>();
        }

        return await (from arrival in db.Set<AppointmentArrival>().AsNoTracking()
                      join appointment in db.Set<Appointment>().AsNoTracking() on arrival.AppointmentId equals appointment.Id
                      where arrival.VoidedAt == null && ids.Contains(appointment.PatientId)
                      group arrival by appointment.PatientId into g
                      select new { PatientId = g.Key, First = g.Min(a => a.ArrivedAt) }).ToDictionaryAsync(x => x.PatientId, x => x.First, cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> PatientsArrivedBetweenAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken) =>
        await (from arrival in db.Set<AppointmentArrival>().AsNoTracking()
               join appointment in db.Set<Appointment>().AsNoTracking() on arrival.AppointmentId equals appointment.Id
               where arrival.VoidedAt == null && arrival.ArrivedAt >= @from && arrival.ArrivedAt < to
               select appointment.PatientId).Distinct().ToListAsync(cancellationToken);
}

/// <summary>Active bookings for the CRM Lead workflow: Scheduled / Confirmed / In Treatment appointments that are not over yet.</summary>
internal sealed class PatientBookingReader(DbContext db, IClock clock) : IPatientBookingReader
{
    /// <summary>The longest appointment (FR-SCH-003: 480 minutes): nothing that started earlier can still be running.</summary>
    private static readonly TimeSpan LongestAppointment = TimeSpan.FromMinutes(480);

    public async Task<IReadOnlyDictionary<Guid, PatientBooking>> NextActiveAsync(IEnumerable<Guid> patientIds, CancellationToken cancellationToken)
    {
        var ids = patientIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, PatientBooking>();
        }

        var now = clock.UtcNow;
        var earliest = now - LongestAppointment;
        var rows = await db.Set<Appointment>().AsNoTracking()
            .Where(a => ids.Contains(a.PatientId) && a.StartAt >= earliest
                        && (a.Status == AppointmentStatuses.Scheduled || a.Status == AppointmentStatuses.Confirmed || a.Status == AppointmentStatuses.InTreatment))
            .OrderBy(a => a.StartAt).ThenBy(a => a.Id).ToListAsync(cancellationToken);
        return rows.Where(a => a.NominalEndAt >= now).GroupBy(a => a.PatientId)
            .ToDictionary(g => g.Key, g => g.Select(a => new PatientBooking(a.Id, a.PatientId, a.DoctorId, a.StartAt, a.DurationMinutes, a.Status)).First());
    }
}
