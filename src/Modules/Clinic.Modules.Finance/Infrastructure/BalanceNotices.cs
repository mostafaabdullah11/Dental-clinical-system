using Clinic.Modules.Clinical.Contracts;
using Clinic.Modules.Finance.Domain;
using Clinic.Modules.Notifications.Contracts;
using Clinic.Modules.Patients.Contracts;
using Clinic.SharedKernel.Events;
using Clinic.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Modules.Finance.Infrastructure;

/// <summary>
/// Owner decision 2026-11-13: when a finalized Visit leaves money to collect, the patient's own Sales employee is told (in the
/// finalize transaction — a failed finalization notifies nobody). Registered after <see cref="EstablishChargesOnVisitFinalized"/>, so
/// the charges exist. A patient without an active Sales employee of their own notifies nobody: Reception sees the balance in the
/// Daily Sheet anyway. The row holds the Visit's id only — never an amount, a procedure or a cost.
/// </summary>
internal sealed class NotifyBalanceOnVisitFinalized(DbContext db, INotificationPublisher publisher, ISalesAudience audience, ICurrentActor actor)
    : IDomainEventHandler<VisitFinalized>
{
    public async Task HandleAsync(VisitFinalized e, CancellationToken cancellationToken)
    {
        var billed = await db.Set<PatientCharge>().AsNoTracking().Where(c => c.VisitId == e.VisitId).SumAsync(c => c.OriginalPrice - c.DiscountAmount, cancellationToken);
        var collected = await db.Set<PaymentAllocation>().AsNoTracking()
            .Where(a => db.Set<PatientCharge>().Any(c => c.Id == a.ChargeId && c.VisitId == e.VisitId)).SumAsync(a => a.Amount, cancellationToken);
        if (billed - collected <= 0)
        {
            return;
        }

        await publisher.PublishAsync(new OperationalEvent(NotificationTypes.PatientBalanceDue, e.PatientId, NotificationEntityTypes.Visit, e.VisitId, "finalized"),
            await audience.ForPatientAsync(e.PatientId, actor.UserId, orEveryone: false, cancellationToken), cancellationToken);
    }
}
