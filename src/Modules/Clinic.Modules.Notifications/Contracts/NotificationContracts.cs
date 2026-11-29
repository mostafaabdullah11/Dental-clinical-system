namespace Clinic.Modules.Notifications.Contracts;

/// <summary>
/// The notification types. The first seven are the planned reminders of FR-NOTIF-001. Owner decision 2026-11-13 adds the operational
/// events Sales / Reception hears about as they happen (<see cref="Operational"/>): a Lead or patient assigned to them, a Lead moved
/// away, changed or converted by someone else, an appointment booked / rescheduled / cancelled by someone else, a Doctor's next
/// appointment, a Doctor's working-hours change and a finalized Visit that leaves a balance to collect. No other type exists.
/// </summary>
public static class NotificationTypes
{
    public const string AppointmentTomorrow = "AppointmentTomorrow";
    public const string ImplantFollowUpTomorrow = "ImplantFollowUpTomorrow";
    public const string OrthodonticInstallmentDueTomorrow = "OrthodonticInstallmentDueTomorrow";
    public const string NewDoctorReferral = "NewDoctorReferral";
    public const string OutstandingPaymentFollowUp = "OutstandingPaymentFollowUp";
    public const string PendingFollowUp = "PendingFollowUp";
    public const string FeedbackRequestPending = "FeedbackRequestPending";

    public const string LeadAssigned = "LeadAssigned";
    public const string LeadReassignedAway = "LeadReassignedAway";
    public const string LeadUpdated = "LeadUpdated";
    public const string LeadConverted = "LeadConverted";
    public const string PatientAssigned = "PatientAssigned";
    public const string AppointmentBooked = "AppointmentBooked";
    public const string AppointmentRescheduled = "AppointmentRescheduled";
    public const string AppointmentCancelled = "AppointmentCancelled";
    public const string DoctorNextAppointment = "DoctorNextAppointment";
    public const string DoctorScheduleChanged = "DoctorScheduleChanged";
    public const string PatientBalanceDue = "PatientBalanceDue";

    /// <summary>The operational events (Owner decision 2026-11-13), delivered in-app at once through <see cref="INotificationPublisher"/>.</summary>
    public static readonly IReadOnlyList<string> Operational =
    [
        LeadAssigned, LeadReassignedAway, LeadUpdated, LeadConverted, PatientAssigned, AppointmentBooked, AppointmentRescheduled,
        AppointmentCancelled, DoctorNextAppointment, DoctorScheduleChanged, PatientBalanceDue,
    ];

    public static readonly IReadOnlyList<string> All =
    [
        AppointmentTomorrow, ImplantFollowUpTomorrow, OrthodonticInstallmentDueTomorrow, NewDoctorReferral,
        OutstandingPaymentFollowUp, PendingFollowUp, FeedbackRequestPending, .. Operational,
    ];
}

/// <summary>Lifecycle (API B4): Pending → Sent / Cancelled; Failed → Pending via retry.</summary>
public static class NotificationStatuses
{
    public const string Pending = "Pending";
    public const string Sent = "Sent";
    public const string Failed = "Failed";
    public const string Cancelled = "Cancelled";
}

/// <summary>
/// One durable notification for one recipient user. The dedupe key follows API B5:
/// <c>{type}:{entity_id}:{clinic-local target date}:{recipient_user_id}</c>.
/// </summary>
public sealed record NotificationRequest(
    string NotificationType,
    Guid RecipientUserId,
    string RecipientRole,
    Guid? PatientId,
    string RelatedEntityType,
    Guid RelatedEntityId,
    DateOnly TargetDate,
    DateTimeOffset ScheduledFor)
{
    public string DedupeKey =>
        $"{NotificationType}:{RelatedEntityId:N}:{TargetDate:yyyy-MM-dd}:{RecipientUserId:N}";
}

