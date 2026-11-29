using Clinic.Modules.Patients.Contracts;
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
