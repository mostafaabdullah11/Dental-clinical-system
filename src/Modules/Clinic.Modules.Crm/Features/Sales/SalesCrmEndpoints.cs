using Clinic.Modules.Configuration.Contracts;
using Clinic.Modules.Crm.Contracts;
using Clinic.Modules.Crm.Domain;
using Clinic.Modules.Crm.Features.Moderator;
using Clinic.Modules.Crm.Infrastructure;
using Clinic.Modules.Patients.Contracts;
using Clinic.Modules.Patients.Contracts.Contact;
using Clinic.Modules.Scheduling.Contracts;
using Clinic.Modules.Staff.Contracts;
using Clinic.SharedKernel.Errors;
using Clinic.SharedKernel.Paging;
using Clinic.SharedKernel.Persistence;
using Clinic.SharedKernel.Security;
using Clinic.SharedKernel.Time;
using Clinic.SharedKernel.Validation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Modules.Crm.Features.Sales;

/// <summary>
/// FR-CRM-001, -002, -004, -005, -006, -007, -008 (Sales audience; the Manager holds the same keys). Creating a brand-new Lead needs
/// Crm.Leads.Create — the Manager (Owner decision 2026-11-03) and, since Owner decision 2026-11-27, Sales / Reception for its OWN Leads; new
/// people also keep entering through the Moderator intake. Sales views, updates and converts the Leads it is responsible for. Owner
/// decision 2026-11-13: the Lead workflow — name edit,
/// contact outcomes with their history, and the follow-up date that belongs to the Lead («متابعات اليوم» is a filter of the Lead
/// list, not a separate module).
/// </summary>
internal static class SalesCrmEndpoints
{
    private const int MaxPageSize = 100;

    public static void Map(RouteGroupBuilder sales)
    {
        sales.MapPost("/leads", CreateLeadAsync).RequirePermission(PermissionKeys.CrmLeadsCreate)
            .Produces<LeadDto>(StatusCodes.Status201Created).Validate<CreateLeadRequest>();
        sales.MapPost("/leads/phone-check", PhoneCheckAsync).RequirePermission(PermissionKeys.CrmLeadsCreate)
            .Produces<IntakePhoneCheckDto>().Validate<IntakePhoneCheckRequest>();
        sales.MapGet("/leads/my", MyLeadsAsync).RequirePermission(PermissionKeys.CrmLeadsViewOwn).Produces<PagedResult<LeadDto>>();
        sales.MapGet("/leads/my/summary", MySummaryAsync).RequirePermission(PermissionKeys.CrmLeadsViewOwn).Produces<LeadsSummaryDto>();
        sales.MapGet("/leads/my/calendar", MyCalendarAsync).RequirePermission(PermissionKeys.CrmLeadsViewOwn).Produces<LeadCalendarDto>();
        sales.MapGet("/leads/{id:guid}", GetLeadAsync).RequirePermission(PermissionKeys.CrmLeadsManage).Produces<LeadDto>();
        sales.MapPut("/leads/{id:guid}", UpdateLeadAsync).RequirePermission(PermissionKeys.CrmLeadsManage)
            .Produces<LeadDto>().Validate<UpdateLeadRequest>();
        sales.MapPut("/leads/{id:guid}/name", RenameLeadAsync).RequirePermission(PermissionKeys.CrmLeadsManage)
            .Produces<LeadDto>().Validate<RenameLeadRequest>();
        sales.MapGet("/leads/{id:guid}/contacts", ContactsAsync).RequirePermission(PermissionKeys.CrmLeadsManage).Produces<List<LeadContactDto>>();
        sales.MapPost("/leads/{id:guid}/contacts", RecordContactAsync).RequirePermission(PermissionKeys.CrmLeadsManage)
            .Produces<LeadDto>(StatusCodes.Status201Created).Validate<RecordLeadContactRequest>();
        sales.MapPost("/leads/{id:guid}/convert", ConvertLeadAsync).RequirePermission(PermissionKeys.CrmLeadsManage)
            .Produces<LeadConvertedDto>(StatusCodes.Status201Created).Validate<ConvertLeadRequest>();

        // Owner decision 2026-11-03: manual follow-ups are no longer created and Sales / Reception no longer has them (no list, no
        // create). The Manager keeps reading, updating and assigning the historical ones (Crm.FollowUps.Manage is Manager-only now).
        sales.MapGet("/follow-ups/{id:guid}", GetFollowUpAsync).RequirePermission(PermissionKeys.CrmFollowUpsManage).Produces<FollowUpDto>();
        sales.MapPut("/follow-ups/{id:guid}", UpdateFollowUpAsync).RequirePermission(PermissionKeys.CrmFollowUpsManage)
            .Produces<FollowUpDto>().Validate<UpdateFollowUpRequest>();
        sales.MapPost("/follow-ups/{id:guid}/contact-attempts", AddAttemptAsync).RequirePermission(PermissionKeys.CrmFollowUpsManage)
            .Produces<ContactAttemptDto>(StatusCodes.Status201Created).Validate<AddContactAttemptRequest>();
    }

