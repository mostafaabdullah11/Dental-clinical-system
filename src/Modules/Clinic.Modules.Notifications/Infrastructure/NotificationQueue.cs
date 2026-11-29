using Clinic.Modules.Notifications.Contracts;
using Clinic.SharedKernel.Security;
using Clinic.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Modules.Notifications.Infrastructure;

/// <summary>
/// Inserts one Pending notification with ON CONFLICT (dedupe_key) DO NOTHING (API B5). Uses the current DbContext
/// connection, so an open transaction (event-driven sources) includes the insert; a rolled-back source leaves none.
/// </summary>
internal sealed class NotificationQueue(DbContext db, IClock clock) : INotificationQueue
{
    public async Task<bool> EnqueueAsync(NotificationRequest request, CancellationToken cancellationToken)
    {
        if (!NotificationTypes.All.Contains(request.NotificationType))
        {
            throw new ArgumentException("Unknown notification type.", nameof(request));
        }

        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO notifications.notifications
                (id, notification_type, recipient_user_id, recipient_role, patient_id, related_entity_type, related_entity_id,
                 dedupe_key, scheduled_for, status, retry_count, created_at)
            VALUES
                ({Guid.CreateVersion7()}, {request.NotificationType}, {request.RecipientUserId}, {request.RecipientRole},
                 {request.PatientId}, {request.RelatedEntityType}, {request.RelatedEntityId}, {request.DedupeKey},
                 {request.ScheduledFor}, {NotificationStatuses.Pending}, 0, {clock.UtcNow})
            ON CONFLICT (dedupe_key) DO NOTHING
            """, cancellationToken);
        return inserted == 1;
    }

    public Task<int> CancelPendingAsync(string relatedEntityType, Guid relatedEntityId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE notifications.notifications SET status = {NotificationStatuses.Cancelled}
            WHERE related_entity_type = {relatedEntityType} AND related_entity_id = {relatedEntityId}
              AND status = {NotificationStatuses.Pending}
            """, cancellationToken);
}

/// <summary>
/// Immediate in-app delivery of operational events (Owner decision 2026-11-13): one Sent row per recipient with
/// ON CONFLICT (dedupe_key) DO NOTHING, on the current DbContext connection — so the caller's open transaction includes it and a
/// rolled-back change leaves no notification. The row is ids only; nothing of the event's content is stored.
/// </summary>
internal sealed class NotificationPublisher(DbContext db, IClock clock) : INotificationPublisher
{
    /// <summary>The recipient role of an operational event: they are addressed to Sales / Reception users only.</summary>
    private const string RecipientRole = Roles.SalesReception;

    public async Task<int> PublishAsync(OperationalEvent operationalEvent, IEnumerable<Guid> recipientUserIds, CancellationToken cancellationToken)
    {
        if (!NotificationTypes.All.Contains(operationalEvent.NotificationType))
        {
            throw new ArgumentException("Unknown notification type.", nameof(operationalEvent));
        }

        var now = clock.UtcNow;
        var inserted = 0;
        foreach (var recipient in recipientUserIds.Distinct())
        {
            var key = $"{operationalEvent.NotificationType}:{operationalEvent.RelatedEntityId:N}:{operationalEvent.Occurrence}:{recipient:N}";
            inserted += await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO notifications.notifications
                    (id, notification_type, recipient_user_id, recipient_role, patient_id, related_entity_type, related_entity_id,
                     dedupe_key, scheduled_for, sent_at, status, retry_count, created_at)
                VALUES
                    ({Guid.CreateVersion7()}, {operationalEvent.NotificationType}, {recipient}, {RecipientRole}, {operationalEvent.PatientId},
                     {operationalEvent.RelatedEntityType}, {operationalEvent.RelatedEntityId}, {key}, {now}, {now}, {NotificationStatuses.Sent}, 0, {now})
                ON CONFLICT (dedupe_key) DO NOTHING
                """, cancellationToken);
        }

        return inserted;
    }
}
