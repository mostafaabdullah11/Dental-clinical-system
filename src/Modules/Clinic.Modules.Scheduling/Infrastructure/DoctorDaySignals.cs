using System.Collections.Concurrent;

namespace Clinic.Modules.Scheduling.Infrastructure;

/// <summary>
/// In-process wake-up for open Doctor streams (arrival recorded / voided). A stream also re-checks its fingerprint every few
/// seconds, so a change committed by another API instance or another module (Visit start / finalize) is never missed.
/// </summary>
internal sealed class DoctorDaySignals
{
    private readonly ConcurrentDictionary<Guid, TaskCompletionSource> waiters = new();

    public void Notify(Guid doctorId)
    {
        if (waiters.TryRemove(doctorId, out var waiter))
        {
            waiter.TrySetResult();
        }
    }

    public Task NextAsync(Guid doctorId) =>
        waiters.GetOrAdd(doctorId, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
}
