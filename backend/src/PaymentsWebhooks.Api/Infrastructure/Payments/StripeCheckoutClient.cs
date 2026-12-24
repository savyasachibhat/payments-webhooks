using Microsoft.Extensions.Options;
using PaymentsWebhooks.Api.Application.Abstractions;
using PaymentsWebhooks.Api.Domain.Entities;
using PaymentsWebhooks.Api.Options;
using Stripe;
using Stripe.Checkout;

namespace PaymentsWebhooks.Api.Infrastructure.Payments;

/// <summary>
/// Real implementation, backed by Stripe's own .NET SDK and Stripe-hosted Checkout page.
/// The injected HttpClient ("Stripe") carries the resilience pipeline registered in
/// Program.cs (retry + circuit breaker + timeout) - see IHttpClientFactory registration.
/// Stripe.net's SystemNetHttpClient wraps that HttpClient so every call to the Stripe API
/// goes through the same pipeline instead of making its own bare HttpClient internally.
/// </summary>
public class StripeCheckoutClient : IStripeCheckoutClient
{
    private readonly StripeOptions _options;
    private readonly SessionService _sessionService;

    public StripeCheckoutClient(IOptions<StripeOptions> stripeOptions, IHttpClientFactory httpClientFactory)
    {
        _options = stripeOptions.Value;
        // maxNetworkRetries: 0 - Stripe.net's SystemNetHttpClient retries transient failures
        // itself by default (2 retries = 3 attempts), completely independent of and invisible
        // to the resilience pipeline on the "Stripe" HttpClient below. Left at its default,
        // every single Polly-level attempt would silently become up to 3 real network calls,
        // multiplying actual Stripe API traffic and confusing the circuit breaker's failure
        // count. Disabling it here makes the Polly pipeline the one and only retry authority.
        var stripeClient = new StripeClient(
            apiKey: _options.SecretKey,
            httpClient: new SystemNetHttpClient(httpClientFactory.CreateClient("Stripe"), maxNetworkRetries: 0));
        _sessionService = new SessionService(stripeClient);
    }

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

        var session = await _sessionService.CreateAsync(sessionOptions, requestOptions, cancellationToken);

        return new StripeCheckoutSession(session.Id, session.Url);
    }
}
