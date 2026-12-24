using Microsoft.Extensions.Options;
using PaymentsWebhooks.Api.Application.Abstractions;
using PaymentsWebhooks.Api.Options;
using Stripe;

namespace PaymentsWebhooks.Api.Infrastructure.Payments;

public class StripeWebhookVerifier(IOptions<StripeOptions> stripeOptions) : IStripeWebhookVerifier
{
    private readonly StripeOptions _options = stripeOptions.Value;

    public Event ConstructEvent(string json, string stripeSignatureHeader) =>
        EventUtility.ConstructEvent(json, stripeSignatureHeader, _options.WebhookSecret);
}