    /// <summary>
    /// The Manager names the active Sales employee who owns the Lead (Owner decision 2026-10-23); that employee becomes Original (frozen)
    /// and Responsible Sales, and is told about the new Lead in the same transaction. Owner decision 2026-11-27: a Sales / Reception employee
    /// creates a Lead of their OWN — they become Original and Responsible Sales (the same attribution model), the phone is required (the name
    /// stays optional), naming another owner is refused (400) and nobody is notified (the creator already has it). A Lead is only a Lead:
    /// no patient, appointment or commission comes from creating it.
    /// </summary>
    private static async Task<IResult> CreateLeadAsync(CreateLeadRequest body, CrmActor crm, OwnerResolver owners,
        DbContext db, CrmViews views, IClock clock, LeadNotices notices, CancellationToken ct)
    {
        Guid owner;
        if (crm.IsManager)
        {
            owner = await owners.ResolveAsync(body.SalesEmployeeId, ct);
        }
        else
        {
            if (body.SalesEmployeeId is not null)
            {
                throw AppException.Validation("salesEmployeeId", FieldErrorCodes.NotAllowed);
            }

            if (!CrmRules.HasText(body.Phone))
            {
                throw AppException.Validation("phone", FieldErrorCodes.Required);
            }

            owner = await owners.ResolveAsync(await crm.SalesEmployeeIdAsync(ct) ?? throw AppException.NotFound(), ct);
        }

        var lead = new Lead
        {
            Id = Guid.CreateVersion7(),
            Name = Clean(body.Name),
            Phone = Clean(body.Phone),
            Source = Clean(body.Source),
            InterestedService = Clean(body.InterestedService),
            Notes = Clean(body.Notes),
            NextFollowUpDate = body.NextFollowUpDate,
            Status = body.Status ?? LeadStatuses.New,
            OriginalSalesEmployeeId = owner,
            ResponsibleSalesEmployeeId = owner,
            CreatedAt = clock.UtcNow,
            CreatedByUserId = crm.UserId,
        };
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        db.Set<Lead>().Add(lead);
        await db.SaveChangesAsync(ct);
        await notices.AssignedAsync(lead.Id, owner, ct); // never to the actor: a Sales employee is not told about their own Lead
        await transaction.CommitAsync(ct);
        return Results.Created($"/api/sales/leads/{lead.Id}", await views.LeadAsync(lead, ct));
    }

    /// <summary>
    /// Owner decision 2026-11-27: the Lead form's duplicate hint — the same yes / no check as the Moderator intake (never whose record).
    /// Informational only: a Lead is never refused because of it.
    /// </summary>
    private static async Task<IResult> PhoneCheckAsync(IntakePhoneCheckRequest body, IPatientPhoneLookup patients, DbContext db, CancellationToken ct) =>
        Results.Ok(await LeadPhoneCheck.RunAsync(body.Phone, patients, db, ct));

