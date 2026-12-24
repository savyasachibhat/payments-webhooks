namespace PaymentsWebhooks.Api.Application.Abstractions;

/// <summary>
/// Wraps Stripe's own signature-checking code. We always use the *real* implementation,
/// even in tests - the whole point is to prove the signature check actually works, not to
/// fake it away. Tests generate their own valid signed payload with Stripe's own test helper
/// instead of talking to the real Stripe servers.
/// </summary>
public interface IStripeWebhookVerifier
{
    /// <summary>Throws Stripe.StripeException if the signature doesn't match.</summary>
    Stripe.Event ConstructEvent(string json, string stripeSignatureHeader);
}
