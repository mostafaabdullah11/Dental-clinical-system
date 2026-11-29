using Clinic.Modules.Configuration.Contracts;
using Clinic.SharedKernel.Errors;
using Clinic.SharedKernel.Paging;
using Clinic.SharedKernel.Time;

namespace Clinic.Modules.Reports.Infrastructure;

/// <summary>
/// One Fixed / Removable Prosthetics case on «مصاريف المعمل» (Owner decision 2026-11-21): when the case was opened (clinic date), the
/// patient, the Doctor who opened it (who owns the work), the prosthesis — «نوع التركيبة» is the procedure, «تفاصيل التركيبة» its stored
/// material / type codes — and its current internal lab expense, the latest Fixed Lab revision. <c>LabExpense</c> is null while none has
/// been entered (unknown is never shown as zero). Never a price, payment, Doctor share, percentage, entitlement or clinical note.
/// </summary>
public sealed record LabExpenseRow(
    Guid TreatmentCaseId,
    DateOnly Date,
    DashboardPatientRef Patient,
    Guid DoctorId,
    string DoctorName,
    string ProcedureCode,
    string ProcedureName,
    string? Material,
    string? ProsthesisType,
    decimal? LabExpense,
    bool Revised);

/// <summary>A Doctor of the sheets' «الطبيب» filter, from <c>staff.doctors</c> (a deactivated Doctor keeps their old cases, so stays listed).</summary>
public sealed record SheetDoctorOption(Guid Id, string FullName, bool IsActive);

/// <summary>
/// One page of «مصاريف المعمل». The filters (date range, Doctor, patient name / code) apply on the server and work together; <c>Total</c>,
/// <c>WithoutExpense</c> and <c>TotalCount</c> cover every filtered case, not only this page.
/// </summary>
public sealed record LabExpenseSheetDto(
    DateOnly From,
    DateOnly To,
    Guid? DoctorId,
    string? Query,
    IReadOnlyList<LabExpenseRow> Rows,
    int Page,
    int PageSize,
    int TotalCount,
    decimal Total,
    int WithoutExpense,
    IReadOnlyList<SheetDoctorOption> Doctors);

/// <summary>
/// One Implant case on «مصاريف الزراعة» (Owner decision 2026-11-27): Crown, Abutment, Screw and the total, from the case's current Fixed Lab
/// revision. <c>CostKind</c> says what is known: <c>Parts</c> (Crown / Abutment / Screw), <c>EarlierParts</c> (entered with the earlier
/// breakdown «سعر الزرعة» / «الأكسسوريز» / «سعر الطربوش» — returned in the <c>Earlier…</c> members under those labels, never relabelled as
/// Crown / Abutment / Screw), <c>TotalOnly</c> (recorded before any breakdown) or <c>NotEntered</c> (no cost yet; the total is null, never 0).
/// </summary>
public sealed record ImplantExpenseRow(
    Guid TreatmentCaseId,
    DateOnly Date,
    DashboardPatientRef Patient,
    Guid DoctorId,
    string DoctorName,
    decimal? Crown,
    decimal? Abutment,
    decimal? Screw,
    decimal? Total,
    string CostKind,
    decimal? EarlierImplantFixture,
    decimal? EarlierAccessories,
    decimal? EarlierTarboosh,
    bool Revised);

/// <summary>
/// One page of «مصاريف الزراعة». Every total covers all filtered cases: the Crown / Abutment / Screw totals add up the cases entered with
/// those parts, and <c>WithoutBreakdownTotal</c> / <c>WithoutBreakdownCount</c> the earlier cases without them (earlier breakdown or total
/// only), so <c>Total</c> = Crown + Abutment + Screw + without-breakdown — nothing re-split or invented.
/// </summary>
public sealed record ImplantExpenseSheetDto(
    DateOnly From,
    DateOnly To,
    Guid? DoctorId,
    string? Query,
    IReadOnlyList<ImplantExpenseRow> Rows,
    int Page,
    int PageSize,
    int TotalCount,
    decimal CrownTotal,
    decimal AbutmentTotal,
    decimal ScrewTotal,
    decimal WithoutBreakdownTotal,
    int WithoutBreakdownCount,
    decimal Total,
    int WithoutExpense,
    IReadOnlyList<SheetDoctorOption> Doctors);

/// <summary>
/// The two internal-cost sheets, read-only, derived on every read from the records that own each fact (nothing is copied or posted):
/// <c>clinical.treatment_cases</c> (date, Doctor, procedure, material), <c>patients.patients</c> and the newest
/// <c>finance.fixed_lab_revisions</c> row of the case (Doctor's entry or the Manager's revision). An internal cost is not a payment and
/// never an operating expense: it is not on the Daily Sheet's «مجموع المصروفات» and creates no ledger row.
/// </summary>
internal sealed class LabExpenseSheets(ReportDb db, ReportQueries queries, IClinicSettings settings, IClock clock)
{
    private const int MaxRangeDays = 400;
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;

