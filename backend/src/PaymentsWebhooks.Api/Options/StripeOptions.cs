namespace PaymentsWebhooks.Api.Options;

public class StripeOptions
{
    public const string SectionName = "Stripe";

    /// <summary>Your Stripe test-mode secret key (starts with sk_test_). Leave blank until you have one.</summary>
    public string SecretKey { get; set; } = "";

    /// <summary>The signing secret for your webhook endpoint (starts with whsec_). Leave blank until you have one.</summary>
    public string WebhookSecret { get; set; } = "";

    /// <summary>
    /// Where Stripe sends the shopper back after a successful checkout. Stripe itself fills in
    /// {CHECKOUT_SESSION_ID}; we fill in {ORDER_ID} ourselves before handing this to Stripe, since
    /// Stripe only knows about its own session id, not our order id.
    /// </summary>
    public string SuccessUrl { get; set; } = "http://localhost:4200/checkout/success?orderId={ORDER_ID}&session_id={CHECKOUT_SESSION_ID}";

    /// <summary>Where Stripe sends the shopper back if they cancel checkout.</summary>
    public string CancelUrl { get; set; } = "http://localhost:4200/checkout/cancelled";
}
