using PaymentsWebhooks.Api.Domain.Entities;

namespace PaymentsWebhooks.Api.Application.Abstractions;

public record StripeCheckoutSession(string SessionId, string CheckoutUrl);

/// <summary>
/// Thin wrapper around the real Stripe API call so tests don't need a live network
/// connection or real Stripe keys - tests swap this for a fake, everything else
/// (idempotency, signature verification, our own database logic) stays real.
/// </summary>
public interface IStripeCheckoutClient
{
    Task<StripeCheckoutSession> CreateSessionAsync(Order order, string idempotencyKey, CancellationToken cancellationToken);
}