    private static readonly string[] ProstheticCodes = ["FixedProsthetics", "RemovableProsthetics"];
    private static readonly string[] ImplantCodes = ["Implant"];

    /// <summary>
    /// The filtered cases (@p0 clinic time zone, @p1..@p2 clinic dates, @p3 procedure codes, @p4 Doctor or null, @p5 escaped ILIKE pattern
    /// on the patient's name / code or null), each with its newest Fixed Lab revision.
    /// </summary>
    private const string FilteredCases = """
        cases AS (
            SELECT c.id, c.started_at, (c.started_at AT TIME ZONE @p0)::date AS day, p.id AS patient_id, p.patient_code, p.full_name AS patient_name,
                   d.id AS doctor_id, d.full_name AS doctor_name, t.code, t.name AS procedure_name,
                   c.details ->> 'material' AS material, c.details ->> 'type' AS kind,
                   r.amount, r.revision_number, r.crown_part_amount, r.abutment_part_amount, r.screw_part_amount,
                   r.implant_fixture_amount, r.accessories_amount, r.abutment_amount
              FROM clinical.treatment_cases c
              JOIN clinical.procedure_types t ON t.id = c.procedure_type_id
              JOIN patients.patients p ON p.id = c.patient_id
              JOIN staff.doctors d ON d.id = c.started_by_doctor_id
              LEFT JOIN finance.fixed_lab_expenses f ON f.treatment_case_id = c.id
              LEFT JOIN LATERAL (
                    SELECT x.amount, x.revision_number, x.crown_part_amount, x.abutment_part_amount, x.screw_part_amount,
                           x.implant_fixture_amount, x.accessories_amount, x.abutment_amount
                      FROM finance.fixed_lab_revisions x WHERE x.fixed_lab_expense_id = f.id
                     ORDER BY x.revision_number DESC LIMIT 1) r ON true
             WHERE t.code = ANY(@p3) AND c.status IN ('Active', 'Completed')
               AND (c.started_at AT TIME ZONE @p0)::date BETWEEN @p1 AND @p2
               AND (@p4::uuid IS NULL OR c.started_by_doctor_id = @p4::uuid)
               AND (@p5::text IS NULL OR p.full_name ILIKE @p5::text ESCAPE '\' OR p.patient_code ILIKE @p5::text ESCAPE '\'))
        """;

    private const string PageSql = $"""
        WITH {FilteredCases}
        SELECT id, day, patient_id, patient_code, patient_name, doctor_id, doctor_name, code, procedure_name, material, kind,
               amount, revision_number, crown_part_amount, abutment_part_amount, screw_part_amount,
               implant_fixture_amount, accessories_amount, abutment_amount
          FROM cases
         ORDER BY started_at DESC, id
         LIMIT @p6 OFFSET @p7
        """;

    private const string TotalsSql = $"""
        WITH {FilteredCases}
        SELECT count(*)::int,
               coalesce(sum(amount), 0),
               count(*) FILTER (WHERE amount IS NULL)::int,
               coalesce(sum(crown_part_amount), 0),
               coalesce(sum(abutment_part_amount), 0),
               coalesce(sum(screw_part_amount), 0),
               coalesce(sum(amount) FILTER (WHERE amount IS NOT NULL AND crown_part_amount IS NULL), 0),
               count(*) FILTER (WHERE amount IS NOT NULL AND crown_part_amount IS NULL)::int
          FROM cases
        """;

    public async Task<LabExpenseSheetDto> ProstheticsAsync(SheetFilter filter, CancellationToken ct)
    {
        var q = await QueryAsync(filter, ProstheticCodes, ct);
        var rows = await db.QueryAsync(PageSql, r => new LabExpenseRow(r.GetGuid(0), r.Date(1), new DashboardPatientRef(r.GetGuid(2), r.GetString(3), r.GetString(4)),
                r.GetGuid(5), r.GetString(6), r.GetString(7), r.GetString(8), r.Text(9), r.Text(10), Opt(r, 11), Revised(r)),
            ct, q.PageArgs);
        var totals = await TotalsAsync(q, ct);
        return new LabExpenseSheetDto(q.From, q.To, filter.DoctorId, q.Search, rows, q.Page, q.PageSize, totals.Count, totals.Total, totals.WithoutExpense,
            await DoctorsAsync(ProstheticCodes, ct));
    }

    public async Task<ImplantExpenseSheetDto> ImplantsAsync(SheetFilter filter, CancellationToken ct)
    {
        var q = await QueryAsync(filter, ImplantCodes, ct);
        var rows = await db.QueryAsync(PageSql, r => new ImplantExpenseRow(r.GetGuid(0), r.Date(1), new DashboardPatientRef(r.GetGuid(2), r.GetString(3), r.GetString(4)),
                r.GetGuid(5), r.GetString(6), Opt(r, 13), Opt(r, 14), Opt(r, 15), Opt(r, 11), CostKind(r), Opt(r, 16), Opt(r, 17), Opt(r, 18), Revised(r)),
            ct, q.PageArgs);
        var totals = await TotalsAsync(q, ct);
        return new ImplantExpenseSheetDto(q.From, q.To, filter.DoctorId, q.Search, rows, q.Page, q.PageSize, totals.Count, totals.Crown, totals.Abutment,
            totals.Screw, totals.WithoutBreakdown, totals.WithoutBreakdownCount, totals.Total, totals.WithoutExpense, await DoctorsAsync(ImplantCodes, ct));
    }

