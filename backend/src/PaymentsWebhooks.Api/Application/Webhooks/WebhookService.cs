using Microsoft.EntityFrameworkCore;
using PaymentsWebhooks.Api.Domain.Entities;
using PaymentsWebhooks.Api.Infrastructure.Persistence;
using Stripe;
using Stripe.Checkout;

namespace PaymentsWebhooks.Api.Application.Webhooks;

public class WebhookService(AppDbContext db)
{
    /// <summary>
    /// Applies a verified Stripe event to our orders. Safe to call twice with the same event
    /// (Stripe retries deliveries it isn't sure arrived) - a repeat is recognised and skipped.
    /// </summary>
    public async Task HandleEventAsync(Event stripeEvent, CancellationToken cancellationToken)
    {
        var alreadyProcessed = await db.ProcessedWebhookEvents
            .AnyAsync(e => e.StripeEventId == stripeEvent.Id, cancellationToken);

        if (alreadyProcessed)
        {
            return;
        }

        if (stripeEvent.Type == EventTypes.CheckoutSessionCompleted &&
            stripeEvent.Data.Object is Session session)
        {
            var order = await db.Orders
                .FirstOrDefaultAsync(o => o.StripeCheckoutSessionId == session.Id, cancellationToken);

            if (order is not null && order.Status == OrderStatus.Pending)
            {
                order.Status = OrderStatus.Paid;
                order.PaidAt = DateTime.UtcNow;
            }
        }

        db.ProcessedWebhookEvents.Add(new ProcessedWebhookEvent
        {
            StripeEventId = stripeEvent.Id,
            EventType = stripeEvent.Type ?? "unknown"
        });

        // The AnyAsync check above and this save are not atomic - Stripe can (and does) deliver
        // the same event twice concurrently. Without the catch below, both requests would pass
        // the check, and the loser would crash with an unhandled unique-constraint violation
        // instead of being treated as the harmless duplicate it actually is. The unique index on
        // StripeEventId is what makes "only one caller wins" guaranteed regardless of timing;
        // this just makes the loser's outcome (silently do nothing) match the already-processed
        // early return above, mirroring CheckoutService's identical idempotency-key race.
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
        }
    }
}
