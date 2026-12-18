using Microsoft.Extensions.Options;
using PaymentsWebhooks.Api.Options;
using Stripe;

namespace PaymentsWebhooks.Api.Services;

public class StripeWebhookVerifier(IOptions<StripeOptions> stripeOptions) : IStripeWebhookVerifier
{
    private readonly StripeOptions _options = stripeOptions.Value;

    public Event ConstructEvent(string json, string stripeSignatureHeader) =>
        EventUtility.ConstructEvent(json, stripeSignatureHeader, _options.WebhookSecret);
}