    /// <summary>
    /// My Leads (FR-CRM-002): rows whose responsible employee is the principal. Unassigned rows never appear. Owner decision 2026-11-13:
    /// <c>q</c> searches the name and the phone; <c>followUp</c> = <c>due</c> (today and overdue — «متابعات اليوم»), <c>today</c>,
    /// <c>overdue</c>, <c>upcoming</c> or <c>none</c>; <c>outcome</c> = one of the five contact outcomes, or <c>none</c> for Leads not
    /// contacted yet. A follow-up filter lists the earliest date first.
    /// </summary>
    /// <summary>
    /// The employee's own Leads. Owner decision 2026-11-21: <c>from</c> / <c>to</c> (clinic-local dates, inclusive) keep the Leads REGISTERED
    /// in that range — the month / day the Lead page shows. Follow-up filters ignore them in the interface, so a due or overdue follow-up of
    /// an older Lead never disappears from the work list.
    /// </summary>
    private static async Task<IResult> MyLeadsAsync(int? page, int? pageSize, bool? open, string? q, string? followUp, string? outcome, DateOnly? from,
        DateOnly? to, CrmActor crm, DbContext db, CrmViews views, IClinicSettings settings, IClock clock, CancellationToken ct)
    {
        var own = await crm.SalesEmployeeIdAsync(ct) ?? throw AppException.NotFound();
        var query = db.Set<Lead>().AsNoTracking().Where(l => l.ResponsibleSalesEmployeeId == own);
        if (from is not null || to is not null)
        {
            query = query.RegisteredBetween(from, to, await settings.GetClinicTimeZoneAsync(ct));
        }
        if (open == true)
        {
            query = query.WhereOpen(db);
        }

        // The same filters and order as the Manager's list (LeadListFilters, Owner decision 2026-11-21).
        query = query.Search(q).WithOutcome(outcome).WithFollowUp(followUp, await settings.GetClinicTodayAsync(clock.UtcNow, ct));
        var (p, size) = Paging(page, pageSize);
        var total = await query.CountAsync(ct);
        var rows = await query.InListOrder(followUp).Skip((p - 1) * size).Take(size).ToListAsync(ct);
        return Results.Ok(new PagedResult<LeadDto>(await views.LeadsAsync(rows, ct), p, size, total));
    }

    /// <summary>Owner decision 2026-11-21: how many of the employee's own Leads were registered on each day of <c>month</c> (yyyy-MM, clinic time).</summary>
    private static async Task<IResult> MyCalendarAsync(string? month, CrmActor crm, DbContext db, IClinicSettings settings, CancellationToken ct)
    {
        var own = await crm.SalesEmployeeIdAsync(ct) ?? throw AppException.NotFound();
        var (first, last) = LeadRegistrationDates.Month(month);
        var zone = await settings.GetClinicTimeZoneAsync(ct);
        var registered = await db.Set<Lead>().AsNoTracking().Where(l => l.ResponsibleSalesEmployeeId == own).RegisteredBetween(first, last, zone)
            .Select(l => l.CreatedAt).ToListAsync(ct);
        return Results.Ok(LeadRegistrationDates.Calendar(first, registered, zone));
    }

    /// <summary>The employee's own Leads in figures: all, open, follow-ups due today, overdue follow-ups, open Leads never contacted.</summary>
    private static async Task<IResult> MySummaryAsync(CrmActor crm, DbContext db, IClinicSettings settings, IClock clock, CancellationToken ct)
    {
        var own = await crm.SalesEmployeeIdAsync(ct) ?? throw AppException.NotFound();
        var today = await settings.GetClinicTodayAsync(clock.UtcNow, ct);
        var mine = db.Set<Lead>().AsNoTracking().Where(l => l.ResponsibleSalesEmployeeId == own);
        return Results.Ok(await LeadListFilters.SummaryAsync(mine, db, today, ct));
    }

