using Clinic.Modules.Configuration.Contracts;

namespace Clinic.Modules.Reports.Infrastructure;

public sealed record ReportLine(string Key, string Label, decimal Amount);

public sealed record AmountByKey(string Key, string Label, decimal Amount);

public sealed record PayrollMonthNote(string Kind, Guid PayrollId, Guid PersonId, string PersonName, DateOnly PeriodStart, string Status);

/// <summary>FR-REPORT-002 / -003 / -004 / -005. Every figure is derived on read; nothing is stored.</summary>
public sealed record FinancialReportDto(
    DateOnly From, DateOnly To,
    IReadOnlyList<ReportLine> Revenue,
    IReadOnlyList<ReportLine> Compensation,
    IReadOnlyList<ReportLine> Expenses,
    decimal EstimatedOperatingResult,
    IReadOnlyList<ReportLine> Memo,
    IReadOnlyList<AmountByKey> CashByMethod,
    IReadOnlyList<DateOnly> IncludedPayrollMonths,
    IReadOnlyList<PayrollMonthNote> PayrollsNotYetFinalized);

/// <summary>FR-REPORT-006.</summary>
public sealed record FinanceSummaryDto(
    DateOnly From, DateOnly To, decimal Billed, decimal Collected, decimal Outstanding, IReadOnlyList<AmountByKey> CashByMethod,
    IReadOnlyList<AmountByKey> DiscountsBySetterRole, decimal ConsultationFeesCollected, decimal DoctorRecognizedShare, decimal PendingDoctorEntitlement,
    decimal LabTotal, decimal ClinicTreatmentRevenueShare, decimal ClinicGrossRevenue, decimal PatientCredit, decimal Refunds, decimal Reversals,
    decimal EstimatedOperatingResult);

public sealed record DoctorPerformanceRow(
    Guid DoctorId, string DoctorName, bool IsActive, int Charges, decimal Billed, decimal Collected, decimal Entitlement, decimal RecognizedShare,
    decimal PendingEntitlement, decimal LabAmount, decimal ClinicShare);

/// <summary>
/// <c>AwaitingArrival</c> (Owner decision 2026-11-13): money collected in the range from Lead-sourced patients who have not come to
/// the clinic yet — it earns no commission until they do.
/// </summary>
public sealed record SalesPerformanceRow(
    Guid? SalesEmployeeId, string Name, bool IsActive, decimal LeadSourcedCollected, decimal CommissionAccrued, decimal NotAccruedInactive,
    decimal AwaitingArrival = 0m);

/// <summary>
/// One Lead or Lead-sourced patient in the Manager's commission-eligibility audit (Owner decision 2026-11-13). <c>State</c>:
/// <c>LeadNeverArrived</c> (assigned / contacted / booked, never came), <c>ConfirmedNeverArrived</c> (an appointment was confirmed
/// or missed, never came), <c>ArrivedNoCollection</c> (came, nothing collected yet) or <c>ArrivedEligible</c> (came and paid: the
/// collected money earns commission under the unchanged rules). Direct / Walk-In patients earn none and appear as a total only.
/// </summary>
[Clinic.SharedKernel.Security.ContactData]
public sealed record CommissionEligibilityRow(
    string Kind, Guid Id, string? PatientCode, string? Name, string? Phone, string? SalesName, string State, DateTimeOffset? FirstPresenceAt, decimal Collected,
    Guid? SalesEmployeeId = null);

[Clinic.SharedKernel.Security.ContactData]
public sealed record CommissionEligibilityDto(
    IReadOnlyList<CommissionEligibilityRow> Rows, IReadOnlyList<CountByKey> ByState, int WalkInPatients, decimal WalkInCollected);

public static class CommissionEligibilityStates
{
    public const string LeadNeverArrived = "LeadNeverArrived";
    public const string ConfirmedNeverArrived = "ConfirmedNeverArrived";
    public const string ArrivedNoCollection = "ArrivedNoCollection";
    public const string ArrivedEligible = "ArrivedEligible";
}

