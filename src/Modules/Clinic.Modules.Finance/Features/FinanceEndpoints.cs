using Clinic.Modules.Clinical.Contracts;
using Clinic.Modules.Configuration.Contracts;
using Clinic.Modules.Finance.Contracts;
using Clinic.Modules.Finance.Domain;
using Clinic.Modules.Finance.Infrastructure;
using Clinic.Modules.Patients.Contracts;
using Clinic.Modules.Patients.Contracts.Contact;
using Clinic.Modules.Staff.Contracts;
using Clinic.SharedKernel.Errors;
using Clinic.SharedKernel.Security;
using Clinic.SharedKernel.Validation;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Modules.Finance.Features;

// ---------- Requests ----------

public sealed record RecordPaymentRequest(Guid? PatientId, decimal Amount, string Method, IReadOnlyList<AllocationInput>? Allocations);

public sealed record ApplyCreditRequest(Guid? ChargeId, decimal Amount);

public sealed record CorrectionReasonRequest(string Reason);

public sealed record RefundRequest(IReadOnlyList<RefundLine>? Allocations, decimal CreditAmount, string Reason);

public sealed record ReallocateRequest(Guid? FromAllocationId, Guid? ToChargeId, decimal Amount, string Reason);

public sealed record ReplacePaymentRequest(decimal Amount, string Method, IReadOnlyList<AllocationInput>? Allocations, string Reason);

public sealed record AdjustChargeRequest(string Kind, decimal AmountDelta, string Reason);

public sealed record LabPercentageRequest(decimal Percentage, string? Reason);

/// <summary>The revised amount is always sent explicitly (Owner decision 2026-11-13): a request without it is refused, never read as zero.</summary>
/// <summary>
/// A Manager revision (FR-LAB-007). An Implant case is revised with its three parts — Owner decision 2026-11-27: Crown, Abutment, Screw (the
/// amount is their sum, so a total and its breakdown can never disagree); Fixed / Removable Prosthetics with the single amount as before.
/// </summary>
public sealed record ReviseFixedLabRequest(decimal? Amount, string Reason, decimal? CrownAmount = null, decimal? AbutmentAmount = null,
    decimal? ScrewAmount = null);

internal sealed class RecordPaymentRequestValidator : AbstractValidator<RecordPaymentRequest>
{
    public RecordPaymentRequestValidator()
    {
        RuleFor(x => x.PatientId).NotNull();
        RuleFor(x => x.Amount).GreaterThan(0).WithErrorCode(FieldErrorCodes.OutOfRange).TwoDecimals();
        RuleFor(x => x.Method).Must(PaymentMethodCodes.All.Contains).WithErrorCode(FieldErrorCodes.Invalid);
        RuleForEach(x => x.Allocations).ChildRules(a =>
        {
            a.RuleFor(x => x.Amount).GreaterThan(0).WithErrorCode(FieldErrorCodes.OutOfRange).TwoDecimals();
        });
    }
}

internal sealed class ApplyCreditRequestValidator : AbstractValidator<ApplyCreditRequest>
{
    public ApplyCreditRequestValidator()
    {
        RuleFor(x => x.ChargeId).NotNull();
        RuleFor(x => x.Amount).GreaterThan(0).WithErrorCode(FieldErrorCodes.OutOfRange).TwoDecimals();
    }
}

internal sealed class CorrectionReasonRequestValidator : AbstractValidator<CorrectionReasonRequest>
{
    public CorrectionReasonRequestValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
}

internal sealed class RefundRequestValidator : AbstractValidator<RefundRequest>
{
    public RefundRequestValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
        RuleFor(x => x.CreditAmount).GreaterThanOrEqualTo(0).TwoDecimals();
    }
}

internal sealed class ReallocateRequestValidator : AbstractValidator<ReallocateRequest>
{
    public ReallocateRequestValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
        RuleFor(x => x.Amount).GreaterThan(0).TwoDecimals();
    }
}

internal sealed class ReplacePaymentRequestValidator : AbstractValidator<ReplacePaymentRequest>
{
    public ReplacePaymentRequestValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
        RuleFor(x => x.Amount).GreaterThan(0).TwoDecimals();
        RuleFor(x => x.Method).Must(PaymentMethodCodes.All.Contains).WithErrorCode(FieldErrorCodes.Invalid);
    }
}

