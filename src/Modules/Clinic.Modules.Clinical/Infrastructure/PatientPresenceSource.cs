using Clinic.Modules.Clinical.Contracts;
using Clinic.Modules.Clinical.Domain;
using Clinic.Modules.Patients.Contracts;
using Clinic.Modules.Scheduling.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Modules.Clinical.Infrastructure;

/// <summary>
/// Owner decision 2026-11-13 (commission eligibility): a patient has genuinely come to the clinic when Reception recorded an Arrival
/// (not voided) or a Doctor finalized a Visit for them — whichever happened first. A booking, a confirmation or a No Show is not
/// presence. Times only: no clinical value leaves this class.
/// </summary>
internal sealed class PatientPresenceSource(DbContext db, IArrivalReader arrivals) : IPatientPresenceSource
{
    public async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> FirstPresenceAsync(IEnumerable<Guid> patientIds, CancellationToken cancellationToken)
    {
        var ids = patientIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, DateTimeOffset>();
        }

        var first = new Dictionary<Guid, DateTimeOffset>(await arrivals.FirstArrivalsAsync(ids, cancellationToken));
        var finalized = await db.Set<Visit>().AsNoTracking()
            .Where(v => ids.Contains(v.PatientId) && v.Status == VisitStatuses.Finalized && v.FinalizedAt != null)
            .GroupBy(v => v.PatientId).Select(g => new { PatientId = g.Key, First = g.Min(v => v.FinalizedAt!.Value) }).ToListAsync(cancellationToken);
        foreach (var visit in finalized)
        {
            if (!first.TryGetValue(visit.PatientId, out var arrived) || visit.First < arrived)
            {
                first[visit.PatientId] = visit.First;
            }
        }

        return first;
    }

    public async Task<IReadOnlyList<Guid>> FirstPresentBetweenAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        // Candidates: anyone present in the range; those whose FIRST presence is in the range are kept.
        var candidates = (await arrivals.PatientsArrivedBetweenAsync(from, to, cancellationToken))
            .Concat(await db.Set<Visit>().AsNoTracking()
                .Where(v => v.Status == VisitStatuses.Finalized && v.FinalizedAt >= @from && v.FinalizedAt < to)
                .Select(v => v.PatientId).Distinct().ToListAsync(cancellationToken))
            .Distinct().ToList();
        return (await FirstPresenceAsync(candidates, cancellationToken)).Where(p => p.Value >= from && p.Value < to).Select(p => p.Key).ToList();
    }
}
