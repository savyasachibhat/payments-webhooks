using Microsoft.EntityFrameworkCore;
using PaymentsWebhooks.Api.Data;
using PaymentsWebhooks.Api.Models.Entities;
using Stripe;
using Stripe.Checkout;

namespace PaymentsWebhooks.Api.Services;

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

        await db.SaveChangesAsync(cancellationToken);
    }
}
