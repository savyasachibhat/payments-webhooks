using Stripe;

namespace PaymentsWebhooks.Tests.Integration;

/// <summary>
/// Builds small, realistic Stripe webhook payloads and signs them with Stripe's own test
/// secret - the same way Stripe.net's own test suite does it. This lets us prove our
/// signature-verification code for real, without ever calling the real Stripe servers.
/// </summary>
public static class StripeTestEvents
{
    public static (string Json, string SignatureHeader) CheckoutSessionCompleted(
        string eventId, string sessionId, string secret)
    {
        var json = $$"""
        {
          "id": "{{eventId}}",
          "object": "event",
          "api_version": "{{StripeConfiguration.ApiVersion}}",
          "created": 1700000000,
          "type": "checkout.session.completed",
          "data": {
            "object": {
              "id": "{{sessionId}}",
              "object": "checkout.session",
              "payment_status": "paid",
              "status": "complete"
            }
          }
        }
        """;

        var signatureHeader = EventUtility.GenerateSignatureHeader(json, secret, timestamp: null);
        return (json, signatureHeader);
    }
}