internal sealed class AdjustChargeRequestValidator : AbstractValidator<AdjustChargeRequest>
{
    public AdjustChargeRequestValidator()
    {
        // OrthoTermsChange can never be sent by a client (FR-FIN-017); percentage values do not exist.
        RuleFor(x => x.Kind).Must(k => k is AdjustmentKinds.PriceCorrection or AdjustmentKinds.DiscountCorrection).WithErrorCode(FieldErrorCodes.Invalid);
        RuleFor(x => x.AmountDelta).NotEqual(0).TwoDecimals();
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
    }
}

internal sealed class LabPercentageRequestValidator : AbstractValidator<LabPercentageRequest>
{
    public LabPercentageRequestValidator()
    {
        RuleFor(x => x.Percentage).InclusiveBetween(0, 100).WithErrorCode(FieldErrorCodes.OutOfRange).TwoDecimals();
        RuleFor(x => x.Reason).MaximumLength(500);
    }
}

internal sealed class ReviseFixedLabRequestValidator : AbstractValidator<ReviseFixedLabRequest>
{
    public ReviseFixedLabRequestValidator()
    {
        RuleFor(x => x.Amount).GreaterThanOrEqualTo(0).WithErrorCode(FieldErrorCodes.OutOfRange).TwoDecimals();
        RuleFor(x => x.CrownAmount).GreaterThanOrEqualTo(0).WithErrorCode(FieldErrorCodes.OutOfRange).TwoDecimals();
        RuleFor(x => x.AbutmentAmount).GreaterThanOrEqualTo(0).WithErrorCode(FieldErrorCodes.OutOfRange).TwoDecimals();
        RuleFor(x => x.ScrewAmount).GreaterThanOrEqualTo(0).WithErrorCode(FieldErrorCodes.OutOfRange).TwoDecimals();
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
    }
}

// ---------- Sales / Reception DTOs (operational amounts only: no percentage, share, lab or entitlement member exists) ----------

[ContactData]
public sealed record FinancePatientContactRef(Guid Id, string PatientCode, string FullName, string? Phone);

public sealed record SalesChargeDto(
    Guid Id, string Kind, string ProcedureName, FinanceDoctorRef? TreatingDoctor, Guid? VisitId, DateTimeOffset ChargedAt, decimal OriginalPrice, decimal Discount,
    decimal Adjustments, decimal Billed, decimal Collected, decimal Outstanding, bool IsOrtho, Guid? TreatmentCaseId);

public sealed record CreditEntryDto(Guid Id, string Kind, decimal Amount, DateTimeOffset CreatedAt);

/// <summary>Patient-facing balance; <c>InstallmentPlans</c> = prosthetic installment plans to collect (never the internal Lab Cost).</summary>
[ContactData]
public sealed record PatientBalanceDto(
    FinancePatientContactRef Patient, decimal Billed, decimal Collected, decimal Outstanding, decimal CreditBalance, IReadOnlyList<SalesChargeDto> Charges,
    IReadOnlyList<CreditEntryDto> CreditEntries, IReadOnlyList<InstallmentPlanDto> InstallmentPlans);

public sealed record PaymentAllocationLineDto(Guid AllocationId, Guid ChargeId, string ProcedureName, decimal Amount, string Source, Guid? ReversesAllocationId);

public sealed record PaymentHistoryItemDto(
    Guid Id, string Kind, decimal Amount, string Method, DateTimeOffset PaidAt, IReadOnlyList<PaymentAllocationLineDto> Allocations, decimal CreditAmount,
    Guid? ReversesPaymentId, Guid? CorrectionId);

[ContactData]
public sealed record OutstandingBalanceItemDto(FinancePatientContactRef Patient, decimal Outstanding, int OpenCharges, DateTimeOffset OldestChargeAt);

/// <summary>One section of the remaining balances: per patient, only that section's open charges (amount, count and oldest).</summary>
[ContactData]
public sealed record OutstandingSectionDto(IReadOnlyList<OutstandingBalanceItemDto> Patients, int PatientCount, decimal Total);

/// <summary>
/// Owner decision 2026-11-03: the remaining balances in two sections — the Orthodontic case charges, and every other charge. Each open
/// charge belongs to exactly one section, so a patient with both kinds appears in both with each section's own amount (never twice).
/// </summary>
[ContactData]
public sealed record OutstandingBalancesDto(OutstandingSectionDto Orthodontics, OutstandingSectionDto OtherTreatments);

// ---------- Manager DTOs ----------

