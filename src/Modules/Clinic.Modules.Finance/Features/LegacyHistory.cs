using Clinic.Modules.Configuration.Contracts;
using Clinic.Modules.Finance.Domain;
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

public sealed record LegacyHistoryImportRequest(
    string SourceSha256, IReadOnlyList<LegacyHistoryEntryInput>? Entries, IReadOnlyList<LegacyOpeningBalanceInput>? OpeningBalances);

public sealed record LegacyHistoryEntryInput(
    Guid PatientId, string SourceSheet, int SourceRow, DateOnly OccurredOn, string RowType, string? ProcedureText, string? DoctorLabel,
    string? SalesLabel, decimal? ExamFee, decimal? Cash, decimal? InstapayCard, decimal? Cost, decimal? Remaining);

public sealed record LegacyOpeningBalanceInput(Guid PatientId, decimal Amount, DateOnly AsOf, string Basis, string SourceRefs);

public sealed record LegacyHistoryImportResultDto(
    Guid BatchId, bool Replayed, int EntriesImported, int EntriesAlreadyPresent, int OpeningBalancesImported, int OpeningBalancesAlreadyPresent,
    decimal OpeningBalanceTotal);

public sealed record LegacyHistoryEntryDto(
    DateOnly OccurredOn, string RowType, string? ProcedureText, string? DoctorLabel, string? SalesLabel, decimal? ExamFee, decimal? Cash,
    decimal? InstapayCard, decimal? Cost, decimal? Remaining, string SourceSheet, int SourceRow);

public sealed record LegacyOpeningBalanceDto(Guid ChargeId, decimal Amount, DateOnly AsOf, string Basis);

public sealed record PatientLegacyHistoryDto(Guid PatientId, LegacyOpeningBalanceDto? OpeningBalance, IReadOnlyList<LegacyHistoryEntryDto> Entries);

internal static class LegacyHistoryErrors
{
    public const string NotLegacyPatient = "legacy.patient_not_legacy_import";
    public const string SourceRowConflict = "legacy.source_row_conflict";
    public const string OpeningBalanceConflict = "legacy.opening_balance_conflict";
    public const string BatchMismatch = "legacy.batch_idempotency_mismatch";
}

internal sealed class LegacyHistoryImportRequestValidator : AbstractValidator<LegacyHistoryImportRequest>
{
    public const int MaxEntries = 1000;
    public const int MaxBalances = 500;