    private static async Task<IResult> GetLeadAsync(Guid id, CrmActor crm, DbContext db, CrmViews views, CancellationToken ct)
    {
        var lead = await db.Set<Lead>().AsNoTracking().SingleOrDefaultAsync(l => l.Id == id, ct) ?? throw AppException.NotFound();
        await crm.EnsureCanAccessAsync(lead.ResponsibleSalesEmployeeId, ct);
        return Results.Ok(await views.LeadAsync(lead, ct));
    }

    /// <summary>Lead update with If-Match. Original Sales, responsibility and conversion are not updatable here.</summary>
    private static async Task<IResult> UpdateLeadAsync(Guid id, UpdateLeadRequest body, HttpRequest request, CrmActor crm,
        DbContext db, CrmViews views, LeadNotices notices, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var lead = await CrmLocks.LockLeadAsync(db, id, ct) ?? throw AppException.NotFound();
        await crm.EnsureCanAccessAsync(lead.ResponsibleSalesEmployeeId, ct);
        ETags.Require(request, lead.RowVersion);

        lead.Name = Clean(body.Name);
        lead.Phone = Clean(body.Phone);
        lead.Source = Clean(body.Source);
        lead.InterestedService = Clean(body.InterestedService);
        lead.Notes = Clean(body.Notes);
        lead.NextFollowUpDate = body.NextFollowUpDate;
        lead.Status = body.Status;
        await db.SaveChangesAsync(ct);
        await notices.UpdatedByOtherAsync(lead, ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(await views.LeadAsync(lead, ct));
    }

    /// <summary>
    /// Owner decision 2026-11-13: the responsible employee (or the Manager) adds the missing name or corrects it. Only the name
    /// changes — phone, responsibility, Original Sales, status, conversion and follow-up date are not members of the request.
    /// </summary>
    private static async Task<IResult> RenameLeadAsync(Guid id, RenameLeadRequest body, HttpRequest request, CrmActor crm,
        DbContext db, CrmViews views, LeadNotices notices, IAuditWriter audit, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var lead = await CrmLocks.LockLeadAsync(db, id, ct) ?? throw AppException.NotFound();
        await crm.EnsureCanAccessAsync(lead.ResponsibleSalesEmployeeId, ct);
        ETags.Require(request, lead.RowVersion);

        var hadName = lead.Name is not null;
        lead.Name = body.Name.Trim();
        // The entry says that the name was added or corrected, never the name itself (contact data stays out of the audit values).
        audit.Add(new AuditEvent("crm.lead.name_changed", "crm.leads", id.ToString(), NewValue: new { hadName }));
        await db.SaveChangesAsync(ct);
        await notices.UpdatedByOtherAsync(lead, ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(await views.LeadAsync(lead, ct));
    }

    private static async Task<IResult> ContactsAsync(Guid id, CrmActor crm, DbContext db, CrmViews views, CancellationToken ct)
    {
        var lead = await db.Set<Lead>().AsNoTracking().SingleOrDefaultAsync(l => l.Id == id, ct) ?? throw AppException.NotFound();
        await crm.EnsureCanAccessAsync(lead.ResponsibleSalesEmployeeId, ct);
        return Results.Ok(await views.ContactsAsync(id, ct));
    }

    /// <summary>
    /// One contact with the Lead (Owner decision 2026-11-13), appended to its history and never overwritten. The Lead's newest
    /// outcome and its follow-up date follow it; the lifecycle status moves only along the existing eight values. «مهتم وحجز» is
    /// accepted only when the Lead's patient really has an active appointment (422 <c>lead.booking_required</c> otherwise) and records
    /// that appointment. A follow-up date is today or later.
    /// </summary>
    private static async Task<IResult> RecordContactAsync(Guid id, RecordLeadContactRequest body, CrmActor crm, DbContext db, CrmViews views,
        IClock clock, IClinicSettings settings, IPatientBookingReader bookings, LeadNotices notices, IAuditWriter audit, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var lead = await CrmLocks.LockLeadAsync(db, id, ct) ?? throw AppException.NotFound();
        await crm.EnsureCanAccessAsync(lead.ResponsibleSalesEmployeeId, ct);

        var now = clock.UtcNow;
        if (body.NextFollowUpDate is { } next && next < await settings.GetClinicTodayAsync(now, ct))
        {
            throw AppException.Validation("nextFollowUpDate", FieldErrorCodes.OutOfRange);
        }

        Guid? appointmentId = null;
        if (body.Outcome == LeadContactOutcomes.InterestedBooked)
        {
            var booking = lead.ConvertedPatientId is { } patientId ? (await bookings.NextActiveAsync([patientId], ct)).GetValueOrDefault(patientId) : null;
            appointmentId = booking?.AppointmentId ?? throw AppException.Coded(422, CrmErrors.BookingRequired);
        }

        db.Set<LeadContactAttempt>().Add(new LeadContactAttempt
        {
            Id = Guid.CreateVersion7(),
            LeadId = id,
            AttemptedAt = now,
            AttemptedByUserId = crm.UserId!.Value,
            Outcome = body.Outcome,
            Notes = Clean(body.Notes),
            NextFollowUpDate = body.NextFollowUpDate,
            AppointmentId = appointmentId,
        });
        lead.LastContactOutcome = body.Outcome;
        lead.LastContactAt = now;
        lead.NextFollowUpDate = body.NextFollowUpDate;
        lead.Status = LeadContactOutcomes.StatusAfter(body.Outcome, lead.Status);
        // Outcome, follow-up date and the proving appointment only: the note is contact data and stays out of the audit values.
        audit.Add(new AuditEvent("crm.lead.contact_recorded", "crm.leads", id.ToString(),
            NewValue: new { outcome = body.Outcome, nextFollowUpDate = body.NextFollowUpDate, appointmentId }));
        await db.SaveChangesAsync(ct);
        await notices.UpdatedByOtherAsync(lead, ct);
        await transaction.CommitAsync(ct);
        return Results.Created($"/api/sales/leads/{id}/contacts", await views.LeadAsync(lead, ct));
    }

    /// <summary>
    /// FR-CRM-004 / FR-PAT-002, one transaction: lock the Lead, refuse if already converted, create the Lead-sourced
    /// patient through the Patients contract with the Lead's Original Sales Employee copied once, set
    /// converted_patient_id and status Converted (Owner decision 2026-10-23). Creates no commission (commission
    /// follows collected money only, and only once the patient has genuinely come to the clinic).
    /// </summary>
    private static async Task<IResult> ConvertLeadAsync(Guid id, ConvertLeadRequest body, HttpRequest request, CrmActor crm,
        DbContext db, IPatientRegistration registration, IAuditWriter audit, LeadNotices notices, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var lead = await CrmLocks.LockLeadAsync(db, id, ct) ?? throw AppException.NotFound();
        await crm.EnsureCanAccessAsync(lead.ResponsibleSalesEmployeeId, ct);
        if (lead.ConvertedPatientId is not null)
        {
            throw AppException.Conflict("leadId", "already_converted");
        }

        ETags.Require(request, lead.RowVersion);

        var patient = await registration.AddLeadSourcedPatientAsync(
            new PatientIdentityInput(body.FullName, body.DateOfBirth, body.AgeYearsRecorded),
            new PatientContactInput(body.Phone, body.Whatsapp, body.Email, body.Address, body.CrmNotes),
            lead.OriginalSalesEmployeeId, ct);
        lead.ConvertedPatientId = patient.PatientId;
        lead.Status = LeadStatuses.Converted;
        // The Lead takes the name it was converted under when it had none (the patient's name is the person's real name).
        lead.Name ??= body.FullName.Trim();
        audit.Add(new AuditEvent("crm.lead.converted", "crm.leads", id.ToString(),
            NewValue: new { patientId = patient.PatientId, originalSalesEmployeeId = lead.OriginalSalesEmployeeId }));
        await db.SaveChangesAsync(ct);
        await notices.ConvertedByOtherAsync(lead, ct);
        await transaction.CommitAsync(ct);
        return Results.Created($"/api/sales/patients/{patient.PatientId}", new LeadConvertedDto(id, patient.PatientId, patient.PatientCode));
    }

    private static async Task<IResult> GetFollowUpAsync(Guid id, CrmActor crm, DbContext db, CrmViews views, CancellationToken ct)
    {
        var followUp = await db.Set<FollowUp>().AsNoTracking().SingleOrDefaultAsync(f => f.Id == id, ct) ?? throw AppException.NotFound();
        await crm.EnsureCanAccessAsync(followUp.AssignedSalesEmployeeId, ct);
        return Results.Ok((await views.FollowUpsAsync([followUp], true, ct))[0]);
    }

    private static async Task<IResult> UpdateFollowUpAsync(Guid id, UpdateFollowUpRequest body, HttpRequest request, CrmActor crm,
        DbContext db, CrmViews views, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var followUp = await CrmLocks.LockFollowUpAsync(db, id, ct) ?? throw AppException.NotFound();
        await crm.EnsureCanAccessAsync(followUp.AssignedSalesEmployeeId, ct);
        ETags.Require(request, followUp.RowVersion);

        followUp.DueDate = body.DueDate!.Value;
        followUp.Status = body.Status;
        followUp.Notes = Clean(body.Notes);
        followUp.Result = Clean(body.Result);
        followUp.NextFollowUpDate = body.NextFollowUpDate;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Ok((await views.FollowUpsAsync([followUp], true, ct))[0]);
    }

    /// <summary>Contact attempts are appended, never overwritten (FR-CRM-007). No update or delete route exists.</summary>
    private static async Task<IResult> AddAttemptAsync(Guid id, AddContactAttemptRequest body, CrmActor crm, DbContext db,
        IClock clock, CancellationToken ct)
    {
        var followUp = await db.Set<FollowUp>().AsNoTracking().SingleOrDefaultAsync(f => f.Id == id, ct) ?? throw AppException.NotFound();
        await crm.EnsureCanAccessAsync(followUp.AssignedSalesEmployeeId, ct);

        var attempt = new FollowUpContactAttempt
        {
            Id = Guid.CreateVersion7(),
            FollowUpId = id,
            AttemptedAt = clock.UtcNow,
            AttemptedByUserId = crm.UserId!.Value,
            Outcome = body.Outcome.Trim(),
            Notes = Clean(body.Notes),
        };
        db.Set<FollowUpContactAttempt>().Add(attempt);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/sales/follow-ups/{id}",
            new ContactAttemptDto(attempt.Id, attempt.AttemptedAt, attempt.AttemptedByUserId, attempt.Outcome, attempt.Notes));
    }

    private static (int Page, int Size) Paging(int? page, int? pageSize)
    {
        var p = page ?? 1;
        var size = pageSize ?? 25;
        if (p < 1)
        {
            throw AppException.Validation("page", FieldErrorCodes.OutOfRange);
        }

        if (size is < 1 or > MaxPageSize)
        {
            throw AppException.Validation("pageSize", FieldErrorCodes.OutOfRange);
        }

        return (p, size);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

internal static class CrmErrors
{
    /// <summary>«مهتم وحجز» was chosen for a Lead whose patient has no active appointment (or that is not a patient yet).</summary>
    public const string BookingRequired = "lead.booking_required";
}

/// <summary>
/// Resolves the owning Sales employee of a new Lead. Only the Manager and the Moderator create Leads (Owner decision 2026-11-03), and both
/// must name an active Sales employee (Owner decision 2026-10-23); the named employee becomes the Lead's Original and Responsible Sales.
/// </summary>
internal sealed class OwnerResolver(IActiveSalesEmployeeDirectory activeSales)
{
    public async Task<Guid> ResolveAsync(Guid? requested, CancellationToken ct)
    {
        if (requested is not { } chosen)
        {
            throw AppException.Validation("salesEmployeeId", FieldErrorCodes.Required);
        }

        if ((await activeSales.ActiveUserIdsAsync([chosen], ct)).Count == 0)
        {
            throw AppException.Validation("salesEmployeeId", FieldErrorCodes.Invalid);
        }

        return chosen;
    }
}