public sealed record SalesPerformanceDto(DateOnly From, DateOnly To, IReadOnlyList<SalesPerformanceRow> Employees, decimal WalkInCollected, decimal WalkInCommission);

public sealed record OrthoReceivableRow(
    Guid CaseId, Guid PatientId, string PatientCode, string PatientName, decimal EffectiveTotal, decimal Collected, decimal Outstanding, decimal OverdueAmount,
    int OverdueCount, DateOnly? NextDueDate, decimal? NextDueAmount);

public sealed record ExpenseReportRow(Guid Id, DateOnly ExpenseDate, string Category, string Description, decimal Amount, string? PaymentMethodCode,
    string CreatedByRole);

public sealed record ExpenseReportDto(DateOnly From, DateOnly To, IReadOnlyList<ReportLine> ByCategory, decimal Total, IReadOnlyList<ExpenseReportRow> Rows);

public sealed record AttendanceReportRow(
    string PersonKind, Guid PersonId, string Name, DateOnly Month, int Present, int Late, int Absent, decimal ApprovedOvertimeHours, decimal ApprovedOvertimeAmount);

internal sealed record FinanceFigures(
    decimal BilledCharges, decimal Adjustments, decimal Discounts, decimal DiscountCorrections, decimal Collected, decimal Consultation, decimal GeneralLab,
    decimal FixedLab, decimal ClinicShare, decimal DoctorRecognized, decimal PendingFixed, decimal PendingAll, decimal PatientCredit, decimal Outstanding,
    decimal Refunds, decimal Reversals, decimal NotAccruedInactive, decimal LegacyCollected, decimal Settled)
{
    public decimal Billed => BilledCharges + Adjustments;

    /// <summary>O45: money collected on old-sheet opening balances has no Doctor or Lab part, so all of it is clinic revenue.</summary>
    public decimal ClinicGross => ClinicShare + Consultation + LegacyCollected;

    public decimal LabTotal => GeneralLab + FixedLab;
}

internal sealed record PayrollFigures(
    decimal SalesSalaries, decimal SalesCommissions, decimal SalesBonuses, decimal SalesDeductions, decimal AssistantBase, decimal AssistantOvertime,
    IReadOnlyList<DateOnly> Months, IReadOnlyList<PayrollMonthNote> NotFinalized)
{
    public decimal SalesCompensation => SalesSalaries + SalesCommissions + SalesBonuses - SalesDeductions;

    public decimal AssistantPayroll => AssistantBase + AssistantOvertime;
}

/// <summary>The SQL behind every report. Date ranges are clinic-local calendar dates, inclusive.</summary>
internal sealed class ReportQueries(ReportDb db, IClinicSettings settings)
{
    public static readonly IReadOnlyDictionary<string, string> MethodLabels = new Dictionary<string, string>
    {
        ["Cash"] = "نقدي", ["Visa"] = "فيزا", ["InstaPay"] = "إنستاباي",
    };

    public static readonly IReadOnlyDictionary<string, string> RoleLabels = new Dictionary<string, string>
    {
        ["DOCTOR"] = "الطبيب", ["SALES_RECEPTION"] = "المبيعات / الاستقبال", ["MANAGER"] = "المدير",
    };

    public Task<string> TimeZoneAsync(CancellationToken ct) => settings.GetClinicTimeZoneIdAsync(ct);

    private static string Local(string column) => $"({column} AT TIME ZONE @p0)::date";

    private static string InRange(string column) => $"{Local(column)} BETWEEN @p1 AND @p2";

