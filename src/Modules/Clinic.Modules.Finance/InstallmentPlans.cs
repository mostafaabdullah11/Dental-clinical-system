using Clinic.Modules.Clinical.Contracts;
using Clinic.Modules.Configuration.Contracts;
using Clinic.Modules.Finance.Domain;
using Clinic.Modules.Finance.Infrastructure;
using Clinic.Modules.Patients.Contracts;
using Clinic.Modules.Staff.Contracts;
using Clinic.SharedKernel.Errors;
using Clinic.SharedKernel.Money;
using Clinic.SharedKernel.Persistence;
using Clinic.SharedKernel.Security;
using Clinic.SharedKernel.Time;
using Clinic.SharedKernel.Validation;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Modules.Finance;

// Owner decision 2026-10-31 (prosthetic installment months). Only the months are stored; the plan itself is derived on read from
// the ledger (the case's billed amount and collected money), so there is no parallel payment system and no stored amount to drift.

/// <summary>
/// finance.installment_plan_revisions (H, A+): the installment months of one Fixed / Removable Prosthetics case, entered by the
/// performing Doctor before the case's first charge. Insert-only; current = latest revision; <c>months</c> NULL = no plan.
/// </summary>
internal sealed class InstallmentPlanRevision : IAuditable
{
    public Guid Id { get; init; }
    public Guid TreatmentCaseId { get; init; }
    public Guid PatientId { get; init; }
    public int RevisionNumber { get; init; }
    public short? Months { get; init; }
    public Guid EnteredByDoctorId { get; init; }
    public Guid EnteredByUserId { get; init; }
    public DateTimeOffset EnteredAt { get; init; }
}

internal static class InstallmentPlanRules
{
    public const int MaxMonths = 120;
    public const string NotEligible = "installment_plan.not_eligible";
    public const string Locked = "installment_plan.locked";

    /// <summary>Owner decision 2026-10-31: Fixed and Removable Prosthetics only (not Implant, not Orthodontics).</summary>
    public static readonly IReadOnlySet<string> EligibleProcedures = new HashSet<string>(StringComparer.Ordinal)
    {
        ProcedureCodes.FixedProsthetics, ProcedureCodes.RemovableProsthetics,
    };
}

public sealed record SetInstallmentPlanRequest(int? Months);

/// <summary>The Doctor's input context: months only (no amounts, no collection, no lab).</summary>
public sealed record DoctorInstallmentPlanDto(Guid TreatmentCaseId, int? Months, bool Locked, DateTimeOffset? EnteredAt);

public sealed record PlanInstallmentDto(int Number, DateOnly DueDate, decimal Amount, decimal Paid, decimal Remaining, string Status);

/// <summary>
/// Patient-facing plan (Sales / Reception and Manager): the case's billed amount split over the months, first due one calendar
/// month after the first charge; paid / remaining per month follow the money collected on the case in due-date order. It has no
/// lab, share, percentage or entitlement member.
/// </summary>
public sealed record InstallmentPlanDto(
    Guid TreatmentCaseId, string ProcedureName, FinanceDoctorRef? TreatingDoctor, int Months, decimal Total, decimal Collected, decimal Outstanding,
    decimal MonthlyAmount, IReadOnlyList<PlanInstallmentDto> Installments);

public sealed record ManagerInstallmentPlanDto(FinancePatientRef Patient, InstallmentPlanDto Plan, int OverdueCount, DateOnly? NextDueDate, decimal? NextDueAmount);

internal sealed class SetInstallmentPlanRequestValidator : AbstractValidator<SetInstallmentPlanRequest>
{
    public SetInstallmentPlanRequestValidator() =>
        RuleFor(x => x.Months).InclusiveBetween(1, InstallmentPlanRules.MaxMonths).When(x => x.Months is not null).WithErrorCode(FieldErrorCodes.OutOfRange);
}

/// <summary>The derived plans (one query path for Sales, Manager and tests).</summary>
internal sealed class InstallmentPlanViews(DbContext db, FinanceLedger ledger, IClinicalVisitAccess clinical, IStaffDirectory staff, IClinicSettings settings, IClock clock)
{
    public async Task<int?> CurrentMonthsAsync(Guid caseId, CancellationToken ct) =>
        await db.Set<InstallmentPlanRevision>().AsNoTracking().Where(r => r.TreatmentCaseId == caseId)
            .OrderByDescending(r => r.RevisionNumber).Select(r => (int?)r.Months).FirstOrDefaultAsync(ct);

