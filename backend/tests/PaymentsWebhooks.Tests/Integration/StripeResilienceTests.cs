using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using PaymentsWebhooks.Api.Infrastructure.Payments;
using Polly.CircuitBreaker;
using Stripe;
using Stripe.Checkout;

namespace PaymentsWebhooks.Tests.Integration;

/// <summary>
/// Exercises the real Polly pipeline registered for the "Stripe" HttpClient in Program.cs
/// (StripeResiliencePipeline.Configure) - not a hand-copied duplicate. Only the innermost
/// primary HTTP handler is swapped out; retry, circuit breaker and timeout all run for real,
/// against the real Stripe.net SDK (SessionService.CreateAsync over SystemNetHttpClient).
/// </summary>
public class StripeResilienceTests
{
    private sealed class CountingFailingHandler(Action onInvoked) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            onInvoked();
            throw new HttpRequestException("Simulated connection refused - Stripe is unreachable");
        }
    }

    private static SessionService BuildSessionServiceWithRealPipeline(Action onHandlerInvoked)
    {
        var services = new ServiceCollection();
        services.AddHttpClient("Stripe")
            .ConfigurePrimaryHttpMessageHandler(() => new CountingFailingHandler(onHandlerInvoked))
            .AddResilienceHandler("stripe-pipeline", StripeResiliencePipeline.Configure);

        var provider = services.BuildServiceProvider();
        var httpClient = provider.GetRequiredService<IHttpClientFactory>().CreateClient("Stripe");

        // maxNetworkRetries: 0 for the same reason as the real StripeCheckoutClient - Stripe.net's
        // own built-in retry must not run here, or it would mask how many times the *pipeline*
        // actually retried.
        var stripeClient = new StripeClient(apiKey: "sk_test_fake", httpClient: new SystemNetHttpClient(httpClient, maxNetworkRetries: 0));
        return new SessionService(stripeClient);
    }

    private static SessionCreateOptions MinimalSessionOptions() => new()
    {
        Mode = "payment",
        SuccessUrl = "https://example.com/success",
        CancelUrl = "https://example.com/cancel",
        LineItems =
        [
            new SessionLineItemOptions
            {
                Quantity = 1,
                PriceData = new SessionLineItemPriceDataOptions
                {
                    Currency = "inr",
                    UnitAmount = 100,
                    ProductData = new SessionLineItemPriceDataProductDataOptions { Name = "Test" }
                }
            }
        ]
    };

    [Fact]
    public async Task RealPipeline_RetriesThenOpensCircuit_SoSubsequentCallsFailFastWithoutHittingTheNetwork()
    {
        var attemptCount = 0;
        var sessionService = BuildSessionServiceWithRealPipeline(() => Interlocked.Increment(ref attemptCount));

        // First call: retries exhaust (MaxRetryAttempts: 3, so 1 initial + 3 retries = 4 real
        // attempts at the fake handler), then the circuit breaker's failure ratio trips.
        var firstCall = async () => await sessionService.CreateAsync(MinimalSessionOptions());
        await firstCall.Should().ThrowAsync<HttpRequestException>();

        var attemptsAfterFirstCall = attemptCount;
        attemptsAfterFirstCall.Should().BeGreaterThan(1, "a single failed attempt with no retry would mean the retry policy never actually ran");

        // Second call, immediately after: if the circuit is open, Polly short-circuits with a
        // BrokenCircuitException before the fake handler is ever invoked again.
        var secondCall = async () => await sessionService.CreateAsync(MinimalSessionOptions());
        await secondCall.Should().ThrowAsync<BrokenCircuitException>();

        attemptCount.Should().Be(
            attemptsAfterFirstCall,
            "an open circuit should fail fast without invoking the handler again - if this grew, the circuit breaker isn't actually open");
    }
}