    public async Task<FinanceFigures> FinanceAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var tz = await TimeZoneAsync(ct);
        var sql = $"""
            SELECT
              (SELECT COALESCE(sum(final_price), 0) FROM finance.patient_charges WHERE charge_kind <> 'LegacyBalance' AND {InRange("charged_at")}),
              (SELECT COALESCE(sum(amount_delta), 0) FROM finance.charge_adjustments WHERE adjustment_kind <> 'Settlement' AND {InRange("created_at")}),
              (SELECT COALESCE(sum(discount_amount), 0) FROM finance.patient_charges WHERE charge_kind <> 'LegacyBalance' AND {InRange("charged_at")}),
              (SELECT COALESCE(-sum(amount_delta), 0) FROM finance.charge_adjustments WHERE adjustment_kind = 'DiscountCorrection' AND {InRange("created_at")}),
              (SELECT COALESCE(sum(amount), 0) FROM finance.payment_allocations WHERE {InRange("allocated_at")}),
              (SELECT COALESCE(sum(a.amount), 0) FROM finance.payment_allocations a JOIN finance.patient_charges c ON c.id = a.charge_id
                 WHERE c.charge_kind = 'Consultation' AND {InRange("a.allocated_at")}),
              (SELECT COALESCE(sum(lab_amount), 0) FROM finance.revenue_distributions WHERE lab_model = 'General' AND {InRange("created_at")}),
              (SELECT COALESCE(sum(lab_amount), 0) FROM finance.revenue_distributions WHERE lab_model = 'Fixed' AND {InRange("created_at")}),
              (SELECT COALESCE(sum(clinic_share), 0) FROM finance.revenue_distributions WHERE {InRange("created_at")}),
              (SELECT COALESCE(sum(amount), 0) FROM finance.doctor_earnings WHERE {InRange("recognized_at")}),
              (SELECT COALESCE(sum(e.amount), 0) FROM finance.doctor_entitlements e JOIN finance.distribution_events ev ON ev.id = e.event_id
                 JOIN finance.patient_charges c ON c.id = e.charge_id WHERE c.lab_model = 'Fixed' AND {Local("ev.recognized_at")} <= @p2)
              - (SELECT COALESCE(sum(er.amount), 0) FROM finance.doctor_earnings er JOIN finance.payment_allocations a ON a.id = er.payment_allocation_id
                 JOIN finance.patient_charges c ON c.id = a.charge_id WHERE c.lab_model = 'Fixed' AND {Local("er.recognized_at")} <= @p2),
              (SELECT COALESCE(sum(e.amount), 0) FROM finance.doctor_entitlements e JOIN finance.distribution_events ev ON ev.id = e.event_id
                 WHERE {Local("ev.recognized_at")} <= @p2)
              - (SELECT COALESCE(sum(amount), 0) FROM finance.doctor_earnings WHERE {Local("recognized_at")} <= @p2),
              (SELECT COALESCE(sum(amount), 0) FROM finance.patient_credit_entries WHERE {Local("created_at")} <= @p2),
              (SELECT COALESCE(sum(final_price), 0) FROM finance.patient_charges WHERE {Local("charged_at")} <= @p2)
              + (SELECT COALESCE(sum(amount_delta), 0) FROM finance.charge_adjustments WHERE {Local("created_at")} <= @p2)
              - (SELECT COALESCE(sum(amount), 0) FROM finance.payment_allocations WHERE {Local("allocated_at")} <= @p2),
              (SELECT COALESCE(sum(amount), 0) FROM finance.payments WHERE kind = 'Refund' AND {InRange("paid_at")}),
              (SELECT COALESCE(sum(amount), 0) FROM finance.payments WHERE kind = 'Reversal' AND {InRange("paid_at")}),
              (SELECT COALESCE(sum(a.amount), 0) FROM finance.payment_allocations a
                 JOIN finance.patient_charges ch ON ch.id = a.charge_id AND ch.charge_kind = 'Consultation'
                 JOIN patients.patient_contacts pc ON pc.patient_id = a.patient_id
                 JOIN staff.sales_employees s ON s.id = pc.original_sales_employee_id
                 WHERE pc.patient_source = 'Lead' AND s.deactivated_at IS NOT NULL AND a.allocated_at >= s.deactivated_at AND {InRange("a.allocated_at")}),
              (SELECT COALESCE(sum(a.amount), 0) FROM finance.payment_allocations a JOIN finance.patient_charges c ON c.id = a.charge_id
                 WHERE c.charge_kind = 'LegacyBalance' AND {InRange("a.allocated_at")}),
              (SELECT COALESCE(-sum(amount_delta), 0) FROM finance.charge_adjustments WHERE adjustment_kind = 'Settlement' AND {InRange("created_at")})
            """;
        return await db.SingleAsync(sql, r => new FinanceFigures(r.Money(0), r.Money(1), r.Money(2), r.Money(3), r.Money(4), r.Money(5), r.Money(6),
            r.Money(7), r.Money(8), r.Money(9), r.Money(10), r.Money(11), r.Money(12), r.Money(13), r.Money(14), r.Money(15), r.Money(16), r.Money(17), r.Money(18)), ct, tz, from, to);
    }

    public async Task<List<AmountByKey>> CashByMethodAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        await db.QueryAsync($"SELECT payment_method_code, sum(amount) FROM finance.payments WHERE {InRange("paid_at")} GROUP BY 1 ORDER BY 1",
            r => new AmountByKey(r.GetString(0), MethodLabels.GetValueOrDefault(r.GetString(0)) ?? r.GetString(0), r.Money(1)), ct,
            await TimeZoneAsync(ct), from, to);

    public async Task<List<AmountByKey>> DiscountsByRoleAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        await db.QueryAsync(
            $"SELECT discount_set_by_role, sum(discount_amount) FROM finance.patient_charges WHERE discount_amount > 0 AND {InRange("charged_at")} GROUP BY 1 ORDER BY 1",
            r => new AmountByKey(r.GetString(0), RoleLabels.GetValueOrDefault(r.GetString(0)) ?? r.GetString(0), r.Money(1)), ct,
            await TimeZoneAsync(ct), from, to);

    /// <summary>FR-REPORT-005: a Sales / Assistant payroll month counts only when the range fully contains it; Finalized / Paid only.</summary>
    public async Task<PayrollFigures> PayrollAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        const string sql = """
            SELECT 'Sales', p.id, p.sales_employee_id, s.full_name, p.period_start, p.status,
                   p.base_salary_snapshot, p.commission_total, p.bonus_total, p.deductions_total, 0::numeric, 0::numeric
              FROM payroll.sales_payrolls p JOIN staff.sales_employees s ON s.id = p.sales_employee_id
             WHERE p.period_start >= @p0 AND p.period_end <= @p1
            UNION ALL
            SELECT 'Assistant', p.id, p.assistant_id, a.full_name, p.period_start, p.status,
                   0, 0, 0, 0, p.base_pay_amount, p.overtime_amount
              FROM payroll.assistant_payrolls p JOIN staff.assistants a ON a.id = p.assistant_id
             WHERE p.period_start >= @p0 AND p.period_end <= @p1
            """;
        var rows = await db.QueryAsync(sql, r => new
        {
            Kind = r.GetString(0), Id = r.GetGuid(1), PersonId = r.GetGuid(2), Name = r.GetString(3), Start = r.Date(4), Status = r.GetString(5),
            Salary = r.Money(6), Commission = r.Money(7), Bonus = r.Money(8), Deduction = r.Money(9), Base = r.Money(10), Overtime = r.Money(11),
        }, ct, from, to);
        var counted = rows.Where(r => r.Status != "Draft").ToList();
        var months = new List<DateOnly>();
        for (var m = new DateOnly(from.Year, from.Month, 1); m.AddMonths(1).AddDays(-1) <= to; m = m.AddMonths(1))
        {
            if (m >= from)
            {
                months.Add(m);
            }
        }

        return new PayrollFigures(counted.Sum(r => r.Salary), counted.Sum(r => r.Commission), counted.Sum(r => r.Bonus), counted.Sum(r => r.Deduction),
            counted.Sum(r => r.Base), counted.Sum(r => r.Overtime), months,
            rows.Where(r => r.Status == "Draft").Select(r => new PayrollMonthNote(r.Kind, r.Id, r.PersonId, r.Name, r.Start, r.Status)).ToList());
    }

    public async Task<List<ReportLine>> ExpensesByCategoryAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        await db.QueryAsync("""
            SELECT c.id, c.name, COALESCE(sum(e.amount), 0)
              FROM expenses.expense_categories c
              LEFT JOIN expenses.clinic_expenses e ON e.category_id = c.id AND e.expense_date BETWEEN @p0 AND @p1
             GROUP BY c.id, c.name, c.sort_order ORDER BY c.sort_order
            """, r => new ReportLine("expense:" + r.GetGuid(0), r.GetString(1), r.Money(2)), ct, from, to);

    public async Task<List<ExpenseReportRow>> ExpenseRowsAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        await db.QueryAsync("""
            SELECT e.id, e.expense_date, c.name, e.description, e.amount, e.payment_method_code, e.created_by_role
              FROM expenses.clinic_expenses e JOIN expenses.expense_categories c ON c.id = e.category_id
             WHERE e.expense_date BETWEEN @p0 AND @p1 ORDER BY e.expense_date, e.created_at
            """, r => new ExpenseReportRow(r.GetGuid(0), r.Date(1), r.GetString(2), r.GetString(3), r.Money(4), r.Text(5), r.GetString(6)), ct, from, to);

    public async Task<List<DoctorPerformanceRow>> DoctorPerformanceAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var sql = $"""
            SELECT d.id, d.full_name, d.is_active,
              (SELECT count(*) FROM finance.patient_charges c WHERE c.performing_doctor_id = d.id AND {InRange("c.charged_at")}),
              (SELECT COALESCE(sum(c.final_price), 0) FROM finance.patient_charges c WHERE c.performing_doctor_id = d.id AND {InRange("c.charged_at")}),
              (SELECT COALESCE(sum(a.amount), 0) FROM finance.payment_allocations a JOIN finance.patient_charges c ON c.id = a.charge_id
                 WHERE c.performing_doctor_id = d.id AND {InRange("a.allocated_at")}),
              (SELECT COALESCE(sum(e.amount), 0) FROM finance.doctor_entitlements e JOIN finance.distribution_events ev ON ev.id = e.event_id
                 WHERE e.doctor_id = d.id AND {InRange("ev.recognized_at")}),
              (SELECT COALESCE(sum(amount), 0) FROM finance.doctor_earnings WHERE doctor_id = d.id AND {InRange("recognized_at")}),
              (SELECT COALESCE(sum(amount), 0) FROM finance.doctor_entitlements WHERE doctor_id = d.id)
              - (SELECT COALESCE(sum(amount), 0) FROM finance.doctor_earnings WHERE doctor_id = d.id),
              (SELECT COALESCE(sum(r.lab_amount), 0) FROM finance.revenue_distributions r JOIN finance.patient_charges c ON c.id = r.charge_id
                 WHERE c.performing_doctor_id = d.id AND {InRange("r.created_at")}),
              (SELECT COALESCE(sum(r.clinic_share), 0) FROM finance.revenue_distributions r JOIN finance.patient_charges c ON c.id = r.charge_id
                 WHERE c.performing_doctor_id = d.id AND {InRange("r.created_at")})
            FROM staff.doctors d ORDER BY d.full_name
            """;
        return await db.QueryAsync(sql, r => new DoctorPerformanceRow(r.GetGuid(0), r.GetString(1), r.GetBoolean(2), (int)r.GetInt64(3), r.Money(4), r.Money(5),
            r.Money(6), r.Money(7), r.Money(8), r.Money(9), r.Money(10)), ct, await TimeZoneAsync(ct), from, to);
    }

    /// <summary>
    /// A patient's first genuine presence at the clinic (Owner decision 2026-11-13): the earliest recorded, non-voided Arrival or
    /// finalized Visit. The same rule as <c>IPatientPresenceSource</c>, which the payroll uses.
    /// </summary>
    private const string PresenceCte = """
        presence AS (
          SELECT x.patient_id, min(x.at) AS first_at FROM (
            SELECT ap.patient_id, ar.arrived_at AS at
              FROM scheduling.appointment_arrivals ar JOIN scheduling.appointments ap ON ap.id = ar.appointment_id
             WHERE ar.voided_at IS NULL
            UNION ALL
            SELECT v.patient_id, v.finalized_at FROM clinical.visits v WHERE v.status = 'Finalized' AND v.finalized_at IS NOT NULL) x
           GROUP BY x.patient_id)
        """;

    /// <summary>
    /// Owner decision O46 (2026-12-04): the commission base is the EXAMINATION FEE (Consultation charge) collected — never treatment money.
    /// FR-REPORT-007 / FR-COMM: commission on collected money (after discount) of Lead-sourced patients at the rate in force at the
    /// collection (a reversal uses the original collection's rate); Walk-In / Direct collections are shown with commission 0;
    /// collections after the employee's deactivation are "not accrued — inactive Sales". Owner decision 2026-11-13: commission is
    /// earned only once the patient has come to the clinic — at the collection, or at the first presence when the money came first —
    /// exactly as the payroll items; money of patients who have not come yet is shown as awaiting arrival.
    /// </summary>
    public async Task<SalesPerformanceDto> SalesPerformanceAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var tz = await TimeZoneAsync(ct);
        var sql = $"""
            WITH {PresenceCte},
            coll AS (
              SELECT a.amount, a.allocated_at, COALESCE(o.allocated_at, a.allocated_at) AS rate_at, pc.patient_source, pc.original_sales_employee_id,
                     pr.first_at, GREATEST(a.allocated_at, pr.first_at) AS earned_at
                FROM finance.payment_allocations a
                JOIN finance.patient_charges ch ON ch.id = a.charge_id AND ch.charge_kind = 'Consultation' -- O46: examination fee only
                LEFT JOIN finance.payment_allocations o ON o.id = a.reverses_allocation_id
                LEFT JOIN patients.patient_contacts pc ON pc.patient_id = a.patient_id
                LEFT JOIN presence pr ON pr.patient_id = a.patient_id
               WHERE {InRange("a.allocated_at")} OR {InRange("pr.first_at")})
            SELECT s.id, s.full_name, s.is_active,
              COALESCE(sum(c.amount) FILTER (WHERE c.patient_source = 'Lead' AND {InRange("c.allocated_at")}), 0),
              COALESCE(sum(round(c.amount * (SELECT r.commission_percentage FROM staff.sales_commission_rate_history r
                    WHERE r.sales_employee_id = s.id AND r.effective_from <= c.rate_at ORDER BY r.effective_from DESC LIMIT 1) / 100, 2))
                FILTER (WHERE c.patient_source = 'Lead' AND c.first_at IS NOT NULL AND {InRange("c.earned_at")}
                          AND (s.deactivated_at IS NULL OR c.earned_at < s.deactivated_at)), 0),
              COALESCE(sum(c.amount) FILTER (WHERE c.patient_source = 'Lead' AND c.first_at IS NOT NULL AND {InRange("c.earned_at")}
                          AND s.deactivated_at IS NOT NULL AND c.earned_at >= s.deactivated_at), 0),
              COALESCE(sum(c.amount) FILTER (WHERE c.patient_source = 'Lead' AND c.first_at IS NULL AND {InRange("c.allocated_at")}), 0)
            FROM staff.sales_employees s LEFT JOIN coll c ON c.original_sales_employee_id = s.id
            GROUP BY s.id, s.full_name, s.is_active ORDER BY s.full_name
            """;
        var rows = await db.QueryAsync(sql,
            r => new SalesPerformanceRow(r.GetGuid(0), r.GetString(1), r.GetBoolean(2), r.Money(3), r.Money(4), r.Money(5), r.Money(6)), ct, tz, from, to);
        var walkIn = await db.SingleAsync($"""
            SELECT COALESCE(sum(a.amount), 0) FROM finance.payment_allocations a
              JOIN finance.patient_charges ch ON ch.id = a.charge_id AND ch.charge_kind = 'Consultation'
              LEFT JOIN patients.patient_contacts pc ON pc.patient_id = a.patient_id
             WHERE COALESCE(pc.patient_source, 'WalkIn') = 'WalkIn' AND {InRange("a.allocated_at")}
            """, r => r.Money(0), ct, tz, from, to);
        return new SalesPerformanceDto(from, to, rows, walkIn, 0m);
    }

    /// <summary>
    /// The Manager's commission-eligibility audit (Owner decision 2026-11-13): every Lead not converted yet and every Lead-sourced
    /// patient with where they stand — never arrived, confirmed but never arrived, arrived with nothing collected, arrived and paid —
    /// plus the Direct / Walk-In total, which never earns commission. Read-only and derived: it explains eligibility, it pays nothing.
    /// </summary>
    public async Task<CommissionEligibilityDto> CommissionEligibilityAsync(CancellationToken ct, Guid? salesEmployeeId = null)
    {
        // Owner decision 2026-11-21: the Manager's finance view of ONE Sales employee reads the same audit, limited to that employee.
        var rows = await db.QueryAsync($"""
            WITH {PresenceCte}
            SELECT x.kind, x.id, x.patient_code, x.name, x.phone, s.full_name, x.state, x.first_at, x.collected, x.sales_id
              FROM (
                SELECT 'Patient' AS kind, p.id, p.patient_code, p.full_name AS name, pc.phone, pc.original_sales_employee_id AS sales_id,
                       CASE WHEN pr.first_at IS NOT NULL AND col.amount > 0 THEN 'ArrivedEligible'
                            WHEN pr.first_at IS NOT NULL THEN 'ArrivedNoCollection'
                            WHEN EXISTS (SELECT 1 FROM scheduling.appointments ap WHERE ap.patient_id = p.id AND ap.status IN ('Confirmed', 'NoShow'))
                              THEN 'ConfirmedNeverArrived'
                            ELSE 'LeadNeverArrived' END AS state,
                       pr.first_at, col.amount AS collected, p.created_at
                  FROM patients.patients p
                  JOIN patients.patient_contacts pc ON pc.patient_id = p.id AND pc.patient_source = 'Lead'
                  LEFT JOIN presence pr ON pr.patient_id = p.id
                  CROSS JOIN LATERAL (SELECT COALESCE(sum(a.amount), 0) AS amount FROM finance.payment_allocations a
                                      JOIN finance.patient_charges ch ON ch.id = a.charge_id AND ch.charge_kind = 'Consultation'
                                     WHERE a.patient_id = p.id) col
                UNION ALL
                SELECT 'Lead', l.id, NULL, l.name, l.phone, l.original_sales_employee_id, 'LeadNeverArrived', NULL, 0, l.created_at
                  FROM crm.leads l WHERE l.converted_patient_id IS NULL) x
              LEFT JOIN staff.sales_employees s ON s.id = x.sales_id
             WHERE @p0::uuid IS NULL OR x.sales_id = @p0::uuid
             ORDER BY CASE x.state WHEN 'ConfirmedNeverArrived' THEN 0 WHEN 'LeadNeverArrived' THEN 1 WHEN 'ArrivedNoCollection' THEN 2 ELSE 3 END,
                      x.created_at DESC, x.id
             LIMIT 500
            """, r => new CommissionEligibilityRow(r.GetString(0), r.GetGuid(1), r.Text(2), r.Text(3), r.Text(4), r.Text(5), r.GetString(6), r.OptTime(7),
            r.Money(8), r.OptGuid(9)), ct, salesEmployeeId);
        var byState = salesEmployeeId is not null
            ? rows.GroupBy(r => r.State).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => new CountByKey(g.Key, g.Count())).ToList()
            : await db.QueryAsync($"""
            WITH {PresenceCte}
            SELECT x.state, count(*) FROM (
                SELECT CASE WHEN pr.first_at IS NOT NULL AND EXISTS (SELECT 1 FROM finance.payment_allocations a
                                            JOIN finance.patient_charges ch ON ch.id = a.charge_id AND ch.charge_kind = 'Consultation'
                                           WHERE a.patient_id = p.id GROUP BY a.patient_id HAVING sum(a.amount) > 0)
                              THEN 'ArrivedEligible'
                            WHEN pr.first_at IS NOT NULL THEN 'ArrivedNoCollection'
                            WHEN EXISTS (SELECT 1 FROM scheduling.appointments ap WHERE ap.patient_id = p.id AND ap.status IN ('Confirmed', 'NoShow'))
                              THEN 'ConfirmedNeverArrived'
                            ELSE 'LeadNeverArrived' END AS state
                  FROM patients.patients p
                  JOIN patients.patient_contacts pc ON pc.patient_id = p.id AND pc.patient_source = 'Lead'
                  LEFT JOIN presence pr ON pr.patient_id = p.id
                UNION ALL
                SELECT 'LeadNeverArrived' FROM crm.leads l WHERE l.converted_patient_id IS NULL) x
             GROUP BY x.state ORDER BY x.state
            """, r => new CountByKey(r.GetString(0), (int)r.GetInt64(1)), ct);
        var walkIn = await db.SingleAsync("""
            SELECT (SELECT count(*) FROM patients.patient_contacts WHERE patient_source = 'WalkIn'),
                   (SELECT COALESCE(sum(a.amount), 0) FROM finance.payment_allocations a
                      JOIN finance.patient_charges ch ON ch.id = a.charge_id AND ch.charge_kind = 'Consultation'
                      LEFT JOIN patients.patient_contacts pc ON pc.patient_id = a.patient_id WHERE COALESCE(pc.patient_source, 'WalkIn') = 'WalkIn')
            """, r => (Count: (int)r.GetInt64(0), Collected: r.Money(1)), ct);
        return new CommissionEligibilityDto(rows, byState, walkIn.Count, walkIn.Collected);
    }

    public async Task<List<AttendanceReportRow>> AttendanceAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        await db.QueryAsync("""
            WITH att AS (
              SELECT CASE WHEN r.assistant_id IS NOT NULL THEN 'Assistant' ELSE 'Sales' END AS kind,
                     COALESCE(r.assistant_id, r.sales_employee_id) AS person_id, date_trunc('month', r.attendance_date)::date AS month,
                     count(*) FILTER (WHERE r.status = 'Present') AS present, count(*) FILTER (WHERE r.status = 'Late') AS late,
                     count(*) FILTER (WHERE r.status = 'Absent') AS absent
                FROM staff.attendance_records r WHERE r.attendance_date BETWEEN @p0 AND @p1 GROUP BY 1, 2, 3),
            ot AS (
              SELECT 'Assistant' AS kind, o.assistant_id AS person_id, date_trunc('month', o.work_date)::date AS month,
                     sum(o.approved_hours) AS hours, sum(o.amount) AS amount
                FROM staff.assistant_overtime_entries o WHERE o.voided_at IS NULL AND o.work_date BETWEEN @p0 AND @p1 GROUP BY 1, 2, 3)
            SELECT COALESCE(att.kind, ot.kind), COALESCE(att.person_id, ot.person_id),
                   COALESCE(a.full_name, s.full_name, ''), COALESCE(att.month, ot.month),
                   COALESCE(att.present, 0), COALESCE(att.late, 0), COALESCE(att.absent, 0), COALESCE(ot.hours, 0), COALESCE(ot.amount, 0)
              FROM att FULL JOIN ot ON ot.kind = att.kind AND ot.person_id = att.person_id AND ot.month = att.month
              LEFT JOIN staff.assistants a ON a.id = COALESCE(att.person_id, ot.person_id)
              LEFT JOIN staff.sales_employees s ON s.id = COALESCE(att.person_id, ot.person_id)
             ORDER BY 4, 1, 3
            """, r => new AttendanceReportRow(r.GetString(0), r.GetGuid(1), r.GetString(2), r.Date(3), (int)r.GetInt64(4), (int)r.GetInt64(5),
            (int)r.GetInt64(6), r.Money(7), r.Money(8)), ct, from, to);

    public async Task<Dictionary<Guid, (string Code, string Name)>> PatientNamesAsync(IEnumerable<Guid> ids, CancellationToken ct) =>
        (await db.QueryAsync("SELECT id, patient_code, full_name FROM patients.patients WHERE id = ANY(@p0)",
            r => (Id: r.GetGuid(0), Code: r.GetString(1), Name: r.GetString(2)), ct, ids.Distinct().ToArray()))
        .ToDictionary(x => x.Id, x => (x.Code, x.Name));
}
