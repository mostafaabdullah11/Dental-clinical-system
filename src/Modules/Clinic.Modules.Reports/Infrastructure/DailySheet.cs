using Clinic.Modules.Clinical.Contracts;
using Clinic.Modules.Configuration.Contracts;
using Clinic.SharedKernel.Security;
using Clinic.SharedKernel.Time;

namespace Clinic.Modules.Reports.Infrastructure;

/// <summary>One treatment of a Visit as Reception may see it: the procedure name and, once the Visit is finalized, its patient price.</summary>
public sealed record DailySheetProcedure(string Name, decimal? Price);

/// <summary>
/// One row of the Daily Sheet (Owner decision 2026-11-13) — the columns of the clinic's sheet: الاسم, NUMBER, Cost, الإجراء, CASH,
/// INSTA / V.C, الكشف, DR, الباقي, السيلز. <c>Kind</c> = <c>Appointment</c> (a confirmed or attended appointment of the day),
/// <c>Visit</c> (a Visit started that day without an appointment) or <c>Collection</c> (a patient who only paid that day, for
/// earlier work). <c>Cost</c> is the patient-facing price of the Visit's treatments after discount — never an internal Lab /
/// Material cost — and stays null until the Visit is finalized. The row has no clinical detail, no Doctor share and no cost member.
/// </summary>
[ContactData]
public sealed record DailySheetRow(
    string Kind,
    Guid? AppointmentId,
    Guid? VisitId,
    DashboardPatientRef Patient,
    string? Phone,
    DateTimeOffset? StartAt,
    string? AppointmentStatus,
    DateTimeOffset? ArrivedAt,
    string? VisitStatus,
    string? DoctorName,
    IReadOnlyList<DailySheetProcedure> Procedures,
    decimal? Cost,
    decimal? Consultation,
    decimal Cash,
    decimal InstaPay,
    decimal Card,
    decimal? Remaining,
    decimal PatientOutstanding,
    string? SalesName,
    bool SalesIsOriginal);

/// <summary>
/// The day's money (Owner decision 2026-11-13, formulas confirmed by the Owner): <c>GrossCash</c> = cash collected that day,
/// <c>InstaPay</c> + <c>Card</c> = <c>Electronic</c> (INSTA / V.C), all net of the day's refunds and reversals;
/// <c>Expenses</c> = مجموع المصروفات of that date; <c>TotalIncome</c> = GrossCash + Electronic; <c>NetCash</c> = GrossCash − Expenses.
/// <c>RefundsAndReversals</c> is shown for information (it is already inside the collection figures).
/// </summary>
public sealed record DailySheetSummary(
    decimal GrossCash, decimal InstaPay, decimal Card, decimal Electronic, decimal Expenses, decimal TotalIncome, decimal NetCash,
    decimal RefundsAndReversals);

/// <summary>The day's appointments by where they stand; <c>Arrived</c> counts recorded arrivals (arrival is an event, not a status).</summary>
public sealed record DailySheetCounts(int Scheduled, int Confirmed, int Arrived, int InTreatment, int Completed, int NoShow, int Cancelled);

/// <summary>
/// One expense counted in the day's «مجموع المصروفات» (Owner decision 2026-11-21): category, description, amount and when it was recorded.
/// Operating cash expenses only — an internal Lab / Implant treatment cost is never an expense row.
/// </summary>
public sealed record DailySheetExpense(Guid Id, string Category, string Description, decimal Amount, DateTimeOffset RecordedAt);

public sealed record DailySheetDto(DateOnly Date, int Weekday, IReadOnlyList<DailySheetRow> Rows, DailySheetSummary Summary, DailySheetCounts Counts,
    IReadOnlyList<DailySheetExpense> Expenses);

public static class DailySheetRowKinds
{
    public const string Appointment = "Appointment";
    public const string Visit = "Visit";
    public const string Collection = "Collection";
}

