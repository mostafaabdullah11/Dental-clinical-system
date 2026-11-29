using Clinic.Modules.Notifications.Contracts;
using Clinic.Modules.Patients.Contracts;
using Clinic.Modules.Patients.Contracts.Contact;
using Clinic.Modules.Patients.Features.Shared;
using Clinic.Modules.Patients.Infrastructure;
using Clinic.Modules.Patients.Infrastructure.Contact;
using Clinic.Modules.Staff.Contracts;
using Clinic.SharedKernel.Errors;
using Clinic.SharedKernel.Security;
using Clinic.SharedKernel.Validation;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Modules.Patients.Features.Moderator;

/// <summary>
/// Moderator registration of a direct (Walk-In) patient (Owner decision 2026-11-03): what the registration model requires (name, date of
/// birth or recorded age), the phone, and the active Sales / Reception employee responsible for the patient. There is no other contact,
/// clinical, medical, finance or Original Sales member: unknown members are rejected (400).
/// </summary>
[ContactData]
public sealed record IntakePatientRequest(string FullName, DateOnly? DateOfBirth, int? AgeYearsRecorded, string Phone, Guid? SalesEmployeeId);

/// <summary>The Moderator's confirmation: the new patient's code and the employee it was assigned to. No other patient data.</summary>
public sealed record IntakePatientCreatedDto(Guid Id, string PatientCode, SalesEmployeeRefDto AssignedTo);

internal sealed class IntakePatientRequestValidator : AbstractValidator<IntakePatientRequest>
{
    public IntakePatientRequestValidator()
    {
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.AgeYearsRecorded).InclusiveBetween(PatientIdentityRules.MinAge, PatientIdentityRules.MaxAge)
            .When(x => x.AgeYearsRecorded is not null);
        RuleFor(x => x.DateOfBirth).NotNull().When(x => x.AgeYearsRecorded is null);
        RuleFor(x => x.Phone).NotEmpty().MaximumLength(32);
        RuleFor(x => x.SalesEmployeeId).NotNull();
    }
}

internal static class ModeratorPatientEndpoints
{
    public static void Map(RouteGroupBuilder moderator) =>
        moderator.MapPost("/patients", RegisterAsync).Produces<IntakePatientCreatedDto>(StatusCodes.Status201Created)
            .RequirePermission(PermissionKeys.IntakePatientsCreate)
            .Validate<IntakePatientRequest>();

    /// <summary>
    /// Registration only: no appointment, arrival, visit, charge or Lead is created, and the patient's source stays Walk-In (no Original
    /// Sales, so no commission). The patient is then available to Sales / Reception like any registered patient, and the assigned
    /// employee is told at once (Owner decision 2026-11-13) — in the same transaction, so a failed registration notifies nobody.
    /// </summary>
    private static async Task<IResult> RegisterAsync(IntakePatientRequest body, PatientRegistration registration,
        IActiveSalesEmployeeDirectory activeSales, IStaffDirectory staff, INotificationPublisher notifications, DbContext db, CancellationToken ct)
    {
        var salesEmployeeId = body.SalesEmployeeId!.Value;
        if (!(await activeSales.ActiveUserIdsAsync([salesEmployeeId], ct)).TryGetValue(salesEmployeeId, out var salesUserId))
        {
            throw AppException.Validation("salesEmployeeId", FieldErrorCodes.Invalid);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var created = await registration.AddDirectPatientAsync(
            new PatientIdentityInput(body.FullName, body.DateOfBirth, body.AgeYearsRecorded),
            new PatientContactInput(body.Phone, null, null, null, null), salesEmployeeId, ct);
        await notifications.PublishAsync(
            new OperationalEvent(NotificationTypes.PatientAssigned, created.PatientId, NotificationEntityTypes.Patient, created.PatientId, "assigned"),
            [salesUserId], ct);
        await transaction.CommitAsync(ct);
        var names = await staff.SalesEmployeeNamesAsync([salesEmployeeId], ct);
        return Results.Created((string?)null, new IntakePatientCreatedDto(created.PatientId, created.PatientCode,
            new SalesEmployeeRefDto(salesEmployeeId, names.GetValueOrDefault(salesEmployeeId) ?? string.Empty)));
    }
}
