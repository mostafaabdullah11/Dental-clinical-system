using Clinic.Modules.Clinical.Contracts;
using Clinic.Modules.Finance.Contracts;
using Clinic.Modules.Finance.Features;
using Clinic.Modules.Finance.Infrastructure;
using Clinic.Modules.Patients.Contracts;
using Clinic.Modules.Staff.Contracts;
using Clinic.SharedKernel.Events;
using Clinic.SharedKernel.Errors;
using Clinic.SharedKernel.Persistence;
using Clinic.SharedKernel.Security;
using Clinic.SharedKernel.Time;
using Clinic.SharedKernel.Validation;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Clinic.Modules.Finance;

// Task 3 built the Doctor's initial Fixed Lab entry and its finalize precondition; Task 4 adds the ledger (Infrastructure/*).

/// <summary>finance.fixed_lab_expenses (H, A+): one obligation per Fixed-model case; holds no amount.</summary>
internal sealed class FixedLabExpense : IAuditable
{
    public Guid Id { get; init; }
    public Guid TreatmentCaseId { get; init; }
    public Guid PatientId { get; init; }
    public Guid EnteredByDoctorId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}

/// <summary>
/// finance.fixed_lab_revisions (H, A+). Revision 1 = the Doctor's explicit initial amount (0 = explicit "no lab cost");
/// later revisions are the Manager's (Task 4). An unknown Fixed Lab is never treated as 0.
/// </summary>
internal sealed class FixedLabRevision : IAuditable
{
    public Guid Id { get; init; }
    public Guid FixedLabExpenseId { get; init; }
    public Guid TreatmentCaseId { get; init; }
    public int RevisionNumber { get; init; }
    public decimal Amount { get; init; }
    public Guid EnteredByUserId { get; init; }
    public required string EnteredByRole { get; init; }
    public DateTimeOffset EnteredAt { get; init; }
    public string? Reason { get; init; }

    // Owner decision 2026-11-27 (Implant only): the three parts of «مصاريف زراعة» — Crown, Abutment, Screw; Amount = their sum (CHECK).
    // All null on Fixed / Removable Prosthetics and on Implant revisions saved before this breakdown — never back-filled.
    public decimal? CrownPartAmount { get; init; }
    public decimal? AbutmentPartAmount { get; init; }
    public decimal? ScrewPartAmount { get; init; }

    // The earlier breakdown (Owner decision 2026-11-21): «سعر الزرعة», «الأكسسوريز», «سعر الطربوش», kept read-only under their own labels.
    // No longer written; never relabelled as Crown / Abutment / Screw (the Owner did not confirm they are the same components).
    public decimal? LegacyImplantFixtureAmount { get; init; }
    public decimal? LegacyAccessoriesAmount { get; init; }
    public decimal? LegacyTarbooshAmount { get; init; }
}

/// <summary>
/// The Doctor's internal cost of a Fixed-Lab case. Owner decision 2026-11-13: it is entered explicitly — a request without it is refused
/// (400), never stored as zero; 0 is accepted only when it is sent. Owner decision 2026-11-21: Fixed / Removable Prosthetics send
/// <c>amount</c> («مصاريف معمل»); Owner decision 2026-11-27: an Implant sends its three parts («Crown», «Abutment», «Screw») and the server
/// stores their sum as the amount (an <c>amount</c> sent with them must equal it).
/// </summary>
public sealed record SetInitialFixedLabRequest(decimal? Amount, decimal? CrownAmount = null, decimal? AbutmentAmount = null, decimal? ScrewAmount = null);

/// <summary>
/// The case's current cost; for an Implant, its Crown / Abutment / Screw parts, or — for a revision saved with the earlier breakdown — those
/// earlier parts under their own labels (both null for a total-only cost).
/// </summary>
public sealed record FixedLabDto(Guid TreatmentCaseId, bool Entered, decimal? CurrentAmount, int? RevisionNumber, DateTimeOffset? EnteredAt,
    ImplantCostParts? ImplantParts = null, LegacyImplantCostParts? LegacyImplantParts = null);