public sealed record ManagerChargeDto(
    Guid Id, string Kind, FinancePatientRef Patient, string ProcedureName, FinanceDoctorRef? PerformingDoctor, decimal? DoctorPercentageSnapshot, string? LabModel,
    Guid? VisitId, Guid? TreatmentCaseId, DateTimeOffset ChargedAt, decimal OriginalPrice, decimal Discount, string? DiscountSetByRole, decimal Adjustments,
    decimal Billed, decimal Collected, decimal Outstanding, bool IsOrtho, decimal DoctorEntitled, decimal DoctorRecognized, decimal PendingEntitlement,
    decimal Lab, decimal ClinicShare);

/// <summary>
/// A payment in the Manager's list. <c>DoctorAllocated</c> (Owner decision 2026-11-21, the list filtered by one Doctor): the part of the payment
/// allocated to that Doctor's charges (signed); null when the list is not filtered by a Doctor.
/// </summary>
public sealed record ManagerPaymentDto(
    Guid Id, FinancePatientRef Patient, string Kind, decimal Amount, string Method, DateTimeOffset PaidAt, Guid ReceivedByUserId, Guid? ReversesPaymentId,
    Guid? CorrectionId, IReadOnlyList<PaymentAllocationLineDto> Allocations, decimal CreditAmount, decimal? DoctorAllocated = null);

public sealed record PatientCreditBalanceDto(FinancePatientRef Patient, decimal CreditBalance);

public sealed record PendingEntitlementDto(FinanceDoctorRef Doctor, Guid ChargeId, Guid TreatmentCaseId, FinancePatientRef Patient, string ProcedureName,
    decimal Entitled, decimal Recognized, decimal Pending);

public sealed record LabPercentageDto(decimal? Current, IReadOnlyList<LabPercentageRevisionInfo> History);

/// <summary>One revision; an Implant's Crown / Abutment / Screw, or the earlier breakdown under its own labels (never both).</summary>
public sealed record FixedLabRevisionDto(int RevisionNumber, decimal Amount, string EnteredByRole, DateTimeOffset EnteredAt, string? Reason,
    ImplantCostParts? ImplantParts = null, LegacyImplantCostParts? LegacyImplantParts = null);

/// <summary>The Manager's Fixed Lab view; <c>IsImplant</c> tells the revision form to ask for Crown / Abutment / Screw («مصاريف زراعة»).</summary>
public sealed record ManagerFixedLabDto(Guid TreatmentCaseId, FinancePatientRef Patient, string ProcedureName, decimal? CurrentAmount, decimal LabCoveredSoFar,
    IReadOnlyList<FixedLabRevisionDto> Revisions, bool IsImplant = false);

internal static class IdempotencyKeys
{
    /// <summary>API A7: <c>Idempotency-Key</c> header (GUID) is required on payment, credit and correction writes.</summary>
    public static Guid Require(HttpRequest request) =>
        Guid.TryParse(request.Headers["Idempotency-Key"].ToString(), out var key) && key != Guid.Empty
            ? key
            : throw AppException.Validation("Idempotency-Key", FieldErrorCodes.Required);
}

/// <summary>FR-FIN-004..010 (Sales / Reception; the Manager uses the same routes through the same keys). Doctors: 403.</summary>
internal static class SalesFinanceEndpoints
{
    public static void Map(RouteGroupBuilder sales)
    {
        sales.MapPost("/payments", RecordAsync).RequirePermission(PermissionKeys.FinancePaymentsRecord)
            .Produces<PaymentConfirmationDto>(StatusCodes.Status201Created).Validate<RecordPaymentRequest>();
        sales.MapPost("/patients/{id:guid}/credit/apply", ApplyCreditAsync).RequirePermission(PermissionKeys.FinancePatientCreditApply)
            .Produces<CreditApplicationDto>().Validate<ApplyCreditRequest>();
        sales.MapGet("/patients/{id:guid}/balance", BalanceAsync).RequirePermission(PermissionKeys.FinancePatientBalanceRead).Produces<PatientBalanceDto>();
        sales.MapGet("/patients/{id:guid}/payments", PaymentsAsync).RequirePermission(PermissionKeys.FinancePatientBalanceRead)
            .Produces<List<PaymentHistoryItemDto>>();
        sales.MapGet("/outstanding-balances", OutstandingAsync).RequirePermission(PermissionKeys.FinancePatientBalanceRead)
            .Produces<OutstandingBalancesDto>();
    }

    private static async Task<IResult> RecordAsync(RecordPaymentRequest body, HttpRequest request, PaymentCommands commands, CancellationToken ct)
    {
        var key = IdempotencyKeys.Require(request);
        var result = await commands.RecordAsync(body.PatientId!.Value, body.Amount, body.Method, body.Allocations ?? [], key, ct);
        return Results.Created($"/api/sales/patients/{body.PatientId}/payments", result);
    }