    public LegacyHistoryImportRequestValidator()
    {
        RuleFor(x => x.SourceSha256).NotEmpty().Matches("^[0-9a-f]{64}$").WithErrorCode(FieldErrorCodes.Invalid);
        RuleFor(x => x.Entries).Must(e => e is null || e.Count <= MaxEntries).WithErrorCode(FieldErrorCodes.TooLong);
        RuleFor(x => x.OpeningBalances).Must(b => b is null || b.Count <= MaxBalances).WithErrorCode(FieldErrorCodes.TooLong);
        RuleFor(x => x).Must(x => (x.Entries?.Count ?? 0) + (x.OpeningBalances?.Count ?? 0) > 0).WithName("entries").WithErrorCode(FieldErrorCodes.Required);
        RuleFor(x => x.Entries).Must(e => e is null || e.Select(i => (i.SourceSheet, i.SourceRow)).Distinct().Count() == e.Count)
            .WithErrorCode(FieldErrorCodes.Invalid);
        RuleFor(x => x.OpeningBalances).Must(b => b is null || b.Select(i => i.PatientId).Distinct().Count() == b.Count)
            .WithErrorCode(FieldErrorCodes.Invalid);
        RuleForEach(x => x.Entries).ChildRules(e =>
        {
            e.RuleFor(x => x.PatientId).NotEmpty();
            e.RuleFor(x => x.SourceSheet).NotEmpty().MaximumLength(100);
            e.RuleFor(x => x.SourceRow).GreaterThan(0).WithErrorCode(FieldErrorCodes.OutOfRange);
            e.RuleFor(x => x.OccurredOn).GreaterThanOrEqualTo(new DateOnly(2000, 1, 1)).WithErrorCode(FieldErrorCodes.OutOfRange);
            e.RuleFor(x => x.RowType).Must(LegacyRowTypes.All.Contains).WithErrorCode(FieldErrorCodes.Invalid);
            e.RuleFor(x => x.ProcedureText).MaximumLength(500);
            e.RuleFor(x => x.DoctorLabel).MaximumLength(100);
            e.RuleFor(x => x.SalesLabel).MaximumLength(100);
            e.RuleFor(x => x.ExamFee).Must(Amount).WithErrorCode(FieldErrorCodes.OutOfRange);
            e.RuleFor(x => x.Cash).Must(Amount).WithErrorCode(FieldErrorCodes.OutOfRange);
            e.RuleFor(x => x.InstapayCard).Must(Amount).WithErrorCode(FieldErrorCodes.OutOfRange);
            e.RuleFor(x => x.Cost).Must(Amount).WithErrorCode(FieldErrorCodes.OutOfRange);
            e.RuleFor(x => x.Remaining).Must(Amount).WithErrorCode(FieldErrorCodes.OutOfRange);
        });
        RuleForEach(x => x.OpeningBalances).ChildRules(b =>
        {
            b.RuleFor(x => x.PatientId).NotEmpty();
            b.RuleFor(x => x.Amount).GreaterThan(0).LessThan(100_000_000).WithErrorCode(FieldErrorCodes.OutOfRange).TwoDecimals();
            b.RuleFor(x => x.AsOf).GreaterThanOrEqualTo(new DateOnly(2000, 1, 1)).WithErrorCode(FieldErrorCodes.OutOfRange);
            b.RuleFor(x => x.Basis).Must(LegacyBalanceBases.All.Contains).WithErrorCode(FieldErrorCodes.Invalid);
            b.RuleFor(x => x.SourceRefs).NotEmpty().MaximumLength(2000);
        });
    }

    private static bool Amount(decimal? v) => v is null || (v >= 0 && v < 100_000_000 && decimal.Round(v.Value, 2) == v.Value);
}

