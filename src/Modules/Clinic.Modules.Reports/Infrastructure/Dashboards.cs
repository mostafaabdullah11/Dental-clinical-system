using Clinic.Modules.Configuration.Contracts;
using Clinic.Modules.Orthodontics.Contracts;
using Clinic.Modules.Staff.Contracts;
using Clinic.SharedKernel.Errors;
using Clinic.SharedKernel.Time;

namespace Clinic.Modules.Reports.Infrastructure;

public sealed record CountByKey(string Key, int Count);

/// <summary>FR-REPORT-001: live figures for one clinic-local date. No Daily Closing, nothing sealed.</summary>
public sealed record ManagerDashboardDto(
    DateOnly Date, IReadOnlyList<CountByKey> AppointmentsByStatus, int ArrivalsRecorded, int VisitsFinalized, decimal BilledToday, decimal CollectedToday,
    IReadOnlyList<AmountByKey> CashByMethodToday, decimal ExpensesToday, int NewLeadsToday, int OpenFollowUps, int OverdueFollowUps, int UnassignedLeads,
    int UnassignedFollowUps, decimal OutstandingTotal, decimal PatientCreditTotal, decimal PendingDoctorEntitlement, int OverdueOrthoInstallments,
    int PatientsWithoutFeedback);

public sealed record DashboardPatientRef(Guid Id, string PatientCode, string FullName);

public sealed record DashboardAppointment(Guid Id, DateTimeOffset StartAt, int DurationMinutes, string Status, DashboardPatientRef Patient, string DoctorName,
    DateTimeOffset? ArrivedAt);

/// <summary>A new Lead of the signed-in employee; <c>Name</c> is null while the Lead is known by its phone only.</summary>
public sealed record DashboardLead(Guid Id, string? Name, string? Phone, DateTimeOffset CreatedAt);

public sealed record DashboardFollowUp(Guid Id, string FollowUpType, DateOnly DueDate, string Status, DashboardPatientRef? Patient, string? LeadName);

public sealed record DashboardReferral(Guid Id, DashboardPatientRef Patient, string ReferralType, DateTimeOffset CreatedAt);

public sealed record DashboardInstallment(Guid InstallmentId, Guid CaseId, DashboardPatientRef Patient, int InstallmentNumber, DateOnly DueDate, decimal Remaining);

public sealed record DashboardOutstanding(DashboardPatientRef Patient, decimal Outstanding);

/// <summary>
/// A patient with a finalized Visit and no recorded feedback yet: the Doctor and the time of the latest finalized Visit. <c>DoctorId</c>
/// (Owner decision 2026-11-15) preselects that Doctor when the feedback is recorded straight from the Sales home.
/// </summary>
public sealed record DashboardPatientWithoutFeedback(DashboardPatientRef Patient, string DoctorName, DateTimeOffset LastVisitAt, Guid DoctorId);

/// <summary>
/// FR-REPORT-009, as revised by the owner decisions of 2026-11-03: seven Sales dashboard items (the manual follow-ups item is gone and
/// the feedback item lists patients without recorded feedback). Arrivals appear only inside Today's Appointments (arrivedAt), never as
/// a status or a separate widget. No attendance, overtime, Doctor finance or Manager report data.
/// </summary>
public sealed record SalesDashboardDto(
    DateOnly Today,
    IReadOnlyList<DashboardAppointment> TodaysAppointments,
    IReadOnlyList<DashboardLead> NewLeads,
    IReadOnlyList<DashboardReferral> NewReferrals,
    IReadOnlyList<DashboardAppointment> TomorrowsAppointments,
    IReadOnlyList<DashboardInstallment> TomorrowsOrthoInstallments,
    IReadOnlyList<DashboardOutstanding> OutstandingBalances,
    IReadOnlyList<DashboardPatientWithoutFeedback> PatientsWithoutFeedback);