/// <summary>
/// The Daily Sheet, derived on every read from the records that own each fact — nothing is typed into it and nothing is stored:
/// <list type="bullet">
/// <item>الاسم / NUMBER — <c>patients.patients</c>, <c>patients.patient_contacts.phone</c>.</item>
/// <item>DR — the appointment's (or the walk-in Visit's) Doctor, <c>staff.doctors</c>.</item>
/// <item>الإجراء — the Visit's committed treatment records (<c>clinical.treatment_records</c> → procedure name only).</item>
/// <item>Cost — Σ the Visit's Treatment charges (<c>finance.patient_charges.final_price</c> + adjustments): the patient price.</item>
/// <item>الكشف — the Visit's Consultation charge (final price + adjustments).</item>
/// <item>CASH / INSTA / V.C — <c>finance.payments</c> received from the patient on that date, by method, signed (a reversal or
/// refund of that date is negative). A patient with several rows on one day has the money on their first row only, so a payment is
/// never counted twice; a patient who only paid gets a <c>Collection</c> row.</item>
/// <item>الباقي — what is still unpaid on that Visit's charges now; <c>PatientOutstanding</c> is the patient's whole balance.</item>
/// <item>السيلز — the Lead's Original Sales Employee, otherwise the employee responsible for the patient (not a commission claim).</item>
/// </list>
/// Rows: an appointment enters the sheet of its date once it is Confirmed (or the patient arrived / a Visit started); a Rescheduled
/// appointment leaves it and appears under its new date; Cancelled and No Show stay as such, with no treatment.
/// </summary>
internal sealed class DailySheet(ReportDb db, ReportQueries queries, IClinicSettings settings, IClock clock)
{
    private const int RowLimit = 500;