    public async Task<List<(Guid PatientId, InstallmentPlanDto Plan)>> PlansAsync(Guid? patientId, CancellationToken ct)
    {
        var revisions = await db.Set<InstallmentPlanRevision>().AsNoTracking()
            .Where(r => patientId == null || r.PatientId == patientId).ToListAsync(ct);
        var current = revisions.GroupBy(r => r.TreatmentCaseId).Select(g => g.MaxBy(r => r.RevisionNumber)!).Where(r => r.Months is not null).ToList();
        var caseIds = current.Select(r => r.TreatmentCaseId).ToList();
        var charges = await db.Set<PatientCharge>().AsNoTracking()
            .Where(c => c.TreatmentCaseId != null && caseIds.Contains(c.TreatmentCaseId.Value) && c.ChargeKind == ChargeKinds.Treatment).ToListAsync(ct);
        if (charges.Count == 0)
        {
            return [];
        }

        var balances = await ledger.BalancesAsync(charges.Select(c => c.Id), ct);
        var names = await clinical.ProcedureNamesAsync(caseIds, ct);
        var doctors = await staff.DoctorNamesAsync(charges.Where(c => c.PerformingDoctorId != null).Select(c => c.PerformingDoctorId!.Value), ct);
        var today = await settings.GetClinicTodayAsync(clock.UtcNow, ct);
        var result = new List<(Guid, InstallmentPlanDto)>();
        foreach (var revision in current)
        {
            var own = charges.Where(c => c.TreatmentCaseId == revision.TreatmentCaseId).OrderBy(c => c.ChargedAt).ToList();
            if (own.Count == 0)
            {
                continue;
            }

            var total = own.Sum(c => balances[c.Id].Billed);
            var collected = own.Sum(c => balances[c.Id].Collected);
            var firstDue = (await settings.GetClinicTodayAsync(own[0].ChargedAt, ct)).AddMonths(1);
            var amounts = EqualInstallments.Split(total, revision.Months!.Value);
            var left = collected;
            var installments = new List<PlanInstallmentDto>();
            for (var n = 0; n < amounts.Count; n++)
            {
                var paid = Math.Clamp(left, 0m, amounts[n]);
                left -= paid;
                var due = firstDue.AddMonths(n);
                installments.Add(new PlanInstallmentDto(n + 1, due, amounts[n], paid, amounts[n] - paid, EqualInstallments.StatusOf(amounts[n] - paid, paid, due, today)));
            }

            var doctorId = own[0].PerformingDoctorId;
            result.Add((revision.PatientId, new InstallmentPlanDto(revision.TreatmentCaseId, names.GetValueOrDefault(revision.TreatmentCaseId) ?? string.Empty,
                doctorId is { } d ? new FinanceDoctorRef(d, doctors.GetValueOrDefault(d) ?? string.Empty) : null, revision.Months.Value, total, collected,
                total - collected, amounts[0], installments)));
        }

        return result;
    }
}

internal static class InstallmentPlanEndpoints
{
    public static void MapDoctor(RouteGroupBuilder doctor)
    {
        doctor.MapGet("/installment-plans/{caseId:guid}", GetAsync).RequirePermission(PermissionKeys.FinanceInstallmentPlanSet).Produces<DoctorInstallmentPlanDto>();
        doctor.MapPut("/installment-plans/{caseId:guid}", SetAsync).RequirePermission(PermissionKeys.FinanceInstallmentPlanSet)
            .Produces<DoctorInstallmentPlanDto>().Validate<SetInstallmentPlanRequest>();
    }

    public static void MapManager(RouteGroupBuilder manager) =>
        manager.MapGet("/installment-plans", ListAsync).RequirePermission(PermissionKeys.FinanceManagementRead).Produces<List<ManagerInstallmentPlanDto>>();

    private static async Task<IResult> GetAsync(Guid caseId, DbContext db, ICurrentStaff staff, IClinicalVisitAccess clinical, CancellationToken ct)
    {
        await RequireEligibleOwnCaseAsync(caseId, staff, clinical, ct);
        return Results.Ok(await DtoAsync(db, caseId, ct));
    }