/// <summary>
/// Durable, duplicate-safe enqueue (API B2 / B5): the insert uses ON CONFLICT (dedupe_key) DO NOTHING and runs in
/// the caller's transaction when one is open. An enqueued row is Pending until the J4 dispatcher delivers it in-app.
/// </summary>
public interface INotificationQueue
{
    /// <summary>Returns true when a new row was inserted, false when the dedupe key already existed.</summary>
    Task<bool> EnqueueAsync(NotificationRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Cancels the still-Pending notifications of a source entity (for example the reminder of a rescheduled
    /// appointment, FR-SCH-007). Sent rows are never changed. Runs in the caller's transaction.
    /// </summary>
    Task<int> CancelPendingAsync(string relatedEntityType, Guid relatedEntityId, CancellationToken cancellationToken);
}

/// <summary>
/// An event that just happened, told to the Sales / Reception users it concerns (Owner decision 2026-11-13). The row holds ids only —
/// never a name, a phone, a clinical value, a cost or a payroll figure — and the inbox renders it under the reader's own permissions.
/// </summary>
/// <param name="Occurrence">
/// What makes this occurrence unique for one entity (for example a date, or the time of a change): the same type, entity and
/// occurrence is stored once per recipient, so a retried request or a repeated save never notifies twice.
/// </param>
public sealed record OperationalEvent(string NotificationType, Guid? PatientId, string RelatedEntityType, Guid RelatedEntityId, string Occurrence);

/// <summary>
/// Immediate in-app delivery of an <see cref="OperationalEvent"/>: one Sent row per recipient, written in the caller's transaction (a
/// rolled-back change leaves no notification) and duplicate-safe through the dedupe key. Online recipients see it within seconds on
/// their live inbox stream; offline recipients find it at their next sign-in. No Worker is involved.
/// </summary>
public interface INotificationPublisher
{
    /// <summary>Returns the number of recipients newly notified (a recipient already told about this occurrence is skipped).</summary>
    Task<int> PublishAsync(OperationalEvent operationalEvent, IEnumerable<Guid> recipientUserIds, CancellationToken cancellationToken);
}

/// <summary>The related-entity discriminators of notification sources.</summary>
public static class NotificationEntityTypes
{
    public const string Appointment = "Appointment";
    public const string FollowUp = "FollowUp";
    public const string Referral = "Referral";
    public const string FeedbackRequest = "FeedbackRequest";
    public const string OrthoInstallment = "OrthoInstallment";
    public const string Lead = "Lead";
    public const string Patient = "Patient";
    public const string Doctor = "Doctor";
    public const string Visit = "Visit";
}

/// <summary>
/// Port implemented by each source module: at dispatch time (J4) the source confirms the notification is still
/// meaningful (for example the appointment was not cancelled or rescheduled). Unknown types are treated as valid.
/// </summary>
public interface INotificationSourceValidator
{
    string RelatedEntityType { get; }

    Task<bool> IsStillValidAsync(Guid relatedEntityId, Guid recipientUserId, CancellationToken cancellationToken);
}

/// <summary>Port implemented by Staff: which of the given recipient users are still active (FR-NOTIF-002).</summary>
public interface INotificationRecipientDirectory
{
    Task<IReadOnlySet<Guid>> ActiveAsync(IEnumerable<Guid> userIds, CancellationToken cancellationToken);
}

public sealed record NotificationSubject(Guid PatientId, string PatientCode, string FullName);

/// <summary>
/// Port implemented by Patients for inbox rendering at display time: identity only (code and name), which every
/// inbox audience (Sales / Manager) may see. No contact or clinical value.
/// </summary>
public interface INotificationSubjectReader
{
    Task<IReadOnlyDictionary<Guid, NotificationSubject>> FindAsync(IEnumerable<Guid> patientIds, CancellationToken cancellationToken);
}

/// <summary>J4 dispatcher and J5 retry (FR-NOTIF-008). Each notification is processed in its own transaction.</summary>
public interface INotificationDispatcher
{
    /// <summary>Delivers due Pending rows in-app (Sent), or Cancels them when the recipient or source is no longer valid.</summary>
    Task<int> DispatchDueAsync(CancellationToken cancellationToken);

    /// <summary>Moves Failed rows back to Pending while their retry count is below the limit.</summary>
    Task<int> RetryFailedAsync(CancellationToken cancellationToken);
}

public static class NotificationLimits
{
    /// <summary>[DEFAULT] maximum delivery attempts before a row stays Failed (FR-NOTIF-008).</summary>
    public const int MaxRetries = 5;
}

/// <summary>Counts reported by J7 (API B6). Counts only: never names, ids or text.</summary>
public sealed record OperationsHealthCount(string Name, int Count);

/// <summary>Probe port defined by Notifications and implemented by source modules (e.g. Crm) for J7.</summary>
public interface IOperationsHealthProbe
{
    Task<IReadOnlyList<OperationsHealthCount>> GetCountsAsync(CancellationToken cancellationToken);
}
