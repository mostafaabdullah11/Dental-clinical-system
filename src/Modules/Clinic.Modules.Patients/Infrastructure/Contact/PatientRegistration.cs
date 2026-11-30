using Clinic.Modules.Configuration.Contracts;
using Clinic.Modules.Patients.Contracts;
using Clinic.Modules.Patients.Contracts.Contact;
using Clinic.Modules.Patients.Domain;
using Clinic.Modules.Patients.Domain.Contact;
using Clinic.SharedKernel.Errors;
using Clinic.SharedKernel.Persistence;
using Clinic.SharedKernel.Security;
using Clinic.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Modules.Patients.Infrastructure.Contact;

/// <summary>
/// Creates a patient and its contact profile in the current unit of work. Walk-In registration (FR-PAT-001)
/// never stores an Original Sales Employee; the registering user is recorded only as created_by_user_id and never
/// acquires commission ownership. The Lead-sourced path (FR-PAT-002) is reachable only through the CRM contract. A Moderator or Sales /
/// Reception registration (Owner decisions 2026-11-03 / 2026-11-05) is a Walk-In registration that also records the responsible Sales
/// employee: responsibility only, so it still has no Original Sales Employee and earns no commission.
/// </summary>
internal sealed class PatientRegistration(
    DbContext db, IClinicSettings settings, IAuditWriter audit, ICurrentActor actor, IClock clock) : IPatientRegistration
{
    public Task<RegisteredPatient> AddWalkInPatientAsync(
        PatientIdentityInput identity, PatientContactInput contact, CancellationToken cancellationToken) =>
        AddAsync(identity, contact, PatientSources.WalkIn, null, null, cancellationToken);

    public Task<RegisteredPatient> AddDirectPatientAsync(
        PatientIdentityInput identity, PatientContactInput contact, Guid responsibleSalesEmployeeId, CancellationToken cancellationToken) =>
        AddAsync(identity, contact, PatientSources.WalkIn, null, responsibleSalesEmployeeId, cancellationToken);

    /// <summary>
    /// A Walk-In / Direct registration from the Sales or Manager form, carrying that form's optional registration key (stored once, unique).
    /// <paramref name="responsibleSalesEmployeeId"/> is the Sales / Reception registrar (responsibility only), null for a Manager.
    /// </summary>
    internal Task<RegisteredPatient> AddFromFormAsync(PatientIdentityInput identity, PatientContactInput contact, Guid? responsibleSalesEmployeeId,
        Guid? registrationKey, CancellationToken cancellationToken) =>
        AddAsync(identity, contact, PatientSources.WalkIn, null, responsibleSalesEmployeeId, cancellationToken, registrationKey);

    public Task<RegisteredPatient> AddLeadSourcedPatientAsync(
        PatientIdentityInput identity, PatientContactInput contact, Guid originalSalesEmployeeId, CancellationToken cancellationToken) =>
        AddAsync(identity, contact, PatientSources.Lead, originalSalesEmployeeId, null, cancellationToken);

    /// <summary>
    /// Owner decision 2026-11-29: the Manager's import of a patient from the clinic's old daily sheet — a Walk-In with no Original or
    /// Responsible Sales employee (no commission), marked <see cref="Patient.LegacyImport"/>, and the only registration that may have no
    /// date of birth and no age. The import's mandatory key makes a repeated run return the same patient.
    /// </summary>
    internal Task<RegisteredPatient> AddLegacyImportAsync(PatientIdentityInput identity, PatientContactInput contact, Guid registrationKey,
        CancellationToken cancellationToken) =>
        AddAsync(identity, contact, PatientSources.WalkIn, null, null, cancellationToken, registrationKey, legacyImport: true);

    private async Task<RegisteredPatient> AddAsync(PatientIdentityInput identity, PatientContactInput contact, string source,
        Guid? originalSalesEmployeeId, Guid? responsibleSalesEmployeeId, CancellationToken cancellationToken, Guid? registrationKey = null,
        bool legacyImport = false)
    {
        var now = clock.UtcNow;
        var today = await settings.GetClinicTodayAsync(now, cancellationToken);
        PatientIdentityRules.Validate(identity.DateOfBirth, identity.AgeYearsRecorded, today, ageMayBeMissing: legacyImport);

        var patient = new Patient
        {
            Id = Guid.CreateVersion7(),
            FullName = identity.FullName.Trim(),
            DateOfBirth = identity.DateOfBirth,
            AgeYearsRecorded = identity.AgeYearsRecorded is { } age ? (short)age : null,
            AgeRecordedOn = identity.AgeYearsRecorded is null ? null : today,
            RegisteredAt = now,
            CreatedAt = now,
            CreatedByUserId = actor.UserId,
            RegistrationKey = registrationKey,
            LegacyImport = legacyImport,
        };
        db.Set<Patient>().Add(patient);
        db.Set<PatientContact>().Add(new PatientContact
        {
            PatientId = patient.Id,
            Phone = Clean(contact.Phone),
            Whatsapp = Clean(contact.Whatsapp),
            Email = Clean(contact.Email),
            Address = Clean(contact.Address),
            CrmNotes = Clean(contact.CrmNotes),
            PatientSource = source,
            OriginalSalesEmployeeId = originalSalesEmployeeId,
            ResponsibleSalesEmployeeId = responsibleSalesEmployeeId,
            CreatedAt = now,
            CreatedByUserId = actor.UserId,
        });
        // No name, phone or other contact value in the entry: the source and, for a Moderator registration, the assigned employee only.
        audit.Add(new AuditEvent("patients.registered", "patients.patients", patient.Id.ToString(), NewValue: responsibleSalesEmployeeId is { } responsible
            ? new { patientSource = source, responsibleSalesEmployeeId = responsible }
            : legacyImport ? new { patientSource = source, legacyImport = true } : new { patientSource = source }));

        // Saved inside the caller's transaction (if any); the database assigns patient_code.
        await db.SaveChangesAsync(cancellationToken);
        return new RegisteredPatient(patient.Id, patient.PatientCode);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

internal static class PatientIdentityRules
{
    public const int MinAge = 0;
    public const int MaxAge = 120;

    /// <summary>
    /// DOB or recorded age (0..120); a DOB in the future is invalid. A DOB is never inferred from an age. Only the legacy import
    /// (<paramref name="ageMayBeMissing"/>, Owner decision 2026-11-29) may have neither.
    /// </summary>
    public static void Validate(DateOnly? dateOfBirth, int? ageYearsRecorded, DateOnly today, bool ageMayBeMissing = false)
    {
        if (dateOfBirth is null && ageYearsRecorded is null && !ageMayBeMissing)
        {
            throw AppException.Validation("dateOfBirth", FieldErrorCodes.Required);
        }

        if (ageYearsRecorded is < MinAge or > MaxAge)
        {
            throw AppException.Validation("ageYearsRecorded", FieldErrorCodes.OutOfRange);
        }

        if (dateOfBirth is { } dob && dob > today)
        {
            throw AppException.Validation("dateOfBirth", FieldErrorCodes.OutOfRange);
        }
    }
}