internal sealed class Dashboards(ReportDb db, ReportQueries queries, IClinicSettings settings, IClock clock, ICurrentStaff staff,
    IOrthoReceivables receivables)
{
    private const int ListLimit = 50;

    /// <summary>
    /// Outstanding per charge — final price + adjustments − allocations (the patient balance's figure); shared by the Sales dashboard
    /// and the «آخر المرضى» list so the two never disagree. Ends with its FROM clause, so a caller may append a WHERE.
    /// </summary>
    internal const string ChargeOutstandingSql = """
        SELECT c.patient_id, c.final_price + COALESCE((SELECT sum(a.amount_delta) FROM finance.charge_adjustments a WHERE a.charge_id = c.id), 0)
               - COALESCE((SELECT sum(x.amount) FROM finance.payment_allocations x WHERE x.charge_id = c.id), 0) AS outstanding
          FROM finance.patient_charges c
        """;

    public async Task<ManagerDashboardDto> ManagerAsync(DateOnly? date, CancellationToken ct)
    {
        var day = date ?? await settings.GetClinicTodayAsync(clock.UtcNow, ct);
        var tz = await queries.TimeZoneAsync(ct);
        var byStatus = await db.QueryAsync("""
            SELECT status, count(*) FROM scheduling.appointments WHERE (start_at AT TIME ZONE @p0)::date = @p1 GROUP BY 1 ORDER BY 1
            """, r => new CountByKey(r.GetString(0), (int)r.GetInt64(1)), ct, tz, day);
        var counters = await db.SingleAsync("""
            SELECT
              (SELECT count(*) FROM scheduling.appointment_arrivals WHERE voided_at IS NULL AND (arrived_at AT TIME ZONE @p0)::date = @p1),
              (SELECT count(*) FROM clinical.visits WHERE (finalized_at AT TIME ZONE @p0)::date = @p1),
              (SELECT COALESCE(sum(final_price), 0) FROM finance.patient_charges WHERE charge_kind <> 'LegacyBalance' AND (charged_at AT TIME ZONE @p0)::date = @p1)
              + (SELECT COALESCE(sum(amount_delta), 0) FROM finance.charge_adjustments WHERE adjustment_kind <> 'Settlement' AND (created_at AT TIME ZONE @p0)::date = @p1),
              (SELECT COALESCE(sum(amount), 0) FROM finance.payment_allocations WHERE (allocated_at AT TIME ZONE @p0)::date = @p1),
              (SELECT COALESCE(sum(amount), 0) FROM expenses.clinic_expenses WHERE expense_date = @p1),
              (SELECT count(*) FROM crm.leads WHERE (created_at AT TIME ZONE @p0)::date = @p1),
              (SELECT count(*) FROM crm.follow_ups WHERE status <> 'FollowedUp'),
              (SELECT count(*) FROM crm.follow_ups WHERE status <> 'FollowedUp' AND due_date < @p1),
              (SELECT count(*) FROM crm.leads l JOIN crm.lead_statuses s ON s.code = l.status WHERE s.is_open AND l.responsible_sales_employee_id IS NULL),
              (SELECT count(*) FROM crm.follow_ups WHERE status <> 'FollowedUp' AND assigned_sales_employee_id IS NULL),
              (SELECT COALESCE(sum(final_price), 0) FROM finance.patient_charges)
              + (SELECT COALESCE(sum(amount_delta), 0) FROM finance.charge_adjustments)
              - (SELECT COALESCE(sum(amount), 0) FROM finance.payment_allocations),
              (SELECT COALESCE(sum(amount), 0) FROM finance.patient_credit_entries),
              (SELECT COALESCE(sum(amount), 0) FROM finance.doctor_entitlements) - (SELECT COALESCE(sum(amount), 0) FROM finance.doctor_earnings),
              (SELECT count(DISTINCT f.patient_id) FROM feedback.feedback_requests f
                WHERE NOT EXISTS (SELECT 1 FROM feedback.feedback_entries e WHERE e.patient_id = f.patient_id))
            """, r => new
        {
            Arrivals = (int)r.GetInt64(0), Visits = (int)r.GetInt64(1), Billed = r.Money(2), Collected = r.Money(3), Expenses = r.Money(4),
            NewLeads = (int)r.GetInt64(5), OpenFollowUps = (int)r.GetInt64(6), Overdue = (int)r.GetInt64(7), UnassignedLeads = (int)r.GetInt64(8),
            UnassignedFollowUps = (int)r.GetInt64(9), Outstanding = r.Money(10), Credit = r.Money(11), Pending = r.Money(12), Feedback = (int)r.GetInt64(13),
        }, ct, tz, day);
        var overdueInstallments = (await receivables.ListAsync(day, ct)).Sum(x => x.OverdueCount);
        return new ManagerDashboardDto(day, byStatus, counters.Arrivals, counters.Visits, counters.Billed, counters.Collected,
            await queries.CashByMethodAsync(day, day, ct), counters.Expenses, counters.NewLeads, counters.OpenFollowUps, counters.Overdue,
            counters.UnassignedLeads, counters.UnassignedFollowUps, counters.Outstanding, counters.Credit, counters.Pending, overdueInstallments,
            counters.Feedback);
    }

    public async Task<SalesDashboardDto> SalesAsync(CancellationToken ct)
    {
        var me = await staff.SalesEmployeeIdAsync(ct) ?? throw AppException.NotFound();
        var today = await settings.GetClinicTodayAsync(clock.UtcNow, ct);
        var tomorrow = today.AddDays(1);
        var tz = await queries.TimeZoneAsync(ct);

        var leads = await db.QueryAsync($"""
            SELECT id, name, phone, created_at FROM crm.leads WHERE status = 'New' AND responsible_sales_employee_id = @p0 ORDER BY created_at DESC LIMIT {ListLimit}
            """, r => new DashboardLead(r.GetGuid(0), r.Text(1), r.Text(2), r.GetFieldValue<DateTimeOffset>(3)), ct, me);
        // «تحويلات جديدة» (Owner decision 2026-11-23): a referral still marked New whose patient has had no appointment booked since it
        // was written — any Doctor, any appointment created at or after the referral (the patient's own earlier booking, e.g. the Visit
        // in which it was written, never counts); a cancelled appointment is not a booking. Derived on every read: no status is written
        // and booking still changes no referral status.
        var referrals = await db.QueryAsync($"""
            SELECT f.id, p.id, p.patient_code, p.full_name, f.referral_type, f.created_at
              FROM crm.referrals f JOIN patients.patients p ON p.id = f.patient_id
             WHERE f.follow_up_status = 'New'
               AND NOT EXISTS (SELECT 1 FROM scheduling.appointments a
                                WHERE a.patient_id = f.patient_id AND a.created_at >= f.created_at AND a.status <> 'Cancelled')
             ORDER BY f.created_at DESC LIMIT {ListLimit}
            """, r => new DashboardReferral(r.GetGuid(0), new DashboardPatientRef(r.GetGuid(1), r.GetString(2), r.GetString(3)), r.GetString(4),
            r.GetFieldValue<DateTimeOffset>(5)), ct);
        var outstanding = await db.QueryAsync($"""
            WITH b AS ({ChargeOutstandingSql})
            SELECT p.id, p.patient_code, p.full_name, sum(b.outstanding)
              FROM b JOIN patients.patients p ON p.id = b.patient_id
             WHERE b.outstanding > 0 GROUP BY p.id, p.patient_code, p.full_name ORDER BY 4 DESC LIMIT {ListLimit}
            """, r => new DashboardOutstanding(new DashboardPatientRef(r.GetGuid(0), r.GetString(1), r.GetString(2)), r.Money(3)), ct);
        var feedback = await db.QueryAsync($"""
            SELECT x.patient_id, x.patient_code, x.full_name, x.doctor_name, x.created_at, x.doctor_id FROM (
              SELECT DISTINCT ON (f.patient_id) f.patient_id, p.patient_code, p.full_name, d.full_name AS doctor_name, f.created_at, f.doctor_id
                FROM feedback.feedback_requests f JOIN patients.patients p ON p.id = f.patient_id JOIN staff.doctors d ON d.id = f.doctor_id
               WHERE NOT EXISTS (SELECT 1 FROM feedback.feedback_entries e WHERE e.patient_id = f.patient_id)
               ORDER BY f.patient_id, f.created_at DESC) x
             ORDER BY x.created_at DESC, x.patient_code LIMIT {ListLimit}
            """, r => new DashboardPatientWithoutFeedback(new DashboardPatientRef(r.GetGuid(0), r.GetString(1), r.GetString(2)), r.GetString(3),
            r.GetFieldValue<DateTimeOffset>(4), r.GetGuid(5)), ct);

        var due = await receivables.DueOnAsync(tomorrow, ct);
        var names = await queries.PatientNamesAsync(due.Select(d => d.PatientId), ct);
        var installments = due.Select(d => new DashboardInstallment(d.InstallmentId, d.CaseId,
            new DashboardPatientRef(d.PatientId, names.GetValueOrDefault(d.PatientId).Code ?? "", names.GetValueOrDefault(d.PatientId).Name ?? ""),
            d.InstallmentNumber, d.DueDate, d.Remaining)).ToList();

        return new SalesDashboardDto(today, await AppointmentsAsync(tz, today, ct), leads, referrals, await AppointmentsAsync(tz, tomorrow, ct),
            installments, outstanding, feedback);
    }

    private Task<List<DashboardAppointment>> AppointmentsAsync(string tz, DateOnly day, CancellationToken ct) =>
        db.QueryAsync("""
            SELECT a.id, a.start_at, a.duration_minutes, a.status, p.id, p.patient_code, p.full_name, d.full_name,
                   (SELECT x.arrived_at FROM scheduling.appointment_arrivals x WHERE x.appointment_id = a.id AND x.voided_at IS NULL LIMIT 1)
              FROM scheduling.appointments a JOIN patients.patients p ON p.id = a.patient_id JOIN staff.doctors d ON d.id = a.doctor_id
             WHERE (a.start_at AT TIME ZONE @p0)::date = @p1 ORDER BY a.start_at
            """, r => new DashboardAppointment(r.GetGuid(0), r.GetFieldValue<DateTimeOffset>(1), r.GetInt32(2), r.GetString(3),
            new DashboardPatientRef(r.GetGuid(4), r.GetString(5), r.GetString(6)), r.GetString(7), r.OptTime(8)), ct, tz, day);
}
