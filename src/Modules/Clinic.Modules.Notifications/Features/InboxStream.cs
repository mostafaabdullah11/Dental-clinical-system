using System.Text.Json;
using Clinic.Modules.Notifications.Contracts;
using Clinic.Modules.Notifications.Domain;
using Clinic.SharedKernel.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Clinic.Modules.Notifications.Features;

/// <summary>The reader's inbox at a glance: how many are unread and the newest delivered notification (ids and type only).</summary>
public sealed record InboxLiveDto(int Unread, Guid? LatestId, string? LatestType, DateTimeOffset? LatestAt);

/// <summary>
/// <c>GET /api/me/notifications/stream</c> (text/event-stream, Owner decision 2026-11-13): the reader's <see cref="InboxLiveDto"/> on
/// connect and whenever it changes, so the unread badge and the open page update without a refresh. The stream re-reads a cheap
/// per-user figure every two seconds (it therefore works across API instances and only ever sees committed rows). Like the Doctor's
/// live day it never renews the sliding session and ends at the session's expiry, or after a few minutes, so the browser reconnects
/// through authentication and authorization again. It carries no notification content: the page loads that under its own permission.
/// </summary>
internal static class InboxStream
{
    private static readonly TimeSpan Recheck = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(15);

    public static async Task RunAsync(HttpContext http, ICurrentActor actor, DbContext db, IOptions<JsonOptions> json, IConfiguration configuration)
    {
        var maxLifetime = TimeSpan.FromSeconds(configuration.GetValue("Notifications:LiveStreamSeconds", 300));
        // Wall-clock time for the connection itself (the rows carry the application clock).
        var time = TimeProvider.System;
        var ct = http.RequestAborted;
        var deadline = time.GetUtcNow() + maxLifetime;
        if (http.Features.Get<IAuthenticateResultFeature>()?.AuthenticateResult?.Properties?.ExpiresUtc is { } expires && expires < deadline)
        {
            deadline = expires;
        }

        var response = http.Response;
        response.ContentType = "text/event-stream";
        response.Headers["X-Accel-Buffering"] = "no";
        http.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        await response.WriteAsync("retry: 2000\n\n", ct);
        await response.Body.FlushAsync(ct);

        InboxLiveDto? last = null;
        var lastWrite = time.GetUtcNow();
        try
        {
            while (!ct.IsCancellationRequested && time.GetUtcNow() < deadline)
            {
                var current = await SnapshotAsync(db, actor.UserId, ct);
                if (current != last)
                {
                    await response.WriteAsync($"event: inbox\ndata: {JsonSerializer.Serialize(current, json.Value.SerializerOptions)}\n\n", ct);
                    await response.Body.FlushAsync(ct);
                    last = current;
                    lastWrite = time.GetUtcNow();
                }
                else if (time.GetUtcNow() - lastWrite >= Heartbeat)
                {
                    await response.WriteAsync(": keep-alive\n\n", ct);
                    await response.Body.FlushAsync(ct);
                    lastWrite = time.GetUtcNow();
                }

                await Task.Delay(Recheck, time, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The browser closed the page or navigated away.
        }
    }

    public static async Task<InboxLiveDto> SnapshotAsync(DbContext db, Guid? userId, CancellationToken ct)
    {
        var mine = db.Set<Notification>().AsNoTracking().Where(n => n.RecipientUserId == userId && n.Status == NotificationStatuses.Sent);
        var unread = await mine.CountAsync(n => n.ReadAt == null, ct);
        var latest = await mine.OrderByDescending(n => n.SentAt).ThenByDescending(n => n.Id)
            .Select(n => new { n.Id, n.NotificationType, n.SentAt }).FirstOrDefaultAsync(ct);
        return new InboxLiveDto(unread, latest?.Id, latest?.NotificationType, latest?.SentAt);
    }
}
