using Clinic.Modules.Finance.Contracts;
using Clinic.Modules.Finance.Domain;
using Clinic.Modules.Finance.Infrastructure;
using Clinic.Modules.Patients.Contracts;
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

namespace Clinic.Modules.Finance.Features;

public sealed record SettlementPreviewItemDto(
    Guid ChargeId, string Group, string Kind, FinancePatientRef Patient, string ProcedureName, DateTimeOffset ChargedAt, decimal Outstanding);

public sealed record SettlementGroupDto(string Group, int Charges, int Patients, decimal Total);

public sealed record SettlementPreviewDto(IReadOnlyList<SettlementGroupDto> Groups, IReadOnlyList<SettlementPreviewItemDto> Items, int OrthodonticExcluded,
    decimal OrthodonticExcludedTotal);

public sealed record SettleBalancesRequest(IReadOnlyList<Guid>? ChargeIds, decimal ExpectedTotal, string Reason);

public sealed record SettleBalancesResultDto(int ChargesSettled, decimal TotalSettled);

internal static class SettlementGroups
{
    public const string Imported = "Imported"; // old-sheet opening balances (LegacyBalance)
    public const string New = "New";           // debts created in the system (treatment / examination charges)
}

internal static class SettlementErrors
{
    public const string PreviewChanged = "settlement.preview_changed";
}

internal sealed class SettleBalancesRequestValidator : AbstractValidator<SettleBalancesRequest>
{
    public SettleBalancesRequestValidator()
    {
        RuleFor(x => x.ChargeIds).NotEmpty().WithErrorCode(FieldErrorCodes.Required);
        RuleFor(x => x.ChargeIds).Must(ids => ids is null || (ids.Count <= 5000 && ids.Distinct().Count() == ids.Count)).WithErrorCode(FieldErrorCodes.Invalid);
        RuleFor(x => x.ExpectedTotal).GreaterThan(0).WithErrorCode(FieldErrorCodes.OutOfRange).TwoDecimals();
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
    }
}