internal sealed class SetInitialFixedLabRequestValidator : AbstractValidator<SetInitialFixedLabRequest>
{
    public SetInitialFixedLabRequestValidator()
    {
        // Which values are required depends on the procedure (FixedLabAmounts.Resolve); here only their form: ≥ 0, two decimals.
        RuleFor(x => x.Amount).GreaterThanOrEqualTo(0).WithErrorCode(FieldErrorCodes.OutOfRange).TwoDecimals();
        RuleFor(x => x.CrownAmount).GreaterThanOrEqualTo(0).WithErrorCode(FieldErrorCodes.OutOfRange).TwoDecimals();
        RuleFor(x => x.AbutmentAmount).GreaterThanOrEqualTo(0).WithErrorCode(FieldErrorCodes.OutOfRange).TwoDecimals();
        RuleFor(x => x.ScrewAmount).GreaterThanOrEqualTo(0).WithErrorCode(FieldErrorCodes.OutOfRange).TwoDecimals();
    }
}

public static class FinanceModule
{
    /// <summary>The read-only ledger (Billed / Collected / Outstanding) the Worker needs for J2 and its J4 re-validation.</summary>
    public static IServiceCollection AddFinanceLedgerForJobs(this IServiceCollection services)
    {
        services.TryAddScoped<FinanceLedger>();
        services.TryAddScoped<IChargeLedger>(sp => sp.GetRequiredService<FinanceLedger>());
        return services;
    }

    public static IServiceCollection AddFinanceModule(this IServiceCollection services)
    {
        services.AddScoped<IVisitFinalizationGuard, FixedLabInitialGuard>();
        services.AddFinanceLedgerForJobs();
        services.Replace(ServiceDescriptor.Scoped<IPatientCreditBalanceReader>(sp => sp.GetRequiredService<FinanceLedger>()));
        services.AddScoped<DistributionEngine>();
        services.AddScoped<PaymentCommands>();
        services.AddScoped<CorrectionCommands>();
        services.AddScoped<FinanceViews>();
        services.AddScoped<LegacyHistoryImport>();
        services.AddScoped<BalanceSettlement>();
        services.AddScoped<InstallmentPlanViews>();
        services.AddScoped<IOrthoChargeAdjustments, OrthoChargeAdjustments>();
        services.TryAddScoped<IOrthoChargeRegistry, NoOrthoCharges>();
        services.AddScoped<IPayrollLedgerSource, PayrollLedgerSource>();
        services.AddScoped<IPatientTimelineSource, FinanceTimelineSource>();
        services.AddScoped<IDomainEventHandler<VisitFinalized>, EstablishChargesOnVisitFinalized>();
        services.AddScoped<IDomainEventHandler<VisitFinalized>, NotifyBalanceOnVisitFinalized>();
        services.AddValidatorsFromAssemblyContaining<SetInitialFixedLabRequestValidator>(includeInternalTypes: true);
        return services;
    }

    public static void MapSalesEndpoints(RouteGroupBuilder sales)
    {
        SalesFinanceEndpoints.Map(sales);
        LegacyHistoryEndpoints.MapSales(sales);
    }

    public static void MapManagerEndpoints(RouteGroupBuilder manager)
    {
        ManagerFinanceEndpoints.Map(manager);
        InstallmentPlanEndpoints.MapManager(manager);
        LegacyHistoryEndpoints.MapManager(manager);
        BalanceSettlementEndpoints.MapManager(manager);
    }

