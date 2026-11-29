namespace Clinic.Modules.Crm.Contracts;

/// <summary>
/// The 8 confirmed Lead statuses (FR-CRM-001). No other status exists. Open / closed is seed data of the
/// crm.lead_statuses catalogue (DATABASE_DESIGN.md §12, §23; Owner decision 2026-10-23: closed = Converted, Not Interested).
/// </summary>
public static class LeadStatuses
{
    public const string New = "New";
    public const string Contacted = "Contacted";
    public const string Interested = "Interested";
    public const string CallLater = "CallLater";
    public const string NoAnswer = "NoAnswer";
    public const string NotInterested = "NotInterested";
    public const string Booked = "Booked";
    public const string Converted = "Converted";

    public static readonly IReadOnlyList<string> All = [New, Contacted, Interested, CallLater, NoAnswer, NotInterested, Booked, Converted];
}

/// <summary>
/// The outcome of one contact with a Lead (Owner decision 2026-11-13): مهتم, مهتم وحجز, لم يرد, تم إرسال واتساب, غير مهتم. It is what
/// happened in a call or message — kept apart from the Lead's lifecycle status, which it only moves along the existing eight values
/// (<see cref="StatusAfter"/>). «مهتم وحجز» is recorded only against a real active appointment of the converted patient.
/// </summary>
public static class LeadContactOutcomes
{
    public const string Interested = "Interested";
    public const string InterestedBooked = "InterestedBooked";
    public const string NoAnswer = "NoAnswer";
    public const string WhatsAppSent = "WhatsAppSent";
    public const string NotInterested = "NotInterested";

    public static readonly IReadOnlyList<string> All = [Interested, InterestedBooked, NoAnswer, WhatsAppSent, NotInterested];

    /// <summary>
    /// The lifecycle status a contact leaves the Lead in. A converted Lead stays Converted whatever is recorded afterwards; «مهتم وحجز»
    /// is only ever recorded on a converted Lead, so it never needs a status of its own.
    /// </summary>
    public static string StatusAfter(string outcome, string current) => current == LeadStatuses.Converted
        ? current
        : outcome switch
        {
            Interested => LeadStatuses.Interested,
            NoAnswer => LeadStatuses.NoAnswer,
            WhatsAppSent => LeadStatuses.Contacted,
            NotInterested => LeadStatuses.NotInterested,
            _ => current,
        };
}

/// <summary>
/// The 4 frozen Follow-Up statuses (Q-CRM-1): open = New, Contacted, NoResponse; closed = FollowedUp.
/// Arabic: جديد, تم التواصل, لم يرد, تمت المتابعة.
/// </summary>
public static class FollowUpStatuses
{
    public const string New = "New";
    public const string Contacted = "Contacted";
    public const string NoResponse = "NoResponse";
    public const string FollowedUp = "FollowedUp";

    public static readonly IReadOnlyList<string> All = [New, Contacted, NoResponse, FollowedUp];

    /// <summary>The single open predicate (status &lt;&gt; 'FollowedUp').</summary>
    public static bool IsOpen(string status) => status != FollowedUp;
}

/// <summary>The 6 confirmed Follow-Up sources (FR-CRM-005). No other source exists.</summary>
public static class FollowUpTypes
{
    public const string Lead = "Lead";
    public const string DoctorReferral = "DoctorReferral";
    public const string ImplantAppointment = "ImplantAppointment";
    public const string OrthoInstallment = "OrthoInstallment";
    public const string RemainingBalance = "RemainingBalance";
    public const string GeneralTreatmentFollowUp = "GeneralTreatmentFollowUp";

    public static readonly IReadOnlyList<string> All =
        [Lead, DoctorReferral, ImplantAppointment, OrthoInstallment, RemainingBalance, GeneralTreatmentFollowUp];
}

/// <summary>responsibility_history reasons (DATABASE_DESIGN.md §12). No other reason exists.</summary>
public static class ResponsibilityReasons
{
    public const string SalesDeactivated = "SalesDeactivated";
    public const string ManagerReassigned = "ManagerReassigned";
    public const string ManagerAssignedUnassigned = "ManagerAssignedUnassigned";
}

public static class ResponsibilityEntityTypes
{
    public const string Lead = "Lead";
    public const string FollowUp = "FollowUp";
}

/// <summary>
/// J3 follow-up due planner (API B6), owned by Crm. Enqueues one notification per open, due follow-up to its
/// active assigned owner; skips unassigned and inactive owners. Scheduling it in the Worker arrives with the jobs slice.
/// </summary>
public interface IFollowUpDuePlanner
{
    /// <summary>Returns the number of newly enqueued notifications (duplicates are skipped by the dedupe key).</summary>
    Task<int> RunAsync(CancellationToken cancellationToken);
}

public static class ReferralTypes
{
    public const string Surgery = "Surgery";
    public const string Implant = "Implant";
    public const string Orthodontics = "Orthodontics";
    public const string Prosthetics = "Prosthetics";
    public const string Other = "Other";

    public static readonly IReadOnlyList<string> All = [Surgery, Implant, Orthodontics, Prosthetics, Other];
}

/// <summary>Referral progress statuses (FR-REF-004), distinct from the four Follow-Up statuses.</summary>
public static class ReferralStatuses
{
    public const string New = "New";
    public const string Contacted = "Contacted";
    public const string Booked = "Booked";
    public const string Completed = "Completed";
    public const string Lost = "Lost";

    public static readonly IReadOnlyList<string> All = [New, Contacted, Booked, Completed, Lost];
}