    private static async Task<IResult> ApplyCreditAsync(Guid id, ApplyCreditRequest body, HttpRequest request, PaymentCommands commands, CancellationToken ct) =>
        Results.Ok(await commands.ApplyCreditAsync(id, body.ChargeId!.Value, body.Amount, IdempotencyKeys.Require(request), ct));

    private static async Task<IResult> BalanceAsync(Guid id, DbContext db, FinanceViews views, FinanceLedger ledger, IPatientDirectory patients,
        IPatientContactDirectory contacts, InstallmentPlanViews plans, CancellationToken ct)
    {
        var patient = (await patients.FindManyAsync([id], ct)).GetValueOrDefault(id) ?? throw AppException.NotFound();
        var phone = (await contacts.FindManyAsync([id], ct)).GetValueOrDefault(id)?.Phone;
        var charges = await views.ChargesAsync(db.Set<PatientCharge>().Where(c => c.PatientId == id), ct);
        var credit = await db.Set<PatientCreditEntry>().AsNoTracking().Where(c => c.PatientId == id).OrderByDescending(c => c.CreatedAt)
            .Select(c => new CreditEntryDto(c.Id, c.EntryKind, c.Amount, c.CreatedAt)).ToListAsync(ct);
        return Results.Ok(new PatientBalanceDto(new FinancePatientContactRef(id, patient.PatientCode, patient.FullName, phone),
            charges.Sum(c => c.Billed), charges.Sum(c => c.Collected), charges.Sum(c => c.Outstanding), credit.Sum(c => c.Amount),
            charges.Select(ToSales).ToList(), credit, (await plans.PlansAsync(id, ct)).Select(p => p.Plan).ToList()));
    }

    private static async Task<IResult> PaymentsAsync(Guid id, DbContext db, IClinicalVisitAccess clinical, CancellationToken ct) =>
        Results.Ok(await PaymentHistory.ForPatientsAsync(db, clinical, db.Set<Payment>().Where(p => p.PatientId == id), ct) is var rows
            ? rows.Select(r => r.Item).ToList() : []);

    private static async Task<IResult> OutstandingAsync(DbContext db, FinanceLedger ledger, IOrthoChargeRegistry ortho, IPatientDirectory patients,
        IPatientContactDirectory contacts, CancellationToken ct)
    {
        var charges = await db.Set<PatientCharge>().AsNoTracking().Select(c => new { c.Id, c.PatientId, c.ChargedAt }).ToListAsync(ct);
        var balances = await ledger.BalancesAsync(charges.Select(c => c.Id), ct);
        var open = charges.Where(c => balances[c.Id].Outstanding > 0).ToList();
        var orthoCharges = await ortho.OrthoChargeIdsAsync(open.Select(c => c.Id).ToList(), ct);
        var patientIds = open.Select(c => c.PatientId).Distinct().ToList();
        var refs = await patients.FindManyAsync(patientIds, ct);
        var phones = await contacts.FindManyAsync(patientIds, ct);

        // Per patient, only the section's own charges; largest amount first, then the oldest debt, then the code (deterministic).
        OutstandingSectionDto Section(bool orthodontic)
        {
            var items = open.Where(c => orthoCharges.Contains(c.Id) == orthodontic).GroupBy(c => c.PatientId).Select(g =>
            {
                var p = refs.GetValueOrDefault(g.Key);
                return new OutstandingBalanceItemDto(new FinancePatientContactRef(g.Key, p?.PatientCode ?? string.Empty, p?.FullName ?? string.Empty,
                        phones.GetValueOrDefault(g.Key)?.Phone),
                    g.Sum(c => balances[c.Id].Outstanding), g.Count(), g.Min(c => c.ChargedAt));
            }).OrderByDescending(x => x.Outstanding).ThenBy(x => x.OldestChargeAt).ThenBy(x => x.Patient.PatientCode, StringComparer.Ordinal).ToList();
            return new OutstandingSectionDto(items, items.Count, items.Sum(i => i.Outstanding));
        }

        return Results.Ok(new OutstandingBalancesDto(Section(orthodontic: true), Section(orthodontic: false)));
    }

    internal static SalesChargeDto ToSales(ChargeView v) =>
        new(v.Charge.Id, v.Charge.ChargeKind, v.ProcedureName, v.Doctor, v.Charge.VisitId, v.Charge.ChargedAt, v.Charge.OriginalPrice, v.Charge.DiscountAmount,
            v.Adjustments, v.Billed, v.Collected, v.Outstanding, v.IsOrtho, v.Charge.TreatmentCaseId);
}

