using Clinic.Modules.Crm.Contracts;
using Clinic.Modules.Crm.Domain;
using Clinic.Modules.Crm.Features.Sales;
using Clinic.Modules.Crm.Infrastructure;
using Clinic.Modules.Patients.Contracts.Contact;
using Clinic.Modules.Staff.Contracts;
using Clinic.SharedKernel.Paging;
using Clinic.SharedKernel.Persistence;
using Clinic.SharedKernel.Security;
using Clinic.SharedKernel.Time;
using Clinic.SharedKernel.Validation;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Modules.Crm.Features.Moderator;

/// <summary>
/// Moderator Lead intake (Owner decisions 2026-11-03 and 2026-11-13): the phone (required), the name when it is known (optional — an
/// advertising or WhatsApp Lead is often a number only) and the Sales / Reception employee who will work the Lead (required).
/// There is no status, source, note, follow-up date or Original Sales member: unknown members are rejected (400).
/// </summary>
[ContactData]
public sealed record IntakeLeadRequest(string? Name, string Phone, Guid? SalesEmployeeId);

/// <summary>The Moderator's confirmation: the new Lead and the employee it was assigned to. No other Lead data.</summary>
public sealed record IntakeLeadCreatedDto(Guid Id, SalesEmployeeRef AssignedTo);

[ContactData]
public sealed record IntakePhoneCheckRequest(string Phone);

/// <summary>Whether the phone already belongs to a registered patient or to a Lead not yet converted. Yes / no only, never whose.</summary>
public sealed record IntakePhoneCheckDto(bool PatientExists, bool LeadExists);

internal sealed class IntakeLeadRequestValidator : AbstractValidator<IntakeLeadRequest>
{
    public IntakeLeadRequestValidator()
    {
        RuleFor(x => x.Name).MaximumLength(200);
        RuleFor(x => x.Phone).NotEmpty().MaximumLength(32);
        RuleFor(x => x.SalesEmployeeId).NotNull();
    }
}

internal sealed class IntakePhoneCheckRequestValidator : AbstractValidator<IntakePhoneCheckRequest>
{
    public IntakePhoneCheckRequestValidator() => RuleFor(x => x.Phone).NotEmpty().MaximumLength(32);
}

internal static class ModeratorIntakeEndpoints
{
    public static void Map(RouteGroupBuilder moderator)
    {
        moderator.MapPost("/leads", CreateLeadAsync).RequirePermission(PermissionKeys.IntakeLeadsCreate)
            .Produces<IntakeLeadCreatedDto>(StatusCodes.Status201Created).Validate<IntakeLeadRequest>();
        moderator.MapPost("/phone-check", PhoneCheckAsync).RequirePermission(PermissionKeys.IntakeDuplicateCheck)
            .Produces<IntakePhoneCheckDto>().Validate<IntakePhoneCheckRequest>();
    }

    /// <summary>
    /// The existing Lead ownership rule (Owner decision 2026-10-23), as when the Manager creates a Lead: the named active Sales employee
    /// becomes the Lead's Responsible and Original Sales, so it appears at once in that employee's «عملائي المحتملون», and conversion
    /// later follows the unchanged rules. The Lead starts New; the Moderator cannot open, change or convert it afterwards. A Lead
    /// without a name is stored without one — never under a made-up name — and the assigned employee is told in the same transaction
    /// (no approval step; a failed save notifies nobody).
    /// </summary>
    private static async Task<IResult> CreateLeadAsync(IntakeLeadRequest body, OwnerResolver owners, DbContext db, IClock clock,
        ICurrentActor actor, IStaffDirectory staff, IAuditWriter audit, LeadNotices notices, CancellationToken ct)
    {
        var owner = await owners.ResolveAsync(body.SalesEmployeeId, ct);
        var lead = new Lead
        {
            Id = Guid.CreateVersion7(),
            Name = string.IsNullOrWhiteSpace(body.Name) ? null : body.Name.Trim(),
            Phone = body.Phone.Trim(),
            Status = LeadStatuses.New,
            OriginalSalesEmployeeId = owner,
            ResponsibleSalesEmployeeId = owner,
            CreatedAt = clock.UtcNow,
            CreatedByUserId = actor.UserId,
        };
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        db.Set<Lead>().Add(lead);

        // Who registered it is the entry's actor; the entry holds the assignment only (no name or phone).
        audit.Add(new AuditEvent("crm.lead.registered_by_intake", "crm.leads", lead.Id.ToString(),
            NewValue: new { responsibleSalesEmployeeId = owner }));
        await db.SaveChangesAsync(ct);
        await notices.AssignedAsync(lead.Id, owner, ct);
        await transaction.CommitAsync(ct);

        var names = await staff.SalesEmployeeNamesAsync([owner], ct);
        return Results.Created((string?)null, new IntakeLeadCreatedDto(lead.Id, new SalesEmployeeRef(owner, names.GetValueOrDefault(owner) ?? string.Empty)));
    }

    private static async Task<IResult> PhoneCheckAsync(IntakePhoneCheckRequest body, IPatientPhoneLookup patients, DbContext db,
        CancellationToken ct) =>
        Results.Ok(await LeadPhoneCheck.RunAsync(body.Phone, patients, db, ct));
}

/// <summary>
/// The duplicate check the Sales registration form used (the phone-prefix search, then the same digits), over patients and over Leads
/// not yet converted — shared by the Moderator intake and (Owner decision 2026-11-27) the Sales / Manager Lead form. Informational only:
/// registration is never blocked by it (the server has no duplicate rule), and it answers yes / no, never whose record.
/// </summary>
internal static class LeadPhoneCheck
{
    public static async Task<IntakePhoneCheckDto> RunAsync(string phone, IPatientPhoneLookup patients, DbContext db, CancellationToken ct)
    {
        var wanted = PhoneDigits.Of(phone);
        if (wanted.Length < PhoneDigits.MinimumForMatch)
        {
            return new IntakePhoneCheckDto(false, false);
        }

        var prefix = LikePattern.Escape(phone.Trim()) + "%";
        var leadPhones = await db.Set<Lead>().AsNoTracking()
            .Where(l => l.ConvertedPatientId == null && l.Phone != null && EF.Functions.Like(l.Phone, prefix, @"\"))
            .Select(l => l.Phone!).ToListAsync(ct);
        return new IntakePhoneCheckDto(await patients.AnyWithPhoneAsync(phone, ct), leadPhones.Any(p => PhoneDigits.Of(p) == wanted));
    }
}