/// <summary>
/// Owner decision O45 (2026-12-01): the Manager's import of the cleaned old-daily-sheet history, one bounded batch per call, idempotent by
/// <c>Idempotency-Key</c>. History rows are stored as written (read-only; never charges, payments, allocations, commission or Doctor share).
/// Each verified opening balance becomes ONE <c>LegacyBalance</c> charge — no Visit, no Doctor, no case — so the Distribution Engine
/// creates nothing for it (non-Treatment) and Sales commission never counts its collections. Only patients of the O44 legacy import are
/// accepted. A source row or a patient's opening balance already imported is skipped when identical and refused when it differs.
/// </summary>
internal sealed class LegacyHistoryImport(DbContext db, IPatientDirectory patients, IClinicSettings settings, IAuditWriter audit, ICurrentActor actor,
    IClock clock)
{
    public async Task<LegacyHistoryImportResultDto> ImportAsync(LegacyHistoryImportRequest request, Guid idempotencyKey, CancellationToken ct)
    {
        var entries = request.Entries ?? [];
        var balances = request.OpeningBalances ?? [];
        if (await db.Set<LegacyImportBatch>().AsNoTracking().SingleOrDefaultAsync(b => b.IdempotencyKey == idempotencyKey, ct) is { } prior)
        {
            return Replay(prior, request);
        }

        var today = await settings.GetClinicTodayAsync(clock.UtcNow, ct);
        if (entries.Any(e => e.OccurredOn > today) || balances.Any(b => b.AsOf > today))
        {
            throw AppException.Validation("occurredOn", FieldErrorCodes.OutOfRange);
        }

        var patientIds = entries.Select(e => e.PatientId).Concat(balances.Select(b => b.PatientId)).Distinct().ToList();
        var legacy = await patients.LegacyImportedAsync(patientIds, ct);
        if (patientIds.Any(id => !legacy.Contains(id)))
        {
            throw AppException.Coded(422, LegacyHistoryErrors.NotLegacyPatient);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var sheets = entries.Select(e => e.SourceSheet).Distinct().ToList();
        var existingRows = (await db.Set<LegacyHistoryEntry>().AsNoTracking().Where(x => sheets.Contains(x.SourceSheet))
                .Select(x => new { x.SourceSheet, x.SourceRow, x.PatientId, x.OccurredOn, x.Cash, x.InstapayCard, x.Cost, x.Remaining, x.ExamFee })
                .ToListAsync(ct))
            .ToDictionary(x => (x.SourceSheet, x.SourceRow));
        var newEntries = new List<LegacyHistoryEntryInput>();
        foreach (var e in entries)
        {
            if (!existingRows.TryGetValue((e.SourceSheet, e.SourceRow), out var x))
            {
                newEntries.Add(e);
            }
            else if (x.PatientId != e.PatientId || x.OccurredOn != e.OccurredOn || x.Cash != e.Cash || x.InstapayCard != e.InstapayCard || x.Cost != e.Cost
                     || x.Remaining != e.Remaining || x.ExamFee != e.ExamFee)
            {
                throw AppException.Coded(409, LegacyHistoryErrors.SourceRowConflict);
            }
        }

        var balancePatients = balances.Select(b => b.PatientId).ToList();
        var existingBalances = await db.Set<LegacyOpeningBalance>().AsNoTracking().Where(b => balancePatients.Contains(b.PatientId))
            .ToDictionaryAsync(b => b.PatientId, b => b.Amount, ct);
        if (balances.Any(b => existingBalances.TryGetValue(b.PatientId, out var amount) && amount != b.Amount))
        {
            throw AppException.Coded(409, LegacyHistoryErrors.OpeningBalanceConflict);
        }

        var newBalances = balances.Where(b => !existingBalances.ContainsKey(b.PatientId)).ToList();
        var now = clock.UtcNow;
        var batch = new LegacyImportBatch
        {
            Id = Guid.CreateVersion7(), IdempotencyKey = idempotencyKey, SourceSha256 = request.SourceSha256, EntryCount = newEntries.Count,
            OpeningBalanceCount = newBalances.Count, OpeningBalanceTotal = newBalances.Sum(b => b.Amount), ImportedByUserId = actor.UserId!.Value, ImportedAt = now,
        };
        db.Set<LegacyImportBatch>().Add(batch);
        db.Set<LegacyHistoryEntry>().AddRange(newEntries.Select(e => new LegacyHistoryEntry
        {
            Id = Guid.CreateVersion7(), BatchId = batch.Id, PatientId = e.PatientId, SourceSheet = e.SourceSheet.Trim(), SourceRow = e.SourceRow,
            OccurredOn = e.OccurredOn, RowType = e.RowType, ProcedureText = Blank(e.ProcedureText), DoctorLabel = Blank(e.DoctorLabel),
            SalesLabel = Blank(e.SalesLabel), ExamFee = e.ExamFee, Cash = e.Cash, InstapayCard = e.InstapayCard, Cost = e.Cost, Remaining = e.Remaining,
        }));
        foreach (var b in newBalances)
        {
            var charge = new PatientCharge
            {
                Id = Guid.CreateVersion7(), PatientId = b.PatientId, ChargeKind = ChargeKinds.LegacyBalance, VisitId = null, OriginalPrice = b.Amount,
                DiscountAmount = 0m, ChargedAt = now,
            };
            db.Set<PatientCharge>().Add(charge);
            db.Set<LegacyOpeningBalance>().Add(new LegacyOpeningBalance
            {
                Id = Guid.CreateVersion7(), BatchId = batch.Id, PatientId = b.PatientId, ChargeId = charge.Id, Amount = b.Amount, AsOf = b.AsOf, Basis = b.Basis,
                SourceRefs = b.SourceRefs.Trim(),
            });
        }

        // Counts and totals only: no patient data in the audit row.
        audit.Add(new AuditEvent("finance.legacy_history.imported", "finance.legacy_import_batches", batch.Id.ToString(),
            NewValue: new { batch.SourceSha256, entries = newEntries.Count, openingBalances = newBalances.Count, openingBalanceTotal = batch.OpeningBalanceTotal,
                skippedEntries = entries.Count - newEntries.Count, skippedOpeningBalances = balances.Count - newBalances.Count }));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (DbErrors.IsUniqueViolation(e, "ix_legacy_import_batches_idempotency_key"))
        {
            await transaction.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            return Replay(await db.Set<LegacyImportBatch>().AsNoTracking().SingleAsync(b => b.IdempotencyKey == idempotencyKey, ct), request);
        }
        catch (DbUpdateException e) when (DbErrors.IsUniqueViolation(e, "ix_legacy_history_entries_source_sheet_source_row")
                                          || DbErrors.IsUniqueViolation(e, "ix_legacy_opening_balances_patient_id"))
        {
            throw AppException.Coded(409, LegacyHistoryErrors.SourceRowConflict); // a concurrent batch wrote the same rows: retry the batch
        }

        await transaction.CommitAsync(ct);
        return new LegacyHistoryImportResultDto(batch.Id, false, newEntries.Count, entries.Count - newEntries.Count, newBalances.Count,
            balances.Count - newBalances.Count, batch.OpeningBalanceTotal);
    }

    private static LegacyHistoryImportResultDto Replay(LegacyImportBatch prior, LegacyHistoryImportRequest request) =>
        prior.SourceSha256 == request.SourceSha256
            ? new LegacyHistoryImportResultDto(prior.Id, true, prior.EntryCount, 0, prior.OpeningBalanceCount, 0, prior.OpeningBalanceTotal)
            : throw AppException.Coded(409, LegacyHistoryErrors.BatchMismatch);

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

internal static class LegacyHistoryEndpoints
{
    public static void MapManager(RouteGroupBuilder manager) =>
        manager.MapPost("/finance/legacy-history", ImportAsync).RequirePermission(PermissionKeys.FinanceLegacyHistoryImport)
            .Produces<LegacyHistoryImportResultDto>().Validate<LegacyHistoryImportRequest>();

    /// <summary>Read-only history for the patient's finance page (Sales / Reception and Manager — the keys that already see the balance).</summary>
    public static void MapSales(RouteGroupBuilder sales) =>
        sales.MapGet("/patients/{id:guid}/legacy-history", HistoryAsync).RequirePermission(PermissionKeys.FinancePatientBalanceRead)
            .Produces<PatientLegacyHistoryDto>();

    private static async Task<IResult> ImportAsync(LegacyHistoryImportRequest body, HttpRequest request, LegacyHistoryImport import, CancellationToken ct) =>
        Results.Ok(await import.ImportAsync(body, IdempotencyKeys.Require(request), ct));

    private static async Task<IResult> HistoryAsync(Guid id, DbContext db, IPatientDirectory patients, CancellationToken ct)
    {
        if (!await patients.ExistsAsync(id, ct))
        {
            throw AppException.NotFound();
        }

        var balance = await db.Set<LegacyOpeningBalance>().AsNoTracking().Where(b => b.PatientId == id)
            .Select(b => new LegacyOpeningBalanceDto(b.ChargeId, b.Amount, b.AsOf, b.Basis)).SingleOrDefaultAsync(ct);
        var entries = await db.Set<LegacyHistoryEntry>().AsNoTracking().Where(e => e.PatientId == id)
            .OrderBy(e => e.OccurredOn).ThenBy(e => e.SourceSheet).ThenBy(e => e.SourceRow)
            .Select(e => new LegacyHistoryEntryDto(e.OccurredOn, e.RowType, e.ProcedureText, e.DoctorLabel, e.SalesLabel, e.ExamFee, e.Cash, e.InstapayCard,
                e.Cost, e.Remaining, e.SourceSheet, e.SourceRow))
            .ToListAsync(ct);
        return Results.Ok(new PatientLegacyHistoryDto(id, balance, entries));
    }
}