    /// <summary>
    /// The performing Doctor (own priced work on the case) sets, changes or clears (null) the months until the case's first charge
    /// exists; afterwards 409 <c>installment_plan.locked</c>. The Manager has no key for this route.
    /// </summary>
    private static async Task<IResult> SetAsync(Guid caseId, SetInstallmentPlanRequest body, DbContext db, ICurrentStaff staff, IClinicalVisitAccess clinical,
        IAuditWriter audit, IClock clock, CancellationToken ct)
    {
        var (own, caseAccess) = await RequireEligibleOwnCaseAsync(caseId, staff, clinical, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({caseId.ToString()}, 11))", ct);
        if (await db.Set<PatientCharge>().AnyAsync(c => c.TreatmentCaseId == caseId, ct))
        {
            throw AppException.Coded(409, InstallmentPlanRules.Locked);
        }

        var latest = await db.Set<InstallmentPlanRevision>().AsNoTracking().Where(r => r.TreatmentCaseId == caseId)
            .OrderByDescending(r => r.RevisionNumber).FirstOrDefaultAsync(ct);
        var months = (short?)body.Months;
        if (latest?.Months != months)
        {
            db.Set<InstallmentPlanRevision>().Add(new InstallmentPlanRevision
            {
                Id = Guid.CreateVersion7(), TreatmentCaseId = caseId, PatientId = caseAccess.PatientId, RevisionNumber = (latest?.RevisionNumber ?? 0) + 1,
                Months = months, EnteredByDoctorId = own, EnteredByUserId = staff.UserId!.Value, EnteredAt = clock.UtcNow,
            });
            audit.Add(new AuditEvent("finance.installment_plan.set", "finance.installment_plan_revisions", caseId.ToString(),
                PreviousValue: latest is null ? null : new { months = latest.Months }, NewValue: new { months }));
            await db.SaveChangesAsync(ct);
        }

        await transaction.CommitAsync(ct);
        return Results.Ok(await DtoAsync(db, caseId, ct));
    }

    /// <summary>Every prosthetic plan; Owner decision 2026-11-21: <c>doctorId</c> = the treating Doctor, <c>salesEmployeeId</c> = that employee's Lead patients.</summary>
    private static async Task<IResult> ListAsync(Guid? doctorId, Guid? salesEmployeeId, InstallmentPlanViews views, IPatientDirectory patients,
        Clinic.Modules.Patients.Contracts.Contact.IPatientAttributionSource attribution, IClinicSettings settings, IClock clock, CancellationToken ct)
    {
        var plans = await views.PlansAsync(null, ct);
        if (doctorId is { } doctor)
        {
            plans = plans.Where(p => p.Plan.TreatingDoctor?.Id == doctor).ToList();
        }

        if (salesEmployeeId is { } sales)
        {
            var attributed = (await attribution.LeadPatientsOfAsync(sales, ct)).ToHashSet();
            plans = plans.Where(p => attributed.Contains(p.PatientId)).ToList();
        }

        var refs = await patients.FindManyAsync(plans.Select(p => p.PatientId), ct);
        return Results.Ok(plans.Select(p =>
        {
            var r = refs.GetValueOrDefault(p.PatientId);
            var next = p.Plan.Installments.FirstOrDefault(i => i.Remaining > 0);
            return new ManagerInstallmentPlanDto(new FinancePatientRef(p.PatientId, r?.PatientCode ?? string.Empty, r?.FullName ?? string.Empty), p.Plan,
                p.Plan.Installments.Count(i => i.Status == EqualInstallments.Overdue), next?.DueDate, next?.Remaining);
        }).OrderByDescending(p => p.OverdueCount).ThenBy(p => p.NextDueDate ?? DateOnly.MaxValue).ToList());
    }

    private static async Task<(Guid Doctor, CaseAccess Case)> RequireEligibleOwnCaseAsync(Guid caseId, ICurrentStaff staff, IClinicalVisitAccess clinical,
        CancellationToken ct)
    {
        var own = await staff.DoctorIdAsync(ct) ?? throw AppException.NotFound();
        var caseAccess = await clinical.FindCaseAsync(caseId, ct);
        if (caseAccess is null || !await clinical.DoctorHasPricedWorkOnCaseAsync(own, caseId, ct))
        {
            throw AppException.NotFound();
        }

        if (!InstallmentPlanRules.EligibleProcedures.Contains(caseAccess.ProcedureCode))
        {
            throw AppException.Coded(422, InstallmentPlanRules.NotEligible);
        }

        return (own, caseAccess);
    }

    private static async Task<DoctorInstallmentPlanDto> DtoAsync(DbContext db, Guid caseId, CancellationToken ct)
    {
        var latest = await db.Set<InstallmentPlanRevision>().AsNoTracking().Where(r => r.TreatmentCaseId == caseId)
            .OrderByDescending(r => r.RevisionNumber).FirstOrDefaultAsync(ct);
        var locked = await db.Set<PatientCharge>().AsNoTracking().AnyAsync(c => c.TreatmentCaseId == caseId, ct);
        return new DoctorInstallmentPlanDto(caseId, latest?.Months, locked, latest?.EnteredAt);
    }
}
