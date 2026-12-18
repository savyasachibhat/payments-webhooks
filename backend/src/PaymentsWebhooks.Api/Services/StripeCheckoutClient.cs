using Microsoft.Extensions.Options;
using PaymentsWebhooks.Api.Models.Entities;
using PaymentsWebhooks.Api.Options;
using Stripe.Checkout;

namespace PaymentsWebhooks.Api.Services;

/// <summary>Real implementation, backed by Stripe's own .NET SDK and Stripe-hosted Checkout page.</summary>
public class StripeCheckoutClient(IOptions<StripeOptions> stripeOptions) : IStripeCheckoutClient
{
    private readonly StripeOptions _options = stripeOptions.Value;

    public async Task<StripeCheckoutSession> CreateSessionAsync(Order order, string idempotencyKey, CancellationToken cancellationToken)
    {
        var sessionOptions = new SessionCreateOptions
        {
            Mode = "payment",
            ClientReferenceId = order.Id.ToString(),
            CustomerEmail = order.CustomerEmail,
            SuccessUrl = _options.SuccessUrl.Replace("{ORDER_ID}", order.Id.ToString()),
            CancelUrl = _options.CancelUrl,
            LineItems = order.Items.Select(item => new SessionLineItemOptions
            {
                Quantity = item.Quantity,
                PriceData = new SessionLineItemPriceDataOptions
                {
                    Currency = order.Currency,
                    UnitAmount = item.UnitPriceInPaise,
                    ProductData = new SessionLineItemPriceDataProductDataOptions
                    {
                        Name = item.ProductName
                    }
                }
            }).ToList()
        };

        // Passing our own idempotency key through to Stripe too: if our API call gets retried
        // (e.g. the process crashes after calling Stripe but before saving the result), Stripe
        // will hand back the *same* session instead of creating a second, duplicate one.
        var requestOptions = new Stripe.RequestOptions
        {
            ApiKey = _options.SecretKey,
            IdempotencyKey = idempotencyKey
        };

        var service = new SessionService();
        var session = await service.CreateAsync(sessionOptions, requestOptions, cancellationToken);

        return new StripeCheckoutSession(session.Id, session.Url);
    }
}