    public static void ConfigureModel(ModelBuilder model, bool task4 = true, bool installmentPlans = true)
    {
        if (task4)
        {
            FinanceLedgerModel.Configure(model);
        }

        if (installmentPlans)
        {
            model.Entity<InstallmentPlanRevision>(e =>
            {
                e.ToTable("installment_plan_revisions", "finance", t =>
                    t.HasCheckConstraint("ck_installment_plan_revisions_months", $"months IS NULL OR months BETWEEN 1 AND {InstallmentPlanRules.MaxMonths}"));
                e.HasKey(x => x.Id);
                e.HasIndex(x => new { x.TreatmentCaseId, x.RevisionNumber }).IsUnique();
                e.HasIndex(x => x.PatientId);
            });
        }

        model.Entity<FixedLabExpense>(e =>
        {
            e.ToTable("fixed_lab_expenses", "finance");
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.Id, x.TreatmentCaseId }).HasName("ak_fixed_lab_expenses_id_case");
            e.HasIndex(x => x.TreatmentCaseId).IsUnique();
        });

        model.Entity<FixedLabRevision>(e =>
        {
            e.ToTable("fixed_lab_revisions", "finance", t =>
            {
                t.HasCheckConstraint("ck_fixed_lab_revisions_amount", "amount >= 0");
                t.HasCheckConstraint("ck_fixed_lab_revisions_role",
                    "(revision_number = 1 AND entered_by_role = 'DOCTOR') OR (revision_number > 1 AND entered_by_role = 'MANAGER')");
                // Owner decision 2026-11-21 (the earlier breakdown, kept): no parts at all, or all three ≥ 0 adding up exactly to the amount.
                t.HasCheckConstraint("ck_fixed_lab_revisions_implant_parts",
                    "(implant_fixture_amount IS NULL AND accessories_amount IS NULL AND abutment_amount IS NULL) OR " +
                    "(implant_fixture_amount IS NOT NULL AND accessories_amount IS NOT NULL AND abutment_amount IS NOT NULL " +
                    "AND implant_fixture_amount >= 0 AND accessories_amount >= 0 AND abutment_amount >= 0 " +
                    "AND amount = implant_fixture_amount + accessories_amount + abutment_amount)");
                // Owner decision 2026-11-27: Crown / Abutment / Screw — none, or all three ≥ 0 adding up exactly to the amount; and a revision
                // carries at most one breakdown (the earlier parts are never mixed with the new ones).
                t.HasCheckConstraint("ck_fixed_lab_revisions_crown_abutment_screw",
                    "(crown_part_amount IS NULL AND abutment_part_amount IS NULL AND screw_part_amount IS NULL) OR " +
                    "(crown_part_amount IS NOT NULL AND abutment_part_amount IS NOT NULL AND screw_part_amount IS NOT NULL " +
                    "AND crown_part_amount >= 0 AND abutment_part_amount >= 0 AND screw_part_amount >= 0 " +
                    "AND amount = crown_part_amount + abutment_part_amount + screw_part_amount)");
                t.HasCheckConstraint("ck_fixed_lab_revisions_single_breakdown", "crown_part_amount IS NULL OR implant_fixture_amount IS NULL");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Amount).HasPrecision(12, 2);
            e.Property(x => x.CrownPartAmount).HasPrecision(12, 2);
            e.Property(x => x.AbutmentPartAmount).HasPrecision(12, 2);
            e.Property(x => x.ScrewPartAmount).HasPrecision(12, 2);
            e.Property(x => x.LegacyImplantFixtureAmount).HasPrecision(12, 2).HasColumnName("implant_fixture_amount");
            e.Property(x => x.LegacyAccessoriesAmount).HasPrecision(12, 2).HasColumnName("accessories_amount");
            e.Property(x => x.LegacyTarbooshAmount).HasPrecision(12, 2).HasColumnName("abutment_amount");
            e.Property(x => x.EnteredByRole).HasMaxLength(20);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.HasOne<FixedLabExpense>().WithMany().HasForeignKey(x => new { x.FixedLabExpenseId, x.TreatmentCaseId })
                .HasPrincipalKey(x => new { x.Id, x.TreatmentCaseId }).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("fk_fixed_lab_revisions_expenses_expense_case");
            e.HasIndex(x => new { x.FixedLabExpenseId, x.RevisionNumber }).IsUnique();
        });
    }

    public static void MapDoctorEndpoints(RouteGroupBuilder doctor)
    {
        doctor.MapPost("/fixed-lab/{caseId:guid}", SetInitialAsync).RequirePermission(PermissionKeys.FinanceFixedLabSetInitial)
            .Produces<FixedLabDto>(StatusCodes.Status201Created).Validate<SetInitialFixedLabRequest>();
        doctor.MapGet("/fixed-lab/{caseId:guid}", GetAsync).RequirePermission(PermissionKeys.FinanceFixedLabSetInitial).Produces<FixedLabDto>();
        // The Doctor's own-work finance routes were removed with the Owner decision of 2026-10-31 (the Manager keeps every finance view).
        InstallmentPlanEndpoints.MapDoctor(doctor);
    }

    /// <summary>
    /// FR-LAB-006: the Doctor performing priced work on a Fixed-model case enters the initial amount once (409 afterwards).
    /// The Manager has no key for this route (403); the revision-1 role CHECK rejects any non-Doctor actor in the database.
    /// </summary>
    private static async Task<IResult> SetInitialAsync(Guid caseId, SetInitialFixedLabRequest body, DbContext db, ICurrentStaff staff,
        IClinicalVisitAccess clinical, IAuditWriter audit, IClock clock, CancellationToken ct)
    {
        var own = await staff.DoctorIdAsync(ct) ?? throw AppException.NotFound();
        var caseAccess = await clinical.FindCaseAsync(caseId, ct);
        if (caseAccess is null || !await clinical.DoctorHasPricedWorkOnCaseAsync(own, caseId, ct))
        {
            throw AppException.NotFound();
        }

        if (caseAccess.LabModel != LabModels.Fixed)
        {
            throw AppException.Coded(422, "fixed_lab.not_fixed_model");
        }

        if (await db.Set<FixedLabExpense>().AnyAsync(f => f.TreatmentCaseId == caseId, ct))
        {
            throw AppException.Coded(409, "fixed_lab.already_exists");
        }

        var (amount, parts) = FixedLabAmounts.Resolve(caseAccess.ProcedureCode, body.Amount, body.CrownAmount, body.AbutmentAmount, body.ScrewAmount);
        var now = clock.UtcNow;
        var expense = new FixedLabExpense { Id = Guid.CreateVersion7(), TreatmentCaseId = caseId, PatientId = caseAccess.PatientId, EnteredByDoctorId = own, CreatedAt = now };
        var revision = new FixedLabRevision
        {
            Id = Guid.CreateVersion7(), FixedLabExpenseId = expense.Id, TreatmentCaseId = caseId, RevisionNumber = 1, Amount = amount,
            EnteredByUserId = staff.UserId!.Value, EnteredByRole = Roles.Doctor, EnteredAt = now,
            CrownPartAmount = parts?.Crown, AbutmentPartAmount = parts?.Abutment, ScrewPartAmount = parts?.Screw,
        };
        db.Set<FixedLabExpense>().Add(expense);
        db.Set<FixedLabRevision>().Add(revision);
        audit.Add(new AuditEvent("finance.fixed_lab.initial_entered", "finance.fixed_lab_revisions", caseId.ToString(), NewValue: parts is null
            ? new { amount }
            : new { amount, crownAmount = parts.Crown, abutmentAmount = parts.Abutment, screwAmount = parts.Screw }));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (DbErrors.IsUniqueViolation(e, "ix_fixed_lab_expenses_treatment_case_id"))
        {
            throw AppException.Coded(409, "fixed_lab.already_exists");
        }

        return Results.Created($"/api/doctor/fixed-lab/{caseId}", new FixedLabDto(caseId, true, amount, 1, now, parts));
    }

    private static async Task<IResult> GetAsync(Guid caseId, DbContext db, ICurrentStaff staff, IClinicalVisitAccess clinical, CancellationToken ct)
    {
        var own = await staff.DoctorIdAsync(ct) ?? throw AppException.NotFound();
        if (!await clinical.DoctorHasPricedWorkOnCaseAsync(own, caseId, ct))
        {
            throw AppException.NotFound();
        }

        var current = await db.Set<FixedLabRevision>().AsNoTracking().Where(r => r.TreatmentCaseId == caseId)
            .OrderByDescending(r => r.RevisionNumber).FirstOrDefaultAsync(ct);
        return Results.Ok(new FixedLabDto(caseId, current is not null, current?.Amount, current?.RevisionNumber, current?.EnteredAt, PartsOf(current),
            LegacyPartsOf(current)));
    }

    internal static ImplantCostParts? PartsOf(FixedLabRevision? r) =>
        r is { CrownPartAmount: { } crown, AbutmentPartAmount: { } abutment, ScrewPartAmount: { } screw }
            ? new ImplantCostParts(crown, abutment, screw)
            : null;

    internal static LegacyImplantCostParts? LegacyPartsOf(FixedLabRevision? r) =>
        r is { LegacyImplantFixtureAmount: { } fixture, LegacyAccessoriesAmount: { } accessories, LegacyTarbooshAmount: { } tarboosh }
            ? new LegacyImplantCostParts(fixture, accessories, tarboosh)
            : null;
}

/// <summary>
/// FR-LAB-007 precondition: a Visit with priced work on a Fixed-model case cannot be finalized until that case has its
/// initial Fixed Lab (revision 1): 422 <c>fixed_lab.initial_required</c>. An unknown Fixed Lab is never treated as 0.
/// </summary>
internal sealed class FixedLabInitialGuard(DbContext db) : IVisitFinalizationGuard
{
    public async Task<string?> ValidateAsync(VisitFinalizationContext context, CancellationToken cancellationToken)
    {
        var fixedCases = context.Lines.Where(l => l.LabModel == LabModels.Fixed && l.TreatmentCaseId is not null)
            .Select(l => l.TreatmentCaseId!.Value).Distinct().ToList();
        foreach (var caseId in fixedCases)
        {
            if (!await db.Set<FixedLabRevision>().AnyAsync(r => r.TreatmentCaseId == caseId && r.RevisionNumber == 1, cancellationToken))
            {
                return "fixed_lab.initial_required";
            }
        }

        return null;
    }
}