    private static string CostKind(System.Data.Common.DbDataReader r) =>
        r.IsDBNull(11) ? "NotEntered" : !r.IsDBNull(13) ? "Parts" : !r.IsDBNull(16) ? "EarlierParts" : "TotalOnly";

    private static decimal? Opt(System.Data.Common.DbDataReader r, int i) => r.IsDBNull(i) ? null : r.GetDecimal(i);

    private static bool Revised(System.Data.Common.DbDataReader r) => !r.IsDBNull(12) && r.GetInt32(12) > 1;

    private sealed record Totals(int Count, decimal Total, int WithoutExpense, decimal Crown, decimal Abutment, decimal Screw, decimal WithoutBreakdown,
        int WithoutBreakdownCount);

    private Task<Totals> TotalsAsync(ResolvedFilter q, CancellationToken ct) =>
        db.SingleAsync(TotalsSql, r => new Totals(r.GetInt32(0), r.GetDecimal(1), r.GetInt32(2), r.GetDecimal(3), r.GetDecimal(4), r.GetDecimal(5),
            r.GetDecimal(6), r.GetInt32(7)), ct, q.FilterArgs);

    /// <summary>Every active Doctor, plus any deactivated Doctor who still has a case on this sheet.</summary>
    private async Task<IReadOnlyList<SheetDoctorOption>> DoctorsAsync(string[] codes, CancellationToken ct) =>
        await db.QueryAsync("""
            SELECT d.id, d.full_name, d.is_active
              FROM staff.doctors d
             WHERE d.is_active OR EXISTS (SELECT 1 FROM clinical.treatment_cases c JOIN clinical.procedure_types t ON t.id = c.procedure_type_id
                                           WHERE c.started_by_doctor_id = d.id AND t.code = ANY(@p0))
             ORDER BY d.is_active DESC, d.full_name, d.id
            """, r => new SheetDoctorOption(r.GetGuid(0), r.GetString(1), r.GetBoolean(2)), ct, new object?[] { codes });

    private sealed record ResolvedFilter(DateOnly From, DateOnly To, string? Search, int Page, int PageSize, object?[] FilterArgs, object?[] PageArgs);

    private async Task<ResolvedFilter> QueryAsync(SheetFilter filter, string[] codes, CancellationToken ct)
    {
        var (start, end) = await RangeAsync(filter.From, filter.To, ct);
        var page = filter.Page ?? 1;
        var pageSize = filter.PageSize ?? DefaultPageSize;
        if (page < 1)
        {
            throw AppException.Validation("page", FieldErrorCodes.OutOfRange);
        }

        if (pageSize is < 1 or > MaxPageSize)
        {
            throw AppException.Validation("pageSize", FieldErrorCodes.OutOfRange);
        }

        var search = string.IsNullOrWhiteSpace(filter.Q) ? null : filter.Q.Trim();
        if (search is { Length: > 100 })
        {
            throw AppException.Validation("q", FieldErrorCodes.TooLong);
        }

        var pattern = search is null ? null : "%" + LikePattern.Escape(search) + "%";
        object?[] args = [await queries.TimeZoneAsync(ct), start, end, codes, filter.DoctorId, pattern];
        return new ResolvedFilter(start, end, search, page, pageSize, args, [.. args, pageSize, (page - 1) * pageSize]);
    }

    /// <summary>Default: the current clinic month up to today. A range is at most 400 days and never reversed.</summary>
    private async Task<(DateOnly From, DateOnly To)> RangeAsync(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var today = await settings.GetClinicTodayAsync(clock.UtcNow, ct);
        var start = from ?? new DateOnly(today.Year, today.Month, 1);
        var end = to ?? (from is null ? today : start.AddMonths(1).AddDays(-1));
        if (end < start)
        {
            throw AppException.Validation("to", FieldErrorCodes.Invalid);
        }

        if (end.DayNumber - start.DayNumber > MaxRangeDays)
        {
            throw AppException.Validation("to", FieldErrorCodes.OutOfRange);
        }

        return (start, end);
    }
}

/// <summary>The sheets' query string: <c>from</c> / <c>to</c> (clinic dates), <c>doctorId</c>, <c>q</c> (patient name or code), <c>page</c>, <c>pageSize</c>.</summary>
public sealed record SheetFilter(DateOnly? From, DateOnly? To, Guid? DoctorId, string? Q, int? Page, int? PageSize);
