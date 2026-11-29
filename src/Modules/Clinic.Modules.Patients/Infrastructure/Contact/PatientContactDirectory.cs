using Clinic.Modules.Patients.Contracts;
using Clinic.Modules.Patients.Contracts.Contact;
using Clinic.Modules.Patients.Domain.Contact;
using Clinic.SharedKernel.Paging;
using Clinic.SharedKernel.Validation;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Modules.Patients.Infrastructure.Contact;

internal sealed class PatientContactDirectory(DbContext db) : IPatientContactDirectory
{
    public async Task<IReadOnlyDictionary<Guid, PatientContactSummary>> FindManyAsync(IEnumerable<Guid> patientIds, CancellationToken cancellationToken)
    {
        var ids = patientIds.Distinct().ToList();
        return await db.Set<PatientContact>().AsNoTracking().Where(c => ids.Contains(c.PatientId))
            .Select(c => new PatientContactSummary(c.PatientId, c.Phone, c.Whatsapp,
                c.PatientSource == PatientSources.Lead && c.OriginalSalesEmployeeId != null ? c.OriginalSalesEmployeeId : c.ResponsibleSalesEmployeeId))
            .ToDictionaryAsync(c => c.PatientId, cancellationToken);
    }
}

internal sealed class PatientPhoneLookup(DbContext db) : IPatientPhoneLookup
{
    public async Task<bool> AnyWithPhoneAsync(string phone, CancellationToken cancellationToken)
    {
        var wanted = PhoneDigits.Of(phone);
        if (wanted.Length < PhoneDigits.MinimumForMatch)
        {
            return false;
        }

        var prefix = LikePattern.Escape(phone.Trim()) + "%";
        var candidates = await db.Set<PatientContact>().AsNoTracking()
            .Where(c => c.Phone != null && EF.Functions.Like(c.Phone, prefix, @"\"))
            .Select(c => c.Phone!).ToListAsync(cancellationToken);
        return candidates.Any(c => PhoneDigits.Of(c) == wanted);
    }
}

internal sealed class PatientAttributionSource(DbContext db) : IPatientAttributionSource
{
    public async Task<IReadOnlyDictionary<Guid, PatientAttribution>> AttributionsAsync(IEnumerable<Guid> patientIds, CancellationToken cancellationToken)
    {
        var ids = patientIds.Distinct().ToList();
        return await db.Set<PatientContact>().AsNoTracking().Where(c => ids.Contains(c.PatientId))
            .Select(c => new PatientAttribution(c.PatientId, c.PatientSource, c.OriginalSalesEmployeeId))
            .ToDictionaryAsync(c => c.PatientId, cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> LeadPatientsOfAsync(Guid originalSalesEmployeeId, CancellationToken cancellationToken) =>
        await db.Set<PatientContact>().AsNoTracking()
            .Where(c => c.PatientSource == PatientSources.Lead && c.OriginalSalesEmployeeId == originalSalesEmployeeId)
            .Select(c => c.PatientId).ToListAsync(cancellationToken);
}