    public async Task<DailySheetDto> ForAsync(DateOnly? date, CancellationToken ct)
    {
        var day = date ?? await settings.GetClinicTodayAsync(clock.UtcNow, ct);
        var tz = await queries.TimeZoneAsync(ct);

        var entries = await db.QueryAsync($"""
            SELECT 'Appointment', a.id, v.id, a.patient_id, a.doctor_id, a.start_at, a.status, ar.arrived_at, v.status
              FROM scheduling.appointments a
              LEFT JOIN scheduling.appointment_arrivals ar ON ar.appointment_id = a.id AND ar.voided_at IS NULL
              LEFT JOIN clinical.visits v ON v.appointment_id = a.id
             WHERE (a.start_at AT TIME ZONE @p0)::date = @p1 AND a.status <> 'Rescheduled'
               AND (a.status <> 'Scheduled' OR ar.id IS NOT NULL OR v.id IS NOT NULL)
            UNION ALL
            SELECT 'Visit', NULL, v.id, v.patient_id, v.doctor_id, v.started_at, NULL, NULL, v.status
              FROM clinical.visits v
             WHERE v.appointment_id IS NULL AND (v.started_at AT TIME ZONE @p0)::date = @p1
             ORDER BY 6, 2 NULLS LAST, 3 LIMIT {RowLimit}
            """, r => new Entry(r.GetString(0), r.OptGuid(1), r.OptGuid(2), r.GetGuid(3), r.GetGuid(4), r.GetFieldValue<DateTimeOffset>(5), r.Text(6),
            r.OptTime(7), r.Text(8)), ct, tz, day);

        var payments = (await db.QueryAsync("""
            SELECT patient_id, payment_method_code, kind, sum(amount)
              FROM finance.payments WHERE (paid_at AT TIME ZONE @p0)::date = @p1 GROUP BY 1, 2, 3
            """, r => (PatientId: r.GetGuid(0), Method: r.GetString(1), Kind: r.GetString(2), Amount: r.Money(3)), ct, tz, day));
        var paidBy = payments.GroupBy(p => p.PatientId).ToDictionary(g => g.Key, g => g.ToList());

        var visitIds = entries.Select(e => e.VisitId).OfType<Guid>().Distinct().ToArray();
        var patientIds = entries.Select(e => e.PatientId).Concat(paidBy.Keys).Distinct().ToArray();

        var procedures = (await db.QueryAsync("""
            SELECT r.visit_id, t.code, t.name,
                   (SELECT c.final_price + COALESCE((SELECT sum(a.amount_delta) FROM finance.charge_adjustments a WHERE a.charge_id = c.id), 0)
                      FROM finance.patient_charges c JOIN clinical.case_work_items w ON w.id = c.case_work_item_id
                     WHERE w.treatment_record_id = r.id AND c.charge_kind = 'Treatment' LIMIT 1)
              FROM clinical.treatment_records r
              JOIN clinical.treatment_cases tc ON tc.id = r.treatment_case_id
              JOIN clinical.procedure_types t ON t.id = tc.procedure_type_id
             WHERE r.visit_id = ANY(@p0) ORDER BY r.created_at, r.id
            """, r => (VisitId: r.GetGuid(0), Procedure: new DailySheetProcedure(ProcedureDisplayNames.For(r.GetString(1), r.GetString(2)),
                r.IsDBNull(3) ? null : r.GetDecimal(3))), ct, visitIds))
            .GroupBy(p => p.VisitId).ToDictionary(g => g.Key, g => (IReadOnlyList<DailySheetProcedure>)g.Select(p => p.Procedure).ToList());

        var charges = (await db.QueryAsync("""
            WITH b AS (
              SELECT c.visit_id, c.charge_kind,
                     c.final_price + COALESCE((SELECT sum(a.amount_delta) FROM finance.charge_adjustments a WHERE a.charge_id = c.id
                                                AND a.adjustment_kind <> 'Settlement'), 0) AS billed,
                     COALESCE((SELECT -sum(a.amount_delta) FROM finance.charge_adjustments a WHERE a.charge_id = c.id
                                AND a.adjustment_kind = 'Settlement'), 0) AS settled,
                     COALESCE((SELECT sum(x.amount) FROM finance.payment_allocations x WHERE x.charge_id = c.id), 0) AS collected
                FROM finance.patient_charges c WHERE c.visit_id = ANY(@p0))
            SELECT visit_id, sum(billed) FILTER (WHERE charge_kind = 'Treatment'), sum(billed) FILTER (WHERE charge_kind = 'Consultation'),
                   sum(billed - settled - collected)
              FROM b GROUP BY visit_id
            """, r => (VisitId: r.GetGuid(0), Cost: r.IsDBNull(1) ? (decimal?)null : r.GetDecimal(1), Consultation: r.IsDBNull(2) ? (decimal?)null : r.GetDecimal(2),
            Remaining: r.Money(3)), ct, visitIds)).ToDictionary(c => c.VisitId);

        var outstanding = (await db.QueryAsync($"""
            WITH b AS ({Dashboards.ChargeOutstandingSql} WHERE c.patient_id = ANY(@p0))
            SELECT patient_id, sum(outstanding) FROM b GROUP BY patient_id
            """, r => (PatientId: r.GetGuid(0), Amount: r.Money(1)), ct, patientIds)).ToDictionary(o => o.PatientId, o => o.Amount);

        var people = (await db.QueryAsync("""
            SELECT p.id, p.patient_code, p.full_name, ct.phone, os.full_name, rs.full_name
              FROM patients.patients p
              LEFT JOIN patients.patient_contacts ct ON ct.patient_id = p.id
              LEFT JOIN staff.sales_employees os ON os.id = ct.original_sales_employee_id AND ct.patient_source = 'Lead'
              LEFT JOIN staff.sales_employees rs ON rs.id = ct.responsible_sales_employee_id
             WHERE p.id = ANY(@p0)
            """, r => new Person(r.GetGuid(0), r.GetString(1), r.GetString(2), r.Text(3), r.Text(4), r.Text(5)), ct, patientIds)).ToDictionary(p => p.Id);

        var doctors = (await db.QueryAsync("SELECT id, full_name FROM staff.doctors WHERE id = ANY(@p0)",
            r => (Id: r.GetGuid(0), Name: r.GetString(1)), ct, entries.Select(e => e.DoctorId).Distinct().ToArray())).ToDictionary(d => d.Id, d => d.Name);

        decimal Paid(Guid patientId, string method) =>
            paidBy.TryGetValue(patientId, out var list) ? list.Where(p => p.Method == method).Sum(p => p.Amount) : 0m;

        var rows = new List<DailySheetRow>();
        // A patient's money of the day is shown once: on their first row of the day.
        var moneyShown = new HashSet<Guid>();
        foreach (var e in entries)
        {
            if (!people.TryGetValue(e.PatientId, out var person))
            {
                continue;
            }

            var first = moneyShown.Add(e.PatientId);
            var charge = e.VisitId is { } visitId && charges.TryGetValue(visitId, out var c) ? c : default;
            rows.Add(new DailySheetRow(e.Kind, e.AppointmentId, e.VisitId, new DashboardPatientRef(person.Id, person.Code, person.Name), person.Phone,
                e.At, e.AppointmentStatus, e.ArrivedAt, e.VisitStatus, doctors.GetValueOrDefault(e.DoctorId),
                e.VisitId is { } v && procedures.TryGetValue(v, out var list) ? list : [],
                charge.Cost, charge.Consultation,
                first ? Paid(e.PatientId, "Cash") : 0m, first ? Paid(e.PatientId, "InstaPay") : 0m, first ? Paid(e.PatientId, "Visa") : 0m,
                e.VisitId is { } id && charges.ContainsKey(id) ? charge.Remaining : null, outstanding.GetValueOrDefault(e.PatientId),
                person.OriginalSales ?? person.ResponsibleSales, person.OriginalSales is not null));
        }

        // Patients who only paid that day (an earlier balance, an installment, an advance): their money still belongs to the day.
        foreach (var patientId in paidBy.Keys.Where(id => !moneyShown.Contains(id)).OrderBy(id => people.GetValueOrDefault(id)?.Name, StringComparer.Ordinal))
        {
            if (!people.TryGetValue(patientId, out var person))
            {
                continue;
            }

            rows.Add(new DailySheetRow(DailySheetRowKinds.Collection, null, null, new DashboardPatientRef(person.Id, person.Code, person.Name), person.Phone,
                null, null, null, null, null, [], null, null, Paid(patientId, "Cash"), Paid(patientId, "InstaPay"), Paid(patientId, "Visa"), null,
                outstanding.GetValueOrDefault(patientId), person.OriginalSales ?? person.ResponsibleSales, person.OriginalSales is not null));
        }

        var cash = payments.Where(p => p.Method == "Cash").Sum(p => p.Amount);
        var insta = payments.Where(p => p.Method == "InstaPay").Sum(p => p.Amount);
        var card = payments.Where(p => p.Method == "Visa").Sum(p => p.Amount);
        // The day's expense rows and their total come from one read, so the list always adds up to «مجموع المصروفات».
        var expenseRows = await db.QueryAsync("""
            SELECT e.id, c.name, e.description, e.amount, e.created_at
              FROM expenses.clinic_expenses e JOIN expenses.expense_categories c ON c.id = e.category_id
             WHERE e.expense_date = @p0 ORDER BY e.created_at, e.id
            """, r => new DailySheetExpense(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetDecimal(3), r.GetFieldValue<DateTimeOffset>(4)), ct, day);
        var expenses = expenseRows.Sum(e => e.Amount);
        var summary = new DailySheetSummary(cash, insta, card, insta + card, expenses, cash + insta + card, cash - expenses,
            payments.Where(p => p.Kind != "Receipt").Sum(p => p.Amount));

        var statuses = await db.QueryAsync("""
            SELECT a.status, count(*),
                   count(*) FILTER (WHERE EXISTS (SELECT 1 FROM scheduling.appointment_arrivals x WHERE x.appointment_id = a.id AND x.voided_at IS NULL))
              FROM scheduling.appointments a WHERE (a.start_at AT TIME ZONE @p0)::date = @p1 GROUP BY a.status
            """, r => (Status: r.GetString(0), Count: (int)r.GetInt64(1), Arrived: (int)r.GetInt64(2)), ct, tz, day);
        int Count(string status) => statuses.Where(s => s.Status == status).Sum(s => s.Count);
        var counts = new DailySheetCounts(Count("Scheduled"), Count("Confirmed"), statuses.Sum(s => s.Arrived), Count("InTreatment"), Count("Completed"),
            Count("NoShow"), Count("Cancelled"));

        return new DailySheetDto(day, (int)day.DayOfWeek, rows, summary, counts, expenseRows);
    }

    private sealed record Entry(string Kind, Guid? AppointmentId, Guid? VisitId, Guid PatientId, Guid DoctorId, DateTimeOffset At, string? AppointmentStatus,
        DateTimeOffset? ArrivedAt, string? VisitStatus);

    private sealed record Person(Guid Id, string Code, string Name, string? Phone, string? OriginalSales, string? ResponsibleSales);
}