/// <summary>
/// Owner decision O47 (2026-12-04): the Manager settles balances that were already settled outside the system. Preview first (every charge
/// with an outstanding amount, imported old-sheet balances apart from debts created in the system); then the Manager confirms an explicit
/// list with the total they saw. Each charge gets ONE <c>Settlement</c> adjustment of −outstanding (insert-only, reason, audited) — never a
/// payment: no collection, no Doctor share, no commission, no revenue, and the original price / history stay. If any listed charge's
/// outstanding changed since the preview (a payment, a correction) nothing is settled (409). Orthodontic charges are excluded: their
/// installment schedule is managed through the ortho terms only.
/// </summary>
internal sealed class BalanceSettlement(DbContext db, FinanceLedger ledger, FinanceViews views, IOrthoChargeRegistry ortho, IPatientDirectory patients,
    IAuditWriter audit, ICurrentActor actor, IClock clock)
{
    public async Task<SettlementPreviewDto> PreviewAsync(CancellationToken ct)
    {
        var open = await OpenChargesAsync(null, ct);
        var refs = await patients.FindManyAsync(open.Select(o => o.View.Charge.PatientId), ct);
        var items = open.Where(o => !o.IsOrtho).Select(o =>
        {
            var p = refs.GetValueOrDefault(o.View.Charge.PatientId);
            return new SettlementPreviewItemDto(o.View.Charge.Id, Group(o.View.Charge), o.View.Charge.ChargeKind,
                new FinancePatientRef(o.View.Charge.PatientId, p?.PatientCode ?? string.Empty, p?.FullName ?? string.Empty), o.View.ProcedureName,
                o.View.Charge.ChargedAt, o.View.Outstanding);
        }).OrderBy(i => i.Group).ThenBy(i => i.Patient.PatientCode).ThenBy(i => i.ChargedAt).ToList();
        var groups = items.GroupBy(i => i.Group).OrderBy(g => g.Key)
            .Select(g => new SettlementGroupDto(g.Key, g.Count(), g.Select(i => i.Patient.Id).Distinct().Count(), g.Sum(i => i.Outstanding))).ToList();
        var orthoOpen = open.Where(o => o.IsOrtho).ToList();
        return new SettlementPreviewDto(groups, items, orthoOpen.Count, orthoOpen.Sum(o => o.View.Outstanding));
    }

    public async Task<SettleBalancesResultDto> SettleAsync(IReadOnlyList<Guid> chargeIds, decimal expectedTotal, string reason, CancellationToken ct)
    {
        var patientIds = await db.Set<PatientCharge>().AsNoTracking().Where(c => chargeIds.Contains(c.Id)).Select(c => c.PatientId).Distinct().ToListAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        foreach (var patientId in patientIds.Order())
        {
            await ledger.LockPatientAsync(patientId, ct); // same lock as payments: nothing can be collected on these charges meanwhile
        }

        var open = await OpenChargesAsync(chargeIds, ct);
        if (open.Count != chargeIds.Count || open.Any(o => o.IsOrtho) || open.Sum(o => o.View.Outstanding) != expectedTotal)
        {
            throw AppException.Coded(409, SettlementErrors.PreviewChanged);
        }

        var now = clock.UtcNow;
        foreach (var o in open)
        {
            db.Set<ChargeAdjustment>().Add(new ChargeAdjustment
            {
                Id = Guid.CreateVersion7(), ChargeId = o.View.Charge.Id, AmountDelta = -o.View.Outstanding, AdjustmentKind = AdjustmentKinds.Settlement,
                Reason = reason, CreatedByUserId = actor.UserId!.Value, CreatedAt = now,
            });
            audit.Add(new AuditEvent("finance.charge.settled", "finance.charge_adjustments", o.View.Charge.Id.ToString(),
                PreviousValue: new { outstanding = o.View.Outstanding }, NewValue: new { kind = AdjustmentKinds.Settlement, delta = -o.View.Outstanding, outstanding = 0m },
                Reason: reason));
        }

        audit.Add(new AuditEvent("finance.balances.settled", "finance.charge_adjustments", null,
            NewValue: new { charges = open.Count, total = expectedTotal, imported = open.Count(o => o.View.Charge.ChargeKind == ChargeKinds.LegacyBalance) },
            Reason: reason));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new SettleBalancesResultDto(open.Count, expectedTotal);
    }

    /// <summary>Charges with an outstanding amount (optionally only <paramref name="ids"/>), with their current derived figures.</summary>
    private async Task<List<(ChargeView View, bool IsOrtho)>> OpenChargesAsync(IReadOnlyList<Guid>? ids, CancellationToken ct)
    {
        var query = db.Set<PatientCharge>().AsQueryable();
        if (ids is not null)
        {
            query = query.Where(c => ids.Contains(c.Id));
        }
        else
        {
            // Only charges that can still be open: billed (price + adjustments) above what was allocated.
            query = query.Where(c => c.FinalPrice + (db.Set<ChargeAdjustment>().Where(a => a.ChargeId == c.Id).Sum(a => (decimal?)a.AmountDelta) ?? 0m)
                                     > (db.Set<PaymentAllocation>().Where(a => a.ChargeId == c.Id).Sum(a => (decimal?)a.Amount) ?? 0m));
        }

        var result = new List<(ChargeView, bool)>();
        foreach (var view in (await views.ChargesAsync(query, ct)).Where(v => v.Outstanding > 0))
        {
            result.Add((view, view.IsOrtho || await ortho.IsOrthoChargeAsync(view.Charge.Id, ct)));
        }

        return result;
    }

    private static string Group(PatientCharge charge) => charge.ChargeKind == ChargeKinds.LegacyBalance ? SettlementGroups.Imported : SettlementGroups.New;
}

internal static class BalanceSettlementEndpoints
{
    public static void MapManager(RouteGroupBuilder manager)
    {
        manager.MapGet("/finance/settlement-preview", async (BalanceSettlement settlement, CancellationToken ct) => Results.Ok(await settlement.PreviewAsync(ct)))
            .RequirePermission(PermissionKeys.FinanceChargesAdjust).Produces<SettlementPreviewDto>();
        manager.MapPost("/finance/settlements", async (SettleBalancesRequest body, BalanceSettlement settlement, CancellationToken ct) =>
                Results.Ok(await settlement.SettleAsync(body.ChargeIds!, body.ExpectedTotal, body.Reason.Trim(), ct)))
            .RequirePermission(PermissionKeys.FinanceChargesAdjust).Produces<SettleBalancesResultDto>().Validate<SettleBalancesRequest>();
    }
}
