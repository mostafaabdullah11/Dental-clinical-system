using Clinic.Modules.Patients.Contracts;
using Clinic.Modules.Patients.Contracts.Contact;
using Clinic.Modules.Patients.Domain;
using Clinic.Modules.Patients.Features.Sales;
using Clinic.Modules.Patients.Infrastructure.Contact;
using Clinic.Modules.Patients.Infrastructure.MedicalHistory;
using Clinic.SharedKernel.Errors;
using Clinic.SharedKernel.Persistence;
using Clinic.SharedKernel.Security;
using FluentValidation;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Modules.Patients.Features.Shared;

/// <summary>
/// Owner decision 2026-11-21: «Patient Information → Medical History → Save Patient» in one form. The patient part is exactly the
/// FR-PAT-001 registration (<see cref="RegisterPatientRequest"/>, still without any medical member); the intake is exactly the existing
/// structured Medical History (FR-MED-001), still its own record. Only the save is shared: one transaction, so a refused intake leaves no
/// patient and no orphaned history.
/// </summary>
public sealed record RegisterPatientWithIntakeRequest(RegisterPatientRequest? Patient, MedicalHistoryIntakeRequest? MedicalHistory);

/// <summary>
/// Owner decision 2026-11-29: one patient of the legacy import (the clinic's old daily sheet), Manager only. The same fields as the
/// registration form, but the date of birth / age may both be missing (the old sheet never recorded them; nothing is invented).
/// </summary>
public sealed record LegacyPatientImportRequest(
    string FullName,
    DateOnly? DateOfBirth,
    int? AgeYearsRecorded,
    string? Phone,
    string? Whatsapp,
    string? Email,
    string? Address,
    string? CrmNotes);

internal sealed class LegacyPatientImportRequestValidator : AbstractValidator<LegacyPatientImportRequest>
{
    public LegacyPatientImportRequestValidator()
    {
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.AgeYearsRecorded).InclusiveBetween(PatientIdentityRules.MinAge, PatientIdentityRules.MaxAge)
            .When(x => x.AgeYearsRecorded is not null);
        ContactRules.Apply(this, x => x.Phone, x => x.Whatsapp, x => x.Email, x => x.Address, x => x.CrmNotes);
    }
}

internal sealed class RegisterPatientWithIntakeRequestValidator : AbstractValidator<RegisterPatientWithIntakeRequest>
{
    public RegisterPatientWithIntakeRequestValidator()
    {
        RuleFor(x => x.Patient!).NotNull().WithErrorCode(FieldErrorCodes.Required).SetValidator(new RegisterPatientRequestValidator());
        RuleFor(x => x.MedicalHistory!).NotNull().WithErrorCode(FieldErrorCodes.Required).SetValidator(new MedicalHistoryIntakeRequestValidator());
    }
}

/// <summary>
/// The Sales / Manager registration save. An optional <c>Idempotency-Key</c> (one per form) is stored on the patient: a repeated request —
/// a double click, a retry after a lost response — returns the patient it already registered (200) and registers nobody new.
/// </summary>
internal sealed class PatientRegistrationFlow(DbContext db, PatientRegistration registration, MedicalHistoryService medical, ICurrentActor actor)
{
    public sealed record Outcome(Guid PatientId, bool Replayed);

    public async Task<Outcome> RegisterAsync(RegisterPatientRequest patient, MedicalHistoryIntakeRequest? intake, Guid? responsibleSalesEmployeeId,
        HttpRequest request, CancellationToken ct)
    {
        var key = OptionalKey(request);
        if (key is not null && await ReplayAsync(key.Value, ct) is { } replay)
        {
            return replay;
        }

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var created = await registration.AddFromFormAsync(new PatientIdentityInput(patient.FullName, patient.DateOfBirth, patient.AgeYearsRecorded),
                PatientContactViews.ContactInput(patient), responsibleSalesEmployeeId, key, ct);
            if (intake is not null)
            {
                await medical.AddForNewPatientAsync(created.PatientId, intake.ToAnswers(), ct);
            }

            await transaction.CommitAsync(ct);
            return new Outcome(created.PatientId, false);
        }
        catch (DbUpdateException e) when (key is not null && DbErrors.IsUniqueViolation(e, "ix_patients_registration_key"))
        {
            // The same form's first request won the race: answer with the patient it registered.
            db.ChangeTracker.Clear();
            return await ReplayAsync(key.Value, ct) ?? throw AppException.Coded(409, "patient.registration_key_conflict");
        }
    }

    /// <summary>
    /// Owner decision 2026-11-29: one patient of the Manager's legacy import (old daily sheet). The <c>Idempotency-Key</c> is mandatory —
    /// the importer derives it from the source identity — so running the same import again returns the same patients (200) and registers
    /// nobody new. Walk-In, no Sales employee, no appointment, no charge; the age may be missing (shown as not recorded).
    /// </summary>
    public async Task<Outcome> ImportLegacyAsync(LegacyPatientImportRequest body, HttpRequest request, CancellationToken ct)
    {
        var key = OptionalKey(request) ?? throw AppException.Validation("Idempotency-Key", FieldErrorCodes.Required);
        if (await ReplayAsync(key, ct) is { } replay)
        {
            return replay;
        }

        try
        {
            var created = await registration.AddLegacyImportAsync(new PatientIdentityInput(body.FullName, body.DateOfBirth, body.AgeYearsRecorded),
                new PatientContactInput(body.Phone, body.Whatsapp, body.Email, body.Address, body.CrmNotes), key, ct);
            return new Outcome(created.PatientId, false);
        }
        catch (DbUpdateException e) when (DbErrors.IsUniqueViolation(e, "ix_patients_registration_key"))
        {
            db.ChangeTracker.Clear();
            return await ReplayAsync(key, ct) ?? throw AppException.Coded(409, "patient.registration_key_conflict");
        }
    }

    private async Task<Outcome?> ReplayAsync(Guid key, CancellationToken ct)
    {
        var existing = await db.Set<Patient>().AsNoTracking().Where(p => p.RegistrationKey == key)
            .Select(p => new { p.Id, p.CreatedByUserId }).SingleOrDefaultAsync(ct);
        if (existing is null)
        {
            return null;
        }

        return existing.CreatedByUserId == actor.UserId ? new Outcome(existing.Id, true) : throw AppException.Coded(409, "patient.registration_key_conflict");
    }

    private static Guid? OptionalKey(HttpRequest request)
    {
        var raw = request.Headers["Idempotency-Key"].ToString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return Guid.TryParse(raw, out var key) && key != Guid.Empty ? key : throw AppException.Validation("Idempotency-Key", FieldErrorCodes.Invalid);
    }
}