internal static class PaymentHistory
{
    public static async Task<List<(Payment Payment, PaymentHistoryItemDto Item)>> ForPatientsAsync(DbContext db, IClinicalVisitAccess clinical,
        IQueryable<Payment> query, CancellationToken ct)
    {
        var payments = await query.AsNoTracking().OrderByDescending(p => p.PaidAt).Take(5000).ToListAsync(ct);
        var ids = payments.Select(p => p.Id).ToList();
        var allocations = await db.Set<PaymentAllocation>().AsNoTracking().Where(a => ids.Contains(a.PaymentId)).OrderBy(a => a.AllocationSeq).ToListAsync(ct);
        var chargeIds = allocations.Select(a => a.ChargeId).Distinct().ToList();
        var charges = await db.Set<PatientCharge>().AsNoTracking().Where(c => chargeIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var names = await clinical.ProcedureNamesAsync(charges.Values.Where(c => c.TreatmentCaseId != null).Select(c => c.TreatmentCaseId!.Value), ct);
        var credit = await db.Set<PatientCreditEntry>().AsNoTracking().Where(c => ids.Contains(c.PaymentId) && c.EntryKind != CreditEntryKinds.AppliedToCharge)
            .GroupBy(c => c.PaymentId).Select(g => new { g.Key, Sum = g.Sum(c => c.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Sum, ct);
        string Name(Guid chargeId) => charges[chargeId].ChargeKind == ChargeKinds.Consultation ? "كشف" : names.GetValueOrDefault(charges[chargeId].TreatmentCaseId!.Value) ?? "";
        return payments.Select(p => (p, new PaymentHistoryItemDto(p.Id, p.Kind, p.Amount, p.PaymentMethodCode, p.PaidAt,
            allocations.Where(a => a.PaymentId == p.Id)
                .Select(a => new PaymentAllocationLineDto(a.Id, a.ChargeId, Name(a.ChargeId), a.Amount, a.AllocationSource, a.ReversesAllocationId)).ToList(),
            credit.GetValueOrDefault(p.Id), p.ReversesPaymentId, p.CorrectionId))).ToList();
    }
}

/// <summary>FR-FIN-012..017, FR-LAB-003 / -009 / -010, FR-REPORT-006 lists (Manager only).</summary>
internal static class ManagerFinanceEndpoints
{
    public static void Map(RouteGroupBuilder manager)
    {
        manager.MapPost("/payments/{id:guid}/reversal", ReverseAsync).RequirePermission(PermissionKeys.FinancePaymentsCorrect)
            .Produces<CorrectionResultDto>().Validate<CorrectionReasonRequest>();
        manager.MapPost("/payments/{id:guid}/refund", RefundAsync).RequirePermission(PermissionKeys.FinancePaymentsCorrect)
            .Produces<CorrectionResultDto>().Validate<RefundRequest>();
        manager.MapPost("/payments/{id:guid}/reallocate", ReallocateAsync).RequirePermission(PermissionKeys.FinancePaymentsCorrect)
            .Produces<CorrectionResultDto>().Validate<ReallocateRequest>();
        manager.MapPost("/payments/{id:guid}/replace", ReplaceAsync).RequirePermission(PermissionKeys.FinancePaymentsCorrect)
            .Produces<CorrectionResultDto>().Validate<ReplacePaymentRequest>();
        manager.MapPost("/charges/{id:guid}/adjustments", AdjustAsync).RequirePermission(PermissionKeys.FinanceChargesAdjust)
            .Produces<Contracts.ChargeBalance>().Validate<AdjustChargeRequest>();

        manager.MapGet("/settings/lab-percentage", LabAsync).RequirePermission(PermissionKeys.FinanceLabPercentageConfigure).Produces<LabPercentageDto>();
        manager.MapPut("/settings/lab-percentage", SetLabAsync).RequirePermission(PermissionKeys.FinanceLabPercentageConfigure)
            .Produces<LabPercentageDto>().Validate<LabPercentageRequest>();
        manager.MapGet("/fixed-lab/{caseId:guid}", FixedLabAsync).RequirePermission(PermissionKeys.FinanceFixedLabRevise).Produces<ManagerFixedLabDto>();
        manager.MapPut("/fixed-lab/{caseId:guid}", ReviseFixedLabAsync).RequirePermission(PermissionKeys.FinanceFixedLabRevise)
            .Produces<ManagerFixedLabDto>().Validate<ReviseFixedLabRequest>();

        manager.MapGet("/finance/charges", ChargesAsync).RequirePermission(PermissionKeys.FinanceManagementRead).Produces<List<ManagerChargeDto>>();
        manager.MapGet("/finance/payments", PaymentsAsync).RequirePermission(PermissionKeys.FinanceManagementRead).Produces<List<ManagerPaymentDto>>();
        manager.MapGet("/finance/credit", CreditAsync).RequirePermission(PermissionKeys.FinanceManagementRead).Produces<List<PatientCreditBalanceDto>>();
        manager.MapGet("/finance/pending-entitlements", PendingAsync).RequirePermission(PermissionKeys.FinanceManagementRead)
            .Produces<List<PendingEntitlementDto>>();
    }

    private static async Task<IResult> ReverseAsync(Guid id, CorrectionReasonRequest body, HttpRequest request, CorrectionCommands commands, CancellationToken ct) =>
        Results.Ok(await commands.ReverseAsync(id, body.Reason.Trim(), IdempotencyKeys.Require(request), ct));

    private static async Task<IResult> RefundAsync(Guid id, RefundRequest body, HttpRequest request, CorrectionCommands commands, CancellationToken ct) =>
        Results.Ok(await commands.RefundAsync(id, body.Allocations ?? [], body.CreditAmount, body.Reason.Trim(), IdempotencyKeys.Require(request), ct));

    private static async Task<IResult> ReallocateAsync(Guid id, ReallocateRequest body, HttpRequest request, CorrectionCommands commands, CancellationToken ct) =>
        Results.Ok(await commands.ReallocateAsync(id, body.FromAllocationId, body.ToChargeId, body.Amount, body.Reason.Trim(), IdempotencyKeys.Require(request), ct));

    private static async Task<IResult> ReplaceAsync(Guid id, ReplacePaymentRequest body, HttpRequest request, CorrectionCommands commands, CancellationToken ct) =>
        Results.Ok(await commands.ReplaceAsync(id, body.Amount, body.Method, body.Allocations ?? [], body.Reason.Trim(), IdempotencyKeys.Require(request), ct));

    private static async Task<IResult> AdjustAsync(Guid id, AdjustChargeRequest body, CorrectionCommands commands, CancellationToken ct) =>
        Results.Ok(await commands.AdjustChargeAsync(id, body.Kind, body.AmountDelta, body.Reason.Trim(), ct));

    private static async Task<IResult> LabAsync(IFinanceSettings settings, Clinic.SharedKernel.Time.IClock clock, CancellationToken ct) =>
        Results.Ok(new LabPercentageDto((await settings.LabPercentageAtAsync(clock.UtcNow, ct))?.Percentage, await settings.LabPercentageHistoryAsync(ct)));

    private static async Task<IResult> SetLabAsync(LabPercentageRequest body, CorrectionCommands commands, IDoctorDirectory doctors, IFinanceSettings settings,
        CancellationToken ct)
    {
        var revision = await commands.SetLabPercentageAsync(body.Percentage, string.IsNullOrWhiteSpace(body.Reason) ? null : body.Reason.Trim(), doctors, ct);
        return Results.Ok(new LabPercentageDto(revision.Percentage, await settings.LabPercentageHistoryAsync(ct)));
    }

    private static async Task<IResult> FixedLabAsync(Guid caseId, DbContext db, FinanceViews views, IClinicalVisitAccess clinical, IPatientDirectory patients,
        CancellationToken ct)
    {
        var expense = await db.Set<FixedLabExpense>().AsNoTracking().SingleOrDefaultAsync(f => f.TreatmentCaseId == caseId, ct) ?? throw AppException.NotFound();
        var revisions = await db.Set<FixedLabRevision>().AsNoTracking().Where(r => r.FixedLabExpenseId == expense.Id).OrderBy(r => r.RevisionNumber)
            .ToListAsync(ct);
        var history = revisions.Select(r => new FixedLabRevisionDto(r.RevisionNumber, r.Amount, r.EnteredByRole, r.EnteredAt, r.Reason, FinanceModule.PartsOf(r),
                FinanceModule.LegacyPartsOf(r)))
            .ToList();
        var name = (await clinical.ProcedureNamesAsync([caseId], ct)).GetValueOrDefault(caseId) ?? string.Empty;
        var p = (await patients.FindManyAsync([expense.PatientId], ct)).GetValueOrDefault(expense.PatientId);
        return Results.Ok(new ManagerFixedLabDto(caseId, new FinancePatientRef(expense.PatientId, p?.PatientCode ?? "", p?.FullName ?? ""), name,
            history.LastOrDefault()?.Amount, await views.LabCoveredForCaseAsync(caseId, ct), history,
            (await clinical.FindCaseAsync(caseId, ct))?.ProcedureCode == FixedLabAmounts.ImplantCode));
    }

    private static async Task<IResult> ReviseFixedLabAsync(Guid caseId, ReviseFixedLabRequest body, CorrectionCommands commands, DbContext db, FinanceViews views,
        IClinicalVisitAccess clinical, IPatientDirectory patients, CancellationToken ct)
    {
        var procedure = (await clinical.FindCaseAsync(caseId, ct))?.ProcedureCode ?? throw AppException.NotFound();
        var (amount, parts) = FixedLabAmounts.Resolve(procedure, body.Amount, body.CrownAmount, body.AbutmentAmount, body.ScrewAmount);
        await commands.ReviseFixedLabAsync(caseId, amount, body.Reason.Trim(), ct, parts);
        return await FixedLabAsync(caseId, db, views, clinical, patients, ct);
    }

    /// <summary>
    /// The Manager's charges. Owner decision 2026-11-21: <c>doctorId</c> = the performing Doctor (who owns the work financially);
    /// <c>salesEmployeeId</c> = patients whose persisted attribution is a Lead of that Original Sales Employee (Walk-In never matches).
    /// </summary>
    private static async Task<IResult> ChargesAsync(Guid? patientId, Guid? doctorId, Guid? salesEmployeeId, DateTimeOffset? from, DateTimeOffset? to,
        bool? openOnly, DbContext db, FinanceViews views, IPatientDirectory patients, IPatientAttributionSource attribution, CancellationToken ct)
    {
        var query = db.Set<PatientCharge>().AsQueryable();
        if (salesEmployeeId is { } sales)
        {
            var attributed = await attribution.LeadPatientsOfAsync(sales, ct);
            query = query.Where(c => attributed.Contains(c.PatientId));
        }

        if (patientId is not null)
        {
            query = query.Where(c => c.PatientId == patientId);
        }

        if (doctorId is not null)
        {
            query = query.Where(c => c.PerformingDoctorId == doctorId);
        }

        // An instant with any offset is the same moment; PostgreSQL timestamptz parameters are written in UTC.
        if (from?.ToUniversalTime() is { } start)
        {
            query = query.Where(c => c.ChargedAt >= start);
        }

        if (to?.ToUniversalTime() is { } end)
        {
            query = query.Where(c => c.ChargedAt < end);
        }

        var rows = await views.ChargesAsync(query.OrderByDescending(c => c.ChargedAt).Take(5000), ct);
        if (openOnly == true)
        {
            rows = rows.Where(r => r.Outstanding > 0).ToList();
        }

        var refs = await patients.FindManyAsync(rows.Select(r => r.Charge.PatientId), ct);
        return Results.Ok(rows.Select(v =>
        {
            var c = v.Charge;
            var p = refs.GetValueOrDefault(c.PatientId);
            return new ManagerChargeDto(c.Id, c.ChargeKind, new FinancePatientRef(c.PatientId, p?.PatientCode ?? "", p?.FullName ?? ""), v.ProcedureName, v.Doctor,
                c.DoctorPercentageSnapshot, c.LabModel, c.VisitId, c.TreatmentCaseId, c.ChargedAt, c.OriginalPrice, c.DiscountAmount, c.DiscountSetByRole,
                v.Adjustments, v.Billed, v.Collected, v.Outstanding, v.IsOrtho, v.Entitled, v.Recognized, v.Entitled - v.Recognized, v.Lab, v.Clinic);
        }).ToList());
    }

    /// <summary>
    /// The Manager's payments. Owner decision 2026-11-21: <c>doctorId</c> keeps the payments with an allocation to a charge that Doctor
    /// performed (and reports that part as <c>doctorAllocated</c>); <c>salesEmployeeId</c> keeps the payments of that employee's Lead patients.
    /// </summary>
    private static async Task<IResult> PaymentsAsync(Guid? patientId, Guid? doctorId, Guid? salesEmployeeId, DateTimeOffset? from, DateTimeOffset? to,
        DbContext db, IClinicalVisitAccess clinical, IPatientDirectory patients, IPatientAttributionSource attribution, CancellationToken ct)
    {
        var query = db.Set<Payment>().AsQueryable();
        if (salesEmployeeId is { } sales)
        {
            var attributed = await attribution.LeadPatientsOfAsync(sales, ct);
            query = query.Where(p => attributed.Contains(p.PatientId));
        }

        if (doctorId is { } doctor)
        {
            query = query.Where(p => db.Set<PaymentAllocation>().Any(a => a.PaymentId == p.Id
                && db.Set<PatientCharge>().Any(c => c.Id == a.ChargeId && c.PerformingDoctorId == doctor)));
        }

        if (patientId is not null)
        {
            query = query.Where(p => p.PatientId == patientId);
        }

        if (from?.ToUniversalTime() is { } start)
        {
            query = query.Where(p => p.PaidAt >= start);
        }

        if (to?.ToUniversalTime() is { } end)
        {
            query = query.Where(p => p.PaidAt < end);
        }

        var rows = await PaymentHistory.ForPatientsAsync(db, clinical, query, ct);
        var refs = await patients.FindManyAsync(rows.Select(r => r.Payment.PatientId), ct);
        var doctorCharges = new HashSet<Guid>();
        if (doctorId is { } own)
        {
            var chargeIds = rows.SelectMany(r => r.Item.Allocations.Select(a => a.ChargeId)).Distinct().ToList();
            doctorCharges = (await db.Set<PatientCharge>().AsNoTracking().Where(c => chargeIds.Contains(c.Id) && c.PerformingDoctorId == own)
                .Select(c => c.Id).ToListAsync(ct)).ToHashSet();
        }

        return Results.Ok(rows.Select(r =>
        {
            var p = refs.GetValueOrDefault(r.Payment.PatientId);
            return new ManagerPaymentDto(r.Payment.Id, new FinancePatientRef(r.Payment.PatientId, p?.PatientCode ?? "", p?.FullName ?? ""), r.Payment.Kind,
                r.Payment.Amount, r.Payment.PaymentMethodCode, r.Payment.PaidAt, r.Payment.ReceivedByUserId, r.Payment.ReversesPaymentId, r.Payment.CorrectionId,
                r.Item.Allocations, r.Item.CreditAmount,
                doctorId is null ? null : r.Item.Allocations.Where(a => doctorCharges.Contains(a.ChargeId)).Sum(a => a.Amount));
        }).ToList());
    }

    /// <summary>Patient Credit balances; Owner decision 2026-11-21: <c>salesEmployeeId</c> keeps that employee's Lead patients (credit has no Doctor).</summary>
    private static async Task<IResult> CreditAsync(Guid? salesEmployeeId, DbContext db, IPatientDirectory patients, IPatientAttributionSource attribution,
        CancellationToken ct)
    {
        var entries = db.Set<PatientCreditEntry>().AsNoTracking();
        if (salesEmployeeId is { } sales)
        {
            var attributed = await attribution.LeadPatientsOfAsync(sales, ct);
            entries = entries.Where(c => attributed.Contains(c.PatientId));
        }

        var balances = await entries.GroupBy(c => c.PatientId).Select(g => new { g.Key, Sum = g.Sum(c => c.Amount) })
            .Where(x => x.Sum != 0).ToListAsync(ct);
        var refs = await patients.FindManyAsync(balances.Select(b => b.Key), ct);
        return Results.Ok(balances.Select(b =>
        {
            var p = refs.GetValueOrDefault(b.Key);
            return new PatientCreditBalanceDto(new FinancePatientRef(b.Key, p?.PatientCode ?? "", p?.FullName ?? ""), b.Sum);
        }).OrderByDescending(x => x.CreditBalance).ToList());
    }

    /// <summary>Pending Doctor entitlements (Fixed Lab priority); Owner decision 2026-11-21: <c>doctorId</c> = the performing Doctor.</summary>
    private static async Task<IResult> PendingAsync(Guid? doctorId, DbContext db, FinanceViews views, IPatientDirectory patients, CancellationToken ct)
    {
        var charges = db.Set<PatientCharge>().Where(c => c.ChargeKind == ChargeKinds.Treatment && c.LabModel == LabModels.Fixed);
        if (doctorId is { } doctor)
        {
            charges = charges.Where(c => c.PerformingDoctorId == doctor);
        }

        var rows = (await views.ChargesAsync(charges, ct)).Where(v => v.Entitled - v.Recognized != 0).ToList();
        var refs = await patients.FindManyAsync(rows.Select(r => r.Charge.PatientId), ct);
        return Results.Ok(rows.Select(v =>
        {
            var p = refs.GetValueOrDefault(v.Charge.PatientId);
            return new PendingEntitlementDto(v.Doctor!, v.Charge.Id, v.Charge.TreatmentCaseId!.Value,
                new FinancePatientRef(v.Charge.PatientId, p?.PatientCode ?? "", p?.FullName ?? ""), v.ProcedureName, v.Entitled, v.Recognized,
                v.Entitled - v.Recognized);
        }).ToList());
    }
}
